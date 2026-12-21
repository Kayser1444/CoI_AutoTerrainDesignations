#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Linq;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Core;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.UiState;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui.Controllers.Designations;
using Mafi.Unity.Ui.Controllers.Tools;
using UnityEngine;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private const string CutLog = "[ATD Regression] terrain-cut ";

    internal static void TestTerrainCut()
    {
        try
        {
            if (!s_regressionPaused || !IsFarmlandToolAvailable || s_selectionLabResolver == null
                || s_clipboard == null || !s_terrainEdits.IsEmpty || s_farmlandSaveSuspended || s_farmlandIntent.Count != 0)
                throw new InvalidOperationException("Use a fresh paused test save with Farmland unlocked and no plots.");
            s_clipboard.StartCutCheck(s_selectionLabResolver);
        }
        catch (Exception ex) { s_log.Warning(CutLog + "FAIL " + ex); }
    }

    private sealed partial class TerrainSelectionTool
    {
        internal void CheckAction(Tile2i tile, bool instant)
        {
            var area = TerrainSelection.Align(new RectangleTerrainArea2i(tile, RelTile2i.Zero));
            CheckClipboard(IsTerrain && (instant ? m_completed?.Origin == area.Origin : m_completed == null),
                $"{Owner.GetType().Name} terrain={IsTerrain} instant={instant} expected={area.Origin} actual={m_completed?.Origin}.");
            if (instant) Sync(null!);
        }

        internal void CheckAutomaticAction(bool wasVisible)
        {
            CheckClipboard(!IsTerrain && Owner.m_isFirstUpdate && m_renderer.IsActive,
                "Automatic selection must reveal terrain and leave the native first pick enabled.");
            // Simulate the native picker's first update finding no building.
            Owner.m_isFirstUpdate = false;
            Owner.m_hoveredEntity = Option.None;
            UpdateFrame();
            CheckClipboard(m_completed.HasValue == wasVisible,
                $"{Owner.GetType().Name} instant capture with prior visibility {wasVisible}.");
            Sync(null!);
        }

        internal void ReleaseTestArea(Tile2i start, Tile2i end)
        {
            var area = RectangleTerrainArea2i.FromTwoPositions(start, end);
            if (IsTerrain) m_area.m_onSelectionDone(TerrainSelection.Align(area), true);
            else Owner.m_areaSelectionTool.m_onSelectionDone(area, true);
            Sync(null!);
        }
    }

    private sealed partial class TerrainClipboard
    {
        internal void StartCutCheck(DependencyResolver resolver)
        {
            var copy = resolver.Resolve<CopyPasteEntityInputController>();
            var cut = resolver.Resolve<CutPasteEntityInputController>();
            var mining = resolver.Resolve<MiningDesignationController>();
            CheckClipboard(copy.IsVisible && cut.IsVisible && History.Count == 0
                && !m_input.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool), "Unlock tools and clear clipboard.");
            var manager = s_desigManager!;
            var surface = manager.m_surfaceDesignationsManager.Value;
            var a = EmptyPasteSites(manager, 32).First(p => Enumerable.Range(1, 3).Select(i => p.AddX(4 * i)).All(t =>
                manager.IsDesignationAllowed(new DesignationData(t, HeightTilesI.Zero), out _)
                && !manager.HasDesignationAt(t) && !surface.GetDesignationAt(t).HasValue));
            var b = a.AddX(4);
            var empty = a.AddX(8);
            var farm = a.AddX(12);
            var hud = s_selectionHud;
            var updates = Native.m_context.GameLoopEvents.SyncUpdate;
            var stage = 0;
            const int height = 8;
            TerrainPlannedCell Cell(Tile2i tile, Kind type) => new((tile.X, tile.Y),
                new TerrainDesignationSample(tile.X, tile.Y, type, (height, height, height, height)), TerrainCellStatus.New);
            TerrainPasteRequest Seed(params TerrainPlannedCell[] cells)
            {
                var request = new TerrainPasteRequest(m_world, new TerrainCopyPlan(height, cells));
                s_terrainEdits.Enqueue(new TerrainEdit(request));
                return request;
            }
            var seed = Seed(Cell(a, Kind.Mining), Cell(b, Kind.Dumping), Cell(farm, Kind.Farmland));
            updates.AddNonSaveable(this, Advance);

            void Advance(GameTime time)
            {
                if (seed.Changed < 0 || m_pendingCut != null || m_switchPending) return;
                try
                {
                    switch (stage++)
                    {
                        case 0:
                            CheckClipboard(seed.Changed == 3, "Could not seed plot.");
                            s_selectionHud = new HudStateManager();
                            var filters = new TerrainSelection(s_selectionHud, isCut: true);
                            filters[Kind.Mining] = false;
                            CheckHidden(copy, a);
                            CheckHidden(cut, b);
                            Open(copy, empty, true);
                            CheckClipboard(copy.IsActive && History.Count == 0, "Empty instant Copy did not fall back.");
                            Open(cut, a, true);
                            CheckClipboard(cut.IsActive && History.Count == 0 && s_terrainEdits.IsEmpty, "Excluded instant Cut ran.");
                            Open(copy, a, false);
                            CheckClipboard(copy.IsActive && History.Count == 0, "Area Copy captured immediately.");
                            m_input.DeactivateController(copy);
                            m_input.ActivateNewController(copy);
                            CheckClipboard(!s_selectionTool!.IsTerrain, "Automatic Copy forced the terrain toggle.");
                            s_selectionTool!.ReleaseTestArea(a, b);
                            CheckClipboard(m_active && History.Current!.Terrain!.Cells.Count == 2, "Automatic Copy lost a cell.");
                            // Paste is showing the overlay without a designation tool active.
                            Open(copy, a, true, automatic: true);
                            CheckClipboard(m_active && CurrentKind() == Kind.Mining, "Visible automatic Copy failed.");
                            Open(copy, a, true);
                            CheckClipboard(m_active && CurrentKind() == Kind.Mining && manager.HasDesignationAt(a), "Instant Copy failed.");
                            Open(cut, farm, true);
                            CheckClipboard(m_active && m_pendingCut != null && History.Count == 3 && CurrentKind() == Kind.Farmland
                                && Native.m_context.TerrainDesignationsRenderer.IsActive
                                && s_farmlandSnapshot.ContainsKey(farm) && PasteNewest() && m_preview.Plan == null,
                                "Rapid Paste bypassed capture or removal.");
                            return;
                        case 1:
                            CheckClipboard(m_active && !s_farmlandSnapshot.ContainsKey(farm), "Instant Cut left a plot.");
                            m_input.DeactivateController(this);
                            CheckClipboard(PasteNewest() && CurrentKind() == Kind.Farmland && s_terrainEdits.IsEmpty,
                                "Recall resubmitted a cut.");
                            Open(cut, b, false);
                            CheckClipboard(cut.IsActive && History.Count == 3 && s_terrainEdits.IsEmpty, "Area action cut immediately.");
                            m_input.DeactivateController(cut);
                            m_input.ActivateNewController(cut);
                            CheckClipboard(!s_selectionTool!.IsTerrain, "Automatic Cut forced the terrain toggle.");
                            s_selectionTool!.ReleaseTestArea(a, b);
                            CheckClipboard(m_pendingCut != null && CurrentKind() == Kind.Dumping
                                && Native.m_context.TerrainDesignationsRenderer.IsActive && m_preview.Plan == null,
                                "Area Cut lost its filter or overlay, or allowed an early paste.");
                            return;
                        case 2:
                            CheckClipboard(m_active && manager.HasDesignationAt(a) && !manager.HasDesignationAt(b),
                                "Area Cut removed the wrong cell.");
                            m_input.DeactivateController(this);
                            seed = Seed(Cell(b, Kind.Dumping));
                            return;
                        case 3:
                            CheckClipboard(seed.Changed == 1 && PasteNewest() && History.Count == 4, "Lost cancelled cut.");
                            BrowseFromTerrain(false);
                            return;
                        case 4:
                            CheckClipboard(CurrentKind() == Kind.Farmland, "Wrong previous cut.");
                            BrowseFromTerrain(true);
                            return;
                        default:
                            CheckClipboard(CurrentKind() == Kind.Dumping && manager.HasDesignationAt(b)
                                && s_terrainEdits.IsEmpty && !cut.m_performCut && !cut.m_pendingCutCmd.HasValue,
                                "Browsing replayed removal or touched building Cut.");
                            s_log.Info(CutLog + "OK instant=3 area=2 automatic=2 fallback=2 hidden=2 rapidPaste=OK cancel=OK recall=OK");
                            break;
                    }
                }
                catch (Exception ex) { s_log.Warning(CutLog + "FAIL " + ex); }
                updates.RemoveNonSaveable(this, Advance);
                m_input.DeactivateController(copy);
                m_input.DeactivateController(cut);
                m_input.DeactivateController(mining);
                m_input.DeactivateController(s_farmlandTool!);
                m_input.DeactivateController(this);
                History = new ClipboardHistory();
                s_selectionHud = hud;
                ScheduleSharedDesignationRemoval(Native.m_context.InputScheduler, new[] { a, b }, new[] { farm });
            }

            Kind CurrentKind() => History.Current!.Terrain!.Cells.Single().OriginalType;

            void CheckHidden(CopyEntityInputControllerBase owner, Tile2i tile)
            {
                CheckClipboard(!Native.m_context.TerrainDesignationsRenderer.IsActive, "Expected hidden designations.");
                Open(owner, tile, true, automatic: true);
                CheckClipboard(owner.IsActive && History.Count == 0 && m_pendingCut == null
                    && s_terrainEdits.IsEmpty && manager.HasDesignationAt(tile), "Hidden designation was captured.");
                m_input.DeactivateController(owner);
            }

            void Open(CopyEntityInputControllerBase owner, Tile2i tile, bool instant, bool automatic = false)
            {
                bool farmland = tile == farm;
                if (!automatic) m_input.ActivateNewController(farmland ? s_farmlandTool! : mining);
                bool visible = Native.m_context.TerrainDesignationsRenderer.IsActive;
                var cursor = automatic ? owner.m_areaSelectionTool.TerrainCursor
                    : farmland ? s_farmlandTool!.Cursor : s_terrainCursor!;
                var keys = Native.m_context.ShortcutsManager;
                var saved = (keys.m_keyDown, keys.m_keysOn, keys.m_modifiersOn);
                var position = (cursor.m_cursorPosition, cursor.m_isValid, cursor.m_hasValue);
                try
                {
                    var action = owner == cut
                        ? (instant ? Shortcuts.ToggleInstaCutTool : Shortcuts.ToggleCutTool)
                        : (instant ? Shortcuts.ToggleInstaCopyTool : Shortcuts.ToggleCopyTool);
                    var chord = action.Current.Primary.IsEmpty ? action.Current.Secondary : action.Current.Primary;
                    keys.m_keysOn = default;
                    keys.m_keysOn.Add(chord.Key);
                    keys.m_keyDown = chord.Key;
                    keys.m_modifiersOn = chord.Modifiers;
                    CheckClipboard(keys.IsDown(action), $"Unrecognized shortcut for {action}.");
                    if (automatic) m_input.ActivateNewController(owner);
                    cursor.m_cursorPosition = new Tile3f((ushort)(tile.X + 2), (ushort)(tile.Y + 1), (short)height);
                    cursor.m_isValid = cursor.m_hasValue = true;
                    if (automatic) s_selectionTool!.CheckAutomaticAction(visible);
                    else
                    {
                        m_input.ActivateNewController(owner);
                        s_selectionTool!.CheckAction(tile, instant);
                    }
                }
                finally
                {
                    if (cursor.m_isActivated)
                        (cursor.m_cursorPosition, cursor.m_isValid, cursor.m_hasValue) = position;
                    (keys.m_keyDown, keys.m_keysOn, keys.m_modifiersOn) = saved;
                }
            }
        }
    }
}
#endif
