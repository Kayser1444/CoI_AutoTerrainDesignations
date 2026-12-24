"""Stable ATD wiki IDs, in-game localization keys and factory values checked during export."""

DEVICE = "WikiDevice"
PLAYER = "SettingsTabPlayer"
WORLD = "SettingsTabWorldSettings"
TOWER = {
    "vehicleClearance", "dumpingPriority", "maxLayersToExcavate", "maxDepthToDigTo",
    "orePurityLevel", "maxSlopeHeightDiff", "excavatorIdlePolicy", "truckIdlePolicy",
    "miningHazardOverlayEnabled", "dumpingHazardOverlayEnabled", "hazardFenceEnabled",
    "terrainDesignationsPanelCollapsed", "oreCompositionPanelCollapsed",
}


def rows():
    # Key, label, tooltip, factory value, scope, optional display value.
    yield "cloudSync", "CloudSync", "CloudSyncTip", None, DEVICE, "TowerOverlayYes"
    yield "includeLandslides", "OreSlides", "OreSlidesTip", True, PLAYER, None
    yield "vehicleClearance", "DesigAccesswayModeLabel", "AccesswayModeAutoTip", 1, WORLD, "WikiAuto"
    yield "dumpingPriority", "DumpingPriorityLabel", "DumpingPriorityDescription", 16, WORLD, "DumpingPriorityPassiveLabel"
    yield "maxLayersToExcavate", "DesigMaxLayersLabel", "DesigMaxLayersTip", 30, WORLD, None
    yield "maxDepthToDigTo", "DesigElevLimitLabel", "DesigElevLimitTip", "unlimited", WORLD, "WikiUnlimited"
    yield "orePurityLevel", "DesigOrePurityLabel", "DesigOrePurityTip", 0, WORLD, "OreQualityOff"
    yield "excavatorIdlePolicy", "ExcavatorIdlePolicyLabel", "ExcavatorIdlePolicyTip", 1, WORLD, "FarmingTruckIdlePolicyStayPut"
    yield "truckIdlePolicy", "FarmingTruckIdlePolicyLabel", "FarmingTruckIdlePolicyTip", 3, WORLD, "FarmingTruckIdlePolicyHelpDumping"
    yield "defaultMineEnabled", "FreeExcavationLabel", "FreeExcavationTooltip", None, WORLD, "TowerOverlayYes"

    for key, stem, factory, scope, *display in [
        ("terrainDesignationsPanelCollapsed", "MiningPanelCollapsed", False, PLAYER),
        ("oreCompositionPanelCollapsed", "OrePanelCollapsed", False, PLAYER),
        ("showSlopeChevrons", "SlopeChevrons", True, PLAYER),
        ("bottomFlatteningStrength", "BottomFlattening", 5, PLAYER),
        ("batchSize", "BatchSize", 30, DEVICE),
        ("excavatorCompletionNotifications", "ExcavatorNotifications", True, PLAYER),
        ("rampNotificationsEnabled", "RampNotifications", True, PLAYER),
        ("maxSlopeHeightDiff", "MaxSlope", 1, WORLD),
        ("filterOreSpikes", "FilterOreSpikes", True, WORLD),
        ("useWorkerThread", "UseWorkerThread", True, WORLD),
        ("reduceOversizedAreas", "ReduceOversizedAreas", True, WORLD),
        ("experimentalHybridAccess", "HybridAccess", True, WORLD),
        ("globalPathfinder", "GlobalPathfinder", False, WORLD),
        ("accessAvoidOcean", "AvoidOcean", True, WORLD),
        ("accessAvoidBuildings", "AvoidBuildings", True, WORLD),
        ("allowRampsOutsideTowerAreas", "AllowRampsOutsideTowerAreas", True, WORLD),
        ("accessHarvestDisruptedTrees", "HarvestDisruptedTrees", True, WORLD),
        ("accessAllowDigToRemoveDebris", "AllowDigToRemoveDebris", True, WORLD),
        ("accessQuickRemoveDebrisPolicy", "QuickRemoveDebris", 1, WORLD, "SettingsQuickRemoveDebrisRestrictive"),
        ("miningHazardOverlayEnabled", "MiningHazardOverlay", True, WORLD),
        ("dumpingHazardOverlayEnabled", "DumpingHazardOverlay", True, WORLD),
        ("hazardFenceEnabled", "HazardFence", True, WORLD),
        ("safetyPolicy", "SafetyPolicy", None, PLAYER, "SettingsSafetyPolicyBalanced"),
        ("suppressLegacyAccessRamps", "SuppressLegacyRamps", False, PLAYER),
        ("accessLandscapingCostDistanceScale", "AccessLandscapingCostScale", 1, PLAYER),
        ("accessPropCleanupLandscapingCost", "AccessPropCleanupLandscapingCost", 8, PLAYER),
        ("accessLandslideRunPerHeight", "AccessLandslideRun", 1, PLAYER),
        ("accessGeneratedVFixedCost", "TerrainDesignationCost", 1, PLAYER),
        ("accessDirectWorkWeight", "DirectTerrainWorkWeight", 1, PLAYER),
        ("accessSideRayWeight", "SideRayWorkWeight", 1, PLAYER),
        ("accessCandidateRayMaxDistance", "CandidateRayMaxDistance", 16, PLAYER),
        ("accessMaxVisitedNodes", "MaximumVisitedNodes", 250000, DEVICE),
        ("accessSearchTimeoutSeconds", "SearchTimeout", 60, DEVICE),
        ("accessSearchFrameBudgetMs", "FrameBudget", 30, DEVICE),
        ("accessRayMaxCost", "RayMaximumCost", 500, PLAYER),
        ("accessRayUnresolvedPenalty", "UnresolvedRayPenalty", 200, PLAYER),
    ]:
        yield key, f"Settings{stem}Label", f"Settings{stem}Tooltip", factory, scope, display[0] if display else None

    for level, grade in enumerate(("Off", "Low", "Medium", "High", "Maximum")):
        for key, stem, values in [
            ("minOreHeightByLevel", "MinOreHeight", (0, 0.25, 0.75, 2, 3)),
            ("minBottomOreDensityByLevel", "MinBottomDensity", (0, 0.05, 0.2, 0.5, 0.75)),
            ("minOrePurityRatioByLevel", "MinOrePurity", (0, 0.05, 0.2, 0.5, 0.75)),
            ("minComponentSizeByLevel", "MinComponentSize", (0, 2, 6, 20, 40)),
        ]:
            label = (f"OreQuality{grade}", f"Settings{stem}Label")
            yield f"{key}.{level}", label, f"Settings{stem}Tooltip", values[level], PLAYER, None


