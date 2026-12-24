// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CoI.AutoHelpers.Settings;
using CoI.AutoHelpers.Preferences;
using Mafi;
using Mafi.Core.Syncers;
using Mafi.Localization;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using UnityEngine;
using Display = Mafi.Unity.Ui.Library.Display;
using SliderWithIncrements = Mafi.Unity.Ui.Library.SliderWithIncrements;
using Row = Mafi.Unity.UiToolkit.Library.Row;

namespace AutoTerrainDesignations
{
    internal static class AtdModSettingsTab
    {
        private const string MOD_ID = "auto-terrain-designations";
        private const string MOD_ICON = "Assets/Unity/UserInterface/Toolbar/Flatten.svg";
        private const string DEFAULTS_ICON = "Assets/Unity/UserInterface/Toolbar/Copy.svg";
        private const string GAME_SETTINGS_ICON = "Assets/Unity/UserInterface/EntityIcons/Gears.png";
        private const string ORE_QUALITY_ICON = "Assets/Unity/UserInterface/General/SwapVertical.svg";
        private const string PATHFINDER_ICON = "Assets/Unity/UserInterface/General/Connect128.png";

        internal static ModSettingsTab BuildDefaultsTab()
        {
            return new ModSettingsTab(
                MOD_ID,
                AtdLocalization.SettingsModName.AsFormatted,
                AtdLocalization.SettingsTabDefaults.AsFormatted,
                100,
                BuildDefaultsContent,
                DEFAULTS_ICON,
                MOD_ICON);
        }

        internal static ModSettingsTab BuildOreQualityTab()
        {
            return new ModSettingsTab(
                MOD_ID,
                AtdLocalization.SettingsModName.AsFormatted,
                AtdLocalization.SettingsTabOreQuality.AsFormatted,
                120,
                BuildOreQualityContent,
                ORE_QUALITY_ICON);
        }

        internal static ModSettingsTab BuildWorldSettingsTab()
        {
            return new ModSettingsTab(
                MOD_ID,
                AtdLocalization.SettingsModName.AsFormatted,
                AtdLocalization.SettingsTabWorldSettings.AsFormatted,
                110,
                BuildWorldSettingsContent,
                GAME_SETTINGS_ICON);
        }

        internal static ModSettingsTab BuildPathfinderTab()
        {
            return new ModSettingsTab(
                MOD_ID,
                AtdLocalization.SettingsModName.AsFormatted,
                AtdLocalization.SettingsTabPathfinder.AsFormatted,
                130,
                BuildPathfinderContent,
                PATHFINDER_ICON);
        }

        internal static ModSettingsTab BuildPlayerTab() => new ModSettingsTab(
            MOD_ID, AtdLocalization.SettingsModName.AsFormatted, AtdLocalization.SettingsTabPlayer.AsFormatted,
            90, BuildPlayerContent, GAME_SETTINGS_ICON, MOD_ICON);

        // Defaults edits the stored seed. This World uses the same controls against
        // live gameplay values. Neither tab writes through to the other implicitly.
        private sealed class Page
        {
            private readonly PreferenceGroup m_group;
            private readonly bool m_defaults;
            private static int s_defaultsRevision;
            private bool m_refreshing;
            private readonly HashSet<AutoDepthDesignation.Preference> m_visibleFields = new();
            private readonly List<Action> m_refreshers = new();
            private readonly Label m_status = new Label(LocStrFormatted.Empty);
            internal readonly Column Content = BuildSettingsColumn();

            internal Page(PreferenceGroup group, bool defaults = false)
            {
                m_group = group;
                m_defaults = defaults;
                if (defaults) Content.Observe(() => s_defaultsRevision).Do(_ => Refresh());
            }

            internal T Read<T>(string key)
            {
                var field = AutoDepthDesignation.Field(key);
                return (T)(m_defaults ? field.Preferred : field.Current());
            }

            internal bool Refreshing => m_refreshing;

            internal void ReportSave(bool saved) =>
                m_status.Value(saved ? LocStrFormatted.Empty : AtdLocalization.SettingsSaveFailed.AsFormatted);

            internal void Change(string key, object value)
            {
                if (m_refreshing) return;
                var field = AutoDepthDesignation.Field(key);
                if (m_defaults)
                {
                    if (!field.Valid(value) || Equals(value, field.Preferred)) return;
                    ReportSave(AutoDepthDesignation.SavePreferences(new[] { field }, _ => value));
                }
                else
                {
                    field.Apply(value);
                    if (field.World) return;
                    ReportSave(AutoDepthDesignation.SaveCurrentPreferences(new[] { field }));
                }
            }

            internal void OnRefresh(Action action) => m_refreshers.Add(action);

            private void Reset(IEnumerable<AutoDepthDesignation.Preference> fields)
            {
                if (!m_defaults)
                    foreach (var field in fields) field.Apply(field.World ? field.Preferred : field.Factory);
                if (m_defaults || m_group != PreferenceGroup.World)
                    ReportSave(AutoDepthDesignation.SavePreferences(fields, field => field.Factory));
                Refresh();
            }

