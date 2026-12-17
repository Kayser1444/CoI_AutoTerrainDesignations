using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AutoTerrainDesignations.Access.V2;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    // A relaxed route graph. Ground keeps its connected components. Construction
    // steps span four tiles and can rise or descend by one level.
    internal sealed class AccessNeuralCorridor
    {
        private readonly List<List<(int To, float Cost)>> m_edges = new();
        private readonly Dictionary<(Tile2i Position, int Level), int> m_work = new();
        private readonly Dictionary<(Tile2i Cell, int Component), int> m_ground = new();
        private readonly HashSet<int> m_starts = new();
        private readonly HashSet<(Tile2i Exit, int Level)> m_deepStarts = new();
        private readonly Dictionary<Tile2i, int> m_minimumHeight2 = new();
        private readonly Dictionary<Tile2i, (int Min2, int Max2)> m_cellHeights = new();
        private readonly HashSet<int> m_goals = new();
        private readonly HashSet<Tile2i> m_cells = new();
        private readonly HashSet<Tile2i> m_domain = new();
        private readonly Stopwatch m_timer;
        private readonly TimeSpan m_deadline;
        private readonly int m_padding;

        private readonly Worker.IAccessSearchExecutionControl? m_owner;
        private bool Stopped => m_timer.Elapsed >= m_deadline || m_owner?.CancellationRequested == true;

        internal AccessNeuralCorridor(Stopwatch timer, TimeSpan deadline, int padding,
            Worker.IAccessSearchExecutionControl? owner = null)
        {
            if (padding < 0 || padding > 8)
                throw new ArgumentOutOfRangeException(nameof(padding));
            m_owner = owner;
            m_timer = timer;
            m_deadline = deadline;
            m_padding = padding;
        }

        internal int DomainCells => m_domain.Count;
        internal int RetainedCells => m_domain.Count(m_cells.Contains);
        internal float EstimatedCost { get; private set; } = float.PositiveInfinity;

        internal IReadOnlyDictionary<Tile2i, int> MinimumHeight2 => m_minimumHeight2;
        internal IReadOnlyDictionary<Tile2i, (int Min2, int Max2)> CellHeights => m_cellHeights;

        internal HashSet<Tile2i>? Build(AccessPathRequest request, AccessBandCostNetwork? network)
        {
            AccessSearchSnapshot snapshot = request.Snapshot;
            bool single = request.RequiredWidth == 1;
            if (single)
            {
                AddSingleEndpoints(snapshot, request.Start.FixedProfileNodes, starting: true);
                AddSingleEndpoints(snapshot, request.Goal.FixedProfileNodes, starting: false);
            }
            else
                AddDoubleStarts(request);
            // A natural approach outside the build area can drive to the first
            // construction site. Seed its ground component during the flood.
            HashSet<Tile2i>? groundStarts = null;
            if (m_starts.Count == 0)
            {
                if (!single) return null;
                groundStarts = new HashSet<Tile2i>();
                var workspace = AccessSearchWorkspace.For(snapshot);
                foreach (Tile2i origin in request.Start.FixedProfileNodes)
                {
                    if (Stopped) return null;
                    if (!snapshot.TryGetFixedProfile(origin, out var profile)) continue;
                    foreach (var handoff in AccessPathSearch.GetInitialHandoffs(workspace, origin, profile))
                        groundStarts.Add(handoff.Tile);
                }
                if (groundStarts.Count == 0) return null;
            }
            foreach (Tile2i anchor in snapshot.PotentialGeneratedOrigins)
            {
                if (Stopped) return null;
                AddBands(snapshot, anchor, AccessV2TravelAxis.X, network, single);
                AddBands(snapshot, anchor, AccessV2TravelAxis.Y, network, single);
                if (m_work.Count > 500000) return null;
            }
            if (Stopped) return null;
            if (single)
                AddSingleGround(request, groundStarts);
            else
                AddGround(request);
            if (Stopped || m_goals.Count == 0)
                return null;

            // Only actual construction segments should grant generation rights.
            // Many harmless ground detours also have a low through-cost.
            var workCells = new Tile2i[m_work.Count];
            bool globalPair = !single && snapshot.GlobalOrigins != null && m_padding == 1;
            var points = single || globalPair ? new (Tile2i Position, int Level)[m_work.Count] : null;
            foreach (var pair in m_work)
            {
                if (Stopped) return null;
                workCells[pair.Value] = AccessCorridor.Cell(pair.Key.Position);
                if (points != null) points[pair.Value] = pair.Key;
            }
            float bankSlope = Math.Min(snapshot.DumpingMaterialSlope, snapshot.FallbackMiningSlope);
            var crossings = new HashSet<Tile2i>();
            for (int i = 0; i < 3 && !Stopped; i++)
            {
                int before = crossings.Count;
                float cost = FindCrossing(workCells, points, bankSlope, crossings, out bool intermediateGround);
                if (i == 0) EstimatedCost = cost;
                if (float.IsInfinity(cost) || crossings.Count == before) break;
                // Give a long, two-lane crossing one continuous climb first.
                // The wider pass still tries alternative crossings without
                // the height band or climbing-room restriction.
                if (globalPair) break;
                // A deep launch is expensive even with one crossing. For
                // surface starts like Cluster 2, try other sites for a second
                // ramp now instead of waiting for the wider pass.
                if (i == 0 && single && m_padding == 1
                    && (!intermediateGround || m_deepStarts.Count != 0)) break;
            }
            foreach (Tile2i cell in crossings) IncludeCell(cell);
            return float.IsInfinity(EstimatedCost) ? null : m_cells;
        }

        private void AddDoubleStarts(AccessPathRequest request)
        {
            AccessSearchSnapshot snapshot = request.Snapshot;
            // A mine with an entirely fixed first tier can drive to the
            // proposed crossing on projected ground. Seed every possible exit
            // in the planner, but avoid opening the entire mine to construction
            // around each backup start. The wider pass keeps all launch sites.
            var tiers = request.V2Endpoints!.StartTiers;
            bool fixedStart = m_padding == 1 && snapshot.GlobalOrigins == null
                && tiers.Count > 1 && tiers[0].All(s => s.IsSourceLaunch
                    && s.InitialTransition == null && s.LaunchSuccessor!.Delta.Count == 0);
            for (int tier = 0; tier < tiers.Count; tier++)
            foreach (AccessV2StartFrontage start in tiers[tier])
            {
                if (Stopped) return;
                AccessV2BandState state = start.LaunchSuccessor?.Next ?? start.State;
                Tile2i center = AccessV2PotentialField.GetCanonicalCenter(state);
                if (!fixedStart || tier == 0)
                {
                    Include(center);
                    Include(AccessV2PotentialField.GetCanonicalCenter(start.State));
                }
                Tile2i exit = center + new RelTile2i(
                    state.EntryDirection.X / 2, state.EntryDirection.Y / 2);
                state.Band.Lane0.GetEdge(state.EntryDirection, out int a, out int b);
                int level = (a + b) / 4;
                m_starts.Add(WorkNode(exit, level));
                if (snapshot.TryGetPreciseTerrainHeight(exit, out float surface) && surface - level > 5)
                    m_deepStarts.Add((exit, level));
            }
        }

        private static readonly Tile2i[] s_directions =
        {
            new Tile2i(4, 0), new Tile2i(-4, 0), new Tile2i(0, 4), new Tile2i(0, -4)
        };

        // A narrow route leaves a single fixed designation by its edge
        // midpoint. No adjacent second lane or V2 frontage is required.
        private void AddSingleEndpoints(AccessSearchSnapshot snapshot,
            IReadOnlyList<Tile2i> origins, bool starting)
        {
            foreach (Tile2i origin in origins)
            {
                if (Stopped) return;
                if (!snapshot.TryGetFixedProfile(origin, out var profile)) continue;
                foreach (Tile2i direction in s_directions)
                {
                    var neighbor = origin + new RelTile2i(direction.X, direction.Y);
                    if (!snapshot.IsGeneratedVOriginEligible(neighbor)) continue;
                    profile.GetEdge(direction, out int a, out int b);
                    if (a != b || (a & 1) != 0) continue;
                    Tile2i edge = origin + new RelTile2i(2 + direction.X / 2, 2 + direction.Y / 2);
                    int level = a / 2;
                    int node = WorkNode(edge, level);
                    if (!starting) { m_goals.Add(node); continue; }
                    m_starts.Add(node);
                    if (snapshot.TryGetPreciseTerrainHeight(edge, out float surface)
                        && surface - level > 5)
                        m_deepStarts.Add((edge, level));
                }
            }
        }

        // The reverse V1 field already knows which ground can reach a
        // tower goal, including allowable cleanup and diagonal rules.
        private void AddSingleGround(AccessPathRequest request, HashSet<Tile2i>? groundStarts)
        {
            var snapshot = request.Snapshot;
            if (snapshot.GroundNodes.Count == 0 && snapshot.PropCleanupByTile.Count == 0) return;
            var field = snapshot.V1GroundGoalDistance;
            if (field == null)
            {
                // With A* disabled, compute the same reverse connectivity
                // for guidance only. The exact search retains its own policy.
                var build = new AccessV1GroundGoalDistance.BuildSession(
                    snapshot.GroundNodes, snapshot.PropCleanupByTile,
                    snapshot.GoalGroundNodes, takeOwnership: true);
                while (!build.IsComplete)
                {
                    if (Stopped) return;
                    build.Advance(128);
                }
                field = build.Result;
            }
            bool hasTowerGoal = request.Goal.GroundTileNodes.Count > 0;
            int sink = GroundNode(default, -1);
            if (hasTowerGoal) m_goals.Add(sink);
            var seen = new HashSet<Tile2i>();
            var queue = new Queue<Tile2i>();
            var links = new HashSet<(int, int)>();
            int component = 0;
            foreach (Tile2i tile in snapshot.GroundNodes)
            {
                if (Stopped) return;
                if (!TryGetWork(tile, out int node)) continue;
                if (hasTowerGoal && field.TryGetDistance(tile, out float distance))
                {
                    Connect(node, sink, 2f + distance);
                    continue;
                }

                // A ramp can reach a ground region that needs a second ramp
                // before it connects to the tower. Keep its drivable cells
                // separate from other regions even when they share a cell.
                if (!seen.Add(tile)) continue;
                component++;
                queue.Enqueue(tile);
                while (queue.Count != 0)
                {
                    if (Stopped) return;
                    Tile2i here = queue.Dequeue();
                    Tile2i cell = AccessCorridor.Cell(here);
                    int from = GroundNode(cell, component);
                    if (groundStarts?.Contains(here) == true) m_starts.Add(from);
                    if (TryGetWork(here, out int work)) Connect(work, from, 2f);
                    // Diagonals require both cardinal sides to be walkable,
                    // so cardinal steps suffice for component connectivity.
                    foreach (Tile2i dir in s_directions)
                    {
                        Tile2i next = here + new RelTile2i(dir.X / 4, dir.Y / 4);
                        if (!field.CanTraverse(here, next)) continue;
                        if (seen.Add(next)) queue.Enqueue(next);
                        Tile2i other = AccessCorridor.Cell(next);
                        if (other == cell) continue;
                        int to = GroundNode(other, component);
                        if (from < to && links.Add((from, to)))
                            Connect(from, to, AccessCorridor.CellSize);
                    }
                }
            }

            bool TryGetWork(Tile2i tile, out int node)
            {
                node = -1;
                return (tile.X & 1) == 0 && (tile.Y & 1) == 0
                    && snapshot.TryGetPreciseTerrainHeight(tile, out float h)
                    && m_work.TryGetValue((tile, (int)Math.Round(h)), out node);
            }
        }

        private void AddBands(AccessSearchSnapshot snapshot, Tile2i anchor,
            AccessV2TravelAxis axis, AccessBandCostNetwork? network, bool single)
        {
            Tile2i lane = AccessV2BandProfile.GetLaneDirection(axis);
            if (!single && !snapshot.IsGeneratedVOriginEligible(AccessV2Geometry.Add(anchor, lane))) return;
            float[]? heights = AccessBandCostNetwork.Sample(snapshot, anchor, axis, single);
            if (heights == null) return;
            bool horizontal = axis == AccessV2TravelAxis.X;
            int halfWidth = single ? 2 : 4;
            Tile2i start = anchor + (horizontal
                ? new RelTile2i(0, halfWidth) : new RelTile2i(halfWidth, 0));
            Tile2i end = start + (horizontal ? new RelTile2i(4, 0) : new RelTile2i(0, 4));
            Tile2i center = start + (horizontal ? new RelTile2i(2, 0) : new RelTile2i(0, 2));
            m_domain.Add(AccessCorridor.Cell(center));
            int level = (int)Math.Round(heights.Average());
            float fixedCost = 4f + (single ? 1 : 2) * snapshot.Policy.GeneratedVFixedCost;
            AddRange(level - 5, level + 5);
            // A surface-only graph strands a deep frontage. Add a second
            // elevation range following a 1:4 climb from the closest exit.
            // The overlap allows level sections and turns before surfacing.
            int ramp = int.MaxValue;
            foreach (var source in m_deepStarts)
            {
                int distance = Math.Abs(center.X - source.Exit.X) + Math.Abs(center.Y - source.Exit.Y);
                ramp = Math.Min(ramp, source.Level + distance / 4);
            }
            if (ramp != int.MaxValue)
            {
                // A single flat designation is enough to turn on a narrow
                // ramp. Restore full landing slack in the wider pass.
                int slack = single && m_padding == 1 ? 1 : 2;
                int minimum = 2 * Math.Min(level - 5, ramp - slack);
                if (single && m_minimumHeight2.TryGetValue(center, out int otherAxis))
                    minimum = Math.Min(otherAxis, minimum);
                m_minimumHeight2[center] = minimum;
                if (ramp < level)
                    AddRange(ramp - 2, Math.Min(ramp + 2, level - 6));
            }

            void AddRange(int low, int high)
            {
                for (int z = low; z <= high; z++)
                for (int rise = -1; rise <= 1; rise++)
                {
                    int center2 = 2 * z + rise;
                    if (center2 < snapshot.MinHeight2 || center2 > snapshot.MaxHeight2) continue;
                    float work = network?.Predict(heights, z, rise) ?? 0f;
                    float cost = fixedCost + work * snapshot.LandscapingCostDistanceScale;
                    if (single && rise == 0)
                    {
                        // Both axes meet at the center of a flat landing.
                        int landing = WorkNode(center, z);
                        Connect(WorkNode(start, z), landing, cost / 2f);
                        Connect(landing, WorkNode(end, z), cost / 2f);
                    }
                    else
                        Connect(WorkNode(start, z), WorkNode(end, z + rise), cost);
                }
            }
        }

        private void AddGround(AccessPathRequest request)
        {
            AccessV2GroundGraph graph = request.Snapshot.V2GroundGraph!;
            // Work nodes must be numbered before ground nodes. A natural
            // two-lane tower approach may drive to a remote construction site.
            if (request.Snapshot.GlobalOrigins != null)
                foreach (var start in request.V2Endpoints!.StartTiers.SelectMany(t => t))
                {
                    if (start.IsSourceLaunch) continue;
                    Tile2i center = AccessV2PotentialField.GetCanonicalCenter(start.State);
                    if (graph.IsProjectedFixedGround(center) && graph.TryGetComponentId(center, out int component))
                        m_starts.Add(GroundNode(AccessCorridor.Cell(center), component));
                }
            var fixedGoals = request.Snapshot.V2FixedNavigationGraph!
                .CollectCentersForFixedOrigins(new HashSet<Tile2i>(request.Goal.FixedProfileNodes));
            foreach (Tile2i tile in graph.TraversableNodes)
            {
                if (Stopped) return;
                if (!graph.TryGetComponentId(tile, out int component)) continue;
                Tile2i cell = AccessCorridor.Cell(tile);
                int node = GroundNode(cell, component);
                if (graph.IsGoal(tile) || fixedGoals.Contains(tile)) m_goals.Add(node);
                if ((tile.X & 7) == 7) LinkGround(tile + new RelTile2i(1, 0));
                if ((tile.Y & 7) == 7) LinkGround(tile + new RelTile2i(0, 1));
                if ((tile.X & 3) == 0 && (tile.Y & 3) == 0
                    && request.Snapshot.TryGetPreciseTerrainHeight(tile, out float h)
                    && m_work.TryGetValue((tile, (int)Math.Round(h)), out int band))
                    Connect(node, band, 2f);

                void LinkGround(Tile2i neighbor)
                {
                    if (graph.IsInComponent(neighbor, component) && graph.CanTraverse(tile, neighbor))
                        Connect(node, GroundNode(AccessCorridor.Cell(neighbor), component), 8f);
                }
            }
        }

        private int WorkNode(Tile2i position, int level)
        {
            if (!m_work.TryGetValue((position, level), out int node))
            {
                node = m_edges.Count;
                m_work.Add((position, level), node);
                m_edges.Add(new List<(int, float)>());
            }
            return node;
        }

        private int GroundNode(Tile2i cell, int component)
        {
            if (!m_ground.TryGetValue((cell, component), out int node))
            {
                node = m_edges.Count;
                m_ground.Add((cell, component), node);
                m_edges.Add(new List<(int, float)>());
            }
            return node;
        }

        private void Connect(int a, int b, float cost)
        {
            m_edges[a].Add((b, cost));
            m_edges[b].Add((a, cost));
        }

        private float FindCrossing(Tile2i[] workCells, (Tile2i Position, int Level)[]? points,
            float bankSlope, HashSet<Tile2i> crossings, out bool intermediateGround)
        {
            intermediateGround = false;
            var queue = new SortedSet<(float Cost, int Node)>();
            float[] distance = Enumerable.Repeat(float.PositiveInfinity, m_edges.Count).ToArray();
            var predecessor = new int[m_edges.Count];
            foreach (int seed in m_starts)
            {
                distance[seed] = 0f;
                predecessor[seed] = -1;
                queue.Add((0f, seed));
            }
            while (queue.Count > 0 && !Stopped)
            {
                var current = queue.Min;
                queue.Remove(current);
                if (current.Cost != distance[current.Node]) continue;
                if (m_goals.Contains(current.Node))
                {
                    for (int node = current.Node; node >= 0; node = predecessor[node])
                    {
                        if (node >= workCells.Length)
                        {
                            if (node != current.Node) intermediateGround = true;
                            continue;
                        }
                        crossings.Add(workCells[node]);
                        if (points != null && m_padding == 1 && m_deepStarts.Count == 0)
                            IncludeGrade(workCells[node], points[node].Level);
                    }
                    return current.Cost;
                }
                foreach (var edge in m_edges[current.Node])
                {
                    // Penalize reuse only in the proposal graph. Every
                    // candidate retains the player's original cost settings.
                    bool reused = current.Node < workCells.Length && edge.To < workCells.Length
                        && crossings.Contains(workCells[edge.To]);
                    float cost = current.Cost + edge.Cost * (reused ? 3f : 1f);
                    if (cost >= distance[edge.To]) continue;
                    if (points != null && current.Node < points.Length && edge.To < points.Length
                        && !HasClimbingRoom(points, predecessor, current.Node, edge.To, bankSlope))
                        continue;
                    distance[edge.To] = cost;
                    predecessor[edge.To] = current.Node;
                    queue.Add((cost, edge.To));
                }
            }
            return float.PositiveInfinity;
        }

        // The relaxed graph has distinct nodes at different heights over one
        // tile. Without a bank check it can climb by repeatedly reversing on
        // that tile. Use the same octile run as the V1 switchback check. The
        // immediate edge already enforces the ramp grade. A stretch of ground
        // ends this climb. The exact search still checks the entire route.
        private static bool HasClimbingRoom((Tile2i Position, int Level)[] points,
            int[] predecessor, int current, int next, float slope)
        {
            var target = points[next];
            for (int i = predecessor[current]; i >= 0 && i < points.Length; i = predecessor[i])
            {
                var previous = points[i];
                int dx = Math.Abs(previous.Position.X - target.Position.X);
                int dy = Math.Abs(previous.Position.Y - target.Position.Y);
                if (dx == 0 && dy == 0) return false;
                float run = Math.Max(dx, dy) + 0.41421356f * Math.Min(dx, dy);
                if (Math.Abs(previous.Level - target.Level) > run * slope + 0.0001f)
                    return false;
            }
            return true;
        }

        // Keep the full range of nearby proposals. Allow two coarse cells
        // of climbing at 1:4 on either side for changes in landing position.
        // Only the first surface pass uses this elevation band.
        private void IncludeGrade(Tile2i center, int level)
        {
            const int slack = 2 * AccessCorridor.CellSize / 4;
            int low = 2 * (level - slack), high = 2 * (level + slack);
            for (int dx = -m_padding; dx <= m_padding; dx++)
            for (int dy = -m_padding; dy <= m_padding; dy++)
            {
                var cell = new Tile2i(center.X + dx, center.Y + dy);
                m_cellHeights[cell] = m_cellHeights.TryGetValue(cell, out var previous)
                    ? (Math.Min(low, previous.Min2), Math.Max(high, previous.Max2))
                    : (low, high);
            }
        }

        private void Include(Tile2i point)
            => IncludeCell(AccessCorridor.Cell(point));

        private void IncludeCell(Tile2i center)
        {
            for (int dx = -m_padding; dx <= m_padding; dx++)
            for (int dy = -m_padding; dy <= m_padding; dy++)
                m_cells.Add(new Tile2i(center.X + dx, center.Y + dy));
        }
    }
}
