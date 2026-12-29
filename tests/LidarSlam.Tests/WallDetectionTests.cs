using System.Drawing;
using LidarSlam.Core;

namespace LidarSlam.Tests;

public sealed class WallDetectionTests
{
    [Fact]
    public void CloserBeamCorrectsWallDefinedByDistantBeam()
    {
        var map = new WallMap();
        map.Reset();
        var distantWall = Enumerable.Range(0, 21)
            .Select(i => new PointF(2.03f, -0.5f + i * 0.05f))
            .ToArray();
        for (var i = 0; i < 3; i++)
        {
            map.AddScan(distantWall, new Pose2D(0, 0, 0));
        }

        Assert.NotEmpty(map.WallPoints);
        Assert.All(map.WallPoints, point => Assert.InRange(point.X, 2.024f, 2.026f));

        var nearWall = Enumerable.Range(0, 21)
            .Select(i => new PointF(1f, -0.5f + i * 0.05f))
            .ToArray();
        map.AddScan(nearWall, new Pose2D(1, 0, 0));
        Assert.All(map.WallPoints, point => Assert.InRange(point.X, 1.999f, 2.001f));

        map.AddScan(distantWall, new Pose2D(0, 0, 0));
        Assert.All(map.WallPoints, point => Assert.InRange(point.X, 1.999f, 2.001f));
    }

    [Fact]
    public void WallLineBuilderStraightensNoisyWallAndKeepsIsolatedPoints()
    {
        var noisyWall = Enumerable.Range(0, 60)
            .Select(i => Cell(10 + i, 20 + i % 3 - 1))
            .ToArray();
        var lines = WallLineBuilder.Build(noisyWall);

        var line = Assert.Single(lines);
        Assert.Equal(2, line.Length);
        Assert.True(Math.Abs(line[0].X - line[1].X) > 1.4f);
        Assert.InRange(Math.Abs(line[0].Y - Cell(0, 20).Y), 0f, 0.03f);
        Assert.InRange(Math.Abs(line[1].Y - Cell(0, 20).Y), 0f, 0.03f);

        var isolated = WallLineBuilder.Build([Cell(5, 5)]);
        var isolatedLine = Assert.Single(isolated);
        Assert.Equal(Cell(5, 5), Assert.Single(isolatedLine));
    }

    private static PointF Cell(int x, int y) =>
        new(
            (float)(WallMap.GridOriginX + x * WallMap.GridResolution),
            (float)(WallMap.GridOriginY + y * WallMap.GridResolution));
}
