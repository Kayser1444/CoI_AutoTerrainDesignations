// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Core;
using Mafi.Core.Prototypes;
using Mafi.Localization;
using Mafi.Unity.Audio;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using UnityEngine;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;
using UiAssets = Mafi.Unity.Assets.Unity.UserInterface;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed partial class TerrainPastePreview
    {
        private readonly UiContext m_context;
        private readonly Row m_toolbar = new Row().AlignItemsEnd().IgnoreInputPicking();
        private readonly PanelRow m_box = new(noBolts: true);
        private readonly ToolboxItem m_snapButton, m_gridButton;
        private readonly List<(Kind Type, ButtonIcon Button, KbHandle Key, LocStr Force, LocStr Forced, Proto? Gate)> m_choices = new();
        private (bool Suppressed, int Version, int Unlocked, Kind? Type)? m_display;
        private int m_unlocked;
        private Kind? m_override;
        private int m_offset;
        private bool m_suppressed;

        private (ToolboxItem Snap, ToolboxItem Grid) BuildToolbar()
        {
            // Match Copy's FilterToolbox. Keep the six LayoutEntityToolbox
            // slots against the right edge, even for the inactive settings key.
            m_box.AlignSelfEnd().MarginRight(8.pt());
            m_box.Body.PaddingTopBottom(4).PaddingLeftRight(4);
            BuildChoices();
            var tools = new Toolbox(m_context.ShortcutsManager);
            var snap = tools.AddEntry(UiAssets.Toolbox.NoSnap_svg, Shortcuts.LiftSnapping,
                ToggleSnapping, AtdLocalization.PasteToggleSnapping.AsFormatted);
            tools.AddEntry(UiAssets.General.Rotate128_png, Shortcuts.Rotate, Rotate, Tr.RotateShortcut__Tooltip);
            tools.AddEntry(UiAssets.General.Flip128_png, Shortcuts.Flip, Flip, Tr.FlipShortcut__Tooltip);
            var grid = tools.AddEntry(UiAssets.General.Repeat_svg, Shortcuts.DragFillGrid,
                tooltip: AtdLocalization.PasteGrid.AsFormatted);
            tools.AddEntry(UiAssets.Toolbox.DoNotCopy_svg, Shortcuts.CopyExcludingSettings,
                tooltip: AtdLocalization.PasteNoBuildingSettings.AsFormatted).m_btn.Enabled(false);
            tools.AddEntry(UiAssets.Toolbox.LowerDown_svg, Shortcuts.LowerDown, Lower);
            tools.AddEntry(UiAssets.Toolbox.RaiseUp_svg, Shortcuts.RaiseUp, Raise);
            tools.Show();
            m_toolbar.Add(m_box, tools);
            return (snap, grid);
        }

        private void BuildChoices()
        {
            var group = m_box.Body.AddAndReturn(new Row().Class(Cls.toggleButtonGroupRow).AlignItemsCenter());
            Add(Kind.Mining, UiAssets.General.MineFlat128_png, Shortcuts.ToggleMiningTool,
                AtdLocalization.PasteForceMining, AtdLocalization.PasteMiningForced,
                m_context.ProtosDb.Get<Proto>(IdsCore.Buildings.MineTower).ValueOrNull);
            Add(Kind.Dumping, UiAssets.General.DumpFlat128_png, Shortcuts.ToggleDumpingTool,
                AtdLocalization.PasteForceDumping, AtdLocalization.PasteDumpingForced, null);
            Add(Kind.Leveling, UiAssets.General.PlatformFlat128_png, Shortcuts.ToggleLevelingTool,
                AtdLocalization.PasteForceLeveling, AtdLocalization.PasteLevelingForced,
                m_context.ProtosDb.Get<Proto>(IdsCore.Technology.TerrainLeveling).ValueOrNull);

            void Add(Kind type, string icon, KbHandle key, LocStr force, LocStr forced, Proto? gate)
            {
                var button = new ButtonIcon(Button.ToggleGroup, icon);
                button.IconSize(26).PaddingTopBottom(2.pt()).PaddingLeftRight(1.pt())
                    .Toggleable().OnClick(() => ToggleType(type));
                group.Add(button);
                m_choices.Add((type, button, key, force, forced, gate));
            }
        }

        public override bool IsUnlocked(Kind type) => (m_unlocked & (1 << (int)type)) != 0;

        internal LocStrFormatted? MissingUnlock(Kind type)
        {
            if (type == Kind.Farmland) type = Kind.Leveling;
            foreach (var choice in m_choices)
                if (choice.Type == type && choice.Gate is { } gate && !m_context.UnlockedProtosDbForUi.IsUnlocked(gate))
                    return gate.Strings.Name.AsFormatted;
            return null;
        }

        internal void RefreshUnlocks()
        {
            m_unlocked = IsFarmlandToolAvailable ? 1 << (int)Kind.Farmland : 0;
            foreach (var choice in m_choices)
                if ((choice.Gate == null || m_context.UnlockedProtosDbForUi.IsUnlocked(choice.Gate))
                    && NativeProto(choice.Type)?.IsUnlockedAndAvailable == true)
                    m_unlocked |= 1 << (int)choice.Type;
        }

        private void UpdateControls()
        {
            RefreshUnlocks();
            if (m_override.HasValue && !IsUnlocked(m_override.Value)) m_override = null;
            m_gridButton.Selected(m_context.ShortcutsManager.IsOn(Shortcuts.DragFillGrid));
            var state = (m_suppressed, ShortcutsRegistry.Version, m_unlocked, m_override);
            if (m_display == state) return;
            m_display = state;
            foreach (var choice in m_choices)
            {
                bool enabled = IsUnlocked(choice.Type);
                bool selected = choice.Type == m_override;
                var hint = (selected ? choice.Forced : choice.Force).TranslatedString;
                if (!enabled)
                {
                    var requirement = choice.Gate ?? NativeProto(choice.Type);
                    if (requirement != null)
                        hint += "\n" + string.Format(AtdLocalization.PasteLocked.TranslatedString,
                            requirement.Strings.Name.TranslatedString);
                }
                else if (!choice.Key.Current.IsEmpty)
                    hint += " [" + choice.Key.Current.ToNiceStringLong() + "]";
                choice.Button.Enabled(enabled).Selected(selected).Tooltip(hint.AsLoc());
            }
            m_snapButton.Selected(m_suppressed);
        }

        private void Rotate()
        {
            m_layout = m_layout!.RotateClockwise();
            m_context.UiSounds.Play(UiSound.Rotate);
        }

        private void Flip()
        {
            m_layout = m_layout!.FlipFromCamera(m_context.CameraController.EyeDirectionEulerAngles.y,
                Input.GetKey(KeyCode.LeftShift));
            m_context.UiSounds.Play(UiSound.Rotate);
        }

        private void Lower()
        {
            m_offset--;
            m_context.UiSounds.Play(UiSound.Down);
        }

        private void Raise()
        {
            m_offset++;
            m_context.UiSounds.Play(UiSound.Up);
        }

        private void ToggleSnapping()
        {
            m_suppressed = !m_suppressed;
            UpdateControls();
        }

        private void ToggleType(Kind type)
        {
            if (!IsUnlocked(type)) return;
            m_override = m_override == type ? null : type;
            UpdateControls();
        }

        internal bool HandleInput()
        {
            var keys = m_context.ShortcutsManager;
            // Active controllers consume the shortcut before global actions
            // such as Farmland, even when both share the same binding.
            if (keys.IsDown(Shortcuts.LiftSnapping))
            {
                ToggleSnapping();
                m_context.UiSounds.Play(UiSound.ButtonClick);
                return true;
            }
            foreach (var choice in m_choices)
            {
                if (!keys.IsDown(choice.Key)) continue;
                ToggleType(choice.Type);
                return true;
            }
            if (keys.IsDown(Shortcuts.Rotate)) Rotate();
            else if (keys.IsDown(Shortcuts.Flip)) Flip();
            else if (keys.IsDown(Shortcuts.RaiseUp)) Raise();
            else if (keys.IsDown(Shortcuts.LowerDown)) Lower();
            else return false;
            return true;
        }
    }
}
