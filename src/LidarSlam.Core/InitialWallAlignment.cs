using System.Drawing;

namespace LidarSlam.Core;

internal static class InitialWallAlignment
{
    private const int AngleSteps = 360;
    private const int CoarseStepSize = 4;
    private const double AngleStepRadians = Math.PI / (2 * AngleSteps);
    private const int MaximumSamples = 1200;
    private const int MinimumPoints = 7;
    private const double DistanceBin = 0.08;
    private const double MinimumLength = 0.6;
    private const double CornerTolerance = 0.25;
    private const int RefineSteps = 60;
    private const double RefineStep = Math.PI / 720;
    private const double RefineBin = 0.03;

    // Fallback alignment and initial alignment can run on the UI thread or on worker threads.
    [ThreadStatic]
    private static SearchScratch? t_scratch;

    [ThreadStatic]
    private static PointF[]? t_samples;

    public static bool TryFindRotation(IReadOnlyList<PointF> points, out double rotation)
    {
        rotation = 0;
        if (points.Count < MinimumPoints * 2)
        {
            return false;
        }

        var stride = Math.Max(1, (points.Count + MaximumSamples - 1) / MaximumSamples);
        var sampleCount = (points.Count + stride - 1) / stride;
        var sampled = t_samples ??= new PointF[MaximumSamples];
        for (var i = 0; i < sampleCount; i++)
        {
            sampled[i] = points[i * stride];
        }

        var scratch = t_scratch ??= new SearchScratch();
        scratch.Prepare(sampled, sampleCount);
        var bestScore = 0;
        var bestError = double.PositiveInfinity;
        var bestStep = -1;
        for (var step = 0; step < AngleSteps; step += CoarseStepSize)
        {
            EvaluateStep(
                scratch, sampled, sampleCount, step, ref bestScore, ref bestError, ref bestStep, ref rotation);
        }

        if (bestScore == 0)
        {
            return false;
        }

        // The coarse grid can only miss the exact bin alignment, so the neighbourhood is scored at full resolution.
        var coarseBest = bestStep;
        for (var offset = -CoarseStepSize + 1; offset < CoarseStepSize; offset++)
        {
            if (offset == 0)
            {
                continue;
            }

            var step = (coarseBest + offset + AngleSteps) % AngleSteps;
            EvaluateStep(
                scratch, sampled, sampleCount, step, ref bestScore, ref bestError, ref bestStep, ref rotation);
        }

        rotation = Refine(scratch, sampled, rotation);
        return true;
    }

    private static void EvaluateStep(
        SearchScratch scratch,
        PointF[] sampled,
        int sampleCount,
        int step,
        ref int bestScore,
        ref double bestError,
        ref int bestStep,
        ref double rotation)
    {
        var angle = step * AngleStepRadians;
        var c = Math.Cos(angle);
        var s = Math.Sin(angle);
        scratch.BeginAngle();
        for (var i = 0; i < sampleCount; i++)
        {
            var point = sampled[i];
            scratch.AddSample(i, c * point.X + s * point.Y, -s * point.X + c * point.Y);
        }

        var horizontalWallCount = 0;
        var horizontalTouched = scratch.HorizontalTouched;
        var horizontalCount = scratch.HorizontalTouchedCount;
        var horizontalWalls = scratch.HorizontalWalls;
        for (var hi = 0; hi < horizontalCount; hi++)
        {
            var index = horizontalTouched[hi];
            if (scratch.Horizontal[index].IsWall)
            {
                horizontalWalls[horizontalWallCount++] = index;
            }
        }

        var verticalWallCount = 0;
        var verticalTouched = scratch.VerticalTouched;
        var verticalCount = scratch.VerticalTouchedCount;
        var verticalWalls = scratch.VerticalWalls;
        for (var vi = 0; vi < verticalCount; vi++)
        {
            var index = verticalTouched[vi];
            if (scratch.Vertical[index].IsWall)
            {
                verticalWalls[verticalWallCount++] = index;
            }
        }

        if (horizontalWallCount > 0 || verticalWallCount > 0)
        {
            SortWallsByCount(horizontalWalls, horizontalWallCount, scratch.Horizontal);
            SortWallsByCount(verticalWalls, verticalWallCount, scratch.Vertical);
        }

        var maxVerticalCount = verticalWallCount > 0 ? scratch.Vertical[verticalWalls[0]].Count : 0;
        for (var hi = 0; hi < horizontalWallCount; hi++)
        {
            var horizontalIndex = horizontalWalls[hi];
            var h = scratch.Horizontal[horizontalIndex];
            if (h.Count + maxVerticalCount < bestScore)
            {
                break;
            }

            for (var vi = 0; vi < verticalWallCount; vi++)
            {
                var verticalIndex = verticalWalls[vi];
                var v = scratch.Vertical[verticalIndex];
                var score = h.Count + v.Count;
                if (score < bestScore)
                {
                    break;
                }

                var error = h.SquaredError + v.SquaredError;
                if (score == bestScore && error >= bestError)
                {
                    continue;
                }

                var cornerX = (verticalIndex - scratch.Offset) * DistanceBin;
                var cornerY = (horizontalIndex - scratch.Offset) * DistanceBin;
                if (cornerX < h.Min - CornerTolerance || cornerX > h.Max + CornerTolerance ||
                    cornerY < v.Min - CornerTolerance || cornerY > v.Max + CornerTolerance ||
                    !scratch.HasContinuousWall(horizontalIndex, cornerX, horizontal: true) ||
                    !scratch.HasContinuousWall(verticalIndex, cornerY, horizontal: false))
                {
                    continue;
                }

                bestScore = score;
                bestError = error;
                bestStep = step;
                rotation = angle > Math.PI / 4 ? Math.PI / 2 - angle : -angle;
            }
        }
    }

