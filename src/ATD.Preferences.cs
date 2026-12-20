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
using System.IO;
using System.Linq;
using CoI.AutoHelpers.Preferences;
using Mafi;
using Mod = AutoTerrainDesignations.AutoTerrainDesignationsMod;

namespace AutoTerrainDesignations;

internal enum PreferenceGroup { Player, World, Ore, Pathfinder }

public static partial class AutoDepthDesignation
{
    internal sealed class Preference
    {
        internal readonly string Key;
        internal readonly PreferenceGroup Group;
        internal readonly Func<object> Current;
        internal readonly Action<object> Apply;
        internal readonly Func<object, bool> Valid;
        internal readonly object Factory;
        internal object Preferred;
        internal bool World => Group == PreferenceGroup.World;
        internal bool CanReset(bool defaults) =>
            !Equals(defaults ? Preferred : Current(), World && !defaults ? Preferred : Factory);

        internal Preference(string key, PreferenceGroup group, Func<object> read,
            Action<object> apply, Func<object, bool> valid)
        {
            Key = key;
            Group = group;
            Current = read;
            Apply = apply;
            Valid = valid;
            Preferred = Factory = read();
        }
    }

    // Logging and performance budgets are specific to the machine running the game.
    private static readonly string[] s_localOnlyPreferences =
    {
        "diagnosticLevel", "batchSize", "accessMaxVisitedNodes", "accessSearchTimeoutSeconds",
        "accessSearchFrameBudgetMs", "accessSnapshotMemoryCeilingMiB", "accessManagerAutomatedFrameBudgetMs",
        "accessManagerInteractiveFrameBudgetMs", "accessManagerPausedMaxFrameBudgetMs",
    };

    private static PreferenceStore s_preferences = null!;
    internal static bool CloudEnabled => s_preferences.CloudEnabled;
    internal static void SetCloudEnabled(bool enabled) => s_preferences.SetCloudEnabled(enabled);
    private static Dictionary<string, Preference> s_fields = new();
    internal static Preference Field(string key) => s_fields[key];
    internal static IEnumerable<Preference> Fields(PreferenceGroup group) =>
        s_fields.Values.Where(field => field.Group == group);

