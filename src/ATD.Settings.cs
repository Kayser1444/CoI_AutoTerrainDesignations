// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
using System;
using Mafi;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {

        private static float[] s_minOreHeightByLevel = Array.Empty<float>();
        private static float[] s_minBottomOreDensityByLevel = Array.Empty<float>();
        private static float[] s_minOrePurityByLevel = Array.Empty<float>();
        private static int[] s_minComponentSizeByLevel = Array.Empty<int>();
        private static readonly ColorRgba s_defaultFarmlandColor = new(227, 170, 132);
        private static readonly ColorRgba s_defaultReadyFarmlandColor = new(188, 136, 102);
        private static ColorRgba s_farmlandColor = s_defaultFarmlandColor;
        private static ColorRgba s_readyFarmlandColor = s_defaultReadyFarmlandColor;
        private const string SETTINGS_FILE_NAME = "ATDsettings.json";
        // Increment when a built-in setting default changes in a way that must
        // migrate an older generated settings file. This is separate from the
        // mod version because packages can be rebuilt without changing it.
        private const int HELP_DUMPING_DEFAULT_REVISION = 6;
        private const int TERRAIN_DISTURBANCE_AND_HYBRID_DEFAULT_REVISION = 7;
        private const int SETTINGS_DEFAULTS_REVISION = TERRAIN_DISTURBANCE_AND_HYBRID_DEFAULT_REVISION;

        private static string s_preferencesModId = null!;
        private static string s_legacySettingsPath = null!;

        static AutoDepthDesignation()
        {
            ResetPurityLevelDefaults();
        }

        private static float[] DefaultMinOreHeightByLevel() => new float[] { 0f, 0.25f, 0.75f, 2.0f, 3.0f };
        private static float[] DefaultMinBottomOreDensityByLevel() => new float[] { 0f, 0.05f, 0.20f, 0.50f, 0.75f };
        private static float[] DefaultMinOrePurityByLevel() => new float[] { 0f, 0.05f, 0.20f, 0.50f, 0.75f };
        private static int[] DefaultMinComponentSizeByLevel() => new int[] { 0, 2, 6, 20, 40 };

        private static float[] LegacyMinOreHeightByLevel() => new float[] { 0f, 0.5f, 1.0f, 2.0f, 3.0f };
        private static float[] LegacyMinBottomOreDensityByLevel() => new float[] { 0f, 0.10f, 0.25f, 0.50f, 0.75f };
        private static float[] LegacyMinOrePurityByLevel() => new float[] { 0f, 0.10f, 0.25f, 0.50f, 0.75f };
        private static int[] LegacyMinComponentSizeByLevel() => new int[] { 0, 3, 8, 20, 40 };

        private static void ResetPurityLevelDefaults()
        {
            s_minOreHeightByLevel = DefaultMinOreHeightByLevel();
            s_minBottomOreDensityByLevel = DefaultMinBottomOreDensityByLevel();
            s_minOrePurityByLevel = DefaultMinOrePurityByLevel();
            s_minComponentSizeByLevel = DefaultMinComponentSizeByLevel();
        }

        internal static void ResetSettingsToDefaults()
        {
            AutoTerrainDesignationsMod.ResetGlobalDefaults();
            AtdDiagnostics.ResetToBuildDefault();
            ShowCursorOverlay = false;
            SlopeChevrons.Enabled = true;
            ShowExperimentalAccessSearchOverlay = false;
            ShowExperimentalAccessPotentialOverlay = false;
            ShowAccessClusterOverlay = false;
            ResetWorldPathfinderSettingsToDefaults();
            s_batchSize = BATCH_SIZE;
            ResetPurityLevelDefaults();
            ResetFarmlandColors();
        }

        internal static ColorRgba FarmlandColor => s_farmlandColor;
        internal static ColorRgba ReadyFarmlandColor => s_readyFarmlandColor;

        internal static void SetFarmlandColor(ColorRgba color) => s_farmlandColor = color.SetA(255);
        internal static void SetReadyFarmlandColor(ColorRgba color) => s_readyFarmlandColor = color.SetA(255);

        private static void ResetFarmlandColors()
        {
            SetFarmlandColor(s_defaultFarmlandColor);
            SetReadyFarmlandColor(s_defaultReadyFarmlandColor);
        }

        internal static bool TrySetMinOreHeightForLevel(int level, float value)
        {
            if (level < 0 || level >= s_minOreHeightByLevel.Length) return false;
            s_minOreHeightByLevel[level] = value;
            return true;
        }

        internal static bool TrySetMinBottomOreDensityForLevel(int level, float value)
        {
            if (level < 0 || level >= s_minBottomOreDensityByLevel.Length) return false;
            s_minBottomOreDensityByLevel[level] = Math.Max(0f, Math.Min(1f, value));
            return true;
        }

        internal static bool TrySetMinOrePurityForLevel(int level, float value)
        {
            if (level < 0 || level >= s_minOrePurityByLevel.Length) return false;
            s_minOrePurityByLevel[level] = Math.Max(0f, Math.Min(1f, value));
            return true;
        }

        internal static bool TrySetMinComponentSizeForLevel(int level, int value)
        {
            if (level < 0 || level >= s_minComponentSizeByLevel.Length) return false;
            s_minComponentSizeByLevel[level] = Math.Max(0, value);
            return true;
        }

        internal static int PurityLevelCount => s_minOreHeightByLevel.Length;

        internal static int BatchSize => s_batchSize;

        internal static void SetBatchSize(int value)
        {
            s_batchSize = ClampBatchSize(value);
        }

        internal static float GetMinOreHeightForLevel(int level)
        {
            return level >= 0 && level < s_minOreHeightByLevel.Length
                ? s_minOreHeightByLevel[level]
                : 0f;
        }

        internal static float GetMinBottomOreDensityForLevel(int level)
        {
            return level >= 0 && level < s_minBottomOreDensityByLevel.Length
                ? s_minBottomOreDensityByLevel[level]
                : 0f;
        }

        internal static float GetMinOrePurityForLevel(int level)
        {
            return level >= 0 && level < s_minOrePurityByLevel.Length
                ? s_minOrePurityByLevel[level]
                : 0f;
        }

        internal static int GetMinComponentSizeForLevel(int level)
        {
            return level >= 0 && level < s_minComponentSizeByLevel.Length
                ? s_minComponentSizeByLevel[level]
                : 0;
        }

        internal static string FormatPurityArrays()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("  Purity arrays (index = level 0-4):");
            sb.Append("    minOreHeight        = [");
            for (int i = 0; i < s_minOreHeightByLevel.Length; i++)
                sb.Append((i > 0 ? ", " : "") + s_minOreHeightByLevel[i].ToString("G", System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("]");
            sb.Append("    minBottomOreDensity = [");
            for (int i = 0; i < s_minBottomOreDensityByLevel.Length; i++)
                sb.Append((i > 0 ? ", " : "") + s_minBottomOreDensityByLevel[i].ToString("G", System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("]");
            sb.Append("    minOrePurity        = [");
            for (int i = 0; i < s_minOrePurityByLevel.Length; i++)
                sb.Append((i > 0 ? ", " : "") + s_minOrePurityByLevel[i].ToString("G", System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("]");
            sb.Append("    minComponentSize    = [");
            for (int i = 0; i < s_minComponentSizeByLevel.Length; i++)
                sb.Append((i > 0 ? ", " : "") + s_minComponentSizeByLevel[i]);
            sb.AppendLine("]");
            return sb.ToString();
        }
    }
}
