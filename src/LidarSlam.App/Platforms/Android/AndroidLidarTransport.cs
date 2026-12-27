using Android.Content;
using Android.Hardware.Usb;
using Android.OS;
using Anotherlab.UsbSerialForAndroid.Driver;
using LidarSlam.Core;

namespace LidarSlam.App.Platforms.Android;

internal sealed class AndroidLidarTransport : ILidarTransport
{
    private const int WriteTimeoutMilliseconds = 500;
    private readonly UsbSerialPort _port;
    private readonly UsbDeviceConnection _connection;
    private readonly UsbDevice _device;
    private readonly Context _context;
    private readonly DetachReceiver _receiver;
    private int _disposed;
    private int _disconnectedRaised;

    public AndroidLidarTransport(
        UsbSerialPort port,
        UsbDeviceConnection connection,
        UsbDevice device,
        Context context)
    {
        _port = port;
        _connection = connection;
        _device = device;
        _context = context;
        _receiver = new DetachReceiver(this);
        var filter = new IntentFilter(UsbManager.ActionUsbDeviceDetached);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
        {
#pragma warning disable CA1416
            context.RegisterReceiver(_receiver, filter, ReceiverFlags.NotExported);
#pragma warning restore CA1416
        }
        else
        {
            context.RegisterReceiver(_receiver, filter);
        }
    }

    public event Action? Disconnected;

    public int Read(byte[] buffer, int timeoutMilliseconds)
    {
        try
        {
            return Math.Max(0, _port.Read(buffer, timeoutMilliseconds));
        }
        catch (Exception ex)
        {
            throw AndroidLidarDeviceService.WrapException(ex);
        }
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        var bytes = data.ToArray();
        var offset = 0;
        try
        {
            while (offset < bytes.Length)
            {
                var chunk = offset == 0 ? bytes : bytes[offset..];
                var written = _port.Write(chunk, WriteTimeoutMilliseconds);
                if (written <= 0)
                {
                    throw new IOException("Tempo esgotado ao enviar dados ao ESP32.");
                }

                offset += written;
            }
        }
        catch (Exception ex)
        {
            throw AndroidLidarDeviceService.WrapException(ex);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _context.UnregisterReceiver(_receiver);
        }
        catch (Java.Lang.IllegalArgumentException)
        {
        }

        try
        {
            _port.Close();
        }
        catch
        {
        }

        _connection.Close();
    }

    private void OnDetached(UsbDevice? detachedDevice)
    {
        if (_disposed != 0 ||
            (detachedDevice is not null &&
             !string.Equals(detachedDevice.DeviceName, _device.DeviceName, StringComparison.Ordinal)))
        {
            return;
        }

        if (Interlocked.Exchange(ref _disconnectedRaised, 1) == 0)
        {
            Disconnected?.Invoke();
        }
    }

    private sealed class DetachReceiver(AndroidLidarTransport owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            UsbDevice? device = null;
            if (intent is not null)
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
                {
#pragma warning disable CA1416
                    device = intent.GetParcelableExtra(
                        UsbManager.ExtraDevice,
                        Java.Lang.Class.FromType(typeof(UsbDevice))) as UsbDevice;
#pragma warning restore CA1416
                }
                else
                {
#pragma warning disable CA1422
                    device = intent.GetParcelableExtra(UsbManager.ExtraDevice) as UsbDevice;
#pragma warning restore CA1422
                }
            }

            owner.OnDetached(device);
        }
    }
}
