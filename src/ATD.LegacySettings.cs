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
using System.IO;
using System.Linq;
using CoI.AutoHelpers.Preferences;
using Mafi.Collections;
using Mafi.Serialization;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Import independently valid fields, but never schedule deletion of a file
    // whose contents we cannot account for. Do not feed entity data to this reader.
    private static bool ReadLegacy(string json, Dictionary<string, object> values)
    {
        if (new JsonParser().Parse(new StringReader(json)) is not Dict<string, object> root)
            throw new InvalidDataException("Expected an ATD settings object.");
        bool hasRevision = TryGetInt(root, "settingsDefaultsRevision", out int revision);
        bool hasVersion = TryGetString(root, "settingsVersion", out string version);
        bool complete = hasRevision && revision >= 0 && revision <= SETTINGS_DEFAULTS_REVISION &&
            hasVersion && !string.IsNullOrWhiteSpace(version);
        bool migrate = revision < SETTINGS_DEFAULTS_REVISION || version != AutoTerrainDesignationsMod.ModVersion;

        foreach (var pair in root)
        {
            string key = pair.Key;
            if (key.StartsWith("_comment", StringComparison.Ordinal) ||
                key is "settingsVersion" or "settingsDefaultsRevision") continue;
            // The retired Farmland preparation panel had a boolean startup preference.
            if (key == "farmingPanelCollapsed" && pair.Value is bool) continue;
            if (key == "purityLevels")
            {
                if (pair.Value is not Dict<string, object> tables || !ReadPurityTables(tables, migrate, values))
                    complete = false;
                continue;
            }
            if (key == "rampWidth" || key == "minCorridorClearance")
            {
                if (!TryGetInt(root, key, out int legacy) || legacy < 0 || legacy > (key == "rampWidth" ? 5 : 2))
                    complete = false;
                else if (key == "rampWidth" && !root.ContainsKey("vehicleClearance"))
                    values["vehicleClearance"] = (int)ModeForRampWidth(legacy);
                continue;
            }
            // Keep files with older aliases for manual recovery, even when
            // the supported fields can be converted.
            if (!s_fields.TryGetValue(key, out var field) || field.Group == PreferenceGroup.Ore)
            {
                complete = false;
                continue;
            }
            object? value = key == "maxDepthToDigTo"
                ? TryGetNullableInt(root, key, out int? depth) ? EncodeDepth(depth) : null
                : PreferenceStore.Normalize(pair.Value, field.Factory);
            if (value == null || !field.Valid(value))
            {
                complete = false;
                continue;
            }

            // Only reinterpret former generated defaults. Explicit custom values survive.
            if (revision < HELP_DUMPING_DEFAULT_REVISION && key == "truckIdlePolicy" &&
                (int)value == (int)TruckIdleBehavior.StayPut)
                value = field.Factory;
            if (revision < TERRAIN_DISTURBANCE_AND_HYBRID_DEFAULT_REVISION &&
                key is "miningHazardOverlayEnabled" or "dumpingHazardOverlayEnabled" or
                    "hazardFenceEnabled" or "experimentalHybridAccess")
                value = field.Factory;
            if (migrate && (key, value) is ("accessPropCleanupLandscapingCost", 6f)
                or ("accessRaySlopeConservatism", 1f or 0.8f or 0.85f)
                or ("accessRayEndBuffer", 1 or 3) or ("accessRayMaxCost", 512f)
                or ("accessRayUnresolvedPenalty", 128f) or ("accessSnapshotMemoryCeilingMiB", 512))
                value = field.Factory;
            values[key] = value;
        }

        void Alias(string key, params string[] aliases)
        {
            if (root.ContainsKey(key)) return;
            var field = Field(key);
            foreach (string alias in aliases)
            {
                if (root.TryGetValue(alias, out var raw) && PreferenceStore.Normalize(raw, field.Factory) is object value &&
                    field.Valid(value))
                {
                    if (migrate && (key, value) is ("accessRaySlopeConservatism", 1f or 0.8f or 0.85f)
                        or ("accessRayEndBuffer", 1 or 3)) value = field.Factory;
                    values[key] = value;
                    return;
                }
            }
        }
        Alias("accessLandscapingCostDistanceScale", "accessWorkDistanceScale");
        Alias("accessRaySlopeConservatism", "accessCandidateRaySlopeFactor", "accessProjectedRaySlopeFactor");
        Alias("accessRayEndBuffer", "accessCandidateRayEndBuffer", "accessProjectedRayEndBuffer");

        bool combined = TryGetBool(root, "autoReleaseVehiclesWhenIdle", out bool both) && both;
        if (!root.ContainsKey("excavatorIdlePolicy") &&
            (TryGetBool(root, "autoReleaseExcavatorsWhenIdle", out bool excavators) ? excavators || migrate && combined : combined))
            values["excavatorIdlePolicy"] = (int)ExcavatorIdleBehavior.SoftRelease;
        if (!root.ContainsKey("truckIdlePolicy"))
        {
            bool hasTruck = TryGetBool(root, "autoReleaseTrucksWhenIdle", out bool trucks);
            if (trucks || (combined && (!hasTruck || migrate))) values["truckIdlePolicy"] = (int)TruckIdleBehavior.SoftRelease;
            else if (hasTruck && !migrate) values["truckIdlePolicy"] = (int)TruckIdleBehavior.ParkAtTower;
        }
        bool show = TryGetInt(root, "experimentalAccessSearchOverlaySeconds", out int seconds) && seconds > 0;
        if (!root.ContainsKey("experimentalAccessSearchOverlayEnabled") && show)
            values["experimentalAccessSearchOverlayEnabled"] = true;
        if (!root.ContainsKey("experimentalAccessPotentialOverlayEnabled") &&
            (show || TryGetBool(root, "experimentalAccessSearchOverlayEnabled", out bool enabled) && enabled))
            values["experimentalAccessPotentialOverlayEnabled"] = true;
        return complete && values.Count > 0;
    }

    private static bool ReadPurityTables(Dict<string, object> tables, bool migrate, Dictionary<string, object> values)
    {
        var old = new Dictionary<string, Array>
        {
            ["minOreHeightByLevel"] = LegacyMinOreHeightByLevel(),
            ["minBottomOreDensityByLevel"] = LegacyMinBottomOreDensityByLevel(),
            ["minOrePurityRatioByLevel"] = LegacyMinOrePurityByLevel(),
            ["minComponentSizeByLevel"] = LegacyMinComponentSizeByLevel()
        };
        foreach (var pair in tables)
            if (!pair.Key.StartsWith("_comment", StringComparison.Ordinal) && !old.ContainsKey(pair.Key)) return false;
        var pending = new Dictionary<string, object>();
        foreach (var table in old)
        {
            if (!tables.TryGetValue(table.Key, out object raw) || raw is not object[] entries ||
                entries.Length != PurityLevelCount) return false;
            var row = new List<object>();
            for (int i = 0; i < entries.Length; i++)
            {
                var field = Field(table.Key + "." + i);
                object? value = PreferenceStore.Normalize(entries[i], field.Factory);
                if (value == null || !field.Valid(value)) return false;
                row.Add(value);
            }
            bool generated = migrate && row.SequenceEqual(table.Value.Cast<object>());
            for (int i = 0; i < row.Count; i++)
            {
                string key = table.Key + "." + i;
                pending.Add(key, generated ? Field(key).Factory : row[i]);
            }
        }
        foreach (var pair in pending) values.Add(pair.Key, pair.Value);
        return true;
    }
}
