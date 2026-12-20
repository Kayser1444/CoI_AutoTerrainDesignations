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
using System.Linq;
using CoI.AutoHelpers.Preferences;
using CoI.AutoHelpers.Persistence;
using Mod = AutoTerrainDesignations.AutoTerrainDesignationsMod;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed class SorterFixtureStore : IModStateJsonStore
    {
        public string StorageKind => "fixture";
        public string StateKey => OreSorterExportConfigKey;
        internal string Json = "";
        public string LoadJson(string defaultJson = "") => Json;
        public ModStateJsonSaveResult SaveJson(string json)
        {
            Json = json;
            return ModStateJsonSaveResult.Success(StorageKind, StateKey);
        }
    }

    // Called only by the standalone exact-DLL fixture runner. No Unity preference access.
    internal static bool ValidateSettingsMigrationFixtures(out string failure)
    {
        failure = "";
        if (IsInitialized) throw new InvalidOperationException("Run the migration fixtures offline.");
        var memory = new Dictionary<string, string>();
        PreferenceStore ForDevice(Dictionary<string, string> device) =>
            new PreferenceStore("Fixture", k => device.TryGetValue(k, out string v) ? v : null,
                (k, v) => { if (v == null) device.Remove(k); else device[k] = v; }, () => { });
        var store = ForDevice(memory);
        void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }
        void Start(string legacy)
        {
            ResetSettingsToDefaults();
            s_fields = DefinePreferences();
            s_preferences = store;
            var values = new Dictionary<string, object>();
            if (legacy.Length > 0) Check(ReadLegacy(legacy, values), "Valid settings rejected");
            ApplyPreferences(store, values);
        }
        try
        {
            Start("{\"settingsVersion\":\"0.10.5\",\"settingsDefaultsRevision\":5,\"accessSnapshotMemoryCeilingMiB\":512," +
                  "\"miningHazardOverlayEnabled\":false,\"experimentalHybridAccess\":false,\"truckIdlePolicy\":1}");
            Check(Mod.AccessSnapshotMemoryCeilingMiB == 1024 && MiningHazardOverlayEnabled &&
                ExperimentalHybridAccess && Mod.TruckIdlePolicy == TruckIdleBehavior.HelpDumping, "Legacy defaults");
            memory.Clear();
            var cloud = new Dictionary<string, string>();
            store.ConnectCloud(new Dictionary<string, string>(), (key, entry) => cloud[key] = entry!, s_localOnlyPreferences);
            Start("{\"settingsVersion\":\"0.13.1\",\"settingsDefaultsRevision\":7,\"accessSnapshotMemoryCeilingMiB\":2048," +
                  "\"batchSize\":40," +
                  "\"farmingPanelCollapsed\":false,\"terrainDesignationsPanelCollapsed\":true,\"oreCompositionPanelCollapsed\":true," +
                  "\"accessMaxVisitedNodes\":2000000,\"accessSearchTimeoutSeconds\":600,\"reduceOversizedAreas\":false," +
                  "\"diagnosticLevel\":\"Trace\",\"miningHazardOverlayEnabled\":false,\"dumpingHazardOverlayEnabled\":true," +
                  "\"hazardFenceEnabled\":false,\"dumpingPriority\":4,\"vehicleClearance\":4,\"rampWidth\":2," +
                  "\"maxDepthToDigTo\":-15,\"includeLandslides\":false,\"purityLevels\":{\"minOreHeightByLevel\":[0,0.3,1,2,3]," +
                  "\"minBottomOreDensityByLevel\":[0,0.05,0.2,0.5,0.75],\"minOrePurityRatioByLevel\":[0,0.1,0.2,0.5,0.75]," +
                  "\"minComponentSizeByLevel\":[0,3,7,10,12]}}");
            Check(s_fields.Count == 78 && Fields(PreferenceGroup.World).Count() == 23, "Registry coverage");
            var chevrons = Field("showSlopeChevrons");
            Check(chevrons.Group == PreferenceGroup.Player && SlopeChevrons.Enabled, "Uphill arrows default");
            SavePreference(chevrons, false);
            Check(!s_fields.ContainsKey("farmingPanelCollapsed") && Mod.TerrainDesignationsPanelCollapsed &&
                Mod.OreCompositionPanelCollapsed, "Panel preference migration");
            Check(Mod.AccessSnapshotMemoryCeilingMiB == 2048 && Mod.AccessMaxVisitedNodes == 2000000 &&
                Mod.AccessSearchTimeoutSeconds == 600 && !ReduceOversizedAreas && AtdDiagnostics.ConfiguredLevel == "Trace",
                "Custom limits or diagnostics");
            Check(!MiningHazardOverlayEnabled && DumpingHazardOverlayEnabled && !HazardFenceEnabled,
                "Independent terrain overlays");
            Check(GetMinOreHeightForLevel(1) == 0.3f && GetMinComponentSizeForLevel(4) == 12, "Quality tables");
            Check(DumpingPriorityWorldDefault == 4 && Mod.VehicleClearance == AccessVehicleClearanceMode.T3 &&
                Mod.MaxDepthToDigTo == -15, "Initial world baseline");
            Check(BatchSize == 40 && s_localOnlyPreferences.All(k => !Field(k).World && !cloud.ContainsKey("Fixture.Player." + k))
                && cloud.ContainsKey("Fixture.Player.minOreHeightByLevel.1") && cloud.ContainsKey("Fixture.NewWorld.dumpingPriority")
                && !cloud.ContainsKey("Fixture.Player.farmingPanelCollapsed"), "Cloud import scope");
            Check(Field("dumpingPriority").CanReset(defaults: true) && !Field("dumpingPriority").CanReset(defaults: false),
                "World matching custom defaults should have reset disabled");
            Mod.SetAccessSearchTimeoutSeconds(45);
            Check(SaveLandslidePreference(true), "Landslide reset");
            SavePreference(Field("maxDepthToDigTo"), EncodeDepth(null));
            SavePreference(Field("vehicleClearance"), (int)AccessVehicleClearanceMode.Off);
            Check(Mod.MaxDepthToDigTo == -15 && Mod.VehicleClearance == AccessVehicleClearanceMode.T3, "New-world edits leaked");
            SavePreference(Field("dumpingPriority"), 3);
            SetDumpingPriorityWorldDefault(6);
            Check(Field("dumpingPriority").CanReset(defaults: false), "World override should enable reset");
            var tower = ATDTowerSettings.FromWorldDefaults();
            tower.SetVehicleClearance(AccessVehicleClearanceMode.Auto);
            tower.SetMaxDepthToDigTo(null);
            tower.SetDumpingPriority(8);
            var id = new Mafi.Core.EntityId(42);
            s_towerSettingsByEntityId[id] = tower;
            string saved = BuildTowerSettingsStateJsonForConfig();
            Start("");
            Check(!SlopeChevrons.Enabled && !saved.Contains("showSlopeChevrons"), "Uphill arrows player scope");
            Check(Mod.AccessSearchTimeoutSeconds == 600 && Mod.IncludeLandslides && Mod.MaxDepthToDigTo == null &&
                Mod.VehicleClearance == AccessVehicleClearanceMode.Off, "Reset or isolated edits");
            Check(TryApplyTowerSettingsStateJson(saved, out _) && Mod.MaxDepthToDigTo == -15 &&
                Mod.VehicleClearance == AccessVehicleClearanceMode.T3, "World defaults not restored");
            Check(DumpingPriorityWorldDefault == 6 && (int)Field("dumpingPriority").Preferred == 3,
                "Loading a world changed the new-world dumping default");
            var restored = s_towerSettingsByEntityId[id];
            Check(restored.VehicleClearance == AccessVehicleClearanceMode.Auto && restored.MaxDepthToDigTo == null &&
                restored.DumpingPriority == 8 && restored.HasExplicitDumpingPriority, "Explicit tower overrides");
            Check(TryApplyTowerSettingsStateJson("{\"schemaVersion\":1,\"towerSettings\":[{\"entityId\":42," +
                "\"terrainPanelCollapsed\":true,\"orePanelCollapsed\":false,\"farmingPanelCollapsed\":true}]}", out _) &&
                s_terrainPanelCollapsedByEntityId[id] && !s_orePanelCollapsedByEntityId[id] &&
                !BuildTowerSettingsStateJsonForConfig().Contains("farmingPanelCollapsed"), "Panel state round trip");
            Start("");
            Check(TryApplyTowerSettingsStateJson("{\"schemaVersion\":1,\"towerSettings\":[]}", out _) &&
                s_towerSettingsByEntityId.Count == 0 && Mod.VehicleClearance == AccessVehicleClearanceMode.Off,
                "Legacy world did not inherit once");
            Check(DumpingPriorityWorldDefault == 3, "Missing saved priority did not use new-world preference");
            var otherTower = ATDTowerSettings.FromWorldDefaults();
            otherTower.SetDumpingPriority(12);
            s_towerSettingsByEntityId[id] = otherTower;
            string otherWorld = BuildTowerSettingsStateJsonForConfig();
            SavePreference(Field("vehicleClearance"), (int)AccessVehicleClearanceMode.T1);
            Start("");
            Check(TryApplyTowerSettingsStateJson(saved, out _) && s_towerSettingsByEntityId[id].DumpingPriority == 8 &&
                DumpingPriorityWorldDefault == 6 && Mod.VehicleClearance == AccessVehicleClearanceMode.T3, "First world leaked");
            Start("");
            Check(TryApplyTowerSettingsStateJson(otherWorld, out _) && s_towerSettingsByEntityId[id].DumpingPriority == 12 &&
                DumpingPriorityWorldDefault == 3 && Mod.VehicleClearance == AccessVehicleClearanceMode.Off,
                "Overlapping tower ID or old baseline leaked between worlds");
            // The same plant ID can have unrelated routes, trucks and priorities in two saves.
            var sorterStore = new SorterFixtureStore();
            var beforeSorters = memory.ToArray();
            foreach (int priority in new[] { 4, 9, 4 })
            {
                string json = "{\"schemaVersion\":1,\"sorters\":[{\"entityId\":43,\"exportPriority\":" + priority +
                    ",\"enforceAssignedTrucks\":true,\"assignedTrucks\":[" + (100 + priority) +
                    "],\"routes\":[{\"destinationId\":" + (200 + priority) + ",\"productId\":\"IronOre\"}]}]}";
                sorterStore.Json = json;
                LoadOreSorterExportsFromJsonStore(sorterStore);
                ResetPlayerSettingsInMemory();
                sorterStore.Json = "";
                SaveOreSorterExportsToJsonStore(sorterStore);
                Check(sorterStore.Json == json && beforeSorters.SequenceEqual(memory), "Sorter state crossed scopes");
            }
            foreach (string field in new[] { "\"unknown\":1", "\"orePurityLevel\":7", "\"purityLevels\":{}", "\"maxDepthToDigTo\":true",
                "\"farmingPanelCollapsed\":{}" })
                Check(!ReadLegacy("{\"settingsVersion\":\"0.13.1\",\"settingsDefaultsRevision\":7,\"batchSize\":40," + field + "}",
                    new Dictionary<string, object>()), "Unsafe cleanup: " + field);

            // Reopen the synced preferences on a clean device, then load the first device's save.
            store = ForDevice(new Dictionary<string, string>());
            store.ConnectCloud(PreferenceFile.Decode(PreferenceFile.Encode(cloud)),
                (_, _) => throw new InvalidOperationException("Unexpected upload on a clean device"), s_localOnlyPreferences);
            Start("");
            Check(CloudEnabled && !SlopeChevrons.Enabled && Mod.IncludeLandslides && GetMinOreHeightForLevel(1) == 0.3f &&
                Mod.TerrainDesignationsPanelCollapsed && DumpingPriorityWorldDefault == 3 &&
                s_localOnlyPreferences.All(k => !Field(k).CanReset(defaults: false)), "Second device preferences");
            Check(TryApplyTowerSettingsStateJson(saved, out _) && DumpingPriorityWorldDefault == 6 &&
                (int)Field("dumpingPriority").Preferred == 3 && s_towerSettingsByEntityId[id].DumpingPriority == 8,
                "Synced defaults changed saved world or tower");
            Check(Field("terrainDesignationsPanelCollapsed").CanReset(defaults: false), "Player override should enable reset");
            ResetPlayerSettingsInMemory();
            Check(SlopeChevrons.Enabled, "Uphill arrows reset");
            Check(s_fields.Values.Where(f => !f.World).All(f => !f.CanReset(defaults: false)), "Player reset still enabled");
            return true;
        }
        catch (Exception ex) { failure = ex.ToString(); return false; }
        finally
        {
            ResetOreSorterExportRuntime();
            s_towerSettingsByEntityId.Clear();
            s_terrainPanelCollapsedByEntityId.Clear();
            s_orePanelCollapsedByEntityId.Clear();
            ResetSettingsToDefaults();
            s_fields.Clear();
            s_preferences = null!;
        }
    }
}
