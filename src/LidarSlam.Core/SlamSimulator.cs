using System.Drawing;

namespace LidarSlam.Core;

internal sealed class SlamSimulator
{
    private const int RayCount = 180;
    private const double MaxRange = 6.5;
    private const double StepDistance = 0.045;
    private const double LidarRangeNoiseBase = 0.001;
    private const double LidarRangeNoiseScale = 0.002;
    private const double TurnAngle = 0.09;
    internal const double GridResolution = WallMap.GridResolution;
    internal const double GridOriginX = WallMap.GridOriginX;
    internal const double GridOriginY = WallMap.GridOriginY;
    internal const int GridWidth = WallMap.GridWidth;
    internal const int GridHeight = WallMap.GridHeight;

    private static readonly PointF[] TwoRoomRoute =
    [
        new(4.3f, 3.35f),
        new(4.3f, -3.35f),
        new(1.3f, -3.35f),
        new(1.3f, 0),
        new(-1.3f, 0),
        new(-1.3f, 3.35f),
        new(-4.3f, 3.35f),
        new(-4.3f, -3.35f),
        new(-1.3f, -3.35f),
        new(-1.3f, 0),
        new(1.3f, 0),
        new(1.3f, 3.35f)
    ];

    private static readonly PointF[] OpenRoomRoute =
    [
        new(4.3f, 3.35f),
        new(-4.3f, 3.35f),
        new(-4.3f, -3.35f),
        new(4.3f, -3.35f),
        new(4.3f, 1.3f),
        new(0, 1.3f),
        new(4.3f, 1.3f)
    ];

    private static readonly PointF[] IslandRoomRoute =
    [
        new(4.3f, 3.35f),
        new(-4.3f, 3.35f),
        new(-4.3f, -3.35f),
        new(4.3f, -3.35f),
        new(4.3f, -1.2f),
        new(0, -1.2f),
        new(4.3f, -1.2f)
    ];

    private static readonly PointF[] CorridorRoomsRoute =
    [
        new(4.3f, 3.3f),
        new(3.4f, 2.4f),
        new(3.4f, 1.0f),
        new(3.4f, 0.1f),
        new(3.5f, -1.0f),
        new(3.5f, -2.8f),
        new(3.5f, -1.0f),
        new(3.5f, -0.1f),
        new(0.4f, 0.0f),
        new(0.4f, -1.0f),
        new(0.4f, -2.8f),
        new(0.4f, -1.0f),
        new(0.4f, 0.0f),
        new(-3.3f, 0.0f),
        new(-3.3f, -1.0f),
        new(-3.3f, -2.8f),
        new(-3.3f, -1.0f),
        new(-3.3f, 0.0f),
        new(-3.6f, 1.0f),
        new(-3.6f, 2.8f),
        new(-3.6f, 1.0f),
        new(-3.6f, 0.0f),
        new(0.0f, 0.0f),
        new(0.0f, 1.0f),
        new(0.0f, 2.4f),
        new(0.0f, 1.0f),
        new(0.0f, 0.0f),
        new(3.0f, 0.1f),
        new(3.4f, 1.0f),
        new(3.4f, 2.4f)
    ];

    private static readonly PointF[] MazeRoute =
    [
        new(4.3f, 3.4f),
        new(-4.0f, 3.4f),
        new(-4.0f, 1.8f),
        new(-4.0f, 3.4f),
        new(3.5f, 3.4f),
        new(3.5f, 0.4f),
        new(1.5f, -0.4f),
        new(-1.5f, 0.5f),
        new(-3.8f, 0.5f),
        new(-3.8f, -1.2f),
        new(-3.8f, -3.3f),
        new(-0.2f, -3.3f),
        new(-0.2f, -2.2f),
        new(3.8f, -2.2f),
        new(3.8f, -3.4f),
        new(3.8f, -2.2f),
        new(-3.8f, -2.2f),
        new(-3.8f, -1.2f),
        new(-3.8f, 0.5f),
        new(-1.5f, 0.5f),
        new(1.5f, -0.4f),
        new(3.5f, 0.4f),
        new(3.5f, 3.4f)
    ];

    private readonly List<Segment> _segments = [];
    private readonly List<CircleObstacle> _circles = [];
    private readonly WallMap _map = new();
    private readonly Random _random = new(41);
    private Pose2D _truePose;
    private Pose2D _odometryPose;
    private Pose2D _previousOdometryPose;
    private PointF[] _route = [];
    private int _nextWaypoint;

