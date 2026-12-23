#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Core;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.UiState;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui.Controllers.Designations;
using Mafi.Unity.Ui.Controllers.Tools;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static DependencyResolver? s_selectionLabResolver;

    // Let UI Toolkit finish layout between clicks. A child-order assertion
    // alone misses movement caused by a wider count or a different group.
    internal static void TestTerrainToolbar()
    {
        const string prefix = "[ATD Regression] terrain-toolbar ";
        if (!s_regressionPaused || s_selectionLabResolver is not { } resolver || s_selectionHud == null
            || s_clipboard == null || s_selectionTool != null)
        {
            s_log.Warning(prefix + "FAIL pause and close tools first");
            return;
        }
        var copy = resolver.Resolve<CopyPasteEntityInputController>();
        var cut = resolver.Resolve<CutPasteEntityInputController>();
        var input = copy.InputManager;
        if (!copy.IsVisible || !cut.IsVisible || input.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool))
        {
            s_log.Warning(prefix + "FAIL unlock both tools and close other tools");
            return;
        }
        var hud = s_selectionHud;
        var updates = copy.Context.GameLoopEvents.SyncUpdate;
        var owner = (CopyEntityInputControllerBase)copy;
        int frame = 0, stage = 0;
        float anchor = 0, icon = 0, copyX = 0, countWidth = 0;
        var vanilla = s_clipboard.Native.m_entityPlacer.Instance.m_toolbox;
        bool settingsVisible = vanilla.DoNotCopyConfigBtn.IsVisible();
        var paste = s_clipboard.PasteToolbar;
        var slots = new UnityEngine.Rect[6];
        float filterHeight = 0;
        var listener = new object();
        s_selectionHud = new HudStateManager();
        updates.AddNonSaveable(listener, Advance);

        void Advance(GameTime time)
        {
            if (UnityEngine.Time.frameCount < frame) return;
            frame = UnityEngine.Time.frameCount + 2;
            try
            {
                if (stage == 5)
                {
                    for (int i = 0; i < slots.Length; i++)
                        slots[i] = vanilla.m_toolboxItems[i].m_btn.Element.worldBound;
                    vanilla.Hide();
                    paste.Show();
                }
                else if (stage == 6)
                {
                    var panel = (PanelRow)paste.AllChildren.First();
                    var tools = (Toolbox)paste.AllChildren.Last();
                    float height = panel.Element.worldBound.height;
                    CheckClipboard(filterHeight > 0 && Math.Abs(height - filterHeight) < 0.6f
                        && panel.Body.AllChildren.Count() == 1, $"Copy panel {filterHeight}, paste panel {height}.");
                    CheckClipboard(tools.m_toolboxItems.Count == 7, "Missing paste shortcut.");
                    for (int i = 0; i < slots.Length; i++)
                    {
                        var rect = tools.m_toolboxItems[i + 1].m_btn.Element.worldBound;
                        var expected = slots[i];
                        CheckClipboard(rect.width > 0 && (rect.center - expected.center).magnitude < 0.6f
                            && (rect.size - expected.size).magnitude < 0.6f,
                            $"Paste shortcut {i} moved from {expected} to {rect}.");
                    }
                    s_log.Info(prefix + $"OK copyX={copyX} cutX={anchor} states=8 panelHeight={height} pasteSlots=6");
                    Finish();
                    return;
                }
                else if (stage == 0) input.ActivateNewController(owner);
                else
                {
                    var tool = s_selectionTool!;
                    CheckClipboard(tool.Owner == owner && s_regressionPaused, "Selection changed during measurement.");
                    tool.CheckMode(stage is 2 or 3);
                    var rect = tool.ToggleBounds;
                    var next = owner.Toolbox.Element.worldBound;
                    CheckClipboard(rect.width > 0 && next.width > 0 && rect.xMax <= next.xMin, "Missing or overlapping tool icons.");
                    if (stage == 1) (anchor, icon) = (rect.center.x, next.xMin);
                    CheckClipboard(Math.Abs(rect.center.x - anchor) < 0.6f && Math.Abs(next.xMin - icon) < 0.6f,
                        $"{owner.GetType().Name} moved at stage {stage}, toggle {anchor} to {rect.center.x}, icon {icon} to {next.xMin}.");
                    if (stage == 3) CheckClipboard(tool.CountWidth > countWidth, "Count did not expand.");
                    if (stage is 1 or 3) tool.ClickMode();
                    else if (stage == 2)
                    {
                        countWidth = tool.CountWidth;
                        tool.ShowWideCount();
                    }
                    else if (owner == copy)
                    {
                        filterHeight = copy.FilterToolbox.Value.Element.worldBound.height;
                        copyX = anchor;
                        input.DeactivateController(copy);
                        owner = cut;
                        stage = -1;
                    }
                    else
                    {
                        input.DeactivateController(cut);
                        vanilla.SetDoNotCopyConfigVisibility(true);
                        vanilla.Show();
                    }
                }
                stage++;
            }
            catch (Exception ex) { Finish(); s_log.Warning(prefix + "FAIL " + ex); }
        }

        void Finish()
        {
            updates.RemoveNonSaveable(listener, Advance);
            s_selectionHud = hud;
            if (stage < 5) input.DeactivateController(owner);
            vanilla.Hide();
            vanilla.SetDoNotCopyConfigVisibility(settingsVisible);
            paste.Hide();
        }
    }

    private sealed partial class TerrainClipboard
    {
        internal Row PasteToolbar => m_preview.ToolbarForTest;
    }

    private sealed partial class TerrainPastePreview
    {
        internal Row ToolbarForTest => m_toolbar;
    }

    // Exercise the real controllers and renderer during sync. Use a detached HUD
    // for the filter clicks so a test never changes the player's preferences.
    internal static void TestTerrainSelection()
    {
        const string prefix = "[ATD Regression] terrain-selection ";
        var savedHud = s_selectionHud;
        try
        {
            if (!s_regressionPaused || s_selectionLabResolver is not { } resolver
                || s_desigManager is not { } manager || savedHud == null)
                throw new InvalidOperationException("Use a paused world with the HUD loaded.");
            var copy = resolver.Resolve<CopyPasteEntityInputController>();
            var cut = resolver.Resolve<CutPasteEntityInputController>();
            var input = copy.InputManager;
            if (!copy.IsVisible || !cut.IsVisible || input.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool))
                throw new InvalidOperationException("Unlock Copy and Cut and close other tools.");

            var revision = CurrentTerrainDesignationRevision;
            var samples = new Dictionary<TerrainDesignationKind, Tile2i>();
            foreach (var designation in manager.Designations)
            {
                var tile = designation.OriginTileCoord;
                if (!s_farmlandIntent.ContainsKey(tile) && ReadOrdinaryDesignation(tile) is { } ordinary)
                    samples[ordinary.OriginalType] = tile;
            }
            if (s_farmlandIntent.Count > 0) samples[TerrainDesignationKind.Farmland] = s_farmlandIntent.Keys.First();
            if (samples.Count == 0) throw new InvalidOperationException("Use a world with existing designations.");

            s_selectionHud = new HudStateManager();
            int routes = 0;
            int drags = 0;
            Check(copy, null);
            Check(cut, null);
            var mining = resolver.Resolve<MiningDesignationController>();
            var dumping = resolver.Resolve<DumpingDesignationController>();
            var leveling = resolver.Resolve<LevelTerrainDesignationController>();
            foreach (CopyEntityInputControllerBase owner in new CopyEntityInputControllerBase[] { copy, cut })
            {
                if (s_miningProto?.IsUnlockedAndAvailable == true) Check(owner, mining);
                if (s_dumpingProto?.IsUnlockedAndAvailable == true) Check(owner, dumping);
                if (s_levelingProto?.IsUnlockedAndAvailable == true) Check(owner, leveling);
                if (s_farmlandTool?.IsVisible == true) Check(owner, s_farmlandTool);
            }
            s_selectionHud = new HudStateManager();
            try
            {
                Reopen(copy, false, toggle: true);
                Reopen(cut, false);
                Reopen(copy, true, toggle: true);
                Reopen(cut, false, toggle: true);
                Reopen(copy, false);
                Reopen(cut, true);
                if (s_miningProto?.IsUnlockedAndAvailable == true)
                {
                    input.ActivateNewController(mining);
                    Reopen(copy, false);
                    input.ActivateNewController(mining);
                    Reopen(cut, true);
                }
            }
            finally
            {
                input.DeactivateController(copy);
                input.DeactivateController(cut);
                input.DeactivateController(mining);
            }
            if (routes <= 2 || revision != CurrentTerrainDesignationRevision || cut.m_pendingCutCmd.HasValue || cut.m_performCut)
                throw new InvalidOperationException("Missing terrain route, world changed or Cut queued.");
            s_log.Info(prefix + $"OK routes={routes} drags={drags} types={string.Join(",", samples.Keys)} modes=OK icons=OK frameFeedback=OK");

            void Reopen(CopyEntityInputControllerBase owner, bool terrain, bool toggle = false)
            {
                input.ActivateNewController(owner);
                s_selectionTool!.CheckMode(terrain, toggle);
                input.DeactivateController(owner);
            }

            void Check(CopyEntityInputControllerBase owner, IUnityInputController? source)
            {
                try
                {
                    if (source != null) input.ActivateNewController(source);
                    input.ActivateNewController(owner);
                    if (s_selectionTool is not { } tool || tool.Owner != owner || tool.IsTerrain)
                        throw new InvalidOperationException($"Unexpected mode from {source?.GetType().Name ?? "idle"} to {owner.GetType().Name}.");
                    tool.CheckMode(false);
                    foreach (var sample in samples) tool.CheckSelection(sample.Value, sample.Key);
                    if (source == null && owner == cut)
                    {
                        drags = tool.CheckDrags();
                        tool.CheckMode(true, toggle: true);
                    }
                    routes++;
                }
                finally
                {
                    input.DeactivateController(owner);
                    if (source != null) input.DeactivateController(source);
                }
                if (s_selectionTool != null || owner.EntityPlacer.IsActive)
                    throw new InvalidOperationException("Selection or placement still active after exit.");
            }
        }
        catch (Exception ex) { s_log.Warning(prefix + "FAIL " + ex); }
        finally { s_selectionHud = savedHud; }
    }

    private sealed partial class TerrainSelectionTool
    {
        internal UnityEngine.Rect ToggleBounds => m_terrain.Element.worldBound;
        internal float CountWidth => m_count.Element.worldBound.width;
        internal void ClickMode() => m_terrain.clicked();
        internal void ShowWideCount() => m_count.Value(string.Format(AtdLocalization.SelectionCount.TranslatedString, 16384).AsLoc());

        internal void CheckMode(bool terrain, bool toggle = false)
        {
            if (Owner.FilterToolbox.Value.Body.AllChildren.Last() != m_mode)
                throw new InvalidOperationException($"Terrain toggle moved away from the right edge in {Owner.GetType().Name}.");
            var hints = new[] { AtdLocalization.SelectionIgnoreMining, AtdLocalization.SelectionIgnoreDumping,
                AtdLocalization.SelectionIgnoreLeveling, AtdLocalization.SelectionIgnoreFarmland };
            var filters = m_filters.AllChildren.First().AllChildren.OfType<ButtonIcon>().ToArray();
            if (filters.Length != hints.Length || filters.Where((button, i) =>
                    button.ExistingTooltip.ValueOrNull is not SimpleTooltipPromise tip
                    || tip.Text.Value != hints[i].TranslatedString).Any())
                throw new InvalidOperationException($"Incorrect exclusion tooltips in {Owner.GetType().Name}.");
            var tint = m_terrain.Icon.Element.style.unityBackgroundImageTintColor;
            if (IsTerrain != terrain || m_terrain.IsSelected() != terrain || !Owner.Toolbox.IsVisible()
                || !m_terrain.IsVisible() || Owner.FilterToolbox.Value.m_groupRow.IsVisible() == terrain
                || m_filters.IsVisible() != terrain || (tint.value == Theme.PositiveColor.ToColor()) != terrain)
                throw new InvalidOperationException($"Unexpected toggle, tool icon or filters in {Owner.GetType().Name}, terrain={terrain}.");
            if (toggle)
            {
                m_terrain.clicked();
                CheckMode(!terrain);
            }
        }

        // Supply endpoints to vanilla's own input update. The budget is applied
        // before our grid alignment. No building selection callback runs here.
        internal int CheckDrags()
        {
            if (!IsTerrain) m_terrain.clicked();
            Sync(null!);
            var cursor = m_area.TerrainCursor;
            var min = TerrainDesignation.GetOrigin(cursor.TerrainManager.MinOnLimits) + new RelTile2i(12, 12);
            var max = cursor.TerrainManager.MaxOnLimitsIncl;
            if (max.X - min.X < 1028 || max.Y - min.Y < 1028) return 0;
            var saved = (cursor.m_cursorPosition, cursor.m_isValid, cursor.m_hasValue);
            int count = 0;
            try
            {
                foreach (bool swap in new[] { false, true })
                foreach (bool reverse in new[] { false, true })
                foreach (int side in new[] { 0, 256, 257 })
                {
                    // Offset the forward start to put the extra tile in a new
                    // cell. In reverse start on a cell boundary for the same reason.
                    RelTile2i Delta(int n) => swap ? new RelTile2i(n, 1024) : new RelTile2i(1024, n);
                    var span = Delta(Math.Min(side, 256));
                    var start = reverse ? min + span : min + new RelTile2i(3, 3);
                    var end = reverse ? start - Delta(side) : start + Delta(side);
                    var expected = reverse ? min : start + span;
                    BeginDrag();
                    m_area.m_startTile = m_area.m_currentTile = start;
                    cursor.m_cursorPosition = new Tile3f((ushort)end.X, (ushort)end.Y, (short)0);
                    cursor.m_hasValue = cursor.m_isValid = true;
                    m_area.inputUpdate(null!);
                    UpdateFrame();
                    var area = m_area.m_terrainArea;
                    if (m_area.m_currentTile != expected || area.Origin != min
                        || area.PlusXyTileIncl != min + span + new RelTile2i(3, 3))
                        throw new InvalidOperationException($"Unexpected drag bounds from {start} to {end}.");
                    // This fixture borrows real work. Compare the preview to
                    // capture without releasing a destructive Cut.
                    var highlighted = m_selection.Capture();
                    m_area.Deactivate();
                    m_selection.Refresh(area, s_farmlandIntent, ReadOrdinaryDesignation);
                    if (!Equals(highlighted, m_selection.Capture()))
                        throw new InvalidOperationException("Drag highlight and capture disagree.");
                    count++;
                }
                return count;
            }
            finally
            {
                m_area.Deactivate();
                (cursor.m_cursorPosition, cursor.m_isValid, cursor.m_hasValue) = saved;
            }
        }

        internal void CheckSelection(Tile2i tile, TerrainDesignationKind kind)
        {
            if (!IsTerrain) m_terrain.clicked();
            if (Owner.m_isFirstUpdate || Owner.FilterToolbox.Value.m_groupRow.IsVisible() || !m_filters.IsVisible())
                throw new InvalidOperationException("Building selection still active.");
            Sync(null!);
            var area = TerrainSelection.Align(new RectangleTerrainArea2i(tile, RelTile2i.Zero));
            PreviewArea(area);
            if (m_selection.Cells.Count != 1 || !Previewed())
                throw new InvalidOperationException($"Missing {kind} highlight at {tile}.");
            if (kind == TerrainDesignationKind.Farmland
                && !m_selection.Cells[tile].ToDesignationData().Equals(new DesignationData(tile, new HeightTilesI(s_farmlandIntent[tile]))))
                throw new InvalidOperationException("Farmland preview lost its intended elevation.");
            BeginDrag();
            if (!Previewed()) throw new InvalidOperationException("Mouse-down cleared the hover highlight.");
            m_area.m_terrainArea = area;
            UpdateFrame();
            // Exercise filters during selection. Copy release now leaves this
            // controller and is covered by the clipboard handoff fixture.
            var filter = (ButtonIcon)m_filters.AllChildren.First().AllChildren.ElementAt((int)kind - 1);
            var pattern = m_selection.Capture();
            if (pattern?.Cells.Count != 1 || pattern.Cells[0].OriginalType != kind)
                throw new InvalidOperationException($"Unexpected {kind} capture.");
            filter.clicked();
            UpdateFrame();
            if (m_selection.Capture() != null || Previewed()) throw new InvalidOperationException($"Stale {kind} selection.");
            filter.clicked();
            UpdateFrame();
            if (!pattern.Equals(m_selection.Capture()) || !Previewed()) throw new InvalidOperationException($"Failed to restore {kind}.");
            m_terrain.clicked();
            if (IsTerrain || !Owner.FilterToolbox.Value.m_groupRow.IsVisible() || Previewed() || m_completed.HasValue)
                throw new InvalidOperationException("Failed to restore automatic selection.");

            bool Previewed() => m_renderer.m_terrainDesignationChunks.TryGetValue(tile.ChunkCoord2i, out var chunk)
                && chunk.m_previews.ContainsKey(DesignationData.GetWithinChunkRelIndex(tile));
        }
    }
}
#endif
