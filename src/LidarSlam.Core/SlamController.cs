using System.Drawing;
using System.Text.Json;

namespace LidarSlam.Core;

internal enum SlamNotificationKind
{
    Information,
    Warning,
    Error
}

internal sealed record SlamNotification(string Title, string Message, SlamNotificationKind Kind);

internal sealed class SlamController : IDisposable
{
    private readonly MapStorage _storage;
    private readonly SerialSettingsStorage _serialSettingsStorage;
    private readonly ILidarDeviceService _deviceService;
    private readonly IUiDispatcher _dispatcher;
    private readonly AutonomousNavigator _navigator = new();
    private readonly object _simulationGate = new();
    private volatile Esp32LidarSession? _session;
    private IReadOnlyList<PointF>? _latestScan;
    private int _processingScans;
    private int _simulationVersion;
    private volatile bool _externalInputPaused;
    private SerialSettings? _serialSettings;

    public SlamController(
        MapStorage storage,
        SerialSettingsStorage serialSettingsStorage,
        ILidarDeviceService deviceService,
        IUiDispatcher dispatcher)
    {
        _storage = storage;
        _serialSettingsStorage = serialSettingsStorage;
        _deviceService = deviceService;
        _dispatcher = dispatcher;
        _serialSettings = _serialSettingsStorage.Load();
    }

    public event Action? StateChanged;
    public event Action<SlamNotification>? NotificationRequested;

    public SlamSimulator Simulator { get; } = new();
    public AutonomousNavigator Navigator => _navigator;
    public bool IsUsbConnected => _session is not null;
    public string? ConnectedDeviceName { get; private set; }
    public SerialSettings? SerialSettings => _serialSettings;
    public string InputStatus { get; private set; } = "Fonte: simulador";

    public void LoadInitialMap()
    {
        SavedMap? saved;
        try
        {
            saved = _storage.Load(Simulator.CurrentMap);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Notify("Não foi possível carregar o mapa salvo.", ex);
            return;
        }

        if (saved is not null)
        {
            lock (_simulationGate)
            {
                Interlocked.Increment(ref _simulationVersion);
                Simulator.RestoreMap(saved);
            }

            StateChanged?.Invoke();
        }
    }

    public async Task LoadInitialMapAsync()
    {
        var map = Simulator.CurrentMap;
        Exception? loadError = null;
        var restored = false;
        await Task.Run(() =>
        {
            SavedMap? saved;
            try
            {
                saved = _storage.Load(map);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                loadError = ex;
                return;
            }

            if (saved is null)
            {
                return;
            }

            lock (_simulationGate)
            {
                if (IsUsbConnected)
                {
                    return;
                }

                Interlocked.Increment(ref _simulationVersion);
                Simulator.RestoreMap(saved);
                restored = true;
            }
        });

        if (loadError is not null)
        {
            Notify("Não foi possível carregar o mapa salvo.", loadError);
            return;
        }

        if (restored)
        {
            StateChanged?.Invoke();
        }
    }

    public bool ResetSimulation()
    {
        if (IsUsbConnected)
        {
            return false;
        }

        Exception? deleteError = null;
        lock (_simulationGate)
        {
            Interlocked.Increment(ref _simulationVersion);
            try
            {
                _storage.Delete(Simulator.CurrentMap);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                deleteError = ex;
            }

            if (deleteError is null)
            {
                Simulator.Reset();
            }
        }

        if (deleteError is not null)
        {
            StateChanged?.Invoke();
            Notify("Não foi possível apagar o mapa salvo. O mapa atual foi mantido.", deleteError);
            return false;
        }

        StateChanged?.Invoke();
        return true;
    }

    public bool ChangeMap(SimulatedMap map)
    {
        if (IsUsbConnected || map == Simulator.CurrentMap)
        {
            return false;
        }

        SavedMap? saved;
        try
        {
            saved = _storage.Load(map);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            StateChanged?.Invoke();
            Notify("Não foi possível carregar o mapa salvo. O ambiente anterior foi mantido.", ex);
            return false;
        }

        lock (_simulationGate)
        {
            Interlocked.Increment(ref _simulationVersion);
            Simulator.LoadMap(map);
            if (saved is not null)
            {
                Simulator.RestoreMap(saved);
            }
        }

        StateChanged?.Invoke();
        return true;
    }

