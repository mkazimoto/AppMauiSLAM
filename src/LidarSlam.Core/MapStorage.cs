using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LidarSlam.Core;

internal sealed class MapStorage
{
    internal const int CurrentVersion = 3;
    private const int LegacyGridWidth = 281;
    private const int LegacyGridHeight = 241;
    private const long MaxFileSize = 5 * 1024 * 1024;
    private readonly string _directory;

    public MapStorage(string directory)
    {
        _directory = directory;
    }

    public void Save(SavedMap map)
    {
        if (map.Version != CurrentVersion)
        {
            throw new InvalidDataException("A versão do mapa não é compatível com a gravação.");
        }

        Validate(map, map.Environment);
        var path = GetPath(map.Environment);
        Directory.CreateDirectory(_directory);
        var temporaryPath = Path.Combine(_directory, $"{Guid.NewGuid():N}.tmp");
        var temporaryCreated = false;
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temporaryCreated = true;
                JsonSerializer.Serialize(stream, map, SlamJsonContext.Default.SavedMap);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
            temporaryCreated = false;
        }
        finally
        {
            if (temporaryCreated)
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public SavedMap? Load(SimulatedMap map)
    {
        var path = GetPath(map);
        try
        {
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
            if (stream.Length > MaxFileSize)
            {
                throw new InvalidDataException("O arquivo do mapa é muito grande.");
            }

            var saved = JsonSerializer.Deserialize(stream, SlamJsonContext.Default.SavedMap)
                ?? throw new InvalidDataException("O arquivo do mapa está vazio.");
            if (saved.TemporaryCells is null)
            {
                saved = saved with { TemporaryCells = [] };
            }

            Validate(saved, map);
            return saved.Version switch
            {
                1 => UpgradeLegacyMap(saved),
                2 => UpgradeVersion2Map(saved),
                _ => saved
            };
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void Delete(SimulatedMap map)
    {
        try
        {
            File.Delete(GetPath(map));
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private string GetPath(SimulatedMap map)
    {
        var fileName = map switch
        {
            SimulatedMap.TwoRooms => "dois-comodos.json",
            SimulatedMap.OpenRoom => "sala-aberta.json",
            SimulatedMap.IslandRoom => "sala-com-ilha.json",
            SimulatedMap.CorridorRooms => "corredor-central.json",
            SimulatedMap.Maze => "labirinto.json",
            _ => throw new ArgumentOutOfRangeException(nameof(map))
        };
        return Path.Combine(_directory, fileName);
    }

    private static void Validate(SavedMap saved, SimulatedMap expectedMap)
    {
        var cellCount = saved.Version == 1
            ? LegacyGridWidth * LegacyGridHeight
            : SlamSimulator.GridWidth * SlamSimulator.GridHeight;
        if ((saved.Version != 1 && saved.Version != 2 && saved.Version != CurrentVersion) ||
            saved.Environment != expectedMap ||
            saved.WallCells is null || saved.TemporaryCells is null || saved.LaserCells is null || saved.Scan is null ||
            saved.WallCells.Length > cellCount || saved.TemporaryCells.Length > cellCount ||
            saved.LaserCells.Length > cellCount ||
            saved.Scan.Length > 180 || saved.ScanCount < 1 ||
            !double.IsFinite(saved.Pose.X) || !double.IsFinite(saved.Pose.Y) || !double.IsFinite(saved.Pose.Theta) ||
            saved.Pose.X < SlamSimulator.GridOriginX ||
            saved.Pose.X > SlamSimulator.GridOriginX + (SlamSimulator.GridWidth - 1) * SlamSimulator.GridResolution ||
            saved.Pose.Y < SlamSimulator.GridOriginY ||
            saved.Pose.Y > SlamSimulator.GridOriginY + (SlamSimulator.GridHeight - 1) * SlamSimulator.GridResolution ||
            Math.Abs(saved.Pose.Theta) > Math.PI ||
            (saved.MatchError is double error && (!double.IsFinite(error) || error < 0)) ||
            !ValidScan(saved.Scan))
        {
            throw new InvalidDataException("O arquivo do mapa contém dados inválidos ou incompatíveis.");
        }

        var stamps = ArrayPool<byte>.Shared.Rent(cellCount);
        try
        {
            Array.Clear(stamps, 0, cellCount);
            if (!ValidCells(saved.WallCells, cellCount, stamps, WallStamp) ||
                !ValidCells(saved.TemporaryCells, cellCount, stamps, TemporaryStamp) ||
                !ValidCells(saved.LaserCells, cellCount, stamps, LaserStamp))
            {
                throw new InvalidDataException("O arquivo do mapa contém dados inválidos ou incompatíveis.");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(stamps);
        }
    }

    private const byte WallStamp = 1;
    private const byte TemporaryStamp = 2;
    private const byte LaserStamp = 3;

    private static bool ValidScan(SavedPoint[] scan)
    {
        foreach (var point in scan)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) ||
                Math.Abs(point.X) > 7.5f || Math.Abs(point.Y) > 7.5f)
            {
                return false;
            }
        }

        return true;
    }

    private static SavedMap UpgradeLegacyMap(SavedMap saved)
    {
        var walls = saved.WallCells.Select(ConvertLegacyCell).ToArray();
        var laser = new List<int>(saved.LaserCells.Length * 4);
        foreach (var oldIndex in saved.LaserCells)
        {
            var x = oldIndex % LegacyGridWidth * 2;
            var y = oldIndex / LegacyGridWidth * 2;
            for (var dy = 0; dy <= 1 && y + dy < SlamSimulator.GridHeight; dy++)
            {
                for (var dx = 0; dx <= 1 && x + dx < SlamSimulator.GridWidth; dx++)
                {
                    laser.Add((y + dy) * SlamSimulator.GridWidth + x + dx);
                }
            }
        }

        return saved with
        {
            Version = CurrentVersion,
            WallCells = walls,
            TemporaryCells = [],
            LaserCells = laser.ToArray()
        };
    }

    private static SavedMap UpgradeVersion2Map(SavedMap saved) =>
        saved with { Version = CurrentVersion, TemporaryCells = [] };

    private static int ConvertLegacyCell(int index) =>
        index / LegacyGridWidth * 2 * SlamSimulator.GridWidth + index % LegacyGridWidth * 2;

    private static bool ValidCells(int[] cells, int cellCount, byte[] stamps, byte stamp)
    {
        foreach (var cell in cells)
        {
            if (cell < 0 || cell >= cellCount)
            {
                return false;
            }

            var existing = stamps[cell];
            if (existing == stamp || (stamp == TemporaryStamp && existing == WallStamp))
            {
                return false;
            }

            stamps[cell] = stamp;
        }

        return true;
    }
}

internal sealed record SavedMap
{
    public required int Version { get; init; }
    public required SimulatedMap Environment { get; init; }
    public required Pose2D Pose { get; init; }
    [JsonConverter(typeof(IntArrayJsonConverter))]
    public required int[] WallCells { get; init; }
    [JsonConverter(typeof(IntArrayJsonConverter))]
    public int[] TemporaryCells { get; init; } = [];
    [JsonConverter(typeof(IntArrayJsonConverter))]
    public required int[] LaserCells { get; init; }
    public required SavedPoint[] Scan { get; init; }
    public required int ScanCount { get; init; }
    public required double? MatchError { get; init; }
}

internal sealed class IntArrayJsonConverter : JsonConverter<int[]>
{
    public override int[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Esperado um array de inteiros.");
        }

        var buffer = ArrayPool<int>.Shared.Rent(1024);
        var count = 0;
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    var result = new int[count];
                    Array.Copy(buffer, result, count);
                    return result;
                }

                if (count == buffer.Length)
                {
                    var next = ArrayPool<int>.Shared.Rent(buffer.Length * 2);
                    Array.Copy(buffer, next, count);
                    ArrayPool<int>.Shared.Return(buffer);
                    buffer = next;
                }

                buffer[count++] = reader.GetInt32();
            }

            throw new JsonException("Array de inteiros incompleto.");
        }
        finally
        {
            ArrayPool<int>.Shared.Return(buffer);
        }
    }

    public override void Write(Utf8JsonWriter writer, int[] value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value)
        {
            writer.WriteNumberValue(item);
        }

        writer.WriteEndArray();
    }
}

internal readonly record struct SavedPoint(float X, float Y);
