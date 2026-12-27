using LidarSlam.App.Platforms.Android;
using LidarSlam.App.Services;
using LidarSlam.App.ViewModels;
using LidarSlam.App.Views;
using LidarSlam.Core;
using Microsoft.Extensions.Logging;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace LidarSlam.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        var appData = FileSystem.AppDataDirectory;
        builder.Services.AddSingleton(new MapStorage(Path.Combine(appData, "maps")));
        builder.Services.AddSingleton(new SerialSettingsStorage(appData));
        builder.Services.AddSingleton<ILidarDeviceService>(_ => new AndroidLidarDeviceService());
        builder.Services.AddSingleton<IUiDispatcher>(_ => new MauiUiDispatcher());
        builder.Services.AddSingleton<IDialogService>(_ => new DialogService());
        builder.Services.AddSingleton<IScreenAwakeService>(_ => new ScreenAwakeService());
        builder.Services.AddSingleton(services => new SlamController(
            services.GetRequiredService<MapStorage>(),
            services.GetRequiredService<SerialSettingsStorage>(),
            services.GetRequiredService<ILidarDeviceService>(),
            services.GetRequiredService<IUiDispatcher>()));
        builder.Services.AddSingleton(services => new MainViewModel(
            services.GetRequiredService<SlamController>(),
            services.GetRequiredService<IDialogService>(),
            services.GetRequiredService<IScreenAwakeService>()));
        builder.Services.AddSingleton(services =>
            new MainPage(services.GetRequiredService<MainViewModel>()));

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
