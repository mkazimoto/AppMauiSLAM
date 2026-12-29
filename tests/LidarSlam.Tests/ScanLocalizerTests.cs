using System.Drawing;
using LidarSlam.Core;

namespace LidarSlam.Tests;

public sealed class ScanLocalizerTests
{
    private const double Left = -2;
    private const double Right = 2;
    private const double Bottom = -1.5;
    private const double Top = 1.5;

    [Fact]
    public void TracksSmallPoseChangeFromPreviousPose()
    {
        var distances = BuildRoomDistances();
        var truePose = new Pose2D(0.3, -0.2, 0.1);
        var scan = ScanFrom(truePose);
        var previous = new Pose2D(0.27, -0.17, 0.08);

        var located = ScanLocalizer.TryLocate(scan, previous, distances, out var pose, out var error);

        Assert.True(located);
        Assert.True(double.IsFinite(error));
        Assert.Equal(truePose.X, pose.X, 2);
        Assert.Equal(truePose.Y, pose.Y, 2);
        Assert.Equal(truePose.Theta, pose.Theta, 2);
    }

    [Fact]
    public void RejectsScanFarFromMappedWalls()
    {
        var distances = BuildRoomDistances();
        var previous = new Pose2D(0, 0, 0);
        var scan = Enumerable.Range(0, 40)
            .Select(i => i * (2 * Math.PI / 40))
            .Select(angle => new PointF(
                (float)(0.05 * Math.Cos(angle)),
                (float)(0.05 * Math.Sin(angle))))
            .ToArray();

        var located = ScanLocalizer.TryLocate(scan, previous, distances, out var pose, out var error);

        Assert.False(located);
        Assert.Equal(previous, pose);
        Assert.True(double.IsNaN(error));
    }

    [Fact]
    public void RecoversLargeRotationThroughCornerAlignment()
    {
        var distances = BuildRoomDistances();
        var truePose = new Pose2D(0, 0, 0.8);
        var scan = ScanFrom(truePose);
        var previous = new Pose2D(0, 0, 0);

        var located = ScanLocalizer.TryLocate(scan, previous, distances, out var pose, out var error);

        Assert.True(located);
        Assert.True(double.IsFinite(error));
        Assert.Equal(truePose.X, pose.X, 1);
        Assert.Equal(truePose.Y, pose.Y, 1);
        Assert.Equal(truePose.Theta, pose.Theta, 1);
    }

    private static PointF[] ScanFrom(Pose2D pose)
    {
        var points = new List<PointF>();
        for (var ray = 0; ray < 180; ray++)
        {
            var localAngle = ray * Math.PI / 90;
            var worldAngle = pose.Theta + localAngle;
            var distance = CastRay(pose.X, pose.Y, Math.Cos(worldAngle), Math.Sin(worldAngle));
            if (distance > 0.08 && distance < 6.5)
            {
                points.Add(new PointF(
                    (float)(distance * Math.Cos(localAngle)),
                    (float)(distance * Math.Sin(localAngle))));
            }
        }

        return points.ToArray();
    }

    private static double CastRay(double originX, double originY, double directionX, double directionY)
    {
        var nearest = double.PositiveInfinity;
        if (directionX > 1e-9)
        {
            nearest = Math.Min(nearest, (Right - originX) / directionX);
        }

        if (directionX < -1e-9)
        {
            nearest = Math.Min(nearest, (Left - originX) / directionX);
        }

        if (directionY > 1e-9)
        {
            nearest = Math.Min(nearest, (Top - originY) / directionY);
        }

        if (directionY < -1e-9)
        {
            nearest = Math.Min(nearest, (Bottom - originY) / directionY);
        }

        return nearest;
    }

    private static int[] BuildRoomDistances()
    {
        var distances = new int[SlamSimulator.GridWidth * SlamSimulator.GridHeight];
        const int limitCells = 22 * 22;
        var resolutionSquared = SlamSimulator.GridResolution * SlamSimulator.GridResolution;
        for (var y = 0; y < SlamSimulator.GridHeight; y++)
        {
            var worldY = SlamSimulator.GridOriginY + y * SlamSimulator.GridResolution;
            for (var x = 0; x < SlamSimulator.GridWidth; x++)
            {
                var worldX = SlamSimulator.GridOriginX + x * SlamSimulator.GridResolution;
                double squared;
                if (worldX >= Left && worldX <= Right && worldY >= Bottom && worldY <= Top)
                {
                    var distance = Math.Min(
                        Math.Min(worldX - Left, Right - worldX),
                        Math.Min(worldY - Bottom, Top - worldY));
                    squared = distance * distance;
                }
                else
                {
                    var dx = Math.Max(Math.Max(Left - worldX, worldX - Right), 0);
                    var dy = Math.Max(Math.Max(Bottom - worldY, worldY - Top), 0);
                    squared = dx * dx + dy * dy;
                }

                var cells = (int)Math.Round(squared / resolutionSquared);
                distances[y * SlamSimulator.GridWidth + x] = cells > limitCells ? limitCells : cells;
            }
        }

        return distances;
    }
}
