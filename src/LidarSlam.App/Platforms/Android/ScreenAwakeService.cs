using Android.Views;
using LidarSlam.App.Services;
using Microsoft.Maui.ApplicationModel;

namespace LidarSlam.App.Platforms.Android;

internal sealed class ScreenAwakeService : IScreenAwakeService
{
    public void SetAwake(bool awake) =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var window = Platform.CurrentActivity?.Window;
            if (window is null)
            {
                return;
            }

            if (awake)
            {
                window.AddFlags(WindowManagerFlags.KeepScreenOn);
            }
            else
            {
                window.ClearFlags(WindowManagerFlags.KeepScreenOn);
            }
        });
}
