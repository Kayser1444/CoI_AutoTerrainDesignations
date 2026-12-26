// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
using Mafi.Localization;

namespace AutoTerrainDesignations
{
    /// <summary>
    /// Static localization fields for ATD. Update 4.3 uses native mod translations;
    /// older games rebind these mutable fields at renderer initialization.
    /// </summary>
    internal static class AtdLocalization
    {
        internal static readonly LocStr SelectionTerrainOnly = Loc.Str(
            "AutoTerrainDesignations.SelectionTerrainOnly",
            "Force terrain designations only. When off, buildings, surfaces and decals take priority. If none are selected, capture terrain designations using the saved filters.",
            "Tooltip for the terrain-only toggle in Copy and Cut.");
        internal static readonly LocStr SelectionCount = Loc.Str(
            "AutoTerrainDesignations.SelectionCount", "{0} selected",
            "The number of eligible terrain designation cells in Copy or Cut.");
        internal static readonly LocStr SelectionIgnoreMining = Loc.Str(
            "AutoTerrainDesignations.SelectionIgnoreMining", "Ignore <b>Mining designations</b> when selected",
            "A pressed terrain filter excludes Mining when copying, cutting or using blueprints.");
        internal static readonly LocStr SelectionIgnoreDumping = Loc.Str(
            "AutoTerrainDesignations.SelectionIgnoreDumping", "Ignore <b>Dumping designations</b> when selected",
            "A pressed terrain filter excludes Dumping when copying, cutting or using blueprints.");
        internal static readonly LocStr SelectionIgnoreLeveling = Loc.Str(
            "AutoTerrainDesignations.SelectionIgnoreLeveling", "Ignore <b>Leveling designations</b> when selected",
            "A pressed terrain filter excludes Leveling when copying, cutting or using blueprints.");
        internal static readonly LocStr SelectionIgnoreFarmland = Loc.Str(
            "AutoTerrainDesignations.SelectionIgnoreFarmland", "Ignore <b>Farmland designations</b> when selected",
            "A pressed terrain filter excludes Farmland when copying, cutting or using blueprints.");
        internal static readonly LocStr PasteForceMining = Loc.Str(
            "AutoTerrainDesignations.PasteForceMining", "Force Mining designations",
            "Paste every copied terrain designation as Mining.");
        internal static readonly LocStr PasteMiningForced = Loc.Str(
            "AutoTerrainDesignations.PasteMiningForced", "Mining designations forced. Click to unset.",
            "Click the active Mining button to restore the copied designation types.");
        internal static readonly LocStr PasteForceDumping = Loc.Str(
            "AutoTerrainDesignations.PasteForceDumping", "Force Dumping designations",
            "Paste every copied terrain designation as Dumping.");
        internal static readonly LocStr PasteDumpingForced = Loc.Str(
            "AutoTerrainDesignations.PasteDumpingForced", "Dumping designations forced. Click to unset.",
            "Click the active Dumping button to restore the copied designation types.");
        internal static readonly LocStr PasteForceLeveling = Loc.Str(
            "AutoTerrainDesignations.PasteForceLeveling", "Force Leveling designations",
            "Paste every copied terrain designation as Leveling.");
        internal static readonly LocStr PasteLevelingForced = Loc.Str(
            "AutoTerrainDesignations.PasteLevelingForced", "Leveling designations forced. Click to unset.",
            "Click the active Leveling button to restore the copied designation types.");
        internal static readonly LocStr PasteToggleSnapping = Loc.Str(
            "AutoTerrainDesignations.PasteToggleSnapping",
            "Toggle neighbor snapping. When disabled, all copies in a drag use the starting terrain elevation plus the manual offset.",
            "Terrain paste. The selected No Snap button turns off alignment with adjacent designations.");
        internal static readonly LocStr BookTerrain = Loc.Str(
            "AutoTerrainDesignations.BookTerrain", "Terrain",
            "Terrain blueprint book. Terrain.");
        internal static readonly LocStr BookEmpty = Loc.Str(
            "AutoTerrainDesignations.BookEmpty", "Select an area in the world to create a terrain blueprint, or import a shared string.",
            "Terrain blueprint book. Empty.");
        internal static readonly LocStr BookDesignationsHeading = Loc.Str(
            "AutoTerrainDesignations.BookDesignationsHeading", "Designations:",
            "Terrain blueprint detail heading above the designation counts.");
        internal static readonly LocStr BookDimensionsHeading = Loc.Str(
            "AutoTerrainDesignations.BookDimensionsHeading", "Dimensions:",
            "Terrain blueprint detail heading above the footprint and height.");
        internal static readonly LocStr BookFootprint = Loc.Str(
            "AutoTerrainDesignations.BookFootprint", "Footprint in tiles (X × Y)",
            "Terrain blueprint book. Map bounds icon tooltip.");
        internal static readonly LocStr BookHeight = Loc.Str(
            "AutoTerrainDesignations.BookHeight", "Vertical span in height levels",
            "Terrain blueprint book. Height clearance icon tooltip.");
        internal static readonly LocStr BookRequirement = Loc.Str(
            "AutoTerrainDesignations.BookRequirement", "Unlock {0} to use this designation.",
            "Locked terrain designation tooltip. {0} is the building or research unlock.");
        internal static readonly LocStr BookDimensions = Loc.Str(
            "AutoTerrainDesignations.BookDimensions", "{0} × {1} cells  ·  {2} × {3} tiles",
            "Terrain blueprint book. Dimensions.");
        internal static readonly LocStr BookRange = Loc.Str(
            "AutoTerrainDesignations.BookRange", "Relative elevation  {0} to {1}",
            "Terrain blueprint book. Range.");
        internal static readonly LocStr BookCount = Loc.Str(
            "AutoTerrainDesignations.BookCount", "{0} designations",
            "Terrain blueprint book. Count.");
        internal static readonly LocStr BookVersions = Loc.Str(
            "AutoTerrainDesignations.BookVersions", "Game {0}  ·  ATD {1}",
            "Terrain blueprint book. Versions.");
        internal static readonly LocStr BookLocked = Loc.Str(
            "AutoTerrainDesignations.BookLocked", "Locked",
            "Terrain blueprint book. Locked.");
        internal static readonly LocStr BookFilters = Loc.Str(
            "AutoTerrainDesignations.BookFilters", "Placement filters",
            "Terrain blueprint book. Filters.");
        internal static readonly LocStr BookName = Loc.Str(
            "AutoTerrainDesignations.BookName", "Name",
            "Terrain blueprint book. Name.");
        internal static readonly LocStr BookSave = Loc.Str(
            "AutoTerrainDesignations.BookSave", "Save",
            "Terrain blueprint book. Save.");
        internal static readonly LocStr BookNewFolder = Loc.Str(
            "AutoTerrainDesignations.BookNewFolder", "New folder",
            "Terrain blueprint book. New Folder.");
        internal static readonly LocStr BookNewPattern = Loc.Str(
            "AutoTerrainDesignations.BookNewPattern", "New terrain blueprint",
            "Terrain blueprint book. New Pattern.");
        internal static readonly LocStr BookUpdateTooltip = Loc.Str(
            "AutoTerrainDesignations.BookUpdateTooltip", "Update the selected terrain blueprint from a new area selection.",
            "Tooltip for replacing the pattern of a saved terrain blueprint.");
        internal static readonly LocStr BookMove = Loc.Str(
            "AutoTerrainDesignations.BookMove", "Move",
            "Blueprint folder picker title.");
        internal static readonly LocStr BookNameRequired = Loc.Str(
            "AutoTerrainDesignations.BookNameRequired", "Enter a name.",
            "Validation message for an empty blueprint or folder name.");
        internal static readonly LocStr BookImportExpected = Loc.Str(
            "AutoTerrainDesignations.BookImportExpected", "Copy a terrain blueprint or folder string first.",
            "The clipboard does not contain a blueprint string.");
        internal static readonly LocStr BookImportVersion = Loc.Str(
            "AutoTerrainDesignations.BookImportVersion", "This version of ATD cannot import this string.",
            "Unsupported terrain blueprint sharing format.");
        internal static readonly LocStr BookImportFailed = Loc.Str(
            "AutoTerrainDesignations.BookImportFailed", "Terrain import failed. {0}",
            "Import error followed by the item path and validation or file error.");
        internal static readonly LocStr BookMoveTooltip = Loc.Str(
            "AutoTerrainDesignations.BookMoveTooltip", "Move to another folder",
            "Blueprint book. Move the selected blueprint or folder.");
        internal static readonly LocStr BookMoveHere = Loc.Str(
            "AutoTerrainDesignations.BookMoveHere", "Move here",
            "Blueprint folder picker. Confirm the destination.");
        internal static readonly LocStr BookEarlier = Loc.Str(
            "AutoTerrainDesignations.BookEarlier", "Move earlier",
            "Blueprint book. Move one position earlier.");
        internal static readonly LocStr BookLater = Loc.Str(
            "AutoTerrainDesignations.BookLater", "Move later",
            "Blueprint book. Move one position later.");
        internal static readonly LocStr BookRestore = Loc.Str(
            "AutoTerrainDesignations.BookRestore", "Restore",
            "Terrain blueprint book. Restore.");
        internal static readonly LocStr BookReload = Loc.Str(
            "AutoTerrainDesignations.BookReload", "Reload",
            "Terrain blueprint book. Reload.");
        internal static readonly LocStr BookUpdate = Loc.Str(
            "AutoTerrainDesignations.BookUpdate", "Update ATD to open this terrain blueprint library.",
            "Terrain blueprint book. Update.");
        internal static readonly LocStr BookProtected = Loc.Str(
            "AutoTerrainDesignations.BookProtected", "The terrain library is protected. Editing and importing are unavailable.",
            "Terrain blueprint book. Protected.");
        internal static readonly LocStr BookRecovery = Loc.Str(
            "AutoTerrainDesignations.BookRecovery", "Restore the local backup from {0}? This replaces the active library and may sync the restored copy to other PCs.",
            "Terrain blueprint book. Recovery.");
        internal static readonly LocStr BookImport = Loc.Str(
            "AutoTerrainDesignations.BookImport", "Import",
            "Terrain blueprint book. Import.");
        internal static readonly LocStr BookSwitch = Loc.Str(
            "AutoTerrainDesignations.BookSwitch", "Switch",
            "Terrain blueprint book. Switch.");
        internal static readonly LocStr BookSwitchPrompt = Loc.Str(
            "AutoTerrainDesignations.BookSwitchPrompt", "This string belongs in {0}. Switch tabs and choose a destination folder?",
            "Terrain blueprint book. Switch Prompt.");
        internal static readonly LocStr BookPending = Loc.Str(
            "AutoTerrainDesignations.BookPending", "Choose a folder for the import.",
            "Terrain blueprint book. Pending.");
        internal static readonly LocStr BookItems = Loc.Str(
            "AutoTerrainDesignations.BookItems", "{0} items",
            "Terrain blueprint book. Items.");
        internal static readonly LocStr BookDelete = Loc.Str(
            "AutoTerrainDesignations.BookDelete", "Delete “{0}” and all its contents from the terrain library? Placed designations will remain.",
            "Terrain blueprint book. Delete.");
        internal static readonly LocStr BookPlacementEmpty = Loc.Str(
            "AutoTerrainDesignations.BookPlacementEmpty", "Enable at least one designation type in this blueprint.",
            "Terrain blueprint book. Placement Empty.");

