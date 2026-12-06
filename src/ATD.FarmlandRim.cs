// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Terrain;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static readonly Dictionary<Tile2i, int> s_farmlandRim = new();

    private static Tile2i[] UpdateFarmlandRim(FarmlandCohort cohort, MineTower[] towers,
        Dictionary<MineTower, FarmlandCohort> towerCohorts, HashSet<Tile2i> retained, bool allowNewWork)
    {
        if (s_desigManager == null || s_dumpingProto == null || s_farmlandOccupancy == null)
            return Array.Empty<Tile2i>();

        var footprint = cohort.Plans.Where(plan => plan.Work == FarmlandWork.Fill || plan.Ready)
            .OrderBy(plan => plan.Intent.Origin.X).ThenBy(plan => plan.Intent.Origin.Y)
            .ToDictionary(plan => plan.Intent.Origin, plan => plan.Intent.Height);
        TerrainManager terrain = s_desigManager.TerrainManager;
        var targets = CollectFarmingRimAlignmentCandidates(null, footprint, terrain,
            includeExistingDumpingDesignations: true, requireHeightCriteria: true,
            canUseOrigin: origin => IsFarmlandOriginValid(origin) && !s_farmlandIntent.ContainsKey(origin)
                && !s_farmlandClearedSupportOrigins.Contains(origin)
                && !retained.Contains(origin) && CanPlaceFarmlandSupport(origin, cohort, towers, towerCohorts)
                && !EnumerateDesignatableTileCells(origin).Any(tile => s_farmlandOccupancy.IsOccupied(tile))
                && (!s_desigManager.GetDesignationAt(origin).HasValue
                    || (s_farmlandRim.TryGetValue(origin, out int height) && FarmlandRimMatches(origin, height))));

        var pending = new List<Tile2i>();
        int placed = 0;
        foreach (var target in targets)
        {
            if (s_farmlandRim.TryGetValue(target.Key, out int oldHeight))
            {
                if (oldHeight == target.Value && FarmlandRimMatches(target.Key, oldHeight)
                    && !s_desigManager.GetDesignationAt(target.Key).Value.IsDumpingFulfilled)
                {
                    pending.Add(target.Key);
                    retained.Add(target.Key);
                    continue;
                }
                RemoveFarmlandRimAt(target.Key);
            }
            if (!allowNewWork)
                continue;
            if (s_desigManager.GetDesignationAt(target.Key).HasValue || !RimNeedsFill(terrain, target.Key, target.Value))
                continue;
            if (s_desigManager.AddOrReplaceDesignation(s_dumpingProto, BuildFlatLevelDesignationData(target.Key, target.Value))
                && FarmlandRimMatches(target.Key, target.Value))
            {
                s_farmlandRim.Add(target.Key, target.Value);
                pending.Add(target.Key);
                retained.Add(target.Key);
                placed++;
            }
        }
        if (placed > 0)
            Log.Info($"[ATD Farmland Intent] Placed {placed} rim dumping designation(s) for towers {string.Join(", ", cohort.Towers.Select(tower => tower.Id))}.");
        return pending.ToArray();
    }

    private static bool RimNeedsFill(TerrainManager terrain, Tile2i origin, int height)
    {
        for (int y = 0; y <= 4; y++)
            for (int x = 0; x <= 4; x++)
                if (terrain.GetHeight(origin + new RelTile2i(x, y)).Value.ToFloat() < height)
                    return true;
        return false;
    }

    private static bool FarmlandRimMatches(Tile2i origin, int height)
    {
        if (s_desigManager == null || s_dumpingProto == null)
            return false;
        var live = s_desigManager.GetDesignationAt(origin);
        return live.HasValue && live.Value.Prototype == s_dumpingProto
            && live.Value.Data.Equals(BuildFlatLevelDesignationData(origin, height));
    }

    private static void RemoveFarmlandRimAt(Tile2i origin)
    {
        if (s_farmlandRim.TryGetValue(origin, out int height))
        {
            if (FarmlandRimMatches(origin, height))
                s_desigManager!.RemoveDesignation(origin);
            s_farmlandRim.Remove(origin);
        }
    }

    private static void ClearFarmlandRim()
    {
        foreach (Tile2i origin in s_farmlandRim.Keys.ToArray())
            RemoveFarmlandRimAt(origin);
    }

    private static bool FarmlandFootprintHasPendingRim(IReadOnlyDictionary<Tile2i, int> footprint) =>
        s_farmlandRim.Keys.Any(origin => footprint.Keys.Any(cell =>
            Math.Abs(cell.X - origin.X) <= 4 && Math.Abs(cell.Y - origin.Y) <= 4));

    private static void SaveFarmlandRim(StringBuilder json)
    {
        if (s_farmlandRim.Count == 0)
            return;
        json.Append(",\"rim\":[");
        bool first = true;
        foreach (var rim in s_farmlandRim.OrderBy(cell => cell.Key.X).ThenBy(cell => cell.Key.Y))
        {
            if (!FarmlandRimMatches(rim.Key, rim.Value))
                continue;
            if (!first)
                json.Append(',');
            first = false;
            json.Append(FormattableString.Invariant($"{{\"x\":{rim.Key.X},\"y\":{rim.Key.Y},\"height\":{rim.Value}}}"));
        }
        json.Append(']');
    }

    private static void LoadFarmlandRim(Dict<string, object> root)
    {
        if (!s_farmlandEnabled || !root.TryGetValue("rim", out object raw) || raw is not object[] records)
            return;

        foreach (object value in records)
        {
            if (value is not Dict<string, object> record || !TryGetInt(record, "x", out int x)
                || !TryGetInt(record, "y", out int y) || !TryGetInt(record, "height", out int height)
                || !IsFarmlandHeightRepresentable(height))
                continue;
            var origin = new Tile2i(x, y);
            if (IsFarmlandOriginValid(origin) && !s_farmlandIntent.ContainsKey(origin) && FarmlandRimMatches(origin, height))
                s_farmlandRim[origin] = height;
        }
        if (s_farmlandRim.Count > 0)
            Log.Info($"[ATD Farmland Intent] Adopted {s_farmlandRim.Count} matching rim dumping designation(s).");
    }
}