    // The wide bins that find a corner also accept tilted walls, so this pins down their actual direction:
    // the angle that concentrates the points into the fewest rows and columns.
    private static double Refine(SearchScratch scratch, PointF[] sampled, double rotation)
    {
        const int coarseStep = 4;
        var bestStep = 0;
        var bestScore = double.NegativeInfinity;
        for (var step = -RefineSteps; step <= RefineSteps; step += coarseStep)
        {
            var score = scratch.Sharpness(sampled, rotation + step * RefineStep);
            if (score > bestScore)
            {
                bestScore = score;
                bestStep = step;
            }
        }

        var fineStart = Math.Max(-RefineSteps, bestStep - coarseStep + 1);
        var fineEnd = Math.Min(RefineSteps, bestStep + coarseStep - 1);
        for (var step = fineStart; step <= fineEnd; step++)
        {
            if (step == bestStep)
            {
                continue;
            }

            var score = scratch.Sharpness(sampled, rotation + step * RefineStep);
            if (score > bestScore)
            {
                bestScore = score;
                bestStep = step;
            }
        }

        return rotation + bestStep * RefineStep;
    }

    private static void SortWallsByCount(int[] walls, int count, Line[] lines)
    {
        for (var i = 1; i < count; i++)
        {
            var index = walls[i];
            var lineCount = lines[index].Count;
            var j = i - 1;
            while (j >= 0 && lines[walls[j]].Count < lineCount)
            {
                walls[j + 1] = walls[j];
                j--;
            }

            walls[j + 1] = index;
        }
    }

    private struct Line
    {
        public int Count;
        public double Min;
        public double Max;
        public double Sum;
        public double SumSquares;
        public readonly bool IsWall => Count >= MinimumPoints && Max - Min >= MinimumLength;
        public readonly double SquaredError => SumSquares - Sum * Sum / Count;
    }

    private sealed class SearchScratch
    {
        private int _offset;
        private int _refineOffset;
        private int _sampleCount;
        private double[] _rotatedX = [];
        private double[] _rotatedY = [];
        private double[] _columns = [];
        private double[] _rows = [];
        private bool[] _columnPresent = [];
        private bool[] _rowPresent = [];
        private int[] _columnTouched = [];
        private int[] _rowTouched = [];
        private readonly List<double> _positions = new(MaximumSamples);
        private int _columnTouchedCount;
        private int _rowTouchedCount;
        private int _angleStamp;

