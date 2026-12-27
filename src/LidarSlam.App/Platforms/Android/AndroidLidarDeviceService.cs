using Android.Content;
using Android.Hardware.Usb;
using Android.OS;
using Anotherlab.UsbSerialForAndroid.Driver;
using Anotherlab.UsbSerialForAndroid.Util;
using LidarSlam.Core;

namespace LidarSlam.App.Platforms.Android;

internal sealed class AndroidLidarDeviceService : ILidarDeviceService
{
    private const int EspressifVendorId = 0x303A;
    private const int EspressifUsbSerialJtagProductId = 0x1001;
    private const int EspressifUsbOtgProductId = 0x0002;
    private const int QinhengVendorId = 0x1A86;
    private const int QinhengCh341ProductId = 0x5523;
    private const int UsbClassCommunications = 2;
    private const int UsbClassCdcData = 10;
    private const int UsbSubclassAcm = 2;

    private readonly Context _applicationContext = Microsoft.Maui.ApplicationModel.Platform.AppContext;
    private readonly Dictionary<string, UsbSerialPort> _ports = [];
    private readonly object _sync = new();

    public Task<IReadOnlyList<LidarDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<LidarDeviceInfo>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var manager = GetUsbManager();
                var devices = new List<LidarDeviceInfo>();
                lock (_sync)
                {
                    _ports.Clear();
                    foreach (var driver in FindSupportedDrivers(manager))
                    {
                        foreach (var port in driver.Ports)
                        {
                            var id = CreateId(driver.Device, port);
                            _ports[id] = port;
                            devices.Add(new LidarDeviceInfo(id, GetDisplayName(driver, port)));
                        }
                    }
                }