    public SlamSimulator()
    {
        LoadMap(SimulatedMap.TwoRooms);
    }

    public Pose2D EstimatedPose { get; private set; }
    public IReadOnlyList<PointF> MapPoints => _map.MapPoints;
    public IReadOnlyList<PointF> WallPoints => _map.WallPoints;
    public int WallRevision => _map.WallRevision;
    public IReadOnlyList<PointF> TemporaryPoints => _map.TemporaryPoints;
    public int RemovedObstacleCells => _map.RemovedObstacleCells;
    public IReadOnlyList<int> LaserCells => _map.LaserCells;
    public int[] MapDistances => _map.MapDistances;
    public IReadOnlyList<PointF> CurrentScan { get; private set; } = Array.Empty<PointF>();
    public int ScanCount { get; private set; }
    public double LastMatchError { get; private set; }
    public bool IsComplete { get; private set; }
    public SimulatedMap CurrentMap { get; private set; }
    public bool IsAwaitingInitialAlignment { get; private set; }
    public bool IsLocalizationLost { get; private set; }

    public void LoadMap(SimulatedMap map)
    {
        var route = map switch
        {
            SimulatedMap.TwoRooms => TwoRoomRoute,
            SimulatedMap.OpenRoom => OpenRoomRoute,
            SimulatedMap.IslandRoom => IslandRoomRoute,
            SimulatedMap.CorridorRooms => CorridorRoomsRoute,
            SimulatedMap.Maze => MazeRoute,
            _ => throw new ArgumentOutOfRangeException(nameof(map))
        };

        _segments.Clear();
        _circles.Clear();
        _route = route;
        CurrentMap = map;
        CreateScene(map);
        Reset();
    }

    public SavedMap CreateSavedMap()
    {
        if (!IsComplete)
        {
            throw new InvalidOperationException("Somente mapas concluídos podem ser salvos.");
        }

        _map.CopyCellClassification(out var walls, out var temporary);
        var currentScan = CurrentScan;
        var savedScan = new SavedPoint[currentScan.Count];
        for (var i = 0; i < savedScan.Length; i++)
        {
            savedScan[i] = new SavedPoint(currentScan[i].X, currentScan[i].Y);
        }

        return new SavedMap
        {
            Version = MapStorage.CurrentVersion,
            Environment = CurrentMap,
            Pose = EstimatedPose,
            WallCells = walls,
            TemporaryCells = temporary,
            LaserCells = _map.LaserCells.ToArray(),
            Scan = savedScan,
            ScanCount = ScanCount,
            MatchError = double.IsNaN(LastMatchError) ? null : LastMatchError
        };
    }

    public void RestoreMap(SavedMap saved)
    {
        if (saved.Environment != CurrentMap)
        {
            throw new InvalidOperationException("O mapa salvo não corresponde ao ambiente selecionado.");
        }

        _map.Restore(saved.WallCells, saved.TemporaryCells ?? [], saved.LaserCells);
        EstimatedPose = saved.Pose;
        var restoredScan = new PointF[saved.Scan.Length];
        for (var i = 0; i < restoredScan.Length; i++)
        {
            restoredScan[i] = new PointF(saved.Scan[i].X, saved.Scan[i].Y);
        }

        CurrentScan = restoredScan;
        ScanCount = saved.ScanCount;
        LastMatchError = saved.MatchError ?? double.NaN;
        IsComplete = true;
        IsAwaitingInitialAlignment = false;
        IsLocalizationLost = false;
    }

    public void Reset()
    {
        var start = _route[0];
        var next = _route[1];
        _truePose = new Pose2D(start.X, start.Y, Math.Atan2(next.Y - start.Y, next.X - start.X));
        _odometryPose = _truePose;
        _previousOdometryPose = _odometryPose;
        _nextWaypoint = 1;
        EstimatedPose = _truePose;
        _map.Reset();
        ScanCount = 0;
        LastMatchError = 0;
        IsComplete = false;
        IsAwaitingInitialAlignment = false;
        IsLocalizationLost = false;
        CurrentScan = GenerateScan(_truePose);
        AddScanToMap(CurrentScan, EstimatedPose);
        ScanCount++;
    }