            private void Refresh()
            {
                m_refreshing = true;
                try { foreach (var refresh in m_refreshers) refresh(); }
                finally { m_refreshing = false; }
            }

            internal void Add(Row row, params string[] keys)
            {
                var fields = keys.Select(AutoDepthDesignation.Field).ToArray();
                m_visibleFields.UnionWith(fields);
                PreferenceUi.AddReset(row,
                    () => fields.Any(f => f.CanReset(m_defaults)),
                    () => (m_group == PreferenceGroup.World && !m_defaults
                        ? AtdLocalization.SettingsRestoreDefaults : AtdLocalization.SettingsFactoryReset).AsFormatted,
                    () => Reset(fields));
                Content.Add(row);
            }

            internal void Toggle(string key, LocStr label, LocStr tooltip) =>
                Add(BuildToggleRow(label.AsFormatted, tooltip.AsFormatted,
                    () => Read<bool>(key), v => Change(key, v), m_refreshers), key);

            internal void Integer(string key, LocStr label, LocStr tooltip,
                int step = 1, int shift = 5, int ctrl = 10, Func<int, string>? format = null) =>
                Add(BuildIntStepRow(label.AsFormatted, tooltip.AsFormatted, () => Read<int>(key),
                    v => Change(key, v), format ?? (v => v.ToString(CultureInfo.InvariantCulture)),
                    m_refreshers, step, shift, ctrl), key);

            internal void Number(string key, LocStr label, LocStr tooltip,
                float step = 0.05f, float shift = 0.1f, float ctrl = 0.25f) =>
                Add(BuildFloatStepRow(label.AsFormatted, tooltip.AsFormatted, () => Read<float>(key),
                    v => Change(key, Math.Max(0, v)), FormatFloat, m_refreshers, step, shift, ctrl), key);

            internal void AddBottomFlattening() =>
                Add(BuildIntStepRow(AtdLocalization.SettingsBottomFlatteningLabel.AsFormatted,
                    AtdLocalization.SettingsBottomFlatteningTooltip.AsFormatted, GetBottomFlatteningValue,
                    value =>
                    {
                        SetBottomFlatteningValue(value);
                        ReportSave(AutoDepthDesignation.SaveCurrentPreferences(new[] { AutoDepthDesignation.Field("bottomFlatteningEnabled"),
                            AutoDepthDesignation.Field("bottomFlatteningStrength") }));
                    }, v => v.ToString(CultureInfo.InvariantCulture), m_refreshers),
                    "bottomFlatteningEnabled", "bottomFlatteningStrength");

            internal UiComponent Finish()
            {
                bool world = m_group == PreferenceGroup.World && !m_defaults;
                var reset = PreferenceUi.ConfirmReset(
                    (world ? AtdLocalization.SettingsRestoreDefaults : AtdLocalization.SettingsResetGroup).AsFormatted,
                    AtdLocalization.SettingsConfirmReset.AsFormatted, AtdLocalization.SettingsCancelReset.AsFormatted,
                    () => Reset(m_visibleFields), () => m_visibleFields.Any(f => f.CanReset(m_defaults)));
                if (world)
                {
                    var actions = new Row(2.pt()).AlignItemsCenter().JustifyItemsSpaceBetween();
                    actions.Add(reset.NoShrink());
                    actions.Add(new ButtonText(Button.Primary, AtdLocalization.SettingsSaveAsGlobal.AsFormatted, () =>
                    {
                        bool saved = AutoDepthDesignation.SaveCurrentPreferences(m_visibleFields);
                        if (saved) ++s_defaultsRevision;
                        m_status.Value((saved ? AtdLocalization.SettingsSavedToFile : AtdLocalization.SettingsSaveFailed).AsFormatted);
                    }).Tooltip(AtdLocalization.SettingsSaveAsGlobalTooltip.AsFormatted)
                        .Compact().FlexShrink(1f).TextOverflow(TextOverflow.Wrap));
                    Content.Add(actions);
                    Content.Add(m_status.AlignSelfEnd());
                }
                else
                {
                    Content.Add(m_status);
                    Content.Add(reset);
                }
                return Content;
            }
        }

#if ATD_REPLAY_LAB
        // Inspect real toolkit controls on the Unity thread. Never click the confirm button.
        internal static string TestResetControls()
        {
            var field = AutoDepthDesignation.Field("miningHazardOverlayEnabled");
            object original = field.Preferred;
            try
            {
                var player = BuildPlayerContent();
                if (player.AllChildren.First() is not Toggle)
                    throw new InvalidOperationException("Missing Steam Cloud toggle.");
                var page = new Page(PreferenceGroup.World, defaults: true);
                field.Preferred = field.Factory;
                page.Toggle(field.Key, AtdLocalization.SettingsMiningHazardOverlayLabel, AtdLocalization.SettingsMiningHazardOverlayTooltip);
                var reset = page.Finish().AllChildren.Last();
                var button = (ButtonText)reset.AllChildren.First();
                var confirmation = reset.AllChildren.Last();
                void Check(bool enabled, bool confirming)
                {
                    reset.m_updater.Value.SyncUpdate();
                    reset.m_updater.Value.RenderUpdate();
                    if (button.ButtonElement.enabledSelf != enabled || confirmation.IsVisible() != confirming)
                        throw new InvalidOperationException($"Expected enabled={enabled}, confirming={confirming}.");
                }
                Check(false, false);
                field.Preferred = !(bool)field.Factory;
                Check(true, false);
                button.m_onClick.Value();
                Check(true, true);
                field.Preferred = field.Factory;
                Check(false, false);
                return $"[ATD Regression] settings-reset OK cloud={AutoDepthDesignation.CloudEnabled}";
            }
            finally { field.Preferred = original; }
        }
#endif

