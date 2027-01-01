using System.Drawing;
using LidarSlam.Core;

namespace LidarSlam.Tests;

public sealed class LidarScanParserTests
{
    [Fact]
    public void ProducesScanWhenAngleWrapsPastNorth()
    {
        var parser = new LidarScanParser();
        var scans = new List<IReadOnlyList<PointF>>();
        parser.ScanCompleted += scans.Add;

        parser.Process("350,1000\n10,2000\n".AsSpan());

        var scan = Assert.Single(scans);
        var point = Assert.Single(scan);
        Assert.Equal(Math.Cos(350 * Math.PI / 180), point.X, 4);
        Assert.Equal(Math.Sin(350 * Math.PI / 180), point.Y, 4);
    }

    [Fact]
    public void AcceptsColonDelimiterAndIgnoresOutOfRangeDistances()
    {
        var parser = new LidarScanParser();
        var scans = new List<IReadOnlyList<PointF>>();
        var errors = new List<string>();
        parser.ScanCompleted += scans.Add;
        parser.ProtocolError += errors.Add;

        parser.Process("10:1000\n20,0\n30,6501\n40,2000\n350,1000\n".AsSpan());

        Assert.Empty(errors);
        var scan = Assert.Single(scans);
        Assert.Equal(2, scan.Count);
        Assert.Equal(1.0, Math.Sqrt(scan[0].X * scan[0].X + scan[0].Y * scan[0].Y), 3);
        Assert.Equal(2.0, Math.Sqrt(scan[1].X * scan[1].X + scan[1].Y * scan[1].Y), 3);
    }

    [Fact]
    public void ReportsMalformedAndOutOfRangeAngles()
    {
        var parser = new LidarScanParser();
        var errors = new List<string>();
        parser.ProtocolError += errors.Add;

        parser.Process("360,1000\n-1,1000\nabc,1000\n10\n".AsSpan());

        Assert.Equal(4, errors.Count);
    }

    [Fact]
    public void DiscardsOverlongLineAndResumesOnNextLine()
    {
        var parser = new LidarScanParser();
        var scans = new List<IReadOnlyList<PointF>>();
        var errors = new List<string>();
        parser.ScanCompleted += scans.Add;
        parser.ProtocolError += errors.Add;

        var input = new string('a', 257) + "\n10,1000\n350,1000\n";
        parser.Process(input.AsSpan());

        Assert.Single(errors);
        Assert.Contains("256", errors[0], StringComparison.Ordinal);
        var scan = Assert.Single(scans);
        Assert.Single(scan);
    }

    [Fact]
    public void IgnoresSerialNoiseAndWhitespaceAroundFields()
    {
        var parser = new LidarScanParser();
        var scans = new List<IReadOnlyList<PointF>>();
        var errors = new List<string>();
        parser.ScanCompleted += scans.Add;
        parser.ProtocolError += errors.Add;

        parser.Process("\u00003:863417\u0000\n10: 1000\n20 ,2000\n350,1000\n".AsSpan());

        Assert.Empty(errors);
        var scan = Assert.Single(scans);
        Assert.Equal(2, scan.Count);
    }

    [Fact]
    public void EscapesInvisibleCharactersInProtocolErrors()
    {
        var parser = new LidarScanParser();
        var errors = new List<string>();
        parser.ProtocolError += errors.Add;

        parser.Process("3\u200B:1000\n".AsSpan());

        var error = Assert.Single(errors);
        Assert.Contains("3\\u200B:1000", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TruncatesLongLinesInProtocolErrors()
    {
        var parser = new LidarScanParser();
        var errors = new List<string>();
        parser.ProtocolError += errors.Add;
        var line = string.Concat(Enumerable.Repeat("113641911241", 8));

        parser.Process((line + "\n").AsSpan());

        var error = Assert.Single(errors);
        Assert.StartsWith($"'{line[..60]}…' (esperado", error, StringComparison.Ordinal);
    }
}
