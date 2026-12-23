#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Linq;
using AutoTerrainDesignations.Blueprints;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Collections;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Farms;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Terrain.Surfaces;
using Mafi.Core.UiState;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui.Controllers.Designations;
using Mafi.Unity.Ui.Controllers.LayoutEntityPlacing;
using Mafi.Unity.Ui.Controllers.Roads;
using Mafi.Unity.Ui.Controllers.Tools;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using UnityEngine;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    internal static void TestTerrainClipboard()
    {
        const string prefix = "[ATD Regression] terrain-clipboard ";
        try
        {
            if (!s_regressionPaused || s_clipboard is not { } clipboard || s_selectionLabResolver == null
                || clipboard.History.Count != 0 || !IsFarmlandToolAvailable || s_desigManager == null)
                throw new InvalidOperationException("Use a fresh paused lab session with Farmland and an empty clipboard.");
            var revision = CurrentTerrainDesignationRevision;
            clipboard.CheckHandoff(s_selectionLabResolver);
            CheckClipboard(revision == CurrentTerrainDesignationRevision, "World changed.");
            s_log.Info(prefix + "OK terrain-first, same-sync ghost, continuous overlay, Paste, history=50, surfaces, decals, scroll, cancellation, ramp anchor, three ghost types, mixed priority, forced terrain, library round trip");
        }
        catch (Exception ex) { s_log.Warning(prefix + "FAIL " + ex); }
    }

    private static void CheckClipboard(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    private sealed partial class TerrainSelectionTool
    {
        internal void ReleaseCopy(Tile2i tile)
        {
            if (!IsTerrain) m_terrain.clicked();
            var area = TerrainSelection.Align(new RectangleTerrainArea2i(tile, RelTile2i.Zero));
            m_area.m_onSelectionDone(area, true);
            Sync(null!);
        }
    }

    private sealed partial class TerrainClipboard
    {
        internal void CheckHandoff(DependencyResolver resolver)
        {
            var copy = resolver.Resolve<CopyPasteEntityInputController>();
            var mining = resolver.Resolve<MiningDesignationController>();
            var ramp = resolver.Resolve<ModularVehicleRampBuildController>();
            var placer = Native.m_entityPlacer.Instance;
            var hud = s_selectionHud;
            CheckClipboard(copy.IsVisible && !m_input.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool)
                && Native.m_historyData.IsEmpty, "Close tools and start with an empty native queue.");
            var origin = s_desigManager!.Designations.Select(d => d.OriginTileCoord)
                .First(t => !s_farmlandIntent.ContainsKey(t) && ReadOrdinaryDesignation(t) != null);
            try
            {
                s_selectionHud = new HudStateManager();
                Capture();
                CheckClipboard(History.Count == 1 && History.Current!.Terrain?.Cells.Count == 1
                    && Native.m_historyData.IsEmpty, "Terrain-first capture entered the building queue.");
                m_preview.CheckGhost(origin);
                m_input.DeactivateController(this);
                m_preview.CheckCleared(origin);
                Paste();
                CheckClipboard(m_active && History.Count == 1, "Paste failed on an empty building queue.");
                m_input.DeactivateController(this);

                // Use actual vanilla configs. An ordinary building, a promoted
                // duplicate terrain entry and a multi-piece ramp must stay distinct.
                var farm = s_protosDb!.All<FarmProto>().First(p => p.IsUnlockedAndAvailable);
                var start = new Tile3i(origin.X, origin.Y, 5);
                var configs = new ImmutableArrayBuilder<EntityConfigData>(1);
                configs[0] = new EntityConfigData(farm, Native.SerializationContext) { Transform = new TileTransform(start) };
                var surface = s_protosDb.All<TerrainTileSurfaceProto>().First(p => p.CanBePlacedByPlayer && !p.CostPerTile.IsEmpty);
                var decal = s_protosDb.All<TerrainTileSurfaceDecalProto>().First(p => !p.SlimId.IsPhantom);
                var floor = TileSurfaceData.CreateFlat(HeightTilesI.Zero, surface.SlimId, new Direction90(0));
                var marking = TileSurfaceData.CreateWithDecalOnly(decal.SlimId, false, new Rotation90(0), 0);
                var building = new EntityPlacementHistoryEntry(configs.GetImmutableArrayAndClear(),
                    ImmutableArray.Create(new TileSurfaceCopyPasteData(floor, origin.AddX(-4), 2, 1)),
                    ImmutableArray.Create(new TileSurfaceCopyPasteData(marking, origin.AddX(-4), 1, 1)),
                    StaticEntityMassPlacer.ApplyConfigMode.AlwaysApply, false, Native.SerializationContext);
                Native.AddToHistory(building);
                Capture();
                CheckClipboard(History.Count == 2 && History.BuildingCount == 1, "Duplicate terrain copy.");
                m_input.ActivateNewController(ramp);
                ramp.buildRun(ramp.m_start1, start, origin.AddX(35), ramp.m_pieces);
                CheckClipboard(ramp.m_pieces.Count >= 2, "Ramp fixture needs multiple pieces.");
                var foot = ramp.startPieceFoot();
                ramp.copyRunToClipboardAndExit();
                CheckClipboard(placer.IsActive && placer.m_heightAnchor == foot && History.Count == 3,
                    "Ramp height anchor or history insertion lost.");
                var rampEntry = Native.m_historyData.Last;

                FromBuilding(false);
                m_preview.CheckGhost(origin);
                FromTerrain(false);
                CheckClipboard(placer.m_entityPreviews.Count == 1 && ReferenceEquals(placer.m_entityPreviews[0].Key.EntityProto, farm)
                    && placer.m_historyOffsetFromEnd == 2 && placer.m_surfacesToAdd.Count == 1 && placer.m_decalsToAdd.Count == 1
                    && placer.m_surfacesToAdd[0].Width == 2 && placer.m_decalsToAdd[0].SurfaceData.DecalSlimId.Equals(decal.SlimId),
                    "Failed to recall the building with its surface and decal.");
                m_preview.CheckCleared(origin);
                FromBuilding(true);
                FromTerrain(true);
                CheckClipboard(placer.m_entityPreviews.Count >= 2 && placer.m_historyOffsetFromEnd == 0
                    && !placer.m_heightAnchor.HasValue && History.Count == 3 && Native.m_historyData.Count == 2,
                    "Ramp recall inherited the anchor or changed the queue.");
                FromBuilding(false);
                Paste();
                CheckClipboard(placer.IsActive && History.Offset == 0, "Paste did not open the newest building.");
                Native.TryGoBack(ref placer.m_historyOffsetFromEnd, out _);
                m_input.DeactivateController(Native);
                Sync(null!);
                CheckClipboard(!m_active && !placer.IsActive && !m_switchPending, "A stale switch reopened Paste.");
                CheckCapacity(building, rampEntry);
                Paste();
                CheckClipboard(m_active && !placer.IsActive && History.Count == 50, "Evicted building resurfaced on Paste.");
                var files = resolver.Resolve<IFileSystemHelper>();
                var vanilla = resolver.Resolve<Mafi.Core.Entities.Blueprints.BlueprintsLibrary>();
                CheckClipboard(TerrainLibrary.DirectoryFor(files) == System.IO.Path.GetDirectoryName(vanilla.PathToFile),
                    "Terrain library does not share the vanilla Blueprints directory.");
                var previous = History.Current;
                var stored = TerrainLibraryFixtures.RoundTripForPreview(m_preview.MixedSample());
                CheckClipboard(History.Current == previous && History.Count == 50, "Sharing changed clipboard history.");
                Copy(stored);
                m_preview.CheckMixed();
                m_preview.CheckControls();
                CheckMixedCapture();
            }
            finally
            {
                m_input.DeactivateController(copy);
                m_input.DeactivateController(mining);
                m_input.DeactivateController(ramp);
                m_input.DeactivateController(Native);
                m_input.DeactivateController(this);
                s_selectionHud = hud;
                Native.m_historyData.Clear();
                History = new ClipboardHistory();
                m_switchPending = false;
            }

            void CheckMixedCapture()
            {
                s_selectionHud = new HudStateManager();
                m_input.ActivateNewController(mining);
                m_input.ActivateNewController(copy);
                var tool = s_selectionTool!;
                CheckClipboard(!tool.IsTerrain && copy.FilterToolbox.Value.AreEntitiesAllowed,
                    "Mixed Copy needs the native building filter enabled.");
                // Include a nearby real building and an existing terrain cell.
                // Release before the native picker has processed the last edge.
                var building = s_entitiesManager!.GetAllEntitiesOfType<IStaticEntity>()
                    .Where(e => !e.Prototype.CloningDisabled && !e.Prototype.CannotBeBuiltByPlayer)
                    .OrderBy(e => Math.Abs(e.CenterTile.X - origin.X) + Math.Abs(e.CenterTile.Y - origin.Y))
                    .First(e => e.IsSelected(RectangleTerrainArea2i.FromTwoPositions(origin, e.CenterTile.Xy)));
                var end = building.CenterTile.Xy;
                tool.ReleaseTestArea(origin, end);
                CheckClipboard(copy.EntityPlacer.IsActive && !m_active && History.Current is { Terrain: null }
                    && History.Current.Building.Configs.Length > 0, "Mixed Copy failed to prefer buildings.");
                m_input.DeactivateController(copy);
                m_input.ActivateNewController(copy);
                tool = s_selectionTool!;
                tool.CheckMode(false, toggle: true);
                tool.ReleaseTestArea(origin, end);
                CheckClipboard(m_active && !copy.EntityPlacer.IsActive && History.Current?.Terrain != null,
                    "Forced Copy did not prefer terrain in the same area.");
            }

            void Capture()
            {
                m_input.ActivateNewController(copy);
                bool continuous = false;
                void OnClosed(IUnityInputController controller)
                {
                    if (controller == copy) continuous = Native.m_context.TerrainDesignationsRenderer.IsActive;
                }
                m_input.ControllerDeactivated += OnClosed;
                try
                {
                    m_preview.SetTestCursor(origin);
                    s_selectionTool!.ReleaseCopy(origin);
                }
                finally { m_input.ControllerDeactivated -= OnClosed; }
                CheckClipboard(m_active && !copy.IsActive && s_selectionTool == null, "Copy did not yield to Paste.");
                CheckClipboard(continuous && m_preview.Plan != null, "Overlay interrupted or first ghost deferred after Copy.");
            }

            void Paste()
            {
                foreach (var action in ((UnityInputManager)m_input).m_globalActions)
                    if (action.Key.Target == Native && action.Key()) return;
                throw new InvalidOperationException("Registered Paste shortcut did not handle history.");
            }

            void FromBuilding(bool next)
            {
                bool native = next ? Native.TryGoNext(ref placer.m_historyOffsetFromEnd, out _)
                    : Native.TryGoBack(ref placer.m_historyOffsetFromEnd, out _);
                CheckClipboard(!native && m_switchPending && placer.IsActive, "Native callback switched inline.");
                Native.TryGoBack(ref placer.m_historyOffsetFromEnd, out _);
                Sync(null!);
                CheckClipboard(m_active && !placer.IsActive && History.Offset == 1, "Expected exactly one step to terrain.");
            }

            void FromTerrain(bool next)
            {
                var keys = Native.m_context.ShortcutsManager;
                var saved = (keys.m_keyDown, keys.m_keysOn, keys.m_modifiersOn);
                try
                {
                    var chord = Shortcuts.SwitchInHistoryModifier.Current.Primary;
                    keys.m_keyDown = KeyCode.None;
                    keys.m_keysOn = default;
                    keys.m_keysOn.Add(chord.Key == KeyCode.None ? KeyCode.LeftControl : chord.Key);
                    keys.m_modifiersOn = chord.Modifiers;
                    float wheel = next ? 0.05f : -0.05f;
                    CheckClipboard(!HandleHistoryInput(wheel) && HandleHistoryInput(wheel), "History scroll threshold failed.");
                }
                finally { (keys.m_keyDown, keys.m_keysOn, keys.m_modifiersOn) = saved; }
                CheckClipboard(m_active && m_switchPending && !placer.IsActive, "Terrain callback switched inline.");
                Sync(null!);
                CheckClipboard(!m_active && placer.IsActive, "Failed to enter building Paste.");
            }
        }

        private void CheckCapacity(EntityPlacementHistoryEntry building, EntityPlacementHistoryEntry ramp)
        {
            History = new ClipboardHistory();
            Native.m_historyData.Clear();
            TerrainDesignationPattern Pattern(int n, int shift = 0) => TerrainDesignationPattern.Capture(new[]
            {
                new TerrainDesignationSample(shift, 0, Kind.Mining, (shift, shift, shift, shift)),
                new TerrainDesignationSample(shift + 4 * (n + 1), 0, Kind.Dumping, (shift, shift, shift, shift))
            }, out _)!;

            StoreTerrain(Pattern(0));
            Native.AddToHistory(building);
            for (int i = 1; i < 24; i++) StoreTerrain(Pattern(i));
            Native.AddToHistory(ramp);
            for (int i = 24; i < 48; i++) StoreTerrain(Pattern(i));
            StoreTerrain(Pattern(12, 8));
            CheckClipboard(History.Count == 50 && History.Current!.Terrain!.Equals(Pattern(12))
                && History.BuildingCount == 2 && Native.m_historyData.Count == 2, "Terrain promotion evicted an entry.");
            StoreTerrain(Pattern(48));
            CheckClipboard(Native.m_historyData.Count == 2 && History.Count == 50, "Wrong eviction at entry 51.");
            StoreTerrain(Pattern(49));
            CheckClipboard(Native.m_historyData.Count == 1 && Native.m_historyData.Last.Checksum == ramp.Checksum,
                "Evicted building survived in the native queue.");
            Native.AddToHistory(ramp);
            CheckClipboard(History.Count == 50 && Native.m_historyData.Count == 1 && History.Current!.Terrain == null
                && History.Move(false) && History.Current!.Terrain!.Equals(Pattern(49)), "Building promotion changed history order.");
            for (int i = 50; i < 100; i++) StoreTerrain(Pattern(i));
            CheckClipboard(Native.m_historyData.IsEmpty && History.BuildingCount == 0 && !Native.TryGetEntryAt(0, out _),
                "Evicted ramp survived in the native queue.");
        }
    }

    private sealed partial class TerrainPastePreview
    {
        private bool HasSlot(Tile2i tile) => m_renderer.m_terrainDesignationChunks.TryGetValue(tile.ChunkCoord2i, out var chunk)
            && chunk.m_previews.ContainsKey(DesignationData.GetWithinChunkRelIndex(tile));

        internal void SetTestCursor(Tile2i tile)
        {
            m_cursor.m_cursorPosition = new Tile3f((ushort)(tile.X + 2), (ushort)(tile.Y + 2), (short)0);
            m_cursor.m_hasValue = m_cursor.m_isValid = true;
        }

        internal void CheckGhost(Tile2i tile)
        {
            DrawAt(tile.CenterTile2f);
            CheckClipboard(m_drawn.Count == 1 && m_drawn.ContainsKey(tile) && HasSlot(tile), "Missing terrain ghost.");
        }

        internal void CheckCleared(Tile2i tile) =>
            CheckClipboard(m_drawn.Count == 0 && !HasSlot(tile), "Terrain ghost survived exit.");

        internal TerrainDesignationPattern MixedSample() => TerrainDesignationPattern.Capture(new[]
        {
            new TerrainDesignationSample(0, 0, TerrainDesignationKind.Dumping, (0, 0, 0, 0)),
            new TerrainDesignationSample(4, 0, TerrainDesignationKind.Farmland, (0, 0, 0, 0)),
            new TerrainDesignationSample(8, 0, TerrainDesignationKind.Mining, (0, 1, 1, 0))
        }, out _)!;

        internal void CheckMixed()
        {
            var limits = m_cursor.TerrainManager.MinOnLimits;
            var valid = TerrainDesignation.GetOrigin(limits + new RelTile2i(3, 3));
            var middle = valid.AddY(40);
            var blocked = middle.AddX(-4);
            var mining = middle.AddX(4);
            DrawAt(middle.CenterTile2f);
            CheckClipboard(m_drawn.Count == 3 && HasSlot(blocked) && HasSlot(middle) && HasSlot(mining)
                && m_drawn[blocked].Proto == m_blocked && m_drawn[middle].Proto == m_farm
                && m_drawn[mining].Proto == s_miningProto, "Expected red, Farmland and native previews together.");
            DrawAt(middle.AddY(8).CenterTile2f);
            CheckClipboard(!HasSlot(blocked) && !HasSlot(middle) && !HasSlot(mining), "Ghosts survived cursor motion.");
        }

        internal void CheckControls()
        {
            // Use the live registered chords and the game's own matching logic,
            // but isolate the key state for this synchronous callback.
            var keys = m_context.ShortcutsManager;
            var saved = (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn);
            try
            {
                keys.m_keysOn = default;
                Release();
                CheckClipboard(m_choices.Count == 3 && m_choices[0].Button.Parent.Value.AllChildren.Count() == 3,
                    "Expected only the three force buttons in the paste toolbar group.");
                CheckOverride(null);
                foreach (var choice in m_choices)
                {
                    choice.Button.clicked();
                    CheckOverride(choice.Type);
                    choice.Button.clicked();
                    CheckOverride(null);
                    Press(choice.Key);
                    CheckOverride(choice.Type);
                    choice.Button.clicked();
                    CheckOverride(null);
                    choice.Button.clicked();
                    Press(choice.Key);
                    CheckOverride(null);
                }
                m_choices[0].Button.clicked();
                m_choices[1].Button.clicked();
                CheckOverride(m_choices[1].Type);
                Press(m_choices[1].Key);
                CheckOverride(null);
                var before = m_layout!;
                var buttons = ((Toolbox)m_toolbar.AllChildren.Last()).m_toolboxItems;
                CheckClipboard(buttons[0] == m_snapButton && buttons[3] == m_gridButton
                    && !buttons[4].m_btn.ButtonElement.enabledInHierarchy, "Unexpected snap, grid or settings slot.");
                var grid = Shortcuts.DragFillGrid.Current;
                var chord = grid.Primary.IsEmpty ? grid.Secondary : grid.Primary;
                keys.m_modifiersOn = chord.Modifiers;
                if (chord.Key != KeyCode.None) keys.m_keysOn.Add(chord.Key);
                UpdateControls();
                CheckClipboard(m_gridButton.m_btn.IsSelected(), "Drag fill grid did not light up.");
                Release();
                CheckClipboard(!m_gridButton.m_btn.IsSelected(), "Drag fill grid stayed pressed.");
                buttons[1].m_btn.clicked();
                CheckClipboard(m_layout!.Width == before.Height && m_layout.Height == before.Width, "Rotate click failed.");
                var rotated = m_layout;
                buttons[2].m_btn.clicked();
                CheckClipboard(!m_layout[0].Equals(rotated[0]) || !m_layout[2].Equals(rotated[2]), "Flip click failed.");
                buttons[5].m_btn.clicked();
                CheckClipboard(m_offset == -1, "Lower click failed.");
                buttons[6].m_btn.clicked();
                CheckClipboard(m_offset == 0, "Raise click failed.");
                m_layout = before;
                Press(Shortcuts.Rotate);
                CheckClipboard(m_layout!.Width == before.Height && m_layout.Height == before.Width, "Rotation failed.");
                var turned = m_layout;
                Press(Shortcuts.Flip);
                Press(Shortcuts.Flip);
                CheckClipboard(m_layout[0].Equals(turned[0]), "Flipping twice changed the layout.");
                Press(Shortcuts.LowerDown, shift: true);
                CheckClipboard(m_offset == -1, "Shift changed the height step.");
                Release();
                Select(TerrainDesignationPattern.Capture(new[]
                    { new TerrainDesignationSample(0, 0, Kind.Leveling, (0, 0, 0, 0)) }, out _)!);
                Press(Shortcuts.RaiseUp, shift: true);
                Release();
                CheckClipboard(m_offset == 1, "Raise did not advance one level.");
                foreach (var designation in s_desigManager!.Designations)
                {
                    var tile = designation.OriginTileCoord.AddX(4);
                    if (!Allows((tile.X, tile.Y), Kind.Leveling)) continue;
                    var cursor = tile.CenterTile2f;
                    int ground = m_cursor.TerrainManager.GetHeight(cursor).TilesHeightRounded.Value;
                    DrawAt(cursor);
                    int snapped = Plan!.Elevation;
                    if (snapped == ground + 1) continue;
                    var last = Plan;
                    DrawAt(cursor);
                    CheckClipboard(Plan == last, "Stationary preview rebuilt without a change.");
                    CheckClipboard(!m_snapButton.m_btn.IsSelected(), "New paste started with snapping disabled.");
                    Press(Shortcuts.LiftSnapping);
                    Release();
                    DrawAt(cursor);
                    CheckClipboard(m_snapButton.m_btn.IsSelected() && Plan!.Elevation == ground + 1
                        && s_clipboard!.IsActive && !s_farmlandTool!.IsActive,
                        "Snap shortcut lost to Farmland or reverted on key release.");
                    m_snapButton.m_btn.clicked();
                    DrawAt(cursor);
                    CheckClipboard(!m_snapButton.m_btn.IsSelected() && Plan!.Elevation == snapped && m_offset == 1,
                        "Snap button did not restore alignment with the same offset.");
                    var original = Shortcuts.LiftSnapping.Current;
                    try
                    {
                        Shortcuts.LiftSnapping.Current = Shortcuts.TrainTrackSnapping.Default;
                        Press(Shortcuts.LiftSnapping);
                        HandleCornerModeInput();
                        Release();
                        DrawAt(cursor);
                        CheckClipboard(m_snapButton.m_btn.IsSelected() && !s_cornerModeActive && Plan!.Elevation == ground + 1,
                            "Remapped snapping did not use the lift action.");
                        Press(Shortcuts.LiftSnapping);
                        Release();
                        DrawAt(cursor);
                        CheckClipboard(!m_snapButton.m_btn.IsSelected() && Plan!.Elevation == snapped,
                            "Second press did not restore snapping.");
                    }
                    finally { Shortcuts.LiftSnapping.Current = original; }
                    s_log.Info($"[ATD Regression] terrain-planner OK tile={tile} offset=+1 levels={snapped},{ground + 1},{snapped} forceToggles={m_choices.Count} snapToggle=OK rebind=OK");
                    return;
                }
                throw new InvalidOperationException("No non-flat join in the fixture world.");
            }
            finally
            {
                (keys.m_keyDown, keys.m_keyUp, keys.m_keysOn, keys.m_modifiersOn) = saved;
            }

            void CheckOverride(Kind? expected)
            {
                CheckClipboard(m_override == expected, $"Unexpected override {m_override}, expected {expected}.");
                foreach (var choice in m_choices)
                {
                    bool selected = choice.Type == expected;
                    string hint = (selected ? choice.Forced : choice.Force).TranslatedString;
                    CheckClipboard(choice.Button.IsSelected() == selected
                        && choice.Button.ExistingTooltip.ValueOrNull is SimpleTooltipPromise tooltip
                        && tooltip.Text.Value == $"{hint} [{choice.Key.Current.ToNiceStringLong()}]",
                        $"Incorrect button state or tooltip for {choice.Type}.");
                }
            }

            void Release()
            {
                keys.m_keyDown = keys.m_keyUp = KeyCode.None;
                keys.m_modifiersOn = KbModifiers.None;
                keys.m_keysOn.Clear();
                UpdateControls();
            }

            void Press(KbHandle handle, bool shift = false)
            {
                Release();
                var chord = handle.Current.Primary.IsEmpty ? handle.Current.Secondary : handle.Current.Primary;
                keys.m_keyDown = chord.Key;
                keys.m_keysOn.Add(chord.Key);
                keys.m_modifiersOn = chord.Modifiers | (shift ? KbModifiers.LeftShift : KbModifiers.None);
                CheckClipboard(s_clipboard!.InputUpdate(), $"Paste did not consume {handle}.");
                UpdateControls();
            }
        }
    }
}
#endif
