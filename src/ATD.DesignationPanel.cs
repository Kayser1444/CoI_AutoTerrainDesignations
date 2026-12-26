// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
// Auto Terrain Designations - Mining Designation Panel
using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Products;
using Mafi.Core.Prototypes;
using Mafi.Core.Syncers;
using Mafi.Core.Terrain;
using Mafi.Localization;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.UiToolkit.Library.FloatingPanel;
using Mafi.Unity.Ui.Library;
using Mafi.Unity.Ui.Library.Inspectors;
using Row = Mafi.Unity.UiToolkit.Library.Row;
using UnityEngine;

namespace AutoTerrainDesignations
{
    /// <summary>
    /// Builds the "Mining designations" inspector panel independently of any specific
    /// inspector type. Call <see cref="Build"/> and insert the returned panel wherever
    /// needed. Can be used by external mods via <see cref="AutoTerrainDesignationsApi"/>.
    /// </summary>
    internal static class DesignationPanel
    {
#if ATD_REPLAY_LAB
        internal static string TestAccessControl(IAreaManagingTower tower, string action) =>
            s_bindings.Values.FirstOrDefault(b => b.GetTower() == tower)?.AccessControl?.Invoke(action)
            ?? "Inspector not attached";

        private static string ClickAccessButton(Button button)
        {
            var element = button.ButtonElement;
            var center = element.worldBound.center;
            if (!button.IsVisible() || element.panel == null || !element.enabledInHierarchy
                || element.worldBound.width <= 0 || element.worldBound.height <= 0)
                return "Button unavailable " + element.worldBound;
            var hit = element.panel.Pick(center);
            if (hit == null || (hit != element && !element.Contains(hit)))
                return $"Button obscured at {center} by {hit}";
            Touch EventAt(TouchPhase phase) => new() { fingerId = 0, position = center, phase = phase };
            using var down = UnityEngine.UIElements.PointerDownEvent.GetPooled(EventAt(TouchPhase.Began), EventModifiers.None);
            hit.SendEvent(down);
            using var up = UnityEngine.UIElements.PointerUpEvent.GetPooled(EventAt(TouchPhase.Ended), EventModifiers.None);
            hit.SendEvent(up);
            return $"Pointer click at {center}";
        }
#endif
        private static ProtosDb? s_protosDb;
        private static readonly string s_debrisIconPath = Mafi.Unity.Assets.Unity.UserInterface.Toolbar.Sweep_svg;

        private sealed class Bindings
        {
            public Func<IAreaManagingTower?> GetTower { get; }
            public PanelWithHeader Panel { get; }
            public FloatingColumn Settings { get; }
            public Dropdown<AccessVehicleClearanceMode> AccesswayModeDropdown { get; }
            public DumpingPriorityDropdown DumpingPriorityDropdown { get; }
            public Mafi.Unity.Ui.Library.Display MaxLayersDisplay { get; }
            public Mafi.Unity.Ui.Library.Display MinElevDisplay { get; }
            public SliderWithIncrements OrePuritySlider { get; }
            public ButtonIcon ClearBtn { get; }
#if ATD_REPLAY_LAB
            internal Func<string, string>? AccessControl;
#endif

            public Bindings(
                Func<IAreaManagingTower?> getTower,
                PanelWithHeader panel,
                FloatingColumn settings,
                Dropdown<AccessVehicleClearanceMode> accesswayModeDropdown,
                DumpingPriorityDropdown dumpingPriorityDropdown,
                Mafi.Unity.Ui.Library.Display maxLayersDisplay,
                Mafi.Unity.Ui.Library.Display minElevDisplay,
                SliderWithIncrements orePuritySlider,
                ButtonIcon clearBtn)
            {
                GetTower = getTower;
                Panel = panel;
                Settings = settings;
                AccesswayModeDropdown = accesswayModeDropdown;
                DumpingPriorityDropdown = dumpingPriorityDropdown;
                MaxLayersDisplay = maxLayersDisplay;
                MinElevDisplay = minElevDisplay;
                OrePuritySlider = orePuritySlider;
                ClearBtn = clearBtn;
            }
        }

        /// <summary>
        /// Uses the game's import-priority presentation (green import arrow and
        /// "1 - high" through "15 - low" labels) while reserving the final
        /// option value for ATD's vanilla-compatible passive mode.
        /// </summary>
        internal sealed class DumpingPriorityDropdown : PriorityDropdown
        {
            private const int PassiveOption = 15;
            private readonly Icon m_farmlandPriorityInfo;
            private bool m_farmlandPriorityActive;

