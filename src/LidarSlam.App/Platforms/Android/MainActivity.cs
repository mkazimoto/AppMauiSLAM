using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware.Usb;
using Android.OS;
using CommunityToolkit.Mvvm.Messaging;
using LidarSlam.App.Services;

namespace LidarSlam.App;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter([UsbManager.ActionUsbDeviceAttached])]
[MetaData(UsbManager.ActionUsbDeviceAttached, Resource = "@xml/device_filter")]
public class MainActivity : MauiAppCompatActivity
{
    private readonly UsbDevicesReceiver _usbReceiver = new();

    protected override void OnResume()
    {
        base.OnResume();
        var filter = new IntentFilter();
        filter.AddAction(UsbManager.ActionUsbDeviceAttached);
        filter.AddAction(UsbManager.ActionUsbDeviceDetached);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
        {
#pragma warning disable CA1416
            RegisterReceiver(_usbReceiver, filter, ReceiverFlags.NotExported);
#pragma warning restore CA1416
        }
        else
        {
            RegisterReceiver(_usbReceiver, filter);
        }
    }

    protected override void OnPause()
    {
        try
        {
            UnregisterReceiver(_usbReceiver);
        }
        catch (Java.Lang.IllegalArgumentException)
        {
        }

        base.OnPause();
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent?.Action == UsbManager.ActionUsbDeviceAttached)
        {
            WeakReferenceMessenger.Default.Send(new UsbDevicesChangedMessage());
        }
    }

    private sealed class UsbDevicesReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent) =>
            WeakReferenceMessenger.Default.Send(new UsbDevicesChangedMessage());
    }
}