def features():
    tower = "MineTower"
    yield "Designations", "DesigTitle", "WikiScan", tower, [
        "terrainDesignationsPanelCollapsed", "maxLayersToExcavate", "maxDepthToDigTo",
        "orePurityLevel", "maxSlopeHeightDiff", "filterOreSpikes", "reduceOversizedAreas", "vehicleClearance"]
    yield "OreQuality", "DesigOrePurityLabel", "DesigOrePurityTip", tower, [
        "orePurityLevel", "maxLayersToExcavate", "maxDepthToDigTo", "filterOreSpikes",
        *(key for key, *_ in rows() if "ByLevel." in key)]
    yield "MineFloor", "SettingsBottomFlatteningLabel", "SettingsBottomFlatteningTooltip", tower, [
        "bottomFlatteningStrength", "maxSlopeHeightDiff"]
    yield "Composition", "OreTitle", "WikiForecast", tower, ["includeLandslides", "oreCompositionPanelCollapsed"]
    yield "Accessways", "SettingsHeadingExperimentalAccess", "SettingsHybridAccessTooltip", tower, [
        "vehicleClearance", "experimentalHybridAccess", "useWorkerThread", "accessAvoidBuildings", "accessAvoidOcean",
        "allowRampsOutsideTowerAreas", "accessHarvestDisruptedTrees", "safetyPolicy", "suppressLegacyAccessRamps"]
    yield "BlockedClusters", "WikiBlocked", "WikiAccess", tower, [
        "rampNotificationsEnabled", "vehicleClearance", "allowRampsOutsideTowerAreas"]
    yield "GlobalPathfinder", "SettingsGlobalPathfinderLabel", "SettingsGlobalPathfinderTooltip", tower, [
        "globalPathfinder", "vehicleClearance", "accessAvoidBuildings", "accessAvoidOcean"]
    yield "Pathfinder", "SettingsTabPathfinder", "SettingsSafetyPolicyTooltip", tower, [
        "safetyPolicy", "accessLandscapingCostDistanceScale", "accessPropCleanupLandscapingCost",
        "accessLandslideRunPerHeight", "accessGeneratedVFixedCost", "accessDirectWorkWeight",
        "accessSideRayWeight", "accessCandidateRayMaxDistance", "accessMaxVisitedNodes",
        "accessSearchTimeoutSeconds", "accessSearchFrameBudgetMs", "accessRayMaxCost", "accessRayUnresolvedPenalty"]
    yield "Debris", "WikiDebris", "DesigDebrisTip", tower, [
        "batchSize", "accessAllowDigToRemoveDebris", "accessQuickRemoveDebrisPolicy"]
    yield "Hazards", "SettingsHeadingMiningVisualization", "WikiWalls", tower, [
        "miningHazardOverlayEnabled", "dumpingHazardOverlayEnabled", "hazardFenceEnabled", "includeLandslides"]
    yield "FreeExcavation", "FreeExcavationLabel", "FreeExcavationTooltip", None, ["defaultMineEnabled"]
    yield "IdleVehicles", "WikiIdle", "WikiIdleHelp", tower, ["excavatorIdlePolicy", "truckIdlePolicy", "defaultMineEnabled"]
    yield "VehicleOrders", "WikiOrders", "WikiOrderHelp", tower, ["excavatorCompletionNotifications"]
    yield "Dumping", "DumpingPriorityLabel", "DumpingPriorityDescription", tower, ["dumpingPriority"]
    yield "Sorting", "WikiSorting", "WikiSortHelp", "OreSortingPlantT1", []
    yield "Farmland", "FarmlandTool", "FarmlandToolResearchDescription", "FarmT1", ["dumpingPriority", "truckIdlePolicy"]
    yield "Corners", "SettingsCornerModeLabel", "WikiCorners", None, ["showSlopeChevrons"]
    yield "Clipboard", "WikiClipboard", "WikiCopy", None, ["showSlopeChevrons"]
    yield "Placement", "WikiPaste", "WikiPasteHelp", None, ["showSlopeChevrons"]
    yield "Blueprints", "WikiBlueprints", "WikiBookHelp", None, []
    yield "Clear", "WikiClear", "WikiClearHelp", None, []
    yield "Preferences", "WikiDefaults", "WikiPreferenceHelp", None, ["cloudSync"]