            public DumpingPriorityDropdown()
                : base(DumpingPriorityOption,
                    new DisplayWithButton(
                        "Assets/Unity/UserInterface/General/Priority.svg",
                        Button.General))
            {
                // Vanilla sizes this field for two numeric digits. ATD also has
                // the text option "Passive", so reserve one stable width for
                // the longest display value instead of allowing it to wrap.
                DisplayButton.Display.RemoveFromHierarchy();
                m_farmlandPriorityInfo = new Icon(Mafi.Unity.Assets.Unity.UserInterface.General.InfoBubble_svg)
                    .Small().Color(ColorRgba.Yellow)
                    .Tooltip(AtdLocalization.DumpingPriorityFarmlandTooltip.AsFormatted)
                    .Visible(false);
                var priorityValue = new Row(4.px()).Width(72.px()).AlignItemsCenter();
                priorityValue.Add(DisplayButton.Display, m_farmlandPriorityInfo);
                DisplayButton.Row.Add(priorityValue);
                // Keep the outer dropdown intrinsically sized. Like the
                // scanning filter's DisplayRowWithButton, its visible frame is
                // then the row's right-aligned flex item; a second fixed width
                // on the wrapper otherwise makes the arrow overhang it.
                AsImportPrio();
                SetOptions(Enumerable.Range(0, PassiveOption + 1).ToArray());
            }

            public override Dropdown<int> SetValue(int displayedPriority,
                bool notifyChangeListeners = false)
            {
                int option = displayedPriority == AutoDepthDesignation.DumpingPriorityPassive
                    ? PassiveOption
                    : Math.Max(1, Math.Min(
                        AutoDepthDesignation.DumpingPriorityMaximum,
                        displayedPriority)) - 1;
                SetValueIndex(option, notifyChangeListeners);
                RefreshDisplay();
                return this;
            }

            internal void SetFarmlandPriorityActive(bool isActive)
            {
                m_farmlandPriorityActive = isActive;
                RefreshDisplay();
            }

            private void RefreshDisplay()
            {
                bool showTemporary = m_farmlandPriorityActive && SelectedValue == PassiveOption;
                int displayedPriority = showTemporary ? AutoDepthDesignation.DumpingPriorityMaximum
                    : DumpingPriorityFromOption(SelectedValue);
                DisplayButton.Display.Value(DumpingPriorityDisplay(displayedPriority))
                    .ColorIff(ColorRgba.Yellow, showTemporary);
                m_farmlandPriorityInfo.Visible(showTemporary);
            }
        }

        private static readonly Dictionary<object, Bindings> s_bindings =
            new Dictionary<object, Bindings>();

        internal static bool HasBindings(object key) => s_bindings.ContainsKey(key);

        internal static void CloseSettings(object key)
        {
            if (s_bindings.TryGetValue(key, out var b) && b.Settings.IsOpen) b.Settings.Close();
        }

        internal static void Initialize(ProtosDb? protosDb)
        {
            s_protosDb = protosDb;
        }

        /// <summary>
        /// Refreshes the display values of a previously built panel.
        /// Call this when the inspector switches to a different tower.
        /// </summary>
        internal static void RefreshDisplays(object key)
        {
            if (!s_bindings.TryGetValue(key, out var b)) return;
            var tower = b.GetTower();
            if (tower == null) return;
            FarmingAnalysisPanel.ResetContent(key);
            b.Panel.Collapsed(AutoDepthDesignation.GetTowerTerrainPanelCollapsed(tower));
            b.AccesswayModeDropdown.SetValue(AutoDepthDesignation.GetTowerVehicleClearance(tower));
            b.DumpingPriorityDropdown.SetValue(AutoDepthDesignation.GetTowerDumpingPriority(tower));
            b.DumpingPriorityDropdown.SetFarmlandPriorityActive(AutoDepthDesignation.UsesFarmlandDumpingPriority(tower));
            b.MaxLayersDisplay.SetValue(new LocStrFormatted(MaxLayersText(AutoDepthDesignation.GetTowerMaxLayersToExcavate(tower))));
            b.MinElevDisplay.SetValue(new LocStrFormatted(MinElevText(AutoDepthDesignation.GetTowerMaxDepthToDigTo(tower))));
            int orePurity = AutoDepthDesignation.GetTowerOrePurityLevel(tower);
            b.OrePuritySlider.Value(orePurity);
            b.OrePuritySlider.Tooltip(AtdModSettingsTab.BuildOreQualityValueTooltip(orePurity));
            bool hasGen = AutoDepthDesignation.HasGeneratedDesignationsForTower(tower);
            b.ClearBtn.Tooltip(AtdLocalization.Tip(hasGen ? AtdLocalization.DesigClearTipWithShiftClick : AtdLocalization.DesigClearTip));
        }

