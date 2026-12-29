using System.Drawing;

namespace LidarSlam.Core;

internal static class ScanLocalizer
{
    private const int MinimumPoints = 20;
    private const int MaximumSamples = 120;
    private const int CandidatesPerQuadrant = 3;
    private const int QuadrantPoolSize = 8;
    private const int LocalAngleSteps = 8;
    private const int RefineAngleSteps = 2;
    private const int RefineTranslationSteps = 2;
    private const double SearchRadius = 1;
    private const double SearchStep = 0.1;
    private const double AngleStep = Math.PI / 90;
    private const double DistinctDistance = 0.25;
    private const double DistinctDistanceSquared = DistinctDistance * DistinctDistance;
    private const double CostLimit = 0.2;
    private const double InlierDistance = 0.1;
    private const double MinimumInliers = 0.6;
    private const double AmbiguityMargin = 0.08;
    private const double SymmetryCostTolerance = 0.0005;
    private const double GridResolutionSquared = SlamSimulator.GridResolution * SlamSimulator.GridResolution;
    private const double SymmetryCostToleranceCellsSquared = SymmetryCostTolerance / GridResolutionSquared;
    private static readonly int CostLimitCellsSquared = (int)Math.Round(CostLimit * CostLimit / GridResolutionSquared);
    private static readonly int InlierDistanceCellsSquared =
        (int)Math.Round(InlierDistance * InlierDistance / GridResolutionSquared);
    private static readonly int FullRotationSteps = (int)Math.Round(2 * Math.PI / AngleStep);
    private static readonly TranslationOffset[] TranslationOffsets = CreateTranslationOffsets();

    // Tracking runs on the UI thread while USB scans locate on a worker thread, so the scratch stays per thread.
    [ThreadStatic]
    private static SearchScratch? t_scratch;

    [ThreadStatic]
    private static PointF[]? t_samples;

    private static TranslationOffset[] CreateTranslationOffsets()
    {
        var steps = (int)Math.Round(SearchRadius / SearchStep);
        var cellsPerStep = (int)Math.Round(SearchStep / SlamSimulator.GridResolution);
        var offsets = new List<TranslationOffset>((steps * 2 + 1) * (steps * 2 + 1))
        {
            new(0, 0, 0, 0)
        };
        for (var x = -steps; x <= steps; x++)
        {
            for (var y = -steps; y <= steps; y++)
            {
                if (x != 0 || y != 0)
                {
                    offsets.Add(new TranslationOffset(x * cellsPerStep, y * cellsPerStep, x * SearchStep, y * SearchStep));
                }
            }
        }

        offsets.Sort((first, second) =>
        {
            var distance = (first.X * first.X + first.Y * first.Y)
                .CompareTo(second.X * second.X + second.Y * second.Y);
            if (distance != 0)
            {
                return distance;
            }

            var x = first.X.CompareTo(second.X);
            return x != 0 ? x : first.Y.CompareTo(second.Y);
        });
        return offsets.ToArray();
    }

    // The map is never changed here: the pose must fit the walls, not the other way around.
    public static bool TryLocate(
        IReadOnlyList<PointF> scan, Pose2D previous, int[] distances, out Pose2D pose, out double error)
    {
        pose = previous;
        error = double.NaN;
        if (scan.Count < MinimumPoints)
        {
            return false;
        }

        var stride = (scan.Count + MaximumSamples - 1) / MaximumSamples;
        var sampleCount = (scan.Count + stride - 1) / stride;
        var samples = t_samples ??= new PointF[MaximumSamples];
        for (var i = 0; i < sampleCount; i++)
        {
            samples[i] = scan[i * stride];
        }

        var scratch = t_scratch ??= new SearchScratch();
        var angles = scratch.Angles;

        // Tracking looks near the previous heading first, so the corner search only runs when needed.
        var localCount = BuildLocalAngles(previous.Theta, angles);
        if (TrySearch(
                samples, sampleCount, previous, distances, angles.AsSpan(0, localCount), scratch, out pose, out error))
        {
            return true;
        }

        if (InitialWallAlignment.TryFindRotation(scan, out var rotation))
        {
            var alignedCount = BuildAlignedAngles(rotation, angles);
            if (TrySearch(
                    samples, sampleCount, previous, distances, angles.AsSpan(0, alignedCount), scratch,
                    out pose, out error))
            {
                return true;
            }
        }

        for (var step = 0; step < FullRotationSteps; step++)
        {
            angles[step] = previous.Theta + step * AngleStep;
        }

        return TrySearch(
            samples, sampleCount, previous, distances, angles.AsSpan(0, FullRotationSteps), scratch,
            out pose, out error);
    }

