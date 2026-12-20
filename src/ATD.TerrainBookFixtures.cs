#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AutoTerrainDesignations.Blueprints;
using AutoTerrainDesignations.Clipboard;
using CoI.AutoHelpers.BlueprintUI;
using Mafi;
using Mafi.Core;
using Mafi.Core.UiState;
using Mafi.Localization;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui.Blueprints;
using Mafi.Unity.Ui.Controllers.Tools;
using Mafi.Unity.UiStatic;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using UI = UnityEngine.UIElements;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    internal static void TestTerrainBook(bool capture = false)
    {
        const string prefix = "[ATD Regression] terrain-book ";
        try
        {
            if (!s_regressionPaused || s_clipboard is not { } clipboard || s_selectionLabResolver is not { } resolver
                || s_selectionTool != null || clipboard.History.Count != 0 || !IsFarmlandToolAvailable)
                throw new InvalidOperationException("Use a fresh paused lab session with an empty clipboard and Farmland.");
            var controller = resolver.Resolve<BlueprintsWindow.Controller>();
            var copy = resolver.Resolve<CopyPasteEntityInputController>();
            if (controller.IsActive || copy.InputManager.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool))
                throw new InvalidOperationException("Close tools and the book before starting.");
            var book = controller.Window.m_tabs.GetAllTabs().OfType<TerrainBookTab>().Single();
            var updates = copy.Context.GameLoopEvents.SyncUpdate;
            var listener = new object();
            var steps = book.CheckBook(clipboard, capture);
            int next = 0;
            updates.AddNonSaveable(listener, Advance);
            void Advance(GameTime time)
            {
                if (UnityEngine.Time.frameCount < next) return;
                try
                {
                    if (steps.MoveNext()) { next = UnityEngine.Time.frameCount + steps.Current; return; }
                    updates.RemoveNonSaveable(listener, Advance);
                    s_log.Info(prefix + "OK new, capture, save, update, file status, inline edits, layout, terrain moves, reopen, export, import, duplicate names, folders, tab switching, error, placement, cancellation, recall");
                }
                catch (Exception ex)
                {
                    updates.RemoveNonSaveable(listener, Advance);
                    steps.Dispose();
                    s_log.Warning(prefix + "FAIL " + ex);
                }
            }
        }
        catch (Exception ex) { s_log.Warning(prefix + "FAIL " + ex); }
    }

    private sealed partial class TerrainSelectionTool
    {
        internal void CancelBookCapture() => Exit();
    }

    private sealed partial class TerrainClipboard
    {
        internal void CancelBookTest() => CancelPlacement();

        internal void EndBookTest()
        {
            if (m_active) m_input.DeactivateController(this);
            History = new ClipboardHistory();
        }
    }

    private sealed partial class TerrainBookTab
    {
        private string? m_testDirectory;

        private static void CheckDimensions(IEnumerable<UiComponent> children, int x, int y, int height)
        {
            var dimensions = children.OfType<BlueprintSizeSection>().Single();
            CheckClipboard(dimensions.AllChildren.First() is Label heading
                && heading.GetText().Value == AtdLocalization.BookDimensionsHeading.TranslatedString, "Missing Dimensions heading.");
            var values = dimensions.AllChildren.OfType<Row>().Single().AllChildren.OfType<BookStat>()
                .Select(pair => pair.AllChildren.OfType<Label>().Single().GetText().Value);
            CheckClipboard(values.SequenceEqual(new[] { $"{x} × {y}", height.ToString() }),
                "Unexpected footprint or vertical span in the blueprint detail.");
        }

        private void CheckLayout(BlueprintMoveControls moves)
        {
            var children = m_detail.AllChildren;
            var box = moves.Move.WorldBound;
            CheckClipboard(box.width > 0 && box.width == box.height && moves.AllChildren.All(b =>
                b.WorldBound.size == box.size && b.WorldBound.yMin == box.yMin && b.ExistingTooltip.HasValue),
                "Move controls need matching square bounds, alignment and tooltips.");
            float scale = UiScaleHelper.GetCurrentScaleFloat();
            foreach (var button in moves.AllChildren.OfType<ButtonIcon>())
            {
                var face = button.WorldBound;
                var icon = button.Icon.WorldBound;
                var offset = (icon.center - face.center) * scale;
                CheckClipboard(Math.Abs(offset.x) <= 1 && Math.Abs(offset.y) <= 1
                    && icon.width >= face.width * 0.8f && icon.height >= face.height * 0.8f
                    && icon.width <= face.width && icon.height <= face.height,
                    $"Move icon misplaced at scale {scale}. Button {face}, icon {icon}.");
            }
            s_log.Info($"[ATD Regression] Terrain Move button {box.size * scale}, icon {moves.Move.Icon.WorldBound.size * scale} pixels at scale {scale}.");
            var dimensions = children.OfType<BlueprintSizeSection>().Single();
            var editorTop = children.OfType<BlueprintDetailBase.DescriptionEditor>().Single().WorldBound.yMin;
            var stats = dimensions.AllChildren.OfType<Row>().Single().AllChildren.OfType<BookStat>().ToArray();
            CheckClipboard(stats.Length == 2, "Terrain needs both footprint and height.");
            foreach (var pair in stats)
            {
                var stat = pair.AllChildren.OfType<Icon>().Single();
                var icon = stat.WorldBound;
                CheckClipboard(stat.ExistingTooltip.HasValue && Math.Abs((icon.height - 25) * scale) <= 1
                    && Math.Abs((icon.width - 25) * scale) <= 1 && icon.yMax < dimensions.WorldBound.yMax
                    && icon.yMax < editorTop, $"Terrain dimension icon misplaced or missing its tooltip. Icon {icon}, editor {editorTop}.");
            }
        }

        private BlueprintMoveControls TerrainMoves() =>
            m_detail.AllChildren.SelectMany(c => c.AllChildren).OfType<BlueprintMoveControls>().Single();

        private IEnumerable<int> CheckTerrainPicker(Guid folder, Guid original, Guid duplicate, Action<string> screenshot)
        {
            const string literal = "<b>Ramps</b>";
            var target = m_library.AddFolder(folder, literal);
            Navigate(folder, duplicate);
            MovePicker<TerrainLibraryItem> ChooseDestination()
            {
                TerrainMoves().Move.clicked();
                var picker = (MovePicker<TerrainLibraryItem>)m_window.ChildWindow.Value;
                CheckClipboard(!picker.Confirm.ButtonElement.enabledSelf, "Terrain picker allowed a no-op move.");
                var child = picker.Folders.AllChildren.OfType<ButtonIconText>().Single();
                CheckClipboard(child.Label.GetText().Value == literal
                    && !((UnityEngine.UIElements.TextElement)child.Label.RootElement).enableRichText,
                    "Folder name in the picker was interpreted as markup.");
                child.clicked();
                CheckClipboard(picker.Confirm.ButtonElement.enabledSelf, "Terrain destination was disabled.");
                return picker;
            }
            var destination = ChooseDestination();
            yield return 6;
            screenshot("picker");
            yield return 4;
            destination.CloseNoFade();
            CheckClipboard(m_selected == duplicate && m_library.ParentOf(duplicate).Id == folder, "Cancel moved a blueprint.");
            ChooseDestination().Confirm.clicked();
            CheckClipboard(m_selected == duplicate && m_folder == target && m_library.ParentOf(original).Id == folder,
                "Terrain move did not follow the right duplicate.");
            TerrainMoves().Move.clicked();
            var back = (MovePicker<TerrainLibraryItem>)m_window.ChildWindow.Value;
            back.Folders.AllChildren.OfType<ButtonIcon>().Single().clicked();
            back.Confirm.clicked();
            CheckClipboard(m_selected == duplicate && m_folder == folder && m_library.Find(target).Children.Count == 0,
                "Moving back through the parent button failed.");
            m_library.Delete(target);
        }

        private IEnumerable<int> CheckTileDragging(Guid folder, Guid original, Guid duplicate, Action<string> screenshot)
        {
            var target = m_library.AddFolder(folder, "Destination");
            Navigate(folder, duplicate);
            yield return 6;

            // A synthetic mouse shares capture with the desktop cursor. Use a separate
            // touch pointer so real mouse movement cannot displace the tile between frames.
            UnityEngine.Vector2 pointer = default;
            UnityEngine.Touch Touch(UnityEngine.TouchPhase phase, UnityEngine.Vector2 delta = default) =>
                new() { fingerId = 0, position = pointer, deltaPosition = delta, phase = phase };

            ButtonRow Start(Guid id, ButtonRow destination, float offset = 0)
            {
                var source = m_tiles[id];
                var start = source.WorldBound.center;
                pointer = start;
                using var down = UI.PointerDownEvent.GetPooled(Touch(UnityEngine.TouchPhase.Began), UnityEngine.EventModifiers.None);
                source.RootElement.SendEvent(down);
                pointer = destination.WorldBound.center + new UnityEngine.Vector2(offset, 0);
                using var move = UI.PointerMoveEvent.GetPooled(Touch(UnityEngine.TouchPhase.Moved, pointer - start), UnityEngine.EventModifiers.None);
                source.RootElement.SendEvent(move);
                CheckClipboard(m_drag != null && m_placeholder.HasParent, "Tile did not start dragging.");
                return source;
            }

            void Release(ButtonRow source)
            {
                using var up = UI.PointerUpEvent.GetPooled(Touch(UnityEngine.TouchPhase.Ended), UnityEngine.EventModifiers.None);
                source.RootElement.SendEvent(up);
                CheckClipboard(m_drag == null && !m_marker.HasParent && !m_placeholder.HasParent, "Drop left a floating tile.");
            }

            var before = m_library.Root;
            var tile = Start(duplicate, m_tiles[original], -40);
            yield return 5;
            CheckClipboard(m_marker.IsAttached && m_marker.WorldBound.width > 0,
                $"Missing insertion marker. Dragging {m_drag != null}, marker {m_marker.WorldBound}, tile {tile.WorldBound}, destination {m_tiles[original].WorldBound}.");
            screenshot("drag");
            yield return 4;
            CheckClipboard((tile.WorldBound.center - pointer).magnitude < 5f,
                $"Floating tile lost its grab point. Tile {tile.WorldBound}, pointer {pointer}.");
            m_drag!.CancelDrag();
            Release(tile);
            CheckClipboard(m_drag == null && !m_marker.HasParent && !m_placeholder.HasParent
                && m_library.Root == before && tile.IsAttached, "Cancel lost the tile or wrote the library.");
            yield return 4;
            tile = Start(original, m_tiles[target], 72);
            yield return 4;
            Release(tile);
            CheckClipboard(m_library.Find(folder).Children.Select(i => i.Id).SequenceEqual(new[] { duplicate, target, original })
                && m_selected == original, "Mixed reorder counted Up or the source gap.");
            yield return 5;
            tile = Start(original, m_tiles[target]);
            yield return 4;
            Release(tile);
            CheckClipboard(m_folder == folder && m_library.ParentOf(original).Id == target, "Folder drop failed.");
            var container = m_library.AddFolder(folder, "Container");
            Navigate(folder);
            yield return 5;
            tile = Start(target, m_tiles[container]);
            yield return 4;
            Release(tile);
            CheckClipboard(m_library.ParentOf(target).Id == container && m_library.ParentOf(original).Id == target,
                "Dropping a folder lost its contents.");
            Navigate(container);
            yield return 5;
            tile = Start(target, m_items.AllChildren.OfType<TerrainTile>().Single(t => t.Up));
            yield return 4;
            Release(tile);
            CheckClipboard(m_library.ParentOf(target).Id == folder, "Dropping a folder on Up failed.");
            m_library.Delete(container);
            Navigate(target);
            yield return 5;
            tile = Start(original, m_items.AllChildren.OfType<TerrainTile>().Single(t => t.Up));
            yield return 4;
            Release(tile);
            CheckClipboard(m_folder == target && m_library.ParentOf(original).Id == folder, "Dropping on Up failed.");
            m_library.Delete(target);
            Navigate(folder);
            yield return 5;
            tile = Start(original, m_tiles[duplicate], -40);
            yield return 4;
            Release(tile);
            CheckClipboard(m_library.Find(folder).Children[0].Id == original, "Reordering same-name entries failed.");
        }

        private IEnumerable<int> CheckMixedPreview(Guid folder, Tile2i origin, Action<string> screenshot)
        {
            var ring = TerrainDesignationPattern.Capture(
                from x in Enumerable.Range(0, 5)
                from y in Enumerable.Range(0, 5)
                where x == 0 || x == 4 || y == 0 || y == 4
                let edge = x == 0 ? TerrainDesignationKind.Mining : x == 4 ? TerrainDesignationKind.Dumping
                    : y == 0 ? TerrainDesignationKind.Leveling : TerrainDesignationKind.Farmland
                select new TerrainDesignationSample(4 * x, 4 * y, edge, (0, 0, 0, 0)), out _)!;
            var sample = m_library.AddBlueprint(folder, "Mixed ring", "Four types surround a transparent 3 × 3 gap.",
                ring, GameVersion.FULL_VERSION, AutoTerrainDesignationsMod.ModVersion);
            Navigate(folder, sample);
            // Three siblings make a duplicate callback observable even if the move clamps at the edge.
            TerrainMoves().Earlier.clicked();
            CheckClipboard(m_selected == sample && m_library.Find(folder).Children[1].Id == sample,
                "One click should move the last terrain blueprint to the middle.");
            TerrainMoves().Later.clicked();
            CheckClipboard(m_selected == sample && m_library.Find(folder).Children[2].Id == sample,
                "One click should return the terrain blueprint to the end.");
            yield return 6;
            CheckDimensions(m_detail.AllChildren, 20, 20, 0);
            var counts = m_detail.AllChildren.SelectMany(c => c.AllChildren).OfType<BookStat>();
            CheckClipboard(counts.Select(c => c.AllChildren.OfType<Label>().Single().GetText().Value)
                .SequenceEqual(new[] { "5", "5", "3", "3" }), "Mixed pattern counts changed.");
            screenshot("terrain");
            yield return 4;
            var previous = File.ReadAllBytes(m_library.PathToFile);
            CheckClipboard(m_update.ExistingTooltip.HasValue && m_update.IsAttached
                && m_status.ExistingTooltip.ValueOrNull is SimpleTooltipPromise tip
                && tip.Text.Value.Contains(m_library.PathToFile) && tip.Text.Value.Contains(Tr.Blueprint__NumberOfBackups.Format(5).Value),
                "Missing Update action or incorrect terrain library path and backup count.");
            m_update.clicked();
            yield return 4;
            CheckClipboard(!m_controller.IsActive && s_selectionTool is { IsTerrain: true },
                "Update did not activate terrain capture.");
            s_selectionTool!.CancelBookCapture();
            yield return 4;
            CheckClipboard(Active && m_selected == sample && m_folder == folder
                && File.ReadAllBytes(m_library.PathToFile).SequenceEqual(previous), "Cancel changed the saved pattern.");
            m_update.clicked();
            yield return 4;
            using (File.OpenRead(m_library.PathToFile)) s_selectionTool!.ReleaseCopy(origin);
            yield return 4;
            CheckClipboard(Active && m_selected == sample && m_window.ChildWindow.HasValue
                && m_status.GetText().Value == Tr.BlueprintLibStatus__FailedToSave.TranslatedString
                && m_library.Find(sample).Pattern!.Equals(ring) && File.ReadAllBytes(m_library.PathToFile).SequenceEqual(previous),
                "Update failure did not preserve the blueprint or display a save error.");
            m_window.ChildWindow.Value.CloseNoFade();
            m_update.clicked();
            yield return 4;
            s_selectionTool!.ReleaseCopy(origin);
            yield return 6;
            var updated = m_library.Find(sample);
            CheckClipboard(Active && m_selected == sample && m_folder == folder && !m_window.ChildWindow.HasValue
                && updated.Name == "Mixed ring" && updated.Description == "Four types surround a transparent 3 × 3 gap."
                && updated.Pattern?.Cells.Count == 1 && m_library.Find(folder).Children[2].Id == sample
                && File.ReadAllBytes(m_library.PathToFile + ".bak0").SequenceEqual(previous),
                "Update failed to refresh the original entry in place.");
            var (nw, ne, se, sw) = updated.Pattern!.Cells.Single().Deltas;
            var corners = new[] { nw, ne, se, sw };
            CheckDimensions(m_detail.AllChildren, 4, 4, corners.Max() - corners.Min());
            m_delete.clicked();
            ((Prompt)m_window.ChildWindow.Value).Accept.clicked();
            CheckClipboard(m_selected == Guid.Empty && m_library.Find(folder).Children.Count == 2 && !m_delete.ButtonElement.enabledSelf,
                "Delete did not clear the selection and disable the footer.");
        }

        internal IEnumerator<int> CheckBook(TerrainClipboard clipboard, bool capture)
        {
            var directory = Path.Combine(Path.GetTempPath(), "ATD-Book-" + Guid.NewGuid().ToString("N"));
            var screenshots = new List<string>();
            void Screenshot(string name)
            {
                if (!capture) return;
                var output = Directory.CreateDirectory(directory + "-screens").FullName;
                var path = Path.Combine(output, name + ".png");
                screenshots.Add(path);
                s_log.Info($"[ATD Regression] Book screenshot at scale {UiScaleHelper.GetCurrentScaleFloat()}: {path}");
                UnityEngine.ScreenCapture.CaptureScreenshot(path, 1);
            }
            var oldFilters = m_filters;
            var oldHud = s_selectionHud;
            var saved = (m_folder, m_selected, m_query, m_page);
            var revision = CurrentTerrainDesignationRevision;
            var originalTab = m_window.m_tabs.ActiveTabIndex ?? 0;
            var origin = s_desigManager!.Designations.Select(d => d.OriginTileCoord)
                .First(t => !s_farmlandIntent.ContainsKey(t) && ReadOrdinaryDesignation(t) != null);
            try
            {
                s_selectionHud = new HudStateManager();
                m_filters = new TerrainSelection(s_selectionHud, "BlueprintPlace");
                m_testDirectory = directory;
                Reopen();
                yield return 6;
                CheckClipboard(Active && m_visible && m_new.ResolvedWidth > 0 && m_import.ResolvedWidth > 0
                    && m_status.GetText().Value == Tr.BlueprintLibStatus__Synchronized.TranslatedString
                    && m_status.ExistingTooltip.HasValue && m_status.ResolvedWidth > 0 && !m_export.ButtonElement.enabledSelf
                    && !m_delete.ButtonElement.enabledSelf && !Directory.Exists(directory), "Empty library footer is incorrect.");
                CreateItem();
                Save("Ramps");
                var folder = m_selected;
                CheckClipboard(!m_update.IsAttached && m_open.IsVisible() && m_export.ButtonElement.enabledSelf,
                    "A folder needs Open and Export without Update.");
                m_open.clicked();
                m_new.clicked();
                yield return 4;
                CheckClipboard(!m_controller.IsActive && s_selectionTool is { IsTerrain: true },
                    "New from selection did not activate terrain capture.");
                s_selectionTool!.ReleaseCopy(origin);
                yield return 4;
                Save("Original");
                var original = m_selected;
                yield return 4;
                CheckClipboard(original != Guid.Empty && m_folder == folder && m_large != null && m_export.ResolvedWidth > 0
                    && m_place.ResolvedWidth > 0 && clipboard.History.Count == 0, "Missing saved detail or capture touched history.");
                CheckClipboard(m_path.AllChildren.First() is ButtonIcon && m_items.AllChildren.Count() == 2,
                    "Missing terrain root or parent tile.");
                var (nw, ne, se, sw) = m_library.Find(original).Pattern!.Cells.Single().Deltas;
                var corners = new[] { nw, ne, se, sw };
                CheckDimensions(m_detail.AllChildren, 4, 4, corners.Max() - corners.Min());
                var moves = TerrainMoves();
                CheckLayout(moves);
                CheckClipboard(!moves.Earlier.ButtonElement.enabledSelf && !moves.Later.ButtonElement.enabledSelf,
                    "A lone blueprint had an enabled reorder button.");
                var beforeSize = m_detail.AllChildren.TakeWhile(c => c is not BlueprintSizeSection).ToArray();
                CheckClipboard(beforeSize.Length >= 2 && beforeSize[beforeSize.Length - 2] is Label heading
                    && heading.GetText().Value == AtdLocalization.BookDesignationsHeading.TranslatedString,
                    "Expected the Designations heading and counts directly before Dimensions.");
                var stat = beforeSize.Last().AllChildren.OfType<BookStat>().Single();
                CheckClipboard(stat.AllChildren.OfType<Icon>().Single().ExistingTooltip.HasValue &&
                    stat.AllChildren.OfType<Label>().Single().GetText().Value == "1", "Expected one icon with a tooltip and count.");
                var name = m_detail.AllChildren.OfType<BlueprintDetailBase.TitleWithRename>().Single();
                name.StartRename();
                name.m_titleField.Text("Test");
                name.m_saveIcon.clicked();
                var desc = m_detail.AllChildren.OfType<BlueprintDetailBase.DescriptionEditor>().Single();
                desc.m_descField.m_textField.value = "Inline description";
                desc.m_buttons.AllChildren.OfType<ButtonIcon>().First().clicked();
                yield return 4;
                var kind = m_library.Find(original).Pattern!.Cells.Single().OriginalType;
                var filters = m_placement.AllChildren.OfType<Row>().Last();
                CheckClipboard(m_update.WorldBound.xMin > m_place.WorldBound.xMax
                    && m_update.WorldBound.yMin == m_place.WorldBound.yMin
                    && m_update.WorldBound.height == m_place.WorldBound.height
                    && filters.WorldBound.xMin >= m_update.WorldBound.xMax
                    && m_place.WorldBound.yMax < m_actions.WorldBound.yMin
                    && filters.WorldBound.yMax < m_actions.WorldBound.yMin
                    && m_delete.WorldBound.yMin == m_export.WorldBound.yMin && m_status.WorldBound.xMax < m_export.WorldBound.xMin,
                    $"Placement or footer layout changed. Place {m_place.WorldBound}, Update {m_update.WorldBound}, filters {filters.WorldBound}.");
                var filter = (ButtonIcon)filters.AllChildren.ElementAt((int)kind - 1);
                var before = m_large;
                filter.clicked();
                Place();
                CheckClipboard(!m_filters[kind] && m_controller.IsActive && m_large == before && clipboard.History.Count == 0,
                    "Empty placement filter changed the preview or opened Paste.");
                filter.clicked();
                m_controller.DeactivateSelf();
                yield return 4;
                Reopen();
                yield return 4;
                CheckClipboard(m_selected == original && m_library.Find(original).Pattern?.Cells.Count == 1
                    && m_library.Find(original).Name == "Test" && m_library.Find(original).Description == "Inline description",
                    "Save or inline edits did not reopen.");
                m_export.clicked();
                var text = m_share.m_textToCopy;
                CheckClipboard(m_share.IsOpen && text.StartsWith("ATD1:", StringComparison.Ordinal), "Missing export.");
                m_share.CloseNoFade();
                m_import.clicked();
                CheckClipboard(m_share.IsOpen && !HandleImport(m_share, "ATD1:bad") && m_share.IsOpen
                    && m_library.Find(folder).Children.Count == 1, "Failed import modified the library or dismissed the dialog.");
                HandleImport(m_share, text);
                var duplicate = m_selected;
                CheckClipboard(duplicate != original && m_library.Find(duplicate).Name == "Test"
                    && m_library.Find(folder).Children.Count == 2, "Duplicate import failed.");
                TerrainMoves().Earlier.clicked();
                CheckClipboard(m_selected == duplicate && m_library.Find(folder).Children[0].Id == duplicate,
                    "Moving a terrain blueprint left lost the selection or changed the wrong duplicate.");
                TerrainMoves().Later.clicked();
                CheckClipboard(m_selected == duplicate && m_library.Find(folder).Children[1].Id == duplicate,
                    "Moving a terrain blueprint right failed.");

                foreach (int frames in CheckTerrainPicker(folder, original, duplicate, Screenshot)) yield return frames;
                foreach (int frames in CheckTileDragging(folder, original, duplicate, Screenshot)) yield return frames;
                foreach (int frames in CheckMixedPreview(folder, origin, Screenshot)) yield return frames;
                Navigate(folder, duplicate);
                m_window.m_tabs.SwitchToTab(0);
                var libraryPath = Path.Combine(directory, "TerrainDesignationBlueprints.data");
                var unchanged = File.ReadAllBytes(libraryPath);
                NativeDialog.SetForStringImport().OpenIn(m_window);
                CheckClipboard(!HandleImport(NativeDialog, text), "Terrain string reached native import.");
                m_window.ChildWindow.Value.CloseNoFade();
                CheckClipboard(!Active && m_pendingText == null && File.ReadAllBytes(libraryPath).SequenceEqual(unchanged),
                    "Canceling the switch to Terrain changed the library or retained text.");
                NativeDialog.SetForStringImport().OpenIn(m_window);
                CheckClipboard(!HandleImport(NativeDialog, text), "Terrain string reached native import.");
                AcceptSwitch();
                yield return 4;
                CheckClipboard(Active && m_pendingText == text && m_acceptImport.ResolvedWidth > 0
                    && m_library.Find(folder).Children.Count == 2, "Tab switch lost or imported data.");
                Navigate(Guid.Empty);
                m_acceptImport.clicked();
                CheckClipboard(m_library.Root.Children.Count == 2 && m_library.Find(folder).Children.Count == 2,
                    "Retained text did not import into the chosen destination.");
                // Stop before committing a native import. The live Library belongs to the player.
                foreach (var native in new[] { "B4:AAAA", "F4:AAAA", "https://coigame.com/Blueprint/9/Filter-Media?v=3" })
                {
                    unchanged = File.ReadAllBytes(libraryPath);
                    CheckClipboard(HandleImport(NativeDialog, native), "Library import was intercepted.");
                    m_import.clicked();
                    HandleImport(m_share, native);
                    m_window.ChildWindow.Value.CloseNoFade();
                    CheckClipboard(Active && m_pendingText == null && File.ReadAllBytes(libraryPath).SequenceEqual(unchanged),
                        "Canceling the switch to Library changed the library or retained text.");
                    m_import.clicked();
                    HandleImport(m_share, native);
                    AcceptSwitch();
                    CheckClipboard(!Active && m_pendingText == native, "Switching to Library lost the native text.");
                    m_pendingBar.AllChildren.OfType<ButtonText>().Last().clicked();
                    m_window.m_tabs.SwitchToTab(this);
                    CheckClipboard(m_pendingText == null && File.ReadAllBytes(libraryPath).SequenceEqual(unchanged), "Canceling a pending import wrote data.");
                }
                Navigate(Guid.Empty, folder);
                m_export.clicked();
                var tree = m_share.m_textToCopy;
                m_share.CloseNoFade();
                m_import.clicked();
                HandleImport(m_share, tree);
                CheckClipboard(m_library.Find(m_selected).Children.Count == 2 && m_selected != folder, "Folder round trip failed.");
                Navigate(folder, duplicate);
                yield return 4;
                CheckClipboard(clipboard.History.Count == 0, "Sharing polluted history.");
                m_place.clicked();
                yield return 4;
                CheckClipboard(!m_controller.IsActive && clipboard.IsActive && clipboard.History.Count == 1
                    && clipboard.History.Current!.Terrain!.Equals(m_library.Find(duplicate).Pattern), "Place did not open terrain paste.");
                clipboard.CancelBookTest();
                yield return 4;
                CheckClipboard(m_controller.IsActive && Active && m_folder == folder && m_selected == duplicate,
                    "Cancel did not restore the second same-name item.");
                m_controller.DeactivateSelf();
                clipboard.PasteNewest();
                clipboard.CancelBookTest();
                CheckClipboard(!m_controller.IsActive && revision == CurrentTerrainDesignationRevision, "Recall reopened book or world changed.");
                CheckClipboard(m_thumbnails.Count == 0 && m_large == null, "Closing the book retained preview textures.");
                // Exercise protected states only in this test's disposable folder.
                string path = Path.Combine(directory, "TerrainDesignationBlueprints.data");
                Reopen();
                using (File.OpenRead(path))
                {
                    try { m_library.Edit(duplicate, "Blocked", ""); }
                    catch (IOException) { }
                }
                CheckClipboard(m_status.GetText().Value == Tr.BlueprintLibStatus__FailedToSave.TranslatedString
                    && m_library.Find(duplicate).Name == "Test", "Failed save reported synchronization or changed the name.");
                m_library.Edit(duplicate, "Retry", "");
                CheckClipboard(m_status.GetText().Value == Tr.BlueprintLibStatus__Synchronized.TranslatedString,
                    "Successful retry did not clear the save error.");
                m_controller.DeactivateSelf();
                File.WriteAllText(path, "broken");
                Reopen();
                CheckClipboard(m_library.State == TerrainLibraryState.Damaged && m_library.BackupDateUtc.HasValue
                    && !m_body.HasParent && File.ReadAllText(path) == "broken", "Damaged library did not stay protected.");
                var restore = AllChildren.Single().AllChildren.OfType<ButtonText>().First();
                restore.clicked();
                CheckClipboard(m_library.State == TerrainLibraryState.Ready && m_body.HasParent,
                    "Confirming recovery did not restore the book.");
                const string newer = "{\"version\":999}";
                File.WriteAllText(path, newer);
                Reload();
                CheckClipboard(m_library.State == TerrainLibraryState.UpdateRequired && !m_body.HasParent
                    && AllChildren.Single().AllChildren.OfType<ButtonText>().Count() == 1 && File.ReadAllText(path) == newer,
                    "Future library offered recovery or changed on disk.");
                if (capture)
                {
                    // Unity writes captures after rendering and only logs failures to Player.log.
                    bool Ready(string path) => File.Exists(path) && new FileInfo(path).Length > 0;
                    for (int i = 0; i < 60 && !screenshots.All(Ready); i++) yield return 1;
                    CheckClipboard(screenshots.Count == 3 && screenshots.All(Ready),
                        "Missing book screenshots. Run with the game visible and check Player.log.");
                }
            }
            finally
            {
                if (s_selectionTool != null) s_selectionTool.Owner.InputManager.DeactivateController(s_selectionTool.Owner);
                clipboard.EndBookTest();
                if (m_controller.IsActive) m_controller.DeactivateSelf();
                m_window.m_tabs.SwitchToTab(originalTab);
                s_selectionHud = oldHud;
                m_filters = oldFilters;
                (m_folder, m_selected, m_query, m_page) = saved;
                m_search.SetValue(m_query.AsLoc());
                m_testDirectory = null;
                if (Directory.Exists(directory))
                {
                    foreach (var file in Directory.GetFiles(directory)) File.Delete(file);
                    Directory.Delete(directory);
                }
            }

            void Save(string name)
            {
                var editor = (Editor)m_window.ChildWindow.Value;
                editor.NameField.SetValue(name.AsLoc());
                editor.Save.clicked();
                CheckClipboard(!editor.IsOpen && m_selected != Guid.Empty, "Failed to save " + name);
            }

            void AcceptSwitch() => ((Prompt)m_window.ChildWindow.Value).Accept.clicked();
        }
    }
}
#endif
