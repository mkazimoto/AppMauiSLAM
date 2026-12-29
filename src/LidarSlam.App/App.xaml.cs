using LidarSlam.App.ViewModels;
using LidarSlam.App.Views;

namespace LidarSlam.App;

public partial class App : Application
{
    private readonly MainPage _page;
    private readonly MainViewModel _viewModel;

    public App(MainPage page, MainViewModel viewModel)
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Dark;
        _page = page;
        _viewModel = viewModel;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_page)
        {
            Title = "SLAM 2D - LIDAR - MAUI Android"
        };
        window.Stopped += (_, _) => _viewModel.OnBackground();
        window.Resumed += (_, _) => _viewModel.OnForeground();
        window.Destroying += (_, _) => _viewModel.Dispose();
        return window;
    }
}