    // Rebuild after resetting each world's static state, before restoring any save data.
    private static Dictionary<string, Preference> DefinePreferences()
    {
        var fields = new Dictionary<string, Preference>(StringComparer.Ordinal);
        void Add<T>(PreferenceGroup group, string key, Func<T> read, Action<T> apply,
            Func<T, bool>? valid = null) where T : notnull
        {
            fields.Add(key, new Preference(key, group, () => read(), value => apply((T)value),
                value => value is T typed && (valid == null || valid(typed))));
        }

        const PreferenceGroup player = PreferenceGroup.Player;
        const PreferenceGroup world = PreferenceGroup.World;
        const PreferenceGroup path = PreferenceGroup.Pathfinder;
        const PreferenceGroup ore = PreferenceGroup.Ore;
        Add(player, "diagnosticLevel", () => AtdDiagnostics.ConfiguredLevel,
            v => AtdDiagnostics.TryApplyConfiguredLevel(v, out _), AtdDiagnostics.IsValid);
        Add(player, "farmlandColor", () => FarmlandColor.ToHexRgb(),
            v => { if (ColorRgba.TryParseHex(v, out var color)) SetFarmlandColor(color); },
            v => ColorRgba.TryParseHex(v, out _));
        Add(player, "readyFarmlandColor", () => ReadyFarmlandColor.ToHexRgb(),
            v => { if (ColorRgba.TryParseHex(v, out var color)) SetReadyFarmlandColor(color); },
            v => ColorRgba.TryParseHex(v, out _));
        Add(player, "batchSize", () => BatchSize, SetBatchSize, v => ClampBatchSize(v) == v);
        Add(player, "bottomFlatteningEnabled", () => Mod.BottomFlatteningEnabled, Mod.SetBottomFlatteningEnabled);
        Add(player, "bottomFlatteningStrength", () => Mod.BottomFlatteningStrength, Mod.SetBottomFlatteningStrength,
            v => v >= 1 && v <= 10);
        Add(player, "terrainDesignationsPanelCollapsed", () => Mod.TerrainDesignationsPanelCollapsed, Mod.SetTerrainDesignationsPanelCollapsed);
        Add(player, "includeLandslides", () => Mod.IncludeLandslides, v => Mod.IncludeLandslides = v);
        Add(player, "showSlopeChevrons", () => SlopeChevrons.Enabled, v => SlopeChevrons.Enabled = v);
        Add(player, "oreCompositionPanelCollapsed", () => Mod.OreCompositionPanelCollapsed, Mod.SetOreCompositionPanelCollapsed);
        Add(player, "excavatorCompletionNotifications", () => Mod.ExcavatorCompletionNotificationsEnabled, Mod.SetExcavatorCompletionNotificationsEnabled);
        Add(player, "rampNotificationsEnabled", () => Mod.RampNotificationsEnabled, Mod.SetRampNotificationsEnabled);
        Add(player, "cursorOverlayEnabled", () => ShowCursorOverlay, v => ShowCursorOverlay = v);
        Add(player, "experimentalAccessSearchOverlayEnabled", () => ShowExperimentalAccessSearchOverlay, v => ShowExperimentalAccessSearchOverlay = v);
        Add(player, "experimentalAccessPotentialOverlayEnabled", () => ShowExperimentalAccessPotentialOverlay, v => ShowExperimentalAccessPotentialOverlay = v);
        Add(player, "accessClusterOverlayEnabled", () => ShowAccessClusterOverlay, v => ShowAccessClusterOverlay = v);

        Add(world, "maxSlopeHeightDiff", () => Mod.MaxHeightDiff, Mod.SetMaxHeightDiff,
            v => v >= 1 && v <= 3);
        Add(world, "vehicleClearance", () => (int)Mod.VehicleClearance, v => Mod.SetVehicleClearance((AccessVehicleClearanceMode)v),
            v => Enum.IsDefined(typeof(AccessVehicleClearanceMode), v));
        Add(world, "maxLayersToExcavate", () => Mod.MaxLayersToExcavate, Mod.SetMaxLayersToExcavate,
            v => v >= 0);
        Add(world, "orePurityLevel", () => Mod.OrePurityLevel, Mod.SetOrePurityLevel,
            v => v >= 0 && v < PurityLevelCount);
        Add(world, "excavatorIdlePolicy", () => (int)Mod.ExcavatorIdlePolicy, v => Mod.SetExcavatorIdlePolicy((ExcavatorIdleBehavior)v),
            v => Enum.IsDefined(typeof(ExcavatorIdleBehavior), v));
        Add(world, "truckIdlePolicy", () => (int)Mod.TruckIdlePolicy, v => Mod.SetTruckIdlePolicy((TruckIdleBehavior)v),
            v => Enum.IsDefined(typeof(TruckIdleBehavior), v));
        Add(world, "dumpingPriority", () => DumpingPriorityWorldDefault, SetDumpingPriorityWorldDefault,
            v => v == ClampDumpingPriority(v));
        Add(world, "accessAvoidOcean", () => AccessAvoidOcean, SetAccessAvoidOcean);
        Add(world, "miningHazardOverlayEnabled", () => MiningHazardOverlayEnabled, SetMiningHazardOverlayEnabled);
        Add(world, "dumpingHazardOverlayEnabled", () => DumpingHazardOverlayEnabled, SetDumpingHazardOverlayEnabled);
        Add(world, "hazardFenceEnabled", () => HazardFenceEnabled, SetHazardFenceEnabled);
        Add(world, "miningHazardFencePreviewEnabled", () => MiningHazardFencePreviewEnabled, SetMiningHazardFencePreviewEnabled);
        Add(world, "filterOreSpikes", () => FilterOreSpikes, SetFilterOreSpikes);
        Add(world, "accessAvoidBuildings", () => AccessAvoidBuildings, SetAccessAvoidBuildings);
        Add(world, "useWorkerThread", () => UseWorkerThread, SetUseWorkerThread);
        Add(world, "experimentalHybridAccess", () => ExperimentalHybridAccess, SetExperimentalHybridAccess);
        Add(world, "globalPathfinder", () => GlobalPathfinder, SetGlobalPathfinder);
        Add(world, "reduceOversizedAreas", () => ReduceOversizedAreas, SetReduceOversizedAreas);
        Add(world, "allowRampsOutsideTowerAreas", () => AllowRampsOutsideTowerAreas, SetAllowRampsOutsideTowerAreas);
        Add(world, "accessHarvestDisruptedTrees", () => AccessHarvestDisruptedTrees, SetAccessHarvestDisruptedTrees);
        Add(world, "accessAllowDigToRemoveDebris", () => AccessAllowDigToRemoveDebris, SetAccessAllowDigToRemoveDebris);
        Add(world, "accessQuickRemoveDebrisPolicy", () => (int)AccessQuickRemoveDebrisPolicy, v => SetAccessQuickRemoveDebrisPolicy((QuickRemoveDebrisPolicy)v),
            v => Enum.IsDefined(typeof(QuickRemoveDebrisPolicy), v));
        Add(world, "maxDepthToDigTo", () => EncodeDepth(Mod.MaxDepthToDigTo),
            v => Mod.SetMaxDepthToDigTo(DecodeDepth(v)),
            v => v == "unlimited" || int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _));

