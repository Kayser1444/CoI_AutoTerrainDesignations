// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.IO;
using System.Linq;
using AutoTerrainDesignations.Blueprints;
using AutoTerrainDesignations.Clipboard;
using CoI.AutoHelpers.BlueprintUI;
using Mafi;
using Mafi.Core;
using Mafi.Localization;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using L = AutoTerrainDesignations.AtdLocalization;
using UiAssets = Mafi.Unity.Assets.Unity.UserInterface;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed partial class TerrainBookTab
    {
        private static (LocStrFormatted Move, LocStrFormatted Earlier, LocStrFormatted Later) BookMoveTips =>
            (L.BookMoveTooltip.AsFormatted, L.BookEarlier.AsFormatted, L.BookLater.AsFormatted);

        private static (LocStrFormatted Title, LocStrFormatted MoveHere, LocStrFormatted Cancel) BookPickerLabels =>
            (L.BookMove.AsFormatted, L.BookMoveHere.AsFormatted, Tr.Cancel);

        private static bool LibraryError(Exception e) =>
            e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

        private static string ErrorText(Exception error) =>
            error is ArgumentException { ParamName: "name" } ? L.BookNameRequired.TranslatedString : error.Message;

        private void Report(Exception error)
        {
            var dialog = new Window(L.BookTerrain.AsFormatted).WindowSize(490.px(), Px.Auto).DarkMask();
            dialog.AddBodySingle(c => c.Fill().Padding(4.pt()).Gap(3.pt()), Plain(ErrorText(error)).Color(Theme.DangerColor),
                new ButtonText(Tr.Cancel, dialog.Close));
            dialog.OpenIn(m_window);
        }

        private void ShowProblem()
        {
            var message = m_library.State == TerrainLibraryState.UpdateRequired ? L.BookUpdate : L.BookProtected;
            var body = new Column().AlignItemsStretch().Padding(6.pt()).Gap(3.pt());
            body.Add(new Label(message.AsFormatted).IncFontSize().Color(Theme.DangerColor));
            if (m_library.Problem != null && m_library.State != TerrainLibraryState.UpdateRequired)
                body.Add(Plain(m_library.Problem));
            if (m_library.State == TerrainLibraryState.Damaged && m_library.BackupDateUtc is { } time)
            {
                body.Add(new Label(Format(L.BookRecovery, time.ToLocalTime().ToString("g"))),
                    new ButtonText(Button.Warning, L.BookRestore.AsFormatted, () =>
                    {
                        try { m_library.Restore(); ShowLibrary(); }
                        catch (Exception ex) when (LibraryError(ex)) { Report(ex); }
                    }).AlignSelfStart());
            }
            body.Add(new ButtonText(L.BookReload.AsFormatted, Reload).AlignSelfStart());
            Add(body);
        }

        private sealed class Editor : Window
        {
            internal readonly TextField NameField = new();
            internal readonly TextField Description = new();
            internal readonly ButtonText Save;

            internal Editor(LocStrFormatted title, Action<string, string> submit) : base(title)
            {
                WindowSize(510.px(), Px.Auto);
                DarkMask();
                var error = new Label().Color(Theme.DangerColor).Visible(false);
                NameField.Placeholder(L.BookName.AsFormatted).SelectAllOnFocus().FocusOnShow().OnReturn(Commit);
                Description.Multiline().SetTextAreaHeight(108.px()).Placeholder(Tr.DescriptionPlaceholder);
                Save = new ButtonText(Button.Primary, L.BookSave.AsFormatted, Commit);
                var actions = new Row(2.pt()) { new ButtonText(Tr.Cancel, Close), Save };
                AddBodySingle(c => c.Fill().AlignItemsStretch().Padding(4.pt()).Gap(2.pt()),
                    NameField, Description, error, actions.JustifyItemsEnd());

                void Commit()
                {
                    if (!IsOpen) return;
                    try { submit(NameField.GetText().Trim(), Description.GetText()); Close(); }
                    catch (Exception ex) when (LibraryError(ex)) { error.Value(ErrorText(ex).AsLoc()).Visible(true); }
                }
            }
        }

        private void CreateItem(TerrainDesignationPattern? pattern = null)
        {
            var title = pattern != null ? L.BookNewPattern : L.BookNewFolder;
            var editor = new Editor(title.AsFormatted, (name, description) =>
            {
                var id = pattern == null ? m_library.AddFolder(m_folder, name, description) :
                    m_library.AddBlueprint(m_folder, name, description, pattern, GameVersion.FULL_VERSION, AutoTerrainDesignationsMod.ModVersion);
                Navigate(m_folder, id);
            });
            editor.OpenIn(m_window);
        }

        private void Edit(Guid id, string? name = null, string? description = null)
        {
            try
            {
                var current = m_library.Find(id);
                m_library.Edit(id, name ?? current.Name, description ?? current.Description);
                ShowItems();
            }
            catch (Exception ex) when (LibraryError(ex)) { Report(ex); }
        }

        private void DeleteSelected()
        {
            var item = m_library.Find(m_selected);
            Confirm(Format(L.BookDelete, item.Name), Tr.BlueprintDelete__Action, () =>
            {
                m_library.Delete(item.Id);
                m_selected = Guid.Empty;
                ShowItems();
            }, danger: true);
        }

        private void AddManagement(TerrainLibraryItem item)
        {
            var parent = m_library.ParentOf(item.Id);
            var position = parent.Children.TakeWhile(i => i.Id != item.Id).Count();
            var row = new Row(1.pt())
            {
                new BlueprintMoveControls(position, parent.Children.Count, BookMoveTips, ChooseFolder, index => Move(parent, index))
            };
            if (!item.IsFolder)
                row.Add(Plain(Format(L.BookVersions, item.GameVersion, item.AtdVersion).Value)
                    .Color(Theme.InactiveColor).MarginLeft(Px.Auto).TextOverflow(TextOverflow.Ellipsis));
            m_detail.Add(row.AlignItemsCenter().MarginTop(2.pt()).Wrap());

            void ChooseFolder() => new MovePicker<TerrainLibraryItem>(parent, item.IsFolder ? item : null,
                f => f.Id == Guid.Empty ? null : m_library.ParentOf(f.Id), f => f.Children.Where(i => i.IsFolder),
                f => f.Id == Guid.Empty ? L.BookTerrain.TranslatedString : f.Name,
                (a, b) => a.Id == b.Id, BookPickerLabels,
                destination => Move(destination, destination.Children.Count)).OpenIn(m_window);

            void Move(TerrainLibraryItem destination, int index)
            {
                try { m_library.Move(item.Id, destination.Id, index); Navigate(destination.Id, item.Id); }
                catch (Exception ex) when (LibraryError(ex)) { Report(ex); }
            }
        }

        private sealed class Prompt : Window
        {
            internal readonly ButtonText Accept;
            internal Prompt(LocStrFormatted question, LocStrFormatted action, Action confirm, bool danger) : base(L.BookTerrain.AsFormatted)
            {
                WindowSize(480.px(), Px.Auto);
                DarkMask();
                Accept = new ButtonText(danger ? Button.Danger : Button.Primary, action, () =>
                {
                    CloseNoFade();
                    confirm();
                });
                var actions = new Row(2.pt()) { new ButtonText(Tr.Cancel, Close), Accept };
                AddBodySingle(c => c.Fill().Padding(4.pt()).Gap(3.pt()), Plain(question.Value), actions.JustifyItemsEnd());
            }
        }

        private void Confirm(LocStrFormatted question, LocStrFormatted action, Action confirm, bool danger = false) =>
            new Prompt(question, action, () =>
            {
                try { confirm(); }
                catch (Exception ex) when (LibraryError(ex)) { Report(ex); }
            }, danger).OpenIn(m_window);
    }
}