                return devices;
            }
            catch (Exception ex)
            {
                throw WrapException(ex);
            }
        }, cancellationToken);

    public async Task<ILidarTransport> OpenAsync(
        LidarDeviceInfo device,
        int baudRate,
        CancellationToken cancellationToken = default)
    {
        var context = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity ?? _applicationContext;
        var manager = GetUsbManager();
        UsbSerialPort? port;
        lock (_sync)
        {
            _ports.TryGetValue(device.Id, out port);
        }

        if (port is null)
        {
            await GetDevicesAsync(cancellationToken);
            lock (_sync)
            {
                _ports.TryGetValue(device.Id, out port);
            }
        }

        if (port is null)
        {
            throw new IOException("O dispositivo USB não está mais disponível.");
        }

        var usbDevice = port.GetDriver().GetDevice();
        if (!manager.HasPermission(usbDevice))
        {
            var granted = await manager.RequestPermissionAsync(usbDevice, context);
            if (!granted)
            {
                throw new UnauthorizedAccessException("Permissão de acesso ao dispositivo USB negada.");
            }
        }

        UsbDeviceConnection? connection = null;
        try
        {
            connection = manager.OpenDevice(usbDevice)
                ?? throw new IOException("Não foi possível abrir o dispositivo USB.");
            port.Open(connection);
            port.SetParameters(baudRate, UsbSerialPort.DATABITS_8, StopBits.One, Parity.None);
            return new AndroidLidarTransport(port, connection, usbDevice, _applicationContext);
        }
        catch (Exception ex)
        {
            try
            {
                port.Close();
            }
            catch
            {
            }

            connection?.Close();
            throw WrapException(ex);
        }
    }

    private UsbManager GetUsbManager() =>
        _applicationContext.GetSystemService(Context.UsbService) as UsbManager
        ?? throw new InvalidOperationException("USB Host não está disponível neste dispositivo.");

    private static List<IUsbSerialDriver> FindSupportedDrivers(UsbManager manager)
    {
        var prober = new UsbSerialProber(CreateProbeTable());
        var drivers = prober.FindAllDrivers(manager);
        var probed = new HashSet<string>(
            drivers.Select(driver => driver.Device.DeviceName),
            StringComparer.Ordinal);
        var attached = manager.DeviceList;
        if (attached is null)
        {
            return drivers;
        }

        foreach (var device in attached.Values)
        {
            if (!probed.Contains(device.DeviceName) && SupportsCdcAcm(device))
            {
                drivers.Add(new CdcAcmSerialDriver(device));
            }
        }

        return drivers;
    }

    private static ProbeTable CreateProbeTable()
    {
        var table = UsbSerialProber.DefaultProbeTable;
        table.AddProduct(EspressifVendorId, EspressifUsbSerialJtagProductId, typeof(CdcAcmSerialDriver));
        table.AddProduct(EspressifVendorId, EspressifUsbOtgProductId, typeof(CdcAcmSerialDriver));
        table.AddProduct(QinhengVendorId, QinhengCh341ProductId, typeof(Ch34xSerialDriver));
        return table;
    }

    private static bool SupportsCdcAcm(UsbDevice device)
    {
        if (device.InterfaceCount == 0)
        {
            return false;
        }

        var first = device.GetInterface(0);
        if (!IsAcmControlInterface(first))
        {
            return false;
        }

        if (device.InterfaceCount == 1)
        {
            return HasAcmEndpoints(first);
        }

        var data = device.GetInterface(1);
        if (first.EndpointCount < 1 || (int)data.InterfaceClass != UsbClassCdcData || data.EndpointCount < 2)
        {
            return false;
        }

        var write = data.GetEndpoint(0);
        var read = data.GetEndpoint(1);
        return write?.Type == UsbAddressing.XferBulk && write.Direction == UsbAddressing.Out &&
               read?.Type == UsbAddressing.XferBulk && read.Direction == UsbAddressing.In;
    }

    private static bool IsAcmControlInterface(UsbInterface usbInterface) =>
        (int)usbInterface.InterfaceClass == UsbClassCommunications &&
        (int)usbInterface.InterfaceSubclass == UsbSubclassAcm;

    private static bool HasAcmEndpoints(UsbInterface usbInterface)
    {
        var hasInterruptIn = false;
        var hasBulkIn = false;
        var hasBulkOut = false;
        for (var index = 0; index < usbInterface.EndpointCount; index++)
        {
            var endpoint = usbInterface.GetEndpoint(index);
            if (endpoint is null)
            {
                continue;
            }

            if (endpoint.Type == UsbAddressing.XferInterrupt && endpoint.Direction == UsbAddressing.In)
            {
                hasInterruptIn = true;
            }
            else if (endpoint.Type == UsbAddressing.XferBulk && endpoint.Direction == UsbAddressing.In)
            {
                hasBulkIn = true;
            }
            else if (endpoint.Type == UsbAddressing.XferBulk && endpoint.Direction == UsbAddressing.Out)
            {
                hasBulkOut = true;
            }
        }

        return hasInterruptIn && hasBulkIn && hasBulkOut;
    }

    private static string CreateId(UsbDevice device, UsbSerialPort port) =>
        $"{device.VendorId:X4}|{device.ProductId:X4}|{device.DeviceName}|{port.PortNumber}";

    private static string GetDisplayName(IUsbSerialDriver driver, UsbSerialPort port)
    {
        var driverName = driver switch
        {
            CdcAcmSerialDriver => "CDC ACM",
            Cp21xxSerialDriver => "CP210x",
            FtdiSerialDriver => "FTDI",
            ProlificSerialDriver => "Prolific",
            Ch34xSerialDriver => "CH34x",
            STM32SerialDriver => "STM32",
            _ => "Serial USB"
        };
        var device = driver.Device;
        var product = string.IsNullOrWhiteSpace(device.ProductName) ? string.Empty : $" {device.ProductName}";
        var portSuffix = driver.Ports.Count > 1 ? $" #{port.PortNumber}" : string.Empty;
        return $"{driverName}{product} [{device.VendorId:X4}:{device.ProductId:X4}]{portSuffix}";
    }

    internal static Exception WrapException(Exception exception)
    {
        if (exception is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or System.OperationCanceledException or TimeoutException)
        {
            return exception;
        }

        if (exception is Java.IO.IOException)
        {
            return new IOException(exception.Message, exception);
        }

        if (exception is Java.Lang.SecurityException)
        {
            return new UnauthorizedAccessException(exception.Message, exception);
        }

        return new InvalidOperationException(exception.Message, exception);
    }
}