        public void Prepare(PointF[] sampled, int sampleCount)
        {
            _sampleCount = sampleCount;
            ClearTouched();
            if (_rotatedX.Length < sampleCount)
            {
                _rotatedX = new double[sampleCount];
                _rotatedY = new double[sampleCount];
            }

            var maxAbs = 0d;
            for (var i = 0; i < sampleCount; i++)
            {
                maxAbs = Math.Max(maxAbs, Math.Max(Math.Abs(sampled[i].X), Math.Abs(sampled[i].Y)));
            }

            var maxCoordinate = maxAbs * Math.Sqrt(2);
            _offset = (int)Math.Ceiling(maxCoordinate / DistanceBin) + 2;
            var bins = _offset * 2 + 1;
            if (Horizontal.Length < bins)
            {
                Horizontal = new Line[bins];
                Vertical = new Line[bins];
                HorizontalTouched = new int[bins];
                VerticalTouched = new int[bins];
                HorizontalWalls = new int[bins];
                VerticalWalls = new int[bins];
                HorizontalRuns = new List<(double Start, double End)>[bins];
                VerticalRuns = new List<(double Start, double End)>[bins];
                HorizontalRunStamp = new int[bins];
                VerticalRunStamp = new int[bins];
                HorizontalStamp = new int[bins];
                VerticalStamp = new int[bins];
            }

            _refineOffset = (int)Math.Ceiling(maxCoordinate / RefineBin) + 4;
            var refineBins = _refineOffset * 2 + 2;
            if (_columns.Length < refineBins)
            {
                _columns = new double[refineBins];
                _rows = new double[refineBins];
                _columnPresent = new bool[refineBins];
                _rowPresent = new bool[refineBins];
                _columnTouched = new int[refineBins];
                _rowTouched = new int[refineBins];
            }
        }

        public int Offset => _offset;
        public Line[] Horizontal { get; private set; } = [];
        public Line[] Vertical { get; private set; } = [];
        public int[] HorizontalTouched { get; private set; } = [];
        public int[] VerticalTouched { get; private set; } = [];
        public int[] HorizontalWalls { get; private set; } = [];
        public int[] VerticalWalls { get; private set; } = [];
        public int HorizontalTouchedCount { get; private set; }
        public int VerticalTouchedCount { get; private set; }
        private List<(double Start, double End)>[] HorizontalRuns { get; set; } = [];
        private List<(double Start, double End)>[] VerticalRuns { get; set; } = [];
        private int[] HorizontalRunStamp { get; set; } = [];
        private int[] VerticalRunStamp { get; set; } = [];
        private int[] HorizontalStamp { get; set; } = [];
        private int[] VerticalStamp { get; set; } = [];

        public void BeginAngle()
        {
            ClearTouched();
            _angleStamp++;
            if (_angleStamp == int.MaxValue)
            {
                _angleStamp = 1;
                Array.Clear(HorizontalRunStamp);
                Array.Clear(VerticalRunStamp);
                Array.Clear(HorizontalStamp);
                Array.Clear(VerticalStamp);
            }
        }

        private void ClearTouched()
        {
            HorizontalTouchedCount = 0;
            VerticalTouchedCount = 0;
        }

        public void AddSample(int index, double x, double y)
        {
            _rotatedX[index] = x;
            _rotatedY[index] = y;
            var stamp = _angleStamp;
            var horizontalIndex = (int)Math.Round(y / DistanceBin) + _offset;
            if ((uint)horizontalIndex < (uint)Horizontal.Length)
            {
                if (HorizontalStamp[horizontalIndex] != stamp)
                {
                    HorizontalStamp[horizontalIndex] = stamp;
                    HorizontalTouched[HorizontalTouchedCount++] = horizontalIndex;
                    ref var line = ref Horizontal[horizontalIndex];
                    line.Count = 1;
                    line.Min = x;
                    line.Max = x;
                    line.Sum = y;
                    line.SumSquares = y * y;
                }
                else
                {
                    ref var line = ref Horizontal[horizontalIndex];
                    line.Count++;
                    if (x < line.Min)
                    {
                        line.Min = x;
                    }

                    if (x > line.Max)
                    {
                        line.Max = x;
                    }

                    line.Sum += y;
                    line.SumSquares += y * y;
                }
            }

            var verticalIndex = (int)Math.Round(x / DistanceBin) + _offset;
            if ((uint)verticalIndex < (uint)Vertical.Length)
            {
                if (VerticalStamp[verticalIndex] != stamp)
                {
                    VerticalStamp[verticalIndex] = stamp;
                    VerticalTouched[VerticalTouchedCount++] = verticalIndex;
                    ref var line = ref Vertical[verticalIndex];
                    line.Count = 1;
                    line.Min = y;
                    line.Max = y;
                    line.Sum = x;
                    line.SumSquares = x * x;
                }
                else
                {
                    ref var line = ref Vertical[verticalIndex];
                    line.Count++;
                    if (y < line.Min)
                    {
                        line.Min = y;
                    }

                    if (y > line.Max)
                    {
                        line.Max = y;
                    }

                    line.Sum += x;
                    line.SumSquares += x * x;
                }
            }
        }

