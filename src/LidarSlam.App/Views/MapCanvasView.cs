using LidarSlam.Core;
using Microsoft.Maui.ApplicationModel;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using PointF = System.Drawing.PointF;

namespace LidarSlam.App.Views;

internal sealed class MapCanvasView : SKCanvasView
{
    private const float LegendWidth = 212f;
    private const float LegendHeaderHeight = 26f;
    private const float LegendRowHeight = 22f;
    private const int LegendRowCount = 7;
    private const float LegendTapSlop = 12f;
    private const int WallBuildMinIntervalMilliseconds = 500;

    private static readonly SKColor CanvasBackgroundColor = new(65, 75, 80);
    private static readonly SKColor LaserHistoryColor = new(115, 125, 130);
    private static readonly SKColor WallOutlineColor = new(14, 20, 26);
    private static readonly SKColor TemporaryObstacleColor = new(245, 150, 60);
    private static readonly SKColor TemporaryObstacleOutlineColor = new(80, 45, 10);
    private static readonly SKColor RobotColor = new(98, 220, 140);
    private static readonly SKColor PlannedPathColor = new(80, 200, 255);
    private static readonly SKColor TraversedPathColor = SKColors.Red;

    private readonly SKBitmap _laserHistory = new(
        SlamSimulator.GridWidth,
        SlamSimulator.GridHeight,
        SKColorType.Rgba8888,
        SKAlphaType.Premul);
    private readonly SKPaint _gridPaint = new() { Color = new SKColor(115, 125, 130), IsAntialias = true };
    private readonly SKPaint _axisPaint = new() { Color = new SKColor(145, 155, 160), IsAntialias = true };
    private readonly SKPaint _gridTextPaint = new() { Color = new SKColor(220, 225, 228), IsAntialias = true };
    private readonly SKPaint _legendBackgroundPaint = new() { Color = new SKColor(25, 34, 44, 220), IsAntialias = true };
    private readonly SKPaint _legendTextPaint = new() { Color = new SKColor(218, 226, 234), IsAntialias = true };
    private readonly SKPaint _legendWallPaint = new()
    {
        Color = SKColors.Black,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round
    };
    private readonly SKPaint _legendTemporaryPaint = new() { Color = TemporaryObstacleColor, IsAntialias = true };
    private readonly SKPaint _legendHistoryPaint = new() { Color = LaserHistoryColor, IsAntialias = true };
    private readonly SKPaint _legendScanPaint = new() { Color = SKColors.White, IsAntialias = true };
    private readonly SKPaint _legendRobotPaint = new() { Color = RobotColor, IsAntialias = true };
    private readonly SKPaint _legendPlannedPathPaint = new()
    {
        Color = PlannedPathColor,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round
    };
    private readonly SKPaint _legendTraversedPathPaint = new()
    {
        Color = TraversedPathColor,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round
    };
    private readonly SKPaint _plannedPathPaint = new()
    {
        Color = PlannedPathColor,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round
    };
    private readonly SKPaint _traversedPathPaint = new()
    {
        Color = TraversedPathColor,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round
    };
    private readonly SKPaint _scanPaint = new() { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _wallOutlinePaint = new()
    {
        Color = WallOutlineColor,
        IsAntialias = false,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Square
    };
    private readonly SKPaint _wallFillPaint = new()
    {
        Color = SKColors.Black,
        IsAntialias = false,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Square
    };
    private readonly SKPaint _temporaryOutlinePaint = new()
    {
        Color = TemporaryObstacleOutlineColor,
        IsAntialias = false,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Square
    };
    private readonly SKPaint _temporaryFillPaint = new()
    {
        Color = TemporaryObstacleColor,
        IsAntialias = false,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Square
    };
    private readonly SKPaint _wallLineOutlinePaint = new()
    {
        Color = WallOutlineColor,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round
    };
    private readonly SKPaint _wallLinePaint = new()
    {
        Color = SKColors.Black,
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round
    };
    private readonly SKPaint _robotBodyPaint = new() { Color = RobotColor, IsAntialias = true };
    private readonly SKPaint _robotHaloPaint = new()
    {
        Color = RobotColor.WithAlpha(150),
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly SKPaint _robotOutlinePaint = new()
    {
        Color = SKColors.Black,
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly SKPaint _robotHeadingPaint = new()
    {
        Color = new SKColor(255, 40, 40),
        Style = SKPaintStyle.StrokeAndFill,
        IsAntialias = true
    };
    private readonly SKPaint _robotLabelPaint = new() { Color = SKColors.White, IsAntialias = true };
    private readonly SKPaint _robotLabelBackgroundPaint = new()
    {
        Color = new SKColor(25, 34, 44, 220),
        IsAntialias = true
    };
    private readonly SKFont _gridFont = new(SKTypeface.Default, 8);
    private readonly SKFont _robotLabelFont = new(SKTypeface.Default, 9);
    private readonly SKFont _legendFont = new(SKTypeface.Default, 9);
    private SKPoint[] _temporaryPointsBuffer = [];
    private IReadOnlyList<PointF[]> _wallLines = Array.Empty<PointF[]>();
    private PointF[]? _pendingWallPoints;
    private int _pendingWallRevision;
    private int _requestedWallRevision = -1;
    private bool _wallBuildInProgress;
    private bool _wallBuildScheduled;
    private long _lastWallBuildStartTimestamp;
    private SKPath?[] _wallPaths = [];
    private SKPoint _wallPathCenter;
    private float _wallPathScale;
    private int _wallPathRevision = -1;
    private SKPath? _arrowPath;
    private float _arrowPathScale;
    private SKBitmap? _staticBitmap;
    private bool _staticDirty = true;
    private int _wallRevision = -1;
    private readonly Dictionary<long, SKPoint> _touches = [];
    private SKRect _legendBounds;
    private SKPoint _legendPressLocation;
    private long _legendPressId = -1;
    private bool _legendExpanded;
    private int _drawnLaserCells;
    private float _zoomFactor = 1;
    private SKPoint _panOffset;
    private float _density = 1;
    private MapScene? _scene;
    private Pose2D _robotPose;
    private Pose2D _scanPose;

    public MapCanvasView()
    {
        EnableTouchEvents = true;
        PaintSurface += OnPaintSurface;
        Touch += OnTouch;
        _laserHistory.Erase(SKColors.Transparent);
    }

    public void UpdateScene(MapScene scene, bool resetLaserHistory)
    {
        if (resetLaserHistory)
        {
            ResetLaserHistory();
        }

        if (scene.WallRevision != _requestedWallRevision)
        {
            _requestedWallRevision = scene.WallRevision;
            var walls = scene.WallPoints;
            var snapshot = new PointF[walls.Count];
            for (var i = 0; i < walls.Count; i++)
            {
                snapshot[i] = walls[i];
            }

            _pendingWallPoints = snapshot;
            _pendingWallRevision = _requestedWallRevision;
        }

        _scene = scene;
        _robotPose = scene.RobotPose;
        _scanPose = scene.ScanPose;
        _staticDirty = true;
        EnsureWallBuild();
        InvalidateSurface();
    }

    private void EnsureWallBuild()
    {
        if (_wallBuildInProgress || _wallBuildScheduled || _pendingWallPoints is null)
        {
            return;
        }

        var elapsed = Environment.TickCount64 - _lastWallBuildStartTimestamp;
        var delay = WallBuildMinIntervalMilliseconds - elapsed;
        if (delay <= 0)
        {
            StartWallBuild();
            return;
        }

        _wallBuildScheduled = true;
        _ = DelayWallBuildAsync((int)delay);
    }

    private async Task DelayWallBuildAsync(int delayMilliseconds)
    {
        await Task.Delay(delayMilliseconds).ConfigureAwait(false);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _wallBuildScheduled = false;
            EnsureWallBuild();
        });
    }

    private void StartWallBuild()
    {
        if (_wallBuildInProgress || _pendingWallPoints is not { } points)
        {
            return;
        }

        var revision = _pendingWallRevision;
        _pendingWallPoints = null;
        _wallBuildInProgress = true;
        _lastWallBuildStartTimestamp = Environment.TickCount64;
        _ = Task.Run(() =>
        {
            var lines = WallLineBuilder.Build(points);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (Handler is null)
                {
                    _wallBuildInProgress = false;
                    return;
                }

                OnWallLinesBuilt(revision, lines);
            });
        });
    }

    private void OnWallLinesBuilt(int revision, IReadOnlyList<PointF[]> lines)
    {
        _wallBuildInProgress = false;
        if (revision >= _wallRevision)
        {
            _wallRevision = revision;
            _wallLines = lines;
            _staticDirty = true;
            InvalidateSurface();
        }

        EnsureWallBuild();
    }

    public void SetRobotPose(Pose2D pose)
    {
        _robotPose = pose;
        InvalidateSurface();
    }

    public void ResetLaserHistory()
    {
        _laserHistory.Erase(SKColors.Transparent);
        _drawnLaserCells = 0;
        _staticDirty = true;
    }

    public void ZoomIn() => SetZoomFactor(Math.Min(_zoomFactor * 1.25f, 4f));

    public void ZoomOut() => SetZoomFactor(Math.Max(_zoomFactor / 1.25f, 0.5f));

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var width = e.Info.Width;
        var height = e.Info.Height;
        canvas.Clear(CanvasBackgroundColor);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        _density = Math.Clamp(width / (float)Math.Max(1, Width), 1f, 4f);
        var baseScale = GetBaseScale(width, height);
        var scale = baseScale * _zoomFactor;
        if (scale <= 0)
        {
            return;
        }

        var center = new SKPoint(width / 2f + _panOffset.X, height / 2f + _panOffset.Y);
        EnsureStaticLayer(width, height, center, scale);
        if (_staticBitmap is { } staticBitmap)
        {
            var bounds = new SKRect(0, 0, width, height);
            var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
            canvas.DrawBitmap(staticBitmap, bounds, bounds, sampling, null);
        }

        if (_scene is { } scene)
        {
            DrawPlannedPath(canvas, scene, center, scale);
        }

        DrawLegend(canvas, width);
        DrawRobot(canvas, center, scale, baseScale, width, height);
    }

    private void EnsureStaticLayer(int width, int height, SKPoint center, float scale)
    {
        if (_staticBitmap is null || _staticBitmap.Width != width || _staticBitmap.Height != height)
        {
            _staticBitmap?.Dispose();
            _staticBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            _staticDirty = true;
        }

        if (!_staticDirty)
        {
            return;
        }

        _staticDirty = false;
        using var canvas = new SKCanvas(_staticBitmap);
        canvas.Clear(CanvasBackgroundColor);
        DrawGrid(canvas, center, scale, width, height);
        if (_scene is { } scene)
        {
            DrawLaserHistory(canvas, scene, center, scale);
            DrawScan(canvas, scene, center, scale);
            DrawWallPoints(canvas, center, scale);
            DrawPoints(
                canvas, scene.TemporaryPoints, center, scale, _temporaryOutlinePaint, _temporaryFillPaint,
                ref _temporaryPointsBuffer);
        }
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                if (_legendBounds.Contains(e.Location))
                {
                    _legendPressId = e.Id;
                    _legendPressLocation = e.Location;
                    break;
                }

                _touches[e.Id] = e.Location;
                break;
            case SKTouchAction.Moved:
                if (e.Id == _legendPressId)
                {
                    if (SKPoint.Distance(e.Location, _legendPressLocation) > LegendTapSlop * _density)
                    {
                        _legendPressId = -1;
                    }

                    break;
                }

                if (!_touches.TryGetValue(e.Id, out var previous))
                {
                    _touches[e.Id] = e.Location;
                    break;
                }

                if (_touches.Count == 1)
                {
                    _panOffset = new SKPoint(
                        _panOffset.X + e.Location.X - previous.X,
                        _panOffset.Y + e.Location.Y - previous.Y);
                    _touches[e.Id] = e.Location;
                    _staticDirty = true;
                    InvalidateSurface();
                }
                else if (_touches.Count >= 2)
                {
                    var ids = _touches.Keys.Take(2).ToArray();
                    var firstOld = _touches[ids[0]];
                    var secondOld = _touches[ids[1]];
                    var oldCenter = new SKPoint((firstOld.X + secondOld.X) / 2, (firstOld.Y + secondOld.Y) / 2);
                    var oldDistance = SKPoint.Distance(firstOld, secondOld);
                    _touches[e.Id] = e.Location;
                    var first = _touches[ids[0]];
                    var second = _touches[ids[1]];
                    var newCenter = new SKPoint((first.X + second.X) / 2, (first.Y + second.Y) / 2);
                    var newDistance = SKPoint.Distance(first, second);
                    _panOffset = new SKPoint(
                        _panOffset.X + newCenter.X - oldCenter.X,
                        _panOffset.Y + newCenter.Y - oldCenter.Y);
                    _staticDirty = true;
                    if (oldDistance > 0 && newDistance > 0)
                    {
                        SetZoomFactor(_zoomFactor * newDistance / oldDistance, newCenter, invalidate: false);
                    }

                    InvalidateSurface();
                }

                break;
            case SKTouchAction.Released:
                if (e.Id == _legendPressId)
                {
                    _legendPressId = -1;
                    if (SKPoint.Distance(e.Location, _legendPressLocation) <= LegendTapSlop * _density)
                    {
                        _legendExpanded = !_legendExpanded;
                        _staticDirty = true;
                        InvalidateSurface();
                    }

                    break;
                }

                _touches.Remove(e.Id);
                break;
            case SKTouchAction.Cancelled:
                if (e.Id == _legendPressId)
                {
                    _legendPressId = -1;
                    break;
                }

                _touches.Remove(e.Id);
                break;
        }

        e.Handled = true;
    }

    private void DrawGrid(SKCanvas canvas, SKPoint center, float scale, int width, int height)
    {
        var gridPaint = _gridPaint;
        var axisPaint = _axisPaint;
        var textPaint = _gridTextPaint;
        var textFont = _gridFont;
        gridPaint.StrokeWidth = _density;
        axisPaint.StrokeWidth = _density;
        textFont.Size = 8 * _density;
        var margin = 20 * _density;
        for (var x = -6; x <= 6; x++)
        {
            var screenX = center.X + x * scale;
            canvas.DrawLine(screenX, 24 * _density, screenX, height - margin, x == 0 ? axisPaint : gridPaint);
            if (x != 0)
            {
                canvas.DrawText(x.ToString(), screenX + 3 * _density, center.Y + 12 * _density, SKTextAlign.Left, textFont, textPaint);
            }
        }

        for (var y = -5; y <= 5; y++)
        {
            var screenY = center.Y - y * scale;
            canvas.DrawLine(margin, screenY, width - margin, screenY, y == 0 ? axisPaint : gridPaint);
            if (y != 0)
            {
                canvas.DrawText(y.ToString(), center.X + 4 * _density, screenY + 10 * _density, SKTextAlign.Left, textFont, textPaint);
            }
        }

        canvas.DrawText("metros", margin, height - 9 * _density, SKTextAlign.Left, textFont, textPaint);
    }

    private void DrawLaserHistory(SKCanvas canvas, MapScene scene, SKPoint center, float scale)
    {
        var laserCellCount = Math.Min(scene.LaserCellCount, scene.LaserCells.Count);
        if (_drawnLaserCells < laserCellCount)
        {
            var pixels = _laserHistory.GetPixelSpan();
            var rowBytes = _laserHistory.RowBytes;
            var red = LaserHistoryColor.Red;
            var green = LaserHistoryColor.Green;
            var blue = LaserHistoryColor.Blue;
            var alpha = LaserHistoryColor.Alpha;
            while (_drawnLaserCells < laserCellCount)
            {
                var index = scene.LaserCells[_drawnLaserCells++];
                var x = index % SlamSimulator.GridWidth;
                var y = index / SlamSimulator.GridWidth;
                var offset = (SlamSimulator.GridHeight - 1 - y) * rowBytes + x * 4;
                pixels[offset] = red;
                pixels[offset + 1] = green;
                pixels[offset + 2] = blue;
                pixels[offset + 3] = alpha;
            }

            _laserHistory.NotifyPixelsChanged();
        }

        var cellSize = (float)SlamSimulator.GridResolution * scale;
        var left = center.X + (float)SlamSimulator.GridOriginX * scale - cellSize / 2;
        var top = center.Y - (float)(SlamSimulator.GridOriginY +
            (SlamSimulator.GridHeight - 1) * SlamSimulator.GridResolution) * scale - cellSize / 2;
        var destination = new SKRect(left, top, left + SlamSimulator.GridWidth * cellSize, top + SlamSimulator.GridHeight * cellSize);
        var source = new SKRect(0, 0, SlamSimulator.GridWidth, SlamSimulator.GridHeight);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        canvas.DrawBitmap(_laserHistory, source, destination, sampling, null);
    }

    private void DrawWallPoints(SKCanvas canvas, SKPoint center, float scale)
    {
        if (_wallLines.Count == 0)
        {
            if (_wallPaths.Length != 0)
            {
                DisposeWallPaths();
            }

            return;
        }

        var cellSize = scale * (float)SlamSimulator.GridResolution;
        _wallLineOutlinePaint.StrokeWidth = Math.Max(2.6f * _density, cellSize * 2.2f);
        _wallLinePaint.StrokeWidth = Math.Max(1.6f * _density, cellSize * 1.4f);
        _wallOutlinePaint.StrokeWidth = cellSize * 1.7f;
        _wallFillPaint.StrokeWidth = cellSize;
        if (_wallPathRevision != _wallRevision ||
            _wallPathCenter != center ||
            _wallPathScale != scale ||
            _wallPaths.Length != _wallLines.Count)
        {
            RebuildWallPaths(center, scale);
        }

        for (var i = 0; i < _wallLines.Count; i++)
        {
            var line = _wallLines[i];
            if (line.Length == 1)
            {
                var screen = ToScreen(line[0].X, line[0].Y, center, scale);
                canvas.DrawPoint(screen, _wallOutlinePaint);
                canvas.DrawPoint(screen, _wallFillPaint);
                continue;
            }

            if (_wallPaths[i] is { } path)
            {
                canvas.DrawPath(path, _wallLineOutlinePaint);
                canvas.DrawPath(path, _wallLinePaint);
            }
        }
    }

    private void RebuildWallPaths(SKPoint center, float scale)
    {
        DisposeWallPaths();
        var paths = new SKPath?[_wallLines.Count];
        for (var i = 0; i < _wallLines.Count; i++)
        {
            var line = _wallLines[i];
            if (line.Length <= 1)
            {
                continue;
            }

            using var pathBuilder = new SKPathBuilder();
            pathBuilder.MoveTo(ToScreen(line[0].X, line[0].Y, center, scale));
            for (var pointIndex = 1; pointIndex < line.Length; pointIndex++)
            {
                var point = line[pointIndex];
                pathBuilder.LineTo(ToScreen(point.X, point.Y, center, scale));
            }

            paths[i] = pathBuilder.Detach();
        }

        _wallPaths = paths;
        _wallPathCenter = center;
        _wallPathScale = scale;
        _wallPathRevision = _wallRevision;
    }

    private void DisposeWallPaths()
    {
        for (var i = 0; i < _wallPaths.Length; i++)
        {
            _wallPaths[i]?.Dispose();
        }

        _wallPaths = [];
        _wallPathRevision = -1;
    }

    private void DrawPoints(
        SKCanvas canvas,
        IReadOnlyList<PointF> points,
        SKPoint center,
        float scale,
        SKPaint outlinePaint,
        SKPaint pointPaint,
        ref SKPoint[] buffer)
    {
        var count = points.Count;
        if (count == 0)
        {
            return;
        }

        if (buffer.Length != count)
        {
            buffer = new SKPoint[count];
        }

        for (var i = 0; i < count; i++)
        {
            var point = points[i];
            buffer[i] = ToScreen(point.X, point.Y, center, scale);
        }

        var cellSize = scale * (float)SlamSimulator.GridResolution;
        outlinePaint.StrokeWidth = cellSize * 1.7f;
        pointPaint.StrokeWidth = cellSize;
        canvas.DrawPoints(SKPointMode.Points, buffer, outlinePaint);
        canvas.DrawPoints(SKPointMode.Points, buffer, pointPaint);
    }

    private void DrawScan(SKCanvas canvas, MapScene scene, SKPoint center, float scale)
    {
        var scan = scene.CurrentScan;
        if (scan.Count == 0)
        {
            return;
        }

        var scanPaint = _scanPaint;
        scanPaint.StrokeWidth = _density;
        var origin = ToScreen(scene.RobotPose.X, scene.RobotPose.Y, center, scale);
        var cos = Math.Cos(scene.ScanPose.Theta);
        var sin = Math.Sin(scene.ScanPose.Theta);
        using var pathBuilder = new SKPathBuilder();
        foreach (var point in scan)
        {
            var worldX = scene.ScanPose.X + cos * point.X - sin * point.Y;
            var worldY = scene.ScanPose.Y + sin * point.X + cos * point.Y;
            pathBuilder.MoveTo(origin);
            pathBuilder.LineTo(ToScreen(worldX, worldY, center, scale));
        }

        using var path = pathBuilder.Detach();
        canvas.DrawPath(path, scanPaint);
    }

    private void DrawPlannedPath(SKCanvas canvas, MapScene scene, SKPoint center, float scale)
    {
        var path = scene.CleanupPath;
        if (path.Count < 2)
        {
            return;
        }

        _plannedPathPaint.StrokeWidth = 2.5f * _density;
        _traversedPathPaint.StrokeWidth = 2.5f * _density;
        using (var builder = new SKPathBuilder())
        {
            builder.MoveTo(ToScreen(path[0].X, path[0].Y, center, scale));
            for (var index = 1; index < path.Count; index++)
            {
                builder.LineTo(ToScreen(path[index].X, path[index].Y, center, scale));
            }

            using var plannedPath = builder.Detach();
            canvas.DrawPath(plannedPath, _plannedPathPaint);
        }

        var traversed = Math.Clamp(scene.CleanupTraversedPoints, 0, path.Count);
        if (traversed == 0)
        {
            return;
        }

        using (var builder = new SKPathBuilder())
        {
            builder.MoveTo(ToScreen(path[0].X, path[0].Y, center, scale));
            for (var index = 1; index < traversed; index++)
            {
                builder.LineTo(ToScreen(path[index].X, path[index].Y, center, scale));
            }

            builder.LineTo(ToScreen(_robotPose.X, _robotPose.Y, center, scale));
            using var traversedPath = builder.Detach();
            canvas.DrawPath(traversedPath, _traversedPathPaint);
        }
    }

    private void DrawRobot(
        SKCanvas canvas,
        SKPoint center,
        float scale,
        float baseScale,
        int width,
        int height)
    {
        var position = ToScreen(_robotPose.X, _robotPose.Y, center, scale);
        var headingLength = 0.42f * baseScale;
        var direction = new SKPoint((float)Math.Cos(_robotPose.Theta), (float)-Math.Sin(_robotPose.Theta));
        var headingEnd = new SKPoint(
            position.X + direction.X * headingLength,
            position.Y + direction.Y * headingLength);
        var bodyPaint = _robotBodyPaint;
        var haloPaint = _robotHaloPaint;
        var outlinePaint = _robotOutlinePaint;
        var headingPaint = _robotHeadingPaint;
        var labelPaint = _robotLabelPaint;
        var labelFont = _robotLabelFont;
        var labelBackgroundPaint = _robotLabelBackgroundPaint;
        haloPaint.StrokeWidth = 3 * _density;
        outlinePaint.StrokeWidth = 2 * _density;
        headingPaint.StrokeWidth = 3 * _density;
        labelFont.Size = 9 * _density;

        var bodyRadius = 0.16f * baseScale;
        var haloRadius = 0.26f * baseScale;
        var label = $"Robo: X {_robotPose.X:F2} m  Y {_robotPose.Y:F2} m";
        var labelWidth = labelFont.MeasureText(label, labelPaint);
        var labelHeight = labelFont.Size + 4 * _density;
        var labelX = Math.Clamp(
            position.X + haloRadius + 4 * _density,
            0,
            Math.Max(0, width - labelWidth - 8 * _density));
        var labelY = Math.Clamp(
            position.Y + haloRadius + 4 * _density,
            0,
            Math.Max(0, height - labelHeight - 4 * _density));

        canvas.DrawCircle(position, haloRadius, haloPaint);
        canvas.DrawCircle(position, bodyRadius, bodyPaint);
        canvas.DrawLine(position, headingEnd, headingPaint);
        EnsureArrowPath(baseScale);
        canvas.Save();
        canvas.Translate(headingEnd.X, headingEnd.Y);
        canvas.RotateRadians((float)Math.Atan2(direction.Y, direction.X));
        if (_arrowPath is { } arrow)
        {
            canvas.DrawPath(arrow, headingPaint);
        }

        canvas.Restore();

        canvas.DrawCircle(position, bodyRadius, outlinePaint);
        canvas.DrawRect(labelX, labelY, labelWidth + 8 * _density, labelHeight, labelBackgroundPaint);
        canvas.DrawText(label, labelX + 4 * _density, labelY + 9 * _density, SKTextAlign.Left, labelFont, labelPaint);
    }

    private void EnsureArrowPath(float baseScale)
    {
        if (_arrowPath is not null && _arrowPathScale == baseScale)
        {
            return;
        }

        _arrowPath?.Dispose();
        var arrowLength = 0.16f * baseScale;
        var arrowHalfWidth = 0.07f * baseScale;
        using var builder = new SKPathBuilder();
        builder.MoveTo(0, 0);
        builder.LineTo(-arrowLength, arrowHalfWidth);
        builder.LineTo(-arrowLength, -arrowHalfWidth);
        builder.Close();
        _arrowPath = builder.Detach();
        _arrowPathScale = baseScale;
    }

    private void DrawLegend(SKCanvas canvas, int width)
    {
        var left = Math.Max(8 * _density, width - 228 * _density);
        var top = 16 * _density;
        var backgroundPaint = _legendBackgroundPaint;
        var textPaint = _legendTextPaint;
        var textFont = _legendFont;
        textFont.Size = 9 * _density;

        var legendWidth = LegendWidth * _density;
        var headerHeight = LegendHeaderHeight * _density;
        var legendHeight = headerHeight + (_legendExpanded ? LegendRowCount * LegendRowHeight * _density : 0);
        _legendBounds = new SKRect(left, top, left + legendWidth, top + legendHeight);
        canvas.DrawRoundRect(_legendBounds, 8 * _density, 8 * _density, backgroundPaint);

        var headerCenterY = top + headerHeight / 2f;
        canvas.DrawText("Legenda", left + 12 * _density, headerCenterY + 4 * _density, SKTextAlign.Left, textFont, textPaint);
        DrawLegendChevron(canvas, left + legendWidth - 16 * _density, headerCenterY, textPaint);

        if (!_legendExpanded)
        {
            return;
        }

        var firstRow = LegendHeaderHeight + LegendRowHeight / 2f;
        DrawLegendWallItem(canvas, textPaint, textFont, left, top, "Paredes fixas", firstRow);
        DrawLegendItem(canvas, _legendTemporaryPaint, textPaint, textFont, left, top, "Obstáculos temporários", firstRow + LegendRowHeight);
        DrawLegendItem(canvas, _legendHistoryPaint, textPaint, textFont, left, top, "Feixes anteriores", firstRow + LegendRowHeight * 2);
        DrawLegendItem(canvas, _legendScanPaint, textPaint, textFont, left, top, "Feixes atuais", firstRow + LegendRowHeight * 3);
        DrawLegendItem(canvas, _legendRobotPaint, textPaint, textFont, left, top, "Robô estimado", firstRow + LegendRowHeight * 4);
        DrawLegendLineItem(canvas, _legendPlannedPathPaint, textPaint, textFont, left, top, "Caminho planejado", firstRow + LegendRowHeight * 5);
        DrawLegendLineItem(canvas, _legendTraversedPathPaint, textPaint, textFont, left, top, "Caminho percorrido", firstRow + LegendRowHeight * 6);
    }

    private void DrawLegendLineItem(
        SKCanvas canvas,
        SKPaint markerPaint,
        SKPaint textPaint,
        SKFont textFont,
        float left,
        float top,
        string text,
        float row)
    {
        var y = top + row * _density;
        markerPaint.StrokeWidth = 3 * _density;
        canvas.DrawLine(
            new SKPoint(left + 12 * _density, y),
            new SKPoint(left + 24 * _density, y),
            markerPaint);
        canvas.DrawText(text, left + 28 * _density, top + (row + 4) * _density, SKTextAlign.Left, textFont, textPaint);
    }

    private void DrawLegendChevron(SKCanvas canvas, float x, float y, SKPaint paint)
    {
        using var builder = new SKPathBuilder();
        if (_legendExpanded)
        {
            builder.MoveTo(x - 4 * _density, y - 2.5f * _density);
            builder.LineTo(x + 4 * _density, y - 2.5f * _density);
            builder.LineTo(x, y + 3 * _density);
        }
        else
        {
            builder.MoveTo(x - 2.5f * _density, y - 4 * _density);
            builder.LineTo(x + 3 * _density, y);
            builder.LineTo(x - 2.5f * _density, y + 4 * _density);
        }

        builder.Close();
        using var chevron = builder.Detach();
        canvas.DrawPath(chevron, paint);
    }

    private void DrawLegendWallItem(
        SKCanvas canvas,
        SKPaint textPaint,
        SKFont textFont,
        float left,
        float top,
        string text,
        float row)
    {
        var y = top + row * _density;
        _legendWallPaint.StrokeWidth = 3 * _density;
        canvas.DrawLine(
            new SKPoint(left + 12 * _density, y),
            new SKPoint(left + 24 * _density, y),
            _legendWallPaint);
        canvas.DrawText(text, left + 28 * _density, top + (row + 4) * _density, SKTextAlign.Left, textFont, textPaint);
    }

    private void DrawLegendItem(
        SKCanvas canvas,
        SKPaint markerPaint,
        SKPaint textPaint,
        SKFont textFont,
        float left,
        float top,
        string text,
        float row)
    {
        var center = new SKPoint(left + 18 * _density, top + row * _density);
        canvas.DrawCircle(center, 4 * _density, markerPaint);
        canvas.DrawText(text, left + 28 * _density, top + (row + 4) * _density, SKTextAlign.Left, textFont, textPaint);
    }

    private void SetZoomFactor(float zoomFactor, SKPoint? anchor = null, bool invalidate = true)
    {
        zoomFactor = Math.Clamp(zoomFactor, 0.5f, 4f);
        if (Math.Abs(_zoomFactor - zoomFactor) < 0.001f)
        {
            return;
        }

        if (anchor is SKPoint position)
        {
            var baseCenter = new SKPoint(CanvasSize.Width / 2f, CanvasSize.Height / 2f);
            var center = new SKPoint(baseCenter.X + _panOffset.X, baseCenter.Y + _panOffset.Y);
            var oldScale = GetBaseScale(CanvasSize.Width, CanvasSize.Height) * _zoomFactor;
            var worldX = (position.X - center.X) / oldScale;
            var worldY = (center.Y - position.Y) / oldScale;
            var newScale = GetBaseScale(CanvasSize.Width, CanvasSize.Height) * zoomFactor;
            _panOffset = new SKPoint(
                position.X - baseCenter.X - worldX * newScale,
                position.Y - baseCenter.Y + worldY * newScale);
        }

        _zoomFactor = zoomFactor;
        _staticDirty = true;
        if (invalidate)
        {
            InvalidateSurface();
        }
    }

    private static SKPoint ToScreen(double x, double y, SKPoint center, float scale) =>
        new(center.X + (float)x * scale, center.Y - (float)y * scale);

    private float GetBaseScale() =>
        GetBaseScale(CanvasSize.Width, CanvasSize.Height);

    private float GetBaseScale(float width, float height) =>
        Math.Min((width - 60 * _density) / 12f, (height - 60 * _density) / 10f);
}
