#if ATD_REPLAY_LAB
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Mining;
using Mafi;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.OreSorting;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.Terrain;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    internal static MiningPolicy RegressionPolicy(int depth, int level, float dump, float mine,
        int strength, int? minElevation, int vehicleWidth)
        => new MiningPolicy(level, 1, depth, minElevation,
            CorridorClearanceForMode(AccessVehicleClearanceMode.Auto, vehicleWidth),
            DefaultMinOreHeightByLevel()[level], DefaultMinOrePurityByLevel()[level],
            DefaultMinBottomOreDensityByLevel()[level], DefaultMinComponentSizeByLevel()[level],
            strength > 0, Math.Max(1, strength), true, true, true, 2, 2, dump, mine);

    // Commands may be scheduled on the simulation thread. Collect live facts only
    // on the main thread, while paused, and give the worker no world references.
    private sealed class RegressionJob
    {
        internal readonly string Action, Id;
        internal readonly int X, Y, World;
        internal RegressionJob(string action, string id, int x, int y, int world)
        { Action = action; Id = id; X = x; Y = y; World = world; }
    }
    private static bool s_regressionPaused;
    private static RegressionJob? s_regressionJob;
    private static bool s_regressionBusy;

    internal static string QueueRegression(string action, string id, int x, int y)
    {
        if (id.Length is < 1 or > 48 || id.Any(c => !char.IsLetterOrDigit(c) && c != '-')
            || action is not ("survey" or "capture" or "run" or "dump" or "sorter" or "fleet"))
            return "Invalid ATD regression request.";
        var job = new RegressionJob(action, id, x, y, CurrentWorldGeneration);
        return Interlocked.CompareExchange(ref s_regressionJob, job, null) == null
            ? "Queued." : "ATD regression busy.";
    }

    internal static void TickRegression(bool paused)
    {
        s_regressionPaused = paused;
        var job = Volatile.Read(ref s_regressionJob);
        if (job == null) return;
        if (!IsWorldGenerationActive(job.World))
        {
            s_regressionBusy = false;
            Interlocked.Exchange(ref s_regressionJob, null);
            return;
        }
        if (s_regressionBusy) return;
        if (!paused || s_coroutineHost == null || s_accesswayManager?.TryReadActive(out _, out _) == true)
        {
            s_log.Warning($"[ATD Regression] {job.Id} FAIL pause the world and finish active searches");
            Interlocked.Exchange(ref s_regressionJob, null);
            return;
        }
        s_regressionBusy = true;
        s_coroutineHost.StartCoroutine(RunRegression(job));
    }

    private static IEnumerator RunRegression(RegressionJob job)
    {
        var routine = CollectRegression(job);
        try
        {
            while (true)
            {
                try
                {
                    if (!IsWorldGenerationActive(job.World) || !s_regressionPaused)
                        throw new InvalidOperationException("World changed or resumed.");
                    if (!routine.MoveNext()) break;
                }
                catch (Exception ex)
                {
                    s_log.Warning($"[ATD Regression] {job.Id} FAIL {ex}");
                    yield break;
                }
                yield return routine.Current;
            }
        }
        finally
        {
            (routine as IDisposable)?.Dispose();
            if (Interlocked.CompareExchange(ref s_regressionJob, null, job) == job)
                s_regressionBusy = false;
        }
    }

    private static IEnumerator CollectRegression(RegressionJob job)
    {
        string root = Path.GetDirectoryName(AccessSearchReplayRecorder.ResolveAssemblyPath(
            typeof(AutoDepthDesignation).Assembly))!;
        string directory = Path.Combine(root, "artifacts", "regression");
        Directory.CreateDirectory(directory);
        var terrain = s_desigManager!.TerrainManager;
        int sx = terrain.TerrainSize.X, sy = terrain.TerrainSize.Y;
        var timer = Stopwatch.StartNew();
        void Done(string details) => s_log.Info($"[ATD Regression] {job.Id} OK {details}");
        if (job.Action == "fleet")
        {
            var tower = s_entitiesManager!.GetAllEntitiesOfType<MineTower>().Single(t => t.Id.ToString() == job.Id);
            var report = new System.Text.StringBuilder($"tower={tower.Id}");
            foreach (var excavator in tower.AllAssignedExcavators)
            {
                var unreachable = s_activeDumpingUnreachables?.GetUnreachableDesignationsFor(excavator);
                report.AppendLine().Append($"Excavator {excavator.Id} at {excavator.GroundPositionTile2i} ")
                    .Append($"state={excavator.State} job={excavator.HasTrueJob} fuelLimited={excavator.CannotWorkDueToLowFuel} cargo={excavator.Cargo}");
                foreach (var d in tower.ManagedDesignations.Where(d => d.IsMiningNotFulfilled).Take(20))
                    report.AppendLine().Append($"  {d.OriginTileCoord} {d.Prototype.Id} ready={d.IsReadyToBeMined(excavator.Prototype)} ")
                        .Append($"assignable={d.CanBeAssigned(false)} unreachable={unreachable?.Contains(d).ToString() ?? "unknown"}");
            }
            Done(report.ToString());
            yield break;
        }
        if (job.Action == "survey")
        {
            var rows = new List<string> { "x,y,surface,product,thickness,depth" };
            for (int y = 8; y < sy; y += 16)
            for (int x = 8; x < sx; x += 16)
            {
                var cell = new Tile2i(x, y);
                if (terrain.IsOcean(cell)) continue;
                var column = CapturePlanningTerrainColumn(terrain, cell);
                for (int i = 0; i < column.LayerCount; i++)
                {
                    var layer = column.LayerAt(i);
                    if (layer.IsBedrock) continue;
                    if (layer.ProductId.Length == 0 || layer.ProductId is "Product_Rock" or "Product_Dirt") continue;
                    rows.Add(FormattableString.Invariant(
                        $"{x},{y},{column.SurfaceHeight:F2},{layer.ProductId},{layer.Thickness:F2},{layer.ResourceDepth:F2}"));
                }
                if (timer.ElapsedMilliseconds >= 10) { yield return null; timer.Restart(); }
            }
            File.WriteAllLines(Path.Combine(directory, job.Id + ".csv"), rows);
            Done($"survey={rows.Count-1} terrain={sx}x{sy} towers={s_entitiesManager!.GetAllEntitiesOfType<MineTower>().Count()} sorters={s_entitiesManager.GetAllEntitiesOfType<OreSortingPlant>().Count()}");
            yield break;
        }
        if (job.Action is "dump" or "sorter")
        {
            Done(job.Action == "dump" ? CheckDumpingDemand() : CheckSorterRoutes());
            yield break;
        }
        string? recipe = job.Action == "run" ? File.ReadLines(Path.Combine(root, "tools",
            "AccessV2FixtureRunner", "terrain.csv")).Single(line => line.StartsWith(job.Id + ",", StringComparison.Ordinal)) : null;
        string[]? fields = recipe?.Split(',');
        int cx = fields == null ? job.X : int.Parse(fields[2]);
        int cy = fields == null ? job.Y : int.Parse(fields[3]);
        int r = TerrainRegression.Radius;
        if (cx < r || cy < r || cx >= sx - r || cy >= sy - r || (cx & 3) != 0 || (cy & 3) != 0
            || !TryGetTierExcavatorPathFindingParams("T1", out var small)
            || !TryGetTierExcavatorPathFindingParams("T3", out var large))
            throw new InvalidDataException("Invalid capture center or missing excavator tier.");
        RefreshPathabilityAndInvalidateReachability();
        var provider = s_vehiclePathFindingManager!.PathabilityProvider;
        var facts = new TerrainRegression(cx, cy, new Tile2i(sx, sy),
            s_protosDb!.All<TerrainMaterialProto>().Min(GetDumpMaterialSlope),
            s_protosDb.All<TerrainMaterialProto>().Min(GetCutMaterialSlope));
        foreach (var entity in s_entitiesManager!.GetAllEntitiesOfType<IStaticEntity>())
        {
            var occupied = entity.OccupiedTiles;
            for (int i = 0; i < occupied.Length; i++)
            {
                var t = entity.CenterTile.Xy + occupied[i].RelCoord;
                if (Math.Abs(t.X - cx) <= r && Math.Abs(t.Y - cy) <= r) facts.Buildings.Add(t);
            }
        }
        foreach (var t in facts.Tiles())
        {
            facts.Columns.Add(t, CapturePlanningTerrainColumn(terrain, t));
            if (provider.IsPathable(t, small.PathabilityQueryMask)) facts.Small.Add(t);
            if (provider.IsPathable(t, large.PathabilityQueryMask)) facts.Large.Add(t);
            if (timer.ElapsedMilliseconds >= 10) { yield return null; timer.Restart(); }
        }
        string path = Path.Combine(directory, job.Id + ".terrain.gz");
        var task = Task.Run(() => recipe == null ? facts.Save(path) : facts.Evaluate(recipe));
        while (!task.IsCompleted) yield return null;
        Done(task.GetAwaiter().GetResult());
    }

    private static string CheckDumpingDemand()
    {
        var tower = s_entitiesManager!.GetAllEntitiesOfType<MineTower>().First(t => t.IsEnabled
            && !IsTowerInFarmingFillWindow(t) && t.DumpableProducts.OfType<LooseProductProto>()
                .Any(p => HasEligibleActiveDumpingOrigin(t, p)));
        int original = GetTowerDumpingPriority(tower);
        try
        {
            foreach (int priority in new[] { 1, 15, DumpingPriorityPassive })
            {
                SetTowerDumpingPriority(tower, priority);
                SyncActiveDumpingDemand();
                var demands = s_activeDumpingDemands.Where(p => p.Key.TowerId == tower.Id).ToArray();
                if (priority == DumpingPriorityPassive ? demands.Length != 0
                    : demands.Length == 0 || demands.Any(p => p.Value.RegisteredBuffer == null
                        || p.Value.PriorityProvider.InternalPriority != priority - 1))
                    throw new InvalidOperationException($"Incorrect registered demand at priority {priority}.");
            }
            return $"tower={tower.Id} demand=1,15,passive";
        }
        finally { SetTowerDumpingPriority(tower, original); SyncActiveDumpingDemand(); }
    }

    private static string CheckSorterRoutes()
    {
        foreach (var sorter in s_entitiesManager!.GetAllEntitiesOfType<OreSortingPlant>())
        foreach (var tower in s_entitiesManager.GetAllEntitiesOfType<MineTower>())
        {
            var products = sorter.AllowedProducts.Where(p => p.DumpableProduct.HasValue
                && tower.CanAcceptDumpOf(p)).Take(2).ToArray();
            if (products.Length != 2 || TryGetOreSorterExportState(sorter.Id, out var state)
                && state.Routes.Any(r => r.DestinationId == tower.Id)) continue;
            bool Assigned(int index) => new OreSortingPlantOutputAssigneeAdapter(sorter, products[index])
                .AssignedInputs.Any(destination => destination.Id == tower.Id);
            try
            {
                if (!AddOreSorterExportRoute(sorter, tower.Id, products[0])
                    || AddOreSorterExportRoute(sorter, tower.Id, products[0]) || !Assigned(0) || Assigned(1))
                    throw new InvalidOperationException("Product routing or duplicate prevention failed.");
                RemoveOreSorterExportRoute(sorter, tower.Id, products[0]);
                if (Assigned(0) || !AddOreSorterExportRoute(sorter, tower.Id, null) || !Assigned(0) || !Assigned(1))
                    throw new InvalidOperationException("Generic routing failed.");
                RemoveOreSorterExportRoute(sorter, tower.Id, null);
                if (Assigned(0) || Assigned(1)) throw new InvalidOperationException("Route survived removal.");
                return $"sorter={sorter.Id} tower={tower.Id} products={products[0].Id},{products[1].Id}";
            }
            finally { RemoveOreSorterExportRoutesToDestination(sorter, tower.Id); }
        }
        throw new InvalidOperationException("Need a sorter and tower accepting two dumpable outputs.");
    }
}
#endif
