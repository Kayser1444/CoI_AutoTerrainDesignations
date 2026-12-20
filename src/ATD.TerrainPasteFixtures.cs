#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Entities;
using Mafi.Core.Input;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity.InputControl;
using Mafi.Unity.UiToolkit.Component;
using UnityEngine;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private const string RoundtripLog = "[ATD Regression] terrain-paste-roundtrip ";

    internal static void TestTerrainRoundtrip()
    {
        try
        {
            if (s_clipboard == null || !s_terrainEdits.IsEmpty || s_farmlandSaveSuspended)
                throw new InvalidOperationException("Need an idle clipboard in a disposable test session.");
            s_clipboard.StartPasteRoundtrip();
        }
        catch (Exception ex) { s_log.Warning(RoundtripLog + "FAIL " + ex); }
    }

    private sealed partial class TerrainPastePreview
    {
        internal TerrainPatternLayout SetTestTransform()
        {
            m_layout = m_layout!.RotateClockwise().FlipHorizontal();
            m_offset = 1;
            m_choices.First(choice => choice.Type == Kind.Mining).Button.clicked();
            m_snapButton.m_btn.clicked();
            return m_layout;
        }

        internal bool HasTestTransform(TerrainPatternLayout layout) =>
            m_layout == layout && m_offset == 1 && m_override == Kind.Mining && !SnappingEnabled;

        internal bool SnappingEnabled => !m_snapButton.m_btn.IsSelected();
    }

    private sealed partial class TerrainClipboard
    {
        // Cross the real UpdateAfterCmdProc and SyncUpdate boundary. Never pump
        // either event from the test, including while the simulation is paused.
        internal void StartPasteRoundtrip()
        {
            CheckClipboard(History.Count == 0 && !m_input.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool),
                "Close tools and start with an empty clipboard.");
            var manager = s_desigManager!;
            var tiles = EmptyPasteSites(manager, 3);
            var pattern = TerrainDesignationPattern.Capture(new[] {
                new TerrainDesignationSample(0, 0, Kind.Dumping, (1, 1, 0, 0)) }, out _)!;
            var updates = Native.m_context.GameLoopEvents.SyncUpdate;
            int stage = 0;
            var paused = s_regressionPaused;
            Copy(pattern);
            var layout = m_preview.SetTestTransform();
            TerrainPasteRequest request;
            try { request = Click(0); }
            catch { Cleanup(); throw; }
            updates.AddNonSaveable(this, Advance);

            TerrainPasteRequest Click(int tile)
            {
                m_preview.CheckGhost(tiles[tile]);
                var keys = Native.m_context.ShortcutsManager;
                var saved = (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn);
                try
                {
                    keys.m_keysOn = default;
                    var primary = Shortcuts.PrimaryAction.Current.Primary;
                    keys.m_modifiersOn = primary.Modifiers;
                    keys.m_keysOn.Add(primary.Key);
                    Press(false, true);
                    Press(true, false);
                    CheckClipboard(m_pendingPaste == null, "A click starting or ending on the UI was accepted.");
                    Press(true, true);
                    return m_pendingPaste ?? throw new InvalidOperationException("Plain click did not submit.");

                    void Press(bool startOnMap, bool endOnMap)
                    {
                        keys.m_keyDown = primary.Key;
                        keys.m_keyUp = KeyCode.None;
                        HandlePasteClick(startOnMap);
                        keys.m_keyDown = KeyCode.None;
                        keys.m_keyUp = primary.Key;
                        HandlePasteClick(endOnMap);
                    }
                }
                finally { (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn) = saved; }
            }

            void RightClick()
            {
                var keys = Native.m_context.ShortcutsManager;
                var saved = (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn);
                try
                {
                    var chord = Shortcuts.SecondaryAction.Current.Primary;
                    keys.m_keysOn = default;
                    keys.m_modifiersOn = chord.Modifiers;
                    keys.m_keyDown = KeyCode.None;
                    keys.m_keyUp = chord.Key;
                    CheckClipboard(InputUpdate() && !m_active, "Right-click did not exit the next preview.");
                }
                finally { (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn) = saved; }
            }

            void Advance(GameTime time)
            {
                if (request.Changed < 0 || m_pendingPaste != null) return;
                try
                {
                    CheckClipboard(s_regressionPaused == paused && History.Count == 1 && History.Current!.Terrain == pattern,
                        "Pause state or clipboard changed.");
                    CheckClipboard(m_active && Native.m_context.TerrainDesignationsRenderer.IsActive,
                        "Paste closed the controller or designation overlay.");
                    switch (stage++)
                    {
                        case 0:
                            CheckClipboard(request.Changed == 1 && m_preview.HasTestTransform(layout)
                                && manager.GetDesignationAt(tiles[0]).Value.Prototype == s_miningProto, "Repeat lost placement state.");
                            request = Click(0);
                            return;
                        case 1:
                            CheckClipboard(request.Changed == 0 && m_preview.HasTestTransform(layout), "No-op reset paste.");
                            request = Click(1);
                            return;
                        case 2:
                            CheckClipboard(request.Changed == 1 && m_preview.HasTestTransform(layout)
                                && manager.GetDesignationAt(tiles[1]).Value.Prototype == s_miningProto, "Second click reset paste.");
                            m_preview.CheckGhost(tiles[2]);
                            RightClick();
                            m_preview.CheckCleared(tiles[2]);
                            CheckClipboard(manager.HasDesignationAt(tiles[0]) && manager.HasDesignationAt(tiles[1]),
                                "Exiting paste cleared previously placed work.");
                            PasteNewest();
                            CheckClipboard(m_preview.SnappingEnabled, "New paste inherited disabled snapping.");
                            request = Click(2);
                            m_input.DeactivateController(this);
                            PasteNewest();
                            return;
                        case 3:
                            CheckClipboard(request.Changed == 1 && m_active && manager.GetDesignationAt(tiles[2]).Value.Prototype == s_dumpingProto,
                                "Previous result affected a new session.");
                            break;
                    }
                    s_log.Info(RoundtripLog + $"OK paused={paused} plainClicks=2 overlay=active noOp=0 rightClick=exit detached=1 uiClicks=0");
                }
                catch (Exception ex) { s_log.Warning(RoundtripLog + "FAIL " + ex); }
                updates.RemoveNonSaveable(this, Advance);
                Cleanup();
            }

            void Cleanup()
            {
                if (m_active) m_input.DeactivateController(this);
                History = new ClipboardHistory();
                foreach (var tile in tiles)
                    if (manager.HasDesignationAt(tile))
                        Native.m_context.InputScheduler.ScheduleInputCmd(new RemoveDesignationsCmd(ImmutableArray.Create(tile)));
            }
        }
    }

    private static bool EmptyPasteSite(TerrainDesignationsManager manager, Tile2i p)
    {
        var terrain = manager.TerrainManager;
        var surfaces = manager.m_surfaceDesignationsManager.Value;
        return !terrain.IsOcean(p) && !manager.HasDesignationAt(p) && !s_farmlandIntent.ContainsKey(p)
            && !surfaces.GetDesignationAt(p).HasValue && surfaces.CanPlaceSurfaceTile(p)
            && !terrain.TryGetTileSurface(terrain.GetTileIndex(p), out _)
            && manager.IsDesignationAllowed(new DesignationData(p, HeightTilesI.Zero), out _);
    }

    private static Tile2i[] EmptyPasteSites(TerrainDesignationsManager manager, int count)
    {
        var terrain = manager.TerrainManager;
        var result = new List<Tile2i>();
        for (int y = terrain.MinOnLimits.Y + 40; y < terrain.MaxOnLimitsIncl.Y - 40; y += 12)
        for (int x = terrain.MinOnLimits.X + 40; x < terrain.MaxOnLimitsIncl.X - 40; x += 12)
        {
            var p = SnapToDesignationGrid(new Tile2i(x, y));
            if (!EmptyPasteSite(manager, p)) continue;
            result.Add(p);
            if (result.Count == count) return result.ToArray();
        }
        throw new InvalidOperationException("No empty test plot.");
    }

    // Simulation thread. Borrow an assigned designation read-only when available.
    internal static void TestTerrainPaste()
    {
        const string prefix = "[ATD Regression] terrain-paste ";
        if (!s_regressionPaused || !FarmlandPlacementAvailable || s_farmlandIntent.Count != 0
            || !s_terrainEdits.IsEmpty || GetPendingFarmPlacementBatchCount() != 0
            || s_desigManager is not { } manager || s_farmlandSaveSuspended)
        {
            s_log.Warning(prefix + "FAIL use a fresh, paused world with Terrain Leveling and no farmland");
            return;
        }
        var surfaces = manager.m_surfaceDesignationsManager.Value;
        Tile2i[] sites = Array.Empty<Tile2i>();
        try
        {
            sites = EmptyPasteSites(manager, 18);
            var surface = s_protosDb!.All<TerrainTileSurfaceProto>().First(p => p.CanBePlacedByPlayer && !p.CostPerTile.IsEmpty);
            var placing = s_protosDb.All<SurfaceDesignationProto>().First(p => p.IsPlacing);
            var origin = sites[0];
            int h = GetSurfaceHeight(manager.TerrainManager, origin) + 2;
            TerrainPlannedCell Cell(Tile2i tile, Kind type, int height, TerrainCellStatus status = TerrainCellStatus.Replace) =>
                new((tile.X, tile.Y), new TerrainDesignationSample(tile.X, tile.Y, type, (height, height, height, height)), status);
            TerrainPasteRequest Queue(params TerrainPlannedCell[] cells)
            {
                var request = new TerrainPasteRequest(CurrentWorldGeneration, new TerrainCopyPlan(h, cells));
                s_terrainEdits.Enqueue(new TerrainEdit(request));
                return request;
            }
            void Pave(Tile2i tile) => CheckClipboard(surfaces.AddOrReplaceDesignation(placing,
                new SurfaceDesignationData(tile, 0xfffe, surface.SlimId)) && surfaces.GetDesignationAt(tile).HasValue, "Paving setup.");
            void Level(Tile2i tile) => CheckClipboard(manager.AddOrReplaceDesignation(s_levelingProto!,
                BuildFlatLevelDesignationData(tile, h)), "Leveling setup.");

            var paved = sites[13];
            var blocked = sites[14];
            var gap = sites[15];
            var rim = sites[16];
            Pave(paved);
            Pave(blocked);
            Level(gap);
            var untouched = manager.GetDesignationAt(gap).Value;
            Level(sites[17]);
            var job = manager.Designations.FirstOrDefault(d => d.NumberOfJobsAssigned > 0 && NativeSample(d) != null)
                ?? manager.GetDesignationAt(sites[17]).Value;
            var same = NativeSample(job)!.Value;
            int reservations = job.NumberOfJobsAssigned;
            var mixed = Queue(new TerrainPlannedCell(same.Origin, same, TerrainCellStatus.Identical),
                Cell(paved, Kind.Mining, h), Cell(blocked, Kind.Dumping, h, TerrainCellStatus.Blocked));
            s_farmlandSaveSuspended = true;
            ApplyQueuedTerrainEdits();
            CheckClipboard(mixed.Changed < 0 && surfaces.GetDesignationAt(paved).HasValue, "Paste ran during save.");
            ResumeFarmlandIntentAfterSave();
            ApplyQueuedTerrainEdits();
            CheckClipboard(mixed.Changed == 1 && manager.GetDesignationAt(paved).Value.Prototype == s_miningProto
                && !surfaces.GetDesignationAt(paved).HasValue && surfaces.GetDesignationAt(blocked).HasValue
                && manager.GetDesignationAt(gap).Value == untouched && manager.GetDesignationAt(job.OriginTileCoord).Value == job
                && job.NumberOfJobsAssigned == reservations, "Partial paste disturbed skipped work.");

            var required = sites.Take(12).ToDictionary(p => p, _ => h);
            PlacementIntentBatch Pending(Dictionary<Tile2i, int> cells) =>
                new(ImmutableArray<EntityConfigData>.Empty, false, cells.Keys.ToArray()) { RequiredFarmland = cells };
            var dependent = Pending(required);
            var unrelated = Pending(new Dictionary<Tile2i, int> { [sites[12]] = h });
            Pave(origin);
            var farms = Queue(sites.Take(13).Select(p => Cell(p, Kind.Farmland, h)).ToArray());
            ApplyQueuedTerrainEdits();
            CheckClipboard(farms.Changed == 13 && s_farmlandSnapshot.Count == 13 && !surfaces.GetDesignationAt(origin).HasValue
                && TryMaterializeFarmlandWork(new FarmlandIntent(origin, h), FarmlandWork.Prepare), "Farmland paste setup.");
            s_pendingFarmlandPlacements.Add(dependent);
            s_pendingFarmlandPlacements.Add(unrelated);
            CheckClipboard(manager.AddOrReplaceDesignation(s_dumpingProto!, BuildFlatLevelDesignationData(rim, h)), "Rim setup.");
            s_farmlandRim[rim] = h;
            var preparation = manager.GetDesignationAt(origin).Value;
            var revision = CurrentTerrainDesignationRevision;
            var stale = new TerrainPasteRequest(CurrentWorldGeneration - 1,
                new TerrainCopyPlan(h, new[] { Cell(origin, Kind.Mining, h) }));
            s_terrainEdits.Enqueue(new TerrainEdit(stale));
            var noop = Queue(Cell(origin, Kind.Farmland, h), Cell(blocked, Kind.Farmland, h, TerrainCellStatus.Blocked));
            var rejected = Queue(Cell(origin, Kind.Farmland, s_minFarmlandTarget - 1));
            ApplyQueuedTerrainEdits();
            CheckClipboard(stale.Changed == 0 && noop.Changed == 0 && rejected.Changed == 0 && CurrentTerrainDesignationRevision == revision
                && manager.GetDesignationAt(origin).Value == preparation && IsAgriculturalWork(preparation)
                && s_pendingFarmlandPlacements.Count == 2, "Unchanged farm or stale world disturbed preparation.");
            var replacement = Queue(Cell(origin, Kind.Leveling, h - 1));
            ApplyQueuedTerrainEdits();
            var ordinary = manager.GetDesignationAt(origin).Value;
            CheckClipboard(replacement.Changed == 1 && preparation != ordinary && ordinary.Data.Equals(preparation.Data)
                && !IsAgriculturalWork(ordinary) && CurrentTerrainDesignationRevision > revision && !s_farmlandWork.ContainsKey(origin)
                && !s_farmlandSnapshot.ContainsKey(origin) && sites.Skip(1).Take(12).All(p => s_farmlandSnapshot[p] == h)
                && s_pendingFarmlandPlacements.Single() == unrelated && FarmlandRimMatches(rim, h), "Lost replacement or another plot.");

            QueueFarmlandIntent(origin.X, origin.Y, origin.X, origin.Y, h);
            var afterPaint = Queue(Cell(origin, Kind.Farmland, h));
            ApplyQueuedTerrainEdits();
            CheckClipboard(afterPaint.Changed == 0 && !manager.HasDesignationAt(origin), "Paste passed queued paint.");
            s_pendingFarmlandPlacements.Add(dependent);
            var retarget = Queue(Cell(origin, Kind.Farmland, h + 1));
            ApplyQueuedTerrainEdits();
            CheckClipboard(retarget.Changed == 1 && s_farmlandSnapshot[origin] == h + 1
                && s_pendingFarmlandPlacements.Single() == unrelated, "Height change cancelled the wrong farm.");
            // Borrow this fixture's twelve-cell dependency and unrelated farm.
            required[origin] = h + 1;
            s_pendingFarmlandPlacements.Add(dependent);
            CheckClipboard(TryMaterializeFarmlandWork(new FarmlandIntent(origin, h + 1), FarmlandWork.Prepare),
                "Could not seed farm preparation for Cut.");
            var staleFarm = blocked;
            Queue(Cell(staleFarm, Kind.Farmland, h));
            ApplyQueuedTerrainEdits();
            var cut = TerrainCut.Capture(new[] { origin, staleFarm, gap, paved, sites[17] }.Select(p =>
                TerrainSelection.ReadSource(p, s_farmlandIntent, ReadOrdinaryDesignation)!.Value))!;
            var guard = new TerrainCutRequest(CurrentWorldGeneration, cut);
            RemoveOwnedFarmlandWork(origin, h + 1);
            CheckClipboard(TryMaterializeFarmlandWork(new FarmlandIntent(origin, h + 1), FarmlandWork.Fill),
                "Could not advance preparation to filling.");
            Level(paved);
            CheckClipboard(manager.AddOrReplaceDesignation(s_levelingProto!, BuildFlatLevelDesignationData(gap, h + 1)),
                "Could not retarget ordinary work.");
            var newType = manager.GetDesignationAt(paved).Value;
            var newHeight = manager.GetDesignationAt(gap).Value;
            QueueFarmlandIntent(staleFarm.X, staleFarm.Y, staleFarm.X, staleFarm.Y, h + 1);
            s_terrainEdits.Enqueue(new TerrainEdit(guard));
            ApplyQueuedTerrainEdits();
            CheckClipboard(guard.Complete && !s_farmlandSnapshot.ContainsKey(origin) && !manager.HasDesignationAt(origin)
                && !manager.HasDesignationAt(sites[17]) && s_farmlandSnapshot[staleFarm] == h + 1
                && manager.GetDesignationAt(paved).Value == newType && manager.GetDesignationAt(gap).Value == newHeight
                && s_pendingFarmlandPlacements.Single() == unrelated && FarmlandRimMatches(rim, h)
                && sites.Skip(1).Take(11).All(p => s_farmlandSnapshot[p] == h), "Cut lost the wrong farm or replacement.");
            s_log.Info(prefix + $"OK reservations={reservations} partial=1 unchanged=0 farms=13 retained=11 unrelated=1 rim=1 save=OK cutGuards=OK");
        }
        catch (Exception ex) { s_log.Warning(prefix + "FAIL " + ex); }
        finally
        {
            ResumeFarmlandIntentAfterSave();
            s_pendingFarmlandPlacements.Clear();
            foreach (var p in sites)
            {
                s_farmlandWork.Remove(p);
                s_farmlandIntent.Remove(p);
                s_farmlandRim.Remove(p);
                manager.RemoveDesignation(p);
                surfaces.RemoveDesignation(p);
            }
            FinishFarmlandIntentEdits();
        }
    }
}
#endif