        internal static readonly LocStr PasteGrid = Loc.Str(
            "AutoTerrainDesignations.PasteGrid",
            "Hold while dragging to fill a rectangular grid.",
            "Terrain paste. The displayed key is the remappable Drag fill grid action.");
        internal static readonly LocStr PasteNoBuildingSettings = Loc.Str(
            "AutoTerrainDesignations.PasteNoBuildingSettings", "Terrain designations have no building settings to exclude.",
            "Disabled building settings shortcut in the terrain paste toolbar.");
        internal static readonly LocStr PasteLocked = Loc.Str(
            "AutoTerrainDesignations.PasteLocked", "Requires {0}", "Missing unlock for a terrain paste override.");

        public static readonly LocStr MinePassProgress =
            Loc.Str("AutoTerrainDesignations.MinePassProgress", "Mine pass {0} · {1}", "Progress toast. {0} is the mining pass number, {1} is the current action.");
        public static readonly LocStr AccessClusterProgress =
            Loc.Str("AutoTerrainDesignations.AccessClusterProgress", "Cluster C{0} ({1}/{2})", "Access progress toast. C{0} matches the map overlay. {1} is position in search order and {2} is the total requiring access checks.");
        public static readonly LocStr MineTotalElapsed =
            Loc.Str("AutoTerrainDesignations.MineTotalElapsed", "Total elapsed {0:0.0}s", "Progress toast. {0} is total seconds since the request started.");
        public static readonly LocStr MineCaptureTerrain =
            Loc.Str("AutoTerrainDesignations.MineCaptureTerrain", "Capturing mine terrain", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineDraft =
            Loc.Str("AutoTerrainDesignations.MineDraft", "Drafting the mine", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineRefine =
            Loc.Str("AutoTerrainDesignations.MineRefine", "Refining the mine", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineCaptureSafety =
            Loc.Str("AutoTerrainDesignations.MineCaptureSafety", "Capturing safety terrain", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineScanOre =
            Loc.Str("AutoTerrainDesignations.MineScanOre", "Scanning ore", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineFilterOre =
            Loc.Str("AutoTerrainDesignations.MineFilterOre", "Filtering ore deposits", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineShape =
            Loc.Str("AutoTerrainDesignations.MineShape", "Shaping the mine", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineCheckProtected =
            Loc.Str("AutoTerrainDesignations.MineCheckProtected", "Checking protected terrain", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineSmoothCorners =
            Loc.Str("AutoTerrainDesignations.MineSmoothCorners", "Smoothing mine corners", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineCheckSlopes =
            Loc.Str("AutoTerrainDesignations.MineCheckSlopes", "Checking excavation slopes", "Current action in the interactive mining progress toast.");
        public static readonly LocStr MineCheckAccess =
            Loc.Str("AutoTerrainDesignations.MineCheckAccess", "Checking existing access", "Current action in the interactive mining progress toast.");

        public static LocStr ShowUnownedVehicles =
            Loc.Str("AutoTerrainDesignations.ShowUnownedVehicles", "Show unlocked vehicle types you do not own so you can order them from this tower. Owned vehicles and this tower's queued orders are always shown.", "Tooltip for the union symbol button in vehicle panel headers, when unowned types are hidden.");
        public static LocStr HideUnownedVehicles =
            Loc.Str("AutoTerrainDesignations.HideUnownedVehicles", "Hide vehicle types you do not own. Owned vehicles and this tower's queued orders remain visible.", "Tooltip for the intersection symbol button in vehicle panel headers, when unowned types are shown.");
        public static readonly LocStr SettingsDefaultMineLabel =
            Loc.Str("AutoTerrainDesignations.FreeExcavationLabel", "Free excavation", "World setting for automatic excavation outside mine tower areas.");
        public static readonly LocStr SettingsDefaultMineTooltip =
            Loc.Str("AutoTerrainDesignations.FreeExcavationTooltip",
                "Unassigned excavators work eligible designations outside mine tower areas. They request the nearest available compatible unassigned truck. Trucks deliver the load through normal storage, sorting, dumping, or surface placement and then return to the general vehicle pool.",
                "World setting tooltip for free excavation and its truck jobs.");
        public static readonly LocStr SettingsHeadingAdditionalFeatures =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingAdditionalFeatures", "ADDITIONAL FEATURES", "Settings section heading for optional gameplay features.");
        /// <summary>
        /// Returns a <see cref="LocStrFormatted"/> for general tooltip text without the mod marker.
        /// </summary>
        public static LocStrFormatted Tip(LocStr s) =>
            new LocStrFormatted(AutoTerrainDesignationsMod.Tt(s.TranslatedString));

        /// <summary>
        /// Returns a <see cref="LocStrFormatted"/> for inspector-panel tooltip text with the mod marker.
        /// </summary>
        public static LocStrFormatted PanelTip(LocStr s) =>
            new LocStrFormatted($"{AutoTerrainDesignationsMod.ModMarker}\n\n{AutoTerrainDesignationsMod.Tt(s.TranslatedString)}");

        // ------------------------------------------------------------------ //
        // Common levels
        // ------------------------------------------------------------------ //
        public static LocStr LevelOff  = Loc.Str("AutoTerrainDesignations.LevelOff",  "Off",  "Common level setting label: off/disabled.");
        public static LocStr LevelLow  = Loc.Str("AutoTerrainDesignations.LevelLow",  "Low",  "Common level setting label: low.");
        public static LocStr LevelMed  = Loc.Str("AutoTerrainDesignations.LevelMed",  "Med",  "Common level setting label: medium.");
        public static LocStr LevelHigh = Loc.Str("AutoTerrainDesignations.LevelHigh", "High", "Common level setting label: high.");
        public static LocStr LevelMax  = Loc.Str("AutoTerrainDesignations.LevelMax",  "Max",  "Common level setting label: maximum.");

        // ------------------------------------------------------------------ //
        // Terrain designation panel
        // ------------------------------------------------------------------ //
        public static LocStr DesigTitle =
            Loc.Str("AutoTerrainDesignations.DesigTitle", "Mining designations", "Title of the mining designations inspector panel.");
        public static LocStr DesigDescription =
            Loc.Str("AutoTerrainDesignations.DesigDescription", "Create automatic terrain designations for this tower.", "Tooltip on the terrain designations panel title.");
        public static LocStr DesigCreateBtn =
            Loc.Str("AutoTerrainDesignations.DesigCreateBtn", "Create Designations", "Label on the Create Designations button.");
        public static LocStr DesigCreateTip =
            Loc.Str("AutoTerrainDesignations.DesigCreateTip", "Scan for mining work or plan accessways. With Global Pathfinder enabled, None can place accessways outside the tower area.", "Tooltip on the Create Designations button.");
        public static LocStr DesigDebrisTip =
            Loc.Str("AutoTerrainDesignations.DesigDebrisTip", "Request excavator removal of reachable debris through ATD's prop-removal manager. Existing designations are temporarily suspended and restored after removal. This button never spends Unity on Quick remove and follows Landscape to remove debris. Ctrl-click includes unreachable debris.", "Tooltip on the Debris button.");
        public static LocStr DesigClearTip =
            Loc.Str("AutoTerrainDesignations.DesigClearTip", "Clear this tower's ATD-generated terrain and tree-harvest designations. Shift-click to clear all terrain and farmland designations in the tower's area, plus this tower's generated tree-harvest designations.", "Tooltip on the Clear button.");
        public static LocStr DesigClearTipWithShiftClick =
            Loc.Str("AutoTerrainDesignations.DesigClearTipWithShiftClick", "Clear this tower's ATD-generated terrain and tree-harvest designations. Shift-click to clear all terrain and farmland designations in the tower's area, plus this tower's generated tree-harvest designations.", "Tooltip on the Clear button when generated designations exist.");
        public static LocStr DesigAccesswayModeLabel =
            Loc.Str("AutoTerrainDesignations.DesigAccesswayModeLabel", "Accessway mode", "Label for the accessway mode selector.");
        public static LocStr DumpingPriorityLabel =
            Loc.Str("AutoTerrainDesignations.DumpingPriorityLabel", "Dumping priority", "Label for the tower dumping priority control.");
        public static LocStr DumpingPriorityDescription =
            Loc.Str("AutoTerrainDesignations.DumpingPriorityDescription", "Use vanilla import priorities 1–15 for active dumping; lower numbers are more urgent. Passive uses vanilla passive dumping and only imports from active exporters. Default: Passive. Farmland topsoil will always dump actively.", "Tooltip for the tower dumping priority control.");
        public static LocStr DumpingPriorityPassiveLabel =
            Loc.Str("AutoTerrainDesignations.DumpingPriorityPassiveLabel", "Passive", "Option that disables active dumping demand.");
        public static LocStr DumpingPriorityPassiveTooltip =
            Loc.Str("AutoTerrainDesignations.DumpingPriorityPassiveTooltip", "Only import from active exporters.", "Tooltip for the passive dumping priority option.");
        public static readonly LocStr DumpingPriorityFarmlandTooltip =
            Loc.Str("AutoTerrainDesignations.DumpingPriorityFarmlandTooltip", "Priority is temporarily 15 due to farmland dumping in progress.", "Tooltip on the info icon next to a mine tower's temporary dumping priority.");
        public static LocStr AccesswayModeLegacy3 =
            Loc.Str("AutoTerrainDesignations.AccesswayModeLegacy3", "Legacy 3", "Accessway mode option for a legacy straight ramp three designation cells wide.");
        public static LocStr AccesswayModeLegacy4 =
            Loc.Str("AutoTerrainDesignations.AccesswayModeLegacy4", "Legacy 4", "Accessway mode option for a legacy straight ramp four designation cells wide.");
        public static LocStr AccesswayModeLegacy5 =
            Loc.Str("AutoTerrainDesignations.AccesswayModeLegacy5", "Legacy 5", "Accessway mode option for a legacy straight ramp five designation cells wide.");
        public static LocStr AccesswayModeOffTip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeOffTip", "Disable generated accessways, ramps and access warnings for this tower.", "Tooltip for the OFF accessway mode.");
        public static LocStr AccesswayModeAutoTip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeAutoTip", "Use the largest excavator assigned or pre-assigned to this tower, then the largest excavator present on the map. With no excavators, AUTO behaves as OFF.", "Tooltip for the AUTO accessway mode.");
        public static LocStr AccesswayModeT1Tip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeT1Tip", "Generate routed accessways using T1 excavator pathability.", "Tooltip for the T1 accessway mode.");
        public static LocStr AccesswayModeT2Tip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeT2Tip", "Generate routed accessways using T2 excavator pathability.", "Tooltip for the T2 accessway mode.");
        public static LocStr AccesswayModeT3Tip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeT3Tip", "Generate two-lane routed accessways using T3/Mega excavator pathability.", "Tooltip for the T3 accessway mode.");
        public static LocStr AccesswayModeLegacy3Tip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeLegacy3Tip", "Generate only a legacy straight ramp three designation cells wide, validated for T3/Mega excavators.", "Tooltip for legacy ramp width 3.");
        public static LocStr AccesswayModeLegacy4Tip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeLegacy4Tip", "Generate only a legacy straight ramp four designation cells wide, validated for T3/Mega excavators.", "Tooltip for legacy ramp width 4.");
        public static LocStr AccesswayModeLegacy5Tip =
            Loc.Str("AutoTerrainDesignations.AccesswayModeLegacy5Tip", "Generate only a legacy straight ramp five designation cells wide, validated for T3/Mega excavators.", "Tooltip for legacy ramp width 5.");
        public static LocStr DesigMaxLayersLabel =
            Loc.Str("AutoTerrainDesignations.DesigMaxLayersLabel", "Max layers to excavate", "Label for the max layers setting row.");
        public static LocStr DesigMaxLayersTip =
            Loc.Str("AutoTerrainDesignations.DesigMaxLayersTip", "Maximum layers to excavate from the surface. (\u221e = no limit.)", "Tooltip for the max layers setting.");
        public static LocStr DesigElevLimitLabel =
            Loc.Str("AutoTerrainDesignations.DesigElevLimitLabel", "Absolute depth limit", "Label for the absolute depth limit setting row.");
        public static readonly LocStr TowerSettingsButton =
            Loc.Str("AutoTerrainDesignations.TowerSettingsButton", "Tower settings", "Title and gears tooltip for the mine tower settings.");
        public static readonly LocStr TowerMiningHeading =
            Loc.Str("AutoTerrainDesignations.TowerMiningHeading", "SCANNER LIMITS", "Heading for excavation settings.");
        public static readonly LocStr TowerVehiclesHeading =
            Loc.Str("AutoTerrainDesignations.TowerVehiclesHeading", "VEHICLE BEHAVIORS", "Heading for idle vehicle settings.");
        public static readonly LocStr TowerOverlayHeading =
            Loc.Str("AutoTerrainDesignations.TowerOverlayHeading", "VISUALS", "Heading for tower map overrides.");
        public static readonly LocStr TowerOverlayTip =
            Loc.Str("AutoTerrainDesignations.TowerOverlayTip", "Default follows the world setting. Choices apply to hazards from this tower’s designations, including outside its area. A shared hazard stays visible if any contributing tower shows it.", "Scope of mine tower map overrides.");
        public static readonly LocStr TowerOverlayDefault =
            Loc.Str("AutoTerrainDesignations.TowerOverlayDefault", "Default", "Use the world setting.");
        public static readonly LocStr TowerOverlayYes =
            Loc.Str("AutoTerrainDesignations.TowerOverlayYes", "Yes", "Enable the overlay for this tower.");
        public static readonly LocStr TowerOverlayNo =
            Loc.Str("AutoTerrainDesignations.TowerOverlayNo", "No", "Disable the overlay for this tower.");
        public static LocStr DesigElevLimitTip =
            Loc.Str("AutoTerrainDesignations.DesigElevLimitTip", "Maximum (absolute) excavation depth (-\u221e = no limit.)", "Tooltip for the elevation limit setting.");
        public static LocStr DesigOrePurityLabel =
            Loc.Str("AutoTerrainDesignations.DesigOrePurityLabel", "Ore quality", "Label for the ore quality setting row.");
        public static LocStr DesigOrePurityTip =
            Loc.Str("AutoTerrainDesignations.DesigOrePurityTip",
                "How strictly the scan filters terrain columns for ore quality. This does not predict the material mix excavators will produce.\n" +
                "Off: include all tiles, dig to full depth.\n" +
                "Low: exclude very sparse tiles, trim thin trailing ore at the bottom.\n" +
                "Med: moderate quality \u2014 skip tiles with heavy overburden or little ore.\n" +
                "High: only rich tiles with a clean ore column.\n" +
                "Max: apply the strictest overburden, depth, and ore-density filters.",
                "Tooltip for the ore purity setting.");
        public static LocStr OreQualityValueTooltip =
            Loc.Str("AutoTerrainDesignations.OreQualityValueTooltip", "{0}: minimum ore height {1:0.##} terrain tiles; minimum bottom density {2:P0}; minimum ore purity {3:P0}; minimum component size {4} connected tiles.", "Tooltip for an individual Ore quality slider value. {0} = quality name, {1} = minimum ore height, {2} = minimum bottom density, {3} = minimum ore purity, {4} = minimum component size.");
        public static LocStr OreQualityOff =
            Loc.Str("AutoTerrainDesignations.OreQualityOff", "Off", "Full name for the Off ore quality value.");
        public static LocStr OreQualityLow =
            Loc.Str("AutoTerrainDesignations.OreQualityLow", "Low", "Full name for the Low ore quality value.");
        public static LocStr OreQualityMedium =
            Loc.Str("AutoTerrainDesignations.OreQualityMedium", "Medium", "Full name for the Medium ore quality value.");
        public static LocStr OreQualityHigh =
            Loc.Str("AutoTerrainDesignations.OreQualityHigh", "High", "Full name for the High ore quality value.");
        public static LocStr OreQualityMaximum =
            Loc.Str("AutoTerrainDesignations.OreQualityMaximum", "Maximum", "Full name for the Maximum ore quality value.");
        public static LocStr DesigCorridorClearanceLabel =
            Loc.Str("AutoTerrainDesignations.DesigCorridorClearanceLabel", "Corridor clearance", "Label for the corridor clearance setting row.");
        public static LocStr DesigCorridorClearanceTip =
            Loc.Str("AutoTerrainDesignations.DesigCorridorClearanceTip",
                "Minimum corridor width for connecting ore regions and enforcing passability.\n" +
                "0 = disabled (regions left separate, no corridors or hole-filling).\n" +
                "1 = 1-tile corridors (small and medium vehicles).\n" +
                "2 = 2-tile corridors (mega vehicles).\n",
                "Tooltip for the corridor clearance setting.");
        public static LocStr DesigScanningFilterLabel =
            Loc.Str("AutoTerrainDesignations.DesigScanningFilterLabel", "Scanning filter:", "Label for the scanning filter ore picker row.");
        public static LocStr DesigScanningFilterTip =
            Loc.Str("AutoTerrainDesignations.DesigScanningFilterTip", "Mixed mined material scans for useful products even when designations already exist. None plans accessways to existing work, a planned Mine Tower or, with Global Pathfinder enabled, a distant empty area. Select an individual product to scan for it.", "Tooltip for the scanning filter ore picker.");

        // ------------------------------------------------------------------ //
        // Mod settings window
        // ------------------------------------------------------------------ //
        public static LocStr SettingsModName =
            Loc.Str("AutoTerrainDesignations.SettingsModName", "Auto Terrain Designations", "Mod name in the shared Mod Settings window.");
        public static readonly LocStr SettingsTabPlayer =
            Loc.Str("AutoTerrainDesignations.SettingsTabPlayer", "Player", "ATD preference controls.");
        public static readonly LocStr CloudSync =
            Loc.Str("AutoTerrainDesignations.CloudSync", "Sync via Steam Cloud", "Local toggle under Player preferences.");
        public static readonly LocStr CloudSyncTip =
            Loc.Str("AutoTerrainDesignations.CloudSyncTip", "Sync personal settings and new world defaults across PCs. Diagnostics and performance limits stay local. ATD shares one file with AFD and BDT. At the Cloud file limit, an older save may become local only. Turning sync back on takes effect at the next world load.", "Tooltip for ATD's local Steam Cloud toggle.");
        public static readonly LocStr SettingsFactoryReset =
            Loc.Str("AutoTerrainDesignations.SettingsFactoryReset", "Reset to factory value", "ATD preference controls.");
        public static readonly LocStr SettingsResetGroup =
            Loc.Str("AutoTerrainDesignations.SettingsResetGroup", "Reset this tab", "ATD preference controls.");
        public static readonly LocStr SettingsConfirmReset =
            Loc.Str("AutoTerrainDesignations.SettingsConfirmReset", "Confirm reset", "ATD preference controls.");
        public static readonly LocStr SettingsCancelReset =
            Loc.Str("AutoTerrainDesignations.SettingsCancelReset", "Cancel", "ATD preference controls.");
        public static readonly LocStr SettingsFutureWorlds =
            Loc.Str("AutoTerrainDesignations.SettingsFutureWorlds", "Defaults for new worlds", "ATD preference controls.");
        public static readonly LocStr SettingsCurrentWorld =
            Loc.Str("AutoTerrainDesignations.SettingsCurrentWorld", "Rules and tower defaults for this world", "ATD preference controls.");
        public static readonly LocStr SettingsSaveColors =
            Loc.Str("AutoTerrainDesignations.SettingsSaveColors", "Save colors", "ATD preference controls.");
        public static LocStr SettingsTabDefaults =
            Loc.Str("AutoTerrainDesignations.SettingsTabDefaults", "Defaults", "Settings tab title for ATD defaults.");
        public static LocStr SettingsTabWorldSettings =
            Loc.Str("AutoTerrainDesignations.SettingsTabWorldSettings", "This World", "Settings tab title for ATD world settings.");
        public static LocStr SettingsTabOreQuality =
            Loc.Str("AutoTerrainDesignations.SettingsTabOreQuality", "Ore quality", "Settings tab title for ATD ore quality settings.");
        public static LocStr SettingsHeadingMiningDefaults =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingMiningDefaults", "Mine control tower defaults", "Settings section heading for mine control tower defaults.");
        public static LocStr SettingsHeadingPanelDefaults =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingPanelDefaults", "Panel defaults", "Settings section heading for panel defaults.");
        public static LocStr SettingsHeadingDesignations =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingDesignations", "Designations", "Settings section heading for designation behavior.");
        public static LocStr SettingsHeadingScanPerformance =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingScanPerformance", "Scan performance", "Settings section heading for scan performance.");
        public static LocStr SettingsHeadingPerformance =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingPerformance", "PERFORMANCE", "Settings section heading for world performance settings.");
        public static LocStr SettingsHeadingKeyboardShortcuts =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingKeyboardShortcuts", "Keyboard shortcuts", "Settings section heading for keyboard shortcuts.");
        public static LocStr SettingsHeadingNotifications =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingNotifications", "Notifications", "Settings section heading for notification settings.");
        public static LocStr SettingsHeadingExperimentalAccess =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingExperimentalAccess", "Accessways", "Settings section heading for accessway settings.");
        public static LocStr SettingsHeadingWorldSafety =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingWorldSafety", "Terrain safety", "Settings section heading for world terrain-safety settings.");
        public static readonly LocStr SettingsHeadingMiningVisualization =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingMiningVisualization", "Terrain disturbance", "Settings for predicted terrain changes near designations.");
        public static readonly LocStr SettingsMiningHazardOverlayLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMiningHazardOverlayLabel", "Show predicted collapse", "Toggle for the cut layer.");
        public static readonly LocStr SettingsMiningHazardOverlayTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMiningHazardOverlayTooltip", "When terrain designations are visible, black and yellow stripes mark where ground may collapse during mining or leveling. Enable both layers to see conflicts in red and yellow.", "Tooltip for the cut layer.");
        public static readonly LocStr SettingsDumpingHazardOverlayLabel =
            Loc.Str("AutoTerrainDesignations.SettingsDumpingHazardOverlayLabel", "Show predicted dumping spread", "Toggle for the fill layer.");
        public static readonly LocStr SettingsHazardFenceLabel =
            Loc.Str("AutoTerrainDesignations.SettingsHazardFenceLabel", "Show hazard fence", "World setting for warning posts and tape.");
        public static readonly LocStr SettingsHazardFenceTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsHazardFenceTooltip", "Place warning posts and tape around predicted collapse and dumping spread. The fence remains visible when terrain designations are hidden.", "Tooltip for the independent hazard fence.");
        public static readonly LocStr SettingsDumpingHazardOverlayTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsDumpingHazardOverlayTooltip", "When terrain designations are visible, brown and yellow stripes mark where dumped material may spread during dumping or leveling. Enable both layers to see conflicts in red and yellow.", "Tooltip for the fill layer.");
        public static LocStr SettingsHeadingVanillaIssueCorrection =
            Loc.Str("AutoTerrainDesignations.SettingsHeadingVanillaIssueCorrection", "Vanilla fixes", "Settings section heading for fixes to known vanilla terrain-generation issues.");
        public static LocStr SettingsFilterOreSpikesLabel =
            Loc.Str("AutoTerrainDesignations.SettingsFilterOreSpikesLabel", "Filter ore spikes", "World setting label for filtering anomalously deep vanilla ore spikes.");
        public static LocStr SettingsFilterOreSpikesTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsFilterOreSpikesTooltip", "Ignore isolated ultra-thin ore spikes that extend far below the surrounding deposit when creating Mining Designations. This correction runs before Ore quality and bottom flattening. Raw terrain and existing designations are unchanged.", "World setting tooltip for filtering anomalously deep vanilla ore spikes.");
        public static LocStr SettingsAvoidOceanLabel =
            Loc.Str("AutoTerrainDesignations.SettingsAvoidOceanLabel", "Avoid ocean", "World safety setting label for ocean avoidance.");
        public static LocStr SettingsAvoidOceanTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsAvoidOceanTooltip", "Avoid ocean in generated accessways and mining plans in this world. Mining cells that overlap ocean are excluded. Projected cutting below sea level is also avoided; dumping into ocean remains allowed. Turn this off to allow risky shoreline work.", "World safety setting tooltip for ocean avoidance.");
        public static LocStr SettingsAvoidBuildingsLabel =
            Loc.Str("AutoTerrainDesignations.SettingsAvoidBuildingsLabel", "Avoid buildings", "World safety setting label for building avoidance.");
        public static LocStr SettingsAvoidBuildingsTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsAvoidBuildingsTooltip", "Avoid buildings in generated accessways and mining plans in this world. Mining cells that overlap a building or its safety perimeter are excluded. Projected terrain disturbance near buildings is also avoided.", "World safety setting tooltip for building avoidance.");
        public static readonly LocStr SettingsHybridAccessLabel =
            Loc.Str("AutoTerrainDesignations.SettingsHybridAccessLabel", "Hybrid access search (experimental)", "Toggle for interactive access route review.");
        public static readonly LocStr SettingsHybridAccessTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsHybridAccessTooltip", "Preview narrow and wide routes in Create Designations, including AUTO. Accept early or cancel while ATD refines the route. The best route is applied automatically when the search ends. Requires Use worker thread in This World. Automatic farming is unchanged.", "Per-world setting for the background corridor search.");
        public static readonly LocStr SettingsGlobalPathfinderLabel =
            Loc.Str("AutoTerrainDesignations.SettingsGlobalPathfinderLabel", "Global Pathfinder (experimental)", "World setting for long-distance Mine Tower accessways.");
        public static readonly LocStr SettingsGlobalPathfinderTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsGlobalPathfinderTooltip", "Draw an area away from the Mine Tower with no terrain work or tower ghosts in it. Set the scanning filter to None and click Create Designations. Vehicles can cross drivable tree planting areas. ATD can place terrain work outside the tower area.", "Opt-in access search between a tower and a distant destination area.");
        public static readonly LocStr GlobalAccessLegend =
            Loc.Str("AutoTerrainDesignations.GlobalAccessLegend", "Gold · Coarse route     Purple · Work search boundary", "Legend while Global Pathfinder refines the preliminary route.");
        public static readonly LocStr HybridAccessStage =
            Loc.Str("AutoTerrainDesignations.HybridAccessStage", "{0} \u00b7 Auto-accepts when finished", "Route preview. {0} is the active search stage.");
        public static readonly LocStr AccessGuidedSearch =
            Loc.Str("AutoTerrainDesignations.AccessGuidedSearch", "Guided search", "Access search in a suggested corridor.");
        public static readonly LocStr AccessWiderSearch =
            Loc.Str("AutoTerrainDesignations.AccessWiderSearch", "Wider guided search", "Access search in a wider suggested corridor.");
        public static readonly LocStr AccessLocalRefinement =
            Loc.Str("AutoTerrainDesignations.AccessLocalRefinement", "Local refinement", "Trying cheaper changes along the current access route.");
        public static readonly LocStr AccessFullAStar =
            Loc.Str("AutoTerrainDesignations.AccessFullAStar", "Full search (A*)", "Unrestricted access search using A*.");
        public static readonly LocStr AccessFullDijkstra =
            Loc.Str("AutoTerrainDesignations.AccessFullDijkstra", "Full search (Dijkstra)", "Unrestricted access search with the heuristic disabled.");
        public static readonly LocStr HybridAccessStats =
            Loc.Str("AutoTerrainDesignations.HybridAccessStats", "Cost {0:N0}   Travel {1:N0}   Landscaping {2:N0}", "Preview totals. {0} total route cost, {1} travel cost, {2} weighted work.");
        public static readonly LocStr HybridAccessLegend =
            Loc.Str("AutoTerrainDesignations.HybridAccessLegend", "The cyan line follows the route. Yellow squares mark proposed terrain work and cleanup. Total cost also includes fixed charges.", "Legend and cost details for the access preview.");
        public static readonly LocStr HybridAccessAccept =
            Loc.Str("AutoTerrainDesignations.HybridAccessAccept", "Accept route", "Stop refinement and place the displayed access plan.");
        public static readonly LocStr HybridAccessCancel =
            Loc.Str("AutoTerrainDesignations.HybridAccessCancel", "Cancel search", "Discard the preview and stop this access request.");
        public static LocStr SettingsUseWorkerThreadLabel =
            Loc.Str("AutoTerrainDesignations.SettingsUseWorkerThreadLabel", "Use worker thread", "World performance setting label for dedicated worker-thread execution.");
        public static LocStr SettingsUseWorkerThreadTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsUseWorkerThreadTooltip", "Use a background thread for access and mining planning. Enabled by default. Turn off for compatibility troubleshooting; planning then runs on the game thread and may cause pauses, especially in large mines. Applies to new planning requests.", "World performance setting tooltip for dedicated worker-thread execution.");
        public static LocStr SettingsReduceOversizedAreasLabel =
            Loc.Str("AutoTerrainDesignations.SettingsReduceOversizedAreasLabel", "Reduce oversized areas", "World performance setting label for reduced access snapshots.");
        public static LocStr SettingsReduceOversizedAreasTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsReduceOversizedAreasTooltip", "When the full access snapshot is too large for the memory ceiling, try one smaller geometry-only corridor around the current starts and goals. This aims to find some route; it may differ from a full-area route, and failure does not prove that no route exists.", "World performance setting tooltip for reduced access snapshots.");
        public static LocStr SettingsHarvestDisruptedTreesLabel =
            Loc.Str("AutoTerrainDesignations.SettingsHarvestDisruptedTreesLabel", "Harvest disrupted trees", "World safety setting label for disrupted-tree harvesting.");
        public static LocStr SettingsHarvestDisruptedTreesTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsHarvestDisruptedTreesTooltip", "Mark trees in finalized accessway and mining-designation disturbance zones for harvest. When disabled, ATD creates no tree harvest orders. Harvest orders placed by ATD are removed by either Clear action; unrelated player harvest orders are preserved.", "World safety setting tooltip for disrupted-tree harvesting.");
        public static LocStr SettingsAllowDigToRemoveDebrisLabel =
            Loc.Str("AutoTerrainDesignations.SettingsAllowDigToRemoveDebrisLabel", "Landscape to remove debris", "World safety setting label for terrain-altering debris removal.");
        public static LocStr SettingsAllowDigToRemoveDebrisTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsAllowDigToRemoveDebrisTooltip", "Allow debris removal to make the smallest workable terrain change when a prop cannot be excavated without landscaping. When disabled, the removal request fails and the requesting workflow is notified.", "World safety setting tooltip for terrain-altering debris removal.");
        public static LocStr SettingsQuickRemoveDebrisLabel =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisLabel", "Quick remove debris", "Accessway setting label for Quick Remove policy.");
        public static LocStr SettingsQuickRemoveDebrisTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisTooltip", "Controls when ATD uses the game's Quick remove action for routed accessway debris. Quick remove spends Unity only when the game is unpaused. This policy does not apply to the mine-tower Clear debris button.", "Accessway setting tooltip explaining that Quick remove costs Unity only while unpaused.");
        public static LocStr SettingsQuickRemoveDebrisAlways =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisAlways", "Always", "Quick Remove policy value.");
        public static LocStr SettingsQuickRemoveDebrisAlwaysTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisAlwaysTooltip", "Use Quick remove for all accessway debris except props that the planned dumping designation will sufficiently bury. This speeds up landscaping but spends Unity.", "Tooltip for Always Quick remove policy.");
        public static LocStr SettingsQuickRemoveDebrisRestrictive =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisRestrictive", "Restrictive", "Quick Remove policy value.");
        public static LocStr SettingsQuickRemoveDebrisRestrictiveTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisRestrictiveTooltip", "Prefer normal excavation but use Quick remove when excavation cannot guarantee post-work pathability.", "Tooltip for Restrictive Quick Remove policy.");
        public static LocStr SettingsQuickRemoveDebrisNever =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisNever", "Never", "Quick Remove policy value.");
        public static LocStr SettingsQuickRemoveDebrisNeverTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsQuickRemoveDebrisNeverTooltip", "Never spend Unity on Quick remove for accessway debris. Removal relies on excavation and the Landscape to remove debris setting, and may need the player to provide Quick remove assistance.", "Tooltip for Never Quick Remove policy.");
        public static LocStr SettingsSafetyPolicyLabel =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyLabel", "Safety policy", "World safety policy setting label.");
        public static LocStr SettingsAllowRampsOutsideTowerAreasLabel =
            Loc.Str("AutoTerrainDesignations.SettingsAllowRampsOutsideTowerAreasLabel", "Allow ramps outside tower areas", "World setting label for bounded out-of-area accessway fallback.");
        public static LocStr SettingsAllowRampsOutsideTowerAreasTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsAllowRampsOutsideTowerAreasTooltip", "If an accessway search exhausts the available routes inside a tower area, retry within 16 tiles beyond its boundary. This fallback applies to both narrow and T3/Mega accessways, does not run after a timeout or other search interruption, and may trigger the game's normal outside-area alarm. Default: enabled.", "Tooltip for bounded out-of-area accessway fallback.");
        public static LocStr SettingsSafetyPolicyTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyTooltip", "Controls how cautiously ATD predicts landslides and how much distance it keeps from protected oceans and buildings. Higher policies reserve more space; lower policies allow terrain work closer to hazards. Default: BAL.", "World safety policy setting tooltip.");
        public static LocStr SettingsSafetyPolicyValueTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyValueTooltip", "{0}: landslide predictor slope factor {1}; protected-area buffer {2} tiles.", "Tooltip for an individual World safety policy slider value. {0} = policy, {1} = landslide predictor slope factor, {2} = protected-area buffer in tiles.");
        public static LocStr SettingsSafetyPolicyMinimum =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyMinimum", "Minimum", "Full name for the Minimum safety policy value.");
        public static LocStr SettingsSafetyPolicyLow =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyLow", "Low", "Full name for the Low safety policy value.");
        public static LocStr SettingsSafetyPolicyBalanced =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyBalanced", "Balanced", "Full name for the Balanced safety policy value.");
        public static LocStr SettingsSafetyPolicyHigh =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyHigh", "High", "Full name for the High safety policy value.");
        public static LocStr SettingsSafetyPolicyMaximum =
            Loc.Str("AutoTerrainDesignations.SettingsSafetyPolicyMaximum", "Maximum", "Full name for the Maximum safety policy value.");
        public static LocStr SettingsTabPathfinder =
            Loc.Str("AutoTerrainDesignations.SettingsTabPathfinder", "Pathfinder", "Settings tab title for ATD accessway settings.");
        public static LocStr SettingsPathfinderCostsHeading =
            Loc.Str("AutoTerrainDesignations.SettingsPathfinderCostsHeading", "Route costs", "Pathfinder cost settings heading.");
        public static LocStr SettingsTerrainDesignationCostLabel =
            Loc.Str("AutoTerrainDesignations.SettingsTerrainDesignationCostLabel", "Terrain designation cost", "Pathfinder cost setting label for generated terrain designations.");
        public static LocStr SettingsTerrainDesignationCostTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsTerrainDesignationCostTooltip", "Fixed cost charged for every generated terrain designation. Higher values favor fewer terrain designations, even when that increases travel distance and total landscaping cost.", "Pathfinder cost setting tooltip for generated terrain designations.");
        public static LocStr SettingsDirectTerrainWorkWeightLabel =
            Loc.Str("AutoTerrainDesignations.SettingsDirectTerrainWorkWeightLabel", "Direct terrain-work weight", "Pathfinder cost setting label for direct terrain work.");
        public static LocStr SettingsDirectTerrainWorkWeightTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsDirectTerrainWorkWeightTooltip", "Weight applied to digging or dumping terrain directly above or below generated terrain designations.", "Pathfinder cost setting tooltip for direct terrain work.");
        public static LocStr SettingsSideRayWorkWeightLabel =
            Loc.Str("AutoTerrainDesignations.SettingsSideRayWorkWeightLabel", "Side-ray work weight", "Pathfinder cost setting label for lateral and turn-corner landscaping rays.");
        public static LocStr SettingsSideRayWorkWeightTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsSideRayWorkWeightTooltip", "Weight applied to lateral and turn-corner landscaping rays.", "Pathfinder cost setting tooltip for lateral and turn-corner landscaping rays.");
        public static LocStr SettingsCandidateRayMaxDistanceLabel =
            Loc.Str("AutoTerrainDesignations.SettingsCandidateRayMaxDistanceLabel", "Candidate ray max distance", "Pathfinder setting label for candidate ray maximum distance.");
        public static LocStr SettingsCandidateRayMaxDistanceTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsCandidateRayMaxDistanceTooltip", "Maximum candidate ray trace distance. Higher values protect and price very large side wedges but cost more search time. Default: 16.", "Pathfinder setting tooltip for candidate ray maximum distance.");
        public static LocStr SettingsPathfinderLimitsHeading =
            Loc.Str("AutoTerrainDesignations.SettingsPathfinderLimitsHeading", "Search limits", "Pathfinder search-limit settings heading.");
        public static LocStr SettingsMaximumVisitedNodesLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMaximumVisitedNodesLabel", "Maximum visited nodes", "Pathfinder setting label for the maximum number of states examined.");
        public static LocStr SettingsMaximumVisitedNodesTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMaximumVisitedNodesTooltip", "Maximum states examined. Higher values can solve harder routes but use more time and memory.", "Pathfinder setting tooltip for the maximum number of states examined.");
        public static LocStr SettingsSearchTimeoutLabel =
            Loc.Str("AutoTerrainDesignations.SettingsSearchTimeoutLabel", "Search timeout (seconds)", "Pathfinder setting label for the per-search wall-clock timeout.");
        public static LocStr SettingsSearchTimeoutTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsSearchTimeoutTooltip", "Maximum wall-clock time for one accessway search.", "Pathfinder setting tooltip for the per-search wall-clock timeout.");
        public static LocStr SettingsFrameBudgetLabel =
            Loc.Str("AutoTerrainDesignations.SettingsFrameBudgetLabel", "Frame budget (ms)", "Pathfinder setting label for the per-frame work budget.");
        public static LocStr SettingsFrameBudgetTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsFrameBudgetTooltip", "Approximate search work budget per game frame. Higher values finish sooner but cause longer stalls.", "Pathfinder setting tooltip for the per-frame work budget.");
        public static LocStr SettingsRayMaximumCostLabel =
            Loc.Str("AutoTerrainDesignations.SettingsRayMaximumCostLabel", "Maximum cost per ray", "Pathfinder setting label for ray cost cap.");
        public static LocStr SettingsRayMaximumCostTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsRayMaximumCostTooltip", "Caps the landscaping cost contributed by one unresolved ray.", "Pathfinder setting tooltip for ray cost cap.");
        public static LocStr SettingsUnresolvedRayPenaltyLabel =
            Loc.Str("AutoTerrainDesignations.SettingsUnresolvedRayPenaltyLabel", "Unresolved-ray penalty", "Pathfinder setting label for unresolved ray penalty.");
        public static LocStr SettingsUnresolvedRayPenaltyTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsUnresolvedRayPenaltyTooltip", "Penalty when a ray does not meet terrain inside its trace range.", "Pathfinder setting tooltip for unresolved ray penalty.");
        public static LocStr SettingsSuppressLegacyRampsLabel =
            Loc.Str("AutoTerrainDesignations.SettingsSuppressLegacyRampsLabel", "Suppress legacy ramps", "Settings toggle label for suppressing legacy access ramps.");
        public static LocStr SettingsSuppressLegacyRampsTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsSuppressLegacyRampsTooltip", "Disable the legacy straight-ramp generator so routed accessway results and failures can be tested directly. Leave off for normal fallback behavior.", "Tooltip for suppressing legacy access ramps.");
        public static LocStr SettingsAccessLandscapingCostScaleLabel =
            Loc.Str("AutoTerrainDesignations.SettingsAccessLandscapingCostScaleLabel", "Landscaping cost vs. distance", "Settings row label for access landscaping cost scale.");
        public static LocStr SettingsAccessLandscapingCostScaleTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsAccessLandscapingCostScaleTooltip", "Tile-distance cost assigned to one unit of landscaping cost. One landscaping-cost unit is equivalent to dumping or digging one unit of rock. Range: 0-100; default: 1. A higher value promotes routes with less terraforming.", "Tooltip for access landscaping cost distance scale.");
        public static LocStr SettingsAccessPropCleanupLandscapingCostLabel =
            Loc.Str("AutoTerrainDesignations.SettingsAccessPropCleanupLandscapingCostLabel", "Prop cleanup landscaping cost", "Settings row label for access prop cleanup cost.");
        public static LocStr SettingsAccessPropCleanupLandscapingCostTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsAccessPropCleanupLandscapingCostTooltip", "Landscaping cost charged once per prop cleanup origin used by access search. One unit equals one dumped or dug rock unit; default 8 reflects observed excavator cleanup effort. Higher values make cleanup routes less attractive.", "Tooltip for access prop cleanup cost.");
        public static LocStr SettingsAccessLandslideRunLabel =
            Loc.Str("AutoTerrainDesignations.SettingsAccessLandslideRunLabel", "Landslide protection slope factor", "Settings row label for the landslide envelope scale.");
        public static LocStr SettingsAccessLandslideRunTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsAccessLandslideRunTooltip", "Horizontal exclusion distance per vertical terrain level. 1 translates to a 45-degree slope; higher values widen the exclusion zone (use in e.g. pure sand), while lower values narrow it. Range: 0.05-2; default: 1.", "Tooltip for access landslide run setting.");
        public static LocStr SettingsMaxSlopeLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMaxSlopeLabel", "Max slope", "Settings row label for maximum designation slope.");
        public static LocStr SettingsMaxSlopeTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMaxSlopeTooltip", "Maximum allowed height difference between adjacent designation corners. Range: 1-3.", "Tooltip for maximum designation slope setting.");
        public static LocStr SettingsBottomFlatteningLabel =
            Loc.Str("AutoTerrainDesignations.SettingsBottomFlatteningLabel", "Bottom flattening", "Settings row label for bottom flattening.");
        public static LocStr SettingsBottomFlatteningTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsBottomFlatteningTooltip", "At 0, smoothing is off. Levels 1–9 smooth local bumps while following the ore body. At 10, each connected area is leveled at its deepest target.", "Tooltip for bottom flattening setting.");
        public static readonly LocStr SettingsBatchSizeLabel =
            Loc.Str("AutoTerrainDesignations.SettingsBatchSizeLabel", "Debris requests per frame", "Settings row for the Remove Debris action.");
        public static readonly LocStr SettingsBatchSizeTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsBatchSizeTooltip", "How many requests Remove Debris queues per frame while the game is running (1–200). Pausing removes this limit.", "Tooltip for manual debris removal on a Mine Tower.");
        public static LocStr SettingsMiningPanelCollapsedLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMiningPanelCollapsedLabel", "Mining panel collapsed", "Settings toggle label for default mining panel collapsed state.");
        public static LocStr SettingsMiningPanelCollapsedTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMiningPanelCollapsedTooltip", "Whether the Mining designations panel starts collapsed by default.", "Tooltip for default mining panel collapsed state.");
        public static LocStr SettingsOrePanelCollapsedLabel =
            Loc.Str("AutoTerrainDesignations.SettingsOrePanelCollapsedLabel", "Ore panel collapsed", "Settings toggle label for default ore panel collapsed state.");
        public static LocStr SettingsOrePanelCollapsedTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsOrePanelCollapsedTooltip", "Whether the Ore composition panel starts collapsed by default.", "Tooltip for default ore panel collapsed state.");
        public static LocStr SettingsSlopeChevronsLabel =
            Loc.Str("AutoTerrainDesignations.SettingsSlopeChevronsLabel", "Show uphill arrows", "Player setting for sloped terrain designations.");
        public static LocStr SettingsSlopeChevronsTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsSlopeChevronsTooltip", "Show small chevrons pointing uphill on sloped mining, dumping and leveling designations, including placement previews.", "The arrows point toward the higher planned edge.");
        public static LocStr SettingsExcavatorNotificationsLabel =
            Loc.Str("AutoTerrainDesignations.SettingsExcavatorNotificationsLabel", "Excavator completion notifications", "Settings toggle label for excavator completion notifications.");
        public static LocStr SettingsExcavatorNotificationsTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsExcavatorNotificationsTooltip", "Whether ATD shows a green notification when any vehicle depot completes an unassigned (free) excavator.", "Tooltip for excavator completion notifications.");
        public static LocStr SettingsRampNotificationsLabel =
            Loc.Str("AutoTerrainDesignations.SettingsRampNotificationsLabel", "Ramp warning notifications", "Settings toggle label for ramp warning notifications.");
        public static LocStr SettingsRampNotificationsTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsRampNotificationsTooltip", "Show blocked designation clusters and access planning errors. Click the alert to cycle through blocked clusters.", "Tooltip for ramp warning notifications.");
        public static LocStr SettingsMinOreHeightLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMinOreHeightLabel", "Minimum ore height", "Settings row label for minimum ore height threshold.");
        public static LocStr SettingsMinOreHeightTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMinOreHeightTooltip", "Minimum ore thickness in terrain tiles for this quality level.", "Tooltip for minimum ore height threshold.");
        public static LocStr SettingsMinBottomDensityLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMinBottomDensityLabel", "Minimum bottom density", "Settings row label for minimum bottom density threshold.");
        public static LocStr SettingsMinBottomDensityTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMinBottomDensityTooltip", "Minimum ore density from the previous ore bottom to this ore bottom. Clamped from 0 to 1.", "Tooltip for minimum bottom density threshold.");
        public static LocStr SettingsMinOrePurityLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMinOrePurityLabel", "Minimum ore purity", "Settings row label for minimum ore purity threshold.");
        public static LocStr SettingsMinOrePurityTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMinOrePurityTooltip", "Minimum ore-to-column ratio for this quality level. Clamped from 0 to 1.", "Tooltip for minimum ore purity threshold.");
        public static LocStr SettingsMinComponentSizeLabel =
            Loc.Str("AutoTerrainDesignations.SettingsMinComponentSizeLabel", "Minimum component size", "Settings row label for minimum component size threshold.");
        public static LocStr SettingsMinComponentSizeTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsMinComponentSizeTooltip", "Minimum connected designation tile count for a cluster to survive the isolation filter.", "Tooltip for minimum component size threshold.");
        public static LocStr SettingsCornerModeLabel =
            Loc.Str("AutoTerrainDesignations.SettingsCornerModeLabel", "Corner designations mode", "Settings row label for corner designations mode shortcut.");
        public static LocStr SettingsCornerModeTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsCornerModeTooltip", "Key used to enter and toggle corner designation mode while a terrain designation tool is active.", "Tooltip for corner designations mode shortcut.");
        public static LocStr SettingsCornerModeInvalidTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsCornerModeInvalidTooltip", "Use a single key such as K, 1, F1, Space, or Escape.", "Validation error tooltip for corner designations mode shortcut.");
        public static LocStr SettingsApplied =
            Loc.Str("AutoTerrainDesignations.SettingsApplied", "Applied", "Status message after applying a setting.");
        public static LocStr SettingsInvalidKey =
            Loc.Str("AutoTerrainDesignations.SettingsInvalidKey", "Invalid key", "Status message for an invalid shortcut key.");
        public static LocStr SettingsSaveAsGlobal =
            Loc.Str("AutoTerrainDesignations.SettingsSaveAsGlobal", "Use for new worlds", "Button label for saving settings as config default.");
        public static LocStr SettingsSaveAsGlobalTooltip =
            Loc.Str("AutoTerrainDesignations.SettingsSaveAsGlobalTooltip", "Copy this world’s rules and tower defaults to future worlds. Free excavation stays specific to this world.", "Tooltip for saving settings as config default.");
        public static LocStr SettingsRestoreDefaults =
            Loc.Str("AutoTerrainDesignations.SettingsRestoreDefaults", "Restore new-world defaults", "Button label for restoring default settings.");
        public static LocStr SettingsSavedToFile =
            Loc.Str("AutoTerrainDesignations.SettingsSavedToFile", "Preferences saved.", "Status message after settings are saved.");
        public static LocStr SettingsSaveFailed =
            Loc.Str("AutoTerrainDesignations.SettingsSaveFailed", "Save failed. Check the log.", "Status message after settings save fails.");

        // ------------------------------------------------------------------ //
        // Ore composition panel
        // ------------------------------------------------------------------ //
        public static LocStr OreSlides =
            Loc.Str("AutoTerrainDesignations.OreSlides", "Include landslides", "Ore composition forecast.");
        public static LocStr OreSlidesTip =
            Loc.Str("AutoTerrainDesignations.OreSlidesTip", "Include material projected to slide into the excavation, even from outside the managed area. Each tower is estimated independently. Overlapping forecasts can count the same material.", "Ore composition forecast.");
        public static LocStr OreScanning =
            Loc.Str("AutoTerrainDesignations.OreScanning", "Scanning…", "Ore composition forecast.");
        public static LocStr OreCalculating =
            Loc.Str("AutoTerrainDesignations.OreCalculating", "Calculating composition…", "Ore composition forecast.");
        public static readonly LocStr OreEstimate =
            Loc.Str("AutoTerrainDesignations.OreEstimate", "Rough estimate…", "Temporary ore composition title while only the center of each designation has been sampled.");
        public static readonly LocStr OreDirectOnly =
            Loc.Str("AutoTerrainDesignations.OreDirectOnly", "Direct cut only…", "Temporary ore composition title while landslides are being estimated.");
        public static LocStr OreFailed =
            Loc.Str("AutoTerrainDesignations.OreFailed", "Composition unavailable. Try refreshing.", "Ore composition forecast.");
        public static LocStr OreTotal =
            Loc.Str("AutoTerrainDesignations.OreTotal", "Total estimated excavation rate: {0}", "Ore composition forecast.");
        public static LocStr OreMissing =
            Loc.Str("AutoTerrainDesignations.OreMissing", "Warning — unsupported excavators excluded: {0}", "Ore composition forecast.");
        public static LocStr OreRateTip =
            Loc.Str("AutoTerrainDesignations.OreRateTip", "Estimated units per minute from assigned excavators. Assumes sufficient hauling and sorting capacity. Trucks that hold a whole number of buckets reduce extra unloading. Mining priority does not affect the estimate.", "Ore composition forecast.");
        public static LocStr OreTitle =
            Loc.Str("AutoTerrainDesignations.OreTitle", "Ore composition", "Title of the ore composition inspector panel.");
        public static LocStr OreDescription =
            Loc.Str("AutoTerrainDesignations.OreDescription", "Estimated material remaining in this tower's mining designations and their estimated extraction rates.", "Tooltip on the ore composition panel title.");
        public static LocStr OrePromptScan =
            Loc.Str("AutoTerrainDesignations.OrePromptScan", "Press \u21ba to scan ore composition.", "Prompt shown before a scan is run.");
        public static LocStr OreScanTip =
            Loc.Str("AutoTerrainDesignations.OreScanTip", "Rescan ore composition", "Tooltip on the scan/refresh button in the ore composition panel.");
        public static LocStr OreNoTower =
            Loc.Str("AutoTerrainDesignations.OreNoTower", "No tower selected.", "Message shown when no tower is selected in the ore panel.");
        public static LocStr OreNoMinableDesig =
            Loc.Str("AutoTerrainDesignations.OreNoMinableDesig", "No minable designations found.", "Message shown when the scan finds no minable designations.");
        public static LocStr OrePrioritySelectedTipFmt =
            Loc.Str("AutoTerrainDesignations.OrePrioritySelectedTipFmt", "Tower mining priority set to {0}. Click to unset.", "Tooltip on a priority button when that product is already prioritized. {0} = colored product name.");
        public static LocStr OrePrioritySetTipFmt =
            Loc.Str("AutoTerrainDesignations.OrePrioritySetTipFmt", "Set tower mining priority to {0}.", "Tooltip on a priority button. {0} = colored product name.");

        public static readonly LocStr OreSorterMove =
            Loc.Str("AutoTerrainDesignations.OreSorterMove", "Move", "Action when dropping a product on another ore sorter output.");
        public static readonly LocStr OreSorterCopy =
            Loc.Str("AutoTerrainDesignations.OreSorterCopy", "Copy", "Action when holding Ctrl to assign a product to another ore sorter output as well.");
        public static LocStr OreSorterAssignedTrucksEnforceTip =
            Loc.Str(
                "AutoTerrainDesignations.OreSorterAssignedTrucksEnforceTip",
                "Only the assigned trucks (and trucks assigned to participating mine towers) will be allowed to collect or deliver cargo here.",
                "Tooltip for the ore sorting plant assigned-trucks-only toggle.");

        // ------------------------------------------------------------------ //
        // Farmland designations
        // ------------------------------------------------------------------ //
        internal static readonly LocStr FarmlandToolTitle = Loc.Str(
            "AutoTerrainDesignations.FarmlandTool", "Farmland designations",
            "Name of the Farmland tool in the toolbar, tower inspector and research unlock list.");
        internal static readonly LocStr FarmlandResearchDescription = Loc.Str(
            "AutoTerrainDesignations.FarmlandToolResearchDescription",
            "Mark a flat area at your chosen height. A mine control tower prepares the ground and fills it with farmable soil.",
            "Tooltip for the Farmland designations unlock in Terrain Leveling research.");
        internal static readonly LocStr FarmlandColors = Loc.Str(
            "AutoTerrainDesignations.FarmlandColors", "Farmland colors", "Label for the live farmland designation color picker.");
        internal static readonly LocStr PendingFarmlandColor = Loc.Str(
            "AutoTerrainDesignations.PendingFarmlandColor", "Pending farmland", "Color for farmland intent that still needs work.");
        internal static readonly LocStr ReadyFarmlandColor = Loc.Str(
            "AutoTerrainDesignations.ReadyFarmlandColor", "Ready farmland", "Color for farmland intent that is ready to build on.");
        internal static readonly LocStr FarmlandFootprintConflict = Loc.Str(
            "AutoTerrainDesignations.FarmlandFootprintConflict", "The farm footprint overlaps a building or conflicts with painted farmland.",
            "Farm placement error when its footprint is incompatible with the world or current farmland.");
        internal static readonly LocStr FarmlandSiteOccupied = Loc.Str(
            "AutoTerrainDesignations.FarmlandSiteOccupied", "A building now occupies the farm site.",
            "Deferred farm placement failed after a building occupied its site.");
        internal static readonly LocStr FarmlandPlacementUnconfirmed = Loc.Str(
            "AutoTerrainDesignations.FarmlandPlacementUnconfirmed", "The game did not confirm placement.",
            "Deferred farm placement failed because the game did not confirm the command.");
        internal static readonly LocStr FarmlandPlacementFailed = Loc.Str(
            "AutoTerrainDesignations.FarmlandPlacementFailed", "Farm placement cancelled",
            "Title of a toast when a deferred farm can no longer be placed.");

        public static readonly LocStr ExcavatorIdlePolicyLabel =
            Loc.Str("AutoTerrainDesignations.ExcavatorIdlePolicyLabel", "Idle excavator behavior", "Label on the mine-tower excavator idle behavior dropdown.");
        public static readonly LocStr ExcavatorIdlePolicyTip =
            Loc.Str("AutoTerrainDesignations.ExcavatorIdlePolicyTip", "Choose where assigned excavators wait when idle. Soft release works best when Free excavation is enabled in This World.", "Tooltip on the idle excavator behavior dropdown.");
        public static readonly LocStr ExcavatorIdleParkTip =
            Loc.Str("AutoTerrainDesignations.ExcavatorIdleParkTip", "Keep excavators assigned and send them back to the tower to park when idle.", "Tooltip for the Park at tower excavator option.");
        public static readonly LocStr ExcavatorIdleStayPutTip =
            Loc.Str("AutoTerrainDesignations.ExcavatorIdleStayPutTip", "Keep assigned excavators at their current location when idle.", "Tooltip for the Stay put excavator option.");
        public static readonly LocStr ExcavatorIdleSoftReleaseTip =
            Loc.Str("AutoTerrainDesignations.ExcavatorIdleSoftReleaseTip", "Temporarily unassign excavators when the tower has no excavation work or is paused. They are reassigned when tower work returns. Enable Free excavation in This World so released excavators can work outside mine tower areas.", "Tooltip for the Soft release excavator option.");
        public static LocStr FarmingTruckIdlePolicyLabel =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyLabel", "Idle truck behavior", "Label on the mine-tower truck idle behavior dropdown.");
        public static LocStr FarmingTruckIdlePolicyTip =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyTip",
                "Choose what assigned trucks do when this tower has no pending excavation work, or while the tower is paused.",
                "Tooltip on the mine-tower truck idle behavior dropdown.");
        public static LocStr FarmingTruckIdlePolicyParkAtTower =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyParkAtTower", "Park at tower", "Option in the mine-tower truck idle behavior dropdown.");
        public static LocStr FarmingTruckIdlePolicyParkAtTowerTip =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyParkAtTowerTip",
                "Vanilla behavior: keep trucks assigned and send them back to the tower when idle.\n" +
                "Pros: trucks stay close and ready for the next job.\n" +
                "Cons: idle trucks can occupy the tower area and make unnecessary return trips.",
                "Tooltip for the Park at tower truck idle behavior option.");
        public static LocStr FarmingTruckIdlePolicyStayPut =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyStayPut", "Stay put", "Option in the mine-tower truck idle behavior dropdown.");
        public static LocStr FarmingTruckIdlePolicyStayPutTip =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyStayPutTip",
                "Keep trucks assigned without sending them back to the tower when idle.\n" +
                "Pros: avoids unnecessary return trips and keeps trucks near their last work area.\n" +
                "Cons: trucks may be scattered across the work area.",
                "Tooltip for the Stay put truck idle behavior option.");
        public static LocStr FarmingTruckIdlePolicySoftRelease =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicySoftRelease", "Soft release", "Option in the mine-tower truck idle behavior dropdown.");
        public static readonly LocStr FarmingTruckIdlePolicyHelpDumping =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyHelpDumping", "Help dumping", "Option in the mine-tower truck idle behavior dropdown.");
        public static readonly LocStr FarmingTruckIdlePolicyHelpDumpingTip =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicyHelpDumpingTip",
                "Helps with any eligible dumping jobs within the tower area.\n" +
                "If none can take the remaining cargo, trucks look for another eligible destination and wait there after unloading.\n" +
                "Pros: Dumping completes faster.\n" +
                "Cons: Trucks may take longer to return to excavation jobs.",
                "Tooltip for the Help dumping truck idle behavior option.");
        public static LocStr FarmingTruckIdlePolicySoftReleaseTip =
            Loc.Str("AutoTerrainDesignations.FarmingTruckIdlePolicySoftReleaseTip",
                "Temporarily unassign idle trucks so they can assist with general hauling and construction jobs. Trucks are simply re-assigned to this tower when excavation work returns.\n" +
                "Pros: released trucks can help with general hauling and construction while idle.\n" +
                "Cons: if assigned to another tower, especially one not using Soft release, they may be unavailable when this tower's work resumes.",
                "Tooltip for the Soft release truck idle behavior option.");
        public static LocStr FarmingSoftReleasedExcavatorsLabel =
            Loc.Str("AutoTerrainDesignations.FarmingSoftReleasedExcavatorsLabel", "Soft released excavators: ", "Label for the soft-released excavator card in the excavator idle-release tooltip.");
        public static LocStr FarmingVehicleStatusAssigned =
            Loc.Str("AutoTerrainDesignations.FarmingVehicleStatusAssigned", "Assigned: {0}", "Prefix for the mine-tower assigned-vehicle status summary. {0} is the vehicle list or the localized none value.");
        public static LocStr FarmingVehicleStatusNone =
            Loc.Str("AutoTerrainDesignations.FarmingVehicleStatusNone", "none", "Value shown when no vehicles are assigned to a mine tower.");
        public static LocStr FarmingSoftReleasedTrucksLabel =
            Loc.Str("AutoTerrainDesignations.FarmingSoftReleasedTrucksLabel", "Soft released trucks: ", "Label for the soft-released truck card in the idle truck behavior tooltip.");
        public static LocStr FarmingVehicleStatusReleased =
            Loc.Str("AutoTerrainDesignations.FarmingVehicleStatusReleased", "ATD-released: ", "Prefix for vehicles temporarily released by ATD.");
        public static LocStr FarmingVehicleStatusDestroyed =
            Loc.Str("AutoTerrainDesignations.FarmingVehicleStatusDestroyed", "<destroyed>", "Title shown for a destroyed vehicle in the mine-tower status summary.");
        // ------------------------------------------------------------------ //
        // Toolbox items
        // ------------------------------------------------------------------ //
        public static LocStr CornerOuterTip =
            Loc.Str("AutoTerrainDesignations.CornerOuterTip", "Corner (outer): place convex corner ramps.", "Tooltip on the outer corner toolbox item.");
        public static LocStr CornerInnerTip =
            Loc.Str("AutoTerrainDesignations.CornerInnerTip", "Corner (inner): place concave corner ramps.", "Tooltip on the inner corner toolbox item.");
        public static LocStr CornerPlanarTip =
            Loc.Str("AutoTerrainDesignations.CornerPlanarTip", "Planar corner: place a diagonal plane ramp.", "Tooltip on the planar corner toolbox item.");
        public static readonly LocStr CornerSaddleTip =
            Loc.Str("AutoTerrainDesignations.CornerSaddleTip", "Saddle corner. Raise two opposite corners.", "Tooltip on the saddle corner toolbox item.");

        // ------------------------------------------------------------------ //
        // Notifications
        // ------------------------------------------------------------------ //
        public static readonly LocStr MuteAccess =
            Loc.Str("AutoTerrainDesignations.MuteAccess", "Mute focused cluster", "Silence the access alert for the cluster selected by clicking the notification.");
        public static readonly LocStr RestoreAccess =
            Loc.Str("AutoTerrainDesignations.RestoreAccess", "Unmute tower clusters", "Restore access warnings for muted work in this tower area.");
        public static readonly LocStr BlockedCluster =
            Loc.Str("AutoTerrainDesignations.BlockedCluster", "[ATD] 1 designation cluster lacks access", "Click the alert to locate the blocked cluster.");
        public static readonly LocStr BlockedClusters =
            Loc.Str("AutoTerrainDesignations.BlockedClusters", "[ATD] {0} designation clusters lack access", "{0} is the number of blocked clusters. Click to cycle through them.");
        public static readonly LocStr GlobalAccessFailed =
            Loc.Str("AutoTerrainDesignations.GlobalAccessFailed", "[ATD] {entity} could not plan access to the selected destination", "Global pathfinder request failed. {entity} is the tower name.");
        public static LocStr NotifRampTruncated =
            Loc.Str("AutoTerrainDesignations.NotifRampTruncated", "[ATD] {entity} could not fit a full access ramp", "Notification: ramp was truncated. {entity} is substituted by the game.");
        public static LocStr NotifRampNotAccessible =
            Loc.Str("AutoTerrainDesignations.NotifRampNotAccessible", "[ATD] {entity} could not path to the ramp", "Notification: ramp not accessible. {entity} is substituted by the game.");
        public static LocStr NotifRampSnapshotTooLarge =
            Loc.Str("AutoTerrainDesignations.NotifRampSnapshotTooLarge", "[ATD] {entity} access area is too large for the turning-ramp search", "Notification: turning-ramp search was skipped because the access area is too large. {entity} is substituted by the game.");
        public static LocStr NotifFarmingComplete =
            Loc.Str("AutoTerrainDesignations.NotifFarmingComplete", "[ATD] {entity} farming preparation and filling complete", "Notification: farming complete. {entity} is substituted by the game.");
        public static LocStr NotifExcavatorCompleted =
            Loc.Str("AutoTerrainDesignations.NotifExcavatorCompleted", "[ATD] {entity} completed an unassigned {0}", "Notification: excavator built. {entity} is substituted by the game, {0} is vehicle type description.");
        public static LocStr NotifDebrisCleanupNoneFound =
            Loc.Str("AutoTerrainDesignations.NotifDebrisCleanupNoneFound", "[ATD] {entity} found no debris to clear", "Notification: Clear debris found no blocking props. {entity} is substituted by the game.");
        public static LocStr NotifDebrisCleanupNoneReachable =
            Loc.Str("AutoTerrainDesignations.NotifDebrisCleanupNoneReachable", "[ATD] {entity} found no reachable debris to clear. Ctrl-click to include unreachable debris", "Notification: Clear debris found blocking props but none passed reachability filtering. {entity} is substituted by the game.");

        public static LocStr EnqueueConfirmPromptSingular =
            Loc.Str("AutoTerrainDesignations.EnqueueConfirmPromptSingular", "Order a new {0} for {2} at {1}?", "Vehicle construction confirmation. Vehicle, depot, tower.");
        public static LocStr EnqueueConfirmPromptPlural =
            Loc.Str("AutoTerrainDesignations.EnqueueConfirmPromptPlural", "Order {0} new {1}s for {3} at {2}?", "Vehicle construction confirmation. Count, vehicle, depot, tower.");
        public static LocStr EnqueueConfirmBtnText =
            Loc.Str("AutoTerrainDesignations.EnqueueConfirmBtnText", "Order", "Vehicle construction confirmation button.");
         public static LocStr ZoomToDepotTooltip =
              Loc.Str("AutoTerrainDesignations.ZoomToDepotTooltip", "Zoom to {0}", "Tooltip for zooming to the selected vehicle depot.");
         public static LocStr ZoomToAccessActionTooltip =
              Loc.Str("AutoTerrainDesignations.ZoomToAccessActionTooltip", "Zoom to access action", "Tooltip for zooming to the active access-search area.");
        public static LocStr PreAssignedTooltipFmt =
            Loc.Str("AutoTerrainDesignations.PreAssignedTooltipFmt", "Pre-assigned to {0}", "Tooltip for a queued vehicle pre-assigned to a tower.");
        public static LocStr OrderConstructionShortcutHint =
            Loc.Str("AutoTerrainDesignations.OrderConstructionShortcutHint", "Shift-Alt-click to order a new {0} for {2} at {1}", "Hint appended to the vanilla assign-vehicle floater. Vehicle, depot, target.");

    }
}
