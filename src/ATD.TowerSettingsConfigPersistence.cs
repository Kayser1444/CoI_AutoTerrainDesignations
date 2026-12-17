// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CoI.AutoHelpers.Persistence;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Products;
using Mafi.Core.Prototypes;
using Mafi.Serialization;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        internal const string TowerSettingsConfigKey = "atdTowerSettingsStateJson";

        private const int TowerSettingsConfigSchemaVersion = 1;
        private const string LegacyEmptyStatePlaceholder =
            "Keep me! I am required to persist the mod tower settings within the vanilla save file.";

        private static string? s_lastLoadedTowerSettingsJson;

        internal static string? GetLastLoadedTowerSettingsJson() => s_lastLoadedTowerSettingsJson;

        internal static void LoadTowerSettingsFromJsonStore(IModStateJsonStore store)
        {
            string json = store.LoadJson();
            if (string.IsNullOrWhiteSpace(json))
            {
                LogInfo($"Persistence: no tower settings found in {store.StorageKind}; using defaults.");
                return;
            }

            // Older configs used a human-readable sentinel as the initial value.
            // Treat it like an empty state so existing saves do not report a
            // parse warning on their first load after this format correction.
            if (string.Equals(json.Trim(), LegacyEmptyStatePlaceholder, StringComparison.Ordinal))
            {
                LogInfo($"Persistence: no tower settings found in {store.StorageKind}; using defaults.");
                return;
            }

            s_lastLoadedTowerSettingsJson = json;

            try
            {
                if (TryApplyTowerSettingsStateJson(json, out int loadedCount))
                {
                    LogInfo($"Persistence: loaded {loadedCount} tower setting record(s) from {store.StorageKind}.");
                }
            }
            catch (Exception ex)
            {
                s_log.Warning($"Persistence: failed to load tower settings from {store.StorageKind}: {ex.Message}");
            }
        }

        internal static void SaveTowerSettingsToJsonStore(IModStateJsonStore store)
        {
            string json = BuildTowerSettingsStateJsonForConfig(out int savedCount);
            ModStateJsonSaveResult result = store.SaveJson(json);
            if (!result.Succeeded)
            {
                s_log.Warning($"Persistence: failed to update {result.StorageKind} value '{result.StateKey}': {result.ErrorMessage}");
                return;
            }

            LogInfo($"Persistence: staged {savedCount} tower setting override record(s) in {store.StorageKind}.");
        }

        internal static string BuildTowerSettingsStateJsonForConfig()
        {
            return BuildTowerSettingsStateJsonForConfig(out int _);
        }

        private static string BuildTowerSettingsStateJsonForConfig(out int savedCount)
        {
            savedCount = 0;
            var sb = new StringBuilder();
            sb.Append("{\"schemaVersion\":");
            sb.Append(TowerSettingsConfigSchemaVersion.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"worldSettings\":{\"avoidOcean\":");
            AppendJsonBool(sb, AccessAvoidOcean);
            sb.Append(",\"useWorkerThread\":");
            AppendJsonBool(sb, UseWorkerThread);
            sb.Append(",\"experimentalHybridAccess\":");
            AppendJsonBool(sb, ExperimentalHybridAccess);
            sb.Append(",\"globalPathfinder\":");
            AppendJsonBool(sb, GlobalPathfinder);
            sb.Append(",\"reduceOversizedAreas\":");
            AppendJsonBool(sb, ReduceOversizedAreas);
            sb.Append(",\"filterOreSpikes\":");
            AppendJsonBool(sb, FilterOreSpikes);
            sb.Append(",\"avoidBuildings\":");
            AppendJsonBool(sb, AccessAvoidBuildings);
            sb.Append(",\"allowRampsOutsideTowerAreas\":");
            AppendJsonBool(sb, AllowRampsOutsideTowerAreas);
            sb.Append(",\"harvestDisruptedTrees\":");
            AppendJsonBool(sb, AccessHarvestDisruptedTrees);
            sb.Append(",\"allowDigToRemoveDebris\":");
            AppendJsonBool(sb, AccessAllowDigToRemoveDebris);
            sb.Append(",\"miningHazardOverlayEnabled\":");
            AppendJsonBool(sb, MiningHazardOverlayEnabled);
            sb.Append(",\"dumpingHazardOverlayEnabled\":");
            AppendJsonBool(sb, DumpingHazardOverlayEnabled);
            sb.Append(",\"hazardFenceEnabled\":");
            AppendJsonBool(sb, HazardFenceEnabled);
            sb.Append(",\"miningHazardFencePreviewEnabled\":");
            AppendJsonBool(sb, MiningHazardFencePreviewEnabled);
            sb.Append(",\"defaultMineEnabled\":");
            AppendJsonBool(sb, DefaultMineEnabled);
            sb.Append(",\"quickRemoveDebrisPolicy\":")
                .Append(((int)AccessQuickRemoveDebrisPolicy)
                    .ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"dumpingPriority\":")
                .Append(s_dumpingPriorityWorldDefault
                    .ToString(CultureInfo.InvariantCulture));
            sb.Append('}');
            AppendTowerDefaults(sb);
            sb.Append(",\"towerSettings\":[");

            bool first = true;

            // Collect the union of entityIds across all dicts.
            var allEntityIds = new System.Collections.Generic.HashSet<EntityId>();
            foreach (var pair in s_towerSettingsByEntityId)
                allEntityIds.Add(pair.Key);
            foreach (var pair in s_selectedOrePerTower)
                allEntityIds.Add(pair.Key);
            foreach (var pair in s_excavatorPriorityByTowerEntityId)
                allEntityIds.Add(pair.Key);
            foreach (var pair in s_terrainPanelCollapsedByEntityId)
                allEntityIds.Add(pair.Key);
            foreach (var pair in s_orePanelCollapsedByEntityId)
                allEntityIds.Add(pair.Key);
            foreach (var pair in s_farmingPanelCollapsedByEntityId)
                allEntityIds.Add(pair.Key);
            foreach (var pair in s_generatedDesignationOriginsByTowerEntityId)
                if (pair.Value.Count > 0) allEntityIds.Add(pair.Key);
            foreach (var pair in s_generatedHarvestTreePositionsByTowerEntityId)
                if (pair.Value.Count > 0) allEntityIds.Add(pair.Key);

            foreach (EntityId entityId in allEntityIds)
            {
                if (!entityId.IsValid)
                {
                    continue;
                }

                bool hasSettings = s_towerSettingsByEntityId.TryGetValue(entityId, out ATDTowerSettings settings);
                bool hasOre = s_selectedOrePerTower.TryGetValue(entityId, out ProductProto? ore);
                bool hasPriority = s_excavatorPriorityByTowerEntityId.TryGetValue(entityId, out LooseProductProto priority);
                bool hasTerrainCollapsed = s_terrainPanelCollapsedByEntityId.TryGetValue(entityId, out bool terrainCollapsed);
                bool hasOreCollapsed = s_orePanelCollapsedByEntityId.TryGetValue(entityId, out bool oreCollapsed);
                bool hasFarmingCollapsed = s_farmingPanelCollapsedByEntityId.TryGetValue(entityId, out bool farmingCollapsed);
                bool hasGeneratedOrigins = s_generatedDesignationOriginsByTowerEntityId.TryGetValue(entityId, out System.Collections.Generic.HashSet<Tile2i> generatedOrigins)
                    && generatedOrigins.Count > 0;
                bool hasGeneratedHarvestTrees = s_generatedHarvestTreePositionsByTowerEntityId.TryGetValue(entityId, out System.Collections.Generic.HashSet<Tile2i> generatedHarvestTrees)
                    && generatedHarvestTrees.Count > 0;

                // Skip towers with no non-default state to persist.
                if ((!hasSettings || settings.MatchesWorldDefaults()) && !hasOre && (!hasPriority || priority == null) && !hasTerrainCollapsed && !hasOreCollapsed && !hasFarmingCollapsed && !hasGeneratedOrigins && !hasGeneratedHarvestTrees)
                {
                    continue;
                }

                if (!first)
                {
                    sb.Append(',');
                }

                first = false;
                savedCount++;
                sb.Append("{\"entityId\":");
                sb.Append(entityId.Value.ToString(CultureInfo.InvariantCulture));

                if (hasSettings)
                {
                    var overlays = settings.Overlays;
                    if (overlays.Collapse is bool collapse) AppendJsonBool(sb.Append(",\"showCollapse\":"), collapse);
                    if (overlays.Spread is bool spread) AppendJsonBool(sb.Append(",\"showSpread\":"), spread);
                    if (overlays.Fence is bool fence) AppendJsonBool(sb.Append(",\"showFence\":"), fence);
                    AppendIntOverride(sb, "maxHeightDiff", settings.MaxHeightDiff, AutoTerrainDesignationsMod.MaxHeightDiff);
                    AppendIntOverride(sb, "vehicleClearance", (int)settings.VehicleClearance, (int)AutoTerrainDesignationsMod.VehicleClearance);
                    AppendIntOverride(sb, "maxLayersToExcavate", settings.MaxLayersToExcavate, AutoTerrainDesignationsMod.MaxLayersToExcavate);
                    AppendNullableIntOverride(sb, "maxDepthToDigTo", settings.MaxDepthToDigTo, AutoTerrainDesignationsMod.MaxDepthToDigTo);
                    AppendIntOverride(sb, "orePurityLevel", settings.OrePurityLevel, AutoTerrainDesignationsMod.OrePurityLevel);
                    if (settings.HasExplicitExcavatorIdlePolicy || settings.ExcavatorIdlePolicy != AutoTerrainDesignationsMod.ExcavatorIdlePolicy)
                        sb.Append(",\"excavatorIdlePolicy\":").Append((int)settings.ExcavatorIdlePolicy);
                    if (settings.HasExplicitTruckIdlePolicy || settings.TruckIdlePolicy != AutoTerrainDesignationsMod.TruckIdlePolicy)
                        sb.Append(",\"truckIdlePolicy\":").Append((int)settings.TruckIdlePolicy);
                    if (settings.HasExplicitDumpingPriority
                        || settings.DumpingPriority != s_dumpingPriorityWorldDefault)
                    {
                        sb.Append(",\"dumpingPriority\":")
                            .Append(settings.DumpingPriority
                                .ToString(CultureInfo.InvariantCulture));
                    }
                }

                if (hasOre)
                {
                    sb.Append(",\"oreFilter\":\"");
                    sb.Append(ore?.Id.Value);
                    sb.Append('"');
                }

                if (hasPriority && priority != null)
                {
                    sb.Append(",\"miningPriority\":\"");
                    sb.Append(priority.Id.Value);
                    sb.Append('"');
                }

                if (hasTerrainCollapsed)
                {
                    sb.Append(",\"terrainPanelCollapsed\":");
                    AppendJsonBool(sb, terrainCollapsed);
                }

                if (hasOreCollapsed)
                {
                    sb.Append(",\"orePanelCollapsed\":");
                    AppendJsonBool(sb, oreCollapsed);
                }

                if (hasFarmingCollapsed)
                {
                    sb.Append(",\"farmingPanelCollapsed\":");
                    AppendJsonBool(sb, farmingCollapsed);
                }

                if (hasGeneratedOrigins)
                    AppendTileOrigins(sb, "generatedDesignationOrigins", generatedOrigins);
                if (hasGeneratedHarvestTrees)
                    AppendTileOrigins(sb, "generatedHarvestTreePositions", generatedHarvestTrees);

                sb.Append('}');
            }

            sb.Append(']');
            AppendPendingFarmPlacementBatchesJson(sb);
            s_propRemovalManager?.AppendPendingRequestsJson(sb);
            AppendDefaultMineState(sb);
            sb.Append('}');
            return sb.ToString();
        }

        private static bool TryApplyTowerSettingsStateJson(string json, out int loadedCount)
        {
            loadedCount = 0;
            object parsed = new JsonParser().Parse(new StringReader(json));
            if (!(parsed is Dict<string, object> root))
            {
                string snippet = json.Length <= 120 ? json : json.Substring(0, 120) + "...";
                s_log.Warning($"Persistence: tower settings JSON did not parse as an object; skipping. Content: {snippet}");
                return false;
            }

            if (!TryGetInt(root, "schemaVersion", out int schemaVersion)
                || schemaVersion != TowerSettingsConfigSchemaVersion)
            {
                s_log.Warning($"Persistence: unsupported tower settings schema version '{schemaVersion}'.");
                return false;
            }

            if (root.TryGetValue("towerDefaults", out object baseline) && baseline is Dict<string, object> defaults)
                RestoreTowerDefaults(defaults);

            if (root.TryGetValue("worldSettings", out object rawWorldSettings)
                && rawWorldSettings is Dict<string, object> worldSettings)
            {
                if (TryGetBool(worldSettings, "avoidOcean", out bool avoidOcean))
                    SetAccessAvoidOcean(avoidOcean);
                if (TryGetBool(worldSettings, "useWorkerThread", out bool useWorkerThread))
                    SetUseWorkerThread(useWorkerThread);
                if (TryGetBool(worldSettings, "experimentalHybridAccess", out bool hybridAccess))
                    SetExperimentalHybridAccess(hybridAccess);
                if (TryGetBool(worldSettings, "globalPathfinder", out bool globalPathfinder))
                    SetGlobalPathfinder(globalPathfinder);
                if (TryGetBool(worldSettings, "reduceOversizedAreas", out bool reduceOversizedAreas))
                    SetReduceOversizedAreas(reduceOversizedAreas);
                if (TryGetBool(worldSettings, "filterOreSpikes", out bool filterOreSpikes))
                    SetFilterOreSpikes(filterOreSpikes);
                if (TryGetBool(worldSettings, "avoidBuildings", out bool avoidBuildings))
                    SetAccessAvoidBuildings(avoidBuildings);
                if (TryGetBool(worldSettings, "allowRampsOutsideTowerAreas", out bool allowOutside))
                    SetAllowRampsOutsideTowerAreas(allowOutside);
                if (TryGetBool(worldSettings, "harvestDisruptedTrees", out bool harvestDisruptedTrees))
                    SetAccessHarvestDisruptedTrees(harvestDisruptedTrees);
                if (TryGetBool(worldSettings, "allowDigToRemoveDebris", out bool allowDigToRemoveDebris))
                    SetAccessAllowDigToRemoveDebris(allowDigToRemoveDebris);
                if (TryGetBool(worldSettings, "miningHazardOverlayEnabled", out bool miningHazardOverlayEnabled))
                    SetMiningHazardOverlayEnabled(miningHazardOverlayEnabled);
                if (TryGetBool(worldSettings, "dumpingHazardOverlayEnabled", out bool fill))
                    SetDumpingHazardOverlayEnabled(fill);
                if (TryGetBool(worldSettings, "hazardFenceEnabled", out bool fence))
                    SetHazardFenceEnabled(fence);
                if (TryGetBool(worldSettings, "miningHazardFencePreviewEnabled", out bool miningHazardFencePreviewEnabled))
                    SetMiningHazardFencePreviewEnabled(miningHazardFencePreviewEnabled);
                if (TryGetInt(worldSettings, "quickRemoveDebrisPolicy", out int quickRemovePolicy))
                    SetAccessQuickRemoveDebrisPolicy(
                        (QuickRemoveDebrisPolicy)Math.Max(
                            (int)QuickRemoveDebrisPolicy.Always,
                            Math.Min((int)QuickRemoveDebrisPolicy.Never,
                                quickRemovePolicy)));
                if (TryGetInt(worldSettings, "dumpingPriority", out int dumpingPriority))
                    SetDumpingPriorityWorldDefault(dumpingPriority);
            }

            if (root.TryGetValue("pendingPropRemovals", out object rawPropRemovals)
                && rawPropRemovals is object[] propRemovalEntries)
                s_propRemovalManager?.RestorePendingRequestsFromJsonEntries(propRemovalEntries);
            else
                s_propRemovalManager?.RestorePendingRequestsFromJsonEntries(Array.Empty<object>());

            if (!root.TryGetValue("towerSettings", out object rawEntries)
                || !(rawEntries is object[] entries))
            {
                string snippet = json.Length <= 120 ? json : json.Substring(0, 120) + "...";
                s_log.Warning($"Persistence: tower settings JSON is missing or has an unexpected 'towerSettings' value; skipping. Content: {snippet}");
                return false;
            }

            if (root.TryGetValue("pendingFarmPlacementBatches", out object rawPendingBatches))
            {
                if (rawPendingBatches is object[] pendingBatchEntries)
                    RestorePendingFarmPlacementBatchesFromJsonEntries(pendingBatchEntries);
                else
                    s_log.Warning("Persistence: pendingFarmPlacementBatches exists but is not an array; skipped.");
            }
            else
            {
                RestorePendingFarmPlacementBatchesFromJsonEntries(Array.Empty<object>());
            }

            s_towerSettingsByEntityId.Clear();
            s_selectedOrePerTower.Clear();
            s_excavatorPriorityByTowerEntityId.Clear();
            s_terrainPanelCollapsedByEntityId.Clear();
            s_orePanelCollapsedByEntityId.Clear();
            s_farmingPanelCollapsedByEntityId.Clear();
            s_generatedDesignationOriginsByTowerEntityId.Clear();
            s_generatedAccesswayOriginsByTowerEntityId.Clear();
            s_generatedHarvestTreePositionsByTowerEntityId.Clear();

            foreach (object rawEntry in entries)
            {
                if (!(rawEntry is Dict<string, object> entry)
                    || !TryGetInt(entry, "entityId", out int entityIdValue)
                    || entityIdValue <= 0)
                {
                    s_log.Warning($"Persistence: skipping unreadable tower settings entry: {rawEntry}");
                    continue;
                }

                var entityId = new EntityId(entityIdValue);

                var settings = ATDTowerSettings.FromWorldDefaults();
                if (TryGetBool(entry, "showCollapse", out bool showCollapse)) settings.Overlays.Collapse = showCollapse;
                if (TryGetBool(entry, "showSpread", out bool showSpread)) settings.Overlays.Spread = showSpread;
                if (TryGetBool(entry, "showFence", out bool showFence)) settings.Overlays.Fence = showFence;
                if (TryGetInt(entry, "maxHeightDiff", out int maxHeightDiff))
                    settings.SetMaxHeightDiff(maxHeightDiff);
                if (TryGetInt(entry, "vehicleClearance", out int vehicleClearance))
                    settings.SetVehicleClearance((AccessVehicleClearanceMode)vehicleClearance);
                else if (TryGetInt(entry, "rampWidth", out int rampWidth))
                    settings.SetRampWidth(rampWidth);
                if (TryGetInt(entry, "maxLayersToExcavate", out int maxLayersToExcavate))
                    settings.SetMaxLayersToExcavate(maxLayersToExcavate);
                if (TryGetNullableInt(entry, "maxDepthToDigTo", out int? maxDepthToDigTo))
                    settings.SetMaxDepthToDigTo(maxDepthToDigTo);
                if (TryGetInt(entry, "orePurityLevel", out int orePurityLevel))
                    settings.SetOrePurityLevel(orePurityLevel);
                if (TryGetBool(entry, "autoReleaseVehiclesWhenIdle", out bool autoRelease))
                    settings.SetAutoReleaseWhenIdle(autoRelease);
                if (TryGetInt(entry, "excavatorIdlePolicy", out int excavatorIdlePolicy))
                    settings.SetExcavatorIdlePolicy((ExcavatorIdleBehavior)excavatorIdlePolicy);
                else if (TryGetBool(entry, "autoReleaseExcavatorsWhenIdle", out bool autoReleaseExcavators))
                    settings.SetAutoReleaseExcavatorsWhenIdle(autoReleaseExcavators);
                if (TryGetInt(entry, "truckIdlePolicy", out int truckIdlePolicy))
                    settings.SetTruckIdlePolicy((TruckIdleBehavior)truckIdlePolicy);
                else if (TryGetBool(entry, "autoReleaseTrucksWhenIdle", out bool autoReleaseTrucks))
                    settings.SetAutoReleaseTrucksWhenIdle(autoReleaseTrucks);

                if (TryGetInt(entry, "dumpingPriority", out int dumpingPriority))
                    settings.SetDumpingPriority(dumpingPriority);

                s_towerSettingsByEntityId[entityId] = settings;

                if (entry.TryGetValue("oreFilter", out object rawOre) && rawOre is string oreIdStr)
                {
                    // Legacy AUTO omitted this field. An empty value is the new explicit None selection.
                    if (oreIdStr.Length == 0)
                    {
                        s_selectedOrePerTower[entityId] = null;
                    }
                    else if (s_protosDb != null && s_protosDb.TryGetProto(new Proto.ID(oreIdStr), out ProductProto oreProto))
                    {
                        s_selectedOrePerTower[entityId] = oreProto;
                    }
                    else
                    {
                        s_log.Warning($"Persistence: ore proto '{oreIdStr}' not found for entity {entityIdValue}; ore filter skipped.");
                    }
                }

                if (entry.TryGetValue("miningPriority", out object rawPriority) && rawPriority is string priorityIdStr && !string.IsNullOrEmpty(priorityIdStr))
                {
                    if (s_protosDb != null && s_protosDb.TryGetProto(new Proto.ID(priorityIdStr), out LooseProductProto priorityProto))
                    {
                        s_excavatorPriorityByTowerEntityId[entityId] = priorityProto;
                    }
                    else
                    {
                        s_log.Warning($"Persistence: mining priority proto '{priorityIdStr}' not found for entity {entityIdValue}; mining priority skipped.");
                    }
                }

                // Legacy saves restored their ordinary leveling and dump rules before serialization.
                // Ignore the old automation flag so those level designations stay ordinary.
                if (TryGetBool(entry, "terrainPanelCollapsed", out bool terrainPanelCollapsed))
                    s_terrainPanelCollapsedByEntityId[entityId] = terrainPanelCollapsed;
                if (TryGetBool(entry, "orePanelCollapsed", out bool orePanelCollapsed))
                    s_orePanelCollapsedByEntityId[entityId] = orePanelCollapsed;
                if (TryGetBool(entry, "farmingPanelCollapsed", out bool farmingPanelCollapsed))
                    s_farmingPanelCollapsedByEntityId[entityId] = farmingPanelCollapsed;
                RestoreTileOrigins(entry, "generatedDesignationOrigins", entityId);
                RestoreTileOrigins(entry, "generatedHarvestTreePositions", entityId,
                    s_generatedHarvestTreePositionsByTowerEntityId);

                loadedCount++;
            }

            RefreshTowerVisuals();
            // Pair restoration needs the loaded tower release policies first.
            LoadDefaultMineState(root);
            return true;
        }

        private static void AppendTileOrigins(
            StringBuilder sb,
            string name,
            System.Collections.Generic.IEnumerable<Tile2i> origins)
        {
            sb.Append(",\"");
            sb.Append(name);
            sb.Append("\":[");
            bool first = true;
            foreach (Tile2i origin in origins.OrderBy(tile => tile.Y).ThenBy(tile => tile.X))
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"x\":");
                sb.Append(origin.X.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"y\":");
                sb.Append(origin.Y.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void RestoreTileOrigins(Dict<string, object> entry, string name, EntityId entityId)
            => RestoreTileOrigins(entry, name, entityId,
                s_generatedDesignationOriginsByTowerEntityId);

        private static void RestoreTileOrigins(
            Dict<string, object> entry,
            string name,
            EntityId entityId,
            System.Collections.Generic.Dictionary<EntityId, System.Collections.Generic.HashSet<Tile2i>> target)
        {
            if (!entry.TryGetValue(name, out object rawOrigins) || !(rawOrigins is object[] origins))
                return;

            var restored = new System.Collections.Generic.HashSet<Tile2i>();
            foreach (object rawOrigin in origins)
            {
                if (rawOrigin is Dict<string, object> origin
                    && TryGetInt(origin, "x", out int x)
                    && TryGetInt(origin, "y", out int y))
                    restored.Add(new Tile2i(x, y));
            }

            if (restored.Count > 0)
                target[entityId] = restored;
        }

        // Older v1 records omit fields equal to the global preference at save time.
        // Persist that baseline so a different player profile cannot reinterpret them.
        private static void AppendTowerDefaults(StringBuilder sb)
        {
            var defaults = ATDTowerSettings.FromWorldDefaults();
            sb.Append(",\"towerDefaults\":{\"maxHeightDiff\":").Append(defaults.MaxHeightDiff)
                .Append(",\"vehicleClearance\":").Append((int)defaults.VehicleClearance)
                .Append(",\"maxLayersToExcavate\":").Append(defaults.MaxLayersToExcavate)
                .Append(",\"maxDepthToDigTo\":").Append(defaults.MaxDepthToDigTo?.ToString(CultureInfo.InvariantCulture) ?? "null")
                .Append(",\"orePurityLevel\":").Append(defaults.OrePurityLevel)
                .Append(",\"excavatorIdlePolicy\":").Append((int)defaults.ExcavatorIdlePolicy)
                .Append(",\"truckIdlePolicy\":").Append((int)defaults.TruckIdlePolicy).Append('}');
        }

        private static void RestoreTowerDefaults(Dict<string, object> defaults)
        {
            if (TryGetInt(defaults, "maxHeightDiff", out int slope)) AutoTerrainDesignationsMod.SetMaxHeightDiff(slope);
            if (TryGetInt(defaults, "vehicleClearance", out int clearance)) AutoTerrainDesignationsMod.SetVehicleClearance((AccessVehicleClearanceMode)clearance);
            if (TryGetInt(defaults, "maxLayersToExcavate", out int layers)) AutoTerrainDesignationsMod.SetMaxLayersToExcavate(layers);
            if (TryGetNullableInt(defaults, "maxDepthToDigTo", out int? depth)) AutoTerrainDesignationsMod.SetMaxDepthToDigTo(depth);
            if (TryGetInt(defaults, "orePurityLevel", out int ore)) AutoTerrainDesignationsMod.SetOrePurityLevel(ore);
            if (TryGetInt(defaults, "excavatorIdlePolicy", out int excavators)) AutoTerrainDesignationsMod.SetExcavatorIdlePolicy((ExcavatorIdleBehavior)excavators);
            if (TryGetInt(defaults, "truckIdlePolicy", out int trucks)) AutoTerrainDesignationsMod.SetTruckIdlePolicy((TruckIdleBehavior)trucks);
        }

        private static void AppendIntOverride(StringBuilder sb, string name, int value, int defaultValue)
        {
            if (value == defaultValue)
            {
                return;
            }

            sb.Append(",\"");
            sb.Append(name);
            sb.Append("\":");
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendNullableIntOverride(StringBuilder sb, string name, int? value, int? defaultValue)
        {
            if (value == defaultValue)
            {
                return;
            }

            sb.Append(",\"");
            sb.Append(name);
            sb.Append("\":");
            if (value.HasValue)
                sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
            else
                sb.Append("null");
        }

        private static void AppendJsonBool(StringBuilder sb, bool value)
        {
            sb.Append(value ? "true" : "false");
        }

        private static bool TryGetBool(Dict<string, object> dict, string key, out bool value)
        {
            value = false;
            if (dict.TryGetValue(key, out object rawValue) && rawValue is bool boolValue)
            {
                value = boolValue;
                return true;
            }

            return false;
        }

        private static bool TryGetInt(Dict<string, object> dict, string key, out int value)
        {
            value = 0;
            if (dict.TryGetValue(key, out object rawValue))
            {
                if (rawValue is int intValue)
                {
                    value = intValue;
                    return true;
                }

                if (rawValue is double doubleValue)
                {
                    value = (int)doubleValue;
                    return Math.Abs(value - doubleValue) < 0.0001d;
                }
            }

            return false;
        }

        private static bool TryGetString(Dict<string, object> dict, string key, out string value)
        {
            value = string.Empty;
            if (dict.TryGetValue(key, out object rawValue) && rawValue is string stringValue)
            {
                value = stringValue;
                return true;
            }

            return false;
        }

        private static bool TryGetNullableInt(Dict<string, object> dict, string key, out int? value)
        {
            value = null;
            if (!dict.TryGetValue(key, out object rawValue))
            {
                return false;
            }

            if (rawValue == null)
            {
                // Explicit JSON null — means "no depth limit" (null was deliberately saved).
                value = null;
                return true;
            }

            if (rawValue is int intValue)
            {
                value = intValue;
                return true;
            }

            if (rawValue is double doubleValue)
            {
                int candidate = (int)doubleValue;
                if (Math.Abs(candidate - doubleValue) < 0.0001d)
                {
                    value = candidate;
                    return true;
                }
            }

            return false;
        }
    }
}