        Add(path, "suppressLegacyAccessRamps", () => Mod.SuppressLegacyAccessRamps, Mod.SetSuppressLegacyAccessRamps);
        Add(path, "accessLandscapingCostDistanceScale", () => Mod.AccessLandscapingCostDistanceScale, Mod.SetAccessLandscapingCostDistanceScale,
            v => v >= 0 && v <= 100);
        Add(path, "accessPropCleanupLandscapingCost", () => Mod.AccessPropCleanupLandscapingCost, Mod.SetAccessPropCleanupLandscapingCost,
            v => v >= 0 && v <= 100);
        Add(path, "accessLandslideRunPerHeight", () => Mod.AccessLandslideRunPerHeight, Mod.SetAccessLandslideRunPerHeight,
            v => v >= 0.05f && v <= 2f);
        Add(path, "accessGeneratedVFixedCost", () => Mod.AccessGeneratedVFixedCost, Mod.SetAccessGeneratedVFixedCost,
            v => v >= 0 && v <= 100);
        Add(path, "accessDirectWorkWeight", () => Mod.AccessDirectWorkWeight, Mod.SetAccessDirectWorkWeight,
            v => v >= 0 && v <= 100);
        Add(path, "accessSideRayWeight", () => Mod.AccessSideRayWeight, Mod.SetAccessSideRayWeight,
            v => v >= 0 && v <= 100);
        Add(path, "accessRaySlopeConservatism", () => Mod.AccessRaySlopeConservatism, Mod.SetAccessRaySlopeConservatism,
            v => v >= 0 && v <= 1.5f);
        Add(path, "accessRayEndBuffer", () => Mod.AccessRayEndBuffer, Mod.SetAccessRayEndBuffer,
            v => v >= 0 && v <= 16);
        Add(path, "accessCandidateRayMaxDistance", () => Mod.AccessCandidateRayMaxDistance, Mod.SetAccessCandidateRayMaxDistance,
            v => v >= 4 && v <= 128);
        Add(path, "accessRayMaxCost", () => Mod.AccessRayMaxCost, Mod.SetAccessRayMaxCost,
            v => v >= 1 && v <= 10000);
        Add(path, "accessRayUnresolvedPenalty", () => Mod.AccessRayUnresolvedPenalty, Mod.SetAccessRayUnresolvedPenalty,
            v => v >= 0 && v <= 10000);
        Add(path, "accessMaxVisitedNodes", () => Mod.AccessMaxVisitedNodes, Mod.SetAccessMaxVisitedNodes,
            v => v >= 1000 && v <= 2000000);
        Add(path, "accessSearchTimeoutSeconds", () => Mod.AccessSearchTimeoutSeconds, Mod.SetAccessSearchTimeoutSeconds,
            v => v >= 5 && v <= 600);
        Add(path, "accessSearchFrameBudgetMs", () => Mod.AccessSearchFrameBudgetMs, Mod.SetAccessSearchFrameBudgetMs,
            v => v >= 1 && v <= 1000);
        Add(path, "accessSnapshotMemoryCeilingMiB", () => Mod.AccessSnapshotMemoryCeilingMiB, Mod.SetAccessSnapshotMemoryCeilingMiB,
            v => v >= 128 && v <= 8192);
        Add(path, "accessManagerAutomatedFrameBudgetMs", () => Mod.AccessManagerAutomatedFrameBudgetMs, Mod.SetAccessManagerAutomatedFrameBudgetMs,
            v => v >= 1 && v <= 150);
        Add(path, "accessManagerInteractiveFrameBudgetMs", () => Mod.AccessManagerInteractiveFrameBudgetMs, Mod.SetAccessManagerInteractiveFrameBudgetMs,
            v => v >= 1 && v <= 300);
        Add(path, "accessManagerPausedMaxFrameBudgetMs", () => Mod.AccessManagerPausedMaxFrameBudgetMs, Mod.SetAccessManagerPausedMaxFrameBudgetMs,
            v => v >= 1 && v <= 300);

