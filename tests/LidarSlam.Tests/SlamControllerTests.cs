using System.Collections.Concurrent;
using System.Text;
using LidarSlam.Core;

namespace LidarSlam.Tests;

public sealed class SlamControllerTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"lidar-slam-tests-{Guid.NewGuid():N}");

    [Fact]
    public async Task ConnectStartsExternalMappingAndPersistsDevice()
    {
        var transport = new FakeTransport();
        var service = new FakeDeviceService(transport);
        using var controller = CreateController(service);
        var stateChanges = 0;
        controller.StateChanged += () => stateChanges++;

        var connected = await controller.ConnectAsync(new LidarDeviceInfo("usb-1", "CP210x"), 115200);

        Assert.True(connected);
        Assert.True(controller.IsUsbConnected);
        Assert.True(controller.Simulator.IsAwaitingInitialAlignment);
        Assert.Contains("CP210x", controller.InputStatus, StringComparison.Ordinal);
        Assert.True(stateChanges > 0);
        Assert.Equal("usb-1", controller.SerialSettings?.DeviceId);
        Assert.Equal(115200, controller.SerialSettings?.BaudRate);

        controller.DisconnectUsb(resetSimulation: true);
        Assert.False(controller.IsUsbConnected);
        Assert.False(controller.Simulator.IsAwaitingInitialAlignment);
        Assert.Equal("Fonte: simulador", controller.InputStatus);
    }

    [Fact]
    public async Task ConnectFailureReportsNotification()
    {
        var service = new FakeDeviceService(new UnauthorizedAccessException("Permissão negada."));
        using var controller = CreateController(service);
        SlamNotification? notification = null;
        controller.NotificationRequested += value => notification = value;

        var connected = await controller.ConnectAsync(new LidarDeviceInfo("usb-1", "CP210x"), 115200);

        Assert.False(connected);
        Assert.False(controller.IsUsbConnected);
        Assert.NotNull(notification);
        Assert.Equal(SlamNotificationKind.Error, notification.Kind);
        Assert.Contains("Permissão negada", notification.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExternalScansAreAppliedOnDispatcherAndCanBePaused()
    {
        using var dispatcher = new PumpDispatcher();
        using var transport = new ScanTransport();
        using var controller = CreateController(new FakeDeviceService(transport), dispatcher);
        using var stateChanged = new ManualResetEventSlim();
        controller.StateChanged += () => stateChanged.Set();

        Assert.True(await controller.ConnectAsync(new LidarDeviceInfo("usb-1", "CP210x"), 115200));
        stateChanged.Reset();

        transport.Enqueue("350,1000\n10,2000\n");
        Assert.True(stateChanged.Wait(TimeSpan.FromSeconds(5)));
        Assert.Contains("aguardando canto de 90° (1 pontos)", controller.InputStatus, StringComparison.Ordinal);

        controller.SetExternalInputPaused(true);
        stateChanged.Reset();
        transport.Enqueue("350,1000\n10,2000\n");
        Assert.False(stateChanged.Wait(TimeSpan.FromMilliseconds(300)));

        controller.SetExternalInputPaused(false);
        transport.Enqueue("350,1000\n10,2000\n");
        Assert.True(stateChanged.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void StepAndMapChangeRefreshState()
    {
        using var controller = CreateController(new FakeDeviceService(new FakeTransport()));
        var stateChanges = 0;
        controller.StateChanged += () => stateChanges++;

        var initialScans = controller.Simulator.ScanCount;
        controller.StepSimulation();
        Assert.Equal(initialScans + 1, controller.Simulator.ScanCount);

        Assert.True(controller.ChangeMap(SimulatedMap.OpenRoom));
        Assert.Equal(SimulatedMap.OpenRoom, controller.Simulator.CurrentMap);
        Assert.True(stateChanges >= 2);
    }

    [Fact]
    public async Task AsyncStepAndMapChangeRefreshState()
    {
        using var controller = CreateController(new FakeDeviceService(new FakeTransport()));
        var stateChanges = 0;
        controller.StateChanged += () => stateChanges++;

        var initialScans = controller.Simulator.ScanCount;
        Assert.False(await controller.StepSimulationAsync());
        Assert.Equal(initialScans + 1, controller.Simulator.ScanCount);

        Assert.True(await controller.ChangeMapAsync(SimulatedMap.OpenRoom));
        Assert.Equal(SimulatedMap.OpenRoom, controller.Simulator.CurrentMap);
        Assert.True(stateChanges >= 2);
    }

    [Fact]
    public void CleanupPlanStartsAndCompletesOnCompletedMap()
    {
        using var controller = CreateController(new FakeDeviceService(new FakeTransport()));
        CompleteMap(controller.Simulator, SimulatedMap.TwoRooms);
        var stateChanges = 0;
        controller.StateChanged += () => stateChanges++;

        Assert.True(controller.StartCleanup());
        var simulator = controller.Simulator;
        Assert.True(simulator.IsCleaning);
        Assert.False(simulator.IsCleaningComplete);
        Assert.True(simulator.CleanupPath.Count >= 2);
        Assert.Equal(1, simulator.CleanupTraversedPoints);

        var completed = false;
        var steps = 0;
        while (!completed && steps < 20000)
        {
            completed = controller.StepCleanup();
            steps++;
        }

        Assert.True(completed);
        Assert.True(simulator.IsCleaningComplete);
        Assert.False(simulator.IsCleaning);
        Assert.Equal(simulator.CleanupPath.Count, simulator.CleanupTraversedPoints);
        Assert.True(stateChanges >= 2);
    }

    [Fact]
    public async Task AsyncCleanupCanBeStartedAndStopped()
    {
        using var controller = CreateController(new FakeDeviceService(new FakeTransport()));
        CompleteMap(controller.Simulator, SimulatedMap.TwoRooms);

        Assert.True(await controller.StartCleanupAsync());
        var simulator = controller.Simulator;
        Assert.True(simulator.IsCleaning);
        Assert.False(await controller.StepCleanupAsync());
        var traversed = simulator.CleanupTraversedPoints;
        Assert.True(traversed >= 1);
        controller.StopCleanup();
        Assert.False(simulator.IsCleaning);
        Assert.False(simulator.IsCleaningComplete);
        Assert.Equal(traversed, simulator.CleanupTraversedPoints);
    }

    private static void CompleteMap(SlamSimulator simulator, SimulatedMap map)
    {
        simulator.LoadMap(map);
        var steps = 0;
        while (!simulator.IsComplete && steps < 4000)
        {
            simulator.Step();
            steps++;
        }

        Assert.True(simulator.IsComplete);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private SlamController CreateController(ILidarDeviceService service) =>
        CreateController(service, new InlineDispatcher());

    private SlamController CreateController(ILidarDeviceService service, IUiDispatcher dispatcher) =>
        new(
            new MapStorage(Path.Combine(_directory, "maps")),
            new SerialSettingsStorage(_directory),
            service,
            dispatcher);

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }

    private sealed class PumpDispatcher : IUiDispatcher, IDisposable
    {
        private readonly BlockingCollection<Action> _actions = [];
        private readonly Thread _thread;

        public PumpDispatcher()
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Teste UI" };
            _thread.Start();
        }

        public void Post(Action action)
        {
            try
            {
                _actions.Add(action);
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void Dispose()
        {
            _actions.CompleteAdding();
            _thread.Join();
            _actions.Dispose();
        }

        private void Run()
        {
            foreach (var action in _actions.GetConsumingEnumerable())
            {
                action();
            }
        }
    }

    private sealed class ScanTransport : ILidarTransport
    {
        private readonly Queue<byte[]> _chunks = new();
        private readonly object _sync = new();
        private readonly AutoResetEvent _available = new(false);
        private readonly MemoryStream _written = new();

        public event Action? Disconnected
        {
            add { }
            remove { }
        }

        public void Enqueue(string text)
        {
            lock (_sync)
            {
                _chunks.Enqueue(Encoding.ASCII.GetBytes(text));
            }

            _available.Set();
        }

        public int Read(byte[] buffer, int timeoutMilliseconds)
        {
            _available.WaitOne(Math.Min(timeoutMilliseconds, 20));
            lock (_sync)
            {
                if (_chunks.Count == 0)
                {
                    return 0;
                }

                var chunk = _chunks.Dequeue();
                Array.Copy(chunk, buffer, chunk.Length);
                return chunk.Length;
            }
        }

        public void Write(ReadOnlySpan<byte> data)
        {
            lock (_sync)
            {
                _written.Write(data);
            }
        }

        public void Dispose() => _available.Dispose();
    }

    private sealed class FakeDeviceService : ILidarDeviceService
    {
        private readonly ILidarTransport? _transport;
        private readonly Exception? _error;

        public FakeDeviceService(ILidarTransport transport) => _transport = transport;
        public FakeDeviceService(Exception error) => _error = error;

        public Task<IReadOnlyList<LidarDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LidarDeviceInfo>>([]);

        public Task<ILidarTransport> OpenAsync(
            LidarDeviceInfo device,
            int baudRate,
            CancellationToken cancellationToken = default) =>
            _error is not null ? Task.FromException<ILidarTransport>(_error) : Task.FromResult(_transport!);
    }

    private sealed class FakeTransport : ILidarTransport
    {
        public event Action? Disconnected
        {
            add { }
            remove { }
        }

        public int Read(byte[] buffer, int timeoutMilliseconds)
        {
            Thread.Sleep(Math.Min(timeoutMilliseconds, 10));
            return 0;
        }

        public void Write(ReadOnlySpan<byte> data)
        {
        }

        public void Dispose()
        {
        }
    }
}
