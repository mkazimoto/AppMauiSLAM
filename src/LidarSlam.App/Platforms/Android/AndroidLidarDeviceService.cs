using Android.Content;
using Android.Hardware.Usb;
using Android.OS;
using Anotherlab.UsbSerialForAndroid.Driver;
using Anotherlab.UsbSerialForAndroid.Util;
using LidarSlam.Core;

namespace LidarSlam.App.Platforms.Android;

internal sealed class AndroidLidarDeviceService : ILidarDeviceService
{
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
                var prober = new UsbSerialProber(UsbSerialProber.DefaultProbeTable);
                var devices = new List<LidarDeviceInfo>();
                lock (_sync)
                {
                    _ports.Clear();
                    foreach (var driver in prober.FindAllDrivers(manager))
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
