// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Products;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    internal static string InspectTerrainDisturbance(string action) =>
        s_miningHazardOverlay?.Inspect(action) ?? "[ATD] Terrain disturbance unavailable.";

    // Both operations must demand actual work at incompatible heights.
    // The pathfinder also blocks safety tails, which carry no work surface.
    private static HashSet<Tile2i> OpposingWorkTiles(
        IReadOnlyDictionary<Tile2i, float> cuts, IReadOnlyDictionary<Tile2i, float> fills)
    {
        var conflicts = new HashSet<Tile2i>();
        foreach (var fill in fills)
            if (cuts.TryGetValue(fill.Key, out float ceiling) && fill.Value > ceiling)
                conflicts.Add(fill.Key);
        return conflicts;
    }

    // Read live ownership at synchronized capture, after ATD has registered
    // work placed through the same vanilla commands that players use.
    private static bool IsAgriculturalWork(TerrainDesignation live)
    {
        Tile2i origin = live.OriginTileCoord;
        if ((s_farmlandWork.TryGetValue(origin, out var work)
                && s_farmlandIntent.TryGetValue(origin, out int height)
                && live.Prototype == FarmlandWorkProto(work)
                && live.Data.Equals(FarmlandWorkData(origin, height, work)))
            || FarmlandShoulderMatches(origin, live)
            || FarmlandAccessRampMatches(live)
            || (s_farmlandRim.TryGetValue(origin, out int rim) && FarmlandRimMatches(origin, rim)))
            return true;

        foreach (var session in s_farmingPreparationSessions.Values)
        {
            if (!session.Enabled && !session.Active)
                continue;
            if (session.Origins.TryGetValue(origin, out var cell)
                && (IsLevelingDesignation(live) || IsDumpingDesignation(live))
                && (live.Data.Equals(cell.OriginalData)
                    || live.Data.Equals(BuildFlatLevelDesignationData(origin, cell.TargetHeight - 1))))
                return true;
            if ((session.PreparationShoulderOrigins.Contains(origin)
                    || session.RimAlignmentOrigins.Contains(origin))
                && (IsDumpingDesignation(live) || IsLevelingDesignation(live)))
                return true;
            if ((session.PreparationAccessRampOrigins.Contains(origin)
                    || session.FillingAccessRampOrigins.Contains(origin))
                && s_levelingProto != null && IsOwnedFarmingAccessRamp(session, live, s_levelingProto))
                return true;
        }
        return false;
    }

    // Only the synchronized phase touches tower membership and product lists.
    // Projected rays consume a stable slope per designation for the entire job.
    private sealed class DumpingRulesSnapshot
    {
        private readonly ITerrainDumpingManager? m_global;
        private readonly bool m_forAccess;
        private readonly Dictionary<MineTower, float?> m_towers = new();
        private readonly Dictionary<Tile2i, List<MineTower>> m_owners = new();
        private readonly float m_conservatism = AutoTerrainDesignationsMod.AccessRaySlopeConservatism;
        public bool CutsChanged => m_conservatism != AutoTerrainDesignationsMod.AccessRaySlopeConservatism;
        private float? m_globalSlope;
        private int m_mining, m_dumping, m_leveling, m_farming, m_outside, m_inactive, m_multiple, m_fallback;
        public readonly Dictionary<Tile2i, float> Slopes = new();
        public readonly float FallbackSlope;

        public DumpingRulesSnapshot(ITerrainDumpingManager? global, bool forAccess = false)
        {
            m_global = global;
            m_forAccess = forAccess;
            float minimum = float.MaxValue;
            if (s_protosDb != null)
                foreach (var material in s_protosDb.All<TerrainMaterialProto>())
                    minimum = Math.Min(minimum, Slope(material));
            FallbackSlope = minimum == float.MaxValue ? 0.5f : minimum;
        }

        public bool Include(TerrainDesignation live)
        {
            if (live.Prototype != s_miningProto && live.Prototype != s_dumpingProto
                && live.Prototype != s_levelingProto)
                return false;
            if (!m_forAccess && IsAgriculturalWork(live))
            {
                m_farming++;
                return false;
            }
            if (live.Prototype == s_miningProto)
            {
                m_mining++;
                return true;
            }
            if (live.Prototype == s_dumpingProto)
                m_dumping++;
            else
                m_leveling++;

            IncludeOwners(live.OriginTileCoord, ReadOwners(live));
            return true;
        }

        private static List<MineTower> ReadOwners(TerrainDesignation live)
        {
            var owners = new List<MineTower>();
            foreach (var owner in live.ManagedByTowers)
                if (owner is MineTower tower)
                    owners.Add(tower);
            return owners;
        }

        private void IncludeOwners(Tile2i origin, List<MineTower> owners)
        {
            if (!m_forAccess) m_owners.Add(origin, owners);
            int contributing = 0;
            bool enabled = false;
            float slope = float.MaxValue;
            foreach (var tower in owners)
            {
                if (!m_towers.TryGetValue(tower, out float? allowed))
                {
                    allowed = TowerSlope(tower);
                    m_towers.Add(tower, allowed);
                }
                if (!allowed.HasValue)
                    continue;
                contributing++;
                enabled |= tower.IsEnabled;
                slope = Math.Min(slope, allowed.Value);
            }
            // Preview the owners' intended materials even while paused or still
            // under construction. For route safety also account for trucks using
            // global permissions before any of those owners becomes active.
            if (contributing == 0 || (m_forAccess && !enabled))
            {
                m_outside++;
                if (owners.Count > 0) m_inactive++;
                slope = Math.Min(slope, m_globalSlope ??= MinimumSlope(m_global?.ProductsAllowedToDump));
            }
            if (contributing > 1)
                m_multiple++;

            // A tower with no usable material cannot widen the union of a
            // neighbour's known permissions. Fall back only after the union.
            if (slope == float.MaxValue)
            {
                m_fallback++;
                slope = FallbackSlope;
            }
            Slopes.Add(origin, slope);
        }

        // Vanilla can remove and re-add the same owners during an area edit.
        // The same event also fires for reachability. Compare final membership
        // at the sync boundary, including the owners still being built.
        public DumpingRulesSnapshot Refresh(HashSet<Tile2i> coverageChanges, TerrainDesignationsManager manager,
            out bool changed)
        {
            Dictionary<Tile2i, List<MineTower>>? replacements = null;
            foreach (var origin in coverageChanges)
            {
                if (!m_owners.TryGetValue(origin, out var previous)) continue;
                var designation = manager.GetDesignationAt(origin).ValueOrNull;
                if (designation == null) continue;
                int count = 0;
                bool added = false;
                foreach (var owner in designation.ManagedByTowers)
                    if (owner is MineTower tower)
                    {
                        count++;
                        added |= !previous.Contains(tower);
                    }
                if (count != previous.Count || added)
                    (replacements ??= new())[origin] = ReadOwners(designation);
            }
            changed = false;
            if (replacements == null && !HasChanged()) return this;
            var next = new DumpingRulesSnapshot(m_global, m_forAccess)
            {
                m_mining = m_mining, m_dumping = m_dumping,
                m_leveling = m_leveling, m_farming = m_farming
            };
            foreach (var entry in m_owners)
            {
                var owners = replacements != null && replacements.TryGetValue(entry.Key, out var updated)
                    ? updated : entry.Value;
                next.IncludeOwners(entry.Key, owners);
                changed |= next.Slopes[entry.Key] != Slopes[entry.Key];
            }
            return next;
        }

        // Vanilla has a coverage event but no common event for product changes.
        // Compare effective slopes only for rule sets referenced by this capture.
        public bool HasChanged()
        {
            // The combined snapshot also contains cuts, which still use the access setting.
            if (CutsChanged
                || (m_globalSlope.HasValue && m_globalSlope != MinimumSlope(m_global?.ProductsAllowedToDump)))
                return true;
            foreach (var entry in m_towers)
                if (TowerSlope(entry.Key) != entry.Value)
                    return true;
            return false;
        }

        private float? TowerSlope(MineTower tower) =>
            tower.IsDestroyed ? null : MinimumSlope(tower.DumpableProducts);

        // The game resolves the disrupted variant. A 10% shallower gradient
        // extends the visual warning independently of access route safety.
        public static float MarkerSlope(TerrainMaterialProto material) =>
            material.GetApproxSlopeSteepness().ToFloat() * 0.9f;

        private float Slope(TerrainMaterialProto material) => m_forAccess
            ? Math.Min(GetDumpMaterialSlope(material), MarkerSlope(material)) : MarkerSlope(material);

        private float MinimumSlope(IEnumerable<ProductProto>? products)
        {
            float minimum = float.MaxValue;
            if (products != null)
                foreach (var product in products)
                    if (product is LooseProductProto loose && loose.TerrainMaterial.HasValue)
                        minimum = Math.Min(minimum, Slope(loose.TerrainMaterial.Value));
            return minimum;
        }

        // The worker has one conservative gradient for generated cells. Include
        // the owners' future rules and the current vanilla permissions
        // at each candidate center. Only enabled mining towers override global.
        private readonly List<(MineTower Tower, float Slope, bool Enabled)> m_candidates = new();
        public bool IncludesGlobal { get; private set; }
        public bool IncludesOverlap { get; private set; }
        public float RouteSlope { get; private set; } = float.MaxValue;

        public void CaptureCandidateTowers()
        {
            if (s_entitiesManager == null) return;
            foreach (var owner in s_entitiesManager.GetAllEntitiesOfType<IAreaManagingTower>())
                if (owner is MineTower mine && TowerSlope(mine) is float slope)
                {
                    m_candidates.Add((mine, slope, mine.IsEnabled));
                    m_towers[mine] = slope;
                }
        }

        public void IncludeCandidate(Tile2i center, IAreaManagingTower selected)
        {
            bool managed = false;
            foreach (var item in m_candidates)
            {
                if (!item.Tower.Area.ContainsTile(center)) continue;
                managed |= item.Enabled;
                IncludesOverlap |= item.Tower != selected;
                RouteSlope = Math.Min(RouteSlope, item.Slope);
            }
            if (!managed && !IncludesGlobal)
            {
                IncludesGlobal = true;
                RouteSlope = Math.Min(RouteSlope, m_globalSlope ??= MinimumSlope(m_global?.ProductsAllowedToDump));
            }
        }

        public override string ToString() =>
            $"mining={m_mining} dumping={m_dumping} leveling={m_leveling} excludedFarming={m_farming}"
            + $" global={m_outside} multipleTowers={m_multiple} fallback={m_fallback} globalWithInactiveOwner={m_inactive}";
    }
}