        /// <summary>
        /// Builds the full "Mining designations" panel and returns it. Insert the result
        /// at any position in any inspector's <c>Column</c>.
        /// </summary>
        /// <param name="getTower">
        /// Delegate that returns the currently active tower, called lazily inside button
        /// handlers and display refresh. May return null between inspector activations.
        /// </param>
        /// <param name="key">
        /// Opaque key (typically the inspector instance) used to route
        /// <see cref="RefreshDisplays"/> calls back to this panel. Pass the same key to
        /// <see cref="AutoDepthDesignation.CreateDesignationsForTower(IAreaManagingTower, object?)"/>
        /// so the Ore composition panel auto-refreshes after a scan.
        /// </param>
        /// <param name="dumpingControls">Native dumping box when present. Standalone panels keep the priority control.</param>
        internal static PanelWithHeader Build(Func<IAreaManagingTower?> getTower, object key, Column? dumpingControls = null)
        {
            var initialTower = getTower();

            // --- Ore picker ---
            SingleProductPickerUi? orePicker = null;
            if (s_protosDb != null)
            {
                try
                {
                    var minableProducts = s_protosDb.All<TerrainMaterialProto>()
                        .Select(m => (ProductProto)m.MinedProduct)
                        .Distinct()
                        .OrderBy(product => AutoDepthDesignation.GetProductPickerSortRank(product))
                        .ThenBy(product => product.Id.ToString(), StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (AutoDepthDesignation.GetMixedMinedMaterial() is { } mixedProduct && !minableProducts.Contains(mixedProduct))
                        minableProducts.Insert(0, mixedProduct);

                    orePicker = new SingleProductPickerUi(
                        () => minableProducts,
                        delegate(ProductProto selected)
                        {
                            var tower = getTower();
                            if (tower == null) return;
                            if (selected is LooseProductProto loose)
                            {
                                AutoDepthDesignation.SetSelectedOre(tower, loose);
                            }
                        },
                        () =>
                        {
                            var tower = getTower();
                            if (tower == null) return Option.None;
                            var sel = AutoDepthDesignation.GetSelectedOre(tower);
                            return sel != null ? Option.Some((ProductProto)sel) : Option.None;
                        },
                        delegate
                        {
                            var tower = getTower();
                            if (tower == null) return;
                            AutoDepthDesignation.SetSelectedOre(tower, null);
                        },
                        Mafi.Core.Tr.None,
                        compact: true,
                        primaryButtonIfNoProtoSet: false
                    );
                }



                catch (Exception ex)
                {
                    Log.Warning($"[ATD] EXCEPTION creating ore picker in DesignationPanel: {ex}");
                }
            }

            // --- Dig button ---
            var digBtn = new ButtonIconText(
                Button.Primary,
                "Assets/Unity/UserInterface/EntityIcons/Designation.png",
                AtdLocalization.DesigCreateBtn)
                .OnClick((Action)delegate
                {
                    try
                    {
                        var tower = getTower();
                        if (tower == null) return;
                        AutoDepthDesignation.CreateDesignationsForTower(tower, key);
                    }
                    catch (Exception ex) { Debug.Log($"[ATD] Dig button click EXCEPTION: {ex}"); }
                });
            digBtn.Tooltip(AtdLocalization.Tip(AtdLocalization.DesigCreateTip));
            digBtn.Icon.Size(Px.Auto, 24.px());

            var debrisBtn = new ButtonIcon(Button.General, s_debrisIconPath)
                .OnClick((Action)delegate
                {
                    try
                    {
                        var tower = getTower();
                        if (tower == null) return;
                        bool markUnreachable = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                        // The prop-removal manager now suspends and restores any
                        // existing designation, so cleanup no longer needs an
                        // override modifier to work in an already-designated cell.
                        AutoDepthDesignation.MarkDebrisForRemovalForTower(tower,
                            overrideExisting: true, markUnreachable);
                    }
                    catch (Exception ex) { Debug.Log($"[ATD] Debris button click EXCEPTION: {ex}"); }
                }, allowKeyPresses: true)
                .Tooltip(AtdLocalization.Tip(AtdLocalization.DesigDebrisTip));

            // --- Clear button ---
            bool initialHasGen = initialTower != null && AutoDepthDesignation.HasGeneratedDesignationsForTower(initialTower);
            var clearBtn = new ButtonIcon(Button.General, "Assets/Unity/UserInterface/General/Trash128.png")
                .OnClick((Action)delegate
                {
                    try
                    {
                        var tower = getTower();
                        if (tower == null) return;
                        AutoDepthDesignation.ClearDiagnosticOverlays();
                        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                            AutoDepthDesignation.ClearDesignationsForTower(tower);
                        else
                            AutoDepthDesignation.ClearGeneratedDesignationsForTower(tower);
                        RefreshDisplays(key);
                    }
                    catch (Exception ex) { Debug.Log($"[ATD] Clear button click EXCEPTION: {ex}"); }
                }, allowKeyPresses: true)
                .Tooltip(AtdLocalization.Tip(initialHasGen ? AtdLocalization.DesigClearTipWithShiftClick : AtdLocalization.DesigClearTip));

            digBtn.MarginTopBottom(1.pt());
            debrisBtn.MarginTopBottom(1.pt()).AlignSelfEnd();
            clearBtn.MarginTopBottom(1.pt()).AlignSelfEnd();

            var contentRow = new Row().Gap(3.pt()).AlignItemsEnd();
            contentRow.Add(new UiComponent().FlexGrow(1f));
            contentRow.Add(digBtn);
            contentRow.Add(new UiComponent().FlexGrow(1f));
            bool ShowFarmlandShortcut() => getTower() is Mafi.Core.Buildings.Mine.MineTower
                && AutoDepthDesignation.IsFarmlandToolAvailable;
            var farmlandBtn = new ButtonIcon(Button.Primary, AutoDepthDesignation.FarmlandToolIcon)
                .OnClick(AutoDepthDesignation.ToggleFarmlandTool)
                .Floater(AutoDepthDesignation.CreateFarmlandToolTooltip())
                .MarginTopBottom(1.pt()).AlignSelfEnd()
                .Visible(ShowFarmlandShortcut());
            contentRow.Add(farmlandBtn);
            contentRow.Observe(ShowFarmlandShortcut).DoOnSync(visible => farmlandBtn.Visible(visible));
            contentRow.Add(clearBtn);
            contentRow.Add(debrisBtn);

            var panel = new PanelWithHeader()
                .Title(AtdLocalization.DesigTitle,
                       AtdLocalization.PanelTip(AtdLocalization.DesigDescription));
            panel.Collapsed(initialTower != null
                ? AutoDepthDesignation.GetTowerTerrainPanelCollapsed(initialTower)
                : AutoTerrainDesignationsMod.TerrainDesignationsPanelCollapsed);
            panel.Header.OnClick((Action)delegate
            {
                panel.Collapsed(!panel.IsCollapsed);
                var t = getTower();
                if (t != null) AutoDepthDesignation.SetTowerTerrainPanelCollapsed(t, panel.IsCollapsed);
            });
            panel.BodyAdd(contentRow);

            // --- Accessway mode ---
            AccessVehicleClearanceMode initVehicleClearance = initialTower != null
                ? AutoDepthDesignation.GetTowerVehicleClearance(initialTower)
                : AccessVehicleClearanceMode.Auto;
            var accesswayModeDropdown = new Dropdown<AccessVehicleClearanceMode>(AccesswayModeOption)
                .SetOptions(
                    AccessVehicleClearanceMode.Off,
                    AccessVehicleClearanceMode.Auto,
                    AccessVehicleClearanceMode.T1,
                    AccessVehicleClearanceMode.T2,
                    AccessVehicleClearanceMode.T3,
                    AccessVehicleClearanceMode.LegacyWidth3,
                    AccessVehicleClearanceMode.LegacyWidth4,
                    AccessVehicleClearanceMode.LegacyWidth5)
                .SetValue(initVehicleClearance)
                .OnValueChanged((mode, _) =>
                {
                    var tower = getTower(); if (tower == null) return;
                    AutoDepthDesignation.SetTowerVehicleClearance(tower, mode);
                });
            accesswayModeDropdown.Width(130.px());
            var accesswayModeRow = new Row().MarginTop(1.pt());
            accesswayModeRow.Add(new Label(AtdLocalization.DesigAccesswayModeLabel));
            accesswayModeRow.Add(new UiComponent().FlexGrow(1f));
            accesswayModeRow.Add(accesswayModeDropdown);

            // --- Ore picker row ---
            if (orePicker != null)
            {
                var oreRow = new Row().MarginTop(1.pt());
                oreRow.Add(new Label(AtdLocalization.DesigScanningFilterLabel)
                    .Tooltip(AtdLocalization.DesigScanningFilterTip));
                oreRow.Add(new UiComponent().FlexGrow(1f));
                oreRow.Add(orePicker);
                panel.BodyAdd(oreRow);
            }

            var popup = new FloatingColumn(FloaterPositionPolicy.BELOW, keepOpenOnHover: false,
                openAfterDelay: false, closeOnClickOutside: true);
            var settings = new PanelWithHeader().Title(AtdLocalization.TowerSettingsButton.AsFormatted)
                .Width(460.px());
            popup.Add(settings);
            popup.OnOpen += _ => AutoDepthDesignation.PrepareTowerFence(getTower());
            popup.OnCloseDone += _ => AutoDepthDesignation.PrepareTowerFence(null);
            var settingsButton = new ButtonIcon(Button.General, Mafi.Unity.Assets.Unity.UserInterface.EntityIcons.Gears_png)
                .Tooltip(AtdLocalization.TowerSettingsButton.AsFormatted).MarginTopBottom(1.pt());
            settingsButton.OnClick((Action)(() =>
            {
                if (popup.IsOpen) { popup.Close(); return; }
                if (getTower() == null) return;
                RefreshDisplays(key);
                popup.Open(settingsButton);
            }));
            contentRow.InsertAt(0, settingsButton);
            settings.BodyAdd(AtdModSettingsTab.BuildSectionHeading(AtdLocalization.TowerMiningHeading.AsFormatted));

            // --- Depth limit ---
            int? initElev = initialTower != null
                ? AutoDepthDesignation.GetTowerMaxDepthToDigTo(initialTower)
                : AutoTerrainDesignationsMod.MaxDepthToDigTo;
            var minElevDisplay = new Mafi.Unity.Ui.Library.Display(new LocStrFormatted(MinElevText(initElev)))
                .MinDigits(3).AlignSelfStretch().MarginTopBottom(2.px());
            var depthRow = BuildStepRow(
                AtdLocalization.DesigElevLimitLabel,
                AtdLocalization.DesigElevLimitTip,
                minElevDisplay,
                (Action)delegate
                {
                    var tower = getTower(); if (tower == null) return;
                    int? cur = AutoDepthDesignation.GetTowerMaxDepthToDigTo(tower);
                    AutoDepthDesignation.SetTowerMaxDepthToDigTo(tower, cur == null ? -50 : cur.Value + ModifierStepSize());
                    minElevDisplay.SetValue(new LocStrFormatted(MinElevText(AutoDepthDesignation.GetTowerMaxDepthToDigTo(tower))));
                },
                (Action)delegate
                {
                    var tower = getTower(); if (tower == null) return;
                    int? cur = AutoDepthDesignation.GetTowerMaxDepthToDigTo(tower);
                    if (cur != null)
                    {
                        int next = cur.Value - ModifierStepSize();
                        AutoDepthDesignation.SetTowerMaxDepthToDigTo(tower, next < -50 ? (int?)null : next);
                    }
                    minElevDisplay.SetValue(new LocStrFormatted(MinElevText(AutoDepthDesignation.GetTowerMaxDepthToDigTo(tower))));
                });

            // --- Max layers ---
            int initLayers = initialTower != null
                ? AutoDepthDesignation.GetTowerMaxLayersToExcavate(initialTower)
                : AutoTerrainDesignationsMod.MaxLayersToExcavate;
            var maxLayersDisplay = new Mafi.Unity.Ui.Library.Display(new LocStrFormatted(MaxLayersText(initLayers)))
                .MinDigits(3).AlignSelfStretch().MarginTopBottom(2.px());
            settings.BodyAdd(BuildStepRow(
                AtdLocalization.DesigMaxLayersLabel,
                AtdLocalization.DesigMaxLayersTip,
                maxLayersDisplay,
                (Action)delegate
                {
                    var tower = getTower(); if (tower == null) return;
                    int cur = AutoDepthDesignation.GetTowerMaxLayersToExcavate(tower);
                    int step = ModifierStepSize();
                    if (cur != 0)
                        AutoDepthDesignation.SetTowerMaxLayersToExcavate(tower, cur + step > 50 ? 0 : cur + step);
                    maxLayersDisplay.SetValue(new LocStrFormatted(MaxLayersText(AutoDepthDesignation.GetTowerMaxLayersToExcavate(tower))));
                },
                (Action)delegate
                {
                    var tower = getTower(); if (tower == null) return;
                    int cur = AutoDepthDesignation.GetTowerMaxLayersToExcavate(tower);
                    AutoDepthDesignation.SetTowerMaxLayersToExcavate(tower, cur == 0 ? 50 : Math.Max(1, cur - ModifierStepSize()));
                    maxLayersDisplay.SetValue(new LocStrFormatted(MaxLayersText(AutoDepthDesignation.GetTowerMaxLayersToExcavate(tower))));
                }));

            settings.BodyAdd(depthRow);
            var mute = new ButtonText(Button.General, AtdLocalization.MuteAccess.AsFormatted, () =>
            {
                if (getTower() is { } tower) AutoDepthDesignation.ChangeAccessMute(tower, true);
                popup.Close();
            });
            var restore = new ButtonText(Button.General, AtdLocalization.RestoreAccess.AsFormatted, () =>
            {
                if (getTower() is { } tower) AutoDepthDesignation.ChangeAccessMute(tower, false);
                popup.Close();
            });
            void RefreshAccessActions()
            {
                var tower = getTower();
                mute.Visible(tower != null && AutoDepthDesignation.CanMuteAccess(tower));
                restore.Visible(tower != null && AutoDepthDesignation.HasMutedAccess(tower));
            }
            settings.BodyAdd(mute);
            settings.BodyAdd(restore);
            popup.OnOpen += _ => RefreshAccessActions();

            // --- Ore quality ---
            int initPurity = initialTower != null
                ? AutoDepthDesignation.GetTowerOrePurityLevel(initialTower)
                : AutoTerrainDesignationsMod.OrePurityLevel;
            var orePuritySlider = new SliderWithIncrements();
            void UpdateOrePurityTooltip(int value) =>
                orePuritySlider.Tooltip(AtdModSettingsTab.BuildOreQualityValueTooltip(value));
            orePuritySlider
                .Range(0, 4)
                .Value(initPurity)
                .OnValueChangedForPreview(value =>
                    UpdateOrePurityTooltip(value))
                .OnValueChanged(value =>
                {
                    UpdateOrePurityTooltip(value);
                    var tower = getTower(); if (tower == null) return;
                    AutoDepthDesignation.SetTowerOrePurityLevel(tower, value);
                });
            orePuritySlider.FlexGrow(0f).Width(140.px());
            UpdateOrePurityTooltip(initPurity);
            var orePurityRow = new Row().MarginTop(1.pt()).AlignItemsCenter().Gap(1.pt());
            orePurityRow.Add(new Label(AtdLocalization.DesigOrePurityLabel)
                .Tooltip(AtdLocalization.DesigOrePurityTip));
            orePurityRow.Add(new UiComponent().FlexGrow(1f));
            orePurityRow.Add(orePuritySlider);
            panel.BodyAdd(orePurityRow);

            settings.BodyAdd(AtdModSettingsTab.BuildSectionHeading(AtdLocalization.TowerVehiclesHeading.AsFormatted));
            FarmingAnalysisPanel.AddSettings(settings, getTower, key);

            // --- Dumping priority ---
            int initDumpingPriority = initialTower != null
                ? AutoDepthDesignation.GetTowerDumpingPriority(initialTower)
                : AutoDepthDesignation.DumpingPriorityWorldDefault;
            var dumpingPriorityDropdown = new DumpingPriorityDropdown();
            dumpingPriorityDropdown.SetValue(initDumpingPriority);
            dumpingPriorityDropdown.SetFarmlandPriorityActive(AutoDepthDesignation.UsesFarmlandDumpingPriority(initialTower));
            dumpingPriorityDropdown.OnValueChanged((priority, _) =>
                {
                    var tower = getTower(); if (tower == null) return;
                    int displayedPriority = DumpingPriorityFromOption(priority);
                    AutoDepthDesignation.SetTowerDumpingPriority(tower, displayedPriority);
                    dumpingPriorityDropdown.SetValue(displayedPriority);
                    dumpingPriorityDropdown.SetFarmlandPriorityActive(AutoDepthDesignation.UsesFarmlandDumpingPriority(tower));
                });
            var dumpingPriorityRow = new Row().AlignItemsCenter().MarginTop(1.pt());
            dumpingPriorityRow.Add(new Label(AtdLocalization.DumpingPriorityLabel.AsFormatted)
                .Tooltip(AtdLocalization.DumpingPriorityDescription.AsFormatted).FlexShrink(1f));
            dumpingPriorityRow.Add(new UiComponent().FlexGrow(1f));
            dumpingPriorityRow.Add(dumpingPriorityDropdown);
            if (dumpingControls != null)
                dumpingControls.InsertAt(0, dumpingPriorityRow.MarginRight(2.pt()));
            else
                panel.BodyAdd(dumpingPriorityRow);
            panel.BodyAdd(accesswayModeRow);
            dumpingPriorityRow.Observe(() => AutoDepthDesignation.UsesFarmlandDumpingPriority(getTower()))
                .DoOnSync(dumpingPriorityDropdown.SetFarmlandPriorityActive);

            settings.BodyAdd(AtdModSettingsTab.BuildSectionHeading(AtdLocalization.TowerOverlayHeading.AsFormatted)
                .Tooltip(AtdLocalization.TowerOverlayTip));
            AddOverlay(AtdLocalization.SettingsMiningHazardOverlayLabel, AtdLocalization.SettingsMiningHazardOverlayTooltip,
                s => s.Collapse, (s, v) => s.Collapse = v);
            AddOverlay(AtdLocalization.SettingsDumpingHazardOverlayLabel, AtdLocalization.SettingsDumpingHazardOverlayTooltip,
                s => s.Spread, (s, v) => s.Spread = v);
            AddOverlay(AtdLocalization.SettingsHazardFenceLabel, AtdLocalization.SettingsHazardFenceTooltip,
                s => s.Fence, (s, v) => s.Fence = v);

            void AddOverlay(LocStr label, LocStr tooltip, Func<AutoDepthDesignation.TowerOverlaySettings, bool?> read,
                Action<AutoDepthDesignation.TowerOverlaySettings, bool?> write)
            {
                var dropdown = new Dropdown<OverlayChoice>((choice, _, _) => new Label(choice switch
                {
                    OverlayChoice.Yes => AtdLocalization.TowerOverlayYes,
                    OverlayChoice.No => AtdLocalization.TowerOverlayNo,
                    _ => AtdLocalization.TowerOverlayDefault
                })).SetOptions(OverlayChoice.Default, OverlayChoice.Yes, OverlayChoice.No)
                    .OnValueChanged((choice, _) =>
                    {
                        if (getTower() is IAreaManagingTower tower)
                        {
                            write(AutoDepthDesignation.TowerOverlays(tower),
                                choice == OverlayChoice.Default ? (bool?)null : choice == OverlayChoice.Yes);
                            AutoDepthDesignation.RefreshTowerVisuals();
                        }
                    });
                popup.OnOpen += _ =>
                {
                    if (getTower() is IAreaManagingTower tower)
                        dropdown.SetValue(read(AutoDepthDesignation.TowerOverlays(tower)) switch
                        {
                            true => OverlayChoice.Yes, false => OverlayChoice.No, _ => OverlayChoice.Default
                        });
                };
                var row = new Row().AlignItemsCenter().MarginTop(1.pt());
                row.Add(new Label(label).Tooltip(tooltip), new UiComponent().FlexGrow(1f), dropdown.Width(130.px()));
                settings.BodyAdd(row);
            }

            s_bindings[key] = new Bindings(getTower, panel, popup, accesswayModeDropdown,
                dumpingPriorityDropdown,
                maxLayersDisplay, minElevDisplay, orePuritySlider, clearBtn);
#if ATD_REPLAY_LAB
            s_bindings[key].AccessControl = action =>
            {
                if (action == "expand") panel.Collapsed(false);
                if (action == "gear") return ClickAccessButton(settingsButton);
                if (action == "mute") return ClickAccessButton(mute);
                if (action == "unmute") return ClickAccessButton(restore);
                return $"open={popup.IsOpen} collapsed={panel.IsCollapsed} mute={mute.IsVisible()} restore={restore.IsVisible()}";
            };
#endif
            return panel;
        }

        private enum OverlayChoice { Default, Yes, No }

        private static Row BuildStepRow(
            LocStrFormatted label,
            LocStrFormatted tooltip,
            Mafi.Unity.Ui.Library.Display display,
            Action onPlus,
            Action onMinus)
        {
            var plusBtn = new ButtonIcon(Button.General, "Assets/Unity/UserInterface/General/Plus128.png")
                .Compact().IconSize(14.px()).OnClick(onPlus, allowKeyPresses: true);
            var minusBtn = new ButtonIcon(Button.General, "Assets/Unity/UserInterface/General/Minus128.png")
                .Compact().IconSize(14.px()).OnClick(onMinus, allowKeyPresses: true);
            var row = new Row().MarginTop(1.pt());
            row.Add(new Label(label).Tooltip(tooltip));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(minusBtn);
            row.Add(display);
            row.Add(plusBtn);
            return row;
        }

        private static int ModifierStepSize()
        {
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return 10;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return 5;
            return 1;
        }

        internal static UiComponent AccesswayModeOption(
            AccessVehicleClearanceMode mode,
            int index,
            bool isInDropdown) => new Label(AccesswayModeText(mode))
                .Tooltip(AccesswayModeTooltip(mode));

        internal static UiComponent DumpingPriorityOption(
            int option,
            int index,
            bool isInDropdown)
        {
            if (option == 15)
            {
                return new Label(AtdLocalization.DumpingPriorityPassiveLabel.AsFormatted)
                    .Tooltip(AtdLocalization.DumpingPriorityPassiveTooltip.AsFormatted);
            }

            return PriorityDropdown.GeneralPriorityFactory(option, index, isInDropdown);
        }

        internal static int DumpingPriorityFromOption(int option) =>
            option == 15
                ? AutoDepthDesignation.DumpingPriorityPassive
                : option + 1;

        private static LocStrFormatted DumpingPriorityDisplay(int displayedPriority) =>
            displayedPriority == AutoDepthDesignation.DumpingPriorityPassive
                ? AtdLocalization.DumpingPriorityPassiveLabel.AsFormatted
                : new LocStrFormatted(displayedPriority.ToString());

        internal static LocStrFormatted AccesswayModeText(AccessVehicleClearanceMode mode)
        {
            switch (mode)
            {
                case AccessVehicleClearanceMode.Off: return new LocStrFormatted("OFF");
                case AccessVehicleClearanceMode.Auto: return new LocStrFormatted("AUTO");
                case AccessVehicleClearanceMode.T1: return new LocStrFormatted("T1");
                case AccessVehicleClearanceMode.T2: return new LocStrFormatted("T2");
                case AccessVehicleClearanceMode.T3: return new LocStrFormatted("T3");
                case AccessVehicleClearanceMode.LegacyWidth3: return AtdLocalization.AccesswayModeLegacy3.AsFormatted;
                case AccessVehicleClearanceMode.LegacyWidth4: return AtdLocalization.AccesswayModeLegacy4.AsFormatted;
                case AccessVehicleClearanceMode.LegacyWidth5: return AtdLocalization.AccesswayModeLegacy5.AsFormatted;
                default: return new LocStrFormatted(mode.ToString());
            }
        }

        internal static LocStrFormatted AccesswayModeTooltip(AccessVehicleClearanceMode mode)
        {
            switch (mode)
            {
                case AccessVehicleClearanceMode.Off: return AtdLocalization.AccesswayModeOffTip.AsFormatted;
                case AccessVehicleClearanceMode.Auto: return AtdLocalization.AccesswayModeAutoTip.AsFormatted;
                case AccessVehicleClearanceMode.T1: return AtdLocalization.AccesswayModeT1Tip.AsFormatted;
                case AccessVehicleClearanceMode.T2: return AtdLocalization.AccesswayModeT2Tip.AsFormatted;
                case AccessVehicleClearanceMode.T3: return AtdLocalization.AccesswayModeT3Tip.AsFormatted;
                case AccessVehicleClearanceMode.LegacyWidth3: return AtdLocalization.AccesswayModeLegacy3Tip.AsFormatted;
                case AccessVehicleClearanceMode.LegacyWidth4: return AtdLocalization.AccesswayModeLegacy4Tip.AsFormatted;
                case AccessVehicleClearanceMode.LegacyWidth5: return AtdLocalization.AccesswayModeLegacy5Tip.AsFormatted;
                default: return LocStrFormatted.Empty;
            }
        }

        private static string MaxLayersText(int value) => value == 0 ? "\u221e" : value.ToString();

        private static string MinElevText(int? value)
        {
            if (value == null) return "-\u221e";
            return value.Value > 0 ? "+" + value.Value : value.Value.ToString();
        }

    }
}
