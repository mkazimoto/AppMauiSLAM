using LidarSlam.Core;

namespace LidarSlam.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"lidar-storage-tests-{Guid.NewGuid():N}");

    [Fact]
    public void SerialSettingsRoundTrip()
    {
        var storage = new SerialSettingsStorage(_directory);
        storage.Save(new SerialSettings("10C4|EA60|usb-1|0", 460800));

        var loaded = storage.Load();

        Assert.NotNull(loaded);
        Assert.Equal("10C4|EA60|usb-1|0", loaded.DeviceId);
        Assert.Equal(460800, loaded.BaudRate);
    }

    [Fact]
    public void MapStorageKeepsPascalCaseJsonAndDefaultsMissingTemporaryCells()
    {
        Directory.CreateDirectory(_directory);
        var map = new SavedMap
        {
            Version = MapStorage.CurrentVersion,
            Environment = SimulatedMap.TwoRooms,
            Pose = new Pose2D(0, 0, 0),
            WallCells = [0],
            TemporaryCells = [],
            LaserCells = [],
            Scan = [],
            ScanCount = 1,
            MatchError = null
        };
        var storage = new MapStorage(_directory);
        storage.Save(map);
        var path = Path.Combine(_directory, "dois-comodos.json");
        var json = File.ReadAllText(path);
        Assert.Contains("\"Version\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"version\"", json, StringComparison.Ordinal);

        File.WriteAllText(path, json.Replace("\"TemporaryCells\":[],", string.Empty, StringComparison.Ordinal));
        var loaded = storage.Load(SimulatedMap.TwoRooms);

        Assert.NotNull(loaded);
        Assert.Empty(loaded.TemporaryCells);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