        private static UiComponent BuildPlayerContent()
        {
            var page = new Page(PreferenceGroup.Player);
            // This device's opt-out survives a Player tab reset.
            page.Content.Add(new Toggle(standalone: true).Label(AtdLocalization.CloudSync.AsFormatted)
                .Value(AutoDepthDesignation.CloudEnabled).OnValueChanged(AutoDepthDesignation.SetCloudEnabled)
                .Tooltip(AtdLocalization.CloudSyncTip.AsFormatted));
            page.Toggle("terrainDesignationsPanelCollapsed", AtdLocalization.SettingsMiningPanelCollapsedLabel, AtdLocalization.SettingsMiningPanelCollapsedTooltip);
            page.Toggle("oreCompositionPanelCollapsed", AtdLocalization.SettingsOrePanelCollapsedLabel, AtdLocalization.SettingsOrePanelCollapsedTooltip);
            page.Toggle("showSlopeChevrons", AtdLocalization.SettingsSlopeChevronsLabel, AtdLocalization.SettingsSlopeChevronsTooltip);
            page.Toggle("includeLandslides", AtdLocalization.OreSlides, AtdLocalization.OreSlidesTip);
            page.AddBottomFlattening();
            page.Integer("batchSize", AtdLocalization.SettingsBatchSizeLabel, AtdLocalization.SettingsBatchSizeTooltip);
            page.Content.Add(BuildSectionHeading(AtdLocalization.SettingsHeadingNotifications.AsFormatted));
            page.Toggle("excavatorCompletionNotifications", AtdLocalization.SettingsExcavatorNotificationsLabel, AtdLocalization.SettingsExcavatorNotificationsTooltip);
            page.Toggle("rampNotificationsEnabled", AtdLocalization.SettingsRampNotificationsLabel, AtdLocalization.SettingsRampNotificationsTooltip);
            return page.Finish();
        }

        private static UiComponent BuildDefaultsContent() => BuildWorldPage(true);
        private static UiComponent BuildWorldSettingsContent() => BuildWorldPage(false);

        private static UiComponent BuildWorldPage(bool defaults)
        {
            var page = new Page(PreferenceGroup.World, defaults);
            var content = page.Content;
            content.Add(BuildSectionHeading((defaults ? AtdLocalization.SettingsFutureWorlds : AtdLocalization.SettingsCurrentWorld).AsFormatted));
            page.Add(BuildAccesswayModeRow(page), "vehicleClearance");
            page.Add(BuildDumpingPriorityRow(page), "dumpingPriority");
            page.Integer("maxLayersToExcavate", AtdLocalization.DesigMaxLayersLabel, AtdLocalization.DesigMaxLayersTip, format: FormatNoLimitZero);
            page.Add(BuildNullableDepthRow(page), "maxDepthToDigTo");
            page.Add(BuildOreQualitySliderRow(page), "orePurityLevel");
            page.Integer("maxSlopeHeightDiff", AtdLocalization.SettingsMaxSlopeLabel, AtdLocalization.SettingsMaxSlopeTooltip);
            page.Add(BuildExcavatorIdlePolicyRow(page), "excavatorIdlePolicy");
            page.Add(BuildTruckIdlePolicyRow(page), "truckIdlePolicy");
            page.Toggle("filterOreSpikes", AtdLocalization.SettingsFilterOreSpikesLabel, AtdLocalization.SettingsFilterOreSpikesTooltip);
            content.Add(BuildSectionHeading(AtdLocalization.SettingsHeadingPerformance.AsFormatted));
            page.Toggle("useWorkerThread", AtdLocalization.SettingsUseWorkerThreadLabel, AtdLocalization.SettingsUseWorkerThreadTooltip);
            page.Toggle("reduceOversizedAreas", AtdLocalization.SettingsReduceOversizedAreasLabel, AtdLocalization.SettingsReduceOversizedAreasTooltip);
            content.Add(BuildSectionHeading(AtdLocalization.SettingsHeadingWorldSafety.AsFormatted));
            page.Toggle("accessAvoidOcean", AtdLocalization.SettingsAvoidOceanLabel, AtdLocalization.SettingsAvoidOceanTooltip);
            page.Toggle("accessAvoidBuildings", AtdLocalization.SettingsAvoidBuildingsLabel, AtdLocalization.SettingsAvoidBuildingsTooltip);
            page.Toggle("allowRampsOutsideTowerAreas", AtdLocalization.SettingsAllowRampsOutsideTowerAreasLabel, AtdLocalization.SettingsAllowRampsOutsideTowerAreasTooltip);
            page.Toggle("accessHarvestDisruptedTrees", AtdLocalization.SettingsHarvestDisruptedTreesLabel, AtdLocalization.SettingsHarvestDisruptedTreesTooltip);
            page.Toggle("accessAllowDigToRemoveDebris", AtdLocalization.SettingsAllowDigToRemoveDebrisLabel, AtdLocalization.SettingsAllowDigToRemoveDebrisTooltip);
            page.Add(BuildQuickRemoveDebrisPolicyRow(page), "accessQuickRemoveDebrisPolicy");
            content.Add(BuildSectionHeading(AtdLocalization.SettingsHeadingMiningVisualization.AsFormatted));
            page.Toggle("miningHazardOverlayEnabled", AtdLocalization.SettingsMiningHazardOverlayLabel, AtdLocalization.SettingsMiningHazardOverlayTooltip);
            page.Toggle("dumpingHazardOverlayEnabled", AtdLocalization.SettingsDumpingHazardOverlayLabel, AtdLocalization.SettingsDumpingHazardOverlayTooltip);
            page.Toggle("hazardFenceEnabled", AtdLocalization.SettingsHazardFenceLabel, AtdLocalization.SettingsHazardFenceTooltip);
            if (!defaults)
            {
                content.Add(BuildSectionHeading(AtdLocalization.SettingsHeadingAdditionalFeatures.AsFormatted));
                var refresh = new List<Action>();
                content.Add(BuildToggleRow(AtdLocalization.SettingsDefaultMineLabel.AsFormatted,
                    AtdLocalization.SettingsDefaultMineTooltip.AsFormatted, () => AutoDepthDesignation.DefaultMineEnabled,
                    AutoDepthDesignation.SetDefaultMineEnabled, refresh));
            }
            return page.Finish();
        }

