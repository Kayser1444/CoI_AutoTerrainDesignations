// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using HarmonyLib;
using Mafi.Base;
using Mafi.Core.Prototypes;
using Mafi.Core.Research;
using Mafi.Localization;
using Mafi.Unity.Ui.Research;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    internal const string FarmlandToolIcon = IconsPaths.ToolbarFood;

    internal static void AddFarmlandResearchIcon(ProtosDb protos)
    {
        // Add art only. Availability still follows the existing vanilla technology.
        if (protos.TryGetProto(Ids.Research.TerrainLeveling, out ResearchNodeProto node))
            node.Graphics.AddIcon(FarmlandToolIcon);
    }

    internal static void ApplyFarmlandResearchUiPatch(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(ResearchDetailUi), nameof(ResearchDetailUi.Value)),
            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AddFarmlandResearchDetails)));
    }

    private static void AddFarmlandResearchDetails(ResearchDetailUi __instance, ResearchNode node)
    {
        if (node.Proto.Id != Ids.Research.TerrainLeveling)
            return;

        __instance.m_unlocksRow.AddCached(__instance.createIconWithTitle).Values(
            AtdLocalization.FarmlandToolTitle, AtdLocalization.FarmlandResearchDescription, FarmlandToolIcon, default);
        __instance.m_unlocksMainCol.Show();
    }
}
