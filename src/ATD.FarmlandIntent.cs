// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using CoI.AutoHelpers.Persistence;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Serialization;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    internal const string FarmlandIntentConfigKey = "atdFarmlandIntent";
    // Leave room for the preparation floor and the outer edge of its shoulder.
    private static readonly int s_minFarmlandTarget = HeightTilesF.MinValue.TilesHeightCeiled.Value + 2;
    private static readonly int s_maxFarmlandTarget = HeightTilesF.MaxValue.TilesHeightFloored.Value;

    private enum FarmlandWork { Level, Prepare, Fill, RoughFill }
    private readonly struct FarmlandIntent(Tile2i origin, int height)
    {
        public readonly Tile2i Origin = origin;
        public readonly int Height = height;
    }

    private readonly struct TerrainEdit(Tile2i start, Tile2i end, int? height)
    {
        public readonly Tile2i Start = start;
        public readonly Tile2i End = end;
        public readonly int? Height = height;
        public readonly ITerrainClipboardEdit? Clipboard;
        public TerrainEdit(ITerrainClipboardEdit clipboard) : this(default, default, null) => Clipboard = clipboard;
    }

    private readonly struct FarmlandPlan(FarmlandIntent intent, FarmlandWork? work, string status, bool ready = false,
        bool canDeferLeveling = false)
    {
        public readonly FarmlandIntent Intent = intent;
        public readonly FarmlandWork? Work = work;
        public readonly string Status = status;
        public readonly bool Ready = ready;
        public readonly bool CanDeferLeveling = canDeferLeveling;
    }

    private sealed class FarmlandCohort
    {
        public readonly HashSet<MineTower> Towers = new();
        public readonly List<FarmlandPlan> Plans = new();
    }

    // One FIFO orders rectangular Farmland edits, Cut and Paste.
    // Only the simulation mutates live designations and the ownership ledger.
    private static readonly ConcurrentQueue<TerrainEdit> s_terrainEdits = new();
    private static readonly Dictionary<Tile2i, int> s_farmlandIntent = new();
    private static readonly Dictionary<Tile2i, FarmlandWork> s_farmlandWork = new();
    private static Dictionary<Tile2i, int> s_farmlandSnapshot = new();
    private static Dictionary<Tile2i, int> s_readyFarmlandSnapshot = new();
    private static TerrainOccupancyManager? s_farmlandOccupancy;
    private static readonly Dictionary<MineTower, LooseProductProto[]> s_farmlandOriginalDumpRules = new();
    private static volatile MineTower[] s_farmlandFillTowers = Array.Empty<MineTower>();
    private static bool s_farmlandSaveSuspended;
    private static volatile bool s_farmlandEnabled;
    private static volatile string s_farmlandStatus = "Farmland intent is disabled.";

    internal static void LoadFarmlandIntent(IModStateJsonStore store, TerrainOccupancyManager occupancy)
    {
        s_farmlandOccupancy = occupancy;
        s_farmlandEnabled = true;
        try
        {
            string json = store.LoadJson();
            if (string.IsNullOrWhiteSpace(json))
                return;
            if (new JsonParser().Parse(new StringReader(json)) is not Dict<string, object> root
                || !TryGetInt(root, "version", out int version) || version != 1
                || !root.TryGetValue("cells", out object raw) || raw is not object[] cells)
                return;

#if DEBUG
            s_farmlandEnabled = !TryGetBool(root, "enabled", out bool enabled) || enabled;
#endif
            int skipped = 0;
            foreach (object value in cells)
            {
                if (value is not Dict<string, object> cell
                    || !TryGetInt(cell, "x", out int x) || !TryGetInt(cell, "y", out int y)
                    || !TryGetInt(cell, "height", out int height)
                    || !IsFarmlandOriginValid(new Tile2i(x, y)) || !IsFarmlandHeightRepresentable(height)
                    || s_farmlandIntent.ContainsKey(new Tile2i(x, y)))
                {
                    skipped++;
                    continue;
                }

                Tile2i origin = new Tile2i(x, y);
                s_farmlandIntent.Add(origin, height);
                if (TryGetString(cell, "work", out string role)
                    && Enum.TryParse(role, out FarmlandWork work) && Enum.IsDefined(typeof(FarmlandWork), work)
                    && OwnedFarmlandWorkMatches(origin, height, work))
                    s_farmlandWork.Add(origin, work);
            }
            LoadFarmlandAccessRamps(root);
            LoadFarmlandRim(root);
            LoadFarmlandShoulders(root);
            LoadFarmlandClearedSupportOrigins(root);
            LoadFarmlandTruckReleases(root);
            s_farmlandResumingFill = s_farmlandWork.ContainsValue(FarmlandWork.Fill) || s_farmlandRim.Count > 0;
            PublishFarmlandIntent();
            Log.Info($"[ATD Farmland Intent] Loaded {s_farmlandIntent.Count} intent cells and adopted {s_farmlandWork.Count} matching work records (skipped records: {skipped}).");
        }
        catch (Exception ex)
        {
            s_log.Exception(ex, "LoadFarmlandIntent");
        }
    }

    internal static void SaveFarmlandIntent(IModStateJsonStore store)
    {
        // The serialized tower rules should be the player's normal rules. Keep
        // vanilla designations and the matching structural ledger as they are.
        s_farmlandSaveSuspended = true;
        RestoreFarmlandDumpRules();
        SuspendFarmlandAccessForSave();
        var json = new StringBuilder("{\"version\":1,\"enabled\":");
        json.Append(s_farmlandEnabled ? "true" : "false").Append(",\"cells\":[");
        bool first = true;
        foreach (var cell in s_farmlandIntent.OrderBy(cell => cell.Key.X).ThenBy(cell => cell.Key.Y))
        {
            if (!first)
                json.Append(',');
            first = false;
            json.Append(FormattableString.Invariant($"{{\"x\":{cell.Key.X},\"y\":{cell.Key.Y},\"height\":{cell.Value}"));
            if (s_farmlandWork.TryGetValue(cell.Key, out FarmlandWork role)
                && OwnedFarmlandWorkMatches(cell.Key, cell.Value, role))
                json.Append(",\"work\":\"").Append(role).Append('"');
            json.Append('}');
        }
        json.Append(']');
        SaveFarmlandAccessRamps(json);
        SaveFarmlandRim(json);
        SaveFarmlandShoulders(json);
        SaveFarmlandClearedSupportOrigins(json);
        SaveFarmlandTruckReleases(json);
        var result = store.SaveJson(json.Append('}').ToString());
        if (!result.Succeeded)
            s_log.Warning($"[ATD Farmland Intent] Cache write failed: {result.ErrorMessage}");
    }

    internal static void ResumeFarmlandIntentAfterSave() => s_farmlandSaveSuspended = false;

    internal static void ResetFarmlandIntent()
    {
        s_farmlandEnabled = false;
        s_farmlandSaveSuspended = false;
        s_farmlandOriginalDumpRules.Clear();
        s_farmlandFillTowers = Array.Empty<MineTower>();
        s_farmlandOccupancy = null;
        while (s_terrainEdits.TryDequeue(out _)) { }
        s_farmlandIntent.Clear();
        s_farmlandWork.Clear();
        s_farmlandAccessSessions.Clear();
        s_farmlandAccessRamps.Clear();
        s_farmlandRim.Clear();
        s_farmlandShoulders.Clear();
        s_farmlandClearedSupportOrigins.Clear();
        ResetFarmlandVehicleClearOut();
        s_farmlandTruckReleases.Clear();
        PublishFarmlandIntent();
        s_farmlandStatus = "Farmland intent is disabled.";
        ResetFarmlandPlacement();
        ResetFarmlandEditor();
    }

    internal static string EnableFarmlandIntent()
    {
        s_farmlandEnabled = true;
        s_farmlandTool?.RefreshVisibility();
        return "Farmland intent enabled. After researching Terrain Leveling, use Farmland designations on the main toolbar.";
    }

    internal static string QueueFarmlandIntent(int x, int y, int endX, int endY, int? height)
    {
        if (!s_farmlandEnabled)
            return "Enable farmland intent with atd_farmland_intent_enable first.";
        var start = new Tile2i(x, y);
        var end = new Tile2i(endX, endY);
        if (!IsFarmlandOriginValid(start) || !IsFarmlandOriginValid(end))
            return "Use 4×4-aligned origins on the map.";
        if (height.HasValue && !IsFarmlandHeightRepresentable(height.Value))
            return "The target is outside the game's representable terrain heights.";
        s_terrainEdits.Enqueue(new TerrainEdit(start, end, height));
        return height.HasValue ? "Queued farmland intent paint." : "Queued farmland intent clear.";
    }

    private static bool IsFarmlandHeightRepresentable(int height) =>
        height >= s_minFarmlandTarget && height <= s_maxFarmlandTarget;

    private static IEnumerable<Tile2i> FarmlandRectangle(Tile2i start, Tile2i end)
    {
        for (int x = Math.Min(start.X, end.X); x <= Math.Max(start.X, end.X); x += 4)
            for (int y = Math.Min(start.Y, end.Y); y <= Math.Max(start.Y, end.Y); y += 4)
                yield return new Tile2i(x, y);
    }

    internal static void ApplyQueuedTerrainEdits()
    {
        if (s_farmlandSaveSuspended || s_terrainEdits.IsEmpty)
            return;

        bool painted = false;
        while (s_terrainEdits.TryDequeue(out TerrainEdit edit))
        {
            if (edit.Clipboard is { } clipboard)
            {
                if (painted) FinishFarmlandIntentEdits();
                painted = false;
                clipboard.Apply();
                continue;
            }
            painted = true;
            foreach (Tile2i origin in FarmlandRectangle(edit.Start, edit.End))
            {
                if (edit.Height is int height)
                {
                    if (s_desigManager is { } manager && manager.IsDesignationAllowed(
                        new DesignationData(origin, new HeightTilesI(height)), out _))
                        PaintFarmlandCell(manager, origin, height);
                }
                else if (s_farmlandIntent.TryGetValue(origin, out int formerHeight))
                {
                    CancelFarmlandPlacementsAt(origin);
                    RemoveOwnedFarmlandWork(origin, formerHeight);
                    s_farmlandIntent.Remove(origin);
                }
            }
        }
        if (painted) FinishFarmlandIntentEdits();
    }

    // Only an explicit paint can displace other work. Match vanilla's replacement
    // at this origin even when no tower is ready to materialize the new work.
    private static void PaintFarmlandCell(TerrainDesignationsManager manager, Tile2i origin, int height)
    {
        if (s_farmlandIntent.TryGetValue(origin, out int previous))
        {
            if (previous != height)
                CancelFarmlandPlacementsAt(origin);
            else if (s_farmlandWork.TryGetValue(origin, out var role) && OwnedFarmlandWorkMatches(origin, height, role))
                return;
        }
        AllowFarmlandSupportNear(origin);
        RemoveFarmlandAccessRampAt(origin);
        RemoveFarmlandRimAt(origin);
        RemoveFarmlandShoulderAt(origin);
        s_farmlandWork.Remove(origin);
        manager.RemoveDesignation(origin);
        manager.m_surfaceDesignationsManager.Value.RemoveDesignation(origin);
        s_farmlandIntent[origin] = height;
    }

    private static void FinishFarmlandIntentEdits()
    {
        InvalidateFarmlandAccessPlan();
        if (!s_farmlandWork.ContainsValue(FarmlandWork.Fill) && s_farmlandRim.Count == 0 && s_farmlandShoulders.Count == 0)
            RestoreFarmlandDumpRules();
        PublishFarmlandIntent();
    }

    private static void PublishFarmlandIntent()
    {
        var snapshot = new Dictionary<Tile2i, int>(s_farmlandIntent);
        var ready = new Dictionary<Tile2i, int>();
        if (s_desigManager is { } manager)
            foreach (var cell in snapshot)
                if (IsFarmlandReady(cell.Key, cell.Value, manager))
                    ready.Add(cell.Key, cell.Value);
        Volatile.Write(ref s_readyFarmlandSnapshot, ready);
        Volatile.Write(ref s_farmlandSnapshot, snapshot);
    }

    private static bool IsFarmlandOriginValid(Tile2i origin) =>
        s_desigManager is { } manager && origin.X >= 0 && origin.Y >= 0
        && origin.X < manager.TerrainManager.TerrainSize.X - 4
        && origin.Y < manager.TerrainManager.TerrainSize.Y - 4
        && SnapToDesignationGrid(origin) == origin;

    internal static string DescribeFarmlandIntent()
    {
        Log.Info("[ATD Farmland Intent] " + s_farmlandStatus);
        return s_farmlandStatus;
    }

    internal static string SuggestFarmlandIntentFixture()
    {
        if (s_desigManager == null || s_entitiesManager == null || s_farmlandOccupancy == null)
            return "Farmland intent world data is unavailable.";
        var towers = GetFarmlandTowers();
        TerrainManager terrain = s_desigManager.TerrainManager;
        var output = new StringBuilder($"[ATD Farmland Fixture] towers={towers.Length}");
        foreach (var tower in towers.Where(t => !IsUsingLegacyFarmland(t)).Take(5))
        {
            var min = SnapToDesignationGrid(tower.Area.BoundingBoxMin);
            var max = SnapToDesignationGrid(tower.Area.BoundingBoxMax);
            var candidate = FarmlandRectangle(min, max)
                .Where(origin => IsFarmlandOriginValid(origin) && tower.Area.ContainsTile(origin.AddXy(2))
                    && !s_desigManager.GetDesignationAt(origin).HasValue
                    && !EnumerateDesignatableTileCells(origin).Any(tile => s_farmlandOccupancy.IsOccupied(tile)))
                .Select(origin => new FarmlandIntent(origin, Math.Max(2, GetSurfaceHeight(terrain, origin) + 2)))
                .FirstOrDefault(cell => AnalyzeFarmingDesignation(cell.Origin, cell.Height, terrain).State
                    == FarmingAnalysisState.NeedsPreparation);
            if (candidate.Height > 0)
                output.Append($" | tower={tower.Id}: paint {candidate.Origin.X} {candidate.Origin.Y} {candidate.Origin.X} {candidate.Origin.Y} {candidate.Height}");
        }
        Log.Info(output.ToString());
        return output.ToString();
    }

    internal static string QuickFulfillFarmlandIntentFixture(int x, int y)
    {
        Tile2i origin = new Tile2i(x, y);
        if (s_inputScheduler == null || !s_farmlandIntent.TryGetValue(origin, out int height)
            || !s_farmlandWork.TryGetValue(origin, out var work)
            || !OwnedFarmlandWorkMatches(origin, height, work))
            return "No owned farmland work at that origin.";
        var soil = GetFarmableDumpProducts().FirstOrDefault();
        if (soil == null)
            return "No farmable fill product available.";
        var area = new RectangleTerrainArea2i(origin, new RelTile2i(4, 4));
        s_inputScheduler.ScheduleInputCmd(new QuickFulfillDesignationsCmd(area, Option<ProductProto>.Some(soil)));
        return $"Scheduled vanilla sandbox fulfillment for {work} at {x},{y}.";
    }

    private static MineTower[] GetFarmlandTowers() => s_entitiesManager!
        .GetAllEntitiesOfType<IAreaManagingTower>().OfType<MineTower>()
        .Where(tower => tower.IsConstructed && !tower.IsDestroyed).OrderBy(tower => tower.Id).ToArray();

    private static bool CoversFarmlandOrigin(MineTower tower, Tile2i origin) => tower.Area.ContainsTile(origin.AddXy(2));

    internal static string DescribeFarmlandTowers()
    {
        if (s_entitiesManager == null)
            return "No farmland world is loaded.";
        var towers = GetFarmlandTowers();
        var cells = Volatile.Read(ref s_farmlandSnapshot);
        var status = new StringBuilder();
        foreach (var tower in towers)
        {
            int covered = cells.Keys.Count(origin => CoversFarmlandOrigin(tower, origin));
            var work = tower.ManagedDesignations.Where(designation => s_farmlandWork.ContainsKey(designation.OriginTileCoord)).ToArray();
            string roles = string.Join(", ", work.GroupBy(designation => s_farmlandWork[designation.OriginTileCoord])
                .OrderBy(group => group.Key).Select(group => $"{group.Key}={group.Count()}"));
            string products = string.Join(",", tower.DumpableProducts.Select(product => product.Id).OrderBy(id => id.Value));
            string shared = string.Join(" ", work.Where(designation => towers.Any(other => other != tower
                && other.ManagedDesignations.Contains(designation))).Select(designation => designation.OriginTileCoord));
            status.AppendLine($"Tower {tower.Id}: enabled={tower.IsEnabled}, intent={covered}, work=[{roles}], shared=[{shared}], soilOnly={s_farmlandOriginalDumpRules.ContainsKey(tower)}, dump=[{products}]");
        }
        return status.ToString().TrimEnd();
    }

    private static bool CanPlaceFarmlandSupport(Tile2i origin, FarmlandCohort cohort, MineTower[] towers,
        Dictionary<MineTower, FarmlandCohort> towerCohorts) =>
        cohort.Towers.Any(tower => CoversFarmlandOrigin(tower, origin))
        && !towers.Any(tower => CoversFarmlandOrigin(tower, origin) && (IsUsingLegacyFarmland(tower)
            || (towerCohorts.TryGetValue(tower, out var other) && other != cohort)));

    private static Dictionary<MineTower, FarmlandCohort> GroupFarmlandByCoverage(
        Dictionary<Tile2i, MineTower[]> coverage)
    {
        var groups = new Dictionary<MineTower, FarmlandCohort>();
        foreach (MineTower[] covering in coverage.Values)
        {
            if (covering.Length == 0)
                continue;
            var group = covering.Select(tower => groups.TryGetValue(tower, out var found) ? found : null)
                .FirstOrDefault(found => found != null) ?? new FarmlandCohort();
            foreach (MineTower tower in covering)
            {
                if (groups.TryGetValue(tower, out var other) && other != group)
                {
                    foreach (MineTower member in other.Towers)
                    {
                        groups[member] = group;
                        group.Towers.Add(member);
                    }
                }
                groups[tower] = group;
                group.Towers.Add(tower);
            }
        }
        return groups;
    }

    private static bool IsUsingLegacyFarmland(IAreaManagingTower tower) =>
        TryGetTowerEntityId(tower, out var id)
        && s_farmingPreparationSessions.TryGetValue(id, out var session)
        && (session.Enabled || session.Active);

    internal static void TickFarmlandIntent()
    {
        if (!s_farmlandEnabled || s_farmlandSaveSuspended || s_desigManager == null
            || s_entitiesManager == null || s_farmlandOccupancy == null)
            return;
        if (s_farmlandIntent.Count == 0)
        {
            ResetFarmlandVehicleClearOut();
            StopFarmlandAccess("OwnerWorkCompleted");
            ClearFarmlandRim();
            ClearFarmlandShoulders();
            RestoreFarmlandDumpRules();
            s_farmlandStatus = "No farmland intent.";
            return;
        }

        var towers = GetFarmlandTowers();
        var cells = Volatile.Read(ref s_farmlandSnapshot);
        var coverage = cells.Keys.ToDictionary(origin => origin,
            origin => towers.Where(tower => CoversFarmlandOrigin(tower, origin)).ToArray());
        var towerCohorts = GroupFarmlandByCoverage(coverage);
        var rampPlots = FindFarmlandWithPreparationAccess();
        var status = new StringBuilder();
        var ready = new Dictionary<Tile2i, int>();
        foreach (var pair in cells)
        {
            var cell = new FarmlandIntent(pair.Key, pair.Value);
            var live = s_desigManager.GetDesignationAt(cell.Origin);
            if (s_farmlandWork.TryGetValue(cell.Origin, out var role)
                && !OwnedFarmlandWorkMatches(cell.Origin, cell.Height, role))
                s_farmlandWork.Remove(cell.Origin);

            if (coverage[cell.Origin].Length == 0)
            {
                RemoveOwnedFarmlandWork(cell.Origin, cell.Height);
                if (IsFarmlandReady(cell.Origin, cell.Height, s_desigManager))
                    ready.Add(cell.Origin, cell.Height);
                status.AppendLine($"{cell.Origin.X},{cell.Origin.Y} z={cell.Height}: Waiting for mine tower coverage");
                continue;
            }
            var cohort = towerCohorts[coverage[cell.Origin][0]];
            FarmlandPlan plan = cohort.Towers.Any(IsUsingLegacyFarmland)
                ? new FarmlandPlan(cell, null, "Waiting for legacy farmland automation to stop")
                : EnumerateDesignatableTileCells(cell.Origin).Any(tile => s_farmlandOccupancy.IsOccupied(tile))
                    ? new FarmlandPlan(cell, null, "Blocked by a building")
                    : live.HasValue && !s_farmlandWork.ContainsKey(cell.Origin)
                        ? new FarmlandPlan(cell, null, "Blocked by existing vanilla work")
                        : PlanFarmlandCell(cell, s_desigManager, live.ValueOrNull,
                            rampPlots?.Contains(cell.Origin) == true);
            cohort.Plans.Add(plan);
            if (plan.Ready)
                ready.Add(cell.Origin, cell.Height);
        }

        var cohorts = towerCohorts.Values.Distinct().OrderBy(cohort => cohort.Towers.Min(tower => tower.Id)).ToArray();
        var shoulders = UpdateFarmlandShoulders(cohorts, towers, towerCohorts);
        var retainedRim = new HashSet<Tile2i>();
        var fillTowers = new HashSet<MineTower>();
        var clearingTowers = new HashSet<MineTower>();
        var accessWork = new Dictionary<MineTower, (bool IsFilling, List<FarmingOriginSession> Origins)>();
        foreach (FarmlandCohort cohort in cohorts)
            ProcessFarmlandCohort(cohort, towers, towerCohorts, coverage, shoulders, retainedRim,
                fillTowers, clearingTowers, rampPlots, accessWork, status);
        foreach (Tile2i origin in s_farmlandRim.Keys.ToArray())
            if (!retainedRim.Contains(origin))
                RemoveFarmlandRimAt(origin);
        ReconcileFarmlandDumpRules(fillTowers);
        RetainFarmlandVehicleClearOut(clearingTowers);
        UpdateFarmlandAccess(accessWork, status);
        if (s_farmlandShoulders.Count > 0)
            status.AppendLine($"Farmland shoulders: {s_farmlandShoulders.Count} dumping designation(s) pending.");
        if (s_farmlandRim.Count > 0)
            status.AppendLine($"Farmland rim: {s_farmlandRim.Count} dumping designation(s) pending.");
        Volatile.Write(ref s_readyFarmlandSnapshot, ready);
        s_farmlandStatus = status.ToString().TrimEnd();
    }

    private static void ProcessFarmlandCohort(FarmlandCohort cohort, MineTower[] towers,
        Dictionary<MineTower, FarmlandCohort> towerCohorts, Dictionary<Tile2i, MineTower[]> coverage,
        Dictionary<Tile2i, FarmlandCohort> shoulders, HashSet<Tile2i> retainedRim,
        HashSet<MineTower> fillTowers, HashSet<MineTower> clearingTowers, HashSet<Tile2i>? rampPlots,
        Dictionary<MineTower, (bool IsFilling, List<FarmingOriginSession> Origins)> accessWork, StringBuilder status)
    {
        var plans = cohort.Plans;
        bool needsTopsoil = plans.Any(plan => plan.Work == FarmlandWork.Fill);
        // A delivery can leave a high spot while the excavator is still on
        // the lower floor. Withdrawing all other deliveries then strands it.
        // Finish the active fill pass before trimming the raised topsoil.
        if (needsTopsoil && plans.Any(plan => s_farmlandWork.TryGetValue(plan.Intent.Origin, out var work)
            && work == FarmlandWork.Fill))
        {
            for (int i = 0; i < plans.Count; i++)
            {
                var plan = plans[i];
                if (plan.CanDeferLeveling)
                    plans[i] = new FarmlandPlan(plan.Intent, null, "Waiting for final leveling");
            }
        }
        bool excavate = plans.Any(plan => plan.Work is FarmlandWork.Level or FarmlandWork.Prepare);
        var cuttingRamps = excavate && rampPlots != null
            ? cohort.Towers.Where(HasFarmlandRampToExcavate).ToArray()
            : Array.Empty<MineTower>();
        bool roughFill = plans.Any(plan => plan.Work == FarmlandWork.RoughFill);
        bool prepare = excavate || roughFill;
        var cohortShoulders = shoulders.Where(pair => pair.Value == cohort).Select(pair => pair.Key).ToArray();
        bool needsShoulders = cohortShoulders.Length > 0;
        bool clearingVehicles = false;
        if (!prepare && !needsShoulders && needsTopsoil)
        {
            foreach (MineTower tower in cohort.Towers.Where(tower => tower.IsEnabled).OrderBy(tower => tower.Id))
            {
                clearingTowers.Add(tower);
                // Every tower gets a chance to clear its vehicles this pass.
                clearingVehicles |= !EnsureFarmlandVehiclesCleared(tower, plans);
            }
        }
        bool soilAllowed = !prepare && !clearingVehicles && GetFarmableDumpProducts().Count > 0;
        // The last ramp segment can occupy the only rim cell at the new
        // grade. Release preparation access before collecting the rim so
        // the first truck can target the entrance on this very pass.
        if (soilAllowed && !needsShoulders && needsTopsoil)
        {
            foreach (var tower in cohort.Towers)
                if (s_farmlandAccessSessions.TryGetValue(tower.Id, out var access) && !access.IsFilling)
                    StopFarmlandAccess(tower.Id, "FarmlandAccessPhaseChanged");
        }
        var rims = soilAllowed && !needsShoulders
            ? UpdateFarmlandRim(cohort, towers, towerCohorts, retainedRim, allowNewWork: needsTopsoil)
            : Array.Empty<Tile2i>();
        bool fill = soilAllowed && !needsShoulders;
        if (soilAllowed)
        {
            var fillOrigins = needsShoulders ? cohortShoulders : rims.Concat(plans
                .Where(plan => plan.Work == FarmlandWork.Fill).Select(plan => plan.Intent.Origin));
            foreach (Tile2i origin in fillOrigins)
                foreach (MineTower tower in towers.Where(tower => CoversFarmlandOrigin(tower, origin)))
                    if (fillTowers.Add(tower))
                        ApplyFarmlandDumpRules(tower);
        }

        // Revoke obsolete designations, including unfinished fills when newly
        // painted cells need preparation.
        foreach (FarmlandPlan plan in plans)
        {
            if (!s_farmlandWork.TryGetValue(plan.Intent.Origin, out var role))
                continue;
            // Soil from the next cut can fall onto a finished floor and close
            // the entrance. Leave that cut active until excavation finishes.
            if (excavate && role == FarmlandWork.Prepare && plan.Work == FarmlandWork.Fill
                && rampPlots?.Contains(plan.Intent.Origin) == true)
                continue;
            if (role != plan.Work || (role == FarmlandWork.Fill && !fill))
                RemoveOwnedFarmlandWork(plan.Intent.Origin, plan.Intent.Height);
        }

        bool accessIsFilling = !excavate;
        foreach (FarmlandPlan plan in plans)
        {
            var cell = plan.Intent;
            string description = plan.Status;
            // Keep the excavator on the approach until trucks can follow it.
            // The access session still owns the ramp while the plot waits.
            if (plan.Work == FarmlandWork.Prepare && cuttingRamps.Length != 0
                && rampPlots?.Contains(cell.Origin) == true && cuttingRamps.Any(coverage[cell.Origin].Contains))
            {
                RemoveOwnedFarmlandWork(cell.Origin, cell.Height);
                foreach (var tower in cuttingRamps)
                    if (coverage[cell.Origin].Contains(tower) && !accessWork.ContainsKey(tower))
                        accessWork.Add(tower, (false, new List<FarmingOriginSession>()));
                description = "Waiting for ramp excavation";
            }
            else if (plan.Work is FarmlandWork.Level or FarmlandWork.Prepare or FarmlandWork.RoughFill
                || (plan.Work == FarmlandWork.Fill && fill))
            {
                if (!TryMaterializeFarmlandWork(cell, plan.Work.Value))
                    description = "Blocked by vanilla work placement";
                else if (IsFarmlandDumpWork(plan.Work.Value) == accessIsFilling)
                    AddFarmlandAccessWork(accessWork, coverage[cell.Origin], cell.Origin,
                        FarmlandWorkData(cell.Origin, cell.Height, plan.Work.Value), cell.Height, accessIsFilling);
            }
            else if (plan.Work == FarmlandWork.Fill)
                description = prepare ? "Waiting for tower preparation" : needsShoulders
                    ? "Waiting for preparation shoulders" : clearingVehicles
                    ? "Waiting for vehicles to clear the fill area" : "Waiting for soil dump rules";

            status.AppendLine($"{cell.Origin.X},{cell.Origin.Y} z={cell.Height}: {description} (towers {string.Join(", ", coverage[cell.Origin].Select(tower => tower.Id))})");
        }
        if (!excavate)
        {
            foreach (Tile2i origin in cohortShoulders)
            {
                var data = s_farmlandShoulders[origin];
                AddFarmlandAccessWork(accessWork, cohort.Towers.Where(tower => CoversFarmlandOrigin(tower, origin)),
                    origin, data, data.OriginTargetHeight.Value, isFilling: true);
            }
            foreach (Tile2i origin in rims)
            {
                int height = s_farmlandRim[origin];
                AddFarmlandAccessWork(accessWork, cohort.Towers.Where(tower => CoversFarmlandOrigin(tower, origin)),
                    origin, BuildFlatLevelDesignationData(origin, height), height, isFilling: true);
            }
        }
    }

    private static FarmlandPlan PlanFarmlandCell(FarmlandIntent cell, TerrainDesignationsManager manager,
        TerrainDesignation? live, bool onRampPlot)
    {
        var analysis = AnalyzeFarmingDesignation(cell.Origin, cell.Height, manager.TerrainManager);
        int baseHeight = cell.Height - 1;
        if (onRampPlot && analysis.State == FarmingAnalysisState.ReadyForFilling)
        {
            // A deferred cut can have a ridge of farmable soil after the ramp
            // is dug. Once placed, use native fulfillment including shared edges.
            bool needsCut = live == null
                ? analysis.MaxSurfaceHeight > baseHeight + FARMING_HEIGHT_EPSILON
                : s_farmlandWork.TryGetValue(cell.Origin, out var role)
                    && role == FarmlandWork.Prepare && live.IsMiningNotFulfilled;
            if (needsCut)
                return new FarmlandPlan(cell, FarmlandWork.Prepare, "Preparing");
        }

        if (analysis.State == FarmingAnalysisState.NeedsPreparation
            && analysis.MinSurfaceHeight < baseHeight - FARMING_HEIGHT_EPSILON
            && ((s_farmlandWork.TryGetValue(cell.Origin, out var work) && work == FarmlandWork.RoughFill)
                || ShouldUseDumpingForFarmingPreparation(cell.Origin, baseHeight)))
            return new FarmlandPlan(cell, FarmlandWork.RoughFill, "Rough filling");
        return analysis.State switch
        {
            FarmingAnalysisState.Done when IsFarmlandDumpingFulfilled(cell.Origin, cell.Height, manager)
                => new FarmlandPlan(cell, null, "Ready", ready: true),
            FarmingAnalysisState.Done or FarmingAnalysisState.ReadyForFilling
                => new FarmlandPlan(cell, FarmlandWork.Fill, "Filling"),
            FarmingAnalysisState.NeedsLeveling when analysis.MaxSurfaceHeight > cell.Height + FARMING_HEIGHT_EPSILON
                => new FarmlandPlan(cell, FarmlandWork.Level, "Leveling",
                    canDeferLeveling: analysis.MinFarmableThicknessInBand >= MIN_FARMABLE_THICKNESS
                        && IsFarmlandDumpingFulfilled(cell.Origin, cell.Height, manager)),
            _ => new FarmlandPlan(cell, FarmlandWork.Prepare, "Preparing"),
        };
    }

    private static bool IsFarmlandReady(Tile2i origin, int targetHeight, TerrainDesignationsManager manager) =>
        AnalyzeFarmingDesignation(origin, targetHeight, manager.TerrainManager).State == FarmingAnalysisState.Done
        && IsFarmlandDumpingFulfilled(origin, targetHeight, manager);

    private static bool IsFarmlandDumpingFulfilled(Tile2i origin, int targetHeight, TerrainDesignationsManager manager)
    {
        if (s_dumpingProto == null || !s_dumpingProto.IsFulfilledDumpingFn.HasValue)
            return false;

        var isFulfilled = s_dumpingProto.IsFulfilledDumpingFn.Value;
        var target = new HeightTilesF(targetHeight);
        var terrain = manager.TerrainManager;
        // The soil band covers 4x4 columns. Vanilla dumping also checks the
        // shared edge vertices, even when there is no live designation to query.
        for (int y = 0; y <= 4; y++)
        {
            for (int x = 0; x <= 4; x++)
            {
                Tile2i vertex = origin + new RelTile2i(x, y);
                var vertexAndIndex = new Tile2iAndIndex((ushort)vertex.X, (ushort)vertex.Y, terrain.GetTileIndex(vertex).Value);
                if (!isFulfilled(manager, vertexAndIndex, target, x == 4 || y == 4))
                    return false;
            }
        }
        return true;
    }

    private static TerrainDesignationProto? FarmlandWorkProto(FarmlandWork work) =>
        work is FarmlandWork.Fill or FarmlandWork.RoughFill ? s_dumpingProto : s_levelingProto;

    private static DesignationData FarmlandWorkData(Tile2i origin, int height, FarmlandWork work) =>
        new DesignationData(origin, new HeightTilesI(work is FarmlandWork.Prepare or FarmlandWork.RoughFill ? height - 1 : height));

    private static bool OwnedFarmlandWorkMatches(Tile2i origin, int height, FarmlandWork work)
    {
        if (s_desigManager == null)
            return false;
        var live = s_desigManager.GetDesignationAt(origin);
        return live.HasValue && live.Value.Prototype == FarmlandWorkProto(work)
            && live.Value.Data.Equals(FarmlandWorkData(origin, height, work));
    }

    private static void RemoveOwnedFarmlandWork(Tile2i origin, int height)
    {
        if (!s_farmlandWork.TryGetValue(origin, out var role))
            return;
        if (OwnedFarmlandWorkMatches(origin, height, role))
            s_desigManager!.RemoveDesignation(origin);
        s_farmlandWork.Remove(origin);
    }

    private static bool TryMaterializeFarmlandWork(FarmlandIntent cell, FarmlandWork role)
    {
        if (s_farmlandWork.ContainsKey(cell.Origin))
            return OwnedFarmlandWorkMatches(cell.Origin, cell.Height, role);
        var proto = FarmlandWorkProto(role);
        if (proto == null || s_desigManager == null || s_desigManager.GetDesignationAt(cell.Origin).HasValue)
            return false;
        if (!s_desigManager.AddOrReplaceDesignation(proto, FarmlandWorkData(cell.Origin, cell.Height, role)))
            return false;
        s_farmlandWork[cell.Origin] = role;
        if (role is FarmlandWork.RoughFill or FarmlandWork.Fill)
            LogDebug($"[ATD Farmland Intent] Placed {role} at {cell.Origin} target={FarmlandWorkData(cell.Origin, cell.Height, role).OriginTargetHeight.Value}.");
        return true;
    }

    private static void ApplyFarmlandDumpRules(MineTower tower)
    {
        if (!s_farmlandOriginalDumpRules.ContainsKey(tower))
        {
            var original = tower.DumpableProducts.OfType<LooseProductProto>().ToArray();
            s_farmlandOriginalDumpRules.Add(tower, original);
            LogDebug($"[ATD Farmland Intent] Applied soil-only dump rules to tower {tower.Id}; original=[{string.Join(",", original.Select(product => product.Id))}].");
        }
        SetFarmlandDumpRules(tower, GetFarmableDumpProducts());
    }

    private static void ReconcileFarmlandDumpRules(HashSet<MineTower>? fillTowers)
    {
        foreach (var previous in s_farmlandOriginalDumpRules.ToArray())
        {
            if (fillTowers?.Contains(previous.Key) == true)
                continue;
            if (!previous.Key.IsDestroyed)
            {
                SetFarmlandDumpRules(previous.Key, previous.Value);
                LogDebug($"[ATD Farmland Intent] Restored dump rules for tower {previous.Key.Id}; products=[{string.Join(",", previous.Key.DumpableProducts.Select(product => product.Id))}].");
            }
            s_farmlandOriginalDumpRules.Remove(previous.Key);
        }
        var current = s_farmlandFillTowers;
        if (current.Length != s_farmlandOriginalDumpRules.Count
            || current.Any(tower => !s_farmlandOriginalDumpRules.ContainsKey(tower)))
            s_farmlandFillTowers = s_farmlandOriginalDumpRules.Keys.ToArray();
    }

    private static void RestoreFarmlandDumpRules() => ReconcileFarmlandDumpRules(null);

    private static void SetFarmlandDumpRules(MineTower tower, IReadOnlyCollection<LooseProductProto> desired)
    {
        var current = tower.DumpableProducts.OfType<LooseProductProto>().ToArray();
        foreach (var product in current)
            if (!desired.Contains(product))
                tower.RemoveProductToDump(product);
        foreach (var product in desired)
            if (!current.Contains(product))
                tower.AddProductToDump(product);
    }
}
