// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using AutoTerrainDesignations.Clipboard;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.GameLoop;
using Mafi.Unity;
using Mafi.Unity.Audio;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui.Controllers.LayoutEntityPlacing;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.Utils;
using UnityEngine;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static TerrainClipboard? s_clipboard;

    private static void InitializeTerrainClipboard(DependencyResolver resolver)
    {
        if (resolver.TryResolve(out EntityMassPlacerHistoryController native)
            && resolver.TryResolve(out NewInstanceOf<TerrainCursor> cursor)
            && resolver.TryResolve(out ToolbarHud toolbar))
            s_clipboard = new TerrainClipboard(native, cursor.Instance, toolbar);
    }

    private static void ApplyTerrainClipboardPatches(Harmony harmony)
    {
        HarmonyMethod Hook(string name) => new(typeof(AutoDepthDesignation), name);
        var type = typeof(EntityMassPlacerHistoryController);
        harmony.Patch(AccessTools.Method(type, nameof(EntityMassPlacerHistoryController.AddToHistory)),
            postfix: Hook(nameof(BuildingAdded)));
        harmony.Patch(AccessTools.Method(type, "tryActivate"), prefix: Hook(nameof(TryPasteTerrain)));
        harmony.Patch(AccessTools.Method(type, nameof(EntityMassPlacerHistoryController.TryGoBack)),
            prefix: Hook(nameof(PreviousClipboardEntry)));
        harmony.Patch(AccessTools.Method(type, nameof(EntityMassPlacerHistoryController.TryGoNext)),
            prefix: Hook(nameof(NextClipboardEntry)));
        harmony.Patch(AccessTools.Method(typeof(StaticEntityMassPlacer), nameof(StaticEntityMassPlacer.SetEntitiesFromHistory)),
            prefix: Hook(nameof(RecallBuilding)));
    }

    private static void BuildingAdded(EntityMassPlacerHistoryController __instance, EntityPlacementHistoryEntry __0)
    {
        if (s_clipboard?.Native == __instance) s_clipboard.AddBuilding(__0);
    }

    private static bool TryPasteTerrain(EntityMassPlacerHistoryController __instance, ref bool __result)
    {
        if (s_clipboard?.Native != __instance || !s_clipboard.PasteNewest()) return true;
        __result = true;
        return false;
    }

    private static bool PreviousClipboardEntry(EntityMassPlacerHistoryController __instance, ref int __0,
        ref EntityPlacementHistoryEntry __1, ref bool __result) =>
        BrowseFromBuilding(__instance, false, ref __0, ref __1, ref __result);

    private static bool NextClipboardEntry(EntityMassPlacerHistoryController __instance, ref int __0,
        ref EntityPlacementHistoryEntry __1, ref bool __result) =>
        BrowseFromBuilding(__instance, true, ref __0, ref __1, ref __result);

    private static bool BrowseFromBuilding(EntityMassPlacerHistoryController native, bool next,
        ref int offset, ref EntityPlacementHistoryEntry entry, ref bool result)
    {
        if (s_clipboard?.Native != native) return true;
        result = s_clipboard.BrowseFromBuilding(next, ref offset, out entry);
        return false;
    }

    // On a return from Terrain, vanilla activates its placer with the newest
    // building. Substitute the browsed entry for this one call only. Ramp
    // activations keep their own entry and height anchor.
    private static void RecallBuilding(StaticEntityMassPlacer __instance, ref EntityPlacementHistoryEntry __0)
    {
        if (s_clipboard is { RecallingBuilding: true } clipboard
            && __instance == clipboard.Native.m_entityPlacer.Instance)
        {
            __0 = clipboard.History.Current!.Building;
            __instance.m_historyOffsetFromEnd = clipboard.History.Offset;
        }
    }

    private sealed partial class TerrainClipboard : IUnityInputController, IDisposable
    {
        internal readonly EntityMassPlacerHistoryController Native;
        internal ClipboardHistory History { get; private set; } = new();
        internal bool RecallingBuilding { get; private set; }
        private readonly IUnityInputMgr m_input;
        private readonly IActivator m_overlay;
        private readonly TerrainPastePreview m_preview;
        private readonly int m_world = CurrentWorldGeneration;
        private TerrainCutRequest? m_pendingCut;
        private TerrainPasteRequest? m_pendingPaste;
        private bool m_pressed;
        private bool m_active;
        internal bool IsActive => m_active;
        private bool m_switchPending;
        private float m_scroll;
        public ControllerConfig Config => ControllerConfig.Tool;

        internal TerrainClipboard(EntityMassPlacerHistoryController native, TerrainCursor cursor, ToolbarHud toolbar)
        {
            Native = native;
            m_input = native.m_context.InputMgr;
            m_overlay = native.m_context.TerrainDesignationsRenderer.CreateActivatorCombinedWithTerrainGrid();
            m_preview = new TerrainPastePreview(cursor, native.m_context, toolbar);
            for (int i = 0; i < native.m_historyData.Count; i++) History.Add(native.m_historyData[i]);
            m_input.ControllerDeactivated += ControllerClosed;
            native.m_context.GameLoopEvents.SyncUpdate.AddNonSaveable(this, Sync);
        }

        public void Dispose()
        {
            m_input.ControllerDeactivated -= ControllerClosed;
            Native.m_context.GameLoopEvents.SyncUpdate.RemoveNonSaveable(this, Sync);
            if (m_active) m_input.DeactivateController(this);
            m_preview.Dispose();
        }

        internal void AddBuilding(EntityPlacementHistoryEntry entry)
        {
            History.Add(entry);
            TrimBuildingQueue();
        }

        internal void Copy(TerrainDesignationPattern pattern)
        {
            StoreTerrain(pattern);
            Native.m_context.UiSounds.Play(UiSound.EntitySelect);
            ShowTerrain();
            // Capture runs in SyncUpdate, after the clipboard's own callback.
            // Draw now while the world is still safe to query.
            if (m_active && m_pendingCut == null) m_preview.Sync();
        }

        internal void Cut(TerrainCut cut)
        {
            if (!IsWorldGenerationActive(m_world)) return;
            StoreTerrain(cut.Pattern);
            m_pendingCut = new TerrainCutRequest(m_world, cut);
            s_terrainEdits.Enqueue(new TerrainEdit(m_pendingCut));
            ShowTerrain();
        }

        private void StoreTerrain(TerrainDesignationPattern pattern)
        {
            History.Add(pattern);
            TrimBuildingQueue();
        }

        private void TrimBuildingQueue()
        {
            m_switchPending = false;
            // Both orders deduplicate buildings by checksum. The only possible
            // difference is an oldest building displaced by a terrain entry.
            while (Native.m_historyData.Count > History.BuildingCount) Native.m_historyData.Dequeue();
        }

        internal bool PasteNewest()
        {
            m_switchPending = false;
            History.Newest();
            if (History.Current is not { } latest) return false;
            if (latest.Terrain != null)
            {
                ShowTerrain();
                return true;
            }
            // Activating an already active controller is a no-op in vanilla.
            var placer = Native.m_entityPlacer.Instance;
            if (!placer.IsActive) return false;
            placer.m_historyOffsetFromEnd = 0;
            placer.SetEntitiesFromHistory(latest.Building);
            return true;
        }

        internal bool BrowseFromBuilding(bool next, ref int offset, out EntityPlacementHistoryEntry entry)
        {
            entry = default;
            if (m_switchPending || !History.Move(next)) return false;
            offset = History.Offset;
            if (History.Current!.Terrain == null)
            {
                entry = History.Current.Building;
                return true;
            }
            // The placer consumes the key even when TryGo* returns false.
            // Never hand it a default building or deactivate it on its stack.
            m_switchPending = true;
            Native.m_context.UiSounds.Play(UiSound.ButtonClick);
            return false;
        }

        private void ControllerClosed(IUnityInputController controller)
        {
            if (controller.Config.Group == ControllerGroup.Tool) m_switchPending = false;
        }

        private void BrowseFromTerrain(bool next)
        {
            if (m_switchPending || !History.Move(next)) return;
            m_switchPending = true;
            Native.m_context.UiSounds.Play(UiSound.ButtonClick);
        }

        private Action? m_returnToBook;

        internal TerrainPastePreview PlacementRules
        {
            get
            {
                m_preview.RefreshUnlocks();
                return m_preview;
            }
        }

        internal void PlaceBlueprint(TerrainDesignationPattern snapshot, Action onCancel)
        {
            StoreTerrain(snapshot);
            ShowTerrain();
            if (m_active) m_returnToBook = onCancel;
        }

        private void CancelPlacement()
        {
            var reopen = m_returnToBook;
            m_input.DeactivateController(this);
            reopen?.Invoke();
        }

        private void ShowTerrain()
        {
            m_returnToBook = null;
            m_pendingPaste = null;
            m_pressed = false;
            m_scroll = 0;
            if (!m_active)
            {
                // Vanilla closes the old controller before activating this one.
                // Hold the overlay across that gap and any pending cut so the
                // renderer never discards its chunks during the handoff.
                m_overlay.Activate();
                try { m_input.ActivateNewController(this); }
                finally { if (!m_active) m_overlay.DeactivateIfActive(); }
            }
            else if (m_pendingCut == null) m_preview.Select(History.Current!.Terrain!);
        }

        public void Activate()
        {
            m_active = true;
            m_scroll = 0;
            if (m_pendingCut == null) m_preview.Activate(History.Current!.Terrain!);
        }

        public void Deactivate()
        {
            m_returnToBook = null;
            m_active = false;
            m_switchPending = false;
            m_pendingPaste = null;
            m_pressed = false;
            if (m_pendingCut == null) m_preview.Deactivate();
            m_overlay.DeactivateIfActive();
        }

        public bool InputUpdate()
        {
            var keys = Native.m_context.ShortcutsManager;
            if (m_preview.Drag.CancelOrSuppress(keys.IsSecondaryActionDown, keys.IsPrimaryActionOn, keys.IsSecondaryActionOn))
            {
                if (m_pressed) m_preview.EndDrag();
                m_pressed = false;
                return true;
            }
            if (keys.IsSecondaryActionUp || Input.GetKeyDown(KeyCode.Escape))
            {
                CancelPlacement();
                return true;
            }
            if (m_pendingCut != null)
                return keys.IsPrimaryActionDown || keys.IsPrimaryActionUp || keys.IsDown(Shortcuts.LiftSnapping);
            bool handled = m_preview.HandleInput();
            if (m_preview.Drag.Active)
            {
                HandleDragInput(Mouse.GetScrollWheel());
                handled = true;
            }
            else if (!handled && !m_pressed && HandleHistoryInput(Mouse.GetScrollWheel())) return true;
            if (!keys.IsPrimaryActionDown && !keys.IsPrimaryActionUp) return handled;
            HandlePasteClick(m_preview.CanClick);
            return true;
        }

        private void HandleDragInput(float wheel)
        {
            var context = Native.m_context;
            var keys = context.ShortcutsManager;
            bool spacing = keys.IsOn(Shortcuts.DragAdjustSpacing);
            if (spacing) context.CameraController.DisableZoomNextFrame = true;
            bool toggle = keys.IsDown(Shortcuts.DragFreeAngle);
            if (toggle) context.UiSounds.Play(UiSound.ButtonClick);
            m_preview.Drag.Update(keys.IsOn(Shortcuts.DragFillGrid), toggle, spacing ? wheel : 0f);
        }

        private bool HandleHistoryInput(float wheel)
        {
            var keys = Native.m_context.ShortcutsManager;
            bool scroll = keys.IsOn(Shortcuts.SwitchInHistoryModifier);
            if (scroll) Native.m_context.CameraController.DisableZoomNextFrame = true;
            m_scroll = scroll ? m_scroll + wheel : 0f;
            bool next = m_scroll > 0.08f || keys.IsDown(Shortcuts.SwitchToNextInHistory);
            if (next || m_scroll < -0.08f || keys.IsDown(Shortcuts.SwitchToPreviousInHistory))
            {
                m_scroll = 0;
                BrowseFromTerrain(next);
                return true;
            }
            return false;
        }

        private void HandlePasteClick(bool overTerrain)
        {
            var keys = Native.m_context.ShortcutsManager;
            bool eligible = overTerrain && !m_switchPending && m_pendingPaste == null;
            // A short tap can report both transitions in the same frame.
            if (keys.IsPrimaryActionDown)
            {
                m_pressed = eligible;
                m_scroll = 0;
                if (eligible) m_preview.BeginPress((bool)GlobalPlayerPrefs.RequireKeyForDragPlace,
                    keys.IsOn(Shortcuts.DragFillGrid));
            }
            if (!keys.IsPrimaryActionUp) return;
            bool submit = m_pressed && eligible;
            m_pressed = false;
            // Freeze exactly the ordered targets currently visible, even
            // when the player releases the grid key and mouse together.
            var plan = m_preview.Plan;
            if (m_preview.Drag.Active) m_preview.EndDrag();
            if (!submit || plan == null) return;
            m_pendingPaste = new TerrainPasteRequest(m_world, plan);
            s_terrainEdits.Enqueue(new TerrainEdit(m_pendingPaste));
        }

        private void CompletePaste()
        {
            if (m_pendingPaste is not { } paste || paste.Changed < 0) return;
            m_pendingPaste = null;
            if (!paste.InCurrentWorld) return;
            Native.m_context.UiSounds.Play(paste.Changed != 0 ? UiSound.FlattenApply : UiSound.InvalidOp);
            // Keep the designation overlay and current tool settings visible.
            // Replan the next copy against the work that just landed.
            m_preview.InvalidatePlan();
        }

        private void Sync(GameTime time)
        {
            // Take ownership immediately so a rapid Paste cannot bypass the
            // cut. Only activate the ghost after the simulation has finished.
            if (m_pendingCut != null)
            {
                if (!m_pendingCut.Complete) return;
                m_pendingCut = null;
                if (m_active)
                {
                    Native.m_context.UiSounds.Play(UiSound.EntitySelect);
                    m_preview.Activate(History.Current!.Terrain!);
                }
            }
            if (m_switchPending)
            {
                m_switchPending = false;
                if (History.Current!.Terrain != null) ShowTerrain();
                else
                {
                    RecallingBuilding = true;
                    try { m_input.ActivateNewController(Native); }
                    finally { RecallingBuilding = false; }
                }
            }
            if (!m_active) return;
            CompletePaste();
            m_preview.Sync();
        }
    }
}
