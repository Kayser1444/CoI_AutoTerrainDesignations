using System;
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Access.Reduction
{
    /// <summary>
    /// Search an implicit grid before capturing the expensive per-tile facts.
    /// All samples are taken on the main thread. Neither the sampler nor this
    /// planning graph is retained by the worker.
    /// </summary>
    internal sealed class GlobalAccessPlanner
    {
        internal const int Step = AccessCorridor.CellSize;
        internal const float CostTarget = 1.10f;

        internal readonly struct Sample
        {
            public readonly float Height;
            public readonly float Penalty;
            public readonly Tile2i? Goal;

            public Sample(float height, float penalty, Tile2i? goal)
            {
                Height = height;
                Penalty = penalty;
                Goal = goal;
            }
        }

        private readonly Dictionary<Tile2i, Sample> m_samples = new();
        private readonly Dictionary<Tile2i, float> m_distance = new();
        private readonly Dictionary<Tile2i, Tile2i> m_previous = new();
        private readonly List<Tile2i> m_spine = new();
        private readonly HashSet<Tile2i> m_alternatives = new();

        internal int Visited { get; private set; }
        internal float Cost { get; private set; } = float.PositiveInfinity;
        internal Tile2i Goal { get; private set; }
        internal ReducedAccessDomainPlan? Domain { get; private set; }
        internal string Failure { get; private set; } = "NoGlobalCorridor";

        // The parent chain runs backwards. Show the real access tile and
        // selected goal at the ends, with one point per intermediate cell.
        internal IEnumerable<Tile2i> CoarseRoute(Tile2i physicalMax)
        {
            if (Domain == null) yield break;
            yield return Domain.SelectedSources[0];
            for (int i = m_spine.Count - 2; i > 0; --i)
                yield return new Tile2i(Math.Min(physicalMax.X, m_spine[i].X * Step + Step / 2),
                    Math.Min(physicalMax.Y, m_spine[i].Y * Step + Step / 2));
            yield return Goal;
        }

        // Trace the union of the actual 4x4 work cells after budget narrowing.
        // Keep separate branches and holes. The capture halo is only context.
        internal static IEnumerable<(Tile2i From, Tile2i To)> CorridorEdges(AccessTileCoverage origins)
        {
            foreach (Tile2i nw in origins.EnumerateTiles())
            {
                var ne = nw + new RelTile2i(4, 0);
                var sw = nw + new RelTile2i(0, 4);
                var se = nw + new RelTile2i(4, 4);
                if (!origins.Contains(nw + new RelTile2i(0, -4))) yield return (nw, ne);
                if (!origins.Contains(ne)) yield return (ne, se);
                if (!origins.Contains(sw)) yield return (se, sw);
                if (!origins.Contains(nw + new RelTile2i(-4, 0))) yield return (sw, nw);
            }
        }

        // Costs estimate travel plus work at difficult crossings. The 10%
        // envelope applies to these estimates. Only V1/V2 can price a plan.
        internal IEnumerable<int> Plan(Tile2i start, Tile2i goalMin, Tile2i goalMax,
            Tile2i physicalMax, Func<Tile2i, Sample> sample, int visitLimit,
            float workScale, int halo, long memoryLimit)
        {
            Tile2i first = AccessCorridor.Cell(start);
            Tile2i last = AccessCorridor.Cell(physicalMax);
            Tile2i min = AccessCorridor.Cell(goalMin);
            Tile2i max = AccessCorridor.Cell(goalMax);
            var open = new SortedSet<(float Priority, float Cost, int Y, int X)>();
            var goals = new List<Tile2i>();
            m_samples.Add(first, sample(first));
            m_distance.Add(first, 0f);
            open.Add((Estimate(first), 0f, first.Y, first.X));
            while (open.Count != 0 && Visited < visitLimit)
            {
                var entry = open.Min;
                open.Remove(entry);
                if (entry.Priority > Cost * CostTarget) break;
                var cell = new Tile2i(entry.X, entry.Y);
                if (entry.Cost != m_distance[cell]) continue;
                Visited++;
                yield return Visited;
                Sample here = m_samples[cell];
                if (here.Goal is Tile2i target)
                {
                    if (goals.Count == 0)
                    {
                        Goal = target;
                        Cost = entry.Cost;
                        Tile2i path = cell;
                        m_spine.Add(path);
                        while (path != first)
                        {
                            path = m_previous[path];
                            m_spine.Add(path);
                        }
                    }
                    goals.Add(cell);
                    continue;
                }
                foreach (Tile2i next in Neighbors(cell))
                {
                    if (next.X < 0 || next.Y < 0 || next.X > last.X || next.Y > last.Y)
                        continue;
                    if (!m_samples.ContainsKey(next)) m_samples.Add(next, sample(next));
                    float cost = entry.Cost + EdgeCost(cell, next);
                    if (float.IsInfinity(cost)
                        || m_distance.TryGetValue(next, out float old) && old <= cost)
                        continue;
                    m_distance[next] = cost;
                    m_previous[next] = cell;
                    open.Add((cost + Estimate(next), cost, next.Y, next.X));
                }
            }
            if (goals.Count == 0)
            {
                if (Visited >= visitLimit) Failure = "GlobalVisitLimit";
                yield break;
            }

            // Reverse search keeps competing passes through a ridge when the
            // estimated start-to-goal cost through them is close to the best.
            open.Clear();
            var remaining = new Dictionary<Tile2i, float>();
            foreach (Tile2i goal in goals)
            {
                remaining[goal] = 0f;
                open.Add((0f, 0f, goal.Y, goal.X));
            }
            while (open.Count > 0)
            {
                var entry = open.Min;
                open.Remove(entry);
                var cell = new Tile2i(entry.X, entry.Y);
                if (!m_alternatives.Add(cell)) continue;
                yield return Visited;
                foreach (Tile2i next in Neighbors(cell))
                {
                    if (!m_distance.TryGetValue(next, out float prefix)) continue;
                    float suffix = entry.Cost + EdgeCost(cell, next);
                    if (prefix + suffix > Cost * CostTarget
                        || remaining.TryGetValue(next, out float old) && old <= suffix)
                        continue;
                    remaining[next] = suffix;
                    open.Add((suffix, suffix, next.Y, next.X));
                }
            }

            m_alternatives.UnionWith(m_spine);
            // If all alternatives would exceed the capture budget, preserve
            // the complete best spine and room for a two-lane turn.
            foreach (var (includeAlternatives, padding) in new[] { (true, 24), (false, 24), (false, 8) })
            {
                IEnumerable<Tile2i> cells = includeAlternatives ? m_alternatives : m_spine;
                var origins = new HashSet<Tile2i>();
                var capture = new HashSet<Tile2i>();
                long estimate = 0;
                foreach (Tile2i cell in cells)
                {
                    yield return Visited;
                    int margin = cell == first ? Math.Max(24, padding) : padding;
                    AddBlocks(cell, margin, origins, true);
                    AddBlocks(cell, margin + halo + 4, capture, false);
                    estimate = ReducedAccessDomainPlanner.EstimateBytes(origins.Count, 16L * capture.Count);
                    if (estimate > memoryLimit) break;
                }
                if (estimate > memoryLimit || origins.Count == 0) continue;
                Domain = new ReducedAccessDomainPlan(new[] { start },
                    AccessTileCoverage.Create(origins),
                    AccessTileCoverage.Create(capture, blockSize: 4, clipMax: physicalMax),
                    Goal, padding, estimate, 1, global: true);
                Failure = string.Empty;
                yield break;
            }
            Failure = "SnapshotTooLarge";

            float Estimate(Tile2i cell)
            {
                int dx = Math.Max(0, Math.Max(min.X - cell.X, cell.X - max.X));
                int dy = Math.Max(0, Math.Max(min.Y - cell.Y, cell.Y - max.Y));
                return Step * (Math.Max(dx, dy) + 0.4142135f * Math.Min(dx, dy));
            }

            float EdgeCost(Tile2i a, Tile2i b)
            {
                Sample from = m_samples[a], to = m_samples[b];
                float travel = a.X == b.X || a.Y == b.Y ? Step : Step * 1.4142136f;
                float excess = Math.Max(0f, Math.Abs(from.Height - to.Height) - travel / 4f);
                return travel + (from.Penalty + to.Penalty) / 2f + workScale * excess * excess;
            }

            void AddBlocks(Tile2i cell, int margin, HashSet<Tile2i> blocks, bool requireCorners)
            {
                int right = physicalMax.X - (requireCorners ? 4 : 0);
                int bottom = physicalMax.Y - (requireCorners ? 4 : 0);
                int minX = Math.Max(0, (cell.X * Step - margin) & -4);
                int minY = Math.Max(0, (cell.Y * Step - margin) & -4);
                int maxX = Math.Min(right, (cell.X + 1) * Step - 1 + margin);
                int maxY = Math.Min(bottom, (cell.Y + 1) * Step - 1 + margin);
                for (int y = minY; y <= maxY; y += 4)
                    for (int x = minX; x <= maxX; x += 4)
                        blocks.Add(new Tile2i(x, y));
            }
        }

        private static IEnumerable<Tile2i> Neighbors(Tile2i cell)
        {
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                    if (x != 0 || y != 0)
                        yield return new Tile2i(cell.X + x, cell.Y + y);
        }

    }
}