    public void BeginExternalMapping()
    {
        _map.Reset();
        EstimatedPose = new Pose2D(0, 0, 0);
        CurrentScan = Array.Empty<PointF>();
        ScanCount = 0;
        LastMatchError = double.NaN;
        IsComplete = false;
        IsAwaitingInitialAlignment = true;
        IsLocalizationLost = false;
    }

    public void AddExternalScan(IReadOnlyList<PointF> scan)
    {
        if (scan.Count > 0)
        {
            ApplyScan(LocateScan(scan));
        }
    }

    // Only reads the map, so the expensive search can run off the UI thread.
    public ScanFix LocateScan(IReadOnlyList<PointF> scan)
    {
        var points = new PointF[scan.Count];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new PointF(scan[i].X, -scan[i].Y);
        }

        if (IsAwaitingInitialAlignment)
        {
            var aligned = InitialWallAlignment.TryFindRotation(scan, out var rotation);
            return new ScanFix(points, aligned, new Pose2D(0, 0, WrapAngle(Math.PI / 2 - rotation)), double.NaN);
        }

        var located = ScanLocalizer.TryLocate(points, EstimatedPose, _map.MapDistances, out var pose, out var error);
        return new ScanFix(points, located, pose, error);
    }

    public void ApplyScan(ScanFix fix)
    {
        CurrentScan = fix.Scan;
        if (IsAwaitingInitialAlignment)
        {
            if (!fix.Found)
            {
                return;
            }

            IsAwaitingInitialAlignment = false;
        }
        else
        {
            IsLocalizationLost = !fix.Found;
            LastMatchError = fix.Error;
            if (!fix.Found)
            {
                return;
            }
        }

        EstimatedPose = fix.Pose;
        AddScanToMap(CurrentScan, EstimatedPose);
        ScanCount++;
    }

    public void Step()
    {
        if (IsComplete)
        {
            throw new InvalidOperationException("Reinicie a simulação antes de iniciar outro mapeamento.");
        }

        var oldTruePose = _truePose;
        MoveAlongRoute();

        var trueDeltaX = _truePose.X - oldTruePose.X;
        var trueDeltaY = _truePose.Y - oldTruePose.Y;
        _previousOdometryPose = _odometryPose;
        _odometryPose = new Pose2D(
            _odometryPose.X + trueDeltaX + NextNoise(0.006),
            _odometryPose.Y + trueDeltaY + NextNoise(0.006),
            WrapAngle(_odometryPose.Theta + WrapAngle(_truePose.Theta - oldTruePose.Theta) + NextNoise(0.003)));

        var scan = GenerateScan(_truePose);
        var prediction = Compose(EstimatedPose, GetOdometryDelta());
        var located = ScanLocalizer.TryLocate(scan, prediction, _map.MapDistances, out var estimatedPose, out var error);
        IsLocalizationLost = !located;
        LastMatchError = error;
        CurrentScan = scan;
        if (!located)
        {
            return;
        }

        EstimatedPose = estimatedPose;
        AddScanToMap(scan, EstimatedPose);
        ScanCount++;
    }

    private void MoveAlongRoute()
    {
        var target = _route[_nextWaypoint];
        var dx = target.X - _truePose.X;
        var dy = target.Y - _truePose.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        var heading = Math.Atan2(dy, dx);
        var headingError = WrapAngle(heading - _truePose.Theta);

        if (Math.Abs(headingError) > TurnAngle)
        {
            _truePose = _truePose with { Theta = WrapAngle(_truePose.Theta + Math.Sign(headingError) * TurnAngle) };
            return;
        }

        if (distance <= StepDistance)
        {
            _truePose = new Pose2D(target.X, target.Y, heading);
            if (_nextWaypoint == 0)
            {
                IsComplete = true;
                return;
            }

            _nextWaypoint++;
            if (_nextWaypoint == _route.Length)
            {
                _nextWaypoint = 0;
            }

            return;
        }

        _truePose = new Pose2D(
            _truePose.X + StepDistance * dx / distance,
            _truePose.Y + StepDistance * dy / distance,
            heading);
    }

    private Pose2D GetOdometryDelta()
    {
        var worldDeltaX = _odometryPose.X - _previousOdometryPose.X;
        var worldDeltaY = _odometryPose.Y - _previousOdometryPose.Y;
        var c = Math.Cos(_previousOdometryPose.Theta);
        var s = Math.Sin(_previousOdometryPose.Theta);

        return new Pose2D(
            c * worldDeltaX + s * worldDeltaY,
            -s * worldDeltaX + c * worldDeltaY,
            WrapAngle(_odometryPose.Theta - _previousOdometryPose.Theta));
    }

    private static Pose2D Compose(Pose2D pose, Pose2D relative)
    {
        var c = Math.Cos(pose.Theta);
        var s = Math.Sin(pose.Theta);
        return new Pose2D(
            pose.X + c * relative.X - s * relative.Y,
            pose.Y + s * relative.X + c * relative.Y,
            WrapAngle(pose.Theta + relative.Theta));
    }

    private PointF[] GenerateScan(Pose2D pose)
    {
        Span<PointF> returns = stackalloc PointF[RayCount];
        var count = 0;
        for (var ray = 0; ray < RayCount; ray++)
        {
            var localAngle = ray * (Math.PI * 2 / RayCount);
            var worldAngle = pose.Theta + localAngle;
            var distance = CastRay(pose.X, pose.Y, Math.Cos(worldAngle), Math.Sin(worldAngle));
            if (distance < MaxRange)
            {
                // Near returns are more precise than distant ones, matching the physical lidar error.
                distance = Math.Max(0.08, distance + NextNoise(LidarRangeNoiseBase + distance * LidarRangeNoiseScale));
                returns[count++] = new PointF(
                    (float)(distance * Math.Cos(localAngle)),
                    (float)(distance * Math.Sin(localAngle)));
            }
        }

        var result = new PointF[count];
        returns[..count].CopyTo(result);
        return result;
    }

    private double CastRay(double originX, double originY, double directionX, double directionY)
    {
        var nearest = MaxRange;
        foreach (var segment in _segments)
        {
            var segmentX = segment.X2 - segment.X1;
            var segmentY = segment.Y2 - segment.Y1;
            var offsetX = segment.X1 - originX;
            var offsetY = segment.Y1 - originY;
            var denominator = directionX * segmentY - directionY * segmentX;
            if (Math.Abs(denominator) < 1e-9)
            {
                continue;
            }

            var rayDistance = (offsetX * segmentY - offsetY * segmentX) / denominator;
            var segmentPosition = (offsetX * directionY - offsetY * directionX) / denominator;
            if (rayDistance >= 0.08 && segmentPosition >= 0 && segmentPosition <= 1 && rayDistance < nearest)
            {
                nearest = rayDistance;
            }
        }

        foreach (var circle in _circles)
        {
            var offsetX = originX - circle.X;
            var offsetY = originY - circle.Y;
            var b = 2 * (offsetX * directionX + offsetY * directionY);
            var c = offsetX * offsetX + offsetY * offsetY - circle.Radius * circle.Radius;
            var discriminant = b * b - 4 * c;
            if (discriminant < 0)
            {
                continue;
            }

            var root = Math.Sqrt(discriminant);
            var near = (-b - root) / 2;
            var far = (-b + root) / 2;
            var hit = near >= 0.08 ? near : far;
            if (hit >= 0.08 && hit < nearest)
            {
                nearest = hit;
            }
        }

        return nearest;
    }

    private void AddScanToMap(IReadOnlyList<PointF> scan, Pose2D pose) => _map.AddScan(scan, pose);

    internal void RebuildDistanceField() => _map.RebuildDistanceField();

    private void CreateScene(SimulatedMap map)
    {
        AddRectangle(-5, -4, 5, 4);
        switch (map)
        {
            case SimulatedMap.TwoRooms:
                AddSegment(0, -4, 0, -0.75);
                AddSegment(0, 0.75, 0, 4);
                AddRectangle(-3.4, 1.9, -2.4, 2.2);
                AddRectangle(2.6, -1.3, 2.95, 0.4);
                AddRectangle(-3.2, -1.4, -2.1, -0.5);
                _circles.Add(new CircleObstacle(2.3, -2.3, 0.48));
                break;
            case SimulatedMap.OpenRoom:
                AddRectangle(2.6, -1.3, 2.95, 0.4);
                AddRectangle(-3.2, -1.4, -2.1, -0.5);
                _circles.Add(new CircleObstacle(0.2, -2.3, 0.48));
                break;
            case SimulatedMap.IslandRoom:
                AddRectangle(-1.3, 1.0, 1.3, 2.4);
                _circles.Add(new CircleObstacle(-2.6, 0, 0.48));
                _circles.Add(new CircleObstacle(2.6, 0, 0.48));
                break;
            case SimulatedMap.CorridorRooms:
                AddSegment(-5, 1, -4.05, 1);
                AddSegment(-3.15, 1, -0.45, 1);
                AddSegment(0.45, 1, 2.95, 1);
                AddSegment(3.85, 1, 5, 1);
                AddSegment(-5, -1, -3.75, -1);
                AddSegment(-2.85, -1, -0.05, -1);
                AddSegment(0.85, -1, 3.05, -1);
                AddSegment(3.95, -1, 5, -1);
                AddSegment(-1.8, 1, -1.8, 4);
                AddSegment(1.8, 1, 1.8, 4);
                AddSegment(-1.4, -4, -1.4, -1);
                AddSegment(2.0, -4, 2.0, -1);
                AddRectangle(-4.6, 2.9, -3.9, 3.6);
                _circles.Add(new CircleObstacle(-2.4, 3.2, 0.4));
                AddRectangle(-0.9, 3.0, 0.9, 3.5);
                AddRectangle(-1.6, 1.4, -1.0, 2.1);
                _circles.Add(new CircleObstacle(1.2, 2.2, 0.35));
                AddRectangle(2.1, 2.4, 2.7, 3.5);
                _circles.Add(new CircleObstacle(4.1, 1.9, 0.4));
                AddRectangle(-4.7, -3.5, -4.0, -2.2);
                _circles.Add(new CircleObstacle(-2.2, -2.6, 0.4));
                AddRectangle(0.9, -3.6, 1.6, -2.8);
                AddRectangle(-1.1, -3.7, -0.2, -3.4);
                _circles.Add(new CircleObstacle(-0.9, -2.3, 0.35));
                _circles.Add(new CircleObstacle(2.6, -2.4, 0.4));
                AddRectangle(4.2, -3.4, 4.8, -2.1);
                _circles.Add(new CircleObstacle(1.0, 0.45, 0.3));
                break;
            case SimulatedMap.Maze:
                AddSegment(-5, 1.2, 2.0, 1.2);
                AddSegment(-2.0, -1.2, 5, -1.2);
                AddSegment(-1.2, 1.2, -1.2, 2.6);
                AddSegment(0.5, 1.2, 0.5, 0.2);
                AddSegment(-2.5, -1.2, -2.5, -0.2);
                AddSegment(1.2, -4, 1.2, -2.6);
                _circles.Add(new CircleObstacle(-2.5, 1.8, 0.4));
                AddRectangle(0.8, 2.2, 2.0, 2.7);
                _circles.Add(new CircleObstacle(2.6, 1.8, 0.35));
                _circles.Add(new CircleObstacle(2.2, 0.6, 0.35));
                _circles.Add(new CircleObstacle(-0.5, 0.75, 0.25));
                _circles.Add(new CircleObstacle(-3.0, -2.7, 0.35));
                AddRectangle(2.0, -1.8, 3.3, -1.4);
                _circles.Add(new CircleObstacle(2.4, -3.2, 0.4));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(map));
        }
    }

    private void AddRectangle(double left, double top, double right, double bottom)
    {
        AddSegment(left, top, right, top);
        AddSegment(right, top, right, bottom);
        AddSegment(right, bottom, left, bottom);
        AddSegment(left, bottom, left, top);
    }

    private void AddSegment(double x1, double y1, double x2, double y2) =>
        _segments.Add(new Segment(x1, y1, x2, y2));

    private double NextNoise(double standardDeviation)
    {
        var first = 1 - _random.NextDouble();
        var second = 1 - _random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(first)) * Math.Cos(2 * Math.PI * second) * standardDeviation;
    }

    private static double WrapAngle(double angle)
    {
        while (angle > Math.PI)
        {
            angle -= 2 * Math.PI;
        }

        while (angle < -Math.PI)
        {
            angle += 2 * Math.PI;
        }

        return angle;
    }

    private readonly record struct Segment(double X1, double Y1, double X2, double Y2);
    private readonly record struct CircleObstacle(double X, double Y, double Radius);

}

internal readonly record struct Pose2D(double X, double Y, double Theta);

internal readonly record struct ScanFix(PointF[] Scan, bool Found, Pose2D Pose, double Error);

internal enum SimulatedMap
{
    TwoRooms,
    OpenRoom,
    IslandRoom,
    CorridorRooms,
    Maze
}