// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
// Auto Terrain Designations - Mine Tower Inspector Patching
using System;
using System.Reflection;
using HarmonyLib;
using Mafi;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Unity.Ui.Library.Inspectors;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.Ui.Library;
using Row = Mafi.Unity.UiToolkit.Library.Row;
using UnityEngine;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        public static void ApplyInspectorPatches(Harmony harmony)
        {
            try
            {
                LogDebug("ApplyInspectorPatches() called");

                var assembly = typeof(Mafi.Unity.Entities.EntityMb).Assembly;
                var excavation = assembly.GetType("Mafi.Unity.Ui.Inspectors.ExcavatorInspector");
                if (excavation != null)
                    foreach (var ctor in excavation.GetConstructors())
                        harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(ExcavatorPanelPostfix)));

                var inspectorType = assembly.GetType("Mafi.Unity.Ui.Inspectors.MineTowerInspector");
                if (inspectorType == null)
                {
                    Log.Warning("[AutoDepth] MineTowerInspector type not found");
                    return;
                }

                LogDebug("Found MineTowerInspector type");

                var ctors = inspectorType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                LogDebug($"Found {ctors.Length} constructors");

                if (ctors.Length > 0)
                {
                    harmony.Patch(ctors[0],
                        postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(InspectorCtorPostfix)));
                    LogDebug("Patched first constructor");
                }

                // Patch OnActivated() on MineTowerInspector (DeclaredOnly — safe, does not affect
                // other inspector types). Rebind cached content on the next sync update.
                try
                {
                    var onActivatedMethod = inspectorType.GetMethod("OnActivated",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (onActivatedMethod != null)
                        harmony.Patch(onActivatedMethod,
                            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(InspectorActivatePostfix)));
                }
                catch (Exception ex2)
                {
                    Log.Warning($"[AutoDepth] EXCEPTION patching OnActivated: {ex2}");
                }

                try
                {
                    var onDeactivatedMethod = inspectorType.GetMethod("OnDeactivated",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (onDeactivatedMethod != null)
                        harmony.Patch(onDeactivatedMethod,
                            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(InspectorDeactivatePostfix)));
                }
                catch (Exception ex2)
                {
                    Log.Warning($"[AutoDepth] EXCEPTION patching OnDeactivated: {ex2}");
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"AutoDepth.ApplyInspectorPatches EXCEPTION: {ex}");
            }
        }

        public static void InspectorActivatePostfix(object __instance)
        {
            DesignationPanel.RefreshDisplays(__instance);
            OreCompositionPanel.ResetContent(__instance);
        }

        public static void InspectorDeactivatePostfix(object __instance)
        {
            DesignationPanel.CloseSettings(__instance);
            try
            {
                var inspectorType = __instance.GetType();
                PropertyInfo? entityProp = null;

                while (inspectorType != null && entityProp == null)
                {
                    entityProp = inspectorType.GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    inspectorType = inspectorType.BaseType;
                }

                if (entityProp?.GetValue(__instance) is IAreaManagingTower tower)
                    MarkTowerMiningPlanDirty(tower);
            }
            catch (Exception ex)
            {
                Debug.Log($"AutoDepth InspectorDeactivatePostfix EXCEPTION: {ex}");
            }
        }

        public static void ExcavatorPanelPostfix(object __instance)
        {
            try
            {
                if (__instance is not BaseInspector<Excavator> inspector)
                {
                    Log.Warning("[ATD] Excavator inspector body unavailable.");
                    return;
                }
                Excavator? Current() => inspector.Entity;
                inspector.MainBody.Show().Add(OreCompositionPanel.Build(
                    () => Current()?.MineTower.ValueOrNull, inspector, Current));
            }
            catch (Exception ex) { Log.Warning($"[ATD] Excavator panel: {ex}"); }
        }

        private static Column? FindDumpingControls(Column mainBody)
        {
            // Vanilla pairs the allowed products on the left with alerts on the right.
            // Match the controls so translated headings and other panels don't affect placement.
            foreach (var component in mainBody.AllChildren)
            {
                if (component is not PanelWithHeader panel) continue;
                foreach (var child in panel.Body.AllChildren)
                {
                    if (child is not Row row || row.ChildrenCount != 3 ||
                        row[0] is not MultipleProductsPickerUi products || row[1] is not VerticalDivider ||
                        row[2] is not MultipleProductsPickerUi) continue;

                    var column = new Column(1.pt()).AlignItemsStretch().FlexGrow(1f, Percent.Fifty);
                    products.RemoveFromHierarchy();
                    column.Add(products.FlexGrow(0f).FlexBasisAuto());
                    row.InsertAt(0, column);
                    return column;
                }
            }
            return null;
        }

        public static void InspectorCtorPostfix(object __instance)
        {
            try
            {
                // Guard against double-injection when constructors chain (e.g. :this(...) calls).
                if (DesignationPanel.HasBindings(__instance)) return;

                if (!s_settingsLoadAttempted)
                    LoadSettingsFromJson();

                LogDebug("InspectorCtorPostfix called");

                var inspectorType = __instance.GetType();
                var baseType = inspectorType;
                PropertyInfo? entityProp = null;

                while (baseType != null)
                {
                    if (entityProp == null)
                        entityProp = baseType.GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    baseType = baseType.BaseType;
                }

                if (entityProp == null)
                {
                    Log.Warning("[AutoDepth] Entity property not found on inspector");
                    return;
                }

                var inspector = __instance;
                Func<IAreaManagingTower?> getTower = () => entityProp.GetValue(inspector) as IAreaManagingTower;

                FieldInfo? mainBodyField = null;
                var searchType = inspectorType;
                while (searchType != null && mainBodyField == null)
                {
                    mainBodyField = searchType.GetField("MainBody", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    searchType = searchType.BaseType;
                }

                if (mainBodyField != null)
                {
                    var mainBody = mainBodyField.GetValue(__instance) as Column;
                    if (mainBody != null)
                    {
                        var atdPanel = DesignationPanel.Build(getTower, inspector, FindDumpingControls(mainBody));
                        mainBody.InsertAt(0, atdPanel);
                        OreCompositionPanel.Inject(mainBody, entityProp, inspector);
                        mainBody.Show();
                        LogDebug("ATD designation and ore composition panels inserted");
                    }
                    else
                    {
                        Log.Warning("[AutoDepth] MainBody field is not a Column");
                    }
                }
                else
                {
                    Log.Warning("[AutoDepth] MainBody field not found");
                }
            }
            catch (Exception ex) { Debug.Log($"AutoDepth InspectorCtorPostfix EXCEPTION: {ex}"); }
        }
    }
}