        for (int i = 0; i < PurityLevelCount; ++i)
        {
            int level = i;
            Add(ore, "minOreHeightByLevel." + i, () => GetMinOreHeightForLevel(level),
                v => TrySetMinOreHeightForLevel(level, v), v => v >= 0);
            Add(ore, "minBottomOreDensityByLevel." + i, () => GetMinBottomOreDensityForLevel(level),
                v => TrySetMinBottomOreDensityForLevel(level, v), v => v >= 0 && v <= 1);
            Add(ore, "minOrePurityRatioByLevel." + i, () => GetMinOrePurityForLevel(level),
                v => TrySetMinOrePurityForLevel(level, v), v => v >= 0 && v <= 1);
            Add(ore, "minComponentSizeByLevel." + i, () => GetMinComponentSizeForLevel(level),
                v => TrySetMinComponentSizeForLevel(level, v), v => v >= 0);
        }
        return fields;
    }

    internal static string EncodeDepth(int? depth) => depth?.ToString(CultureInfo.InvariantCulture) ?? "unlimited";
    internal static int? DecodeDepth(string value) =>
        value == "unlimited" ? null : int.Parse(value, CultureInfo.InvariantCulture);

    private static void InitializePreferences(PreferenceStore store, string path)
    {
        ResetSettingsToDefaults();
        s_preferences = store;
        s_fields = DefinePreferences();
        try
        {
            SteamPreferences.Attach(store, s_localOnlyPreferences);
            LoadPreferences(store, path);
        }
        catch (UnityEngine.PlayerPrefsException ex)
        {
            // Leave cleanup unfinished. A storage failure must not prevent a world from loading.
            s_log.Warning("Player preferences unavailable. Using defaults for unread settings. " + ex.Message);
        }
    }

    private static void LoadPreferences(PreferenceStore store, string path)
    {
        var values = new Dictionary<string, object>();
        if (store.NeedsLegacyImport && File.Exists(path))
        {
            try
            {
                string json = File.ReadAllText(path);
                if (ReadLegacy(json, values)) store.BeginLegacyImport(json);
                else s_log.Warning("ATD settings contain unrecognized or invalid fields. Keeping " + path);
            }
            catch (Exception ex)
            {
                values.Clear();
                s_log.Warning($"Cannot import {path}. Keeping the file. {ex.Message}");
            }
        }

        ApplyPreferences(store, values);
        store.FinishLegacyImport(path, message => s_log.Warning(message));
        store.Flush();
    }

    private static void ApplyPreferences(PreferenceStore store, Dictionary<string, object> values)
    {
        // Stable receipt order across runtimes and world reloads.
        foreach (var field in s_fields.Values.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            values.TryGetValue(field.Key, out object? legacy);
            field.Preferred = store.Import(field.Key, field.World, field.Factory, field.Valid,
                legacy, null, false, markMissing: false);
            field.Apply(field.Preferred);
        }
        SaveWorldPathfinderSettingsAsGlobalDefaults();
    }

    internal static void SavePreference(Preference field, object value)
    {
        if (!field.Valid(value)) throw new ArgumentOutOfRangeException(field.Key);
        s_preferences.Set(field.Key, field.World, value, field.Factory);
        field.Preferred = value;
    }

    internal static bool SaveCurrentPreferences(IEnumerable<Preference> fields) =>
        SavePreferences(fields, field => field.Current());

    internal static bool SavePreferences(IEnumerable<Preference> fields, Func<Preference, object> value)
    {
        try
        {
            foreach (var field in fields) SavePreference(field, value(field));
            s_preferences.Flush();
            return true;
        }
        catch (Exception ex)
        {
            s_log.Warning("Cannot save preferences: " + ex.Message);
            return false;
        }
    }

    internal static bool SaveLandslidePreference(bool include) =>
        SavePreferences(new[] { Field("includeLandslides") }, _ => include);

    internal static bool SaveFarmlandColors() =>
        SaveCurrentPreferences(new[] { Field("farmlandColor"), Field("readyFarmlandColor") });

    internal static void ResetPlayerSettingsInMemory()
    {
        foreach (var field in s_fields.Values)
            if (!field.World) field.Apply(field.Factory);
    }

    internal static bool SavePlayerPreferences() =>
        SaveCurrentPreferences(s_fields.Values.Where(field => !field.World));
}