    public async Task<bool> ChangeMapAsync(SimulatedMap map)
    {
        if (IsUsbConnected || map == Simulator.CurrentMap)
        {
            return false;
        }

        Exception? loadError = null;
        var changed = await Task.Run(() =>
        {
            SavedMap? saved;
            try
            {
                saved = _storage.Load(map);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                loadError = ex;
                return false;
            }

            lock (_simulationGate)
            {
                if (IsUsbConnected || map == Simulator.CurrentMap)
                {
                    return false;
                }

                Interlocked.Increment(ref _simulationVersion);
                Simulator.LoadMap(map);
                if (saved is not null)
                {
                    Simulator.RestoreMap(saved);
                }

                return true;
            }
        });

        if (loadError is not null)
        {
            StateChanged?.Invoke();
            Notify("Não foi possível carregar o mapa salvo. O ambiente anterior foi mantido.", loadError);
            return false;
        }

        if (!changed)
        {
            return false;
        }

        StateChanged?.Invoke();
        return true;
    }

    public bool StepSimulation()
    {
        bool completed;
        Exception? saveError = null;
        lock (_simulationGate)
        {
            Simulator.Step();
            completed = Simulator.IsComplete;
            if (completed)
            {
                try
                {
                    _storage.Save(Simulator.CreateSavedMap());
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    saveError = ex;
                }
            }
        }

        if (saveError is not null)
        {
            Notify("Mapeamento concluído, mas não foi possível salvar o mapa.", saveError);
        }

        StateChanged?.Invoke();
        return completed;
    }

    public async Task<bool> StepSimulationAsync()
    {
        var version = Volatile.Read(ref _simulationVersion);
        var result = await Task.Run(() =>
        {
            lock (_simulationGate)
            {
                if (Volatile.Read(ref _simulationVersion) != version)
                {
                    return (Completed: false, Stale: true, SaveError: (Exception?)null);
                }

                Simulator.Step();
                if (!Simulator.IsComplete)
                {
                    return (Completed: false, Stale: false, SaveError: (Exception?)null);
                }

                Exception? saveError = null;
                try
                {
                    _storage.Save(Simulator.CreateSavedMap());
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    saveError = ex;
                }

                return (Completed: true, Stale: false, SaveError: saveError);
            }
        }).ConfigureAwait(true);

        if (result.Stale || Volatile.Read(ref _simulationVersion) != version)
        {
            return false;
        }

        if (result.SaveError is not null)
        {
            Notify("Mapeamento concluído, mas não foi possível salvar o mapa.", result.SaveError);
        }

        StateChanged?.Invoke();
        return result.Completed;
    }

    public bool StartCleanup()
    {
        if (IsUsbConnected || !Simulator.IsComplete || Simulator.IsCleaning)
        {
            return false;
        }

        lock (_simulationGate)
        {
            if (IsUsbConnected || !Simulator.IsComplete || Simulator.IsCleaning)
            {
                return false;
            }

            var plan = CoveragePathPlanner.Plan(
                Simulator.WallPoints, Simulator.TemporaryPoints, Simulator.LaserCells, Simulator.EstimatedPose);
            if (plan.Path.Count < 2)
            {
                NotifyCleanupUnavailable();
                return false;
            }

            Interlocked.Increment(ref _simulationVersion);
            Simulator.StartCleanup(plan.Path);
            InputStatus = "Simulação: limpeza pelo caminho planejado";
        }

        StateChanged?.Invoke();
        return true;
    }

