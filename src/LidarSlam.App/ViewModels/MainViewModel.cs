using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using LidarSlam.App.Services;
using LidarSlam.Core;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;

namespace LidarSlam.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private static readonly Color StartColor = Color.FromArgb("#368466");
    private static readonly Color ActionColor = Color.FromArgb("#345577");
    private static readonly Color PausedColor = Color.FromArgb("#A56F35");
    private const int SimulationIntervalMilliseconds = 120;
    private const int PoseTextIntervalMilliseconds = 100;

    private readonly SlamController _controller;
    private readonly IDialogService _dialogs;
    private readonly IScreenAwakeService _screenAwake;
    private readonly Stopwatch _animationClock = new();
    private readonly SemaphoreSlim _dialogLock = new(1, 1);
    private IDispatcherTimer? _timer;
    private IDispatcherTimer? _animationTimer;
    private bool _initialized;
    private bool _isForeground = true;
    private bool _isConnecting;
    private bool _refreshingDevices;
    private bool _suppressControllerEvents;
    private bool _suppressMapSelection;
    private bool _stepInProgress;
    private bool _changingMap;
    private int _simulationGeneration;
    private bool _completionPending;
    private bool _cleanupCompletionPending;
    private bool _startingCleanup;
    private bool _runPaused;
    private bool _runCompleted;
    private bool? _screenAwakeActive;
    private long _lastPoseTextTimestamp;
    private bool _lastUsbConnected;
    private bool _isSimulationControlsEnabled = true;
    private bool _runButtonEnabled = true;
    private bool _resetButtonEnabled = true;
    private bool _mapSelectorEnabled = true;
    private bool _deviceSelectorEnabled = true;
    private bool _baudSelectorEnabled = true;
    private bool _usbButtonEnabled = true;
    private bool _navigationButtonEnabled;
    private bool _manualCommandsEnabled;
    private bool _cleanupButtonEnabled;
    private string _runButtonText = "Iniciar";
    private string _usbButtonText = "Conectar ESP32 via USB";
    private string _navigationButtonText = "Navegação autônoma";
    private string _cleanupButtonText = "Limpeza";
    private Color _runButtonColor = StartColor;
    private Color _usbButtonColor = ActionColor;
    private Color _navigationButtonColor = ActionColor;
    private Color _cleanupButtonColor = ActionColor;
    private string _poseText = string.Empty;
    private string _scanText = string.Empty;
    private string _qualityText = string.Empty;
    private string _inputStatusText = "Fonte: simulador";
    private MapOption? _selectedMap;
    private DeviceOption? _selectedDevice;
    private string _selectedBaud = "115200";
    private Pose2D _robotPose;
    private Pose2D _animationStart;
    private Pose2D _animationTarget;

    internal MainViewModel(
        SlamController controller,
        IDialogService dialogs,
        IScreenAwakeService screenAwake)
    {
        _controller = controller;
        _dialogs = dialogs;
        _screenAwake = screenAwake;
        MapOptions =
        [
            new MapOption("Dois cômodos", SimulatedMap.TwoRooms),
            new MapOption("Sala aberta", SimulatedMap.OpenRoom),
            new MapOption("Sala com ilha", SimulatedMap.IslandRoom),
            new MapOption("Corredor central", SimulatedMap.CorridorRooms),
            new MapOption("Labirinto", SimulatedMap.Maze)
        ];
        _selectedMap = MapOptions[0];
        var savedBaud = _controller.SerialSettings?.BaudRate.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (savedBaud is not null && BaudRates.Contains(savedBaud))
        {
            _selectedBaud = savedBaud;
        }

        ToggleRunCommand = new RelayCommand(ToggleSimulation);
        ResetCommand = new RelayCommand(ResetSimulation);
        ToggleUsbCommand = new AsyncRelayCommand(ToggleUsbAsync);
        ToggleNavigationCommand = new RelayCommand(ToggleNavigation);
        ToggleCleanupCommand = new AsyncRelayCommand(ToggleCleanupAsync);
        ManualCommand = new RelayCommand<string>(SendManualCommand);
        RefreshDevicesCommand = new AsyncRelayCommand(RefreshDevicesAsync);

        _controller.StateChanged += OnControllerStateChanged;
        _controller.NotificationRequested += OnNotificationRequested;
        WeakReferenceMessenger.Default.Register<UsbDevicesChangedMessage>(this, static (recipient, message) =>
        {
            var viewModel = (MainViewModel)recipient;
            if (viewModel._initialized)
            {
                _ = viewModel.RefreshDevicesAsync();
            }
        });
    }

    internal event Action<MapScene, bool>? SceneChanged;
    internal event Action<Pose2D>? RobotPoseChanged;

    public ObservableCollection<MapOption> MapOptions { get; }
    public ObservableCollection<DeviceOption> Devices { get; } = [];
    public IReadOnlyList<string> BaudRates { get; } = ["115200", "230400", "460800", "921600"];

    public IRelayCommand ToggleRunCommand { get; }
    public IRelayCommand ResetCommand { get; }
    public IAsyncRelayCommand ToggleUsbCommand { get; }
    public IRelayCommand ToggleNavigationCommand { get; }
    public IAsyncRelayCommand ToggleCleanupCommand { get; }
    public IRelayCommand<string> ManualCommand { get; }
    public IAsyncRelayCommand RefreshDevicesCommand { get; }

    public bool IsSimulationControlsEnabled
    {
        get => _isSimulationControlsEnabled;
        private set => SetProperty(ref _isSimulationControlsEnabled, value);
    }

    public bool RunButtonEnabled
    {
        get => _runButtonEnabled;
        private set => SetProperty(ref _runButtonEnabled, value);
    }

    public bool ResetButtonEnabled
    {
        get => _resetButtonEnabled;
        private set => SetProperty(ref _resetButtonEnabled, value);
    }

    public bool MapSelectorEnabled
    {
        get => _mapSelectorEnabled;
        private set => SetProperty(ref _mapSelectorEnabled, value);
    }

    public bool DeviceSelectorEnabled
    {
        get => _deviceSelectorEnabled;
        private set => SetProperty(ref _deviceSelectorEnabled, value);
    }

    public bool BaudSelectorEnabled
    {
        get => _baudSelectorEnabled;
        private set => SetProperty(ref _baudSelectorEnabled, value);
    }

    public bool UsbButtonEnabled
    {
        get => _usbButtonEnabled;
        private set => SetProperty(ref _usbButtonEnabled, value);
    }

    public bool NavigationButtonEnabled
    {
        get => _navigationButtonEnabled;
        private set => SetProperty(ref _navigationButtonEnabled, value);
    }

    public bool ManualCommandsEnabled
    {
        get => _manualCommandsEnabled;
        private set => SetProperty(ref _manualCommandsEnabled, value);
    }

    public bool CleanupButtonEnabled
    {
        get => _cleanupButtonEnabled;
        private set => SetProperty(ref _cleanupButtonEnabled, value);
    }

    public string CleanupButtonText
    {
        get => _cleanupButtonText;
        private set => SetProperty(ref _cleanupButtonText, value);
    }

    public Color CleanupButtonColor
    {
        get => _cleanupButtonColor;
        private set => SetProperty(ref _cleanupButtonColor, value);
    }

    public string RunButtonText
    {
        get => _runButtonText;
        private set => SetProperty(ref _runButtonText, value);
    }

    public string UsbButtonText
    {
        get => _usbButtonText;
        private set => SetProperty(ref _usbButtonText, value);
    }

    public string NavigationButtonText
    {
        get => _navigationButtonText;
        private set => SetProperty(ref _navigationButtonText, value);
    }

    public Color RunButtonColor
    {
        get => _runButtonColor;
        private set => SetProperty(ref _runButtonColor, value);
    }

    public Color UsbButtonColor
    {
        get => _usbButtonColor;
        private set => SetProperty(ref _usbButtonColor, value);
    }

    public Color NavigationButtonColor
    {
        get => _navigationButtonColor;
        private set => SetProperty(ref _navigationButtonColor, value);
    }

    public string PoseText
    {
        get => _poseText;
        private set => SetProperty(ref _poseText, value);
    }

    public string ScanText
    {
        get => _scanText;
        private set => SetProperty(ref _scanText, value);
    }

    public string QualityText
    {
        get => _qualityText;
        private set => SetProperty(ref _qualityText, value);
    }

    public string InputStatusText
    {
        get => _inputStatusText;
        private set => SetProperty(ref _inputStatusText, value);
    }

    public MapOption? SelectedMap
    {
        get => _selectedMap;
        set
        {
            if (!SetProperty(ref _selectedMap, value) || _suppressMapSelection || !_initialized)
            {
                return;
            }

            ChangeMap(value);
        }
    }

    public DeviceOption? SelectedDevice
    {
        get => _selectedDevice;
        set => SetProperty(ref _selectedDevice, value);
    }

    public string SelectedBaud
    {
        get => _selectedBaud;
        set => SetProperty(ref _selectedBaud, value);
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        var dispatcher = Application.Current?.Dispatcher ?? Dispatcher.GetForCurrentThread()
            ?? throw new InvalidOperationException("Dispatcher da interface indisponível.");
        _timer = dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(SimulationIntervalMilliseconds);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => AdvanceSimulation();

        _animationTimer = dispatcher.CreateTimer();
        _animationTimer.Interval = TimeSpan.FromMilliseconds(16);
        _animationTimer.IsRepeating = true;
        _animationTimer.Tick += (_, _) => UpdateAnimation();

        _suppressControllerEvents = true;
        await _controller.LoadInitialMapAsync();
        _suppressControllerEvents = false;
        RefreshAfterDirectChange();
        await RefreshDevicesAsync();
    }

    public void OnAppearing()
    {
        _isForeground = true;
        UpdateScreenAwake();
        if (_initialized)
        {
            _ = RefreshDevicesAsync();
        }
    }

    public void OnBackground()
    {
        var wasRunning = _animationTimer?.IsRunning == true;
        _isForeground = false;
        _simulationGeneration++;
        _controller.SetExternalInputPaused(true);
        _timer?.Stop();
        _animationTimer?.Stop();
        _animationClock.Stop();
        if (_controller.Navigator.IsActive)
        {
            _controller.StopNavigation();
        }

        if (wasRunning)
        {
            _runPaused = _controller.Simulator.IsCleaning || !_runCompleted;
        }

        UpdateRunButton();
        UpdateScreenAwake();
    }

    public void OnForeground()
    {
        _isForeground = true;
        _controller.SetExternalInputPaused(false);
        UpdateScreenAwake();
        if (_initialized)
        {
            _ = RefreshDevicesAsync();
        }
    }

    public void Dispose()
    {
        _controller.StateChanged -= OnControllerStateChanged;
        _controller.NotificationRequested -= OnNotificationRequested;
        WeakReferenceMessenger.Default.Unregister<UsbDevicesChangedMessage>(this);
        _timer?.Stop();
        _animationTimer?.Stop();
        _screenAwake.SetAwake(false);
        _controller.Dispose();
        _dialogLock.Dispose();
    }

    private void ToggleSimulation()
    {
        if (_controller.IsUsbConnected || _animationTimer is null || _timer is null)
        {
            return;
        }

        if (_animationTimer.IsRunning)
        {
            _timer.Stop();
            _animationTimer.Stop();
            UpdateAnimation();
            if (!RunButtonEnabled)
            {
                UpdateRunButton();
                return;
            }

            _animationClock.Stop();
            _runPaused = true;
            UpdateRunButton();
            UpdateScreenAwake();
            return;
        }

        if (_animationStart != _animationTarget &&
            _animationClock.Elapsed.TotalMilliseconds < SimulationIntervalMilliseconds)
        {
            _animationClock.Start();
        }

        if (!_completionPending && !_cleanupCompletionPending)
        {
            _timer.Start();
        }

        _animationTimer.Start();
        _runPaused = false;
        UpdateRunButton();
        UpdateScreenAwake();
    }

    private void ResetSimulation()
    {
        if (_controller.IsUsbConnected)
        {
            return;
        }

        StopSimulation();
        _suppressControllerEvents = true;
        _controller.ResetSimulation();
        _suppressControllerEvents = false;
        RefreshAfterDirectChange();
    }

    private void ChangeMap(MapOption? option)
    {
        if (option is null || _controller.IsUsbConnected || option.Map == _controller.Simulator.CurrentMap || _changingMap)
        {
            RevertMapSelection();
            return;
        }

        _ = ChangeMapAsync(option);
    }

    private async Task ChangeMapAsync(MapOption option)
    {
        _changingMap = true;
        UpdateControlStates();
        try
        {
            StopSimulation();
            _suppressControllerEvents = true;
            bool changed;
            try
            {
                changed = await _controller.ChangeMapAsync(option.Map);
            }
            finally
            {
                _suppressControllerEvents = false;
            }

            if (!changed)
            {
                RevertMapSelection();
            }

            RefreshAfterDirectChange();
        }
        finally
        {
            _changingMap = false;
            UpdateControlStates();
        }
    }

    private void RevertMapSelection()
    {
        _suppressMapSelection = true;
        _selectedMap = MapOptions.FirstOrDefault(option => option.Map == _controller.Simulator.CurrentMap) ?? MapOptions[0];
        OnPropertyChanged(nameof(SelectedMap));
        _suppressMapSelection = false;
    }

    private void AdvanceSimulation()
    {
        if (_stepInProgress || _timer is null || _controller.IsUsbConnected)
        {
            return;
        }

        _stepInProgress = true;
        var generation = _simulationGeneration;
        if (_controller.Simulator.IsCleaning)
        {
            _ = RunCleanupStepAsync(generation);
        }
        else
        {
            _ = RunSimulationStepAsync(generation);
        }
    }

    private async Task RunSimulationStepAsync(int generation)
    {
        bool completed;
        try
        {
            completed = await _controller.StepSimulationAsync();
        }
        catch (InvalidOperationException)
        {
            completed = false;
        }
        finally
        {
            _stepInProgress = false;
        }

        if (generation != _simulationGeneration || _controller.IsUsbConnected)
        {
            return;
        }

        _animationStart = _robotPose;
        _animationTarget = _controller.Simulator.EstimatedPose;
        _animationClock.Restart();
        if (completed)
        {
            _timer?.Stop();
            _completionPending = true;
        }

        UpdateRunButton();
    }

    private async Task RunCleanupStepAsync(int generation)
    {
        bool completed;
        try
        {
            completed = await _controller.StepCleanupAsync();
        }
        catch (InvalidOperationException)
        {
            completed = false;
        }
        finally
        {
            _stepInProgress = false;
        }

        if (generation != _simulationGeneration || _controller.IsUsbConnected)
        {
            return;
        }

        _animationStart = _robotPose;
        _animationTarget = _controller.Simulator.EstimatedPose;
        _animationClock.Restart();
        if (completed)
        {
            _timer?.Stop();
            _cleanupCompletionPending = true;
        }

        UpdateRunButton();
    }

    private void UpdateAnimation()
    {
        if (!_animationClock.IsRunning)
        {
            return;
        }

        var progress = Math.Min(1, _animationClock.Elapsed.TotalMilliseconds / SimulationIntervalMilliseconds);
        _robotPose = InterpolatePose(_animationStart, _animationTarget, progress);
        RobotPoseChanged?.Invoke(_robotPose);
        if (progress >= 1)
        {
            _animationClock.Stop();
        }

        var now = Environment.TickCount64;
        if (progress >= 1 || now - _lastPoseTextTimestamp >= PoseTextIntervalMilliseconds)
        {
            _lastPoseTextTimestamp = now;
            UpdatePoseText();
        }
        if (progress >= 1 && _completionPending)
        {
            _completionPending = false;
            _runCompleted = true;
            _animationTimer?.Stop();
            UpdateRunButton();
            UpdateControlStates();
            UpdateScreenAwake();
            _ = ShowNotificationAsync("SLAM", "Mapeamento concluído.");
        }
        else if (progress >= 1 && _cleanupCompletionPending)
        {
            _cleanupCompletionPending = false;
            _animationTimer?.Stop();
            _runPaused = false;
            UpdateRunButton();
            UpdateControlStates();
            UpdateScreenAwake();
            _ = ShowNotificationAsync("Limpeza", "Limpeza concluída: robô de volta ao ponto de origem.");
        }
    }

    private async Task ToggleUsbAsync()
    {
        if (_isConnecting)
        {
            return;
        }

        if (_controller.IsUsbConnected)
        {
            _controller.DisconnectUsb(resetSimulation: true);
            return;
        }

        if (SelectedDevice is null)
        {
            await _dialogs.ShowAlertAsync(
                "Entrada LIDAR",
                "Nenhum dispositivo USB compatível foi encontrado. Conecte o ESP32 via OTG e atualize a lista.");
            return;
        }

        if (!int.TryParse(SelectedBaud, out var baudRate))
        {
            await _dialogs.ShowAlertAsync("Entrada LIDAR", "Selecione uma velocidade serial válida.");
            return;
        }

        _isConnecting = true;
        UpdateControlStates();
        try
        {
            var connected = await _controller.ConnectAsync(SelectedDevice.Info, baudRate);
            if (connected)
            {
                StopSimulation();
                RefreshAfterDirectChange();
            }
        }
        finally
        {
            _isConnecting = false;
            UpdateControlStates();
        }
    }

    private void ToggleNavigation()
    {
        if (!_controller.IsUsbConnected)
        {
            return;
        }

        if (_controller.Navigator.IsActive)
        {
            _controller.StopNavigation();
        }
        else
        {
            _controller.StartNavigation();
        }
    }

    private async Task ToggleCleanupAsync()
    {
        if (_controller.IsUsbConnected || _startingCleanup)
        {
            return;
        }

        if (_controller.Simulator.IsCleaning)
        {
            _controller.StopCleanup();
            _timer?.Stop();
            _animationTimer?.Stop();
            _animationClock.Reset();
            _cleanupCompletionPending = false;
            _runPaused = false;
            RefreshScene(resetHistory: false, setRobotPose: true);
            UpdateControlStates();
            UpdateScreenAwake();
            return;
        }

        if (!_controller.Simulator.IsComplete || _completionPending || _cleanupCompletionPending)
        {
            return;
        }

        _startingCleanup = true;
        UpdateControlStates();
        try
        {
            if (!await _controller.StartCleanupAsync())
            {
                return;
            }

            _runPaused = false;
            _animationStart = _robotPose;
            _animationTarget = _controller.Simulator.EstimatedPose;
            _animationClock.Restart();
            _timer?.Start();
            _animationTimer?.Start();
            UpdateRunButton();
            UpdateScreenAwake();
        }
        finally
        {
            _startingCleanup = false;
            UpdateControlStates();
        }
    }

    private void SendManualCommand(string? command)
    {
        var robotCommand = command switch
        {
            "Forward" => RobotCommand.Forward,
            "TurnLeft" => RobotCommand.TurnLeft,
            "TurnRight" => RobotCommand.TurnRight,
            "Back" => RobotCommand.Back,
            _ => (RobotCommand?)null
        };
        if (robotCommand is RobotCommand value)
        {
            _controller.SendManualCommand(value);
        }
    }

    private async Task RefreshDevicesAsync()
    {
        if (!_initialized || _controller.IsUsbConnected || _refreshingDevices)
        {
            return;
        }

        _refreshingDevices = true;
        try
        {
            IReadOnlyList<LidarDeviceInfo> discovered;
            try
            {
                discovered = await _controller.GetDevicesAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                await _dialogs.ShowAlertAsync("Entrada LIDAR", $"Não foi possível listar os dispositivos USB.\n\n{ex.Message}");
                return;
            }

            var selectedId = SelectedDevice?.Id ?? _controller.SerialSettings?.DeviceId;
            Devices.Clear();
            foreach (var device in discovered)
            {
                Devices.Add(new DeviceOption(device));
            }

            _selectedDevice = FindDevice(selectedId) ?? Devices.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedDevice));
        }
        finally
        {
            _refreshingDevices = false;
            UpdateControlStates();
        }
    }

    private DeviceOption? FindDevice(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var exact = Devices.FirstOrDefault(device => device.Id == id);
        if (exact is not null)
        {
            return exact;
        }

        var prefix = string.Join('|', id.Split('|').Take(2));
        return Devices.FirstOrDefault(device => device.Id.StartsWith(prefix + "|", StringComparison.Ordinal));
    }

    private void StopSimulation()
    {
        _simulationGeneration++;
        _timer?.Stop();
        _animationTimer?.Stop();
        _animationClock.Reset();
        _completionPending = false;
        _cleanupCompletionPending = false;
        _runPaused = false;
        UpdateRunButton();
        UpdateScreenAwake();
    }

    private void RefreshAfterDirectChange()
    {
        _lastUsbConnected = _controller.IsUsbConnected;
        _runCompleted = !_controller.IsUsbConnected && _controller.Simulator.IsComplete;
        _cleanupCompletionPending = false;
        RefreshScene(resetHistory: true, setRobotPose: true);
        UpdateControlStates();
    }

    private void OnControllerStateChanged()
    {
        if (_suppressControllerEvents)
        {
            return;
        }

        var connectedNow = _controller.IsUsbConnected;
        if (_lastUsbConnected && !connectedNow)
        {
            _lastUsbConnected = false;
            StopSimulation();
            RefreshScene(resetHistory: true, setRobotPose: true);
            UpdateControlStates();
            return;
        }

        _lastUsbConnected = connectedNow;
        RefreshScene(resetHistory: false, setRobotPose: !_stepInProgress);
        UpdateControlStates();
    }

    private void RefreshScene(bool resetHistory, bool setRobotPose)
    {
        var simulator = _controller.Simulator;
        var estimatedPose = simulator.EstimatedPose;
        if (setRobotPose)
        {
            _robotPose = estimatedPose;
            _animationStart = estimatedPose;
            _animationTarget = estimatedPose;
        }

        IReadOnlyList<System.Drawing.PointF> currentScan = simulator.IsLocalizationLost
            ? Array.Empty<System.Drawing.PointF>()
            : simulator.CurrentScan;
        var temporaryPoints = simulator.TemporaryPoints;
        var temporarySnapshot = new System.Drawing.PointF[temporaryPoints.Count];
        for (var i = 0; i < temporarySnapshot.Length; i++)
        {
            temporarySnapshot[i] = temporaryPoints[i];
        }

        var laserCells = simulator.LaserCells;
        var scene = new MapScene(
            simulator.WallPoints,
            simulator.WallRevision,
            temporarySnapshot,
            laserCells,
            laserCells.Count,
            currentScan,
            _robotPose,
            estimatedPose,
            simulator.CleanupPath,
            simulator.CleanupTraversedPoints);
        SceneChanged?.Invoke(scene, resetHistory);
        UpdateStatus();
    }

    private void UpdateControlStates()
    {
        var connected = _controller.IsUsbConnected;
        var navigationActive = _controller.Navigator.IsActive;
        var cleaning = _controller.Simulator.IsCleaning;
        IsSimulationControlsEnabled = !connected;
        MapSelectorEnabled = !connected && !_isConnecting && !_changingMap;
        DeviceSelectorEnabled = !connected && !_isConnecting;
        BaudSelectorEnabled = !connected && !_isConnecting;
        UsbButtonEnabled = !_isConnecting;
        ResetButtonEnabled = !connected && !_isConnecting && !_changingMap;
        NavigationButtonEnabled = connected && !_isConnecting;
        ManualCommandsEnabled = connected && !navigationActive && !_isConnecting;
        CleanupButtonEnabled = !connected && !_isConnecting && !_changingMap && !_startingCleanup &&
            (cleaning || (!_completionPending && !_cleanupCompletionPending && _controller.Simulator.IsComplete));

        UsbButtonText = connected ? "Desconectar" : "Conectar ESP32 via USB";
        UsbButtonColor = connected ? PausedColor : ActionColor;
        NavigationButtonText = navigationActive ? "Parar navegação" : "Navegação autônoma";
        NavigationButtonColor = navigationActive ? PausedColor : ActionColor;
        CleanupButtonText = cleaning ? "Parar limpeza" : "Limpeza";
        CleanupButtonColor = cleaning ? PausedColor : ActionColor;
        UpdateRunButton();
    }

    private void UpdateRunButton()
    {
        var connected = _controller.IsUsbConnected;
        var cleaning = _controller.Simulator.IsCleaning;
        var running = _animationTimer?.IsRunning == true;
        if (connected)
        {
            RunButtonEnabled = false;
            RunButtonText = "Iniciar";
            RunButtonColor = StartColor;
        }
        else if (cleaning)
        {
            RunButtonEnabled = true;
            RunButtonText = running ? "Pausar" : "Continuar";
            RunButtonColor = running ? PausedColor : StartColor;
        }
        else
        {
            RunButtonEnabled = !_runCompleted && !_isConnecting;
            RunButtonText = _runCompleted
                ? "Concluído"
                : running
                ? "Pausar"
                : _runPaused
                ? "Continuar"
                : "Iniciar";
            RunButtonColor = running ? PausedColor : StartColor;
        }

        UpdateScreenAwake();
    }

    private void UpdateStatus()
    {
        UpdatePoseText();
        var simulator = _controller.Simulator;
        ScanText = $"Varreduras: {simulator.ScanCount}   •   Mapa: {simulator.MapPoints.Count:N0} pontos";
        QualityText = simulator.IsAwaitingInitialAlignment
            ? "Aguardando canto de 90°"
            : simulator.IsLocalizationLost
            ? "Localização perdida: mapa preservado"
            : _controller.IsUsbConnected
            ? "Sem odometria"
            : double.IsNaN(simulator.LastMatchError)
            ? "Localizacao indisponivel: varredura vazia"
            : $"Erro de correspondencia: {simulator.LastMatchError:F3} m²";
        InputStatusText = _controller.InputStatus;
    }

    private void UpdatePoseText()
    {
        if (_controller.IsUsbConnected && _controller.Simulator.IsAwaitingInitialAlignment)
        {
            PoseText = "Pose inicial: aguardando canto de 90°";
            return;
        }

        PoseText = $"Pose estimada: X {_robotPose.X,5:F2} m   Y {_robotPose.Y,5:F2} m   θ {_robotPose.Theta * 180 / Math.PI,5:F1}°";
    }

    private void UpdateScreenAwake()
    {
        var active = _isForeground &&
                     (_controller.IsUsbConnected || _animationTimer?.IsRunning == true);
        if (_screenAwakeActive == active)
        {
            return;
        }

        _screenAwakeActive = active;
        _screenAwake.SetAwake(active);
    }

    private void OnNotificationRequested(SlamNotification notification) =>
        _ = ShowNotificationAsync(notification.Title, notification.Message);

    private async Task ShowNotificationAsync(string title, string message)
    {
        await _dialogLock.WaitAsync();
        try
        {
            await _dialogs.ShowAlertAsync(title, message);
        }
        finally
        {
            _dialogLock.Release();
        }
    }

    internal static Pose2D InterpolatePose(Pose2D start, Pose2D target, double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        if (progress == 1)
        {
            return target;
        }

        var angleDifference = Math.Atan2(
            Math.Sin(target.Theta - start.Theta),
            Math.Cos(target.Theta - start.Theta));
        var angle = start.Theta + angleDifference * progress;
        return new Pose2D(
            start.X + (target.X - start.X) * progress,
            start.Y + (target.Y - start.Y) * progress,
            Math.Atan2(Math.Sin(angle), Math.Cos(angle)));
    }
}

public sealed class MapOption
{
    internal MapOption(string name, SimulatedMap map)
    {
        Name = name;
        Map = map;
    }

    public string Name { get; }
    internal SimulatedMap Map { get; }

    public override string ToString() => Name;
}

public sealed class DeviceOption
{
    internal DeviceOption(LidarDeviceInfo device)
    {
        Info = device;
    }

    internal LidarDeviceInfo Info { get; }
    public string Id => Info.Id;
    public string DisplayName => Info.DisplayName;

    public override string ToString() => DisplayName;
}
