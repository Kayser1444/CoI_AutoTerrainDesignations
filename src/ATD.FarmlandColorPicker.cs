// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using Mafi;
using Mafi.Core;
using Mafi.Core.Syncers;
using Mafi.Localization;
using Mafi.Unity.Ui.Library;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.UiToolkit.Library.FloatingPanel;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{

    internal static Button BuildFarmlandColorButton()
    {
        var swatch = new Row().Size(16.px()).Border(1.px(), Theme.BorderColor, 3);
        var pending = new UiComponent().FlexGrow(1f).Background(FarmlandColor);
        var ready = new UiComponent().FlexGrow(1f).Background(ReadyFarmlandColor);
        swatch.Add(pending, ready);
        var button = new Button(Button.General).Tooltip(AtdLocalization.FarmlandColors.AsFormatted);
        button.Add(swatch);
        button.Observe(() => (FarmlandColor, ReadyFarmlandColor)).DoOnSync(colors =>
        {
            pending.Background(colors.Item1);
            ready.Background(colors.Item2);
        });
        button.OnClick(() => OpenFarmlandColorPicker(button));
        return button;
    }

    private static void OpenFarmlandColorPicker(Button anchor)
    {
        var popup = new FloatingColumn(new DropdownPositionPolicy(), keepOpenOnHover: false,
            openAfterDelay: false, closeOnClickOutside: true)
            .Class(Cls.inputDropdown_popup).Width(300.px()).Padding(3.pt()).Gap(2.pt()).AlignItemsStretch();
        var pendingPicker = new RgbColorPicker(AtdLocalization.PendingFarmlandColor.AsFormatted).Value(FarmlandColor)
            .OnColorChanged(SetFarmlandColor);
        var readyPicker = new RgbColorPicker(AtdLocalization.ReadyFarmlandColor.AsFormatted).Value(ReadyFarmlandColor)
            .OnColorChanged(SetReadyFarmlandColor);
        var status = new Label(LocStrFormatted.Empty);
        var buttons = new Row(2.pt()).AlignItemsCenter();
        buttons.Add(new ButtonText(Button.General, Tr.DefaultValue_Label, () =>
        {
            pendingPicker.Value(s_defaultFarmlandColor);
            readyPicker.Value(s_defaultReadyFarmlandColor);
            ResetFarmlandColors();
        }));
        buttons.Add(new ButtonText(Button.Primary, AtdLocalization.SettingsSaveAsGlobal.AsFormatted, () =>
            status.Value(TrySaveSettings(out _) ? AtdLocalization.SettingsSavedToFile.AsFormatted : AtdLocalization.SettingsSaveFailed.AsFormatted)));
        popup.Add(pendingPicker, new HorizontalDivider(), readyPicker, buttons, status);

        var overlay = s_desigRenderer?.CreateActivator();
        popup.OnOpen += _ => overlay?.Activate();
        popup.OnCloseDone += _ => overlay?.DeactivateIfActive();
        popup.Open(anchor);
    }
}
