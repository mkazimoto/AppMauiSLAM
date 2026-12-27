using LidarSlam.App.ViewModels;
using LidarSlam.Core;

namespace LidarSlam.App.Views;

public partial class MainPage : ContentPage
{
    private readonly MainViewModel _viewModel;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        _viewModel.SceneChanged += OnSceneChanged;
        _viewModel.RobotPoseChanged += OnRobotPoseChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.OnAppearing();
        await _viewModel.InitializeAsync();
    }

    private void OnSceneChanged(MapScene scene, bool resetLaserHistory) =>
        MapCanvas.UpdateScene(scene, resetLaserHistory);

    private void OnRobotPoseChanged(Pose2D pose) =>
        MapCanvas.SetRobotPose(pose);

    private void ZoomIn_Clicked(object? sender, EventArgs e) => MapCanvas.ZoomIn();

    private void ZoomOut_Clicked(object? sender, EventArgs e) => MapCanvas.ZoomOut();
}
