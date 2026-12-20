// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Mafi;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core.Input;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity.InputControl;
using Mafi.Unity.Terrain.Designation;
using Mafi.Unity.Ui;
using Mafi.Unity.Ui.Controllers.Designations;
using Mafi.Unity.UiStatic;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UIElements;
using UiAssets = Mafi.Unity.Assets.Unity.UserInterface;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private enum RemovalType { Any, Mining, Dumping, Leveling, Farmland, Forestry, Unknown }

    private static RemovalType RemovalTool(TerrainDesignationProto proto) => proto.Id.Value switch
    {
        "MiningDesignator" => RemovalType.Mining,
        "DumpingDesignator" => RemovalType.Dumping,
        "LevelDesignator" => RemovalType.Leveling,
        "ForestryDesignator" => RemovalType.Forestry,
        _ => RemovalType.Unknown
    };

    // The alternate vanilla clear binding is Ctrl + left click. Only the button
    // that started the gesture determines whether Ctrl acts as a filter.
    private static RemovalFilter? CaptureRemovalFilter(ShortcutsManager shortcuts, RemovalType tool) =>
        CaptureRemovalFilter(shortcuts.m_keyDown, shortcuts.m_modifiersOn, tool);

    private static RemovalFilter? CaptureRemovalFilter(KeyCode button, KbModifiers modifiers, RemovalType tool)
    {
        if (button != KeyCode.Mouse1) return null;
        bool completed = (modifiers & KbModifiers.Shift) != 0;
        bool matching = (modifiers & KbModifiers.Ctrl) != 0;
        return completed || matching ? new RemovalFilter(matching ? tool : RemovalType.Any, completed) : null;
    }

    private sealed class RemovalFilter(RemovalType type, bool completed)
    {
        internal bool CompletedOnly => completed;
        internal string? TypeIcon => type switch
        {
            RemovalType.Any => null,
            RemovalType.Mining => UiAssets.General.MineFlat128_png,
            RemovalType.Dumping => UiAssets.General.DumpFlat128_png,
            RemovalType.Leveling => UiAssets.General.PlatformFlat128_png,
            RemovalType.Farmland => FarmlandToolIcon,
            RemovalType.Forestry => UiAssets.Toolbar.Forestry_svg,
            _ => UiAssets.General.QuestionMark_svg
        };

        // Called only during synchronized preview or command execution. A
        // temporary leveling/dumping order is part of the farm that owns it.
        internal bool Allows(TerrainDesignationsManager manager, Tile2i origin, TerrainDesignation? live,
            bool preview)
        {
            bool farmWork = live != null && IsAgriculturalWork(live);
            if (s_farmlandEnabled && s_farmlandIntent.TryGetValue(origin, out int height))
            {
                // A native command deletes everything at an origin. Never erase
                // unrelated work that has since blocked this painted cell.
                if (live != null && !farmWork || type is not (RemovalType.Any or RemovalType.Farmland))
                    return false;
                if (!completed) return true;
                foreach (var batch in s_pendingFarmlandPlacements)
                    if (batch.RequiredFarmland!.ContainsKey(origin)) return false;
                return preview
                    ? s_readyFarmlandSnapshot.TryGetValue(origin, out int ready) && ready == height
                    : IsFarmlandReady(origin, height, manager);
            }
            if (live == null) return false;
            if (farmWork) return type == RemovalType.Farmland && !completed;
            var actual = RemovalTool(live.Prototype);
            return actual != RemovalType.Unknown && (type == RemovalType.Any || type == actual)
                && (!completed || actual != RemovalType.Forestry && live.IsFulfilled);
        }
    }

    // Keep the command vanilla and its guard transient. A previously completed
    // tile can reopen or become part of a queued farm before simulation runs.
    private static readonly ConditionalWeakTable<RemoveDesignationsCmd, RemovalFilter> s_removalGuards = new();

    private static bool RecheckRemoval(TerrainDesignationsManager manager, RemoveDesignationsCmd command)
    {
        if (!s_removalGuards.TryGetValue(command, out var filter)) return true;
        var valid = new List<Tile2i>(command.Origins.Length);
        foreach (var origin in command.Origins)
            if (filter.Allows(manager, origin, manager.GetDesignationAt(origin).ValueOrNull, preview: false))
                valid.Add(origin);
        if (valid.Count == command.Origins.Length) return true;

        // Only the reduced command may trigger native removal and farm cancellation.
        if (valid.Count > 0)
            ((IAction<RemoveDesignationsCmd>)manager).Invoke(new RemoveDesignationsCmd(valid.ToImmutableArray()));
        command.SetResultSuccess(ImmutableArray<Tile2i>.Empty);
        return false;
    }

    private static RemovalHint? s_removalHint;

    // The game draws the 32px clear cursor itself. Only the modifiers belong in the UI.
    private sealed class RemovalHint : Row
    {
        private const float CursorSize = 32f, TypeSize = 18f, CheckSize = 16f, Gap = 3f;
        private readonly UiContext m_context;
        private readonly float m_pixel = 1f / UiScaleHelper.GetCurrentScaleFloat();
        private readonly Icon m_type = new();
        private readonly Icon m_typeShadow = new();
        private readonly Row m_typeSlot;
        private readonly Row m_checkSlot;
        private RemovalFilter? m_filter;
        private float m_width;

        internal RemovalHint(UiContext context)
        {
            m_context = context;
            RootElement.style.position = Position.Absolute;
            this.AlignItemsCenter().Height((TypeSize * m_pixel).px());
            m_typeSlot = AddGlyph(m_type.NoTint(), m_typeShadow, TypeSize);
            const string check = UiAssets.General.Checkmark_v2_svg;
            m_checkSlot = AddGlyph(new Icon(check).Color(Theme.PositiveColor), new Icon(check), CheckSize);
            this.IgnoreInputPicking(recursive: true);
            Schedule.Execute(FollowCursor).Every(5L);
        }

        private Row AddGlyph(Icon glyph, Icon shadow, float size)
        {
            var side = (size * m_pixel).px();
            var slot = new Row().Size(side);
            shadow.RootElement.style.position = Position.Absolute;
            shadow.RootElement.style.left = shadow.RootElement.style.top = m_pixel;
            slot.Add(shadow.Size(side).Color(new ColorRgba(0, 0, 0, 190)));
            slot.Add(glyph.Size(side));
            Add(slot);
            return slot;
        }

        internal void ShowFor(RemovalFilter filter)
        {
            // The filter stays fixed for a drag, even if the pointer leaves the map.
            if (m_filter != filter)
            {
                m_filter = filter;
                var path = filter.TypeIcon;
                if (path != null)
                {
                    m_type.Value(path);
                    m_typeShadow.Value(path);
                }
                float gap = path != null && filter.CompletedOnly ? Gap : 0f;
                m_typeSlot.Visible(path != null);
                m_checkSlot.Visible(filter.CompletedOnly).MarginLeft((gap * m_pixel).px());
                m_width = (path != null ? TypeSize : 0f) + gap + (filter.CompletedOnly ? CheckSize : 0f);
            }
            if (HasParent) return;
            m_context.UiRoot.AddFloatingComponent(this);
            FollowCursor();
        }

        private void FollowCursor()
        {
            if (!HasParent) return;
            bool visible = !m_context.CameraController.IsInFreeLookMode && !EventSystem.current.IsPointerOverGameObject();
            this.Visible(visible);
            if (!visible) return;

            var mouse = RootElement.parent.WorldToLocal(UiScaleHelper.MousePosition);
            var screen = UiScaleHelper.ScreenSize;
            var hotspot = CursorsStyles.Clear.Hotspot;
            float left = mouse.x + (CursorSize - hotspot.x) * m_pixel;
            if (left + m_width * m_pixel > screen.x)
                left = mouse.x - (hotspot.x + m_width) * m_pixel;
            float bottom = mouse.y + (hotspot.y - (CursorSize + TypeSize) / 2f) * m_pixel;
            RootElement.style.left = left;
            RootElement.style.bottom = Mathf.Clamp(bottom, 0f, screen.y - TypeSize * m_pixel);
        }
    }

    private sealed class FilteredRemoval(RemovalFilter filter)
    {
        private readonly List<Tile2i> m_origins = new();
        private HashSet<Tile2i> m_highlights = new();
        private HashSet<Tile2i> m_next = new();

        internal void Preview(TerrainDesignationsManager manager, TerrainDesignationsRenderer renderer,
            Tile2i start, Tile2i end, Predicate<IDesignation>? allowed = null)
        {
            TerrainDesignationsManager.GetCanonicalDesignationRange(start, end, out var min, out var max);
            m_origins.Clear();
            m_next.Clear();
            s_farmlandBrushDesired.Clear();
            foreach (var origin in FarmlandRectangle(min, max))
            {
                var live = manager.GetDesignationAt(origin).ValueOrNull;
                if (live != null && allowed != null && !allowed(live)) continue;
                if (!filter.Allows(manager, origin, live, preview: true)) continue;
                m_origins.Add(origin);
                if (live == null)
                    s_farmlandBrushDesired.Add(origin, s_farmlandIntent[origin]);
                else if (m_next.Add(origin) && !m_highlights.Contains(origin))
                    renderer.ShowRemovalImmediate(origin);
            }
            foreach (var origin in m_highlights)
                if (!m_next.Contains(origin)) renderer.HideRemovalImmediate(origin);
            (m_next, m_highlights) = (m_highlights, m_next);
            UpdateFarmlandBrushPreview(showRemoval: true);
            s_removalHint?.ShowFor(filter);
        }

        internal Option<IInputCommand> Submit(IInputScheduler input)
        {
            if (m_origins.Count == 0) return Option<IInputCommand>.None;
            var command = new RemoveDesignationsCmd(m_origins.ToImmutableArray());
            s_removalGuards.Add(command, filter);
            return input.ScheduleInputCmd(command);
        }

        internal void Hide(TerrainDesignationsRenderer? renderer)
        {
            if (renderer is { IsActive: true })
                foreach (var origin in m_highlights) renderer.HideRemovalImmediate(origin);
            m_highlights.Clear();
            m_origins.Clear();
            ClearFarmlandBrushPreview();
            s_removalHint?.RemoveFromHierarchy();
        }
    }

    private static TerrainDesignationController? s_filteredController;
    private static FilteredRemoval? s_filteredRemoval;

    private static void BeginNativeRemoval(TerrainDesignationController __instance,
        TerrainDesignationController.State? __result)
    {
        if (__result != TerrainDesignationController.State.Undesignation) return;
        var filter = CaptureRemovalFilter(__instance.m_shortcutsManager, RemovalTool(__instance.m_designationProto));
        if (filter == null) return;
        __instance.m_cursorMessage.Hide();
        s_filteredController = __instance;
        s_filteredRemoval = new FilteredRemoval(filter);
    }

    private static bool PreviewFilteredRemoval(TerrainDesignationController __instance)
    {
        if (__instance != s_filteredController || __instance.m_state != TerrainDesignationController.State.Undesignation)
            return true;
        s_filteredRemoval!.Preview(__instance.m_manager, __instance.m_renderer,
            __instance.m_areaStart, __instance.m_areaEnd, __instance.m_isAllowedToRemovePred);
        __instance.m_cursors.ShowClearDesignationCursor();
        return false;
    }

    private static void EndFilteredRemoval(TerrainDesignationController controller)
    {
        if (controller != s_filteredController) return;
        s_filteredRemoval!.Hide(controller.m_renderer);
        s_filteredRemoval = null;
        s_filteredController = null;
    }
}