        public bool HasContinuousWall(int index, double corner, bool horizontal)
        {
            // Many corner candidates share a wall, so its segments are computed only once per angle.
            var runsByBin = horizontal ? HorizontalRuns : VerticalRuns;
            var stamps = horizontal ? HorizontalRunStamp : VerticalRunStamp;
            var runs = runsByBin[index];
            if (stamps[index] != _angleStamp)
            {
                runs ??= new List<(double Start, double End)>();
                runs.Clear();
                FindRuns(index - _offset, horizontal, runs);
                runsByBin[index] = runs;
                stamps[index] = _angleStamp;
            }

            foreach (var (start, end) in runs!)
            {
                if (corner >= start - CornerTolerance && corner <= end + CornerTolerance)
                {
                    return true;
                }
            }

            return false;
        }

        public double Sharpness(PointF[] sampled, double angle)
        {
            var c = Math.Cos(angle);
            var s = Math.Sin(angle);
            for (var i = 0; i < _sampleCount; i++)
            {
                var point = sampled[i];
                Spread(_columns, _columnPresent, _columnTouched, ref _columnTouchedCount, c * point.X - s * point.Y);
                Spread(_rows, _rowPresent, _rowTouched, ref _rowTouchedCount, s * point.X + c * point.Y);
            }

            var score = 0d;
            for (var i = 0; i < _columnTouchedCount; i++)
            {
                var index = _columnTouched[i];
                var weight = _columns[index];
                score += weight * weight;
                _columns[index] = 0;
                _columnPresent[index] = false;
            }

            for (var i = 0; i < _rowTouchedCount; i++)
            {
                var index = _rowTouched[i];
                var weight = _rows[index];
                score += weight * weight;
                _rows[index] = 0;
                _rowPresent[index] = false;
            }

            _columnTouchedCount = 0;
            _rowTouchedCount = 0;
            return score;
        }

        private void Spread(double[] histogram, bool[] present, int[] touched, ref int touchedCount, double value)
        {
            var position = value / RefineBin;
            var bin = (int)Math.Floor(position);
            var share = position - bin;
            var index = bin + _refineOffset;
            if ((uint)index >= (uint)(histogram.Length - 1))
            {
                return;
            }

            if (!present[index])
            {
                present[index] = true;
                touched[touchedCount++] = index;
            }

            histogram[index] += 1 - share;
            var next = index + 1;
            if (!present[next])
            {
                present[next] = true;
                touched[touchedCount++] = next;
            }

            histogram[next] += share;
        }

        private void FindRuns(int bin, bool horizontal, List<(double Start, double End)> runs)
        {
            var positions = _positions;
            positions.Clear();
            var sampleCount = _sampleCount;
            for (var i = 0; i < sampleCount; i++)
            {
                var x = _rotatedX[i];
                var y = _rotatedY[i];
                if ((int)Math.Round((horizontal ? y : x) / DistanceBin) == bin)
                {
                    positions.Add(horizontal ? x : y);
                }
            }

            positions.Sort();
            var start = 0;
            for (var end = 0; end < positions.Count; end++)
            {
                if (end + 1 < positions.Count && positions[end + 1] - positions[end] <= CornerTolerance)
                {
                    continue;
                }

                if (end - start + 1 >= MinimumPoints && positions[end] - positions[start] >= MinimumLength)
                {
                    runs.Add((positions[start], positions[end]));
                }

                start = end + 1;
            }
        }
    }
}
