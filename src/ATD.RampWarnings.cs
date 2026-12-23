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
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;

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
                || s_desigManager == null || s_vehiclePathFindingManager == null) return;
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
                    if (area.BoundingBoxMin != watch.Min || area.BoundingBoxMax != watch.Max || watch.Clearance != clearance)
                    {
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

        private static IEnumerator ReviewTowerAccess(MineTower tower, AccessWatch watch)
        {
            int revision = Volatile.Read(ref watch.Revision);
            var min = watch.Min;
            var max = watch.Max;
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>();
            var ready = new HashSet<Tile2i>();
            var pending = new HashSet<Tile2i>();
            var vehicle = GetExcavatorPathFindingParamsForTower(tower, out string source);
            if (!tower.Area.IsEmpty && !source.StartsWith("autoOff:", StringComparison.Ordinal))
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
                    if (inside && !designation.IsFulfilled) pending.Add(origin);
                    if (designation.IsFulfilled || IsDesignationReadyForOwnOperation(designation))
                        ready.Add(origin);
                }
            }

            // A capped search cannot prove absence of access on large towers.
            // Walk the bounded area in slices, independent of the planner cache.
            var visited = new HashSet<Tile2i>();
            RampAccessReview? review = null;
            if (pending.Count != 0 && ready.Count != 0)
            {
                var provider = s_vehiclePathFindingManager!.PathabilityProvider;
                provider.UpdateChangedTiles();
                var position = GetTowerPosition(tower, min, max);
                if (TryFindNearestPathableTile(provider, vehicle, position, out var start))
                {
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
                    var terrainOnly = full;
                    for (int x = 0; x < width; x++) terrainOnly &= ~(Mafi.Numerics.UInt128.One << (x * 10));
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
                    review = new RampAccessReview(profiles, ready, width, Surface,
                        tile => !provider.IsPathable(tile, full) && provider.IsPathable(tile, terrainOnly));
                    foreach (var origin in profiles.Keys)
                    {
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
                }
            }
            watch.LastReview = UnityEngine.Time.unscaledTime;
            if (revision != Volatile.Read(ref watch.Revision)) yield break;
            watch.Reviewed = revision;
            watch.Blocked = FindBlockedClusters(pending, profiles, review?.Accessible);
            foreach (var cluster in watch.Blocked) pending.ExceptWith(cluster);
            watch.Accessible = pending;
            PublishBlockedClusters();
        }

        // Keep ground and projected centers separate. A reachable dig face
        // can be worked from the side, but cannot relay access through a
        // bottleneck. Only centers on a continuous vehicle-width floor can.
        private sealed class RampAccessReview
        {
            private readonly IReadOnlyDictionary<Tile2i, AccessHeightProfile> m_profiles;
            private readonly HashSet<Tile2i> m_ready;
            private readonly ProjectedVehicleFloor m_floor;
            private readonly Func<Tile2i, bool> m_obstructed;
            private readonly int m_radius;
            private readonly HashSet<Tile2i> m_tested = new();
            private readonly Queue<Tile2i> m_queue = new();
            private readonly Dictionary<Tile2i, List<Tile2i>> m_entries = new();
            internal readonly HashSet<Tile2i> Accessible = new();

            internal RampAccessReview(IReadOnlyDictionary<Tile2i, AccessHeightProfile> profiles,
                HashSet<Tile2i> ready, int width, Func<Tile2i, float> surface, Func<Tile2i, bool> obstructed)
            {
                m_profiles = profiles;
                m_ready = ready;
                m_radius = width / 2;
                m_obstructed = obstructed;
                m_floor = new ProjectedVehicleFloor(width, 0.5f, surface, _ => false);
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
                if (m_tested.Add(tile) && !m_obstructed(tile) && m_floor.Fits(tile))
                    m_queue.Enqueue(tile);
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