    private static int BuildLocalAngles(double previousTheta, double[] angles)
    {
        var count = 0;
        angles[count++] = previousTheta;
        for (var step = 1; step <= LocalAngleSteps; step++)
        {
            angles[count++] = previousTheta + step * AngleStep;
            angles[count++] = previousTheta - step * AngleStep;
        }

        return count;
    }

    private static int BuildAlignedAngles(double rotation, double[] angles)
    {
        var count = 0;
        for (var quadrant = 0; quadrant < 4; quadrant++)
        {
            var baseAngle = rotation + quadrant * Math.PI / 2;
            angles[count++] = baseAngle - AngleStep;
            angles[count++] = baseAngle;
            angles[count++] = baseAngle + AngleStep;
        }

        return count;
    }

    private static bool TrySearch(
        PointF[] samples, int sampleCount, Pose2D previous, int[] distances, ReadOnlySpan<double> angles,
        SearchScratch scratch, out Pose2D pose, out double error)
    {
        pose = previous;
        error = double.NaN;

        var cellX = scratch.CellX;
        var cellY = scratch.CellY;
        var cellRow = scratch.CellRow;
        Array.Clear(scratch.QuadrantCounts);

        foreach (var angle in angles)
        {
            // Every translation step is a whole number of cells, so each point is converted only once.
            var c = Math.Cos(angle);
            var s = Math.Sin(angle);
            var minX = int.MaxValue;
            var maxX = int.MinValue;
            var minY = int.MaxValue;
            var maxY = int.MinValue;
            for (var i = 0; i < sampleCount; i++)
            {
                var point = samples[i];
                var x = ToCell(previous.X + c * point.X - s * point.Y, SlamSimulator.GridOriginX);
                var y = ToCell(previous.Y + s * point.X + c * point.Y, SlamSimulator.GridOriginY);
                cellX[i] = x;
                cellY[i] = y;
                cellRow[i] = y * SlamSimulator.GridWidth + x;
                if (x < minX)
                {
                    minX = x;
                }

                if (x > maxX)
                {
                    maxX = x;
                }

                if (y < minY)
                {
                    minY = y;
                }

                if (y > maxY)
                {
                    maxY = y;
                }
            }

            var theta = Wrap(angle);
            var quadrant = QuadrantOf(theta, previous.Theta);
            foreach (var offset in TranslationOffsets)
            {
                OfferCandidate(
                    cellX, cellY, cellRow, sampleCount, minX, maxX, minY, maxY,
                    offset.CellX, offset.CellY, new Pose2D(previous.X + offset.X, previous.Y + offset.Y, theta),
                    distances, scratch, quadrant);
            }
        }

        // Keeping the best poses of every quadrant exposes symmetric solutions.
        var refined = scratch.Refined;
        var refinedCount = 0;
        for (var quadrant = 0; quadrant < 4; quadrant++)
        {
            var pool = scratch.QuadrantPool[quadrant];
            var count = Math.Min(scratch.QuadrantCounts[quadrant], CandidatesPerQuadrant);
            for (var i = 0; i < count; i++)
            {
                refined[refinedCount++] = Refine(samples, sampleCount, pool[i], distances, scratch);
            }
        }

        if (refinedCount == 0)
        {
            return false;
        }

        var best = refined[0];
        for (var i = 1; i < refinedCount; i++)
        {
            if (refined[i].Cost < best.Cost)
            {
                best = refined[i];
            }
        }

        var chosen = best;
        var chosenDelta = AngleBetween(best.Pose, previous);
        for (var i = 0; i < refinedCount; i++)
        {
            var candidate = refined[i];
            if (candidate.Cost > best.Cost + SymmetryCostToleranceCellsSquared ||
                AngleBetween(candidate.Pose, best.Pose) <= Math.PI / 4)
            {
                continue;
            }

            var delta = AngleBetween(candidate.Pose, previous);
            if (delta < chosenDelta)
            {
                chosen = candidate;
                chosenDelta = delta;
            }
        }

        if (chosen.Inliers < MinimumInliers)
        {
            return false;
        }

        for (var i = 0; i < refinedCount; i++)
        {
            var candidate = refined[i];
            if (AngleBetween(candidate.Pose, chosen.Pose) <= Math.PI / 4 &&
                Distance(candidate.Pose, chosen.Pose) > DistinctDistance - SearchStep / 2 &&
                candidate.Inliers >= chosen.Inliers - AmbiguityMargin)
            {
                return false;
            }
        }

        pose = chosen.Pose;
        error = chosen.Cost * GridResolutionSquared;
        return true;
    }