        private static UiComponent BuildOreQualityContent()
        {
            var page = new Page(PreferenceGroup.Ore);
            for (int level = 0; level < AutoDepthDesignation.PurityLevelCount; level++)
            {
                page.Content.Add(BuildSectionHeading(L(LevelName(level))));
                page.Number("minOreHeightByLevel." + level, AtdLocalization.SettingsMinOreHeightLabel, AtdLocalization.SettingsMinOreHeightTooltip);
                page.Number("minBottomOreDensityByLevel." + level, AtdLocalization.SettingsMinBottomDensityLabel, AtdLocalization.SettingsMinBottomDensityTooltip);
                page.Number("minOrePurityRatioByLevel." + level, AtdLocalization.SettingsMinOrePurityLabel, AtdLocalization.SettingsMinOrePurityTooltip);
                page.Integer("minComponentSizeByLevel." + level, AtdLocalization.SettingsMinComponentSizeLabel, AtdLocalization.SettingsMinComponentSizeTooltip);
            }
            return page.Finish();
        }

        private static UiComponent BuildPathfinderContent()
        {
            var content = BuildSettingsColumn();
            content.Add(BuildPathfinderWorldOptions(defaults: false));
            content.Add(BuildPathfinderWorldOptions(defaults: true));
            content.Add(BuildSectionHeading(AtdLocalization.SettingsTabPathfinder.AsFormatted));
            content.Add(BuildPathfinderTuning());
            return content;
        }

        private static UiComponent BuildPathfinderWorldOptions(bool defaults)
        {
            var page = new Page(PreferenceGroup.World, defaults);
            page.Content.Add(BuildSectionHeading((defaults ? AtdLocalization.SettingsFutureWorlds : AtdLocalization.SettingsTabWorldSettings).AsFormatted));
            page.Toggle("experimentalHybridAccess", AtdLocalization.SettingsHybridAccessLabel, AtdLocalization.SettingsHybridAccessTooltip);
            page.Toggle("globalPathfinder", AtdLocalization.SettingsGlobalPathfinderLabel, AtdLocalization.SettingsGlobalPathfinderTooltip);
            return page.Finish();
        }

