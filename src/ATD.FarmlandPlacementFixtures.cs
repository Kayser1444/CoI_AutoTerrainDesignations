#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using CoI.AutoHelpers.Persistence;
using Mafi;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Farms;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static.Commands;
using Mafi.Core.Input;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Serialization;
using Mafi.Unity.InputControl;
using UnityEngine;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed class FarmlandFixtureStore : IModStateJsonStore
    {
        private string m_json = "";
        public string StorageKind => "fixture";
        public string StateKey => FarmlandIntentConfigKey;
        public string LoadJson(string defaultJson = "") => m_json;
        public ModStateJsonSaveResult SaveJson(string json)
        {
            m_json = json;
            return ModStateJsonSaveResult.Success(StorageKind, StateKey);
        }
    }

    // Run on the simulation thread. Only use unoccupied sites in an empty, paused fixture.
    internal static void TestFarmlandPlacement()
    {
        const string prefix = "[ATD Regression] farmland-placement ";
        if (!s_regressionPaused || !FarmlandPlacementAvailable || s_farmlandIntent.Count != 0
            || !s_terrainEdits.IsEmpty || GetPendingFarmPlacementBatchCount() != 0
            || s_desigManager is not { } manager || s_farmlandSaveSuspended)
        {
            s_log.Warning(prefix + "FAIL use a fresh, paused world with Terrain Leveling and no farmland");
            return;
        }

        var terrain = manager.TerrainManager;
        var farm = s_protosDb!.All<FarmProto>().First(p => p.IsUnlockedAndAvailable);
        var sites = new List<EntityConfigData>();
        var cells = new HashSet<Tile2i>();
        var surfaces = manager.m_surfaceDesignationsManager.Value;
        var marked = new HashSet<Tile2i>(surfaces.PlacingDesignations.Concat(surfaces.ClearingDesignations)
            .Select(d => d.OriginTileCoord));
        var failures = new List<string>();
        Tile2i? testOrigin = null;
        try
        {
            for (int y = terrain.MinOnLimits.Y + 80; y < terrain.MaxOnLimitsIncl.Y - 80 && sites.Count < 2; y += 80)
            for (int x = terrain.MinOnLimits.X + 80; x < terrain.MaxOnLimitsIncl.X - 80 && sites.Count < 2; x += 80)
            {
                var p = SnapToDesignationGrid(new Tile2i(x, y));
                if (terrain.IsOcean(p)) continue;
                var transform = new TileTransform(new Tile3i(p.X, p.Y, GetSurfaceHeight(terrain, p) + 2), new Rotation90(0), false);
                var footprint = new Dictionary<Tile2i, int>();
                if (!TryAddFarmFootprint(farm, transform, footprint) || FarmFootprintIsOccupied(footprint)
                    || footprint.Keys.Any(t => cells.Contains(t) || terrain.IsOcean(t) || manager.HasDesignationAt(t)
                        || marked.Contains(t))) continue;
                sites.Add(new EntityConfigData(farm, s_configSerializationContext!) { Transform = transform });
                cells.UnionWith(footprint.Keys);
            }
            if (sites.Count != 2 || cells.Count <= 256) throw new InvalidOperationException("Need two full farm sites.");
            var origin = cells.First(t => surfaces.CanPlaceSurfaceTile(t)
                && !terrain.TryGetTileSurface(terrain.GetTileIndex(t), out _));
            testOrigin = origin;
            int height = GetSurfaceHeight(terrain, origin);
            void Paint(int? target)
            {
                QueueFarmlandIntent(origin.X, origin.Y, origin.X, origin.Y, target);
                ApplyQueuedTerrainEdits();
            }
            var forestry = s_protosDb.All<TerrainDesignationProto>().First(p => p.Id.Value == "ForestryDesignator");
            TestRemovalFilters(manager, origin, height, forestry, failures);
            foreach (var proto in new[] { s_miningProto!, s_dumpingProto!, s_levelingProto!, forestry })
            {
                if (!manager.AddOrReplaceDesignation(proto, BuildFlatLevelDesignationData(origin, height)))
                    throw new InvalidOperationException("Cannot create vanilla work.");
                Paint(height);
                if (!s_farmlandIntent.ContainsKey(origin) || manager.HasDesignationAt(origin))
                    failures.Add($"paint left {proto.Id}");
            }
            manager.RemoveDesignation(origin);
            var surface = s_protosDb.All<TerrainTileSurfaceProto>().First(p => p.CanBePlacedByPlayer && !p.CostPerTile.IsEmpty);
            if (!surfaces.AddOrReplaceDesignation(s_protosDb.All<SurfaceDesignationProto>().First(p => p.IsPlacing),
                new SurfaceDesignationData(origin, 0xfffe, surface.SlimId)) || !surfaces.GetDesignationAt(origin).HasValue)
                throw new InvalidOperationException("Cannot create surface work.");
            Paint(height);
            if (surfaces.GetDesignationAt(origin).HasValue) failures.Add("paint left surface work");
            surfaces.RemoveDesignation(origin);
            if (!TryMaterializeFarmlandWork(new FarmlandIntent(origin, height), FarmlandWork.Level))
                throw new InvalidOperationException("Cannot create owned leveling.");
            var owned = manager.GetDesignationAt(origin).Value;
            if (new RemovalFilter(RemovalType.Leveling, false).Allows(manager, origin, owned, true)
                || !new RemovalFilter(RemovalType.Farmland, false).Allows(manager, origin, owned, true))
                failures.Add("temporary leveling did not follow farmland");
            Paint(height);
            if (manager.GetDesignationAt(origin).ValueOrNull != owned) failures.Add("repaint interrupted active work");
            Paint(null);
            if (!manager.AddOrReplaceDesignation(s_miningProto!, BuildFlatLevelDesignationData(origin, height)))
                throw new InvalidOperationException("Cannot create mining under farm.");
            foreach (var item in sites)
            {
                var cmd = new BatchCreateStaticEntitiesCmd(ImmutableArray.Create(item));
                if (!TryDescribeFarmPlacementBatch(cmd.ConfigData, out var footprint) || !CanApplyFarmFootprint(footprint))
                    failures.Add("farm preview rejected");
                if (footprint.ContainsKey(origin) && !manager.HasDesignationAt(origin)) failures.Add("preview removed mining");
                s_farmlandPlacementProcessor!.Invoke(cmd);
                if (!cmd.ResultSet || cmd.HasError)
                    failures.Add($"farm at {item.Transform} rejected");
            }
            if (manager.HasDesignationAt(origin)) failures.Add("confirmed farm left mining");
            if (s_pendingFarmlandPlacements.Count != 2 || !cells.SetEquals(s_farmlandIntent.Keys))
                failures.Add($"queued={s_pendingFarmlandPlacements.Count}/2 cells={s_farmlandIntent.Count}/{cells.Count}");
            var readyOnly = new RemovalFilter(RemovalType.Farmland, true);
            s_readyFarmlandSnapshot[origin] = s_farmlandIntent[origin];
            if (readyOnly.Allows(manager, origin, null, true)) failures.Add("ready preview included queued farm");
            var clear = new RemoveDesignationsCmd(ImmutableArray.Create(origin));
            s_removalGuards.Add(clear, readyOnly);
            ((IAction<RemoveDesignationsCmd>)manager).Invoke(clear);
            if (!clear.ResultSet || !s_farmlandIntent.ContainsKey(origin) || s_pendingFarmlandPlacements.Count != 2)
                failures.Add("completed removal cancelled queued farm");
            PublishFarmlandIntent();
            if (!TryDescribeFarmPlacementBatch(ImmutableArray.Create(sites[0], sites[1]), out var combined)
                || !cells.SetEquals(combined.Keys)) failures.Add("two-farm batch rejected");
            int largePlot = TestLargeFarmlandPaint(manager, marked);
            var expected = new Dictionary<Tile2i, int>(s_farmlandIntent);
            // Farm commands and painted cells live in separate save records.
            var pending = new StringBuilder("{\"version\":1");
            AppendPendingFarmPlacementBatchesJson(pending);
            var root = (Mafi.Collections.Dict<string, object>)new JsonParser().Parse(
                new StringReader(pending.Append('}').ToString()));
            var cache = new FarmlandFixtureStore();
            SaveFarmlandIntent(cache);
            ResumeFarmlandIntentAfterSave();
            s_farmlandIntent.Clear();
            RestorePendingFarmPlacementBatchesFromJsonEntries((object[])root["pendingFarmPlacementBatches"]);
            LoadFarmlandIntent(cache, s_farmlandOccupancy!);
            if (s_pendingFarmlandPlacements.Count != 2 || !cells.SetEquals(
                s_pendingFarmlandPlacements.SelectMany(batch => batch.RequiredFarmland!.Keys)))
                failures.Add("lost queued farms on reload");
            if (expected.Count != s_farmlandIntent.Count || expected.Any(cell =>
                !s_farmlandIntent.TryGetValue(cell.Key, out int h) || h != cell.Value)) failures.Add("lost cells on reload");
            if (s_farmlandIntent.TryGetValue(origin, out int target))
            {
                Paint(target);
                if (s_pendingFarmlandPlacements.Count != 2) failures.Add("same-height paint cancelled a farm");
                Paint(target + 1);
                if (s_pendingFarmlandPlacements.Count != 1) failures.Add("height edit should cancel one farm");
            }
            s_pendingFarmlandPlacements.Clear();
            s_farmlandIntent.Clear();
            FinishFarmlandIntentEdits();
            int gridCells = TestFarmlandDragGrid(manager, farm, marked);
            if (failures.Count != 0) throw new InvalidOperationException(string.Join(", ", failures));
            s_log.Info(prefix + $"OK farms=2 cells={cells.Count} extraCells={largePlot} gridFarms=4 gridCells={gridCells} removalFilters=OK");
        }
        catch (Exception ex) { s_log.Warning(prefix + "FAIL " + ex); }
        finally
        {
            if (testOrigin is Tile2i origin)
            {
                manager.RemoveDesignation(origin);
                surfaces.RemoveDesignation(origin);
                s_farmlandWork.Remove(origin);
            }
            ResumeFarmlandIntentAfterSave();
            s_pendingFarmlandPlacements.Clear();
            s_farmlandIntent.Clear();
            FinishFarmlandIntentEdits();
        }
    }

    private static void TestRemovalFilters(TerrainDesignationsManager manager, Tile2i origin, int height,
        TerrainDesignationProto forestry, List<string> failures)
    {
        var tools = new[] { RemovalType.Mining, RemovalType.Dumping, RemovalType.Leveling,
            RemovalType.Forestry, RemovalType.Farmland };
        foreach (var tool in tools)
        {
            if (CaptureRemovalFilter(KeyCode.Mouse0, KbModifiers.LeftCtrl, tool) != null
                || CaptureRemovalFilter(KeyCode.Mouse1, KbModifiers.None, tool) != null)
                failures.Add($"unexpected filter on vanilla clear for {tool}");
        }
        bool sawComplete = false, sawPending = false;
        foreach (var proto in new[] { s_miningProto!, s_dumpingProto!, s_levelingProto!, forestry })
        foreach (int target in new[] { height - 4, height + 4 })
        {
            if (!manager.AddOrReplaceDesignation(proto, BuildFlatLevelDesignationData(origin, target)))
                throw new InvalidOperationException($"Cannot create {proto.Id} for removal test.");
            var live = manager.GetDesignationAt(origin).Value;
            bool done = live.IsFulfilled && !live.IsForestry;
            sawComplete |= done;
            sawPending |= !live.IsForestry && !done;
            foreach (var tool in tools)
            {
                bool same = tool == RemovalTool(proto);
                foreach (var keys in new[] { KbModifiers.RightCtrl, KbModifiers.LeftShift, KbModifiers.LeftCtrl | KbModifiers.RightShift })
                {
                    var filter = CaptureRemovalFilter(KeyCode.Mouse1, keys, tool)!;
                    bool expected = keys == KbModifiers.RightCtrl ? same : keys == KbModifiers.LeftShift ? done : same && done;
                    if (filter.Allows(manager, origin, live, true) != expected
                        || filter.Allows(manager, origin, live, false) != expected)
                        failures.Add($"filter {tool} {keys} on {proto.Id} done={done}");
                }
            }
            manager.RemoveDesignation(origin);
        }
        if (!sawComplete || !sawPending) failures.Add("missing completed or pending terrain coverage");
    }

    // Vanilla Shift-drag submits one batch at a common height with layout-sized steps.
    private static int TestFarmlandDragGrid(TerrainDesignationsManager manager, FarmProto farm, HashSet<Tile2i> marked)
    {
        var terrain = manager.TerrainManager;
        var size = farm.Layout.LayoutSize.Xy;
        for (int y = terrain.MinOnLimits.Y + 80; y < terrain.MaxOnLimitsIncl.Y - 2 * size.Y; y += 80)
        for (int x = terrain.MinOnLimits.X + 80; x < terrain.MaxOnLimitsIncl.X - 2 * size.X; x += 80)
        {
            var start = SnapToDesignationGrid(new Tile2i(x, y));
            if (terrain.IsOcean(start)) continue;
            int height = GetSurfaceHeight(terrain, start) + 2;
            EntityConfigData At(int dx, int dy) => new EntityConfigData(farm, s_configSerializationContext!)
            {
                Transform = new TileTransform(new Tile3i(start.X + dx, start.Y + dy, height), new Rotation90(0), false),
            };
            var items = ImmutableArray.Create(At(0, 0), At(0, size.Y), At(size.X, 0), At(size.X, size.Y));
            if (!TryDescribeFarmPlacementBatch(items, out var footprint) || FarmFootprintIsOccupied(footprint)
                || footprint.Keys.Any(t => terrain.IsOcean(t) || manager.HasDesignationAt(t) || marked.Contains(t))) continue;
            var cmd = new BatchCreateStaticEntitiesCmd(items, applyConfiguration: true);
            s_farmlandPlacementProcessor!.Invoke(cmd);
            if (!cmd.ResultSet || cmd.HasError || s_pendingFarmlandPlacements.Count != 1
                || s_pendingFarmlandPlacements[0].Items.Length != 4 || s_farmlandIntent.Count != footprint.Count
                || footprint.Any(cell => !s_farmlandIntent.TryGetValue(cell.Key, out int h) || h != height))
                throw new InvalidOperationException("Drag placement did not queue the entire 2x2 farm grid.");
            return footprint.Count;
        }
        throw new InvalidOperationException("Need an empty site for a 2x2 farm grid.");
    }

    private static int TestLargeFarmlandPaint(TerrainDesignationsManager manager, HashSet<Tile2i> marked)
    {
        var terrain = manager.TerrainManager;
        int before = s_farmlandIntent.Count;
        var elapsed = new Stopwatch();
        int plots = 0;
        for (int y = terrain.MinOnLimits.Y + 4; y < terrain.MaxOnLimitsIncl.Y - 128; y += 128)
        for (int x = terrain.MinOnLimits.X + 4; x < terrain.MaxOnLimitsIncl.X - 128; x += 128)
        {
            var start = SnapToDesignationGrid(new Tile2i(x, y));
            var end = GetFarmlandPaintEnd(start, start.AddXy(500));
            if (end != start.AddXy(124) || GetFarmlandPaintEnd(start.AddXy(127), start.AddXy(-500)) != start)
                throw new InvalidOperationException("Unexpected brush bounds.");
            if (FarmlandRectangle(start, end).Any(t => manager.HasDesignationAt(t)
                || marked.Contains(t) || s_farmlandIntent.ContainsKey(t)
                || !manager.IsDesignationAllowed(BuildFlatLevelDesignationData(t, 2), out _))) continue;
            elapsed.Start();
            QueueFarmlandIntent(start.X, start.Y, end.X, end.Y, 2);
            ApplyQueuedTerrainEdits();
            elapsed.Stop();
            plots++;
            if (s_farmlandIntent.Count != before + plots * 1024)
                throw new InvalidOperationException("Large paint lost cells.");
            if (plots == 4)
            {
                s_log.Info($"[ATD Regression] Painted four plots in {elapsed.ElapsedMilliseconds} ms.");
                return s_farmlandIntent.Count - before;
            }
        }
        throw new InvalidOperationException("Need four unmarked plots.");
    }
}
#endif
