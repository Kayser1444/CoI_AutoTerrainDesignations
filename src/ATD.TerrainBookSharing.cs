// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Runtime.CompilerServices;
using AutoTerrainDesignations.Blueprints;
using Mafi;
using Mafi.Core;
using Mafi.Core.Entities.Blueprints;
using Mafi.Localization;
using Mafi.Unity.Ui.Blueprints;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using L = AutoTerrainDesignations.AtdLocalization;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static bool RouteBookImport(BlueprintCopyPasteWindow __instance)
    {
        if (__instance.m_isImportInFlight || !TerrainBookTab.Dialogs.TryGetValue(__instance, out var book)) return true;
        return book.HandleImport(__instance, UnityEngine.GUIUtility.systemCopyBuffer ?? "");
    }

    private sealed partial class TerrainBookTab
    {
        // Only the two book dialogs participate. Keep the UI types lazy for offline simulation runs.
        internal static readonly ConditionalWeakTable<BlueprintCopyPasteWindow, TerrainBookTab> Dialogs = new();
        private readonly BlueprintCopyPasteWindow m_share = new(_ => BlueprintImportResult.Failed);
        private readonly Row m_pendingBar = new(1.pt());
        private readonly ButtonText m_acceptImport = new(Button.Primary, L.BookImport.AsFormatted);
        private string? m_pendingText;
        private bool m_toTerrain;

        private BlueprintCopyPasteWindow NativeDialog => m_window.m_libraryTab.m_blueprintCopyPasteWindow;

        private void SetUpSharing()
        {
            Dialogs.Add(m_share, this);
            Dialogs.Add(NativeDialog, this);
            m_share.m_status.Element.enableRichText = false;
            m_share.m_status.TextOverflow(TextOverflow.Wrap);
            m_pendingBar.Add(new Label(L.BookPending.AsFormatted), m_acceptImport.OnClick(ImportPending),
                new ButtonText(Tr.Cancel, ClearPending));
            m_window.m_tabs.ControlsBar.Add(m_pendingBar.AlignItemsCenter().Visible(false));
        }

        private void Export()
        {
            try { m_share.SetForStringExport(m_library.Export(m_selected)).OpenIn(m_window); }
            catch (System.Exception ex) when (LibraryError(ex)) { Report(ex); }
        }

        private static bool IsVanilla(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (BlueprintHubLink.TryParse(text, out _)) return true;
            if (text[0] is not ('B' or 'F')) return false;
            int colon = text.IndexOf(':');
            return colon > 1 && int.TryParse(text.Substring(1, colon - 1), out var length)
                && length == text.Length - colon - 1;
        }

        // True lets the original game method process the clipboard normally.
        internal bool HandleImport(BlueprintCopyPasteWindow dialog, string text)
        {
            bool terrain = dialog == m_share;
            if (!terrain && !TerrainLibrary.IsTerrainString(text)) return true;
            if (terrain && (TerrainLibrary.IsTerrainString(text) || !IsVanilla(text.Trim())))
            {
                ImportTerrain(text);
                return false;
            }
            dialog.CloseNoFade();
            var target = terrain ? Tr.Blueprints__LibraryTab.AsFormatted : L.BookTerrain.AsFormatted;
            Confirm(Format(L.BookSwitchPrompt, target.Value), L.BookSwitch.AsFormatted, () =>
            {
                m_pendingText = text.Trim();
                m_toTerrain = !terrain;
                if (m_toTerrain) m_window.m_tabs.SwitchToTab(this);
                else m_window.m_tabs.SwitchToTab(0);
                UpdatePending();
            });
            return false;
        }

        private void ClearPending()
        {
            m_pendingText = null;
            m_pendingBar.Hide();
        }

        private void UpdatePending()
        {
            m_pendingBar.Visible(m_pendingText != null && (m_toTerrain ? Active : m_window.m_tabs.ActiveTabIndex == 0));
            m_acceptImport.Enabled(!m_toTerrain || m_library?.State == TerrainLibraryState.Ready);
        }

        private void ImportTerrain(string text)
        {
            m_share.setStringToPreview(text);
            try
            {
                var added = m_library.Import(m_folder, text);
                m_share.Close();
                Navigate(m_folder, added);
            }
            catch (System.Exception ex) when (LibraryError(ex))
            {
                var message = !TerrainLibrary.IsTerrainString(text) ? L.BookImportExpected.AsFormatted
                    : !TerrainLibrary.SupportsShareVersion(text) || ex is NewerTerrainLibraryException ? L.BookImportVersion.AsFormatted
                    : Format(L.BookImportFailed, ex.Message);
                m_share.m_status.Value(message).Color(Theme.DangerColor).VisibleForRender(true);
            }
        }

        private void ImportPending()
        {
            if (m_pendingText is not { } text) return;
            ClearPending();
            if (m_toTerrain)
            {
                m_share.SetForStringImport().OpenIn(m_window);
                ImportTerrain(text);
                return;
            }
            // Use the retained string without replacing the OS clipboard. Hub links complete
            // asynchronously through the game's own window and its generation guard.
            var dialog = NativeDialog;
            dialog.SetForStringImport().OpenIn(m_window);
            dialog.setStringToPreview(text);
            switch (m_window.m_libraryTab.onStringImportClick(text))
            {
                case BlueprintImportResult.Success:
                    dialog.Close();
                    break;
                case BlueprintImportResult.InProgress:
                    dialog.m_isImportInFlight = true;
                    dialog.m_inFlightGeneration = dialog.m_generation;
                    dialog.m_importBtn.Enabled(false);
                    dialog.m_status.Value(Tr.Hub_LoadingData).Color(Theme.DefaultColor).VisibleForRender(true);
                    break;
                default:
                    dialog.m_status.Value(Tr.ImportBlueprint__Fail).Color(Theme.DangerColor).VisibleForRender(true);
                    break;
            }
        }
    }
}
