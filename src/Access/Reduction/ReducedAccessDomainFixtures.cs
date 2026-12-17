using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Core.Terrain;
#if ATD_REPLAY_LAB
using System;
using Mafi.Core.Entities.Static;
using AutoTerrainDesignations.Access.Worker;
using AutoTerrainDesignations.Access.V2;
#endif

namespace AutoTerrainDesignations.Access.Reduction
{
    internal static class ReducedAccessDomainFixtures
    {
        internal static bool ValidateAll(out string failure)
        {
            if (!ValidateGlobalCorridors(out failure)) return false;
            PolygonTerrainArea2i area =
                PolygonTerrainArea2i.FromRectOriginSize(
                    new Tile2i(0, 0), new RelTile2i(512, 512));
            var sources = new[]
            {
                new Tile2i(20, 24),
                new Tile2i(24, 24),
            };
            var goals = new[] { new Tile2i(460, 420) };
            if (!ReducedAccessDomainPlanner.TryPlan(
                    sources, goals, goals[0], area,
                    Tile2i.Zero, new Tile2i(511, 511),
                    0, 4, 12, 256L * 1024L * 1024L,
                    out ReducedAccessDomainPlan first,
                    out failure))
                return false;

            if (!ReducedAccessDomainPlanner.TryPlan(
                    sources.Reverse().ToArray(), goals, goals[0], area,
                    Tile2i.Zero, new Tile2i(511, 511),
                    0, 4, 12, 256L * 1024L * 1024L,
                    out ReducedAccessDomainPlan second,
                    out failure)
                || first.Fingerprint != second.Fingerprint
                || first.SearchOrigins.Count != second.SearchOrigins.Count
                || first.CaptureTiles.Count != second.CaptureTiles.Count)
            {
                failure = "Reduced coverage changed when endpoint input order changed.";
                return false;
            }

            foreach (Tile2i origin in first.SearchOrigins.EnumerateTiles())
            {
                if (!area.ContainsTile(origin)
                    || !area.ContainsTile(origin + new RelTile2i(3, 0))
                    || !area.ContainsTile(origin + new RelTile2i(0, 3))
                    || !area.ContainsTile(origin + new RelTile2i(3, 3)))
                {
                    failure = "Reduced search coverage escaped generated-area authority.";
                    return false;
                }
            }

            long boxTiles =
                ((long)first.CaptureTiles.BoundsMax.X
                    - first.CaptureTiles.BoundsMin.X + 1L)
                * ((long)first.CaptureTiles.BoundsMax.Y
                    - first.CaptureTiles.BoundsMin.Y + 1L);
            if (boxTiles <= first.CaptureTiles.Count * 2L)
            {
                failure = "Thin-corridor coverage still scales like its enclosing box.";
                return false;
            }

            if (ReducedAccessDomainPlanner.TryPlan(
                    sources, goals, goals[0], area,
                    Tile2i.Zero, new Tile2i(511, 511),
                    0, 4, 12, 8L * 1024L * 1024L,
                    out _, out _))
            {
                failure = "Reducer accepted a corridor without memory for its tiles.";
                return false;
            }

            var broadSources = new[]
            {
                new Tile2i(20, 24),
                new Tile2i(20, 300),
                new Tile2i(300, 24),
                new Tile2i(300, 300),
            };
            if (!ReducedAccessDomainPlanner.TryPlan(
                    broadSources, goals, goals[0], area,
                    Tile2i.Zero, new Tile2i(511, 511),
                    0, 4, 12, 128L * 1024L * 1024L,
                    out ReducedAccessDomainPlan partial,
                    out failure)
                || partial.SelectedSources.Count == 0
                || partial.SelectedSources.Count >= broadSources.Length)
            {
                failure = "Reducer did not admit a fitting subset of source branches.";
                return false;
            }

            Tile2i[] overlappingSources = Enumerable.Range(0, 9)
                .SelectMany(y => Enumerable.Range(0, 9)
                    .Select(x => new Tile2i(324 + x * 4, 324 + y * 4)))
                .ToArray();
            var overlappingGoal = new Tile2i(340, 340);
            if (!ReducedAccessDomainPlanner.TryPlan(
                    overlappingSources,
                    new[] { overlappingGoal },
                    overlappingGoal,
                    area,
                    Tile2i.Zero,
                    new Tile2i(511, 511),
                    0, 4, 12, 64L * 1024L * 1024L,
                    out ReducedAccessDomainPlan overlapping,
                    out failure)
                || overlapping.SelectedSources.Count != 65
                || overlapping.BuiltSourceBranchCount != 1)
            {
                failure =
                    "Reducer rebuilt a shared corridor for overlapping sources.";
                return false;
            }

            var wideningSource = new Tile2i(20, 256);
            var wideningGoal = new Tile2i(488, 256);
            const long wideningBudget = 256L * 1024L * 1024L;
            if (!ReducedAccessDomainPlanner.TryPlan(
                    new[] { wideningSource },
                    new[] { wideningGoal },
                    wideningGoal,
                    area,
                    Tile2i.Zero,
                    new Tile2i(511, 511),
                    0, 4, 12, wideningBudget,
                    out ReducedAccessDomainPlan widened,
                    out failure)
                || widened.EstimatedBytes < wideningBudget * 3L / 4L)
            {
                failure =
                    "Reducer left most of a usable widening budget unspent.";
                return false;
            }

            long captureContractEstimate =
                AccessSnapshotMemoryEstimator.EstimateRetainedBytes(
                    widened.CaptureTiles.Count,
                    widened.SearchOrigins.Count,
                    widened.SearchOrigins.Count,
                    widened.SearchOrigins.Count,
                    widened.SearchOrigins.Count,
                    widened.CaptureTiles.Count,
                    widened.CaptureTiles.Count,
                    widened.SearchOrigins.Count,
                    widened.CaptureTiles.Count,
                    widened.SearchOrigins.Count,
                    widened.CaptureTiles.Count,
                    widened.SearchOrigins.Count * 4L,
                    widened.CaptureTiles.Count);
            if (captureContractEstimate > wideningBudget)
            {
                failure =
                    "Reducer budget disagreed with snapshot preflight accounting.";
                return false;
            }

            failure = string.Empty;
            return true;
        }

