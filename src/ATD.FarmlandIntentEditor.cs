// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Linq;
using CoI.AutoHelpers.InputControl;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Factory.Lifts;
using Mafi.Core.GameLoop;
using Mafi.Core.Prototypes;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.Audio;
using Mafi.Unity.InputControl;
using Mafi.Unity.Mine;
using Mafi.Unity.Terrain;
using Mafi.Unity.Ui;
using Mafi.Unity.Ui.Controllers.Designations;
using Mafi.Unity.Ui.Controllers.LayoutEntityPlacing;
using Mafi.Unity.Ui.Controllers.Trains;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.Ui.Library;
using Mafi.Unity.UiStatic.Controllers;
using Mafi.Unity.UiStatic.Toolbar;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.UiToolkit.Library.FloatingPanel;
using Mafi.Unity.Utils;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static FarmlandDesignationTool? s_farmlandTool;

    internal static bool IsFarmlandToolAvailable => s_farmlandTool?.IsVisible == true;

    internal static void ToggleFarmlandTool() => s_farmlandTool?.Toggle();

    // Vanilla clamps the cursor displacement before snapping either end to the grid.
    private static Tile2i GetFarmlandPaintEnd(Tile2i start, Tile2i cursor)
    {
        int limit = TerrainDesignationController.MAX_AREA_SIZE_ADD.Value;
        return SnapToDesignationGrid(start + (cursor - start).Clamp(-limit, limit));
    }

    internal static Func<Option<UiComponent>> CreateFarmlandToolTooltip()
    {
        var shortcut = CustomKeybindsInjector.GetHandle(nameof(AutoTerrainDesignationsMod.FarmlandDesignationTool));
        var key = new KeyUi(string.Empty);
        var row = new Row().Gap(2.pt()).AlignItemsCenter();
        row.Add(new Label(AtdLocalization.FarmlandToolTitle.AsFormatted), key);
        return () =>
        {
            string binding = shortcut.Current.ToNiceString();
            key.Value(binding.AsLoc());
            key.Visible(binding.Length > 0);
            return row;
        };
    }

    internal static void RegisterDesignationTools(DependencyResolver resolver)
    {
        if (!resolver.TryResolve(out UiContext context)) return;
        s_removalHint = new RemovalHint(context);
        if (resolver.TryResolve(out ToolbarHud toolbar)
            && resolver.TryResolve(out NewInstanceOf<TerrainCursor> cursor)
            && resolver.TryResolve(out NewInstanceOf<TerrainAreaOutlineRenderer> outline)
            && resolver.TryResolve(out TowerAreasRenderer towerAreas)
            && resolver.TryResolve(out DesignationControllerCursors cursors)
            && context.ProtosDb.TryGetProto(IdsCore.Technology.TerrainLeveling, out Proto technology))
        {
            s_farmlandTool = new FarmlandDesignationTool(toolbar, context, cursor.Instance,
                outline.Instance, towerAreas, cursors, technology);
        }
    }

    private static void ResetFarmlandEditor()
    {
        s_farmlandTool?.Dispose();
        s_farmlandTool = null;
        s_farmlandRemovalPreviewController = null;
        s_filteredController = null;
        s_filteredRemoval = null;
        s_removalHint?.RemoveFromHierarchy();
        s_removalHint = null;
    }

    private sealed class FarmlandDesignationTool : IToolbarItemController, IDisposable
    {
        private readonly UiContext m_context;
        private readonly TerrainCursor m_cursor;
        private FilteredRemoval? m_filteredRemoval;
        private Tile2i? m_removalEnd;
        private readonly TerrainAreaOutlineRenderer m_outline;
        private readonly IActivator m_overlay;
        private readonly DesignationControllerCursors m_cursors;
        private readonly Proto m_technology;
        private readonly Toolbox m_toolbox;
        private readonly Func<bool> m_toggleShortcut;
        private readonly Set<TerrainDesignation> m_selectedForRemoval = new();
        private bool m_active;
        private int m_heightBias;
        private Tile2i? m_dragOrigin;
        private int? m_dragBaseHeight;

        public FarmlandDesignationTool(ToolbarHud toolbar, UiContext context, TerrainCursor cursor,
            TerrainAreaOutlineRenderer outline, TowerAreasRenderer towerAreas,
            DesignationControllerCursors cursors, Proto technology)
        {
            m_context = context;
            m_cursor = cursor;
            m_outline = outline;
            m_overlay = towerAreas.CreateCombinedActivatorWithTerrainDesignatorsAndGrid();
            m_cursors = cursors;
            m_technology = technology;
            m_toolbox = toolbar.CreateToolbox();
            m_toolbox.AddEntry("+1".AsLoc(), Shortcuts.RaiseUp, () => ChangeHeight(1));
            m_toolbox.AddEntry("-1".AsLoc(), Shortcuts.LowerDown, () => ChangeHeight(-1));

            RefreshVisibility();
            context.UnlockedProtosDbForUi.OnUnlockedSetChangedForUi += RefreshVisibility;
            toolbar.AddMainMenuButton(AtdLocalization.FarmlandToolTitle.AsFormatted, this, FarmlandToolIcon, 311f)
                .Floater(CreateFarmlandToolTooltip());
            m_toggleShortcut = TryToggleFromShortcut;
            context.InputMgr.RegisterGlobalShortcut(
                CustomKeybindsInjector.GetHandle(nameof(AutoTerrainDesignationsMod.FarmlandDesignationTool)),
                m_toggleShortcut);
        }

        public ControllerConfig Config => ControllerConfig.Tool;
        public bool IsActive => m_active;
        internal TerrainCursor Cursor => m_cursor;
        public bool IsVisible { get; private set; }
        public bool DeactivateShortcutsIfNotVisible => true;
        public event Action<IToolbarItemController>? VisibilityChanged;

        public void Toggle()
        {
            if (IsVisible)
                m_context.InputMgr.ToggleController(this);
        }

        private bool TryToggleFromShortcut()
        {
            if (!IsVisible || m_context.InputMgr.ActiveControllers.Any(controller =>
                controller.Config.BlockShortcuts
                || controller is TrainTrackBuildController
                || (controller is StaticEntityMassPlacer placer
                    && placer.m_entityPreviews.Count == 1
                    && placer.m_entityPreviews[0].Key.EntityProto is LiftProto)))
                return false;

            Toggle();
            return true;
        }

        public void RefreshVisibility()
        {
            bool available = s_farmlandEnabled && m_context.UnlockedProtosDbForUi.IsUnlocked(m_technology);
            if (IsVisible == available)
                return;
            IsVisible = available;
            VisibilityChanged?.Invoke(this);
        }

        public void Activate()
        {
            if (m_active || !IsVisible)
                return;
            m_active = true;
            m_context.GameLoopEvents.SyncUpdate.AddNonSaveable(this, SyncRemoval);
            m_heightBias = 0;
            m_cursor.SetOceanIntersection(enabled: false);
            m_cursor.Activate();
            m_overlay.Activate();
            m_toolbox.Show();
            m_cursors.ShowCursorFor(AreaMode.Flat);
        }

        public void Deactivate()
        {
            if (!m_active)
                return;
            m_active = false;
            m_context.GameLoopEvents.SyncUpdate.RemoveNonSaveable(this, SyncRemoval);
            FinishDrag();
            HidePreview();
            m_toolbox.Hide();
            m_cursors.ClearCursors();
            m_cursor.Deactivate();
            m_overlay.Deactivate();
        }

        public void Dispose()
        {
            if (m_active)
                m_context.InputMgr.DeactivateController(this);
            RefreshVisibility();
            m_context.UnlockedProtosDbForUi.OnUnlockedSetChangedForUi -= RefreshVisibility;
            m_context.InputMgr.RemoveGlobalShortcut(m_toggleShortcut);
            m_toolbox.RemoveFromHierarchy();
        }

        private void ChangeHeight(int adjustment)
        {
            m_heightBias += adjustment;
            m_context.UiSounds.Play(adjustment > 0 ? UiSound.Up : UiSound.Down);
        }

        private int TargetHeight(int surfaceHeight) =>
            (int)Math.Max(s_minFarmlandTarget, Math.Min(s_maxFarmlandTarget, (long)surfaceHeight + m_heightBias));

        private void FinishDrag()
        {
            m_filteredRemoval?.Hide(s_desigRenderer);
            m_filteredRemoval = null;
            m_removalEnd = null;
            ClearRemovalHighlights();
            m_dragOrigin = null;
            m_dragBaseHeight = null;
            m_context.CameraController.SetIgnoreRightClickCapture(false);
        }

        private void HidePreview()
        {
            m_filteredRemoval?.Hide(s_desigRenderer);
            m_removalEnd = null;
            ClearRemovalHighlights();
            ClearFarmlandBrushPreview();
            m_outline.Hide();
        }

        private void ClearRemovalHighlights()
        {
            if (s_desigRenderer is { IsActive: true } renderer)
                foreach (var designation in m_selectedForRemoval)
                    renderer.HideRemovalImmediate(designation.OriginTileCoord);
            m_selectedForRemoval.Clear();
        }

        private void SyncRemoval(GameTime time)
        {
            if (m_filteredRemoval != null && m_dragOrigin is Tile2i start && m_removalEnd is Tile2i end
                && s_desigManager is { } manager && s_desigRenderer is { IsActive: true } renderer)
                m_filteredRemoval.Preview(manager, renderer, start, end);
        }

        public bool InputUpdate()
        {
            if (!m_active || !IsVisible || Input.GetKeyDown(KeyCode.Escape))
            {
                m_context.InputMgr.DeactivateController(this);
                return true;
            }

            var shortcuts = m_context.ShortcutsManager;
            if (shortcuts.IsDown(Shortcuts.RaiseUp))
                ChangeHeight(1);
            if (shortcuts.IsDown(Shortcuts.LowerDown))
                ChangeHeight(-1);

            bool release = m_dragBaseHeight.HasValue
                ? shortcuts.IsPrimaryActionUp : shortcuts.IsUp(Shortcuts.ClearDesignation);
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (!m_cursor.HasValue || overUi)
            {
                if (release)
                    FinishDrag();
                HidePreview();
                return false;
            }

            Tile2i cursor = m_cursor.Tile2iClampedToLimits;
            Tile2i end = m_dragBaseHeight.HasValue && m_dragOrigin is Tile2i dragStart
                ? GetFarmlandPaintEnd(dragStart, cursor) : SnapToDesignationGrid(cursor);
            bool clearing = m_dragOrigin.HasValue && !m_dragBaseHeight.HasValue;
            bool beginClear = !m_dragOrigin.HasValue && shortcuts.IsDown(Shortcuts.ClearDesignation);
            if (!clearing && !beginClear && !IsFarmlandOriginValid(end))
            {
                if (release)
                    FinishDrag();
                HidePreview();
                return false;
            }

            int surfaceHeight = GetSurfaceHeight(m_cursor.TerrainManager, SnapToDesignationGrid(cursor));
            if (beginClear)
            {
                m_dragOrigin = cursor;
                if (CaptureRemovalFilter(shortcuts, RemovalType.Farmland) is { } filter)
                    m_filteredRemoval = new FilteredRemoval(filter);
                clearing = true;
            }
            if (!m_dragOrigin.HasValue)
            {
                if (shortcuts.IsPrimaryActionDown)
                {
                    m_dragOrigin = cursor;
                    m_dragBaseHeight = surfaceHeight;
                }
            }
            else if (release)
            {
                Tile2i start = m_dragOrigin.Value;
                if (clearing && s_desigManager is { } manager)
                {
                    Tile2i removalEnd = GetDesignationRemovalEnd(start, cursor);
                    var scheduled = m_filteredRemoval?.Submit(m_context.InputScheduler)
                        ?? ScheduleSharedDesignationRemoval(m_context.InputScheduler,
                            manager.SelectDesignationsInArea(start, removalEnd).Select(designation => designation.OriginTileCoord),
                            GetFarmlandRemovalCells(start, removalEnd).Select(cell => cell.Origin));
                    if (scheduled.HasValue)
                        m_context.UiSounds.Play(UiSound.DesignationRemove);
                    else if (m_filteredRemoval == null && start == cursor)
                    {
                        m_context.InputMgr.DeactivateController(this);
                        return true;
                    }
                    else
                        m_context.UiSounds.Play(UiSound.InvalidOp);
                }
                else if (m_dragBaseHeight is int baseHeight)
                {
                    start = SnapToDesignationGrid(start);
                    Log.Info("[ATD Farmland Intent] " + QueueFarmlandIntent(start.X, start.Y, end.X, end.Y, TargetHeight(baseHeight)));
                }
                FinishDrag();
                end = SnapToDesignationGrid(cursor);
            }

            m_context.CameraController.SetIgnoreRightClickCapture(m_dragOrigin.HasValue);
            Tile2i anchor = m_dragOrigin ?? end;
            clearing = m_dragOrigin.HasValue && !m_dragBaseHeight.HasValue;
            if (clearing)
            {
                Tile2i removalEnd = GetDesignationRemovalEnd(anchor, cursor);
                if (m_filteredRemoval != null)
                    m_removalEnd = removalEnd;
                else
                {
                    if (s_desigManager is { } manager && s_desigRenderer is { IsActive: true } renderer)
                        manager.UpdateSelectedDesignationsInArea(anchor, removalEnd,
                            designation => renderer.ShowRemovalImmediate(designation.OriginTileCoord),
                            designation => renderer.HideRemovalImmediate(designation.OriginTileCoord),
                            _ => true, m_selectedForRemoval);
                    DrawFarmlandRemovalPreview(anchor, removalEnd);
                }
                m_outline.SetArea(RectangleTerrainArea2i.FromTwoPositions(anchor, removalEnd), TerrainDesignationController.REMOVE_AREA_COLOR);
                m_outline.Show();
            }
            else if (!IsFarmlandOriginValid(end))
                HidePreview();
            else
            {
                m_outline.Hide();
                DrawFarmlandBrushPreview(SnapToDesignationGrid(anchor), end, TargetHeight(m_dragBaseHeight ?? surfaceHeight));
            }
            if (clearing)
                m_cursors.ShowClearDesignationCursor();
            else
                m_cursors.ShowCursorFor(AreaMode.Flat);
            return m_dragOrigin.HasValue || release;
        }
    }
}
