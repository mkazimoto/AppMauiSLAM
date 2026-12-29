using LidarSlam.App.ViewModels;
using LidarSlam.Core;

namespace LidarSlam.App.Views;

public partial class MainPage : ContentPage
{
    private readonly MainViewModel _viewModel;
    private bool _simulationExpanded = true;
    private bool _espExpanded;

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        _viewModel.SceneChanged += OnSceneChanged;
        _viewModel.RobotPoseChanged += OnRobotPoseChanged;
        UpdateGroupState();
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

    private void SimulationHeader_Tapped(object? sender, TappedEventArgs e)
    {
        _simulationExpanded = !_simulationExpanded;
        if (_simulationExpanded)
        {
            _espExpanded = false;
        }

        UpdateGroupState();
    }

    private void EspHeader_Tapped(object? sender, TappedEventArgs e)
    {
        _espExpanded = !_espExpanded;
        if (_espExpanded)
        {
            _simulationExpanded = false;
        }

        UpdateGroupState();
    }

    private void UpdateGroupState()
    {
        SimulationContent.IsVisible = _simulationExpanded;
        SimulationChevron.Text = _simulationExpanded ? "▼" : "▶";
        EspContent.IsVisible = _espExpanded;
        EspChevron.Text = _espExpanded ? "▼" : "▶";
    }
}
