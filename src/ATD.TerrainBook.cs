// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Blueprints;
using AutoTerrainDesignations.Clipboard;
using CoI.AutoHelpers.BlueprintUI;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.UiState;
using Mafi.Localization;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui.Blueprints;
using Mafi.Unity.Ui.Controllers.Tools;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using UnityEngine;
using L = AutoTerrainDesignations.AtdLocalization;
using UiAssets = Mafi.Unity.Assets.Unity.UserInterface;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static void ApplyTerrainBookPatches(Harmony harmony)
    {
        harmony.Patch(AccessTools.GetDeclaredConstructors(typeof(BlueprintsWindow)).Single(c => !c.IsStatic),
            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AddTerrainTab)));
        harmony.Patch(AccessTools.Method(typeof(BlueprintCopyPasteWindow), "importString"),
            prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(RouteBookImport)));
    }

    private static void AddTerrainTab(BlueprintsWindow __instance, BlueprintsWindow.Controller controller,
        HudStateManager hudState, IFileSystemHelper fsHelper)
    {
        var tab = new TerrainBookTab(__instance, controller, hudState, fsHelper);
        var tabs = __instance.m_tabs;
        // Leave the native Library and Hub at indices zero and one.
        tabs.Add(L.BookTerrain.AsFormatted, tab, Scroll.No);
        tabs.m_onTabActivate += tab.OnTabChanged;
        __instance.OnOpenStart += tab.OnTabChanged;
        __instance.OnCloseStart += _ => tab.OnBookClosed();
    }

    private sealed partial class TerrainBookTab : Column, ITabWithInputUpdate
    {
        private readonly BlueprintsWindow m_window;
        private readonly BlueprintsWindow.Controller m_controller;
        private readonly IFileSystemHelper m_files;
        private TerrainSelection m_filters;
        private readonly Row m_path = new();
        private readonly PanelSubHeader m_header = new();
        private readonly Row m_body = new(10.px());
        private readonly Row m_items = new();
        private readonly ScrollColumn m_list = new();
        private readonly ScrollColumn m_detail = new();
        private readonly Row m_placement = new(Outer.EdgeShadowTop, null, 2.pt());
        private readonly Row m_placeButtons = new();
        private readonly Row m_actions = new(Outer.EdgeShadowTop, null, 2.pt());
        private readonly Label m_status = new();
        private readonly TextField m_search = new();
        private readonly Dictionary<Guid, ButtonRow> m_tiles = new();
        private readonly List<Texture2D> m_thumbnails = new();
        private Texture2D? m_large;
        private TerrainLibrary m_library = null!;
        private Guid m_folder, m_selected;
        private int m_page;
        private const int PageSize = 48;
        private bool m_visible;
        private string m_query = "";
        private readonly ButtonIconText m_new;
        private readonly ButtonIcon m_import;
        private readonly ButtonIcon m_export;
        private readonly ButtonIcon m_delete;
        private readonly ButtonText m_open;
        private readonly ButtonIconText m_place;
        private readonly ButtonIcon m_update;

        internal TerrainBookTab(BlueprintsWindow window, BlueprintsWindow.Controller controller,
            HudStateManager hud, IFileSystemHelper files)
        {
            m_window = window;
            m_controller = controller;
            m_files = files;
            m_filters = new TerrainSelection(hud, "BlueprintPlace");
            this.AlignItemsStretch().Fill();
            m_new = new ButtonIconText(Button.Primary, UiAssets.General.SelectArea_svg, Tr.Blueprints__NewAction)
                .Tooltip(Tr.Blueprint_NewFromSelectionTooltip).OnClick(() => BeginCapture());
            m_import = new ButtonIcon(Button.General, UiAssets.General.ImportFromString_svg)
                .Tooltip(Tr.Blueprint_NewFromStringTooltip).OnClick(() => m_share.SetForStringImport().OpenIn(m_window));
            m_export = new ButtonIcon(UiAssets.General.ExportToString_svg)
                .Tooltip(Tr.Blueprint_ExportToStringTooltip).OnClick(Export);
            m_delete = new ButtonIcon(Button.Danger, UiAssets.General.Trash128_png, DeleteSelected)
                .Tooltip(Tr.BlueprintDelete__Action);
            m_open = new ButtonText(Button.Primary, Tr.Blueprints__OpenAction, () => Navigate(m_selected));
            m_place = new ButtonIconText(Button.Primary, UiAssets.General.Build_svg, Tr.Blueprints__PlaceAction)
                .OnClick(Place);
            m_update = new ButtonIcon(Button.Primary, UiAssets.General.Replace_svg).MarginLeft(2.pt())
                .Tooltip(L.BookUpdateTooltip.AsFormatted).OnClick(() => BeginCapture(m_selected));
            m_search.Placeholder(Tr.Search).MaxWidth(160.px()).CharLimit(60).AddClearButton().OnValueChanged(query =>
            {
                if (m_query == query) return;
                m_query = query;
                m_page = 0;
                m_selected = Guid.Empty;
                ShowItems();
            });
            SetUpSharing();
            BuildBody();
        }

        private bool Active => m_window.m_tabs.ActiveTab.ValueOrNull == this;

        internal void OnTabChanged()
        {
            UpdatePending();
            if (!Active || !m_window.IsOpen) { ReleaseViews(); return; }
            if (m_visible) return;
            m_visible = true;
            Reload();
        }

        internal void OnBookClosed()
        {
            ClearPending();
            ReleaseViews();
        }

        private void ReleaseViews()
        {
            if (!m_visible) return;
            m_visible = false;
            ClearTiles();
            ClearDetail();
            Clear();
        }

        private void Reload()
        {
#if ATD_REPLAY_LAB
            if (m_testDirectory != null) m_library = TerrainLibrary.Open(m_testDirectory);
            else
#endif
            m_library = TerrainLibrary.Open(m_files);
            m_library.SaveCompleted += UpdateStatus;
            ShowLibrary();
        }

        // As in Library, this describes local file I/O. Steam handles cloud uploads separately.
        private void UpdateStatus(bool saved)
        {
            var path = Tr.FileLocation.Format(m_library.PathToFile).Value;
            int backups = m_library.BackupsAvailable;
            if (backups > 0) path += $" ({Tr.Blueprint__NumberOfBackups.Format(backups)})";
            if (saved)
                m_status.Value(Tr.BlueprintLibStatus__Synchronized).Color(null).Tooltip(path.AsLoc());
            else
                m_status.Value(Tr.BlueprintLibStatus__FailedToSave).Color(Theme.DangerColor)
                    .Tooltip(Tr.BlueprintLibStatus__FailedToSaveTooltip.AsFormatted + " ".AsLoc() + path.AsLoc());
        }

        private void ShowLibrary()
        {
            ClearTiles();
            ClearDetail();
            Clear();
            m_path.Clear();
            UpdatePending();
            if (m_library.State != TerrainLibraryState.Ready)
            {
                ShowProblem();
                return;
            }
            // Saves can have changed on disk between visits. Restore by identity, never name.
            try { if (!m_library.Find(m_folder).IsFolder) m_folder = Guid.Empty; }
            catch (KeyNotFoundException) { m_folder = Guid.Empty; }
            UpdateStatus(true);
            Add(m_header, m_body);
            ShowItems();
        }

        private void BuildBody()
        {
            m_list.ScrollerAlwaysVisible().Fill().Add(m_items.Wrap().PaddingLeftRight(1.pt()));
            var left = new Column().JustifyItemsSpaceBetween().Fill().AlignItemsStretch();
            var newFolder = new ButtonIcon(Button.General, UiAssets.General.NewFolder_svg, () => CreateItem()).Tooltip(Tr.NewFolder__Tooltip);
            newFolder.Icon.Width(Px.Auto);
            var actions = new Row(Outer.EdgeShadowTop, null, 2.pt())
            {
                m_new,
                newFolder,
                m_import,
                new UiComponent().Height(100.Percent()).BorderLeft(1.px(), Theme.BorderColor).MarginLeftRight(1.pt()),
                m_search,
                m_status.MarginLeft(Px.Auto)
            };
            left.Add(m_list, actions.PaddingTop(2.pt()).NoShrink());
            var right = new Column().MinWidth(390.px()).MaxWidth(390.px()).AlignItemsStretch();
            m_placeButtons.Add(m_place, m_update);
            m_actions.Add(new Row { m_open }, new Row(2.pt()) { m_export, m_delete }.MarginLeft(Px.Auto));
            right.Add(m_detail.Fill().AlignItemsStretch(),
                m_placement.JustifyItemsSpaceBetween().PaddingTopBottom(1.pt()).NoShrink(),
                m_actions.PaddingTop(2.pt()).NoShrink());
            m_header.BodyAdd(c => c.PaddingBottom(1.pt()), m_path.JustifyItemsStart().AlignItemsCenter());
            m_body.Fill().AlignItemsStretch().Add(left, right);
        }

        private void ClearTiles()
        {
            m_drag?.CancelDrag();
            m_items.Clear();
            m_tiles.Clear();
            foreach (var image in m_thumbnails) UnityEngine.Object.Destroy(image);
            m_thumbnails.Clear();
        }

        private void ClearDetail()
        {
            m_detail.Clear();
            m_placement.Clear();
            m_placement.Hide();
            m_open.Hide();
            m_export.Enabled(false);
            m_delete.Enabled(false);
            if (m_large != null) UnityEngine.Object.Destroy(m_large);
            m_large = null;
        }

        private void Navigate(Guid folder, Guid selected = default)
        {
            m_folder = folder;
            m_selected = selected;
            m_page = 0;
            m_query = "";
            m_search.ClearValue();
            ShowItems();
        }

        private void ShowItems()
        {
            if (!m_visible || m_library.State != TerrainLibraryState.Ready) return;
            ClearTiles();
            m_path.Clear();
            m_path.Add(new ButtonIcon(Button.Area, UiAssets.EntityIcons.Designation_png, () => Navigate(Guid.Empty))
                .Tooltip(L.BookTerrain.AsFormatted));
            var trail = new Stack<TerrainLibraryItem>();
            for (var id = m_folder; id != Guid.Empty; id = m_library.ParentOf(id).Id)
                trail.Push(m_library.Find(id));
            foreach (var folder in trail)
            {
                var button = new ButtonText(Button.Area, folder.Name.AsLoc(), () => Navigate(folder.Id)).MaxWidth(170.px());
                button.Label.Element.enableRichText = false;
                button.Label.TextOverflow(TextOverflow.Ellipsis);
                m_path.Add(new Label("/".AsLoc()), button);
            }
            if (!string.IsNullOrWhiteSpace(m_query))
                m_path.Add(new Label("/".AsLoc()), new Icon(UiAssets.General.Search_svg).Size(16.px())
                    .MarginLeft(2.pt()).MarginRight(1.pt()), Plain($"“{m_query}”").TextOverflow(TextOverflow.Ellipsis));
            else if (m_folder != Guid.Empty)
                AddTile(m_library.ParentOf(m_folder), up: true);
            var items = m_library.Search(m_folder, m_query).ToList();
            int selected = items.FindIndex(i => i.Id == m_selected);
            int lastPage = Math.Max(0, items.Count - 1) / PageSize;
            m_page = selected < 0 ? Math.Min(m_page, lastPage) : selected / PageSize;
            if (lastPage > 0)
                m_path.Add(new ButtonText("‹".AsLoc(), () => Page(-1)).Enabled(m_page > 0),
                    new Label(($"{m_page + 1} / {lastPage + 1}").AsLoc()),
                    new ButtonText("›".AsLoc(), () => Page(1)).Enabled(m_page < lastPage));
            if (items.Count == 0)
                m_items.Add(new Label(m_query.Length == 0 ? L.BookEmpty.AsFormatted : Tr.NothingFoundFor.Format(m_query))
                    .Padding(3.pt()).Fill());
            foreach (var item in items.Skip(m_page * PageSize).Take(PageSize)) AddTile(item);
            Select(selected < 0 ? null : items[selected]);
            if (m_tiles.TryGetValue(m_selected, out var tile))
                tile.Schedule.Execute(() => m_list.ScrollTo(tile));
            else m_list.ScrollToStart();

            void Page(int change)
            {
                m_selected = Guid.Empty;
                m_page += change;
                ShowItems();
            }
        }

        private static LocStrFormatted Format(LocStr text, params object[] args) =>
            string.Format(text.TranslatedString, args).AsLoc();

        private static Label Plain(string text)
        {
            var label = new Label(text.AsLoc());
            label.Element.enableRichText = false;
            return label;
        }

        private void AddTile(TerrainLibraryItem item, bool up = false)
        {
            var tile = new TerrainTile(item, up);
            tile.StyleGroup().Padding(1.pt()).Size(BlueprintsWindow.TILE_SIZE)
                .Border(2.px(), null, 4).MarginTopBottom(1.pt()).MarginRight(1.pt());
            if (!up && string.IsNullOrWhiteSpace(m_query)) tile.AddManipulator(new TileDrag(this, tile));
            if (up) tile.OnClick(() => Navigate(item.Id, m_folder));
            else tile.OnClick(() => Select(item)).OnDoubleClick(() =>
            {
                if (item.IsFolder) Navigate(item.Id);
                else { Select(item); Place(); }
            });
            var image = new UiComponent().AbsolutePositionFillParent();
            if (item.Pattern is { } pattern)
            {
                var texture = Draw(Preview(pattern, 160));
                m_thumbnails.Add(texture);
                image.Margin(2.pt()).MarginBottom(26.px()).BackgroundNow(texture).BackgroundContain();
            }
            else
            {
                string icon = up ? UiAssets.General.NavigateUp_svg :
                    item.Children.Count == 0 ? UiAssets.General.FolderEmpty_svg : UiAssets.General.Folder_svg;
                image.Margin(6.pt()).Background(icon, BlueprintsLibraryTab.BG_ICON_COLOR);
            }
            tile.Add(image, Plain(item.Id == Guid.Empty ? L.BookTerrain.TranslatedString : item.Name).TextOverflow(TextOverflow.Ellipsis)
                .AbsolutePositionFillParent().MarginBottom(1.pt()).TextCenterBottom());
            m_items.Add(tile);
            if (!up) m_tiles.Add(item.Id, tile);
        }

        private static TerrainThumbnail Preview(TerrainDesignationPattern pattern, int size) =>
            new(pattern, size, s_miningProto?.Graphics.ColorCanBeFulfilled, s_dumpingProto?.Graphics.ColorCanBeFulfilled,
                FarmlandColor, SlopeChevrons.Enabled);

        private static Texture2D Draw(TerrainThumbnail thumbnail)
        {
            var texture = new Texture2D(thumbnail.Width, thumbnail.Height, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp };
            texture.LoadRawTextureData(thumbnail.Pixels);
            texture.Apply(false, true);
            return texture;
        }

        private void Select(TerrainLibraryItem? item)
        {
            if (m_tiles.TryGetValue(m_selected, out var previous)) previous.Selected(false);
            ClearDetail();
            m_selected = item?.Id ?? Guid.Empty;
            if (item == null) return;
            m_detail.ScrollToStart();
            m_tiles[item.Id].Selected();
            m_open.Visible(item.IsFolder);
            m_export.Enabled(true);
            m_delete.Enabled(true);
            var title = new BlueprintDetailBase.TitleWithRename(name => Edit(item.Id, name: name.Trim()));
            title.m_title.Element.enableRichText = false;
            title.m_title.TextOverflow(TextOverflow.Ellipsis);
            title.SetValue(item.Name);
            m_detail.Add(title);
            if (item.Pattern is { } pattern) ShowPattern(pattern);
            else m_detail.Add(new Label(Format(L.BookItems, item.Children.Count)).MarginTop(2.pt()));
            var description = new BlueprintDetailBase.DescriptionEditor(text => Edit(item.Id, description: text));
            description.SetValue(item.Description);
            m_detail.Add(description.MarginTop(3.pt()));
            AddManagement(item);
        }

        private void ShowPattern(TerrainDesignationPattern pattern)
        {
            var preview = Preview(pattern, 400);
            m_large = Draw(preview);
            const int size = TerrainDesignationPattern.CellSize;
            var dimensions = new BlueprintSizeSection(L.BookDimensionsHeading.AsFormatted);
            var footprint = Format(L.BookDimensions, pattern.Width / size, pattern.Height / size, pattern.Width, pattern.Height);
            var range = Format(L.BookRange, preview.Min.ToString("+0;-0;0"), preview.Max.ToString("+0;-0;0"));
            dimensions.SetSize((pattern.Width, pattern.Height, preview.Max - preview.Min),
                L.BookFootprint.AsFormatted + "\n".AsLoc() + footprint + "\n".AsLoc() + Format(L.BookCount, pattern.Cells.Count),
                L.BookHeight.AsFormatted + "\n".AsLoc() + range);
            var counts = new Row(4.pt()).AlignItemsCenter().Wrap().MarginTop(1.pt());
            m_detail.Add(new UiComponent().Height(218.px()).MarginTopBottom(3.pt()).NoShrink().BackgroundNow(m_large).BackgroundContain(),
                new Label(L.BookDesignationsHeading.AsFormatted).FontBold(), counts, dimensions);
            var rules = s_clipboard?.PlacementRules;
            var kinds = pattern.Cells.GroupBy(c => c.OriginalType).OrderBy(g => g.Key).ToList();
            foreach (var group in kinds)
            {
                var (icon, type) = TerrainSelectionTool.FilterInfo(group.Key);
                bool locked = rules?.IsUnlocked(group.Key) == false;
                var tip = type;
                if (locked)
                {
                    tip += "\n".AsLoc() + L.BookLocked.AsFormatted;
                    if (rules?.MissingUnlock(group.Key) is { } requirement)
                        tip += "\n".AsLoc() + Format(L.BookRequirement, requirement.Value);
                }
                counts.Add(new BookStat(icon).Set(group.Count().ToString().AsLoc(), tip, locked ? Theme.DangerColor : null));
            }
            m_placement.Show();
            m_placement.Add(m_placeButtons,
                TerrainSelectionTool.BuildFilters(m_filters, makeTall: false, UpdatePlace).MarginRight(0).Tooltip(L.BookFilters.AsFormatted));
            UpdatePlace();

            void UpdatePlace()
            {
                bool any = kinds.Any(g => m_filters[g.Key]);
                m_place.Enabled(any).Tooltip(any ? LocStrFormatted.Empty : L.BookPlacementEmpty.AsFormatted);
            }
        }

        private void Place()
        {
            if (s_clipboard == null || m_selected == Guid.Empty) return;
            var snapshot = m_library.Find(m_selected).Pattern?.FilterForPlacement(type => m_filters[type]);
            if (snapshot == null) return;
            m_controller.DeactivateSelf();
            s_clipboard.PlaceBlueprint(snapshot, Reopen);
        }

        private void Reopen()
        {
            m_controller.ActivateSelf();
            m_window.m_tabs.SwitchToTab(this);
        }

        private void BeginCapture(Guid? updateId = null)
        {
            var copy = m_controller.Context.Resolver.Resolve<CopyPasteEntityInputController>();
            if (!copy.IsVisible || s_clipboard == null) return;
            var source = m_library;
            m_controller.DeactivateSelf();
            // The callback belongs only to the selection created during this activation.
            s_beginBlueprintCapture = pattern =>
            {
                // Commit against the original snapshot before reopening. Reloading first
                // would defeat the file change check while the player was selecting.
                if (pattern != null && updateId is { } id)
                {
                    try { source.UpdateBlueprint(id, pattern, GameVersion.FULL_VERSION, AutoTerrainDesignationsMod.ModVersion); }
                    catch (Exception ex) when (LibraryError(ex))
                    {
                        Reopen();
                        if (m_library.State == TerrainLibraryState.Ready) UpdateStatus(false);
                        Report(ex);
                        return;
                    }
                }
                Reopen();
                if (pattern != null && !updateId.HasValue && m_library.State == TerrainLibraryState.Ready) CreateItem(pattern);
            };
            try { copy.InputManager.ActivateNewController(copy); }
            finally { s_beginBlueprintCapture = null; }
        }
    }
}