        private static UiComponent BuildPathfinderTuning()
        {
            var page = new Page(PreferenceGroup.Pathfinder);
            page.Add(BuildSafetyPolicySliderRow(page), "accessRaySlopeConservatism", "accessRayEndBuffer");
            page.Toggle("suppressLegacyAccessRamps", AtdLocalization.SettingsSuppressLegacyRampsLabel, AtdLocalization.SettingsSuppressLegacyRampsTooltip);
            page.Number("accessLandscapingCostDistanceScale", AtdLocalization.SettingsAccessLandscapingCostScaleLabel, AtdLocalization.SettingsAccessLandscapingCostScaleTooltip);
            page.Number("accessPropCleanupLandscapingCost", AtdLocalization.SettingsAccessPropCleanupLandscapingCostLabel, AtdLocalization.SettingsAccessPropCleanupLandscapingCostTooltip);
            page.Number("accessLandslideRunPerHeight", AtdLocalization.SettingsAccessLandslideRunLabel, AtdLocalization.SettingsAccessLandslideRunTooltip);
            page.Content.Add(BuildSectionHeading(AtdLocalization.SettingsPathfinderCostsHeading.AsFormatted));
            page.Number("accessGeneratedVFixedCost", AtdLocalization.SettingsTerrainDesignationCostLabel, AtdLocalization.SettingsTerrainDesignationCostTooltip);
            page.Number("accessDirectWorkWeight", AtdLocalization.SettingsDirectTerrainWorkWeightLabel, AtdLocalization.SettingsDirectTerrainWorkWeightTooltip);
            page.Number("accessSideRayWeight", AtdLocalization.SettingsSideRayWorkWeightLabel, AtdLocalization.SettingsSideRayWorkWeightTooltip);
            page.Integer("accessCandidateRayMaxDistance", AtdLocalization.SettingsCandidateRayMaxDistanceLabel, AtdLocalization.SettingsCandidateRayMaxDistanceTooltip);
            page.Content.Add(BuildSectionHeading(AtdLocalization.SettingsPathfinderLimitsHeading.AsFormatted));
            page.Integer("accessMaxVisitedNodes", AtdLocalization.SettingsMaximumVisitedNodesLabel, AtdLocalization.SettingsMaximumVisitedNodesTooltip, 10000, 50000, 100000);
            page.Integer("accessSearchTimeoutSeconds", AtdLocalization.SettingsSearchTimeoutLabel, AtdLocalization.SettingsSearchTimeoutTooltip, 5, 15, 60);
            page.Integer("accessSearchFrameBudgetMs", AtdLocalization.SettingsFrameBudgetLabel, AtdLocalization.SettingsFrameBudgetTooltip);
            page.Number("accessRayMaxCost", AtdLocalization.SettingsRayMaximumCostLabel, AtdLocalization.SettingsRayMaximumCostTooltip, 10f, 50f, 100f);
            page.Number("accessRayUnresolvedPenalty", AtdLocalization.SettingsUnresolvedRayPenaltyLabel, AtdLocalization.SettingsUnresolvedRayPenaltyTooltip, 10f, 50f, 100f);
            return page.Finish();
        }

        private static Column BuildSettingsColumn()
        {
            return new Column(2.pt())
                .AlignItemsStretch()
                .PaddingLeft(1.pt())
                .PaddingRight(1.pt());
        }

        internal static Title BuildSectionHeading(LocStrFormatted title)
        {
            return new Title(title)
                .Color(Theme.PrimaryColor)
                .MarginTop(2.pt())
                .MarginLeft(-1.pt());
        }

        private static Row BuildAccesswayModeRow(Page page)
        {
            var dropdown = new Dropdown<AccessVehicleClearanceMode>(DesignationPanel.AccesswayModeOption)
                .SetOptions(
                    AccessVehicleClearanceMode.Off,
                    AccessVehicleClearanceMode.Auto,
                    AccessVehicleClearanceMode.T1,
                    AccessVehicleClearanceMode.T2,
                    AccessVehicleClearanceMode.T3,
                    AccessVehicleClearanceMode.LegacyWidth3,
                    AccessVehicleClearanceMode.LegacyWidth4,
                    AccessVehicleClearanceMode.LegacyWidth5)
                .SetValue((AccessVehicleClearanceMode)page.Read<int>("vehicleClearance"))
                .OnValueChanged((mode, _) => page.Change("vehicleClearance", (int)mode));
            dropdown.Width(130.px());
            page.OnRefresh(() => dropdown.SetValue((AccessVehicleClearanceMode)page.Read<int>("vehicleClearance")));

            var row = new Row().MarginTop(1.pt()).AlignItemsCenter();
            row.Add(new Label(AtdLocalization.DesigAccesswayModeLabel.AsFormatted));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(dropdown);
            return row;
        }

        private static Row BuildDumpingPriorityRow(Page page)
        {
            var dropdown = new DesignationPanel.DumpingPriorityDropdown();
            dropdown.SetValue(page.Read<int>("dumpingPriority"));
            dropdown.OnValueChanged((option, _) =>
                {
                    int priority = DesignationPanel.DumpingPriorityFromOption(option);
                    page.Change("dumpingPriority", priority);
                    dropdown.SetValue(priority);
                });
            page.OnRefresh(() => dropdown.SetValue(
                page.Read<int>("dumpingPriority")));

            var row = new Row().MarginTop(1.pt()).AlignItemsCenter();
            row.Add(new Label(AtdLocalization.DumpingPriorityLabel.AsFormatted)
                .Tooltip(AtdLocalization.DumpingPriorityDescription.AsFormatted));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(dropdown);
            return row;
        }

        private static Row BuildOreQualitySliderRow(Page page)
        {
            int currentLevel = page.Read<int>("orePurityLevel");
            var slider = new SliderWithIncrements();
            void UpdateValueTooltip(int value) =>
                slider.Tooltip(BuildOreQualityValueTooltip(value));
            slider
                .Range(0, 4)
                .Value(currentLevel)
                .OnValueChangedForPreview(value =>
                    UpdateValueTooltip(value))
                .OnValueChanged(value =>
                {
                    page.Change("orePurityLevel", value);
                    UpdateValueTooltip(page.Read<int>("orePurityLevel"));
                });
            slider.FlexGrow(0f).Width(150.px());
            UpdateValueTooltip(currentLevel);
            page.OnRefresh(() =>
            {
                int value = page.Read<int>("orePurityLevel");
                slider.Value(value);
                UpdateValueTooltip(value);
            });

            var row = new Row().MarginTop(1.pt()).AlignItemsCenter().Gap(1.pt());
            row.Add(new Label(AtdLocalization.DesigOrePurityLabel.AsFormatted)
                .Tooltip(AtdLocalization.DesigOrePurityTip.AsFormatted));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(slider);
            return row;
        }

