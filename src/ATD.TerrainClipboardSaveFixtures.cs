#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Linq;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Collections;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Farms;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static;
using Mafi.Core.SaveGame;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Terrain.Surfaces;
using Mafi.Unity.Ui.Controllers.LayoutEntityPlacing;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private const string SaveLabLog = "[ATD Regression] terrain-save ";

    internal static void TestTerrainSave(string step)
    {
        try
        {
            if (s_selectionLabResolver is not { } resolver || !s_regressionPaused || s_clipboard == null)
                throw new InvalidOperationException("Pause the clipboard lab world first.");
            var saves = resolver.Resolve<SaveManager>();
            CheckClipboard(!saves.IsSavePending && saves.GameName.StartsWith("ATD-Clipboard-Lab-", StringComparison.Ordinal),
                "Use a separate ATD-Clipboard-Lab- save and wait for any active save.");
            if (step == "auto")
            {
                s_clipboard.CheckSaveState(true);
                saves.triggerAutoSave();
                return;
            }
            var clipboard = IdleClipboardLab();
            if (step == "prepare") clipboard.PrepareSave();
            else if (step == "verify") clipboard.CheckSaveState(false);
            else throw new ArgumentException("Expected prepare, auto or verify.");
        }
        catch (Exception ex) { s_log.Warning(SaveLabLog + "FAIL " + ex); }
    }

    private sealed partial class TerrainClipboard
    {
        // The fixed source pair and eastern boundary belong to the pinned
        // New Haven save. Keep these coordinates deterministic across reloads.
        private static readonly Tile2i LabSource = new(376, 200);
        private static Tile2i LabEdge => SnapToDesignationGrid(new Tile2i(
            s_desigManager!.TerrainManager.MaxOnLimitsIncl.X - 4, LabSource.Y));

        internal void PrepareSave()
        {
            var a = LabSource;
            var b = a.AddX(4);
            var dst = LabEdge;
            var manager = s_desigManager!;
            var sites = m_preview;
            CheckClipboard(EmptyPasteSite(manager, a) && EmptyPasteSite(manager, b)
                && sites.Allows((dst.X, dst.Y), Kind.Leveling) && !sites.Allows((dst.X + 4, dst.Y), Kind.Leveling)
                && !manager.HasDesignationAt(dst) && !manager.m_surfaceDesignationsManager.Value.GetDesignationAt(dst).HasValue, "Need the original empty source and a free edge.");
            var copy = new TerrainSelection(s_selectionHud!, false);
            var cut = new TerrainSelection(s_selectionHud!, true);
            copy.RememberMode(true);
            cut.RememberMode(false);
            copy[Kind.Mining] = cut[Kind.Dumping] = false;
            copy[Kind.Dumping] = cut[Kind.Mining] = true;

            var farm = s_protosDb!.All<FarmProto>().First(p => p.IsUnlockedAndAvailable);
            var config = new EntityConfigData(farm, Native.SerializationContext)
                { Transform = new TileTransform(new Tile3i(a.X, a.Y, 5)) };
            Native.AddToHistory(new EntityPlacementHistoryEntry(ImmutableArray.Create(config),
                ImmutableArray<TileSurfaceCopyPasteData>.Empty, ImmutableArray<TileSurfaceCopyPasteData>.Empty,
                StaticEntityMassPlacer.ApplyConfigMode.AlwaysApply, false, Native.SerializationContext));
            TerrainDesignationSample Sample(Tile2i p) => new(p.X, p.Y, Kind.Leveling, (8, 8, 8, 8));
            var sources = new[] { Sample(a), Sample(b) };
            var seed = new TerrainPasteRequest(m_world, new TerrainCopyPlan(8,
                sources.Select(s => new TerrainPlannedCell(s.Origin, s, TerrainCellStatus.New)).ToArray()));
            s_terrainEdits.Enqueue(new TerrainEdit(seed));
            var updates = Native.m_context.GameLoopEvents.SyncUpdate;
            int stage = 0;
            updates.AddNonSaveable(this, Advance);

            void Advance(GameTime time)
            {
                if (seed.Changed < 0 || m_pendingCut != null || m_pendingPaste != null) return;
                try
                {
                    if (stage++ == 0)
                    {
                        CheckClipboard(seed.Changed == 2, "Could not seed Cut.");
                        Cut(TerrainCut.Capture(sources)!);
                        return;
                    }
                    if (stage == 2)
                    {
                        CheckClipboard(!manager.HasDesignationAt(a) && !manager.HasDesignationAt(b), "Cut left a source.");
                        var plan = m_preview.SaveLabPlan(dst);
                        CheckClipboard(plan.Cells[0].RequiresWrite && plan.Cells[1].Status == TerrainCellStatus.Blocked,
                            "Edge did not produce a partial paste.");
                        m_pendingPaste = new TerrainPasteRequest(m_world, plan);
                        s_terrainEdits.Enqueue(new TerrainEdit(m_pendingPaste));
                        return;
                    }
                    CheckSaveState(true);
                }
                catch (Exception ex) { s_log.Warning(SaveLabLog + "FAIL " + ex); }
                updates.RemoveNonSaveable(this, Advance);
            }
        }

        internal void CheckSaveState(bool active)
        {
            var copy = new TerrainSelection(s_selectionHud!, false);
            var cut = new TerrainSelection(s_selectionHud!, true);
            CheckClipboard(copy.PreferTerrain && !cut.PreferTerrain && !copy[Kind.Mining] && copy[Kind.Dumping]
                && cut[Kind.Mining] && !cut[Kind.Dumping], "Copy and Cut preferences changed.");
            var dst = LabEdge;
            CheckClipboard(!s_desigManager!.HasDesignationAt(LabSource) && !s_desigManager.HasDesignationAt(LabSource.AddX(4))
                && ReadOrdinaryDesignation(dst) is { OriginalType: Kind.Leveling, Targets.NW: 8 }, "World work changed.");
            CheckClipboard(m_active == active && History.Count == (active ? 2 : 0)
                && Native.m_historyData.Count == (active ? 1 : 0) && m_pendingCut == null && m_pendingPaste == null
                && !m_switchPending && s_selectionTool == null && s_terrainEdits.IsEmpty, "Unexpected clipboard state.");
            if (active) m_preview.SaveLabPlan(dst);
            else m_preview.CheckCleared(dst);
            s_log.Info(SaveLabLog + $"OK active={active} history={History.Count} source={LabSource} edge={dst} filters=OK");
        }
    }

    private sealed partial class TerrainPastePreview
    {
        internal TerrainCopyPlan SaveLabPlan(Tile2i dst)
        {
            var cursor = dst.AddX(4).CenterTile2f;
            if (!m_suppressed) ToggleSnapping();
            m_offset = 8 - m_cursor.TerrainManager.GetHeight(cursor).TilesHeightRounded.Value;
            DrawAt(cursor);
            CheckClipboard(HasSlot(dst), "No preview at the edge.");
            return Plan!;
        }
    }
}
#endif
