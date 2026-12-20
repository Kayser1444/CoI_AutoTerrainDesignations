// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
// Auto Terrain Designations - Corner Designation Placement
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mafi;
using Mafi.Unity.Audio;
using Mafi.Unity.Ui.Controllers.Designations;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.Ui.Library;
using Mafi.Unity.UiStatic.Controllers;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity.InputControl;
using Mafi.Unity.Terrain.Designation;
using Mafi.Unity.UiStatic;
using Mafi.Unity.UiStatic.Cursors;
using Mafi.Localization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UIElements;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // Each family has four slots for NW, NE, SE, SW. Saddles only
        // use the first two because a half turn leaves their heights unchanged.
        internal enum CornerVariant
        {
            // Outer: one corner at base+1
            OriginHigh  = 0,
            PlusXHigh   = 1,
            PlusXyHigh  = 2,
            PlusYHigh   = 3,
            // Inner: one corner at base-1
            OriginLow   = 4,
            PlusXLow    = 5,
            PlusXyLow   = 6,
            PlusYLow    = 7,
            // Planar: one corner at base+1, the opposite corner at base-1.
            OriginHighPlusXyLow = 8,
            PlusXHighPlusYLow   = 9,
            PlusXyHighOriginLow = 10,
            PlusYHighPlusXLow   = 11,
            // Saddle: high corners at base+1 and low corners at base.
            SaddleOriginLow     = 12,
            SaddleOriginHigh    = 13,
        }

        private static bool s_cornerModeActive;
        private static CornerVariant s_activeCornerVariant;
        private static TerrainCursor? s_terrainCursor;

        // AOE drag state.
        private static bool s_dragging;
        private static Tile2i s_dragOrigin;                  // snap-aligned tile where LMB went down
        private static int s_dragBaseHeight;                 // height at drag start (snapped or terrain+bias)
        private static CornerVariant s_dragEffectiveVariant; // variant at drag start (snapped or user-selected)

        // True while the player has any terrain designation tool active (M/Z/N-mode).
        private static bool s_designationToolActive;
        // The live TerrainDesignationController instance (needed to read m_heightBias).
        private static object? s_miningController;
        private static System.Reflection.FieldInfo? s_heightBiasField;
        private static UiSoundsPlayer? s_uiSounds;
        private static UiSound s_applySound;

        // Tiles where ATD just placed a corner designation — protected from one subsequent
        // overwrite by the game's async placement command.
        private static readonly HashSet<Tile2i> s_protectedCornerTiles = new HashSet<Tile2i>();

        // Preview rendering.
        private static TerrainDesignationsRenderer? s_desigRenderer;
        private static readonly HashSet<Tile2i> s_previewedTiles = new HashSet<Tile2i>();

        // Custom cursor shown while a valid corner preview is displayed.
        private static Cursoor? s_cornerCursor;
        // Shortcut manager used to respect the player's remapped rotation key.
        private static ShortcutsManager? s_shortcutsManager;

        // Toolbar buttons injected into the game's designation toolboxes (one per ToolType).
        private static ToolboxItem? s_cornerModeButtonPlanar; // Embedded vector icon
        private static ToolboxItem? s_cornerModeButtonSaddle;
        private static ToolboxItem? s_cornerModeButtonOuter;  // ExpandScreen as-is
        private static ToolboxItem? s_cornerModeButtonInner;  // ExpandScreen rotated 180°
        private static AreaToolbox? s_activeAreaToolbox;
        private static int s_currentAreaMode;
        private static FieldInfo? s_areaToolboxButtonsField;
        // The designation proto to use when placing corners (switches per active tool).
        private static TerrainDesignationProto? s_activeCornerProto;

        // Constructing this dictionary resolves Unity's FontAsset through the
        // toolbox types. Keep it out of the standalone planner's initialization.
        private static class CornerToolboxes
        {
            internal static readonly Dictionary<int, (AreaToolbox toolbox, ToolboxItem planarBtn,
                ToolboxItem saddleBtn, ToolboxItem outerBtn, ToolboxItem innerBtn,
                FieldInfo? buttonsField)> ByToolType;

            static CornerToolboxes() => ByToolType = new();
        }

        private static readonly Dictionary<string, int> s_controllerToToolType = new Dictionary<string, int>
        {
            { "MiningDesignationController",       (int)AreaToolbox.ToolType.Mining },
            { "DumpingDesignationController",      (int)AreaToolbox.ToolType.Dumping },
            { "LevelTerrainDesignationController", (int)AreaToolbox.ToolType.Leveling },
        };
        // True while ATD itself is calling AddOrUpdatePreviewDesignation, to distinguish
        // our calls from the game's own preview calls (which we suppress in corner mode).
        private static bool s_atdPreviewActive;

        internal static void InitializeCornerMode(TerrainCursor? terrainCursor, TerrainDesignationsRenderer? renderer, CursorManager? cursorManager, ShortcutsManager? shortcutsManager)
        {
            s_terrainCursor = terrainCursor;
            s_desigRenderer = renderer;
            s_shortcutsManager = shortcutsManager;
            s_cornerModeActive = false;
            s_activeCornerVariant = CornerVariant.OriginHigh;
            if (cursorManager != null)
            {
                try { s_cornerCursor = cursorManager.RegisterCursor(CursorsStyles.Add); }
                catch (Exception ex) { Log.Warning("Failed to register corner cursor: " + ex.Message); }
            }
        }

        // Called every frame from AutoTerrainDesignationsTicker.Update().
        internal static void HandleCornerModeInput()
        {
            if (s_clipboard?.IsActive == true) return;
            // K (or configured key) enters corner mode or cycles the family.
            if (AutoTerrainDesignationsMod.IsPressed(AutoTerrainDesignationsMod.CornerDesignationMode))
            {
                if (s_cornerModeActive)
                {
                    s_activeCornerVariant = CycleCornerVariantFamily(s_activeCornerVariant);
                    UpdateCornerButtonSelection();
                    PlaySwitchSound();
                }
                else if (s_designationToolActive)
                    EnterCornerMode();
                return;
            }

            if (!s_cornerModeActive)
                return;

            // F: exit corner mode.
            if (Input.GetKeyDown(KeyCode.F))
            {
                ExitCornerMode();
                return;
            }

            // R (or remapped rotate key): rotate within the current family.
            if (s_shortcutsManager != null
                    ? s_shortcutsManager.IsDown(Shortcuts.Rotate)
                    : Input.GetKeyDown(KeyCode.R))
            {
                s_activeCornerVariant = RotateCornerVariant(s_activeCornerVariant);
                return;
            }

            // LMB down: start drag.
            if (Input.GetMouseButtonDown(0) && s_shortcutsManager?.IsDown(Shortcuts.ClearDesignation) != true)
            {
                TryBeginDrag();
                return;
            }

            // LMB up: commit fill.
            if (s_dragging && Input.GetMouseButtonUp(0))
            {
                TryCommitDrag();
                return;
            }
        }

        // -- Harmony patch handlers --

        // Postfix on TerrainDesignationController.Activate — sets s_miningToolActive when the
        // player activates the Mining designation tool specifically.
        public static void DesignationToolActivatePostfix(
            object __instance, UiSoundsPlayer ___m_uiSounds, UiSound ___m_applySound)
        {
            var typeName = __instance.GetType().Name;
            if (!s_controllerToToolType.TryGetValue(typeName, out _)) return;

            s_designationToolActive = true;
            s_miningController = __instance;
            s_uiSounds = ___m_uiSounds;
            s_applySound = ___m_applySound;
            if (s_heightBiasField == null)
            {
                Type? t = __instance.GetType();
                while (t != null && s_heightBiasField == null)
                {
                    s_heightBiasField = t.GetField("m_heightBias",
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic);
                    t = t.BaseType;
                }
            }

            // Select proto and toolbox entry matching the active controller.
            s_activeCornerProto = typeName switch
            {
                "DumpingDesignationController"      => s_dumpingProto,
                "LevelTerrainDesignationController" => s_levelingProto,
                _                                   => s_miningProto,
            };

            if (s_controllerToToolType.TryGetValue(typeName, out int toolTypeInt) &&
                CornerToolboxes.ByToolType.TryGetValue(toolTypeInt, out var entry))
            {
                s_activeAreaToolbox       = entry.toolbox;
                s_cornerModeButtonPlanar = entry.planarBtn;
                s_cornerModeButtonSaddle = entry.saddleBtn;
                s_cornerModeButtonOuter  = entry.outerBtn;
                s_cornerModeButtonInner  = entry.innerBtn;
                s_areaToolboxButtonsField = entry.buttonsField;
                s_currentAreaMode         = 0;
            }
        }

        // Postfix on TerrainDesignationController.Deactivate.
        public static void DesignationToolDeactivatePostfix(object __instance)
        {
            var typeName = __instance.GetType().Name;
            if (!s_controllerToToolType.TryGetValue(typeName, out _)) return;

            s_designationToolActive = false;
            s_miningController = null;
            s_uiSounds = null;
            // ExitCornerMode must come BEFORE nulling the button refs, so
            // UpdateCornerButtonSelection inside it can still clear their Selected state.
            if (s_cornerModeActive)
                ExitCornerMode();
            s_activeAreaToolbox       = null;
            s_cornerModeButtonPlanar = null;
            s_cornerModeButtonSaddle = null;
            s_cornerModeButtonOuter   = null;
            s_cornerModeButtonInner   = null;
            s_activeCornerProto       = null;
        }

        // Prefix on TerrainDesignationsRenderer.AddOrUpdatePreviewDesignation — suppresses the
        // game's own preview calls while ATD's corner mode is active, preventing flicker.
        // ATD's own calls are allowed through via the s_atdPreviewActive flag.
        public static bool AddOrUpdatePreviewPrefix()
        {
            return !s_cornerModeActive || s_atdPreviewActive;
        }

        // Prefix on TerrainDesignationsRenderer.RemovePreviewDesignation — suppresses the
        // game's own remove calls while ATD's corner mode is active, preventing flicker.
        public static bool RemovePreviewPrefix()
        {
            return !s_cornerModeActive || s_atdPreviewActive;
        }

        // Prefix on TerrainDesignationController.previewInitialDesignationAt — suppresses the
        // "Invalid position." tooltip while ATD's corner mode is active. The vanilla method
        // validates heights using its own snap logic, which does not know about ATD's snapping;
        // skipping it entirely keeps the cursor clean when our snap is valid.
        public static bool PreviewInitialDesignationAtPrefix(ref LocStrFormatted? error)
        {
            if (!s_cornerModeActive) return true;
            error = null;
            return false;
        }

        // Prefix on TerrainDesignationController.handleInitialState — in corner mode, only
        // suppresses the vanilla LMB-down branch (which would play the invalid-operation sound because
        // m_initialDesignation is always null while our preview patch is active).
        // RMB (ClearDesignation) is allowed through so vanilla handles AOE undesignation
        // normally, just like in M-mode.
        public static bool HandleInitialStatePrefixForCorner(TerrainDesignationController __instance)
        {
            if (!s_cornerModeActive || __instance.m_shortcutsManager.IsDown(Shortcuts.ClearDesignation)) return true;
            // Only block when LMB just went down — that's the only path that plays the error sound.
            // Let all other inputs (RMB/ClearDesignation, no input) reach vanilla normally.
            if (Input.GetMouseButtonDown(0))
            {
                return false;
            }
            return true;
        }
        // async placement command when it would overwrite a corner ATD just placed.
        // Protection is one-shot: consumed on the first suppressed call per tile.
        public static bool AddOrReplaceDesignationPrefix(DesignationData data, ref bool __result)
        {
            if (s_protectedCornerTiles.Contains(data.OriginTile))
            {
                s_protectedCornerTiles.Remove(data.OriginTile);
                __result = false;
                return false; // Skip original
            }
            return true; // Run original
        }

        // -- Shape helpers --

        /// <summary>
        /// Builds vanilla designation data from the four corner heights.
        /// </summary>
        internal static DesignationData BuildCornerDesignationData(
            Tile2i origin, int baseHeight, CornerVariant variant)
        {
            int nw = baseHeight + GetCornerHeightOffset(variant, 0);
            int ne = baseHeight + GetCornerHeightOffset(variant, 1);
            int se = baseHeight + GetCornerHeightOffset(variant, 2);
            int sw = baseHeight + GetCornerHeightOffset(variant, 3);

            // Constructor order: (origin, NW/origin, NE/plusX, SE/plusXy, SW/plusY)
            return new DesignationData(origin,
                new HeightTilesI(nw), new HeightTilesI(ne),
                new HeightTilesI(se), new HeightTilesI(sw));
        }

        // -- Private helpers --

        private static void EnterCornerMode(CornerVariant initialVariant = CornerVariant.OriginHigh)
        {
            s_cornerModeActive = true;
            s_activeCornerVariant = initialVariant;
            UpdateCornerButtonSelection();
            PlaySwitchSound();
            // Deselect game mode buttons so K and F don't appear simultaneously active.
            if (s_activeAreaToolbox != null &&
                s_areaToolboxButtonsField?.GetValue(s_activeAreaToolbox) is ToolboxItem[] modeButtons)
                foreach (var b in modeButtons) b.Selected(false);
        }

        private static void ExitCornerMode()
        {
            // Clear ATD's preview tiles first, while s_cornerModeActive is still true
            // (so the prefix still blocks the game's own calls during cleanup).
            ClearAllPreviews();
            s_cornerCursor?.Hide();
            s_cornerModeActive = false;
            s_dragging = false;
            s_protectedCornerTiles.Clear();
            UpdateCornerButtonSelection();
            // Restore the previously active game mode button.
            if (s_activeAreaToolbox != null)
                s_activeAreaToolbox.SetMode((AreaMode)s_currentAreaMode);
        }

        /// <summary>
        /// Syncs the corner mode buttons to the current active variant.
        /// </summary>
        private static void UpdateCornerButtonSelection()
        {
            int family = GetCornerVariantFamily(s_activeCornerVariant);
            s_cornerModeButtonPlanar?.Selected(s_cornerModeActive && family == 2);
            s_cornerModeButtonSaddle?.Selected(s_cornerModeActive && family == 3);
            s_cornerModeButtonOuter?.Selected(s_cornerModeActive && family == 0);
            s_cornerModeButtonInner?.Selected(s_cornerModeActive && family == 1);
        }

        /// <summary>Plays the same TabSwitch sound as the vanilla F-mode switch.</summary>
        private static void PlaySwitchSound()
        {
            s_uiSounds?.Play(UiSound.TabSwitch);
        }

        private static void TryBeginDrag()
        {
            if (s_desigManager == null ||
                !TryGetCornerCursorOrigin(out Tile2i origin) ||
                GetCornerAnchor(origin) is not { } anchor)
                return;

            s_dragOrigin = origin;
            (s_dragEffectiveVariant, s_dragBaseHeight) = anchor;
            s_dragging = true;
        }

        private static bool TryGetCornerCursorOrigin(out Tile2i origin)
        {
            origin = default;
            if (s_terrainCursor == null ||
                (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) ||
                !s_terrainCursor.TryComputeTerrainPosition(Input.mousePosition, out Tile3f position))
                return false;

            origin = SnapToDesignationGrid(position.Xy.Tile2i);
            return true;
        }

        private static (CornerVariant variant, int baseHeight)? GetCornerAnchor(Tile2i origin)
        {
            CornerVariant variant = s_activeCornerVariant;
            bool isSaddle = IsSaddleVariant(variant);
            if (!isSaddle && TrySnapToNeighbors(origin) is { } snap)
                return snap;

            int baseHeight = GetSurfaceHeight(s_desigManager!.TerrainManager, origin) + GetHeightBias();
            if (isSaddle && !TryFitSaddleAt(origin, ref variant, ref baseHeight))
                return null;

            return (variant, baseHeight);
        }

        private static void TryCommitDrag()
        {
            s_dragging = false;
            if (s_desigManager == null || !TryGetCornerCursorOrigin(out Tile2i end)) return;

            ClearAllPreviews();
            bool anyPlaced = false;
            foreach (var (tile, v, absHeight) in ComputeCornerFill(s_dragOrigin, end, s_dragBaseHeight, s_dragEffectiveVariant))
            {
                if (PlaceCornerAt(tile, absHeight, v))
                    anyPlaced = true;
            }
            if (anyPlaced)
                s_uiSounds?.Play(s_applySound);
        }

        private static bool PlaceCornerAt(Tile2i origin, int baseHeight, CornerVariant variant)
        {
            if (s_desigManager == null || s_activeCornerProto == null) return false;

            DesignationData data = BuildCornerDesignationData(origin, baseHeight, variant);
            s_protectedCornerTiles.Remove(origin);
            bool placed = s_desigManager.AddOrReplaceDesignation(s_activeCornerProto, data);
            if (placed)
            {
                s_protectedCornerTiles.Add(origin);
            }
            return placed;
        }

        // -- Preview --

        private static void ClearAllPreviews()
        {
            if (s_desigRenderer != null)
            {
                s_atdPreviewActive = true;
                try
                {
                    foreach (Tile2i tile in s_previewedTiles)
                        s_desigRenderer.RemovePreviewDesignation(tile);
                }
                finally
                {
                    s_atdPreviewActive = false;
                }
            }
            s_previewedTiles.Clear();
        }

        // Called every frame from AutoTerrainDesignationsTicker.Update().
        internal static void UpdateCornerPreview()
        {
            if (!s_cornerModeActive || s_desigRenderer == null || s_activeCornerProto == null || s_desigManager == null)
            {
                if (s_previewedTiles.Count > 0)
                    ClearAllPreviews();
                return;
            }

            // Both native clear bindings take priority over the corner mesh.
            if (Input.GetMouseButton(1) || s_miningController is TerrainDesignationController
                { m_state: TerrainDesignationController.State.Undesignation })
            {
                if (s_previewedTiles.Count > 0)
                    ClearAllPreviews();
                s_cornerCursor?.Hide();
                return;
            }

            if (!TryGetCornerCursorOrigin(out Tile2i cursorTile))
            {
                ClearAllPreviews();
                s_cornerCursor?.Hide();
                return;
            }

            List<(Tile2i tile, CornerVariant v, int absHeight)> fill;

            if (s_dragging)
            {
                fill = ComputeCornerFill(s_dragOrigin, cursorTile, s_dragBaseHeight, s_dragEffectiveVariant);
            }
            else if (GetCornerAnchor(cursorTile) is { } anchor)
            {
                fill = ComputeCornerFill(cursorTile, cursorTile, anchor.baseHeight, anchor.variant);
            }
            else
                fill = new();

            // Build new tile set.
            var newTiles = new HashSet<Tile2i>(fill.Count);
            foreach (var (tile, _, _) in fill)
                newTiles.Add(tile);

            // Add/update new tiles first, then remove stale ones — this order ensures there is
            // never a frame with no preview visible during cell transitions.
            s_atdPreviewActive = true;
            try
            {
                foreach (var (tile, v, absHeight) in fill)
                    s_desigRenderer.AddOrUpdatePreviewDesignation(
                        s_activeCornerProto, BuildCornerDesignationData(tile, absHeight, v));

                // Remove previews for tiles no longer in the new set.
                foreach (Tile2i old in s_previewedTiles)
                    if (!newTiles.Contains(old))
                        s_desigRenderer.RemovePreviewDesignation(old);
            }
            finally
            {
                s_atdPreviewActive = false;
            }

            s_previewedTiles.Clear();
            foreach (Tile2i t in newTiles)
                s_previewedTiles.Add(t);

            // Show the Add cursor whenever a valid preview is visible.
            if (newTiles.Count > 0)
                s_cornerCursor?.Show();
            else
                s_cornerCursor?.Hide();
        }

        // Shared fill computation used by both UpdateCornerPreview and TryCommitDrag.
        private static List<(Tile2i tile, CornerVariant v, int absHeight)> ComputeCornerFill(
            Tile2i start, Tile2i end, int baseHeight, CornerVariant effectiveVariant)
        {
            int minX = Math.Min(start.X, end.X);
            int maxX = Math.Max(start.X, end.X);
            int minY = Math.Min(start.Y, end.Y);
            int maxY = Math.Max(start.Y, end.Y);

            var result = new List<(Tile2i, CornerVariant, int)>();
            bool isSaddle = IsSaddleVariant(effectiveVariant);
            int originGridX = start.X / 4;
            int originGridY = start.Y / 4;
            int originParity = ((originGridX + originGridY) % 2 + 2) % 2;

            bool isPlanar = IsPlanarVariant(effectiveVariant);
            CornerVariant complement = CheckerboardComplement(effectiveVariant);
            int rot = (int)effectiveVariant % 4;
            int outerRot = isPlanar
                ? rot
                : (IsOuterVariant(effectiveVariant) ? rot : (rot + 2) % 4);

            for (int gx = minX; gx <= maxX; gx += 4)
            {
                for (int gy = minY; gy <= maxY; gy += 4)
                {
                    int gridX = gx / 4;
                    int gridY = gy / 4;
                    int parity = ((gridX + gridY) % 2 + 2) % 2;
                    bool isSameParity = (parity == originParity);

                    // A planar corner is a continuous tilted plane, so every tile keeps
                    // the same orientation and only its baseline changes. The
                    // outer/inner families retain their existing checkerboard fill.
                    CornerVariant v = isPlanar
                        ? effectiveVariant
                        : (isSameParity ? effectiveVariant : complement);

                    int deltaGridX = gridX - originGridX;
                    int deltaGridY = gridY - originGridY;

                    int slopeSum;
                    switch (outerRot)
                    {
                        case 0:  slopeSum =  deltaGridX + deltaGridY; break; // uphill NW
                        case 1:  slopeSum =  deltaGridY - deltaGridX; break; // uphill NE
                        case 2:  slopeSum = -(deltaGridX + deltaGridY); break; // uphill SE
                        default: slopeSum =  deltaGridX - deltaGridY; break; // uphill SW
                    }

                    int zOffset;
                    if (isSaddle)
                        zOffset = 0;
                    else if (isPlanar)
                        zOffset = -slopeSum;
                    else if (isSameParity)
                        zOffset = -(slopeSum / 2);
                    else if (IsOuterVariant(effectiveVariant))
                        zOffset = -(slopeSum - 1) / 2;
                    else
                        zOffset = -(slopeSum + 1) / 2;

                    var tile = new Tile2i(gx, gy);
                    int height = baseHeight + zOffset;
                    if (isSaddle && !s_desigManager!.IsDesignationAllowed(BuildCornerDesignationData(tile, height, v), out _))
                    {
                        result.Clear();
                        return result;
                    }
                    result.Add((tile, v, height));
                }
            }

            return result;
        }

        /// <summary>
        /// Fits the starting cell to its edge and diagonal neighbors. Each diagonal pair
        /// constrains one height, and the drag extends the resulting orientation and baseline.
        /// </summary>
        private static bool TryFitSaddleAt(Tile2i start, ref CornerVariant variant, ref int baseHeight)
        {
            Tile2i maxCorner = start.AddXy(4);
            var designations = s_desigManager!.DesignationsDict;
            int? evenHeight = null;
            int? oddHeight = null;

            bool MatchCorner(Tile2i corner, int height)
            {
                if (corner.X < start.X || corner.X > maxCorner.X ||
                    corner.Y < start.Y || corner.Y > maxCorner.Y)
                    return true;

                int parity = ((corner.X - start.X) / 4 + (corner.Y - start.Y) / 4) & 1;
                ref int? requiredHeight = ref (parity == 0 ? ref evenHeight : ref oddHeight);
                requiredHeight ??= height;
                return requiredHeight == height;
            }

            bool MatchNeighbor(Tile2i origin)
            {
                if (!designations.TryGetValue(origin, out TerrainDesignation neighbor))
                    return true;

                DesignationData data = neighbor.Data;
                return MatchCorner(origin, data.OriginTargetHeight.Value)
                    && MatchCorner(data.PlusXTileCoord, data.PlusXTargetHeight.Value)
                    && MatchCorner(data.PlusXyTileCoord, data.PlusXyTargetHeight.Value)
                    && MatchCorner(data.PlusYTileCoord, data.PlusYTargetHeight.Value);
            }

            for (int dx = -4; dx <= 4; dx += 4)
            {
                for (int dy = -4; dy <= 4; dy += 4)
                {
                    if ((dx != 0 || dy != 0) && !MatchNeighbor(start.AddX(dx).AddY(dy)))
                        return false;
                }
            }

            if (evenHeight is int even && oddHeight is int odd)
            {
                if (Math.Abs(even - odd) != 1)
                    return false;

                baseHeight = Math.Min(even, odd);
                variant = even < odd ? CornerVariant.SaddleOriginLow : CornerVariant.SaddleOriginHigh;
            }
            else if (evenHeight is int evenOnly)
                baseHeight = evenOnly - GetCornerHeightOffset(variant, 0);
            else if (oddHeight is int oddOnly)
                baseHeight = oddOnly - GetCornerHeightOffset(variant, 1);

            return true;
        }

        /// <summary>
        /// Reads the heights that the 4 direct neighbor designations impose on the new tile's corners,
        /// then picks the (variant, baseHeight) that best satisfies those constraints.
        ///
        /// Corner layout (indices used below):
        ///   0 = NW = OriginTargetHeight
        ///   1 = NE = PlusXTargetHeight
        ///   2 = SE = PlusXyTargetHeight
        ///   3 = SW = PlusYTargetHeight
        ///
        /// Each neighbor contributes at most two adjacent corner constraints:
        ///   West  tile (origin-4X): its NE(1) → our NW(0);  its SE(2) → our SW(3)
        ///   East  tile (origin+4X): its NW(0) → our NE(1);  its SW(3) → our SE(2)
        ///   North tile (origin-4Y): its SW(3) → our NW(0);  its SE(2) → our NE(1)
        ///   South tile (origin+4Y): its NW(0) → our SW(3);  its NE(1) → our SE(2)
        ///
        /// Tie-breaking priority: most edges matched → most corners at terrain height → user-selected variant.
        /// Returns null when no neighbors are present (no snap needed).
        /// </summary>
        private static (CornerVariant variant, int baseHeight)? TrySnapToNeighbors(Tile2i origin)
        {
            // c[i] = cardinal (edge-sharing) height constraint on corner i, null if unconstrained.
            int?[] c = new int?[4];
            // d[i] = diagonal (corner-only) height constraint on corner i, null if unconstrained.
            int?[] d = new int?[4];

            void constrain(int?[] arr, int cornerIdx, int height)
            {
                // If already constrained to a different value, keep first (first neighbor wins).
                if (!arr[cornerIdx].HasValue)
                    arr[cornerIdx] = height;
            }

            // Corner index layout (origin = NW):
            //   0=NW (origin), 1=NE (PlusX), 2=SE (PlusXy), 3=SW (PlusY)

            // West neighbor: its NE → our NW(0), its SE → our SW(3)
            var west = s_desigManager!.GetDesignationAt(origin.AddX(-4));
            if (west.HasValue)
            {
                constrain(c, 0, west.Value.Data.PlusXTargetHeight.Value);
                constrain(c, 3, west.Value.Data.PlusXyTargetHeight.Value);
            }

            // East neighbor: its NW → our NE(1), its SW → our SE(2)
            var east = s_desigManager.GetDesignationAt(origin.AddX(4));
            if (east.HasValue)
            {
                constrain(c, 1, east.Value.Data.OriginTargetHeight.Value);
                constrain(c, 2, east.Value.Data.PlusYTargetHeight.Value);
            }

            // North neighbor: its SW → our NW(0), its SE → our NE(1)
            var north = s_desigManager.GetDesignationAt(origin.AddY(-4));
            if (north.HasValue)
            {
                constrain(c, 0, north.Value.Data.PlusYTargetHeight.Value);
                constrain(c, 1, north.Value.Data.PlusXyTargetHeight.Value);
            }

            // South neighbor: its NW → our SW(3), its NE → our SE(2)
            var south = s_desigManager.GetDesignationAt(origin.AddY(4));
            if (south.HasValue)
            {
                constrain(c, 3, south.Value.Data.OriginTargetHeight.Value);
                constrain(c, 2, south.Value.Data.PlusXTargetHeight.Value);
            }

            // Diagonal neighbors — each shares exactly one corner with our tile.
            // NW diagonal: its SE (PlusXy) → our NW(0)
            var nwDiag = s_desigManager.GetDesignationAt(origin.AddX(-4).AddY(-4));
            if (nwDiag.HasValue)
                constrain(d, 0, nwDiag.Value.Data.PlusXyTargetHeight.Value);

            // NE diagonal: its SW (PlusY) → our NE(1)
            var neDiag = s_desigManager.GetDesignationAt(origin.AddX(4).AddY(-4));
            if (neDiag.HasValue)
                constrain(d, 1, neDiag.Value.Data.PlusYTargetHeight.Value);

            // SE diagonal: its NW (origin) → our SE(2)
            var seDiag = s_desigManager.GetDesignationAt(origin.AddX(4).AddY(4));
            if (seDiag.HasValue)
                constrain(d, 2, seDiag.Value.Data.OriginTargetHeight.Value);

            // SW diagonal: its NE (PlusX) → our SW(3)
            var swDiag = s_desigManager.GetDesignationAt(origin.AddX(-4).AddY(4));
            if (swDiag.HasValue)
                constrain(d, 3, swDiag.Value.Data.PlusXTargetHeight.Value);

            bool anyEdge = c[0].HasValue || c[1].HasValue || c[2].HasValue || c[3].HasValue;
            bool anyDiag = d[0].HasValue || d[1].HasValue || d[2].HasValue || d[3].HasValue;
            if (!anyEdge && !anyDiag)
                return null;

            TerrainManager terrMgr = s_desigManager.TerrainManager;
            int[] terrain =
            {
                GetSurfaceHeight(terrMgr, origin),
                GetSurfaceHeight(terrMgr, origin.AddX(4)),
                GetSurfaceHeight(terrMgr, origin.AddXy(4)),
                GetSurfaceHeight(terrMgr, origin.AddY(4)),
            };

            CornerVariant bestVariant = s_activeCornerVariant;
            int bestBase = 0;
            int bestEdgeScore = -1;
            int bestDiagScore = -1;
            int bestGroundScore = -1;
            bool bestIsUserVariant = false;

            // Enumerate all 12 variants × all base heights implied by each constrained corner.
            // Both cardinal (c) and diagonal (d) constraints are used as candidate sources.
            for (int vi = 0; vi < 12; vi++)
            {
                CornerVariant candidateVariant = (CornerVariant)vi;

                for (int pass = 0; pass < 2; pass++) // pass 0 = cardinal, pass 1 = diagonal
                {
                    int?[] src = pass == 0 ? c : d;
                    for (int ci = 0; ci < 4; ci++)
                    {
                        if (!src[ci].HasValue) continue;

                        // Derive baseHeight from this corner's constraint.
                        int b = src[ci]!.Value - GetCornerHeightOffset(candidateVariant, ci);

                        // Score against cardinal constraints (highest priority).
                        int edgeScore = 0;
                        for (int cj = 0; cj < 4; cj++)
                        {
                            if (!c[cj].HasValue) continue;
                            int expected = b + GetCornerHeightOffset(candidateVariant, cj);
                            if (c[cj]!.Value == expected) edgeScore++;
                        }

                        // Score against diagonal constraints (mid priority).
                        int diagScore = 0;
                        for (int cj = 0; cj < 4; cj++)
                        {
                            if (!d[cj].HasValue) continue;
                            int expected = b + GetCornerHeightOffset(candidateVariant, cj);
                            if (d[cj]!.Value == expected) diagScore++;
                        }

                        // Count how many corners of the new tile sit at terrain level (low priority).
                        int groundScore = 0;
                        for (int cj = 0; cj < 4; cj++)
                        {
                            int h = b + GetCornerHeightOffset(candidateVariant, cj);
                            if (h == terrain[cj]) groundScore++;
                        }

                        bool isUserVariant = candidateVariant == s_activeCornerVariant;

                        // Prefer by: (1) edge matches, (2) diagonal matches, (3) ground contact, (4) user variant.
                        bool better = edgeScore > bestEdgeScore
                            || (edgeScore == bestEdgeScore && diagScore > bestDiagScore)
                            || (edgeScore == bestEdgeScore && diagScore == bestDiagScore && groundScore > bestGroundScore)
                            || (edgeScore == bestEdgeScore && diagScore == bestDiagScore && groundScore == bestGroundScore && isUserVariant && !bestIsUserVariant);

                        if (better)
                        {
                            bestEdgeScore = edgeScore;
                            bestDiagScore = diagScore;
                            bestGroundScore = groundScore;
                            bestIsUserVariant = isUserVariant;
                            bestVariant = candidateVariant;
                            bestBase = b;
                        }
                    }
                }
            }

            return (bestEdgeScore > 0 || bestDiagScore > 0) ? ((CornerVariant variant, int baseHeight)?)(bestVariant, bestBase) : null;
        }

        /// <summary>
        /// Checkerboard complement: rotate 180° and flip outer↔inner.
        /// E.g. NW-high → SE-low; both share all four edge heights at baseHeight.
        /// </summary>
        private static CornerVariant CheckerboardComplement(CornerVariant v)
        {
            if (IsSaddleVariant(v))
                return RotateCornerVariant(v);

            if (IsPlanarVariant(v))
                return v;

            int rot        = (int)v % 4;
            int typeOffset = (int)v >= 4 ? 0 : 4; // flip outer↔inner
            int newRot     = (rot + 2) % 4;        // rotate 180°
            return (CornerVariant)(typeOffset + newRot);
        }

        private static Tile2i SnapToDesignationGrid(Tile2i t)
        {
            // Designation origins must be on a 4-tile boundary.
            // Use floor division so negative coords also align correctly.
            int x = (int)Math.Floor(t.X / 4.0) * 4;
            int y = (int)Math.Floor(t.Y / 4.0) * 4;
            return new Tile2i(x, y);
        }

        private static int GetHeightBias()
        {
            if (s_miningController == null || s_heightBiasField == null)
                return 0;
            try
            {
                object? boxed = s_heightBiasField.GetValue(s_miningController);
                if (boxed is ThicknessTilesI bias)
                    return bias.Value;
            }
            catch { }
            return 0;
        }

        private static CornerVariant RotateCornerVariant(CornerVariant v)
        {
            return CornerVariantForFamily(GetCornerVariantFamily(v), ((int)v + 3) % 4);
        }

        private static CornerVariant CycleCornerVariantFamily(CornerVariant v)
        {
            return CornerVariantForFamily((GetCornerVariantFamily(v) + 1) % 4, (int)v % 4);
        }

        private static CornerVariant CornerVariantForFamily(int family, int rotation)
            => (CornerVariant)(family * 4 + rotation % (family == 3 ? 2 : 4));

        private static bool IsOuterVariant(CornerVariant v) => (int)v < 4;

        private static bool IsPlanarVariant(CornerVariant v) => GetCornerVariantFamily(v) == 2;

        private static bool IsSaddleVariant(CornerVariant v) => GetCornerVariantFamily(v) == 3;

        private static int GetCornerVariantFamily(CornerVariant v) => (int)v / 4;

        private static int GetCornerHeightOffset(CornerVariant variant, int cornerIndex)
        {
            int rotation = (int)variant % 4;
            if (IsSaddleVariant(variant))
                return (cornerIndex + rotation) % 2;

            if (IsPlanarVariant(variant))
            {
                if (cornerIndex == rotation) return +1;
                if (cornerIndex == (rotation + 2) % 4) return -1;
                return 0;
            }

            if (cornerIndex != rotation) return 0;
            return IsOuterVariant(variant) ? +1 : -1;
        }

        private static void SelectCornerButton(CornerVariant requestedVariant)
        {
            if (!s_designationToolActive) return;

            if (!s_cornerModeActive)
            {
                EnterCornerMode(requestedVariant);
                return;
            }

            int requestedFamily = GetCornerVariantFamily(requestedVariant);
            if (GetCornerVariantFamily(s_activeCornerVariant) == requestedFamily)
            {
                ExitCornerMode();
                return;
            }

            // The family buttons do not choose a rotation; preserve the current
            // orientation when switching family from the toolbar.
            int rotation = (int)s_activeCornerVariant % 4;
            s_activeCornerVariant = CornerVariantForFamily(requestedFamily, rotation);
            UpdateCornerButtonSelection();
            PlaySwitchSound();
        }

        public static void AreaToolboxCtorPostfix(object __instance, AreaToolbox.ToolType toolType)
        {
            if (__instance is not AreaToolbox toolbox) return;
            try
            {
                var buttonsField = typeof(AreaToolbox).GetField(
                    "m_buttons", BindingFlags.Instance | BindingFlags.NonPublic);

                // Mutual exclusivity: switching game mode exits K-mode.
                // (Initial mode is captured via the SetMode postfix patch.)
                toolbox.OnModeChanged += mode =>
                {
                    if (s_cornerModeActive) ExitCornerMode();
                };

                // Insert the K button at position 0 (left of the F buttons) by
                // directly inserting into the toolbox's internal body Row.
                var bodyField = typeof(Toolbox).GetField(
                    "m_body", BindingFlags.Instance | BindingFlags.NonPublic);
                var smField = typeof(Toolbox).GetField(
                    "m_shortcutsManager", BindingFlags.Instance | BindingFlags.NonPublic);
                var body = bodyField?.GetValue(toolbox) as Row;
                var sm   = smField?.GetValue(toolbox) as ShortcutsManager;

                if (body != null)
                {
                    var capturedToolType = toolType;
                    const string cornerIconPath = "Assets/Unity/UserInterface/General/ExpandScreen.svg";

                    // Planar button — embedded diagonal-plane icon, keybind K.
                    // Use no source asset: Icon loads its source asynchronously, which
                    // would otherwise remain underneath the embedded drawing.
                    var planarItem = new ToolboxItem(
                        () => AutoTerrainDesignationsMod.CornerDesignationMode,
                        (string)null!,
                        () => SelectCornerButton(CornerVariant.OriginHighPlusXyLow));

                    if (planarItem.m_btn is ButtonIcon planarBtnIcon)
                        CornerIcons.InstallPlanar(planarBtnIcon.Icon.Element);

                    var saddleItem = new ToolboxItem(
                        () => AutoTerrainDesignationsMod.CornerDesignationMode,
                        (string)null!,
                        () => SelectCornerButton(CornerVariant.SaddleOriginLow));

                    if (saddleItem.m_btn is ButtonIcon saddleBtnIcon)
                        CornerIcons.InstallSaddle(saddleBtnIcon.Icon.Element);

                    // Outer corner button — ExpandScreen as-is, keybind K.
                    var outerItem = new ToolboxItem(
                        () => AutoTerrainDesignationsMod.CornerDesignationMode,
                        cornerIconPath,
                        () => SelectCornerButton(CornerVariant.OriginHigh));

                    // Inner corner button — ExpandScreen rotated 180°, keybind K (label only).
                    var innerItem = new ToolboxItem(
                        () => AutoTerrainDesignationsMod.CornerDesignationMode,
                        cornerIconPath,
                        () => SelectCornerButton(CornerVariant.OriginLow));

                    // Rotate the inner icon 180° so the arrow points inward.
                    if (innerItem.m_btn is ButtonIcon innerBtnIcon)
                        innerBtnIcon.Icon.Element.style.rotate = new Rotate(180f);

                    outerItem.Tooltip(AtdLocalization.Tip(AtdLocalization.CornerOuterTip));
                    innerItem.Tooltip(AtdLocalization.Tip(AtdLocalization.CornerInnerTip));
                    planarItem.Tooltip(AtdLocalization.Tip(AtdLocalization.CornerPlanarTip));
                    saddleItem.Tooltip(AtdLocalization.Tip(AtdLocalization.CornerSaddleTip));

                    var divider = new VerticalDivider().AlignSelfStretch().MarginTopBottom(2.pt());
                    body.InsertAt(0, outerItem);
                    body.InsertAt(1, innerItem);
                    body.InsertAt(2, planarItem);
                    body.InsertAt(3, saddleItem);
                    body.InsertAt(4, divider);
                    outerItem.Update();
                    innerItem.Update();
                    planarItem.Update();
                    saddleItem.Update();

                    CornerToolboxes.ByToolType[(int)capturedToolType] =
                        (toolbox, planarItem, saddleItem, outerItem, innerItem, buttonsField);
                    LogDebug($"K-mode buttons (outer+inner+planar+saddle) injected into {capturedToolType} toolbox.");
                }
                else
                {
                    Log.Warning($"[AutoDepth] Could not access toolbox body for {toolType} K-mode button.");
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"[AutoDepth] EXCEPTION injecting K-mode button: {ex}");
            }
        }

        public static void AreaToolboxSetModePostfix(object __instance, AreaMode mode)
        {
            if (s_activeAreaToolbox != null && __instance == s_activeAreaToolbox)
                s_currentAreaMode = (int)mode;
        }

        public static void ApplyCornerPatches(Harmony harmony)
        {
            var assembly = typeof(Mafi.Unity.Entities.EntityMb).Assembly;

            // Patch AreaToolbox constructor to inject the K-mode button into the
            // mining designation toolbar.
            try
            {
                var areaToolboxType = assembly.GetType("Mafi.Unity.Ui.Controllers.Designations.AreaToolbox");
                if (areaToolboxType != null)
                {
                    var ctors = areaToolboxType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (ctors.Length > 0)
                        harmony.Patch(ctors[0],
                            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AreaToolboxCtorPostfix)));

                    var setModeMethod = areaToolboxType.GetMethod("SetMode",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (setModeMethod != null)
                        harmony.Patch(setModeMethod,
                            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AreaToolboxSetModePostfix)));
                }
                else
                {
                    Log.Warning("[AutoDepth] AreaToolbox type not found");
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"[AutoDepth] EXCEPTION patching AreaToolbox ctor: {ex}");
            }

            // Patch TerrainDesignationController.Activate / Deactivate to track when
            // the player is actively using the mining designation tool (M-mode).
            try
            {
                var controllerType = assembly.GetType("Mafi.Unity.Ui.Controllers.Designations.TerrainDesignationController");
                if (controllerType != null)
                {
                    var activateMethod = controllerType.GetMethod("Activate",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (activateMethod != null)
                        harmony.Patch(activateMethod,
                            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(DesignationToolActivatePostfix)));

                    var deactivateMethod = controllerType.GetMethod("Deactivate",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (deactivateMethod != null)
                        harmony.Patch(deactivateMethod,
                            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(DesignationToolDeactivatePostfix)));

                    var previewInitMethod = controllerType.GetMethod(
                        "previewInitialDesignationAt",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    if (previewInitMethod != null)
                        harmony.Patch(previewInitMethod,
                            prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(PreviewInitialDesignationAtPrefix)));
                    else
                        Log.Warning("[AutoDepth] previewInitialDesignationAt method not found");

                    var handleInitialMethod = controllerType.GetMethod(
                        "handleInitialState",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    if (handleInitialMethod != null)
                        harmony.Patch(handleInitialMethod,
                            prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(HandleInitialStatePrefixForCorner)));
                    else
                        Log.Warning("[AutoDepth] handleInitialState method not found");
                }
                else
                {
                    Log.Warning("[AutoDepth] TerrainDesignationController type not found");
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"[AutoDepth] EXCEPTION patching TerrainDesignationController: {ex}");
            }

            // Patch TerrainDesignationsManager.AddOrReplaceDesignation to protect
            // ATD-placed corner tiles from being overwritten by the game's placement command.
            try
            {
                var desigMgrMethod = typeof(TerrainDesignationsManager).GetMethod(
                    "AddOrReplaceDesignation",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (desigMgrMethod != null)
                    harmony.Patch(desigMgrMethod,
                        prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AddOrReplaceDesignationPrefix)),
                        postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AddOrReplaceDesignationPostfix)));
                else
                    Log.Warning("[AutoDepth] AddOrReplaceDesignation method not found");
            }
            catch (Exception ex)
            {
                Log.Warning($"[AutoDepth] EXCEPTION patching AddOrReplaceDesignation: {ex}");
            }

            // Terrain-designation ownership is runtime bookkeeping. Manual
            // deletion or replacement must release both ordinary generated
            // ownership and accessway ownership immediately.
            try
            {
                var removeDesignationMethod =
                    typeof(TerrainDesignationsManager).GetMethod(
                        "RemoveDesignation",
                        BindingFlags.Instance
                            | BindingFlags.Public
                            | BindingFlags.NonPublic,
                        null,
                        new[] { typeof(Tile2i) },
                        null);
                if (removeDesignationMethod != null)
                    harmony.Patch(
                        removeDesignationMethod,
                        postfix: new HarmonyMethod(
                            typeof(AutoDepthDesignation),
                            nameof(RemoveDesignationPostfix)));
                else
                    Log.Warning(
                        "[AutoDepth] RemoveDesignation(Tile2i) method not found");
            }
            catch (Exception ex)
            {
                Log.Warning(
                    "[AutoDepth] EXCEPTION patching RemoveDesignation: "
                    + ex);
            }

            // Patch TerrainDesignationsRenderer.AddOrUpdatePreviewDesignation and
            // RemovePreviewDesignation to suppress the game's own preview calls while
            // ATD's corner mode is active (prevents flicker).
            try
            {
                var addPreviewMethod = typeof(TerrainDesignationsRenderer).GetMethod(
                    "AddOrUpdatePreviewDesignation",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (addPreviewMethod != null)
                    harmony.Patch(addPreviewMethod,
                        prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AddOrUpdatePreviewPrefix)));
                else
                    Log.Warning("[AutoDepth] AddOrUpdatePreviewDesignation method not found");

                var removePreviewMethod = typeof(TerrainDesignationsRenderer).GetMethod(
                    "RemovePreviewDesignation",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (removePreviewMethod != null)
                    harmony.Patch(removePreviewMethod,
                        prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(RemovePreviewPrefix)));
                else
                    Log.Warning("[AutoDepth] RemovePreviewDesignation method not found");
            }
            catch (Exception ex)
            {
                Log.Warning($"[AutoDepth] EXCEPTION patching preview renderer methods: {ex}");
            }
        }
    }
}
