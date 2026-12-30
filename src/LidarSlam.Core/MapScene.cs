using System.Drawing;

namespace LidarSlam.Core;

internal sealed record MapScene(
    IReadOnlyList<PointF> WallPoints,
    int WallRevision,
    IReadOnlyList<PointF> TemporaryPoints,
    IReadOnlyList<int> LaserCells,
    int LaserCellCount,
    IReadOnlyList<PointF> CurrentScan,
    Pose2D RobotPose,
    Pose2D ScanPose,
    IReadOnlyList<PointF> CleanupPath,
    int CleanupTraversedPoints);
