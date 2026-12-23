using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Entities;
using Mafi.Core.PathFinding;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Terrain.Props;
using Mafi.Core.Terrain.Trees;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // Designation events also arrive on the simulation thread. They only
        // invalidate the affected towers. All world reads run on the UI ticker.
        private sealed class AccessWatch
        {
            internal Tile2i Min, Max;
            internal AccessVehicleClearanceMode Clearance;
            internal readonly HashSet<(VehiclePathFindingParams Vehicle, int MinReach, int Reach)> Assigned = new();
            internal int Revision = 1, Reviewed;
            internal float LastReview = float.NegativeInfinity;
            internal List<List<Tile2i>> Blocked = new();
            internal HashSet<Tile2i> Accessible = new();
        }

        private static readonly ConcurrentDictionary<EntityId, AccessWatch> s_accessWatches = new();
        private static readonly List<List<Tile2i>> s_blockedClusters = new();
        private static IEnumerator? s_review;
        private static Tile2i? s_lastFocusedCluster;
        private static bool s_refreshAccessWarning;

        private static void WatchTowerAccess(EntityId id)
        {
            if (id.IsValid) Interlocked.Increment(ref s_accessWatches.GetOrAdd(id, _ => new AccessWatch()).Revision);
        }

        private static void ForgetTowerAccess(IAreaManagingTower tower)
        {
            ClearTowerSnapshotWarning(tower);
            if (TryGetTowerEntityId(tower, out var id) && s_accessWatches.TryRemove(id, out _))
                s_refreshAccessWarning = true;
        }

        private static void SetAccessWatchEvents(TerrainDesignationsManager? manager)
        {
            if (s_desigManager != null)
            {
                s_desigManager.DesignationAdded.RemoveNonSaveable(s_accessWatches, OnRampWorkChanged);
                s_desigManager.DesignationUpdated.RemoveNonSaveable(s_accessWatches, OnRampWorkChanged);
                s_desigManager.DesignationRemoved.RemoveNonSaveable(s_accessWatches, OnRampWorkChanged);
                s_desigManager.DesignationManagedTowersChanged.RemoveNonSaveable(s_accessWatches, OnRampWorkChanged);
                s_desigManager.DesignationFulfilledChanged.RemoveNonSaveable(s_accessWatches, OnRampWorkChanged);
            }
            s_accessWatches.Clear();
            s_blockedClusters.Clear();
            s_review = null;
            s_refreshAccessWarning = false;
            s_lastFocusedCluster = null;
            ClearAccessHighlight();
            if (manager == null) return;
            manager.DesignationAdded.AddNonSaveable(s_accessWatches, OnRampWorkChanged);
            manager.DesignationUpdated.AddNonSaveable(s_accessWatches, OnRampWorkChanged);
            manager.DesignationRemoved.AddNonSaveable(s_accessWatches, OnRampWorkChanged);
            manager.DesignationManagedTowersChanged.AddNonSaveable(s_accessWatches, OnRampWorkChanged);
            manager.DesignationFulfilledChanged.AddNonSaveable(s_accessWatches, OnRampWorkChanged);
        }

        private static void OnRampWorkChanged(TerrainDesignation designation)
        {
            var origin = designation.OriginTileCoord;
            foreach (var pair in s_accessWatches)
            {
                var watch = pair.Value;
                const int margin = OUTSIDE_TOWER_RAMP_FALLBACK_TILES;
                if (origin.X >= watch.Min.X - margin - 4 && origin.X <= watch.Max.X + margin
                    && origin.Y >= watch.Min.Y - margin - 4 && origin.Y <= watch.Max.Y + margin)
                    Interlocked.Increment(ref watch.Revision);
            }
        }

        // Check at most one tower at a time. A slow sweep catches terrain,
        // vehicle and obstruction changes that don't edit a designation.
        internal static void ReviewRampWarnings(bool paused, bool poll)
        {
            if (s_review == null && !poll) return;
            if (s_farmlandSaveSuspended || s_accesswayManagerSuspendedForSave || s_entitiesManager == null
                || s_desigManager == null || s_vehiclePathFindingManager == null || s_vehicleSurfaceProvider == null) return;
            if (!AutoTerrainDesignationsMod.RampNotificationsEnabled)
            {
                s_review = null;
                UpdateBlockedAccessNotification(0);
                return;
            }
            if (s_createDesignationsOperationActive || s_accesswayManager?.TryReadActive(out _, out _) == true)
            {
                s_review = null;
                return;
            }

            if (s_review == null && poll)
            {
                if (s_refreshAccessWarning) PublishBlockedClusters();
                float now = UnityEngine.Time.unscaledTime;
                AccessWatch? next = null;
                MineTower? owner = null;
                var assigned = new HashSet<(VehiclePathFindingParams Vehicle, int MinReach, int Reach)>();
                foreach (var pair in s_accessWatches)
                {
                    if (!s_entitiesManager.TryGetEntity<IEntity>(pair.Key, out var entity)
                        || entity is not MineTower tower || tower.IsDestroyed)
                    {
                        s_accessWatches.TryRemove(pair.Key, out _);
                        s_refreshAccessWarning = true;
                        continue;
                    }
                    var watch = pair.Value;
                    var area = tower.Area;
                    var clearance = GetTowerVehicleClearance(tower);
                    assigned.Clear();
                    foreach (var excavator in tower.AllAssignedExcavators)
                        if (excavator != null && !excavator.IsDestroyed)
                            assigned.Add((excavator.PathFindingParams, excavator.Prototype.MinMiningDistance.Value,
                                excavator.Prototype.MaxMiningDistance.Value));
                    if (area.BoundingBoxMin != watch.Min || area.BoundingBoxMax != watch.Max
                        || watch.Clearance != clearance || !watch.Assigned.SetEquals(assigned))
                    {
                        watch.Assigned.Clear();
                        watch.Assigned.UnionWith(assigned);
                        watch.Min = area.BoundingBoxMin;
                        watch.Max = area.BoundingBoxMax;
                        watch.Clearance = clearance;
                        Interlocked.Increment(ref watch.Revision);
                    }
                    bool changed = watch.Reviewed != Volatile.Read(ref watch.Revision);
                    if (!changed && paused) continue;
                    if (now - watch.LastReview < (changed ? 0.35f : 30f)) continue;
                    if (next != null && next.LastReview <= watch.LastReview) continue;
                    next = watch;
                    owner = tower;
                }
                if (next != null)
                {
                    next.LastReview = now;
                    s_review = ReviewTowerAccess(owner!, next);
                }
                UpdateBlockedAccessNotification(s_blockedClusters.Count);
            }
            if (s_review == null) return;
            try
            {
                if (!s_review.MoveNext()) s_review = null;
            }
            catch (Exception ex)
            {
                s_review = null;
                s_log.Warning($"Access review failed: {ex}");
            }
        }

        // The configured tier sizes new approaches. With an assigned fleet,
        // warnings instead ask whether any one machine can do the work.
        private static IReadOnlyCollection<(VehiclePathFindingParams Vehicle, int MinReach, int Reach)> WarningVehicles(
            AccessWatch watch, Func<(VehiclePathFindingParams, int, int)?> fallback)
        {
            if (watch.Assigned.Count != 0) return watch.Assigned;
            var planningVehicle = fallback();
            return planningVehicle.HasValue ? new[] { planningVehicle.Value } : Array.Empty<(VehiclePathFindingParams, int, int)>();
        }

        private static IEnumerator ReviewTowerAccess(MineTower tower, AccessWatch watch)
        {
            int revision = Volatile.Read(ref watch.Revision);
            var min = watch.Min;
            var max = watch.Max;
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>();
            var ready = new HashSet<Tile2i>();
            var unfinished = new HashSet<Tile2i>();
            var pending = new HashSet<Tile2i>();
            var vehicles = WarningVehicles(watch, () =>
            {
                var vehicle = GetExcavatorPathFindingParamsForTower(tower, out string source, out var prototype);
                if (source.StartsWith("autoOff:", StringComparison.Ordinal)) return null;
                return (vehicle, prototype?.MinMiningDistance.Value ?? 0, prototype?.MaxMiningDistance.Value ?? 0);
            });
            var mining = new Dictionary<Tile2i, TerrainDesignation>();
            if (!tower.Area.IsEmpty && vehicles.Count != 0)
            {
                // Include ATD's outside-area approaches as possible providers.
                // Only pending work in this tower can create an alert.
                const int margin = OUTSIDE_TOWER_RAMP_FALLBACK_TILES;
                var size = s_desigManager!.TerrainManager.TerrainSize;
                var from = new Tile2i(Math.Max(0, min.X - margin), Math.Max(0, min.Y - margin));
                var to = new Tile2i(Math.Min(size.X - 1, max.X + margin), Math.Min(size.Y - 1, max.Y + margin));
                s_generatedDesignationOriginsByTowerEntityId.TryGetValue(tower.Id, out var generated);
                foreach (var designation in SelectDesignationsInAreaChunked(from, to))
                {
                    var origin = designation.OriginTileCoord;
                    if (!IsTerrainWorkDesignationProto(designation.Prototype)) continue;
                    bool inside = IsOriginInsideTower(tower, origin);
                    if (!inside && generated?.Contains(origin) != true) continue;
                    profiles[origin] = ProfileFromDesignation(designation);
                    bool fulfilled = designation.IsFulfilled;
                    if (!fulfilled) unfinished.Add(origin); // Includes ATD approaches outside the tower.
                    if (inside && !fulfilled)
                    {
                        pending.Add(origin);
                        if ((designation.Prototype == s_miningProto || designation.Prototype == s_levelingProto)
                            && !designation.IsMiningFulfilled)
                            mining.Add(origin, designation);
                    }
                    if (fulfilled || IsDesignationReadyForOwnOperation(designation))
                        ready.Add(origin);
                }
            }

            // A capped search cannot prove absence of access on large towers.
            // Walk the bounded area in slices, independent of the planner cache.
            var accessible = new HashSet<Tile2i>();
            if (pending.Count != 0 && ready.Count != 0)
            {
                var provider = s_vehiclePathFindingManager!.PathabilityProvider;
                provider.UpdateChangedTiles();
                var position = GetTowerPosition(tower, min, max);
                foreach (var (vehicle, minReach, reach) in vehicles)
                {
                    if (!TryFindMineGroundStart(provider, vehicle, position, out var start)) continue;
                    var visited = new HashSet<Tile2i>();
                    int x0 = Math.Min(min.X, position.X) - RAMP_ACCESS_SEARCH_MARGIN_TILES;
                    int y0 = Math.Min(min.Y, position.Y) - RAMP_ACCESS_SEARCH_MARGIN_TILES;
                    int x1 = Math.Max(max.X, position.X) + RAMP_ACCESS_SEARCH_MARGIN_TILES;
                    int y1 = Math.Max(max.Y, position.Y) + RAMP_ACCESS_SEARCH_MARGIN_TILES;
                    var queue = new Queue<Tile2i>();
                    queue.Enqueue(start);
                    visited.Add(start);
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    int steps = 0;
                    int width = GetVehicleClearance(vehicle);
                    var terrain = s_desigManager!.TerrainManager;
                    var full = vehicle.PathabilityQueryMask;
                    var props = s_terrainPropsManager;
                    var trees = s_treesManager;
                    var digs = new Dictionary<Tile2i, uint>();
                    var obstacles = new ProjectedMineObstacles(
                        props?.TileFlagReporter.FlagMask ?? 0, trees?.m_tileFlagReporter.FlagMask ?? 0,
                        tile => terrain.IsValidCoord(tile)
                            ? terrain.GetTileFlags(terrain.GetTileIndex(tile)) & terrain.BlocksVehiclesFlagsMask
                            : uint.MaxValue,
                        tile => props != null && props.TerrainTileToProp.TryGetValue(tile.AsSlim, out var id)
                            ? id : (TerrainPropId?)null,
                        tile => trees != null && trees.TryGetTree(new TreeId(tile.AsSlim), out var tree)
                            ? tree.PlantedAtHeight : (HeightTilesF?)null);
                    var heights = new Dictionary<Tile2i, float>();
                    float Surface(Tile2i tile)
                    {
                        if (!heights.TryGetValue(tile, out float value))
                            heights[tile] = value = terrain.IsValidCoord(tile)
                                ? terrain.GetHeight(tile).Value.ToFloat() : float.NaN;
                        return value;
                    }
                    bool Matches(Tile2i tile, int h2) => Math.Abs(Surface(tile) - h2 * 0.5f) <= 0.5f
                        && provider.IsPathable(tile, full);
                    (int, bool) Approach(Tile2i origin)
                    {
                        var d = mining[origin];
                        // MiningJob starts farther out when clearing a prop or stump.
                        bool clearFirst = props?.ContainsPropInDesignation(d) == true
                            || trees?.ContainsStumpInDesignation(d) == true;
                        return (clearFirst ? (minReach + reach) / 2 : minReach, d.IsInOcean);
                    }
                    bool amphibious = vehicle.OceanPathability == OceanPathability.AllowOcean;
                    var goals = new LiveMiningGoals(Approach,
                        tile => s_vehicleSurfaceProvider!.GetVehicleSurfaceAt(tile, amphibious, out _).Value.ToFloat(),
                        tile => provider.IsPathable(tile, full));
                    var review = new RampAccessReview(profiles, ready, width, Surface, obstacles.Blocks, goals, unfinished);
                    foreach (var origin in profiles.Keys)
                    {
                        if (mining.TryGetValue(origin, out var designation))
                        {
                            uint remaining = 0;
                            for (int y = 0; y <= 4; y++)
                            for (int x = 0; x <= 4; x++)
                            {
                                var offset = new RelTile2i(x, y);
                                if (designation.IsMiningFulfilledAt(offset)) continue;
                                remaining |= 1u << (y * 5 + x);
                                obstacles.AddCut(origin + offset, designation.GetTargetHeightAt(offset));
                            }
                            // Leveling that still needs a truck requires normal access.
                            if (designation.Prototype == s_miningProto || designation.IsDumpingFulfilled)
                                digs.Add(origin, remaining);
                        }
                        review.Add(origin, Matches);
                        if (++steps % 64 == 0 && timer.ElapsedMilliseconds >= 2)
                        {
                            yield return null;
                            if (tower.IsDestroyed) yield break;
                            timer.Restart();
                        }
                    }
                    void VisitGround(Tile2i tile)
                    {
                        if (visited.Add(tile)) queue.Enqueue(tile);
                    }
                    while (queue.Count > 0 || review.Step(VisitGround))
                    {
                        if (queue.Count > 0)
                        {
                            var current = queue.Dequeue();
                            review.Enter(current);
                            foreach (var direction in s_rampAccessSearchDirections)
                            {
                                var tile = current + direction;
                                if (tile.X < x0 || tile.X > x1 || tile.Y < y0 || tile.Y > y1
                                    || visited.Contains(tile) || !provider.IsPathable(tile, full)) continue;
                                VisitGround(tile);
                            }
                        }
                        if (++steps % 128 == 0 && timer.ElapsedMilliseconds >= 2)
                        {
                            yield return null;
                            if (tower.IsDestroyed) yield break;
                            timer.Restart();
                        }
                    }
                    var columns = new DisturbanceColumns();
                    var retaining = RetainingVertices(terrain);
                    var bank = new MiningBankAccess(width, Surface,
                        new MiningCutProjection(0.5f, (tile, _) => columns.Get(terrain, tile, null)),
                        tile => retaining?.IsSet(terrain.GetTileIndex(tile)) == true);
                    foreach (var _ in review.CheckMiningAccess(digs, reach, visited, bank,
                        origin => !mining[origin].IsInOceanFully))
                    {
                        if (++steps % 16 == 0 && timer.ElapsedMilliseconds >= 2)
                        {
                            yield return null;
                            if (tower.IsDestroyed) yield break;
                            timer.Restart();
                        }
                    }
                    // Never pool stands, bucket ranges or partial coverage across machines.
                    accessible.UnionWith(review.Accessible);
                    if (pending.IsSubsetOf(accessible)) break;
                }
            }
            watch.LastReview = UnityEngine.Time.unscaledTime;
            if (revision != Volatile.Read(ref watch.Revision)) yield break;
            watch.Reviewed = revision;
            watch.Blocked = FindBlockedClusters(pending, profiles, accessible);
            foreach (var cluster in watch.Blocked) pending.ExceptWith(cluster);
            watch.Accessible = pending;
            PublishBlockedClusters();
        }

        // Only the projected floor gets this exemption. Live ground still
        // uses the vehicle's full pathability query, including trees and props.
        private sealed class ProjectedMineObstacles
        {
            private readonly uint m_propFlag;
            private readonly uint m_treeFlag;
            private readonly Func<Tile2i, uint> m_blockingFlags;
            private readonly Func<Tile2i, TerrainPropId?> m_propAt;
            private readonly Func<Tile2i, HeightTilesF?> m_plantedHeight;
            private readonly HashSet<TerrainPropId> m_removable = new();
            private readonly HashSet<Tile2i> m_fallingTrees = new();

            internal ProjectedMineObstacles(uint propFlag, uint treeFlag, Func<Tile2i, uint> blockingFlags,
                Func<Tile2i, TerrainPropId?> propAt, Func<Tile2i, HeightTilesF?> plantedHeight)
            {
                m_propFlag = propFlag;
                m_treeFlag = treeFlag;
                m_blockingFlags = blockingFlags;
                m_propAt = propAt;
                m_plantedHeight = plantedHeight;
            }

            internal void AddCut(Tile2i sample, HeightTilesF target)
            {
                uint flags = m_blockingFlags(sample);
                // Mining any unfinished point occupied by a boulder removes
                // that entire prop, even if it straddles a designation edge.
                if ((flags & m_propFlag) != 0 && m_propAt(sample) is TerrainPropId id)
                    m_removable.Add(id);
                // Match TreesManager.terrainHeightChangedBatch at the trunk,
                // including the exact threshold and sloped designation edges.
                if ((flags & m_treeFlag) != 0 && m_plantedHeight(sample) is HeightTilesF planted
                    && target <= planted - TreesManager.TREE_COLLAPSE_LOWER_BOUND)
                    m_fallingTrees.Add(sample);
            }

            internal bool Blocks(Tile2i tile)
            {
                uint flags = m_blockingFlags(tile);
                if (flags == 0) return false;
                if ((flags & m_treeFlag) != 0 && m_fallingTrees.Contains(tile)) flags &= ~m_treeFlag;
                if ((flags & m_propFlag) != 0 && m_propAt(tile) is TerrainPropId id && m_removable.Contains(id))
                    flags &= ~m_propFlag;
                return flags != 0; // Overlapping structures and unknown flags still block.
            }
        }

        // Keep ground and projected centers separate. A reachable dig face
        // can be worked from the side, but cannot relay access through a
        // bottleneck. Only centers on a continuous vehicle-width floor can.
        private sealed class RampAccessReview
        {
            private readonly IReadOnlyDictionary<Tile2i, AccessHeightProfile> m_profiles;
            private readonly HashSet<Tile2i> m_ready;
            private readonly HashSet<Tile2i>? m_unfinished;
            private readonly ProjectedVehicleFloor m_floor;
            private readonly LiveMiningGoals? m_goals;
            private readonly Func<Tile2i, bool> m_obstructed;
            private readonly int m_radius;
            private readonly Dictionary<Tile2i, bool> m_centers = new();
            private readonly Queue<Tile2i> m_queue = new();
            private readonly Dictionary<Tile2i, List<Tile2i>> m_entries = new();
            internal readonly HashSet<Tile2i> Accessible = new();

            internal RampAccessReview(IReadOnlyDictionary<Tile2i, AccessHeightProfile> profiles,
                HashSet<Tile2i> ready, int width, Func<Tile2i, float> surface, Func<Tile2i, bool> obstructed,
                LiveMiningGoals? goals = null, HashSet<Tile2i>? unfinished = null)
            {
                m_profiles = profiles;
                m_ready = ready;
                m_unfinished = unfinished;
                m_radius = width / 2;
                m_obstructed = obstructed;
                m_goals = goals;
                m_floor = new ProjectedVehicleFloor(width, 0.5f, surface, obstructed);
            }

            internal void Add(Tile2i origin, Func<Tile2i, int, bool> matchesGround)
            {
                var profile = m_profiles[origin];
                m_floor.Add(origin, profile);
                if (!m_ready.Contains(origin)) return;
                foreach (var direction in s_cardinalDirections)
                {
                    if (m_profiles.ContainsKey(Offset(origin, direction))) continue;
                    profile.GetEdge(direction, out int a, out int b);
                    if (a != b) continue;
                    for (int lane = 0; lane < 4; lane++)
                    {
                        int dx = direction.X == 0 ? lane : direction.X > 0 ? 3 : 0;
                        int dy = direction.Y == 0 ? lane : direction.Y > 0 ? 3 : 0;
                        var edge = origin + new RelTile2i(dx, dy);
                        var step = new RelTile2i(Math.Sign(direction.X), Math.Sign(direction.Y));
                        var ground = edge + new RelTile2i(step.X * (1 + m_radius), step.Y * (1 + m_radius));
                        if (!matchesGround(ground, a)) continue;
                        if (!m_entries.TryGetValue(ground, out var edges)) m_entries[ground] = edges = new();
                        edges.Add(edge);
                    }
                }
            }

            internal void Enter(Tile2i ground)
            {
                if (m_ready.Contains(Origin(ground))) Start(ground);
                if (m_entries.TryGetValue(ground, out var edges))
                    foreach (var edge in edges) Start(edge);
            }

            private void Start(Tile2i tile)
            {
                var origin = Origin(tile);
                Accessible.Add(origin);
                // Excavation moves the standing position. On a bank the
                // reachable lip may lie just outside the finished center
                // line. Allow the entrance footprint to overlap that lip,
                // only within this ready designation. Interior moves still
                // require consecutive valid centers.
                for (int dy = -m_radius; dy <= m_radius; dy++)
                for (int dx = -m_radius; dx <= m_radius; dx++)
                {
                    var center = tile + new RelTile2i(dx, dy);
                    if (Origin(center) == origin) TryCenter(center);
                }
            }

            private void TryCenter(Tile2i tile)
            {
                if (m_centers.ContainsKey(tile)) return;
                bool fits = m_floor.Fits(tile);
                m_centers.Add(tile, fits);
                if (fits) m_queue.Enqueue(tile);
            }

            private static readonly RelTile2i[] s_corners =
            {
                new(-4, -4), new(4, -4), new(-4, 4), new(4, 4)
            };

            // Vanilla can start mining once one perimeter point is fulfilled.
            // A corner can pass readiness along a chain, never vehicle access.
            // Yield between checks so a long chain stays within the review budget.
            internal IEnumerable<Tile2i> CheckMiningAccess(IReadOnlyDictionary<Tile2i, uint> digs,
                int reach, HashSet<Tile2i> ground, MiningBankAccess bank, Func<Tile2i, bool> canStart)
            {
                var frontier = new Queue<Tile2i>();
                foreach (var dig in digs)
                {
                    CheckDigReach(dig.Key, dig.Value, reach, ground);
                    if (Accessible.Contains(dig.Key)) frontier.Enqueue(dig.Key);
                    yield return dig.Key;
                }
                if (frontier.Count == digs.Count) yield break;

                var tested = new HashSet<Tile2i>();
                while (frontier.Count > 0)
                {
                    var source = frontier.Dequeue();
                    foreach (var offset in s_corners)
                    {
                        var next = source + offset;
                        if (!digs.TryGetValue(next, out uint remaining) || Accessible.Contains(next)
                            || m_ready.Contains(next) || tested.Contains(next)) continue;
                        int x = offset.X > 0 ? 4 : 0, y = offset.Y > 0 ? 4 : 0;
                        if (m_profiles[source].GetHeight2NumeratorAt(x, y)
                            != m_profiles[next].GetHeight2NumeratorAt(4 - x, 4 - y)) continue;
                        tested.Add(next);
                        if (remaining == 0 || reach <= 0 || !canStart(next)) continue;
                        foreach (var step in bank.Trace(next, reach, m_profiles, digs, ground, m_floor))
                            yield return step;
                        CheckDigReach(next, remaining, reach, bank.Reachable, fromCorner: true);
                        if (Accessible.Contains(next)) frontier.Enqueue(next);
                    }
                    yield return source;
                }
            }

            private bool HasUnfinishedNeighbor(Tile2i origin)
            {
                if (m_unfinished == null) return false;
                foreach (var direction in s_cardinalDirections)
                    if (m_unfinished.Contains(Offset(origin, direction))) return true;
                foreach (var offset in s_corners)
                    if (m_unfinished.Contains(origin + offset)) return true;
                return false;
            }

            internal void CheckDigReach(Tile2i origin, uint remaining, int reach, HashSet<Tile2i> ground,
                bool fromCorner = false)
            {
                if (remaining == 0 || reach <= 0) return;
                bool ready = m_ready.Contains(origin);
                // Once the surrounding orders are finished, the excavator
                // needs an actual route to resume digging. The ideal floor
                // can bridge a corner that still lacks vehicle clearance.
                bool liveOnly = ready && m_goals != null && !HasUnfinishedNeighbor(origin);
                if (liveOnly) Accessible.Remove(origin);
                else if (Accessible.Contains(origin)) return;
                if (!ready && !fromCorner && m_centers.Count == 0) return;

                var live = ready && !fromCorner
                    ? m_goals?.Collect(origin, m_profiles[origin], remaining, reach, ground) : null;
                // Today's face can use live goals. Future work needs a reached
                // floor across a matching edge or a proven corner and bank.
                for (int dy = -reach; dy <= 4 + reach; dy++)
                for (int dx = -reach; dx <= 4 + reach; dx++)
                {
                    var stand = origin + new RelTile2i(dx, dy);
                    if (fromCorner)
                    {
                        if (!ground.Contains(stand)) continue;
                    }
                    else if (live?.Contains(stand) != true)
                    {
                        if (liveOnly) continue;
                        if (!m_centers.TryGetValue(stand, out bool reached) || !reached) continue;
                        var other = Origin(stand);
                        var edge = new Tile2i(other.X - origin.X, other.Y - origin.Y);
                        if (Math.Abs(edge.X) + Math.Abs(edge.Y) != 4 ||
                            !AccessPathSearch.EdgesMatch(m_profiles[origin], m_profiles[other], edge)) continue;
                    }
                    for (int y = 0; y <= 4; y++)
                    for (int x = 0; x <= 4; x++)
                    {
                        uint bit = 1u << (y * 5 + x);
                        if ((remaining & bit) == 0) continue;
                        int u = x - dx, v = y - dy;
                        if (u * u + v * v <= reach * reach && ClearDigLine(stand, u, v))
                            remaining &= ~bit;
                    }
                    if (remaining == 0)
                    {
                        Accessible.Add(origin);
                        return;
                    }
                }
            }

            private bool ClearDigLine(Tile2i stand, int dx, int dy)
            {
                int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
                for (int i = 1; i <= steps; i++)
                {
                    var offset = new RelTile2i((int)Math.Round((double)i * dx / steps),
                        (int)Math.Round((double)i * dy / steps));
                    if (m_obstructed(stand + offset)) return false;
                }
                return true;
            }

            internal bool Step(Action<Tile2i> visitGround)
            {
                if (m_queue.Count == 0) return false;
                var tile = m_queue.Dequeue();
                var current = Origin(tile);
                Accessible.Add(current);
                foreach (var step in s_rampAccessSearchDirections)
                {
                    var next = tile + step;
                    var other = Origin(next);
                    if (other == current) TryCenter(next);
                    else if (m_profiles.TryGetValue(other, out var profile))
                    {
                        if (AccessPathSearch.EdgesMatch(m_profiles[current], profile,
                                new Tile2i(step.X * 4, step.Y * 4))) TryCenter(next);
                    }
                    else
                    {
                        var ground = next + new RelTile2i(step.X * m_radius, step.Y * m_radius);
                        if (m_entries.TryGetValue(ground, out var edges) && edges.Contains(tile))
                            visitGround(ground);
                    }
                }
                return true;
            }

            private static Tile2i Origin(Tile2i tile) => new(tile.X & -4, tile.Y & -4);
        }

        private static void PublishBlockedClusters()
        {
            s_refreshAccessWarning = false;
            s_blockedClusters.Clear();
            var watches = s_accessWatches.OrderBy(p => p.Key.Value).Select(p => p.Value).ToList();
            s_blockedClusters.AddRange(MergeBlockedClusters(watches));
            if (s_lastFocusedCluster is Tile2i focus && !s_blockedClusters.Any(c => c.Contains(focus)))
            {
                s_lastFocusedCluster = null;
                ClearAccessHighlight();
            }
            UpdateBlockedAccessNotification(s_blockedClusters.Count);
        }

        // A shared square can join two otherwise disjoint tower reports.
        // Keep the first click position and add the other tower's tail to it.
        private static IEnumerable<List<Tile2i>> MergeBlockedClusters(List<AccessWatch> watches)
        {
            var accessible = new HashSet<Tile2i>();
            foreach (var watch in watches) accessible.UnionWith(watch.Accessible);
            var groups = new List<List<Tile2i>>();
            var owner = new Dictionary<Tile2i, int>();
            foreach (var watch in watches)
            foreach (var cluster in watch.Blocked)
            {
                int index = groups.Count;
                foreach (var tile in cluster)
                    if (owner.TryGetValue(tile, out int shared)) index = Math.Min(index, shared);
                foreach (var tile in cluster)
                {
                    if (accessible.Contains(tile)) continue;
                    if (!owner.TryGetValue(tile, out int prior))
                    {
                        if (index == groups.Count) groups.Add(new List<Tile2i>());
                        owner[tile] = index;
                        groups[index].Add(tile);
                    }
                    else if (prior != index)
                    {
                        foreach (var other in groups[prior]) owner[other] = index;
                        groups[index].AddRange(groups[prior]);
                        groups[prior].Clear();
                    }
                }
            }
            return groups.Where(g => g.Count != 0);
        }

        // Matching edges group the remaining work for notification clicks.
        // They do not prove that the configured vehicle can drive through it.
        private static List<List<Tile2i>> FindBlockedClusters(IEnumerable<Tile2i> work,
            IReadOnlyDictionary<Tile2i, AccessHeightProfile> profiles, HashSet<Tile2i>? accessible)
        {
            var blocked = new List<List<Tile2i>>();
            var pending = new HashSet<Tile2i>(work);
            var visited = accessible == null ? new HashSet<Tile2i>() : new HashSet<Tile2i>(accessible);
            var queue = new Queue<Tile2i>();
            foreach (var start in pending.OrderBy(p => p.Y).ThenBy(p => p.X))
            {
                if (!profiles.ContainsKey(start) || !visited.Add(start)) continue;
                var members = new List<Tile2i>();
                queue.Enqueue(start);
                while (queue.Count != 0)
                {
                    var current = queue.Dequeue();
                    if (pending.Contains(current)) members.Add(current);
                    foreach (var direction in s_cardinalDirections)
                    {
                        var next = Offset(current, direction);
                        if (visited.Contains(next) || !profiles.TryGetValue(next, out var profile)
                            || !AccessPathSearch.EdgesMatch(profiles[current], profile, direction)) continue;
                        visited.Add(next);
                        queue.Enqueue(next);
                    }
                }
                blocked.Add(members);
            }
            return blocked;
        }
    }
}
