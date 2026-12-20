#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Linq;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Input;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity.InputControl;
using UnityEngine;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private const string DragLog = "[ATD Regression] terrain-drag ";

    private sealed partial class MiningHazardOverlayRuntime
    {
        internal long DesignationRevisionForTest => System.Threading.Interlocked.Read(ref m_revision);
    }

    internal static void TestTerrainDrag()
    {
        try
        {
            if (!s_regressionPaused || s_clipboard == null || !s_terrainEdits.IsEmpty || s_farmlandSaveSuspended)
                throw new InvalidOperationException("Need a paused, idle test session.");
            s_clipboard.StartDragFixture();
        }
        catch (Exception ex) { s_log.Warning(DragLog + "FAIL " + ex); }
    }

    private sealed partial class TerrainPastePreview
    {
        internal TerrainCopyPlan CheckDrag(Tile2i end, int count)
        {
            UpdateControls();
            DrawAt(end.CenterTile2f);
            var plan = Plan!;
            CheckClipboard(plan.Cells.Count == count && m_drawn.Count == count
                && plan.Cells.All(c => HasSlot(new Tile2i(c.Origin.X, c.Origin.Y))),
                $"Expected {count} drag ghosts, saw {m_drawn.Count}.");
            DrawAt(end.CenterTile2f);
            CheckClipboard(Plan == plan, "Stationary drag replanned.");
            return plan;
        }
    }

    private sealed partial class TerrainClipboard
    {
        internal void StartDragFixture()
        {
            CheckClipboard(History.Count == 0 && !m_input.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool),
                "Close tools and start with an empty clipboard.");
            var manager = s_desigManager!;
            var terrain = manager.TerrainManager;
            var start = FindPlot();
            var end = start.AddX(16).AddY(8);
            var pattern = TerrainDesignationPattern.Capture(new[] {
                new TerrainDesignationSample(0, 0, Kind.Leveling, (0, 4, 4, 0)) }, out _)!;
            var keys = Native.m_context.ShortcutsManager;
            var saved = (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn);
            var repeat = Shortcuts.PlaceMultiple.Current;
            var combined = s_miningHazardOverlay ?? throw new InvalidOperationException("Missing combined hazard projection.");
            var baseline = s_miningBaseline ?? throw new InvalidOperationException("Missing mining projection.");
            var hazard = combined.DesignationRevisionForTest;
            var mining = baseline.DesignationRevisionForTest;
            var updates = Native.m_context.GameLoopEvents.SyncUpdate;
            TerrainPasteRequest request;
            TerrainCopyPlan grid;
            try
            {
                Copy(pattern);
                m_preview.CheckGhost(start);
                Press();
                Step(false);
                var line = m_preview.CheckDrag(end, 5);
                int h = line.Cells[0].Target!.Value.Targets.NW;
                for (int i = 0; i < 5; i++)
                    CheckClipboard(line.Cells[i].Target!.Value.Targets.NW == h + 4 * i, "Ramp continuity failed.");
                Step(false, toggle: true);
                var angled = m_preview.CheckDrag(end, 5);
                CheckClipboard(angled.Cells[4].Origin == (end.X, end.Y), "Free-angle endpoint wrong.");
                Step(true);
                m_preview.CheckDrag(end, 15);
                Step(true, wheel: 0.1f);
                var spaced = m_preview.CheckDrag(end, 6);
                CheckClipboard(m_preview.Drag.Gap == 1 && spaced.Cells[1].Origin == (start.X, start.Y + 8)
                    && spaced.Cells[2].Origin == (start.X + 8, start.Y) && !m_switchPending, "Grid spacing or history failed.");
                Step(false);
                m_preview.CheckDrag(end, 3);
                Hold(Shortcuts.SecondaryAction);
                keys.m_keyDown = Shortcuts.SecondaryAction.Current.Primary.Key;
                InputUpdate();
                keys.m_keysOn = default;
                keys.m_keyDown = KeyCode.None;
                keys.m_keyUp = Shortcuts.SecondaryAction.Current.Primary.Key;
                InputUpdate();
                CheckClipboard(m_active && !m_pressed && !m_preview.Drag.Active && m_pendingPaste == null && m_preview.Plan == null,
                    "Cancelled drag exited or committed.");
                m_preview.CheckGhost(start);

                Press();
                Step(true, wheel: -0.1f);
                PressSnap();
                var fixedGrid = m_preview.CheckDrag(end, 15);
                CheckClipboard(fixedGrid.Cells.All(c => c.Target!.Value.Targets.NW == h), "Suppression lost the starting height.");
                PressSnap();
                grid = m_preview.CheckDrag(end, 15);
                CheckClipboard(grid.Cells[14].Target!.Value.Targets.NW == h + 16, "Grid lost continuity.");
                CheckClipboard(combined.DesignationRevisionForTest == hazard
                    && baseline.DesignationRevisionForTest == mining, "Preview dirtied a hazard layer.");
                // Isolate repeat from grid fill without saving a binding change.
                Shortcuts.PlaceMultiple.Current = Shortcuts.DragFreeAngle.Current;
                keys.m_keyUp = Shortcuts.PrimaryAction.Current.Primary.Key;
                HandlePasteClick(true);
                request = m_pendingPaste ?? throw new InvalidOperationException("Grid did not submit.");
                CheckClipboard(!keys.IsOn(Shortcuts.PlaceMultiple), "Building repeat was unexpectedly held.");
            }
            catch { Cleanup(); throw; }
            finally
            {
                Shortcuts.PlaceMultiple.Current = repeat;
                (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn) = saved;
            }
            updates.AddNonSaveable(this, Advance);

            void Press()
            {
                Step(true);
                keys.m_keyDown = Shortcuts.PrimaryAction.Current.Primary.Key;
                HandlePasteClick(true);
                CheckClipboard(m_preview.Drag.Active, "Primary press with grid held did not start a drag.");
            }

            void Hold(KbHandle action)
            {
                var chord = action.Current.Primary;
                keys.m_modifiersOn |= chord.Modifiers;
                if (chord.Key != KeyCode.None) keys.m_keysOn.Add(chord.Key);
            }

            void PressSnap()
            {
                Step(true);
                Hold(Shortcuts.LiftSnapping);
                keys.m_keyDown = Shortcuts.LiftSnapping.Current.Primary.Key;
                CheckClipboard(InputUpdate() && m_preview.Drag.Active && m_preview.Drag.Mode == TerrainDragMode.Grid,
                    "Snap toggle interrupted the grid.");
                Step(true);
            }

            void Step(bool fill, bool toggle = false, float wheel = 0f)
            {
                keys.m_keyDown = toggle ? Shortcuts.DragFreeAngle.Current.Primary.Key : KeyCode.None;
                keys.m_keyUp = KeyCode.None;
                keys.m_keysOn = default;
                keys.m_modifiersOn = KbModifiers.None;
                Hold(Shortcuts.PrimaryAction);
                if (fill) Hold(Shortcuts.DragFillGrid);
                if (wheel != 0) Hold(Shortcuts.DragAdjustSpacing);
                if (m_preview.Drag.Active) HandleDragInput(wheel);
            }

            void Advance(GameTime time)
            {
                if (request.Changed < 0 || m_pendingPaste != null) return;
                updates.RemoveNonSaveable(this, Advance);
                try
                {
                    CheckClipboard(m_active && !m_preview.Drag.Active && request.Changed == 15 && s_regressionPaused
                        && Native.m_context.TerrainDesignationsRenderer.IsActive, "Grid paste closed the tool or overlay.");
                    m_preview.CheckGhost(start);
                    CheckClipboard(combined.DesignationRevisionForTest > hazard
                        && baseline.DesignationRevisionForTest == mining,
                        "Leveling should invalidate only the combined hazard projection.");
                    foreach (var cell in grid.Cells)
                    {
                        var tile = new Tile2i(cell.Origin.X, cell.Origin.Y);
                        CheckClipboard(NativeSample(manager.GetDesignationAt(tile).Value).Equals(cell.Target!.Value),
                            $"Preview diverged at {tile}.");
                    }
                    s_log.Info(DragLog + $"OK plot={start} line=5 free=5 spaced=6 cancel=1 grid=15 nextPreview=1 hazards=OK");
                }
                catch (Exception ex) { s_log.Warning(DragLog + "FAIL " + ex); }
                finally { Cleanup(); }
            }

            Tile2i FindPlot()
            {
                for (int y = terrain.MinOnLimits.Y + 40; y < terrain.MaxOnLimitsIncl.Y - 64; y += 16)
                for (int x = terrain.MinOnLimits.X + 40; x < terrain.MaxOnLimitsIncl.X - 64; x += 16)
                {
                    var p = SnapToDesignationGrid(new Tile2i(x, y));
                    bool clear = true;
                    for (int i = -4; clear && i <= 20; i += 4)
                    for (int j = -4; clear && j <= 12; j += 4)
                        clear = EmptyPasteSite(manager, p.AddX(i).AddY(j));
                    if (clear) return p;
                }
                throw new InvalidOperationException("Need a vacant 7 by 5 plot.");
            }

            void Cleanup()
            {
                if (m_active) m_input.DeactivateController(this);
                History = new ClipboardHistory();
                for (int x = 0; x <= 16; x += 4)
                for (int y = 0; y <= 8; y += 4)
                {
                    var tile = start.AddX(x).AddY(y);
                    if (manager.HasDesignationAt(tile))
                        Native.m_context.InputScheduler.ScheduleInputCmd(new RemoveDesignationsCmd(ImmutableArray.Create(tile)));
                }
            }
        }
    }
}
#endif
