using System.Drawing;

namespace LidarSlam.Core;

internal sealed record MapScene(
    IReadOnlyList<PointF> WallPoints,
    int WallRevision,
    IReadOnlyList<PointF> TemporaryPoints,
    IReadOnlyList<int> LaserCells,
    IReadOnlyList<PointF> CurrentScan,
    Pose2D RobotPose,
    Pose2D ScanPose);
