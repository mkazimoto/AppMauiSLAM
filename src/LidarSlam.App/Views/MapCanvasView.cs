using LidarSlam.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using PointF = System.Drawing.PointF;

namespace LidarSlam.App.Views;

internal sealed class MapCanvasView : SKCanvasView
{
    private static readonly SKColor CanvasBackgroundColor = new(65, 75, 80);
    private static readonly SKColor LaserHistoryColor = new(115, 125, 130);
    private static readonly SKColor WallOutlineColor = new(14, 20, 26);
    private static readonly SKColor TemporaryObstacleColor = new(245, 150, 60);
    private static readonly SKColor TemporaryObstacleOutlineColor = new(80, 45, 10);
    private static readonly SKColor RobotColor = new(98, 220, 140);
    private static readonly SKTypeface BoldTypeface =
        SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold) ?? SKTypeface.Default;

    private readonly SKBitmap _laserHistory = new(
        SlamSimulator.GridWidth,
        SlamSimulator.GridHeight,
        SKColorType.Rgba8888,
        SKAlphaType.Premul);
    private readonly Dictionary<long, SKPoint> _touches = [];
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

        _scene = scene;
        _robotPose = scene.RobotPose;
        _scanPose = scene.ScanPose;
        InvalidateSurface();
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
        DrawGrid(canvas, center, scale, width, height);
        if (_scene is { } scene)
        {
            DrawLaserHistory(canvas, scene, center, scale);
            DrawScan(canvas, scene, center, scale);
            DrawPoints(canvas, scene.WallPoints, center, scale, SKColors.Black, WallOutlineColor);
            DrawPoints(canvas, scene.TemporaryPoints, center, scale, TemporaryObstacleColor, TemporaryObstacleOutlineColor);
        }

        DrawLegend(canvas, width);
        DrawRobot(canvas, center, scale, baseScale, width, height);
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _touches[e.Id] = e.Location;
                break;
            case SKTouchAction.Moved:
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
                    if (oldDistance > 0 && newDistance > 0)
                    {
                        SetZoomFactor(_zoomFactor * newDistance / oldDistance, newCenter, invalidate: false);
                    }

                    InvalidateSurface();
                }

                break;
            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
                _touches.Remove(e.Id);
                break;
        }

        e.Handled = true;
    }

    private void DrawGrid(SKCanvas canvas, SKPoint center, float scale, int width, int height)
    {
        using var gridPaint = new SKPaint
        {
            Color = new SKColor(115, 125, 130),
            StrokeWidth = _density,
            IsAntialias = true
        };
        using var axisPaint = new SKPaint
        {
            Color = new SKColor(145, 155, 160),
            StrokeWidth = _density,
            IsAntialias = true
        };
        using var textPaint = new SKPaint { Color = new SKColor(220, 225, 228), IsAntialias = true };
        using var textFont = CreateFont(8);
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
        var pixelsChanged = false;
        while (_drawnLaserCells < scene.LaserCells.Count)
        {
            var index = scene.LaserCells[_drawnLaserCells++];
            var x = index % SlamSimulator.GridWidth;
            var y = index / SlamSimulator.GridWidth;
            _laserHistory.SetPixel(x, SlamSimulator.GridHeight - 1 - y, LaserHistoryColor);
            pixelsChanged = true;
        }

        if (pixelsChanged)
        {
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

    private void DrawPoints(
        SKCanvas canvas,
        IReadOnlyList<PointF> points,
        SKPoint center,
        float scale,
        SKColor pointColor,
        SKColor outlineColor)
    {
        using var outlinePaint = new SKPaint { Color = outlineColor, IsAntialias = false };
        using var pointPaint = new SKPaint { Color = pointColor, IsAntialias = false };
        var cellSize = scale * (float)SlamSimulator.GridResolution;
        var outlineSize = cellSize * 1.7f;
        foreach (var point in points)
        {
            var screen = ToScreen(point.X, point.Y, center, scale);
            canvas.DrawRect(
                screen.X - outlineSize / 2,
                screen.Y - outlineSize / 2,
                outlineSize,
                outlineSize,
                outlinePaint);
            canvas.DrawRect(
                screen.X - cellSize / 2,
                screen.Y - cellSize / 2,
                cellSize,
                cellSize,
                pointPaint);
        }
    }

    private void DrawScan(SKCanvas canvas, MapScene scene, SKPoint center, float scale)
    {
        using var scanPaint = new SKPaint
        {
            Color = SKColors.White,
            StrokeWidth = _density,
            IsAntialias = true
        };
        var origin = ToScreen(scene.RobotPose.X, scene.RobotPose.Y, center, scale);
        var cos = Math.Cos(scene.ScanPose.Theta);
        var sin = Math.Sin(scene.ScanPose.Theta);
        foreach (var point in scene.CurrentScan)
        {
            var worldX = scene.ScanPose.X + cos * point.X - sin * point.Y;
            var worldY = scene.ScanPose.Y + sin * point.X + cos * point.Y;
            canvas.DrawLine(origin, ToScreen(worldX, worldY, center, scale), scanPaint);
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
        using var bodyPaint = new SKPaint { Color = RobotColor, IsAntialias = true };
        using var haloPaint = new SKPaint
        {
            Color = RobotColor.WithAlpha(150),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3 * _density,
            IsAntialias = true
        };
        using var outlinePaint = new SKPaint
        {
            Color = SKColors.Black,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2 * _density,
            IsAntialias = true
        };
        using var headingPaint = new SKPaint
        {
            Color = new SKColor(255, 40, 40),
            Style = SKPaintStyle.StrokeAndFill,
            StrokeWidth = 3 * _density,
            IsAntialias = true
        };
        using var labelPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var labelFont = CreateFont(9);
        using var labelBackgroundPaint = new SKPaint { Color = new SKColor(25, 34, 44, 220), IsAntialias = true };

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
        var perpendicular = new SKPoint(-direction.Y, direction.X);
        var arrowLength = 0.16f * baseScale;
        var arrowHalfWidth = 0.07f * baseScale;
        using var arrowPath = new SKPathBuilder();
        arrowPath.MoveTo(headingEnd);
        arrowPath.LineTo(
            headingEnd.X - direction.X * arrowLength + perpendicular.X * arrowHalfWidth,
            headingEnd.Y - direction.Y * arrowLength + perpendicular.Y * arrowHalfWidth);
        arrowPath.LineTo(
            headingEnd.X - direction.X * arrowLength - perpendicular.X * arrowHalfWidth,
            headingEnd.Y - direction.Y * arrowLength - perpendicular.Y * arrowHalfWidth);
        arrowPath.Close();
        using var arrow = arrowPath.Detach();
        canvas.DrawPath(arrow, headingPaint);

        canvas.DrawCircle(position, bodyRadius, outlinePaint);
        canvas.DrawRect(labelX, labelY, labelWidth + 8 * _density, labelHeight, labelBackgroundPaint);
        canvas.DrawText(label, labelX + 4 * _density, labelY + 9 * _density, SKTextAlign.Left, labelFont, labelPaint);
    }

    private void DrawLegend(SKCanvas canvas, int width)
    {
        var left = Math.Max(8 * _density, width - 228 * _density);
        var top = 16 * _density;
        using var backgroundPaint = new SKPaint { Color = new SKColor(25, 34, 44, 220), IsAntialias = true };
        using var textPaint = new SKPaint { Color = new SKColor(218, 226, 234), IsAntialias = true };
        using var textFont = CreateFont(9);
        using var wallPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var temporaryPaint = new SKPaint { Color = TemporaryObstacleColor, IsAntialias = true };
        using var historyPaint = new SKPaint { Color = LaserHistoryColor, IsAntialias = true };
        using var scanPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var robotPaint = new SKPaint { Color = RobotColor, IsAntialias = true };

        var legendWidth = 212 * _density;
        var legendHeight = 126 * _density;
        canvas.DrawRoundRect(new SKRect(left, top, left + legendWidth, top + legendHeight), 8 * _density, 8 * _density, backgroundPaint);
        DrawLegendItem(canvas, wallPaint, textPaint, textFont, left, top, "Paredes fixas", 15);
        DrawLegendItem(canvas, temporaryPaint, textPaint, textFont, left, top, "Obstáculos temporários", 37);
        DrawLegendItem(canvas, historyPaint, textPaint, textFont, left, top, "Feixes anteriores", 59);
        DrawLegendItem(canvas, scanPaint, textPaint, textFont, left, top, "Feixes atuais", 81);
        DrawLegendItem(canvas, robotPaint, textPaint, textFont, left, top, "Robô estimado", 103);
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

    private SKFont CreateFont(float size, bool bold = false) =>
        new(bold ? BoldTypeface : SKTypeface.Default, size * _density);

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
