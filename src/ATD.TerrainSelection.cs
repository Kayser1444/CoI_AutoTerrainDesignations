// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Clipboard;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.GameLoop;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.UiState;
using Mafi.Localization;
using Mafi.Unity.InputControl;
using Mafi.Unity.InputControl.AreaTool;
using Mafi.Unity.Terrain.Designation;
using Mafi.Unity.Ui.Controllers.Tools;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.Utils;
using UnityEngine.EventSystems;
using UiAssets = Mafi.Unity.Assets.Unity.UserInterface;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static HudStateManager? s_selectionHud;
    private static TerrainSelectionTool? s_selectionTool;
    private static Action<TerrainDesignationPattern?>? s_beginBlueprintCapture;

    internal static void InitializeTerrainSelection(DependencyResolver resolver)
    {
        if (resolver.TryResolve(out HudStateManager hud)) s_selectionHud = hud;
        InitializeTerrainClipboard(resolver);
#if ATD_REPLAY_LAB
        s_selectionLabResolver = resolver;
#endif
    }

    private static void ResetTerrainSelection()
    {
        s_selectionTool?.Dispose();
        s_selectionTool = null;
        s_clipboard?.Dispose();
        s_clipboard = null;
        s_selectionHud = null;
#if ATD_REPLAY_LAB
        s_selectionLabResolver = null;
#endif
    }

    internal static void ApplyTerrainSelectionPatches(Harmony harmony)
    {
        ApplyTerrainClipboardPatches(harmony);
        ApplyTerrainBookPatches(harmony);
        HarmonyMethod Hook(string name) => new(typeof(AutoDepthDesignation), name);
        harmony.Patch(AccessTools.Method(typeof(UnityInputManager), nameof(UnityInputManager.ActivateNewController)),
            prefix: Hook(nameof(BeforeSelectionActivation)), postfix: Hook(nameof(AfterSelectionActivation)));
        harmony.Patch(AccessTools.Method(typeof(CopyEntityInputControllerBase), nameof(CopyEntityInputControllerBase.InputUpdate)),
            prefix: Hook(nameof(HandleTerrainSelectionInput)));
        foreach (var type in new[] { typeof(CopyEntityInputControllerBase), typeof(CutPasteEntityInputController) })
            harmony.Patch(AccessTools.DeclaredMethod(type, "OnEntitiesSelected"),
                prefix: Hook(nameof(BeforeNativeCapture)));
        harmony.Patch(AccessTools.Method(typeof(CopyEntityInputControllerBase), nameof(CopyEntityInputControllerBase.Deactivate)),
            prefix: Hook(nameof(EndTerrainSelection)));
    }

    // Switching tools can clear the old cursor and reveal hidden designations.
    // Decide whether the shortcut can pick terrain before either happens.
    private static void BeforeSelectionActivation(IUnityInputController __0,
        out (bool Instant, Tile2i? HoveredTile)? __state)
    {
        __state = null;
        if (__0 is not (CopyPasteEntityInputController or CutPasteEntityInputController)
            || __0 is not CopyEntityInputControllerBase { IsActive: false, IsVisible: true } owner) return;
        var keys = owner.Context.ShortcutsManager;
        bool cut = owner is CutPasteEntityInputController;
        bool instant = owner.Context.TerrainDesignationsRenderer.IsActive
            && !keys.IsDown(cut ? Shortcuts.ToggleCutTool : Shortcuts.ToggleCopyTool)
            && keys.IsDown(cut ? Shortcuts.ToggleInstaCutTool : Shortcuts.ToggleInstaCopyTool);
        Tile2i? hoveredTile = null;
        if (instant && (s_designationToolActive || s_farmlandTool?.IsActive == true))
        {
            var cursor = s_farmlandTool is { IsActive: true } farm ? farm.Cursor : s_terrainCursor;
            if (cursor is { HasValue: true } && !EventSystem.current.IsPointerOverGameObject())
                hoveredTile = cursor.Tile2i;
        }
        __state = (instant, hoveredTile);
    }

    private static void AfterSelectionActivation(IUnityInputController __0,
        (bool Instant, Tile2i? HoveredTile)? __state)
    {
        if (__state is not { } activation || __0 is not CopyEntityInputControllerBase { IsActive: true } owner
            || s_selectionHud == null || s_desigManager == null || owner.EntityPlacer.IsActive
            || owner is CutPasteEntityInputController cut && (cut.m_performCut || cut.m_pendingCutCmd.HasValue)) return;
        s_selectionTool?.Dispose();
        s_selectionTool = new TerrainSelectionTool(owner, s_selectionHud, activation.Instant, activation.HoveredTile);
    }

    private static bool HandleTerrainSelectionInput(CopyEntityInputControllerBase __instance, ref bool __result)
    {
        if (s_selectionTool is not { } tool || tool.Owner != __instance || !tool.OwnsInput) return true;
        __result = tool.InputUpdate();
        return false;
    }

    // Both vanilla overrides take isAreaSelection and area at positions 4 and 6.
    // Single-entity clicks, transport shortcuts and other controllers stay native.
    private static bool BeforeNativeCapture(CopyEntityInputControllerBase __instance, bool __4, RectangleTerrainArea2i? __6)
    {
        if (!__4 || __6 is not { } area || s_selectionTool is not { IsTerrain: false } tool
            || tool.Owner != __instance) return true;
        return tool.AllowNativeCapture(area);
    }

    private static void EndTerrainSelection(CopyEntityInputControllerBase __instance)
    {
        if (s_selectionTool?.Owner != __instance) return;
        s_selectionTool.Dispose();
        s_selectionTool = null;
    }

    // Only read live designations in synchronized selection or on the simulation thread.
    private static TerrainDesignationSample? ReadOrdinaryDesignation(Tile2i origin)
    {
        var live = s_desigManager!.GetDesignationAt(origin).ValueOrNull;
        if (live == null || IsAgriculturalWork(live)) return null;
        return NativeSample(live);
    }

    private static TerrainDesignationSample? NativeSample(TerrainDesignation live)
    {
        var origin = live.OriginTileCoord;
        TerrainDesignationKind kind;
        if (live.Prototype == s_miningProto) kind = TerrainDesignationKind.Mining;
        else if (live.Prototype == s_dumpingProto) kind = TerrainDesignationKind.Dumping;
        else if (live.Prototype == s_levelingProto) kind = TerrainDesignationKind.Leveling;
        else return null;
        var data = live.Data;
        return new TerrainDesignationSample(origin.X, origin.Y, kind,
            (data.OriginTargetHeight.Value, data.PlusXTargetHeight.Value,
                data.PlusXyTargetHeight.Value, data.PlusYTargetHeight.Value));
    }

    private sealed partial class TerrainSelectionTool : IDisposable
    {
        internal readonly CopyEntityInputControllerBase Owner;
        private readonly TerrainSelection m_selection;
        private readonly Action<TerrainDesignationPattern?>? m_blueprint;
        private readonly AreaSelectionTool m_area;
        private readonly IActivator m_overlay;
        private readonly IActivator m_grid;
        private readonly TerrainDesignationsRenderer m_renderer;
        private readonly TerrainDesignationProto m_highlight;
        private Dictionary<Tile2i, TerrainDesignationSample>? m_snapshot;
        private readonly Func<Tile2i, TerrainDesignationSample?> m_readCached;
        private readonly Row m_mode = new();
        private readonly Row m_filters = new();
        private readonly ButtonIcon m_terrain;
        private readonly Label m_count = new();
        private RectangleTerrainArea2i? m_completed;
        private bool m_dispatchingNative;
        private bool m_tryInstant;
        private readonly Tile2i? m_instantTile;
        private bool m_disposed;
        private long m_revision;
        private Dictionary<Tile2i, int>? m_intents;
        private int m_displayedCount = -1;
        internal bool IsTerrain { get; private set; }
        internal bool OwnsInput => IsTerrain || m_completed.HasValue;
        private bool Selecting => !m_disposed && !Owner.EntityPlacer.IsActive && Owner.FilterToolbox.Value.IsVisible()
            && !(Owner is CutPasteEntityInputController cut && (cut.m_performCut || cut.m_pendingCutCmd.HasValue));

        internal TerrainSelectionTool(CopyEntityInputControllerBase owner, HudStateManager hud, bool instant, Tile2i? hoveredTile)
        {
            Owner = owner;
            bool cut = owner is CutPasteEntityInputController;
            m_blueprint = cut ? null : s_beginBlueprintCapture;
            m_selection = m_blueprint == null ? new TerrainSelection(hud, cut) : new TerrainSelection(hud, "BlueprintCapture");
            m_selection.HighlightChanged += Highlight;
            m_readCached = tile => m_snapshot!.TryGetValue(tile, out var sample) ? sample : null;
            var context = owner.Context;
            var native = owner.m_areaSelectionTool;
            // Separate callbacks are essential. Even an empty native selection
            // can call OnEntitiesSelected and schedule a building cut.
            m_area = new AreaSelectionTool(context.CameraController, context.GameLoopEvents,
                context.ShortcutsManager, native.TerrainCursor, native.m_terrainOutlineRenderer,
                (_, _) => { }, (area, _) => Complete(area), Exit, new Action(CancelDrag));
            m_area.SetEdgeSizeLimit(native.MaxEdgeSize);
            var color = cut ? new ColorRgba(255, 164, 47, 235) : new ColorRgba(58, 232, 161, 235);
            m_area.SetLeftClickColor(color);
            m_highlight = CreateFarmlandPreviewProto("AutoTerrainDesignations.SelectionPreview", color);
            m_renderer = context.TerrainDesignationsRenderer;
            m_overlay = m_renderer.CreateActivator();
            m_grid = context.TerrainRenderer.CreateGridLinesActivator();

            var box = owner.FilterToolbox.Value;
            m_mode.Class(Cls.toggleButtonGroupRow).AlignItemsCenter().MarginLeft(2.pt());
            m_terrain = m_mode.AddAndReturn(new ButtonIcon(Button.ToggleGroup, UiAssets.EntityIcons.Designation_png));
            m_terrain.IconSize(26).PaddingTopBottom(2.pt()).PaddingLeftRight(1.pt())
                .Tooltip(AtdLocalization.SelectionTerrainOnly.AsFormatted)
                .OnClick(() => SelectMode(!IsTerrain, remember: true));
            m_filters.AlignItemsCenter();
            m_filters.Add(BuildFilters(m_selection, makeTall: true));
            box.Body.Add(m_filters);
            box.Body.Add(m_count.MarginLeft(2.pt()));
            // The toolbox is right-aligned. Let filters and counts grow to the left of the toggle.
            box.Body.Add(m_mode);
            SetCount(0);
            m_mode.Visible(m_blueprint == null);
            SelectMode(m_blueprint != null || m_selection.PreferTerrain);
            // The previous tool supplies a cursor, never a capture mode.
            m_instantTile = hoveredTile;
            m_tryInstant = instant && !IsTerrain && Owner.m_isFirstUpdate;
            if (IsTerrain && hoveredTile is { } tile)
                Complete(TerrainSelection.Align(new RectangleTerrainArea2i(tile, RelTile2i.Zero)));
            m_overlay.Activate();
            context.GameLoopEvents.SyncUpdate.AddNonSaveable(this, Sync);
            context.GameLoopEvents.InputUpdateEnd.AddNonSaveable(this, UpdateFrame);
        }

        internal static (string Icon, LocStrFormatted Title) FilterInfo(TerrainDesignationKind kind) => kind switch
        {
            TerrainDesignationKind.Mining => (UiAssets.General.MineFlat128_png, Tr.Designation__Mining.AsFormatted),
            TerrainDesignationKind.Dumping => (UiAssets.General.DumpFlat128_png, Tr.Designation__Dumping.AsFormatted),
            TerrainDesignationKind.Leveling => (UiAssets.General.PlatformFlat128_png, Tr.Designation__Leveling.AsFormatted),
            TerrainDesignationKind.Farmland => (FarmlandToolIcon, AtdLocalization.FarmlandToolTitle.AsFormatted),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        internal static Row BuildFilters(TerrainSelection filters, bool makeTall, Action? changed = null)
        {
            var buttons = new Row().Class(Cls.toggleButtonGroupRow);
            var padding = makeTall ? 2.pt() : 1.pt();
            foreach (TerrainDesignationKind kind in Enum.GetValues(typeof(TerrainDesignationKind)))
            {
                var (icon, _) = FilterInfo(kind);
                var tooltip = kind switch
                {
                    TerrainDesignationKind.Mining => AtdLocalization.SelectionIgnoreMining,
                    TerrainDesignationKind.Dumping => AtdLocalization.SelectionIgnoreDumping,
                    TerrainDesignationKind.Leveling => AtdLocalization.SelectionIgnoreLeveling,
                    TerrainDesignationKind.Farmland => AtdLocalization.SelectionIgnoreFarmland,
                    _ => throw new ArgumentOutOfRangeException(nameof(kind))
                };
                var button = new ButtonIcon(Button.ToggleGroupDanger, icon);
                button.IconSize(26).PaddingTopBottom(padding).PaddingLeftRight(1.pt()).Tooltip(tooltip.AsFormatted)
                    .Selected(!filters[kind]).OnClick(() =>
                    {
                        filters[kind] = !filters[kind];
                        button.Selected(!filters[kind]);
                        changed?.Invoke();
                    });
                buttons.Add(button);
            }
            return buttons;
        }

        private void SelectMode(bool terrain, bool remember = false)
        {
            if (m_completed.HasValue || !Selecting) return;
            if (remember) m_selection.RememberMode(terrain);
            m_terrain.Selected(terrain);
            m_terrain.IconTint(terrain ? Theme.PositiveColor : null);
            Owner.FilterToolbox.Value.m_groupRow.Visible(!terrain);
            m_filters.Visible(terrain);
            m_count.Visible(terrain || m_displayedCount > 0);
            if (terrain == IsTerrain) return;
            IsTerrain = terrain;
            m_grid.SetActive(terrain);
            m_tryInstant = false;
            m_area.Deactivate();
            CancelDrag();
            Owner.m_isFirstUpdate = false;
            Owner.m_areaSelectionTool.Deactivate();
            Owner.m_toToggle = Option.None;
            Owner.m_hoveredEntity = Option.None;
            Owner.m_picker.ClearPicked();
            Owner.clearSelection();
            Owner.Context.TerrainRenderer.DisableSurfaceHighlight();
            Owner.PricePopup.Hide();
        }

        internal bool InputUpdate()
        {
            var keys = Owner.Context.ShortcutsManager;
            if (keys.IsSecondaryActionUp || m_blueprint != null && UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.Escape))
            {
                Exit();
                return true;
            }
            if (m_area.IsActive || m_completed.HasValue) return true;
            if (!keys.IsPrimaryActionDown || !m_area.TerrainCursor.HasValue
                || EventSystem.current.IsPointerOverGameObject()) return false;
            BeginDrag();
            return true;
        }

        private void BeginDrag()
        {
            // Mouse-down starts in the hovered cell. Keep its slot until the
            // area tool supplies the first rectangle at the end of this frame.
            m_area.Activate(additionMode: true, areaPreprocessor: TerrainSelection.Align);
        }

        private void Exit()
        {
            Owner.InputManager.DeactivateController(Owner);
            m_blueprint?.Invoke(null);
        }

        private void CancelDrag()
        {
            m_completed = null;
            ClearHighlights();
        }

        // The last cursor movement and mouse-up can arrive in one input
        // frame. Read that final rectangle again in the synchronized phase.
        private void Complete(RectangleTerrainArea2i area)
        {
            if (!area.IsEmpty) m_completed = area;
        }

        private bool HasNativeSelection()
        {
            if (Owner.m_selectedPartialTransports.IsNotEmpty || Owner.m_selectedSurfaces.IsNotEmpty
                || Owner.m_selectedDecals.IsNotEmpty) return true;
            foreach (var entity in Owner.m_selectedEntities)
                if (Owner is CutPasteEntityInputController || !entity.Prototype.CannotBeBuiltByPlayer) return true;
            return false;
        }

        internal bool AllowNativeCapture(RectangleTerrainArea2i area)
        {
            if (m_dispatchingNative || !Selecting) return true;
            var native = Owner.m_areaSelectionTool;
            if (!native.m_selectionChanged && HasNativeSelection()) return true;

            // Mouse-up may precede the native selection callback, or arrive
            // with a new endpoint. Preserve the unsnapped building rectangle.
            if (area.IsEmpty)
            {
                if (!native.m_startTile.HasValue) return false;
                area = new RectangleTerrainArea2i(native.m_startTile.Value, RelTile2i.One);
            }
            Complete(area);
            return false;
        }

        private bool FinishNativeSelection(RectangleTerrainArea2i area)
        {
            var native = Owner.m_areaSelectionTool;
            native.m_onSelectionChangedSync(area, true);
            if (!HasNativeSelection())
            {
                Owner.clearSelection();
                return false;
            }
            ClearHighlights();
            m_dispatchingNative = true;
            try { native.m_onSelectionDone(area, true); }
            finally { m_dispatchingNative = false; }
            return true;
        }

        private void Sync(GameTime time)
        {
            if (!Selecting) return;
            if (m_completed is { } area)
            {
                m_completed = null;
                if (!IsTerrain && FinishNativeSelection(area)) return;
                m_selection.Refresh(area, s_farmlandIntent, ReadOrdinaryDesignation);
                SetCount(m_selection.Cells.Count);
                CaptureSelection();
                if (m_disposed) return;
            }
            SyncSnapshot();
        }

        // The simulation may already be running again during InputUpdateEnd.
        // Only copy value samples here, while live designations are stable.
        private void SyncSnapshot()
        {
            long revision = CurrentTerrainDesignationRevision;
            long changed = revision - m_revision;
            if (m_snapshot == null || m_intents != s_farmlandSnapshot || changed > s_terrainDesignationMutationJournalCount)
            {
                var designations = s_desigManager!.Designations;
                m_snapshot ??= new Dictionary<Tile2i, TerrainDesignationSample>(designations.Count + s_farmlandSnapshot.Count);
                m_snapshot.Clear();
                foreach (var live in designations)
                    if (NativeSample(live) is { } sample && !IsAgriculturalWork(live))
                        m_snapshot[live.OriginTileCoord] = sample;
                m_intents = s_farmlandSnapshot;
                foreach (var pair in m_intents)
                {
                    int h = pair.Value;
                    m_snapshot[pair.Key] = new TerrainDesignationSample(pair.Key.X, pair.Key.Y,
                        TerrainDesignationKind.Farmland, (h, h, h, h));
                }
                m_selection.InvalidatePreview();
            }
            else
            {
                // Replay just the changed origins while the journal still
                // covers this snapshot. Farmland wins over preparation work.
                int index = s_terrainDesignationMutationJournalNext;
                for (int i = 0; i < changed; i++)
                {
                    if (--index < 0) index = s_terrainDesignationMutationJournal.Length - 1;
                    var tile = s_terrainDesignationMutationJournal[index].Origin;
                    if (m_intents.ContainsKey(tile)) continue;
                    var sample = ReadOrdinaryDesignation(tile);
                    if (sample.HasValue) m_snapshot[tile] = sample.Value;
                    else m_snapshot.Remove(tile);
                    m_selection.UpdatePreviewCell(tile, sample);
                }
            }
            m_revision = revision;
        }

        // Run after vanilla has updated the cursor, applied its selection
        // budget and aligned the rectangle, including on the mouse-up frame.
        private void UpdateFrame()
        {
            if (m_disposed) return;
            if (!Selecting)
            {
                m_tryInstant = false;
                ClearHighlights();
                m_overlay.DeactivateIfActive();
                return;
            }
            m_overlay.ActivateIfNotActive();
            var cursor = m_area.TerrainCursor;
            var drag = IsTerrain ? m_area : Owner.m_areaSelectionTool;
            if (m_tryInstant && !Owner.m_isFirstUpdate)
            {
                // Give the native picker its normal first update before
                // falling back at the cursor. Toolbar clicks never request this.
                m_tryInstant = false;
                if (!drag.IsActive && !Owner.m_hoveredEntity.HasValue && (m_instantTile.HasValue || cursor.HasValue)
                    && !EventSystem.current.IsPointerOverGameObject())
                    Complete(new RectangleTerrainArea2i(m_instantTile ?? cursor.Tile2iClampedToLimits, RelTile2i.One));
            }
            if (m_snapshot == null) return;
            if (!IsTerrain && (HasNativeSelection() || Owner.m_toToggle.HasValue || Owner.m_hoveredEntity.HasValue))
            {
                ClearHighlights();
                return;
            }
            if (m_completed is { } completed)
            {
                PreviewArea(completed);
                return;
            }
            if (drag.IsActive)
            {
                if (!drag.m_terrainArea.IsEmpty || drag.m_startTile.HasValue) PreviewArea(drag.m_terrainArea);
                return;
            }
            if (!cursor.HasValue || EventSystem.current.IsPointerOverGameObject())
            {
                ClearHighlights();
                return;
            }
            PreviewArea(new RectangleTerrainArea2i(cursor.Tile2iClampedToLimits, RelTile2i.Zero));
        }

        private void PreviewArea(RectangleTerrainArea2i area)
        {
            m_selection.Preview(area, m_readCached);
            SetCount(m_selection.Cells.Count);
        }

        private void CaptureSelection()
        {
            // Empty and filtered-out instant actions leave this selector open.
            if (m_selection.Cells.Count == 0 || s_clipboard is not { } clipboard) return;
            try
            {
                if (Owner is CutPasteEntityInputController)
                {
                    if (TerrainCut.Capture(m_selection.Cells.Values) is { } cut) clipboard.Cut(cut);
                }
                else if (m_selection.Capture() is { } pattern)
                {
                    if (m_blueprint == null) clipboard.Copy(pattern);
                    else
                    {
                        Owner.InputManager.DeactivateController(Owner);
                        m_blueprint(pattern);
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or OverflowException)
            {
                s_log.Exception(ex, "TerrainSelection.Capture");
            }
        }

        private void Highlight(Tile2i tile, TerrainDesignationSample? sample)
        {
            if (sample.HasValue) m_renderer.AddOrUpdatePreviewDesignation(m_highlight, sample.Value.ToDesignationData());
            else m_renderer.RemovePreviewDesignation(tile);
        }

        private void SetCount(int count)
        {
            if (m_displayedCount == count) return;
            m_count.Visible(IsTerrain || count > 0);
            m_count.Value(string.Format(AtdLocalization.SelectionCount.TranslatedString, count).AsLoc());
            m_displayedCount = count;
        }

        private void ClearHighlights()
        {
            m_selection.Clear();
            SetCount(0);
        }

        public void Dispose()
        {
            if (m_disposed) return;
            m_disposed = true;
            IsTerrain = false;
            Owner.Context.GameLoopEvents.SyncUpdate.RemoveNonSaveable(this, Sync);
            Owner.Context.GameLoopEvents.InputUpdateEnd.RemoveNonSaveable(this, UpdateFrame);
            m_intents = null;
            m_snapshot = null;
            m_area.Deactivate();
            CancelDrag();
            m_overlay.DeactivateIfActive();
            m_grid.DeactivateIfActive();
            Owner.FilterToolbox.Value.m_groupRow.Show();
            m_count.RemoveFromHierarchy();
            m_filters.RemoveFromHierarchy();
            m_mode.RemoveFromHierarchy();
        }
    }
}