    public async Task<bool> StartCleanupAsync()
    {
        if (IsUsbConnected || !Simulator.IsComplete || Simulator.IsCleaning)
        {
            return false;
        }

        var version = Volatile.Read(ref _simulationVersion);
        IReadOnlyList<PointF> wallPoints;
        IReadOnlyList<PointF> temporaryPoints;
        IReadOnlyList<int> laserCells;
        Pose2D origin;
        lock (_simulationGate)
        {
            if (IsUsbConnected || !Simulator.IsComplete || Simulator.IsCleaning)
            {
                return false;
            }

            version = Volatile.Read(ref _simulationVersion);
            wallPoints = Simulator.WallPoints.ToArray();
            temporaryPoints = Simulator.TemporaryPoints.ToArray();
            laserCells = Simulator.LaserCells.ToArray();
            origin = Simulator.EstimatedPose;
        }

        var plan = await Task.Run(() =>
            CoveragePathPlanner.Plan(wallPoints, temporaryPoints, laserCells, origin)).ConfigureAwait(true);
        if (Volatile.Read(ref _simulationVersion) != version || IsUsbConnected)
        {
            return false;
        }

        var started = false;
        lock (_simulationGate)
        {
            if (Volatile.Read(ref _simulationVersion) == version &&
                !IsUsbConnected && Simulator.IsComplete && !Simulator.IsCleaning)
            {
                if (plan.Path.Count >= 2)
                {
                    Simulator.StartCleanup(plan.Path);
                    InputStatus = "Simulação: limpeza pelo caminho planejado";
                    started = true;
                }
            }
        }

        if (started)
        {
            StateChanged?.Invoke();
        }
        else if (Volatile.Read(ref _simulationVersion) == version && !IsUsbConnected)
        {
            NotifyCleanupUnavailable();
        }

        return started;
    }

    public void StopCleanup()
    {
        var stopped = false;
        lock (_simulationGate)
        {
            if (Simulator.IsCleaning)
            {
                Interlocked.Increment(ref _simulationVersion);
                Simulator.StopCleanup();
                InputStatus = "Simulação: limpeza interrompida";
                stopped = true;
            }
        }

        if (stopped)
        {
            StateChanged?.Invoke();
        }
    }

    public bool StepCleanup()
    {
        bool completed;
        lock (_simulationGate)
        {
            Simulator.StepCleanup();
            completed = Simulator.IsCleaningComplete;
            if (completed)
            {
                InputStatus = "Simulação: limpeza concluída";
            }
        }

        StateChanged?.Invoke();
        return completed;
    }

    public async Task<bool> StepCleanupAsync()
    {
        var version = Volatile.Read(ref _simulationVersion);
        var result = await Task.Run(() =>
        {
            lock (_simulationGate)
            {
                if (Volatile.Read(ref _simulationVersion) != version || !Simulator.IsCleaning)
                {
                    return (Completed: false, Stale: true);
                }

                Simulator.StepCleanup();
                if (Simulator.IsCleaningComplete)
                {
                    InputStatus = "Simulação: limpeza concluída";
                }

                return (Completed: Simulator.IsCleaningComplete, Stale: false);
            }
        }).ConfigureAwait(true);

        if (result.Stale || Volatile.Read(ref _simulationVersion) != version)
        {
            return false;
        }

        StateChanged?.Invoke();
        return result.Completed;
    }

    public async Task<IReadOnlyList<LidarDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
        await _deviceService.GetDevicesAsync(cancellationToken);

    public async Task<bool> ConnectAsync(
        LidarDeviceInfo device,
        int baudRate,
        CancellationToken cancellationToken = default)
    {
        if (IsUsbConnected)
        {
            return false;
        }

        ILidarTransport transport;
        try
        {
            transport = await _deviceService.OpenAsync(device, baudRate, cancellationToken);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or
            OperationCanceledException or TimeoutException)
        {
            Notify($"Não foi possível abrir {device.DisplayName}.", ex, "Entrada LIDAR");
            return false;
        }

        var session = new Esp32LidarSession(transport);
        session.ScanReceived += scan => OnExternalScanReceived(session, scan);
        session.ProtocolError += message => OnSerialProtocolError(session, message);
        session.ReadError += exception => OnSerialReadError(session, exception);
        session.ConnectionLost += () => OnSerialConnectionLost(session);
        _session = session;
        _latestScan = null;
        try
        {
            session.Start();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _session = null;
            session.Dispose();
            Notify($"Não foi possível abrir {device.DisplayName}.", ex, "Entrada LIDAR");
            return false;
        }

        ConnectedDeviceName = device.DisplayName;
        lock (_simulationGate)
        {
            Interlocked.Increment(ref _simulationVersion);
            Simulator.BeginExternalMapping();
        }

        _navigator.Stop();
        InputStatus = $"USB: {device.DisplayName} conectado; aguardando varredura";
        SaveSerialSettings(new SerialSettings(device.Id, baudRate));
        StateChanged?.Invoke();
        return true;
    }

