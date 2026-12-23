// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using Mafi;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Entities.Static;
using Mafi.Core.PathFinding;
using Mafi.Core.Terrain;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Access.Reduction;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // A planned tower already supplies its access position and vehicle settings.
        // Only a ghost in the destination changes which kind of route was requested.
        internal static bool IsGlobalSourceState(ConstructionState state)
            => state is ConstructionState.InConstruction or ConstructionState.Constructed;

        private static bool IsGlobalDestination(MineTower tower, PolygonTerrainArea2i? expected = null)
        {
            if (!GlobalPathfinder || tower.IsDestroyed
                || GetSelectedOre(tower) != null || s_desigManager == null || s_entitiesManager == null)
                return false;
            bool Reject(string reason)
            {
                LogExperimentalAccessDebug($"[ATD Global Pathfinder] tower={tower.Id} " +
                    $"sourceState={tower.ConstructionState} skipped={reason}");
                return false;
            }
            if (!IsGlobalSourceState(tower.ConstructionState)) return Reject("InvalidSource");
            PolygonTerrainArea2i area = tower.Area;
            if (area.IsEmpty) return Reject("EmptyPolygon");
            if (expected.HasValue)
            {
                var previous = expected.Value.Polygon.Vertices;
                var current = area.Polygon.Vertices;
                if (previous.Length != current.Length) return Reject("DestinationChanged");
                for (int i = 0; i < previous.Length; i++)
                    if (previous[i] != current[i]) return Reject("DestinationChanged");
            }

            bool Intersects(IStaticEntity entity)
            {
                Tile2i center = entity.CenterTile.Xy;
                if (area.ContainsTile(center)) return true;
                var tiles = entity.OccupiedTiles;
                for (int i = 0; i < tiles.Length; i++)
                    if (area.ContainsTile(center + tiles[i].RelCoord)) return true;
                return false;
            }

            if (Intersects(tower)) return Reject("SourceInsideDestination");
            foreach (var designation in SelectDesignationsInAreaChunked(area.BoundingBoxMin, area.BoundingBoxMax))
            {
                if (designation.IsForestry) continue;
                foreach (Tile2i tile in EnumerateDesignatableTileCells(designation.OriginTileCoord))
                    if (area.ContainsTile(tile)) return Reject($"DesignationAt{designation.OriginTileCoord}");
            }
            foreach (IAreaManagingTower other in s_entitiesManager.GetAllEntitiesOfType<IAreaManagingTower>())
                if (other.Id != tower.Id && other is IStaticEntity entity && IsUnstartedTowerGhost(entity)
                    && (Intersects(entity) || area.ContainsTile(
                        GetTowerAccessPosition(other, area.BoundingBoxMin, area.BoundingBoxMax))))
                    return Reject($"DestinationGhost id={other.Id}");
            return true;
        }

        private static IEnumerator CreateGlobalAccessway(MineTower tower, PolygonTerrainArea2i destination,
            ATDTowerSettings settings, object panel)
        {
            if (!IsGlobalDestination(tower, destination)) yield break;
            if (settings.RampWidth is not (1 or 2) || !ShouldGenerateAccessways(tower))
            {
                LogExperimentalAccessDebug("[ATD Global Pathfinder] accessway generation disabled");
                yield break;
            }
            var result = new PlannedTowerAccessResult();
            var completion = new CreateDesignationsAccessRequestCompletion();
            string fingerprint = $"global|{CurrentTerrainDesignationRevision}|{destination.BoundingBoxMin}" +
                $"|{destination.BoundingBoxMax}|{settings.RampWidth}|{settings.VehicleClearance}";
            IEnumerator request = AwaitCreateDesignationsAccessRequest(
                tower, settings, BuildCreateDesignationsAccessOwnerKey(tower, "global-pathfinder"),
                fingerprint,
                slice => RunCreateDesignationsAccessRampWithDebugGate(
                    slice, RunGlobalPathfinder(tower, destination, slice, result)),
                () => result.Connected ? ATDAccesswayRequestResult.Succeeded()
                    : ATDAccesswayRequestResult.Failed(result.FailureReason ?? "GlobalCorridorInconclusive",
                        retryEligible: false),
                completion);
            try { while (request.MoveNext()) yield return request.Current; }
            finally { (request as IDisposable)?.Dispose(); }
            if (tower.IsDestroyed) yield break;
            if (completion.Snapshot.State == ATDAccesswayRequestState.Failed)
                NotifyAccessPlanningFailure(tower, s_rampAccessFailedNotificationProto);
            if (result.Connected)
            {
                OreCompositionPanel.ResetContent(panel);
                DesignationPanel.RefreshDisplays(panel);
            }
        }

        private static IEnumerator RunGlobalPathfinder(MineTower tower, PolygonTerrainArea2i destination,
            ExperimentalAccessSliceControl slice, PlannedTowerAccessResult result)
        {
            if (!IsGlobalDestination(tower, destination) || s_desigManager == null
                || s_miningProto == null || s_levelingProto == null || s_vehiclePathFindingManager == null)
                yield break;
            slice.ReportPhase("Planning global corridor");
            RefreshPathabilityAndInvalidateReachability();
            TerrainManager terrain = s_desigManager.TerrainManager;
            var pathParams = GetExcavatorPathFindingParamsForTower(tower, out _);
            IPathabilityProvider provider = s_vehiclePathFindingManager.PathabilityProvider;
            Tile2i access = GetTowerAccessPosition(tower, destination.BoundingBoxMin, destination.BoundingBoxMax);
            Tile2i seed = FindNearestPathableTile(access, provider, pathParams);
            if (!provider.IsPathable(seed, pathParams.PathabilityQueryMask))
            {
                result.FailureReason = "NoDrivableTowerApproach";
                yield break;
            }

            var policy = AccessSearchPolicySnapshot.Capture();
            bool avoidOcean = AccessAvoidOcean;
            var mapMax = new Tile2i(terrain.TerrainSize.X - 1, terrain.TerrainSize.Y - 1);
            Tile2i min = destination.BoundingBoxMin, max = destination.BoundingBoxMax;
            GlobalAccessPlanner.Sample Sample(Tile2i cell)
            {
                const int step = GlobalAccessPlanner.Step;
                int left = cell.X * step, bottom = cell.Y * step;
                int right = Math.Min(mapMax.X, left + step - 1);
                int top = Math.Min(mapMax.Y, bottom + step - 1);
                // Sample each 4x4 quadrant. An impassable patch may still be
                // traversable after grading, so charge a finite penalty.
                float height = 0f, penalty = 0f;
                for (int y = bottom + 2; y < bottom + step; y += 4)
                    for (int x = left + 2; x < left + step; x += 4)
                    {
                        var tile = new Tile2i(Math.Min(right, x), Math.Min(top, y));
                        height += terrain.GetHeight(tile).Value.ToFloat() / 4f;
                        if (avoidOcean && terrain.IsOcean(tile)) penalty += step * 8;
                        else if (!provider.IsPathable(tile, pathParams.PathabilityQueryMask))
                            penalty += step / 2f;
                    }
                // A tiny or concave destination need not contain a sample.
                Tile2i? goal = null;
                for (int y = Math.Max(bottom, min.Y); y <= Math.Min(top, max.Y) && !goal.HasValue; y++)
                    for (int x = Math.Max(left, min.X); x <= Math.Min(right, max.X); x++)
                    {
                        var tile = new Tile2i(x, y);
                        if (!destination.ContainsTile(tile) || avoidOcean && terrain.IsOcean(tile)
                            || !provider.IsPathable(tile, pathParams.PathabilityQueryMask)) continue;
                        goal = tile;
                        break;
                    }
                return new GlobalAccessPlanner.Sample(height, penalty, goal);
            }

            int halo = Math.Max(RAMP_ACCESS_SEARCH_MARGIN_TILES, policy.CandidateRayMaxDistance + policy.RayEndBuffer);
            var planner = new GlobalAccessPlanner();
            var timer = Stopwatch.StartNew();
            foreach (int _ in planner.Plan(seed, min, max, mapMax, Sample, policy.MaxVisitedNodes,
                policy.LandscapingCostDistanceScale * policy.DirectWorkWeight, halo,
                policy.SnapshotMemoryCeilingMiB * 1024L * 1024L))
            {
                if (slice.CancellationRequested) yield break;
                if (timer.ElapsedMilliseconds < slice.SliceBudgetMilliseconds) continue;
                yield return null;
                timer.Restart();
            }
            ReducedAccessDomainPlan? domain = planner.Domain;
            LogExperimentalAccessDebug($"[ATD Global Pathfinder] start={seed} coarseGoal={planner.Goal} " +
                $"visited={planner.Visited} estimate={planner.Cost} origins={domain?.SearchOrigins.Count} " +
                $"tiles={domain?.CaptureTiles.Count} failure={planner.Failure}");
            if (domain == null)
            {
                result.FailureReason = planner.Failure;
                yield break;
            }
            if (slice.CancellationRequested || !IsGlobalDestination(tower, destination)) yield break;
            try
            {
                ShowGlobalAccessPreview(planner.CoarseRoute(mapMax), domain.SearchOrigins, terrain);
                yield return null;
                if (slice.CancellationRequested || !IsGlobalDestination(tower, destination)) yield break;
                BuildBuildingOccupiedTiles(tower, forceRefresh: true, corridor: domain.CaptureTiles);
                IEnumerator connection = ConnectTowerToGround(tower, terrain, Array.Empty<MineTower>(),
                    null, result, slice, domain);
                try { while (connection.MoveNext()) yield return connection.Current; }
                finally { (connection as IDisposable)?.Dispose(); }
            }
            finally { ClearGlobalAccessPreview(); }
        }

        private static bool ValidateGlobalAccess(MineTower tower, PolygonTerrainArea2i destination,
            TerrainManager terrain, ReducedAccessDomainPlan domain, AccessSearchSnapshot snapshot,
            AccessSearchResult search, AccessDesignationPlan plan, Tile2i goal)
        {
            if (!IsGlobalDestination(tower, destination) || s_vehiclePathFindingManager == null
                || !ShouldGenerateAccessways(tower) || search.ReachedGoalKind != AccessReachedGoalKind.TowerGround
                || !destination.ContainsTile(goal) || !snapshot.IsGoalGroundNode(goal)
                || plan.Designations.Any(item => !domain.SearchOrigins.Contains(item.Origin))
                || plan.CleanupOrigins.Any(item => !domain.SearchOrigins.Contains(item.Origin))
                || AccessSearchPolicySnapshot.Capture().SemanticFingerprint != snapshot.CaptureRevision.PolicyFingerprint
                || HasTerrainDesignationMutationSince(snapshot.CaptureRevision.TerrainDesignationRevision,
                    domain.CaptureTiles.BoundsMin, domain.CaptureTiles.BoundsMax))
                return false;
            BuildBuildingOccupiedTiles(tower, forceRefresh: true, corridor: domain.CaptureTiles);
            if (!snapshot.MatchesOccupiedTiles(s_buildingOccupiedTiles.Where(domain.CaptureTiles.Contains)))
                return false;
            foreach (var pair in snapshot.PreciseTerrainHeights)
                if (terrain.GetHeight(pair.Key).Value.ToFloat() != pair.Value) return false;
            RefreshPathabilityAndInvalidateReachability();
            var pathParams = GetExcavatorPathFindingParamsForTower(tower, out _);
            var provider = s_vehiclePathFindingManager.PathabilityProvider;
            if (Math.Max(1, ExtractVehicleClearance(pathParams).Value) != snapshot.VehicleWidth
                || !provider.IsPathable(goal, pathParams.PathabilityQueryMask))
                return false;
            var access = GetTowerAccessPosition(tower, destination.BoundingBoxMin, destination.BoundingBoxMax);
            var seed = FindNearestPathableTile(access, provider, pathParams);
            var approach = BuildReachableApproachGround(seed, provider, pathParams);
            if (!EnumerateDesignatableTileCells(search.StartOrigin).All(approach.Contains)) return false;
            var ground = search.V2Route?.GroundPath
                ?? search.Path.Where(node => node.IsGround).Select(node => node.Position);
            return ground.All(tile => !snapshot.IsGroundNode(tile)
                || provider.IsPathable(tile, pathParams.PathabilityQueryMask));
        }
    }
}