        internal static LocStrFormatted BuildOreQualityValueTooltip(int level)
        {
            string qualityName = level switch
            {
                0 => AtdLocalization.OreQualityOff.TranslatedString,
                1 => AtdLocalization.OreQualityLow.TranslatedString,
                2 => AtdLocalization.OreQualityMedium.TranslatedString,
                3 => AtdLocalization.OreQualityHigh.TranslatedString,
                4 => AtdLocalization.OreQualityMaximum.TranslatedString,
                _ => level.ToString(CultureInfo.InvariantCulture),
            };
            string tooltip = string.Format(
                CultureInfo.InvariantCulture,
                AtdLocalization.OreQualityValueTooltip.TranslatedString,
                qualityName,
                AutoDepthDesignation.GetMinOreHeightForLevel(level),
                AutoDepthDesignation.GetMinBottomOreDensityForLevel(level),
                AutoDepthDesignation.GetMinOrePurityForLevel(level),
                AutoDepthDesignation.GetMinComponentSizeForLevel(level));
            return new LocStrFormatted(tooltip);
        }

        private static Row BuildSafetyPolicySliderRow(Page page)
        {
            SafetyPolicy currentPolicy = AutoTerrainDesignationsMod.GetSafetyPolicy();
            var slider = new SliderWithIncrements();
            void UpdateValueTooltip(int value) =>
                slider.Tooltip(BuildSafetyPolicyValueTooltip((SafetyPolicy)value));
            slider
                .Range((int)SafetyPolicy.Min, (int)SafetyPolicy.Max)
                .Value((int)currentPolicy)
                .OnValueChangedForPreview(value =>
                {
                    UpdateValueTooltip(value);
                })
                .OnValueChanged(value =>
                {
                    if (page.Refreshing) return;
                    AutoTerrainDesignationsMod.SetSafetyPolicy((SafetyPolicy)value);
                    page.ReportSave(AutoDepthDesignation.SaveCurrentPreferences(new[] { AutoDepthDesignation.Field("accessRaySlopeConservatism"),
                        AutoDepthDesignation.Field("accessRayEndBuffer") }));
                    SafetyPolicy selectedPolicy = AutoTerrainDesignationsMod.GetSafetyPolicy();
                    UpdateValueTooltip((int)selectedPolicy);
                });
            slider.FlexGrow(0f).Width(150.px());
            UpdateValueTooltip((int)currentPolicy);
            page.OnRefresh(() =>
            {
                int value = (int)AutoTerrainDesignationsMod.GetSafetyPolicy();
                slider.Value(value);
                UpdateValueTooltip(value);
            });

            var row = new Row().MarginTop(1.pt()).AlignItemsCenter().Gap(1.pt());
            row.Add(new Label(AtdLocalization.SettingsSafetyPolicyLabel.AsFormatted)
                .Tooltip(AtdLocalization.SettingsSafetyPolicyTooltip.AsFormatted));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(slider);
            return row;
        }

        private static LocStrFormatted BuildSafetyPolicyValueTooltip(SafetyPolicy policy)
        {
            AutoTerrainDesignationsMod.GetSafetyPolicyParameters(
                policy, out float slope, out int buffer);
            string tooltip = string.Format(
                CultureInfo.InvariantCulture,
                AtdLocalization.SettingsSafetyPolicyValueTooltip.TranslatedString,
                FormatSafetyPolicyLong(policy),
                slope,
                buffer);
            return new LocStrFormatted(tooltip);
        }

        private static string FormatSafetyPolicyLong(SafetyPolicy policy)
        {
            switch (policy)
            {
                case SafetyPolicy.Min: return AtdLocalization.SettingsSafetyPolicyMinimum.TranslatedString;
                case SafetyPolicy.Low: return AtdLocalization.SettingsSafetyPolicyLow.TranslatedString;
                case SafetyPolicy.High: return AtdLocalization.SettingsSafetyPolicyHigh.TranslatedString;
                case SafetyPolicy.Max: return AtdLocalization.SettingsSafetyPolicyMaximum.TranslatedString;
                default: return AtdLocalization.SettingsSafetyPolicyBalanced.TranslatedString;
            }
        }

