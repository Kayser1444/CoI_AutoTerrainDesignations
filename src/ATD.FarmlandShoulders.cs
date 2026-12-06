// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static readonly Dictionary<Tile2i, DesignationData> s_farmlandShoulders = new();

    private static Dictionary<Tile2i, FarmlandCohort> UpdateFarmlandShoulders(
        FarmlandCohort[] cohorts, MineTower[] towers, Dictionary<MineTower, FarmlandCohort> towerCohorts)
    {
        var pending = new Dictionary<Tile2i, FarmlandCohort>();
        if (s_desigManager == null || s_dumpingProto == null || s_farmlandOccupancy == null)
        {
            ClearFarmlandShoulders();
            return pending;
        }

        var reserved = new HashSet<Tile2i>(s_farmlandIntent.Keys);
        foreach (var legacy in s_farmingPreparationSessions.Values)
            reserved.UnionWith(legacy.Origins.Keys);

        var terrain = s_desigManager.TerrainManager;
        var candidates = new List<(FarmlandCohort Cohort, Tile2i Farm, DesignationData Data, FarmingPreparationShoulderSide Side)>();
        foreach (var cohort in cohorts)
        foreach (var plan in cohort.Plans.OrderBy(plan => plan.Intent.Origin.X).ThenBy(plan => plan.Intent.Origin.Y))
        {
            if (plan.Work is not (FarmlandWork.Prepare or FarmlandWork.RoughFill or FarmlandWork.Fill))
                continue;

            Tile2i farm = plan.Intent.Origin;
            int baseHeight = plan.Intent.Height - 1;
            bool RetainShoulder(Tile2i origin, FarmingPreparationShoulderSide side) =>
                s_farmlandShoulders.TryGetValue(origin, out var previous)
                && previous.Equals(BuildSlopedPreparationShoulderData(origin, baseHeight, side));

            foreach (var candidate in EnumerateNeededFarmingPreparationShoulders(farm, baseHeight, reserved, RetainShoulder))
            {
                Tile2i origin = candidate.Key;
                if (!IsFarmlandOriginValid(origin) || reserved.Contains(origin) || s_farmlandClearedSupportOrigins.Contains(origin)
                    || !CanPlaceFarmlandSupport(origin, cohort, towers, towerCohorts)
                    || EnumerateDesignatableTileCells(origin).Any(tile => s_farmlandOccupancy.IsOccupied(tile)))
                    continue;
                candidates.Add((cohort, farm, BuildSlopedPreparationShoulderData(origin, baseHeight, candidate.Value), candidate.Value));
            }
        }

        var supported = new HashSet<Tile2i>();
        int placed = 0;
        int corners = 0;
        foreach (var candidate in candidates.OrderBy(candidate => IsDiagonalFarmingPreparationShoulder(candidate.Side)))
        {
            var data = candidate.Data;
            Tile2i origin = data.OriginTile;
            bool diagonal = IsDiagonalFarmingPreparationShoulder(candidate.Side);
            if (supported.Contains(origin))
                continue;

            var live = s_desigManager.GetDesignationAt(origin);
            bool owned = live.HasValue && FarmlandShoulderMatches(origin, live.Value);
            bool matches = owned && live.Value.Data.Equals(data);
            // A corner that was already started keeps its support through the end of the job,
            // even if either of its cardinal neighbors has since finished.
            if (diagonal && !matches && !HasAdjacentCardinalPreparationShoulders(supported, candidate.Farm, candidate.Side))
                continue;
            if (!FarmlandShoulderNeedsFill(terrain, data) || (matches && live.Value.IsDumpingFulfilled))
            {
                supported.Add(origin);
                continue;
            }

            if (live.HasValue && !owned)
                continue;
            if (!matches)
            {
                if (!s_desigManager.AddOrReplaceDesignation(s_dumpingProto, data))
                    continue;
                s_farmlandShoulders[origin] = data;
                placed++;
                if (diagonal)
                    corners++;
            }
            supported.Add(origin);
            pending.Add(origin, candidate.Cohort);
        }

        foreach (Tile2i origin in s_farmlandShoulders.Keys.ToArray())
            if (!pending.ContainsKey(origin))
                RemoveFarmlandShoulderAt(origin);
        if (placed > 0)
            Log.Info($"[ATD Farmland Intent] Placed {placed} preparation shoulder(s) ({corners} corner).");
        return pending;
    }

    private static bool FarmlandShoulderNeedsFill(TerrainManager terrain, DesignationData data)
    {
        for (int y = 0; y <= 4; y++)
            for (int x = 0; x <= 4; x++)
                if (terrain.GetHeight(data.OriginTile + new RelTile2i(x, y)).Value.ToFloat()
                    < GetDesignationTargetHeightAt(data, x, y).Value.ToFloat() - FARMING_HEIGHT_EPSILON)
                    return true;
        return false;
    }

    private static bool FarmlandShoulderMatches(Tile2i origin, TerrainDesignation live) =>
        live.Prototype == s_dumpingProto && s_farmlandShoulders.TryGetValue(origin, out var data) && live.Data.Equals(data);

    private static void RemoveFarmlandShoulderAt(Tile2i origin)
    {
        if (!s_farmlandShoulders.ContainsKey(origin))
            return;
        var live = s_desigManager!.GetDesignationAt(origin);
        if (live.HasValue && FarmlandShoulderMatches(origin, live.Value))
            s_desigManager.RemoveDesignation(origin);
        s_farmlandShoulders.Remove(origin);
    }

    private static void ClearFarmlandShoulders()
    {
        foreach (Tile2i origin in s_farmlandShoulders.Keys.ToArray())
            RemoveFarmlandShoulderAt(origin);
    }

    private static void SaveFarmlandShoulders(StringBuilder json)
    {
        if (s_farmlandShoulders.Count == 0 || s_desigManager == null)
            return;
        json.Append(",\"shoulders\":[");
        bool first = true;
        foreach (var shoulder in s_farmlandShoulders.OrderBy(pair => pair.Key.X).ThenBy(pair => pair.Key.Y))
        {
            var live = s_desigManager.GetDesignationAt(shoulder.Key);
            if (!live.HasValue || !FarmlandShoulderMatches(shoulder.Key, live.Value))
                continue;
            if (!first)
                json.Append(',');
            first = false;
            var data = shoulder.Value;
            json.Append(FormattableString.Invariant($"{{\"x\":{shoulder.Key.X},\"y\":{shoulder.Key.Y},\"z\":{data.OriginTargetHeight.Value},\"zx\":{data.PlusXTargetHeight.Value},\"zxy\":{data.PlusXyTargetHeight.Value},\"zy\":{data.PlusYTargetHeight.Value}}}"));
        }
        json.Append(']');
    }

    private static void LoadFarmlandShoulders(Dict<string, object> root)
    {
        if (!s_farmlandEnabled || s_desigManager == null || s_dumpingProto == null
            || !root.TryGetValue("shoulders", out object raw) || raw is not object[] records)
            return;

        foreach (object value in records)
        {
            if (value is not Dict<string, object> record || !TryGetInt(record, "x", out int x) || !TryGetInt(record, "y", out int y)
                || !TryGetInt(record, "z", out int z) || !TryGetInt(record, "zx", out int zx)
                || !TryGetInt(record, "zxy", out int zxy) || !TryGetInt(record, "zy", out int zy))
                continue;
            var origin = new Tile2i(x, y);
            if (!IsFarmlandOriginValid(origin) || s_farmlandIntent.ContainsKey(origin))
                continue;
            var live = s_desigManager.GetDesignationAt(origin);
            if (!live.HasValue || live.Value.Prototype != s_dumpingProto)
                continue;
            var expected = new DesignationData(origin, new HeightTilesI(z), new HeightTilesI(zx),
                new HeightTilesI(zxy), new HeightTilesI(zy));
            if (live.Value.Data.Equals(expected))
                s_farmlandShoulders[origin] = expected;
        }
        if (s_farmlandShoulders.Count > 0)
            Log.Info($"[ATD Farmland Intent] Adopted {s_farmlandShoulders.Count} matching preparation shoulder(s).");
    }

    internal static string SuggestFarmlandShoulderFixtures(int towerId, int x, int y)
    {
        var designations = s_desigManager;
        var occupancy = s_farmlandOccupancy;
        if (designations == null || s_entitiesManager == null || occupancy == null)
            return "No loaded farmland fixture world.";
        var towers = s_entitiesManager.GetAllEntitiesOfType<IAreaManagingTower>().ToArray();
        MineTower? tower = towers.OfType<MineTower>().FirstOrDefault(candidate => candidate.Id.Value == towerId);
        if (tower == null)
            return "Test tower not found.";

        bool IsFree(Tile2i origin) => IsFarmlandOriginValid(origin) && CoversFarmlandOrigin(tower, origin)
            && !s_farmlandIntent.ContainsKey(origin) && !designations.GetDesignationAt(origin).HasValue
            && !EnumerateDesignatableTileCells(origin).Any(tile => occupancy.IsOccupied(tile));

        var terrain = designations.TerrainManager;
        var reserved = new HashSet<Tile2i>(s_farmlandIntent.Keys);
        var anchor = new Tile2i(x, y);
        var locations = FarmlandRectangle(SnapToDesignationGrid(tower.Area.BoundingBoxMin), SnapToDesignationGrid(tower.Area.BoundingBoxMax))
            .Where(IsFree).OrderBy(origin => origin.DistanceSqrTo(anchor));
        var fixtures = new List<string>();
        foreach (Tile2i origin in locations)
        {
            int height = GetSurfaceHeight(terrain, origin.AddXy(2)) + 1;
            if (height < 2 || height > 255)
                continue;
            var analysis = AnalyzeFarmingDesignation(origin, height, terrain);
            if (analysis.State != FarmingAnalysisState.ReadyForFilling)
                continue;

            var shoulders = EnumerateNeededFarmingPreparationShoulders(origin, height - 1, reserved)
                .Where(candidate => IsFree(candidate.Key)
                    && FarmlandShoulderNeedsFill(terrain, BuildSlopedPreparationShoulderData(candidate.Key, height - 1, candidate.Value)))
                .ToArray();
            var shoulderOrigins = new HashSet<Tile2i>(shoulders.Select(shoulder => shoulder.Key));
            if (!shoulders.Any(candidate => IsDiagonalFarmingPreparationShoulder(candidate.Value)
                && HasAdjacentCardinalPreparationShoulders(shoulderOrigins, origin, candidate.Value)))
                continue;
            fixtures.Add($"{origin.X} {origin.Y} {origin.X} {origin.Y} {height} base={analysis.MinSurfaceHeight:0.00}..{analysis.MaxSurfaceHeight:0.00} shoulders=[{string.Join(", ", shoulders.Select(shoulder => $"{shoulder.Key} {shoulder.Value}"))}]");
            if (fixtures.Count == 5)
                break;
        }
        return fixtures.Count == 0 ? "No exposed fill-ready corner fixture in this tower." : string.Join("\n", fixtures);
    }

    internal static string MeasureFarmlandShoulderFixture(int x, int y, int height)
    {
        var origin = new Tile2i(x, y);
        if (s_desigManager == null || !IsFarmlandOriginValid(origin))
            return "Invalid farmland origin.";
        var terrain = s_desigManager.TerrainManager;
        var analysis = AnalyzeFarmingDesignation(origin, height, terrain);
        float minSharedEdgeHeight = float.MaxValue;
        for (int i = 0; i <= 4; i++)
        {
            minSharedEdgeHeight = Math.Min(minSharedEdgeHeight, terrain.GetHeight(origin + new RelTile2i(i, 4)).Value.ToFloat());
            minSharedEdgeHeight = Math.Min(minSharedEdgeHeight, terrain.GetHeight(origin + new RelTile2i(4, i)).Value.ToFloat());
        }
        bool dumpFulfilled = IsFarmlandDumpingFulfilled(origin, height, s_desigManager);
        string live = string.Join(", ", s_farmlandShoulders
            .Where(shoulder => Math.Abs(shoulder.Key.X - x) <= 4 && Math.Abs(shoulder.Key.Y - y) <= 4)
            .Select(shoulder => $"{shoulder.Key}={shoulder.Value.OriginTargetHeight.Value}/{shoulder.Value.PlusXTargetHeight.Value}/{shoulder.Value.PlusXyTargetHeight.Value}/{shoulder.Value.PlusYTargetHeight.Value}"));
        return FormattableString.Invariant($"Farmland {origin} target={height} soilState={analysis.State} surface={analysis.MinSurfaceHeight:0.000}..{analysis.MaxSurfaceHeight:0.000} minFarmable={analysis.MinFarmableThicknessInBand:0.000} sharedEdgeMin={minSharedEdgeHeight:0.000} dumpFulfilled={dumpFulfilled} pendingShoulders=[{live}]");
    }
}