    private static void OfferCandidate(
        int[] cellX, int[] cellY, int[] cellRow, int sampleCount,
        int minCellX, int maxCellX, int minCellY, int maxCellY,
        int offsetX, int offsetY, Pose2D pose, int[] distances, SearchScratch scratch, int quadrant)
    {
        var pool = scratch.QuadrantPool[quadrant];
        var count = scratch.QuadrantCounts[quadrant];
        var bound = count >= CandidatesPerQuadrant
            ? pool[CandidatesPerQuadrant - 1].Cost * sampleCount
            : double.PositiveInfinity;

        var cost = 0;
        var inliers = 0;
        if (minCellX + offsetX >= 0 && maxCellX + offsetX < SlamSimulator.GridWidth &&
            minCellY + offsetY >= 0 && maxCellY + offsetY < SlamSimulator.GridHeight)
        {
            var offset = offsetY * SlamSimulator.GridWidth + offsetX;
            for (var i = 0; i < sampleCount; i++)
            {
                var distance = distances[cellRow[i] + offset];
                cost += distance < CostLimitCellsSquared ? distance : CostLimitCellsSquared;
                if (distance <= InlierDistanceCellsSquared)
                {
                    inliers++;
                }

                // A partial sum above the bound can only grow, so this candidate cannot enter the pool.
                if (cost >= bound)
                {
                    return;
                }
            }
        }
        else
        {
            for (var i = 0; i < sampleCount; i++)
            {
                var x = cellX[i] + offsetX;
                var y = cellY[i] + offsetY;
                var distance = (uint)x < (uint)SlamSimulator.GridWidth && (uint)y < (uint)SlamSimulator.GridHeight
                    ? distances[y * SlamSimulator.GridWidth + x]
                    : int.MaxValue;
                cost += distance < CostLimitCellsSquared ? distance : CostLimitCellsSquared;
                if (distance <= InlierDistanceCellsSquared)
                {
                    inliers++;
                }

                if (cost >= bound)
                {
                    return;
                }
            }
        }

        InsertCandidate(scratch, quadrant, new Candidate(pose, (double)cost / sampleCount, (double)inliers / sampleCount));
    }

    private static void InsertCandidate(SearchScratch scratch, int quadrant, Candidate candidate)
    {
        var pool = scratch.QuadrantPool[quadrant];
        var count = scratch.QuadrantCounts[quadrant];
        var insert = 0;
        while (insert < count && pool[insert].Cost <= candidate.Cost)
        {
            insert++;
        }

        if (insert == count && count == QuadrantPoolSize)
        {
            return;
        }

        var sorted = scratch.SortedPool;
        var merged = 0;
        for (var i = 0; i < count; i++)
        {
            if (i == insert)
            {
                sorted[merged++] = candidate;
            }

            sorted[merged++] = pool[i];
        }

        if (insert == count)
        {
            sorted[merged++] = candidate;
        }

        var kept = 0;
        for (var i = 0; i < merged && kept < QuadrantPoolSize; i++)
        {
            var value = sorted[i];
            var distinct = true;
            for (var j = 0; j < kept; j++)
            {
                if (DistanceSquared(value.Pose, pool[j].Pose) <= DistinctDistanceSquared)
                {
                    distinct = false;
                    break;
                }
            }

            if (distinct)
            {
                pool[kept++] = value;
            }
        }

        scratch.QuadrantCounts[quadrant] = kept;
    }

