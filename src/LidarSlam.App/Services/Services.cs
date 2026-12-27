using LidarSlam.Core;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace LidarSlam.App.Services;

internal interface IDialogService
{
    Task ShowAlertAsync(string title, string message);
}

internal interface IScreenAwakeService
{
    void SetAwake(bool awake);
}

internal sealed record UsbDevicesChangedMessage;

internal sealed class DialogService : IDialogService
{
    public Task ShowAlertAsync(string title, string message) =>
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var page = Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page is not null)
            {
                await page.DisplayAlertAsync(title, message, "OK");
            }
        });
}

internal sealed class MauiUiDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null)
        {
            dispatcher.Dispatch(action);
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(action);
        }
    }
}