        private static bool ValidateGlobalCorridors(out string failure)
        {
            // Two equally cheap passes north and south of a steep ridge.
            var start = new Tile2i(12, 116);
            var end = new Tile2i(220, 116);
            var max = new Tile2i(253, 253);
            GlobalAccessPlanner.Sample Sample(Tile2i cell) => new GlobalAccessPlanner.Sample(
                cell.X == 14 && cell.Y != 3 && cell.Y != 25 ? 30f : 0f, 0f,
                cell == AccessCorridor.Cell(end) ? end : (Tile2i?)null);
            var planner = new GlobalAccessPlanner();
            planner.Plan(start, end, end, max, Sample, 4096, 1f, 12, 256L << 20).Count();
            ReducedAccessDomainPlan? domain = planner.Domain;
            if (domain == null || !domain.IsGlobal || domain.GoalProxy != end
                || !domain.SearchOrigins.Contains(new Tile2i(112, 24))
                || !domain.SearchOrigins.Contains(new Tile2i(112, 200))
                || System.Math.Abs(planner.Cost - (4 * 8 + 22 * 8 * 1.4142136f)) > 0.01f
                || domain.CaptureTiles.Count >= 254 * 254
                || !domain.CaptureTiles.Contains(start) || !domain.CaptureTiles.Contains(end)
                || domain.CaptureTiles.EnumerateTiles().Any(t => t.X > max.X || t.Y > max.Y)
                || domain.CaptureTiles.EnumerateTiles().LongCount() != domain.CaptureTiles.Count)
            {
                failure = $"Global search lost a ridge crossing or captured the rectangle. " +
                    $"reason={planner.Failure} cost={planner.Cost} goal={domain?.GoalProxy} " +
                    $"north={domain?.SearchOrigins.Contains(new Tile2i(112, 24))} " +
                    $"south={domain?.SearchOrigins.Contains(new Tile2i(112, 200))} " +
                    $"tiles={domain?.CaptureTiles.Count}/{domain?.CaptureTiles.EnumerateTiles().LongCount()}";
                return false;
            }
            var route = planner.CoarseRoute(max).ToArray();
            var edges = GlobalAccessPlanner.CorridorEdges(AccessTileCoverage.Create(
                new[] { Tile2i.Zero, new Tile2i(4, 0) })).ToArray();
            if (route.First() != start || route.Last() != end
                || !route.Any(t => t.X == 116 && (t.Y == 28 || t.Y == 204))
                || route.Any(t => !domain.SearchOrigins.Contains(new Tile2i(t.X & -4, t.Y & -4)))
                || edges.Length != 6 || edges.Any(e => e.From.X == 4 && e.To.X == 4))
            {
                failure = "Global preview lost the ridge pass or drew an internal cell edge.";
                return false;
            }
            var limited = new GlobalAccessPlanner();
            limited.Plan(start, end, end, max, Sample, 4096, 1f, 12, 1).Count();
            if (limited.Domain != null || limited.Failure != "SnapshotTooLarge")
            {
                failure = "Global search admitted an over-budget corridor.";
                return false;
            }
            failure = string.Empty;
            return true;
        }

#if ATD_REPLAY_LAB
        // Offline only. Compare materialized V1 and V2 routes with the same
        // solver given all terrain on a small, tractable two-plateau map.
        internal static string ValidateGlobalRoutes()
        {
            if (!AutoDepthDesignation.IsGlobalSourceState(ConstructionState.InConstruction)
                || !AutoDepthDesignation.IsGlobalSourceState(ConstructionState.Constructed)
                || AutoDepthDesignation.IsGlobalSourceState(ConstructionState.Invalid)
                || AutoDepthDesignation.IsGlobalSourceState(ConstructionState.PendingDeconstruction)
                || AutoDepthDesignation.IsGlobalSourceState(ConstructionState.InDeconstruction))
                throw new InvalidOperationException("Global source tower construction state was misclassified.");

            // A full rectangle exceeds the live 1 GiB default. Verify a
            // continuous, padded spine survives the memory fallback.
            var distant = new Tile2i(992, 992);
            var diagonal = new GlobalAccessPlanner();
            diagonal.Plan(new Tile2i(16, 16), distant, distant, new Tile2i(1023, 1023),
                cell => new GlobalAccessPlanner.Sample(4f, 0f,
                    cell == AccessCorridor.Cell(distant) ? distant : (Tile2i?)null),
                250000, 1f, 48, 1024L << 20).Count();
            var corridor = diagonal.Domain ?? throw new InvalidOperationException(diagonal.Failure);
            if (corridor.EstimatedBytes > 1024L << 20 || corridor.CaptureTiles.Contains(new Tile2i(960, 8)))
                throw new InvalidOperationException("Long-distance capture exceeded its budget.");
            for (int i = 16; i <= 992; i += 4)
                if (!corridor.SearchOrigins.Contains(new Tile2i(i, i))
                    || !corridor.SearchOrigins.Contains(new Tile2i(i + 4, i)))
                    throw new InvalidOperationException("Long-distance capture lost a lane.");

            var start = new Tile2i(12, 108);
            var goal = new Tile2i(248, 112);
            var max = new Tile2i(259, 223);
            int tileCount = (max.X + 1) * (max.Y + 1);
            const int cliff = 128;
            var planner = new GlobalAccessPlanner();
            planner.Plan(start, goal, goal, max, cell => new GlobalAccessPlanner.Sample(
                cell.X * GlobalAccessPlanner.Step < cliff ? 4f : 5f,
                0f, cell == AccessCorridor.Cell(goal) ? goal : (Tile2i?)null),
                1000, 1f, 48, 1024L << 20).Count();
            var domain = planner.Domain ?? throw new InvalidOperationException(planner.Failure);
            if (domain.CaptureTiles.Count >= tileCount)
                throw new InvalidOperationException("Expected a partial snapshot.");
            var reports = new List<string>();
            foreach (int width in new[] { 1, 2 })
            {
                float reference = Solve(width, null);
                float candidate = Solve(width, domain);
                if (candidate > reference * GlobalAccessPlanner.CostTarget)
                    throw new InvalidOperationException($"V{width} cost {candidate} exceeded target for {reference}.");
                reports.Add($"V{width} full={reference} global={candidate}");
                reports.Add($"V{width} forestry={Solve(width, domain, planted: true)}");
            }
            return $"Global diagonal captured={corridor.CaptureTiles.Count}/1048576 " +
                $"plateaus captured={domain.CaptureTiles.Count}/{tileCount} " + string.Join(" ", reports);

            float Solve(int width, ReducedAccessDomainPlan? mask, bool planted = false)
            {
                // As in the live snapshot, planting around the entire tower
                // and goal leaves ground navigable but forbids generation.
                bool Forestry(Tile2i tile) => planted && (tile.X < 48 || tile.X >= 216);
                bool Obstructed(Tile2i tile) => planted && tile.X == 32 && tile.Y >= 96 && tile.Y <= 120;
                var flat = new AccessHeightProfile(8, 8, 8, 8);
                var profiles = new Dictionary<Tile2i, AccessHeightProfile> { [start] = flat };
                if (width == 2) profiles[start + new RelTile2i(0, 4)] = flat;
                var heights = new Dictionary<Tile2i, int>();
                var centers = new Dictionary<Tile2i, int>();
                var ground = new List<Tile2i>();
                for (int y = 0; y <= max.Y; y++)
                    for (int x = 0; x <= max.X; x++)
                    {
                        var tile = new Tile2i(x, y);
                        if (mask != null && !mask.CaptureTiles.Contains(tile)) continue;
                        heights[tile] = x < cliff ? 8 : 10;
                        if ((x < cliff - 4 || x >= cliff + 4) && !Obstructed(tile)
                            && !profiles.ContainsKey(new Tile2i(x & -4, y & -4)))
                            ground.Add(tile);
                        if (x % 4 == 0 && y % 4 == 0 && x + 4 <= max.X && y + 4 <= max.Y
                            && !Forestry(tile) && (mask == null || mask.SearchOrigins.Contains(tile)))
                            centers[tile] = heights[tile];
                    }
                var snapshot = new AccessSearchSnapshot(mask?.SearchOrigins.BoundsMin ?? Tile2i.Zero,
                    mask?.SearchOrigins.BoundsMax ?? new Tile2i((max.X - 4) & -4, (max.Y - 4) & -4),
                    start, 6, 12, true, true, true,
                    1f, 1f, heights, centers, profiles, profiles.Keys, ground, new[] { goal },
                    Array.Empty<Tile2i>(), Array.Empty<Tile2i>(), Array.Empty<AccessDurabilityCorner>(),
                    physicalTerrainMin: Tile2i.Zero, physicalTerrainMax: max, vehicleWidth: width == 2 ? 5 : 3,
                    policy: AccessSearchPolicySnapshot.MiningExperiment(1f),
                    captureCoverage: mask?.CaptureTiles, globalOrigins: mask?.SearchOrigins);
                var request = new AccessPathRequest("plateaus", snapshot,
                    new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, profiles.Keys),
                    new AccessPathEndpoint(AccessPathEndpointKind.GroundTiles, new[] { goal }),
                    width, AccessPathIntent.ConstructAccessway, float.MaxValue,
                    width == 2 ? AccessV2FrontageDiscovery.Build(snapshot, profiles.Keys) : null);
                bool offered = false;
                var stages = new List<AccessSearchStage>();
                var outcome = mask == null
                    ? AccessSearchExecutionCore.Execute(request)
                    : AccessHybridSearch.Execute(request, 60, 3,
                        () => AccessBandCostNetwork.LoadEmbedded(width == 1), null,
                        (_, pass, __) =>
                        {
                            offered = true;
                            reports.Add($"V{width} offer={pass}");
                        }, stageChanged: stage =>
                        {
                            if (offered && stage is AccessSearchStage.FullAStar or AccessSearchStage.FullDijkstra)
                                throw new InvalidOperationException($"V{width} restarted the full search after a valid global route.");
                            stages.Add(stage);
                        });
                if (mask != null && (!stages.Contains(AccessSearchStage.Wider) || !stages.Contains(AccessSearchStage.Local)))
                    throw new InvalidOperationException($"V{width} lost global widening or local refinement.");
                var result = outcome.SearchResult;
                if (!result.Success || !outcome.Plan.IsValid || outcome.Plan.Designations.Count == 0
                    || !profiles.ContainsKey(result.StartOrigin)
                    || result.ReachedGoalKind != AccessReachedGoalKind.TowerGround
                    || (result.V2Route?.GroundPath.LastOrDefault() ?? result.Path.LastOrDefault().Position) != goal
                    || (result.V2Route?.GroundPath ?? result.Path.Where(node => node.IsGround)
                        .Select(node => node.Position)).Any(Obstructed)
                    || outcome.Plan.Designations.Any(item => Forestry(item.Origin))
                    || outcome.Plan.CleanupOrigins.Any(item => Forestry(item.Origin))
                    || mask != null && outcome.Plan.Designations.Any(item => !mask.SearchOrigins.Contains(item.Origin)))
                    throw new InvalidOperationException($"V{width} global={mask != null} forestry={planted} " +
                        $"search={result.FailureReason} plan={outcome.Plan.FailureReason} work={outcome.Plan.Designations.Count}");
                return result.Cost;
            }
        }
#endif
    }
}