    private static Candidate Refine(
        PointF[] samples, int sampleCount, Candidate start, int[] distances, SearchScratch scratch)
    {
        var best = start;
        var cellX = scratch.CellX;
        var cellY = scratch.CellY;
        var cellRow = scratch.CellRow;
        for (var angle = -RefineAngleSteps; angle <= RefineAngleSteps; angle++)
        {
            var theta = Wrap(start.Pose.Theta + angle * AngleStep / 4);
            var c = Math.Cos(theta);
            var s = Math.Sin(theta);
            var minX = int.MaxValue;
            var maxX = int.MinValue;
            var minY = int.MaxValue;
            var maxY = int.MinValue;
            for (var i = 0; i < sampleCount; i++)
            {
                var point = samples[i];
                var x = ToCell(start.Pose.X + c * point.X - s * point.Y, SlamSimulator.GridOriginX);
                var y = ToCell(start.Pose.Y + s * point.X + c * point.Y, SlamSimulator.GridOriginY);
                cellX[i] = x;
                cellY[i] = y;
                cellRow[i] = y * SlamSimulator.GridWidth + x;
                if (x < minX)
                {
                    minX = x;
                }

                if (x > maxX)
                {
                    maxX = x;
                }

                if (y < minY)
                {
                    minY = y;
                }

                if (y > maxY)
                {
                    maxY = y;
                }
            }

            for (var x = -RefineTranslationSteps; x <= RefineTranslationSteps; x++)
            {
                for (var y = -RefineTranslationSteps; y <= RefineTranslationSteps; y++)
                {
                    var pose = new Pose2D(
                        start.Pose.X + x * SlamSimulator.GridResolution,
                        start.Pose.Y + y * SlamSimulator.GridResolution,
                        theta);
                    var allInside = minX + x >= 0 && maxX + x < SlamSimulator.GridWidth &&
                        minY + y >= 0 && maxY + y < SlamSimulator.GridHeight;
                    var candidate = Evaluate(cellX, cellY, cellRow, sampleCount, x, y, pose, distances, allInside);
                    if (candidate.Cost < best.Cost)
                    {
                        best = candidate;
                    }
                }
            }
        }

        return best;
    }

    private static Candidate Evaluate(
        int[] cellX, int[] cellY, int[] cellRow, int sampleCount, int offsetX, int offsetY, Pose2D pose,
        int[] distances, bool allInside)
    {
        var cost = 0;
        var inliers = 0;
        if (allInside)
        {
            var offset = offsetY * SlamSimulator.GridWidth + offsetX;
            for (var i = 0; i < sampleCount; i++)
            {
                var distance = distances[cellRow[i] + offset];
                cost += distance < CostLimitCellsSquared ? distance : CostLimitCellsSquared;
                if (distance <= InlierDistanceCellsSquared)
                {
                    inliers++;
                }
            }
        }
        else
        {
            for (var i = 0; i < sampleCount; i++)
            {
                var x = cellX[i] + offsetX;
                var y = cellY[i] + offsetY;
                var distance = (uint)x < (uint)SlamSimulator.GridWidth && (uint)y < (uint)SlamSimulator.GridHeight
                    ? distances[y * SlamSimulator.GridWidth + x]
                    : int.MaxValue;
                cost += distance < CostLimitCellsSquared ? distance : CostLimitCellsSquared;
                if (distance <= InlierDistanceCellsSquared)
                {
                    inliers++;
                }
            }
        }

        return new Candidate(pose, (double)cost / sampleCount, (double)inliers / sampleCount);
    }

    private static int ToCell(double value, double origin) =>
        (int)Math.Round((value - origin) / SlamSimulator.GridResolution);

    private static int QuadrantOf(double theta, double previousTheta) =>
        (int)Math.Floor(Wrap(theta - previousTheta) / (Math.PI / 2) + 0.5) & 3;

    private static double Distance(Pose2D first, Pose2D second) =>
        Math.Sqrt(DistanceSquared(first, second));

    private static double DistanceSquared(Pose2D first, Pose2D second)
    {
        var dx = first.X - second.X;
        var dy = first.Y - second.Y;
        return dx * dx + dy * dy;
    }

    private static double AngleBetween(Pose2D first, Pose2D second) => Math.Abs(Wrap(first.Theta - second.Theta));

    private static double Wrap(double angle) => Math.IEEERemainder(angle, 2 * Math.PI);

    private readonly record struct Candidate(Pose2D Pose, double Cost, double Inliers);

    private readonly record struct TranslationOffset(int CellX, int CellY, double X, double Y);

    private sealed class SearchScratch
    {
        public SearchScratch()
        {
            CellX = new int[MaximumSamples];
            CellY = new int[MaximumSamples];
            CellRow = new int[MaximumSamples];
            for (var quadrant = 0; quadrant < QuadrantPool.Length; quadrant++)
            {
                QuadrantPool[quadrant] = new Candidate[QuadrantPoolSize];
            }
        }

        public double[] Angles { get; } = new double[FullRotationSteps];
        public int[] CellX { get; }
        public int[] CellY { get; }
        public int[] CellRow { get; }
        public Candidate[][] QuadrantPool { get; } = new Candidate[4][];
        public int[] QuadrantCounts { get; } = new int[4];
        public Candidate[] SortedPool { get; } = new Candidate[QuadrantPoolSize + 1];
        public Candidate[] Refined { get; } = new Candidate[4 * CandidatesPerQuadrant];
    }
}
