using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Entities;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // Keep only the work that caused a warning. A new, unrelated job must
        // neither dismiss the warning nor prevent a repaired mine from clearing it.
        private sealed class RampWarning
        {
            internal readonly IReadOnlyList<Tile2i> Work;
            internal readonly Tile2i Min, Max;
            internal volatile bool Dirty;

            internal RampWarning(IAreaManagingTower tower, IReadOnlyList<Tile2i> work)
            {
                Work = work;
                Min = tower.Area.BoundingBoxMin;
                Max = tower.Area.BoundingBoxMax;
            }
        }

        // Designation events can arrive on the simulation thread. Only the
        // main-thread ticker reads the terrain or changes notifications.
        private static readonly ConcurrentDictionary<EntityId, RampWarning> s_rampWarnings = new();

        private static void WatchRampWarning(IAreaManagingTower tower, IReadOnlyList<Tile2i>? work)
        {
            if (!TryGetTowerEntityId(tower, out var id)) return;
            if (work == null || work.Count == 0) s_rampWarnings.TryRemove(id, out _);
            else s_rampWarnings[id] = new RampWarning(tower, work);
        }

        private static void OnRampWorkChanged(TerrainDesignation designation)
            => MarkRampWarningsForReview(designation.OriginTileCoord);

        private static void MarkRampWarningsForReview(Tile2i origin)
        {
            if (s_rampWarnings.IsEmpty) return;
            foreach (var pair in s_rampWarnings)
            {
                var warning = pair.Value;
                if (origin.X >= warning.Min.X && origin.X <= warning.Max.X
                    && origin.Y >= warning.Min.Y && origin.Y <= warning.Max.Y)
                    warning.Dirty = true;
            }
        }

        // Coalesce a whole drag into one check. Do not refresh the shared tower
        // flood in the middle of generation, or run a new ramp search.
        internal static void ReviewRampWarnings()
        {
            if (s_rampWarnings.IsEmpty || s_farmlandSaveSuspended || s_entitiesManager == null || s_desigManager == null
                || s_vehiclePathFindingManager == null || s_createDesignationsOperationActive
                || s_accesswayManager?.TryReadActive(out _, out _) == true) return;
            foreach (var pair in s_rampWarnings)
            {
                var warning = pair.Value;
                if (!warning.Dirty) continue;
                warning.Dirty = false;
                if (!s_entitiesManager.TryGetEntity<IEntity>(pair.Key, out var entity)
                    || entity is not IAreaManagingTower tower || entity.IsDestroyed)
                {
                    s_rampWarnings.TryRemove(pair.Key, out _);
                    return;
                }
                if (HasRestoredRampAccess(tower, warning.Work))
                    ClearTowerLastRampOutcome(tower);
                return;
            }
        }

        private static bool HasRestoredRampAccess(IAreaManagingTower tower, IReadOnlyList<Tile2i> work)
        {
            var min = tower.Area.BoundingBoxMin;
            var max = tower.Area.BoundingBoxMax;
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>();
            var ready = new HashSet<Tile2i>();
            var remaining = new HashSet<Tile2i>(work);
            foreach (var designation in SelectDesignationsInAreaChunked(min, max))
            {
                var origin = designation.OriginTileCoord;
                if (!IsTerrainWorkDesignationProto(designation.Prototype) || !IsOriginInsideTower(tower, origin))
                    continue;
                profiles[origin] = ProfileFromDesignation(designation);
                if (designation.IsFulfilled) remaining.Remove(origin);
                if (designation.IsFulfilled || IsDesignationReadyForOwnOperation(designation))
                    ready.Add(origin);
            }
            remaining.IntersectWith(profiles.Keys);
            if (remaining.Count == 0) return true;

            var vehicle = GetExcavatorPathFindingParamsForTower(tower, out string source);
            if (source.StartsWith("autoOff:", StringComparison.Ordinal)) return false;
            RefreshPathabilityAndInvalidateReachability();
            EnsureTowerReachabilityFlood(s_vehiclePathFindingManager!.PathabilityProvider, vehicle,
                GetTowerPosition(tower, min, max), min, max);
            return RampWarningResolved(remaining, profiles, CanEnter);

            bool CanEnter(Tile2i origin)
            {
                if (!ready.Contains(origin)) return false;
                for (int x = 0; x < 4; x++)
                for (int y = 0; y < 4; y++)
                    if (s_towerReachabilityFloodVisited.Contains(origin + new RelTile2i(x, y))) return true;
                return false;
            }
        }

        // A planned approach may still need excavation. Require a live, usable
        // entrance and continuous target edges to every remaining work island.
        private static bool RampWarningResolved(IEnumerable<Tile2i> work,
            IReadOnlyDictionary<Tile2i, AccessHeightProfile> profiles, Func<Tile2i, bool> canEnter)
        {
            var visited = new HashSet<Tile2i>();
            var queue = new Queue<Tile2i>();
            foreach (var start in work)
            {
                if (!profiles.ContainsKey(start) || !visited.Add(start)) continue;
                bool connected = false;
                queue.Enqueue(start);
                while (queue.Count != 0)
                {
                    var current = queue.Dequeue();
                    connected = connected || canEnter(current);
                    foreach (var direction in s_cardinalDirections)
                    {
                        var next = Offset(current, direction);
                        if (visited.Contains(next) || !profiles.TryGetValue(next, out var profile)
                            || !AccessPathSearch.EdgesMatch(profiles[current], profile, direction)) continue;
                        visited.Add(next);
                        queue.Enqueue(next);
                    }
                }
                if (!connected) return false;
            }
            return true;
        }
    }
}