    public void DisconnectUsb(bool resetSimulation)
    {
        var session = _session;
        _session = null;
        ConnectedDeviceName = null;
        _latestScan = null;
        _navigator.Stop();
        session?.Dispose();

        InputStatus = "Fonte: simulador";
        if (resetSimulation)
        {
            lock (_simulationGate)
            {
                Interlocked.Increment(ref _simulationVersion);
                Simulator.LoadMap(Simulator.CurrentMap);
            }
        }

        StateChanged?.Invoke();
    }

    public void StartNavigation()
    {
        if (_session is null)
        {
            return;
        }

        _navigator.Start();
        InputStatus = _navigator.Status;
        StateChanged?.Invoke();
    }

    public void StopNavigation()
    {
        if (_session is null)
        {
            return;
        }

        _navigator.Stop();
        InputStatus = _navigator.Status;
        StateChanged?.Invoke();
    }

    public void SendManualCommand(RobotCommand command)
    {
        if (_session is not { } session || _navigator.IsActive)
        {
            return;
        }

        try
        {
            session.SendCommand(RobotCommandProtocol.ToWire(command));
            InputStatus = $"Comando enviado: {RobotCommandProtocol.ToWire(command)}";
        }
        catch (Exception ex) when (
            ex is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            InputStatus = $"Erro USB: {ex.Message}";
            Notify("Não foi possível enviar o comando ao ESP32.", ex, "Navegação autônoma");
        }

        StateChanged?.Invoke();
    }

    public void SetExternalInputPaused(bool paused)
    {
        _externalInputPaused = paused;
        if (paused)
        {
            _latestScan = null;
        }
    }

    public void Dispose()
    {
        var session = _session;
        _session = null;
        _navigator.Stop();
        session?.Dispose();
    }

    private void OnExternalScanReceived(Esp32LidarSession session, IReadOnlyList<PointF> scan)
    {
        if (!ReferenceEquals(session, _session) || _externalInputPaused)
        {
            return;
        }

        // Only the newest scan matters; queueing every one would freeze the UI.
        Interlocked.Exchange(ref _latestScan, scan);
        ScheduleScans(session);
    }

    private void ScheduleScans(Esp32LidarSession session)
    {
        if (!ReferenceEquals(session, _session) ||
            _externalInputPaused ||
            Interlocked.CompareExchange(ref _processingScans, 1, 0) != 0)
        {
            return;
        }

        _ = ProcessScansAsync(session);
    }