        private static Row BuildQuickRemoveDebrisPolicyRow(Page page)
        {
            var dropdown = new Dropdown<QuickRemoveDebrisPolicy>(QuickRemoveDebrisOption)
                .SetOptions(
                    QuickRemoveDebrisPolicy.Always,
                    QuickRemoveDebrisPolicy.Restrictive,
                    QuickRemoveDebrisPolicy.Never)
                .SetValue((QuickRemoveDebrisPolicy)page.Read<int>("accessQuickRemoveDebrisPolicy"))
                .OnValueChanged((policy, _) =>
                    page.Change("accessQuickRemoveDebrisPolicy", (int)policy));
            dropdown.Width(110.px());
            page.OnRefresh(() => dropdown.SetValue(
                (QuickRemoveDebrisPolicy)page.Read<int>("accessQuickRemoveDebrisPolicy")));

            var row = new Row().MarginTop(1.pt()).AlignItemsCenter();
            row.Add(new Label(AtdLocalization.SettingsQuickRemoveDebrisLabel.AsFormatted)
                .Tooltip(AtdLocalization.SettingsQuickRemoveDebrisTooltip.AsFormatted));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(dropdown);
            return row;
        }

        private static UiComponent QuickRemoveDebrisOption(
            QuickRemoveDebrisPolicy policy, int index, bool isInDropdown)
        {
            switch (policy)
            {
                case QuickRemoveDebrisPolicy.Always:
                    return new Label(AtdLocalization.SettingsQuickRemoveDebrisAlways.AsFormatted)
                        .Tooltip(AtdLocalization.SettingsQuickRemoveDebrisAlwaysTooltip.AsFormatted);
                case QuickRemoveDebrisPolicy.Never:
                    return new Label(AtdLocalization.SettingsQuickRemoveDebrisNever.AsFormatted)
                        .Tooltip(AtdLocalization.SettingsQuickRemoveDebrisNeverTooltip.AsFormatted);
                default:
                    return new Label(AtdLocalization.SettingsQuickRemoveDebrisRestrictive.AsFormatted)
                        .Tooltip(AtdLocalization.SettingsQuickRemoveDebrisRestrictiveTooltip.AsFormatted);
            }
        }

        private static Row BuildExcavatorIdlePolicyRow(Page page)
        {
            var dropdown = new Dropdown<ExcavatorIdleBehavior>(ExcavatorIdlePolicyUi.Option)
                .SetOptions(ExcavatorIdleBehavior.ParkAtTower, ExcavatorIdleBehavior.StayPut, ExcavatorIdleBehavior.SoftRelease)
                .SetValue((ExcavatorIdleBehavior)page.Read<int>("excavatorIdlePolicy"))
                .OnValueChanged((policy, _) => page.Change("excavatorIdlePolicy", (int)policy));
            dropdown.Width(130.px());
            page.OnRefresh(() => dropdown.SetValue((ExcavatorIdleBehavior)page.Read<int>("excavatorIdlePolicy")));

            var row = new Row().MarginTop(1.pt()).AlignItemsCenter();
            row.Add(new Label(AtdLocalization.ExcavatorIdlePolicyLabel.AsFormatted)
                .Tooltip(AtdLocalization.ExcavatorIdlePolicyTip.AsFormatted));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(dropdown);
            return row;
        }

        private static Row BuildTruckIdlePolicyRow(Page page)
        {
            var dropdown = new Dropdown<TruckIdleBehavior>(TruckIdlePolicyUi.Option)
                .SetOptions(
                    TruckIdleBehavior.ParkAtTower,
                    TruckIdleBehavior.StayPut,
                    TruckIdleBehavior.HelpDumping,
                    TruckIdleBehavior.SoftRelease)
                .SetValue((TruckIdleBehavior)page.Read<int>("truckIdlePolicy"))
                .OnValueChanged((policy, _) =>
                    page.Change("truckIdlePolicy", (int)policy));
            dropdown.Width(130.px());
            page.OnRefresh(() => dropdown.SetValue((TruckIdleBehavior)page.Read<int>("truckIdlePolicy")));

            var row = new Row().MarginTop(1.pt()).AlignItemsCenter();
            row.Add(new Label(AtdLocalization.FarmingTruckIdlePolicyLabel.AsFormatted)
                .Tooltip(AtdLocalization.FarmingTruckIdlePolicyTip.AsFormatted));
            row.Add(new UiComponent().FlexGrow(1f));
            row.Add(dropdown);
            return row;
        }

        private static Row BuildNullableDepthRow(Page page)
        {
            var display = new Display(L(FormatDepth(AutoDepthDesignation.DecodeDepth(page.Read<string>("maxDepthToDigTo")))))
                .MinDigits(4)
                .AlignSelfStretch()
                .MarginTopBottom(2.px());
            void Refresh() => display.SetValue(L(FormatDepth(AutoDepthDesignation.DecodeDepth(page.Read<string>("maxDepthToDigTo")))));
            page.OnRefresh(Refresh);

            var row = BuildStepRow(
                AtdLocalization.DesigElevLimitLabel.AsFormatted,
                AtdLocalization.DesigElevLimitTip.AsFormatted,
                display,
                () =>
                {
                    int? current = AutoDepthDesignation.DecodeDepth(page.Read<string>("maxDepthToDigTo"));
                    page.Change("maxDepthToDigTo", AutoDepthDesignation.EncodeDepth(current == null ? -50 : current.Value + ModifierStepSize()));
                    Refresh();
                },
                () =>
                {
                    int? current = AutoDepthDesignation.DecodeDepth(page.Read<string>("maxDepthToDigTo"));
                    if (current != null)
                    {
                        int next = current.Value - ModifierStepSize();
                        page.Change("maxDepthToDigTo", AutoDepthDesignation.EncodeDepth(next < -50 ? (int?)null : next));
                    }
                    Refresh();
                });

            return row;
        }