    private async Task ProcessScansAsync(Esp32LidarSession session)
    {
        try
        {
            while (!_externalInputPaused &&
                   ReferenceEquals(session, _session) &&
                   Interlocked.Exchange(ref _latestScan, null) is { } scan)
            {
                bool applied;
                try
                {
                    applied = await Task.Run(() =>
                    {
                        var located = Simulator.LocateScan(scan);
                        if (!ReferenceEquals(session, _session) || _externalInputPaused)
                        {
                            return false;
                        }

                        lock (_simulationGate)
                        {
                            if (!ReferenceEquals(session, _session) || _externalInputPaused)
                            {
                                return false;
                            }

                            Simulator.ApplyScan(located);
                            return true;
                        }
                    }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _dispatcher.Post(() =>
                    {
                        if (ReferenceEquals(session, _session))
                        {
                            InputStatus = $"Erro ao processar varredura: {ex.Message}";
                            StateChanged?.Invoke();
                        }
                    });
                    return;
                }

                if (!applied)
                {
                    continue;
                }

                await NotifyScanAppliedAsync(session, scan).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _processingScans, 0);
            if (!_externalInputPaused &&
                _session is { } current &&
                Volatile.Read(ref _latestScan) is not null)
            {
                ScheduleScans(current);
            }
        }
    }

    private Task NotifyScanAppliedAsync(Esp32LidarSession session, IReadOnlyList<PointF> scan)
    {
        var notified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            try
            {
                if (!ReferenceEquals(session, _session) || _externalInputPaused)
                {
                    return;
                }

                if (_navigator.IsActive)
                {
                    // Navigation updates the status and raises StateChanged once for the scan.
                    UpdateAutonomousNavigation(session);
                    return;
                }

                InputStatus = Simulator.IsAwaitingInitialAlignment
                    ? $"USB: aguardando canto de 90° ({scan.Count} pontos)"
                    : Simulator.IsLocalizationLost
                    ? $"USB: varredura ignorada ({scan.Count} pontos)"
                    : $"USB: varredura recebida ({scan.Count} pontos)";
                StateChanged?.Invoke();
            }
            finally
            {
                notified.TrySetResult();
            }
        });
        return notified.Task;
    }

    private void UpdateAutonomousNavigation(Esp32LidarSession session)
    {
        var wasActive = _navigator.IsActive;
        var command = _navigator.Update(new NavigationInput(
            Simulator.EstimatedPose,
            Simulator.CurrentScan,
            Simulator.MapPoints,
            Simulator.LaserCells,
            Simulator.IsAwaitingInitialAlignment,
            Simulator.IsLocalizationLost));
        InputStatus = _navigator.Status;
        if (command is RobotCommand robotCommand)
        {
            try
            {
                session.SendCommand(RobotCommandProtocol.ToWire(robotCommand));
            }
            catch (Exception ex) when (
                ex is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
            {
                _navigator.Stop();
                InputStatus = $"Erro USB: {ex.Message}";
                StateChanged?.Invoke();
                Notify("Não foi possível enviar o comando ao ESP32.", ex, "Navegação autônoma");
                return;
            }
        }

        StateChanged?.Invoke();
        if (wasActive && !_navigator.IsActive)
        {
            NotificationRequested?.Invoke(new SlamNotification(
                "Navegação autônoma",
                _navigator.Status + ".",
                _navigator.Phase == NavigationPhase.Completed
                    ? SlamNotificationKind.Information
                    : SlamNotificationKind.Warning));
        }
    }

    private void OnSerialProtocolError(Esp32LidarSession session, string message)
    {
        _dispatcher.Post(() =>
        {
            if (ReferenceEquals(session, _session))
            {
                InputStatus = $"Formato ESP32 inválido: {message}";
                StateChanged?.Invoke();
            }
        });
    }

    private void OnSerialReadError(Esp32LidarSession session, Exception exception)
    {
        _dispatcher.Post(() =>
        {
            if (ReferenceEquals(session, _session))
            {
                InputStatus = $"Erro USB: {exception.Message}";
                StateChanged?.Invoke();
            }
        });
    }

    private void OnSerialConnectionLost(Esp32LidarSession session)
    {
        _dispatcher.Post(() =>
        {
            if (!ReferenceEquals(session, _session))
            {
                return;
            }

            DisconnectUsb(resetSimulation: true);
            NotificationRequested?.Invoke(new SlamNotification(
                "Conexão USB",
                "O dispositivo USB foi desconectado.",
                SlamNotificationKind.Warning));
        });
    }

    private void SaveSerialSettings(SerialSettings settings)
    {
        try
        {
            _serialSettingsStorage.Save(settings);
            _serialSettings = settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            NotificationRequested?.Invoke(new SlamNotification(
                "Entrada LIDAR",
                $"Conectado, mas não foi possível salvar o último dispositivo e a velocidade.\n\n{ex.Message}",
                SlamNotificationKind.Warning));
        }
    }

    private void Notify(string message, Exception exception, string title = "SLAM") =>
        NotificationRequested?.Invoke(new SlamNotification(
            title,
            $"{message}\n\n{exception.Message}",
            SlamNotificationKind.Error));

    private void NotifyCleanupUnavailable() =>
        NotificationRequested?.Invoke(new SlamNotification(
            "Limpeza",
            "Não foi possível planejar a limpeza: não há área livre alcançável no mapa.",
            SlamNotificationKind.Warning));
}