        private static Row BuildIntStepRow(
            LocStrFormatted label,
            LocStrFormatted tooltip,
            Func<int> getValue,
            Action<int> setValue,
            Func<int, string> format,
            List<Action> refreshers,
            int step = 1,
            int shiftStep = 5,
            int ctrlStep = 10)
        {
            var display = new Display(L(format(getValue()))).MinDigits(4).AlignSelfStretch().MarginTopBottom(2.px());
            void Refresh() => display.SetValue(L(format(getValue())));
            refreshers.Add(Refresh);

            return BuildStepRow(
                label,
                tooltip,
                display,
                () =>
                {
                    setValue(getValue() + IntStepSize(step, shiftStep, ctrlStep));
                    Refresh();
                },
                () =>
                {
                    setValue(getValue() - IntStepSize(step, shiftStep, ctrlStep));
                    Refresh();
                });
        }

        private static int GetBottomFlatteningValue()
        {
            return AutoTerrainDesignationsMod.BottomFlatteningEnabled
                ? AutoTerrainDesignationsMod.BottomFlatteningStrength
                : 0;
        }

        private static void SetBottomFlatteningValue(int value)
        {
            int clamped = Math.Max(0, Math.Min(10, value));
            AutoTerrainDesignationsMod.SetBottomFlatteningEnabled(clamped > 0);
            if (clamped > 0)
                AutoTerrainDesignationsMod.SetBottomFlatteningStrength(clamped);
        }

        private static Row BuildFloatStepRow(
            LocStrFormatted label,
            LocStrFormatted tooltip,
            Func<float> getValue,
            Action<float> setValue,
            Func<float, string> format,
            List<Action> refreshers,
            float step = 0.05f,
            float shiftStep = 0.10f,
            float ctrlStep = 0.25f)
        {
            var display = new Display(L(format(getValue()))).MinDigits(5).AlignSelfStretch().MarginTopBottom(2.px());
            void Refresh() => display.SetValue(L(format(getValue())));
            refreshers.Add(Refresh);

            return BuildStepRow(
                label,
                tooltip,
                display,
                () =>
                {
                    setValue(getValue() + FloatStepSize(step, shiftStep, ctrlStep));
                    Refresh();
                },
                () =>
                {
                    setValue(getValue() - FloatStepSize(step, shiftStep, ctrlStep));
                    Refresh();
                });
        }

        private static Row BuildToggleRow(
            LocStrFormatted label,
            LocStrFormatted tooltip,
            Func<bool> getValue,
            Action<bool> setValue,
            List<Action> refreshers)
        {
            var toggle = new Toggle(standalone: true)
                .Label(label)
                .Value(getValue())
                .OnValueChanged(value => setValue(value))
                .Tooltip(tooltip);
            refreshers.Add(() => toggle.Value(getValue()));
            var row = new Row().MarginTop(1.pt()).AlignItemsCenter();
            row.Add(toggle);
            return row;
        }

        private static Row BuildStepRow(
            LocStrFormatted label,
            LocStrFormatted tooltip,
            Display display,
            Action onPlus,
            Action onMinus)
        {
            var plusBtn = new ButtonIcon(Button.General, "Assets/Unity/UserInterface/General/Plus128.png")
                .Compact().IconSize(14.px()).OnClick(onPlus, allowKeyPresses: true);
            var minusBtn = new ButtonIcon(Button.General, "Assets/Unity/UserInterface/General/Minus128.png")
                .Compact().IconSize(14.px()).OnClick(onMinus, allowKeyPresses: true);
            var row = new Row().MarginTop(1.pt()).AlignItemsCenter();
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

        private static int IntStepSize(int step, int shiftStep, int ctrlStep)
        {
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return ctrlStep;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return shiftStep;
            return step;
        }

        private static float FloatStepSize(float step = 0.05f, float shiftStep = 0.10f, float ctrlStep = 0.25f)
        {
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return ctrlStep;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return shiftStep;
            return step;
        }

        private static string FormatNoLimitZero(int value)
        {
            return value == 0 ? "∞" : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatDepth(int? value)
        {
            if (value == null)
                return "-∞";
            return value.Value > 0
                ? "+" + value.Value.ToString(CultureInfo.InvariantCulture)
                : value.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatOrePurityLevel(int value)
        {
            switch (value)
            {
                case 0: return "Off";
                case 1: return "Low";
                case 2: return "Med";
                case 3: return "High";
                case 4: return "Max";
                default: return value.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static string FormatSafetyPolicy(SafetyPolicy policy)
        {
            return policy == SafetyPolicy.Med
                ? "BAL"
                : policy.ToString().ToUpperInvariant();
        }

        private static string FormatClearance(int value)
        {
            return value == 0 ? "Off" : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatFloat(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string FormatRatio(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string LevelName(int level)
        {
            return level + " - " + FormatOrePurityLevel(level);
        }

        private static LocStrFormatted L(string text)
        {
            return new LocStrFormatted(text ?? string.Empty);
        }
    }
}
