// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
// Auto Terrain Designations - In-Game Console Commands
using System;
using System.Globalization;
using System.Text;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Core.Console;
using UnityEngine;

namespace AutoTerrainDesignations;

/// <summary>
/// Registers ATD console commands. Automatically discovered via [GlobalDependency] scanning.
/// Command names are derived from method names using camelCase tokenization (e.g. atdSetRampWidth -> atd_set_ramp_width).
/// </summary>
[GlobalDependency(RegistrationMode.AsSelf, false, false)]
public sealed class AtdConsoleCommands
{
    [ConsoleCommand(true, true, "Refresh hazard markings and fences as terrain changes. Use off before excavating to preserve a comparison, on to resume, or status.", "atd_terrain_refresh")]
    private string atdTerrainRefresh(string action = "status") => AutoDepthDesignation.SetTerrainRefresh(action);

#if DEBUG
    [ConsoleCommand(true, true, "Inspect tower access or exercise warning controls.", "atd_access_review")]
    private string AccessReview(int id, string action = "status") => AutoDepthDesignation.AccessReviewDebug(id, action);

    [ConsoleCommand(true, true, "Inspect ATD settings tabs in the shared settings window.", "atd_inspect_settings")]
    private string InspectSettings(bool open = true) =>
        CoI.AutoHelpers.Settings.ModSettings.DebugInspect(open, "auto-terrain-designations");

    [ConsoleCommand(true, true, "Time terrain overlay jobs with on or off. Use cold to discard cached views and status to check timing.", "atd_terrain_benchmark")]
    private string atdTerrainBenchmark(string action = "status") => AutoDepthDesignation.BenchmarkDisturbance(action);

    [ConsoleCommand(true, true, "Compare adjacent terrain work in the overlay and access projector on detached flat ground.", "atd_disturbance_fixture")]
    private string atdDisturbanceFixture() => AutoDepthDesignation.CheckDisturbanceBoundaries();

    [ConsoleCommand(true, true, "Use on for both layers, off for world settings, baseline for the original Mining overlay or status for prediction counts.", "atd_terrain_disturbance")]
    private string atdTerrainDisturbance(string action = "status") =>
        AutoDepthDesignation.InspectTerrainDisturbance(action);

    [ConsoleCommand(false, true, "Explain the current Help dumping blockers for a mine tower by entity ID.", "atd_idle_dumping_status")]
    private string atdIdleDumpingStatus(int towerId) => AutoDepthDesignation.DescribeIdleTruckDumping(towerId);

    [ConsoleCommand(false, true, "Read Help dumping routing between a test mine tower and a source.", "atd_idle_dumping_route")]
    private string atdIdleDumpingRoute(int towerId, int sourceId, string productId) =>
        AutoDepthDesignation.DescribeIdleDumpingRoute(towerId, sourceId, productId);

    [ConsoleCommand(false, true, "Set the idle-truck policy on a test tower by entity ID.", "atd_idle_dumping_test_policy")]
    private string atdIdleDumpingTestPolicy(int towerId, string value)
    {
        if (!Enum.TryParse(value, true, out TruckIdleBehavior policy)
            || policy < TruckIdleBehavior.ParkAtTower || policy > TruckIdleBehavior.HelpDumping)
            return "Use ParkAtTower, StayPut, HelpDumping, or SoftRelease.";
        return AutoDepthDesignation.SetIdleTruckDumpingTestPolicy(towerId, policy);
    }

    [ConsoleCommand(true, true, "Enable the single-tower farmland intent development slice in this world.", "atd_farmland_intent_enable")]
    private string atdFarmlandIntentEnable() => AutoDepthDesignation.EnableFarmlandIntent();

    [ConsoleCommand(true, true, "Paint farmland intent for an aligned rectangle: x y endX endY height.", "atd_farmland_intent_paint")]
    private string atdFarmlandIntentPaint(int x, int y, int endX, int endY, int height)
        => AutoDepthDesignation.QueueFarmlandIntent(x, y, endX, endY, height);

    [ConsoleCommand(true, true, "Clear farmland intent for an aligned rectangle: x y endX endY.", "atd_farmland_intent_clear")]
    private string atdFarmlandIntentClear(int x, int y, int endX, int endY)
        => AutoDepthDesignation.QueueFarmlandIntent(x, y, endX, endY, null);

    [ConsoleCommand(true, true, "Print the status of farmland intent origins.", "atd_farmland_intent_status")]
    private string atdFarmlandIntentStatus() => AutoDepthDesignation.DescribeFarmlandIntent();

    [ConsoleCommand(true, true, "Show farmland work, shared work and dump rules on the covering mine towers.", "atd_farmland_tower_status")]
    private string atdFarmlandTowerStatus() => AutoDepthDesignation.DescribeFarmlandTowers();

    [ConsoleCommand(true, true, "Read or preview an RGB hex color for Farmland designations. Pass true after the hex to change ready farmland.", "atd_farmland_color")]
    private string atdFarmlandColor(string? hex = null, bool ready = false)
    {
        if (hex != null)
        {
            if (!ColorRgba.TryParseHex(hex, out var color))
                return "Enter an RGB hex color such as E3AA84.";
            if (ready)
                AutoDepthDesignation.SetReadyFarmlandColor(color);
            else
                AutoDepthDesignation.SetFarmlandColor(color);
        }
        return $"Farmland colors: pending=#{AutoDepthDesignation.FarmlandColor.ToHexRgb()}, ready=#{AutoDepthDesignation.ReadyFarmlandColor.ToHexRgb()}";
    }

    [ConsoleCommand(true, true, "Find unoccupied farmland test origins in single mine tower coverage.", "atd_farmland_intent_fixture")]
    private string atdFarmlandIntentFixture() => AutoDepthDesignation.SuggestFarmlandIntentFixture();

    [ConsoleCommand(true, true, "Find exposed corner fixtures ready for topsoil near x y in a mine tower.", "atd_farmland_shoulder_fixture")]
    private string atdFarmlandShoulderFixture(int towerId, int x, int y) =>
        AutoDepthDesignation.SuggestFarmlandShoulderFixtures(towerId, x, y);

    [ConsoleCommand(true, true, "Measure a farmland test origin's surface, farmable soil, and pending shoulders.", "atd_farmland_shoulder_measure")]
    private string atdFarmlandShoulderMeasure(int x, int y, int height) =>
        AutoDepthDesignation.MeasureFarmlandShoulderFixture(x, y, height);

    [ConsoleCommand(true, true, "Quick fulfill owned work on a sandbox fixture: x y.", "atd_farmland_intent_fixture_fulfill")]
    private string atdFarmlandIntentFixtureFulfill(int x, int y)
        => AutoDepthDesignation.QuickFulfillFarmlandIntentFixture(x, y);

    [ConsoleCommand(true, true, "Add a purple preview-only farmland cell at x y height.", "atd_farmland_probe_cell")]
    private string atdFarmlandProbeCell(int x, int y, int height)
        => AutoDepthDesignation.SetFarmlandOverlayProbeCell(x, y, height);

    [ConsoleCommand(true, true, "Activate or release the probe's terrain overlay.", "atd_farmland_probe_show")]
    private string atdFarmlandProbeShow(bool visible)
        => AutoDepthDesignation.SetFarmlandOverlayProbeVisible(visible);

    [ConsoleCommand(true, true, "Cover or uncover a probe cell with a vanilla mining preview.", "atd_farmland_probe_cover")]
    private string atdFarmlandProbeCover(int x, int y, bool cover)
        => AutoDepthDesignation.CoverFarmlandOverlayProbeCell(x, y, cover);

    [ConsoleCommand(true, true, "Report the farmland overlay probe state.", "atd_farmland_probe_status")]
    private string atdFarmlandProbeStatus()
        => AutoDepthDesignation.FarmlandOverlayProbeStatus();

    [ConsoleCommand(true, true, "Clear the farmland overlay probe cells.", "atd_farmland_probe_clear")]
    private string atdFarmlandProbeClear()
        => AutoDepthDesignation.ClearFarmlandOverlayProbe();
#endif
    [ConsoleCommand(false, false, "Prints Default Mine ownership, save suspension, and truck pairing state.", "atd_default_mine_status")]
    private string atdDefaultMineStatus() => AutoDepthDesignation.DescribeDefaultMine();

#if ATD_REPLAY_LAB
    [ConsoleCommand(true, true, "Exercise instant and area terrain Copy and Cut on a disposable paused test plot.", "atd_terrain_cut_fixture")]
    private void TestTerrainCut() => AutoDepthDesignation.TestTerrainCut();

    [ConsoleCommand(false, false, "Test sparse terrain and Farmland replacement in a paused empty lab plot.", "atd_terrain_paste_fixture")]
    private void TestTerrainPaste() => AutoDepthDesignation.TestTerrainPaste();

    [ConsoleCommand(true, true, "Exercise terrain placement and repeat across simulation updates in a disposable lab world.", "atd_terrain_paste_roundtrip")]
    private void TestTerrainRoundtrip() => AutoDepthDesignation.TestTerrainRoundtrip();

    [ConsoleCommand(true, true, "Exercise terrain line and grid drags on a disposable paused plot.", "atd_terrain_drag_fixture")]
    private void TestTerrainDrag() => AutoDepthDesignation.TestTerrainDrag();

    [ConsoleCommand(true, true, "Exercise mixed clipboard previews in a paused test world with an empty clipboard.", "atd_terrain_clipboard_fixture")]
    private void TestTerrainClipboard() => AutoDepthDesignation.TestTerrainClipboard();

    [ConsoleCommand(true, true, "Check terrain Copy and Cut on a paused lab world with existing designations.", "atd_terrain_selection_fixture")]
    private void TestTerrainSelection() => AutoDepthDesignation.TestTerrainSelection();

    [ConsoleCommand(true, true, "Measure the Copy and Cut toolbar positions in a paused test world.", "atd_terrain_toolbar_fixture")]
    private void TestTerrainToolbar() => AutoDepthDesignation.TestTerrainToolbar();

    [ConsoleCommand(true, true, "Exercise terrain blueprint book controls in a temporary library in a paused test world.", "atd_terrain_book_fixture")]
    private void TestTerrainBook() => AutoDepthDesignation.TestTerrainBook();

    [ConsoleCommand(true, true, "Run the paused terrain book fixture and save screenshots of the terrain detail, drag and folder picker.", "atd_terrain_book_visual_fixture")]
    private void TestTerrainBookVisuals() => AutoDepthDesignation.TestTerrainBook(capture: true);

    [ConsoleCommand(true, true, "Measure terrain paste on an isolated clipboard lab save. Use dense, sparse, mixed or oversize.", "atd_terrain_bench")]
    private void TestTerrainBenchmark(string shape) => AutoDepthDesignation.TestTerrainBenchmark(shape);

    [ConsoleCommand(true, true, "Clipboard lab save check. Use prepare, auto or verify in a disposable copy.", "atd_terrain_save_fixture")]
    private void TestTerrainSave(string step) => AutoDepthDesignation.TestTerrainSave(step);

    [ConsoleCommand(true, true, "Exercise the settings reset controls without saving preferences.", "atd_settings_reset_test")]
    private string TestSettingsReset() => AtdModSettingsTab.TestResetControls();

    [ConsoleCommand(false, false, "Test manual paint and two farm placements on a fresh paused lab world.", "atd_farmland_placement_test")]
    private void TestFarmlandPlacement() => AutoDepthDesignation.TestFarmlandPlacement();

    [ConsoleCommand(true, true, "Paused lab world only. Survey, capture or run a terrain fixture, or check logistics.", "atd_regression")]
    private string Regression(string action, string id, int x = 0, int y = 0)
        => AutoDepthDesignation.QueueRegression(action, id, x, y);

    [ConsoleCommand(true, true, "Capture a paused Global Pathfinder request by tower ID without placing work.", "atd_capture_global")]
    private string CaptureGlobal(int towerId) => AutoDepthDesignation.QueueGlobalCapture(towerId);

    [ConsoleCommand(false, false, "Arms one replay capture: case name, scenario family, and optional case kind (access or mining).", "atd_access_replay_arm")]
    private string atdAccessReplayArm(
        string? caseName = null,
        string? scenarioFamily = null,
        string caseKind = "access")
    {
        string message = AccessSearchReplayRecorder.Arm(
            caseName, scenarioFamily, caseKind);
        AutoDepthDesignation.s_log.Info("[ATD Access Replay] " + message);
        return "[ATD] " + message;
    }

    [ConsoleCommand(false, false, "Cancels an armed access or mining replay capture.", "atd_access_replay_cancel")]
    private string atdAccessReplayCancel()
    {
        string message = AccessSearchReplayRecorder.Cancel();
        AutoDepthDesignation.s_log.Info("[ATD Access Replay] " + message);
        return "[ATD] " + message;
    }
#endif

    [ConsoleCommand(false, false, "Prints current ATD player and world settings.", null)]
    private string atdGetSettings()
    {
        var sb = new StringBuilder();
        sb.AppendLine("[ATD] Current settings:");
        sb.AppendLine($"  DiagnosticLevel       = {AtdDiagnostics.Describe()}");
        sb.AppendLine($"  MaxHeightDiff         = {AutoTerrainDesignationsMod.MaxHeightDiff}");
        sb.AppendLine($"  RampWidth             = {AutoTerrainDesignationsMod.RampWidth}");
        sb.AppendLine($"  MaxLayersToExcavate   = {AutoTerrainDesignationsMod.MaxLayersToExcavate}");
        sb.AppendLine($"  MaxDepthToDigTo       = {AutoTerrainDesignationsMod.MaxDepthToDigTo?.ToString() ?? "-"}");
        sb.AppendLine($"  OrePurityLevel        = {AutoTerrainDesignationsMod.OrePurityLevel}");
        sb.AppendLine($"  BottomFlattening      = {AutoTerrainDesignationsMod.BottomFlatteningEnabled}");
        sb.AppendLine($"  BottomFlatteningStrength = {AutoTerrainDesignationsMod.BottomFlatteningStrength}");
        sb.AppendLine($"  FilterOreSpikesDefault = {AutoDepthDesignation.Field("filterOreSpikes").Preferred}");
        sb.AppendLine($"  FilterOreSpikesWorld   = {AutoDepthDesignation.FilterOreSpikes}");
        sb.AppendLine($"  MiningHazardOverlay    = {AutoDepthDesignation.MiningHazardOverlayEnabled}");
        sb.AppendLine($"  DumpingHazardOverlay   = {AutoDepthDesignation.DumpingHazardOverlayEnabled}");
        sb.AppendLine($"  HazardFence           = {AutoDepthDesignation.HazardFenceEnabled}");
        sb.AppendLine($"  HazardFencePreview     = {AutoDepthDesignation.MiningHazardFencePreviewEnabled}");
        sb.AppendLine($"  MinCorridorClearance  = {AutoTerrainDesignationsMod.MinCorridorClearance}");
        sb.AppendLine($"  TerrainPanelCollapsed = {AutoTerrainDesignationsMod.TerrainDesignationsPanelCollapsed}");
        sb.AppendLine($"  OrePanelCollapsed     = {AutoTerrainDesignationsMod.OreCompositionPanelCollapsed}");
        sb.AppendLine($"  ExcavatorCompleteNtf  = {AutoTerrainDesignationsMod.ExcavatorCompletionNotificationsEnabled}");
        sb.AppendLine($"  RampNotifications     = {AutoTerrainDesignationsMod.RampNotificationsEnabled}");
        sb.AppendLine($"  AutoReleaseExcavators = {AutoTerrainDesignationsMod.AutoReleaseExcavatorsWhenIdle}");
        sb.AppendLine($"  TruckIdlePolicy       = {AutoTerrainDesignationsMod.TruckIdlePolicy}");
        sb.AppendLine($"  DumpingPriorityDefault = {FormatDumpingPriority((int)AutoDepthDesignation.Field("dumpingPriority").Preferred)}");
        sb.AppendLine($"  DumpingPriorityWorldDefault = {FormatDumpingPriority(AutoDepthDesignation.DumpingPriorityWorldDefault)}");
        sb.AppendLine("  ExperimentalAccessways = always on");
        sb.AppendLine($"  SuppressLegacyRamps   = {AutoTerrainDesignationsMod.SuppressLegacyAccessRamps}");
        sb.AppendLine($"  AccessAStar            = {AutoTerrainDesignationsMod.ExperimentalAccessUseAStar} (session)");
        sb.AppendLine($"  AccessSnapshotMemoryCeilingMiB = {AutoTerrainDesignationsMod.AccessSnapshotMemoryCeilingMiB}");
        sb.AppendLine($"  AccessSearchOverlay   = {AutoDepthDesignation.ShowExperimentalAccessSearchOverlay}");
        sb.AppendLine($"  AccessPotentialOverlay = {AutoDepthDesignation.ShowExperimentalAccessPotentialOverlay}");
        sb.AppendLine($"  AccessHeightHull       = {AutoTerrainDesignationsMod.ExperimentalAccessUsefulHeightEnvelope}");
        sb.AppendLine($"  HeightHullV1LowerAllowance = {AutoTerrainDesignationsMod.ExperimentalAccessV1HeightEnvelopeLowerAllowance}");
        sb.AppendLine($"  HeightHullV2LowerAllowance = {AutoTerrainDesignationsMod.ExperimentalAccessV2HeightEnvelopeLowerAllowance}");
        sb.AppendLine($"  HeightHullV1UpperAllowance = {AutoTerrainDesignationsMod.ExperimentalAccessV1HeightEnvelopeUpperAllowance}");
        sb.AppendLine($"  HeightHullV2UpperAllowance = {AutoTerrainDesignationsMod.ExperimentalAccessV2HeightEnvelopeUpperAllowance}");
        sb.AppendLine($"  SafetyPolicy          = {AutoTerrainDesignationsMod.GetSafetyPolicy().ToString().ToUpperInvariant()}");
        sb.AppendLine($"  LandslideSlopeFactor  = {AutoTerrainDesignationsMod.AccessRaySlopeConservatism}");
        sb.AppendLine($"  LandslideBuffer       = {AutoTerrainDesignationsMod.AccessRayEndBuffer}");
        sb.AppendLine($"  CornerDesignationMode = {AutoTerrainDesignationsMod.CornerDesignationMode.ToNiceStringLong()}");
        sb.Append(AutoDepthDesignation.FormatPurityArrays());
        return sb.ToString();
    }

    [ConsoleCommand(false, false, "Prints the JSON that would be written to the save file if saved now.", null)]
    private string atdDumpPendingSaveJson()
    {
        string json = AutoDepthDesignation.BuildTowerSettingsStateJsonForConfig();
        AutoDepthDesignation.s_log.Info($"Pending tower settings JSON:\n{json}");
        return $"[ATD] Pending tower settings JSON logged ({json.Length} chars).";
    }

    [ConsoleCommand(false, false, "Prints the JSON that was loaded from the save file on the last load.", null)]
    private string atdDumpLastLoadedJson()
    {
        string? json = AutoDepthDesignation.GetLastLoadedTowerSettingsJson();
        if (json == null)
        {
            return "[ATD] No tower settings JSON was loaded (no prior load or blob was empty).";
        }
        AutoDepthDesignation.s_log.Info($"Last loaded tower settings JSON:\n{json}");
        return $"[ATD] Last loaded tower settings JSON logged ({json.Length} chars).";
    }

    [ConsoleCommand(false, false, "Dumps the in-memory panel collapsed state for all towers (for debugging).", null)]
    private string atdDumpPanelState()
    {
        string report = AutoDepthDesignation.FormatPanelStateDebug();
        AutoDepthDesignation.s_log.Info(report);
        return report;
    }

    [ConsoleCommand(false, false, "Sets this world's default max height diff (1-3).", null)]
    private string atdSetMaxHeightDiff(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"MaxHeightDiff currently set to {AutoTerrainDesignationsMod.MaxHeightDiff}.");

        AutoTerrainDesignationsMod.SetMaxHeightDiff(value.Value);
        return $"[ATD] MaxHeightDiff set to {AutoTerrainDesignationsMod.MaxHeightDiff}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default ramp width (0-5). 0 disables ramp generation.", null)]
    private string atdSetRampWidth(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"RampWidth currently set to {AutoTerrainDesignationsMod.RampWidth}.");

        AutoTerrainDesignationsMod.SetRampWidth(value.Value);
        return $"[ATD] RampWidth set to {AutoTerrainDesignationsMod.RampWidth}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default max layers to excavate from the surface. 0 = no limit.", null)]
    private string atdSetMaxLayersToExcavate(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"MaxLayersToExcavate currently set to {AutoTerrainDesignationsMod.MaxLayersToExcavate}.");

        AutoTerrainDesignationsMod.SetMaxLayersToExcavate(value.Value);
        return $"[ATD] MaxLayersToExcavate set to {AutoTerrainDesignationsMod.MaxLayersToExcavate}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default ore purity level (0=Off, 1=Low, 2=Medium, 3=High, 4=Max).", null)]
    private string atdSetOrePurityLevel(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"OrePurityLevel currently set to {AutoTerrainDesignationsMod.OrePurityLevel}.");

        AutoTerrainDesignationsMod.SetOrePurityLevel(value.Value);
        return $"[ATD] OrePurityLevel set to {AutoTerrainDesignationsMod.OrePurityLevel}.";
    }

    [ConsoleCommand(false, false, "Enables/disables the extra bottom-flattening pass (true/false, on/off, 1/0).", null)]
    private string atdSetBottomFlattening(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"BottomFlattening currently set to {AutoTerrainDesignationsMod.BottomFlatteningEnabled}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetBottomFlatteningEnabled(parsed);
        return $"[ATD] BottomFlattening set to {AutoTerrainDesignationsMod.BottomFlatteningEnabled}.";
    }

    [ConsoleCommand(false, false, "Sets mine floor smoothing from 1 to 9. Use 10 to level each connected area at its deepest target.", null)]
    private string atdSetBottomFlatteningStrength(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"BottomFlatteningStrength currently set to {AutoTerrainDesignationsMod.BottomFlatteningStrength}.");

        AutoTerrainDesignationsMod.SetBottomFlatteningStrength(value.Value);
        return $"[ATD] BottomFlatteningStrength set to {AutoTerrainDesignationsMod.BottomFlatteningStrength}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default max depth to dig to (absolute elevation). Use '-' for no limit.", null)]
    private string atdSetMaxDepthToDigTo(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"MaxDepthToDigTo currently set to {AutoTerrainDesignationsMod.MaxDepthToDigTo?.ToString() ?? "-"}.");

        if (value == "-")
        {
            AutoTerrainDesignationsMod.SetMaxDepthToDigTo(null);
            return "[ATD] MaxDepthToDigTo set to no limit.";
        }
        if (int.TryParse(value, out int parsed))
        {
            AutoTerrainDesignationsMod.SetMaxDepthToDigTo(parsed);
            return $"[ATD] MaxDepthToDigTo set to {AutoTerrainDesignationsMod.MaxDepthToDigTo}.";
        }
        return $"[ATD] Invalid value '{value}'. Use an integer elevation or '-' for no limit.";
    }

    [ConsoleCommand(false, false, "Sets minOreHeight for a purity level (0-4). E.g. atd_set_min_ore_height 2 1.0", null)]
    private string atdSetMinOreHeight(int? level = null, float? value = null)
    {
        if (!level.HasValue && !value.HasValue)
            return ReportCurrentValue(AutoDepthDesignation.FormatPurityArrays());
        if (!level.HasValue || !value.HasValue)
            return "[ATD] Usage: atd_set_min_ore_height level value.";
        if (!AutoDepthDesignation.TrySetMinOreHeightForLevel(level.Value, value.Value))
            return $"[ATD] Level {level.Value} out of range (0-{AutoDepthDesignation.PurityLevelCount - 1}).";
        return $"[ATD] minOreHeight[{level.Value}] set to {value.Value}.";
    }

    [ConsoleCommand(false, false, "Shows the corridor clearance derived from the accessway mode.", null)]
    private string atdSetMinCorridorClearance(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"MinCorridorClearance currently set to {AutoTerrainDesignationsMod.MinCorridorClearance}.");

        return "[ATD] Corridor clearance follows the accessway mode. Change the mode in This World or in the tower inspector.";
    }

    [ConsoleCommand(false, false, "Sets whether the Mining designations panel starts collapsed by default (true/false, on/off, 1/0).", null)]
    private string atdSetTerrainDesignationsPanelCollapsed(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"TerrainDesignationsPanelCollapsed currently set to {AutoTerrainDesignationsMod.TerrainDesignationsPanelCollapsed}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetTerrainDesignationsPanelCollapsed(parsed);
        return $"[ATD] TerrainDesignationsPanelCollapsed set to {AutoTerrainDesignationsMod.TerrainDesignationsPanelCollapsed}.";
    }

    [ConsoleCommand(false, false, "Sets whether the Ore composition panel starts collapsed by default (true/false, on/off, 1/0).", null)]
    private string atdSetOreCompositionPanelCollapsed(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"OreCompositionPanelCollapsed currently set to {AutoTerrainDesignationsMod.OreCompositionPanelCollapsed}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetOreCompositionPanelCollapsed(parsed);
        return $"[ATD] OreCompositionPanelCollapsed set to {AutoTerrainDesignationsMod.OreCompositionPanelCollapsed}.";
    }

    [ConsoleCommand(false, false, "Sets whether vehicle depot excavator completion notifications are shown (true/false, on/off, 1/0).", null)]
    private string atdSetExcavatorCompletionNotifications(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"ExcavatorCompletionNotifications currently set to {AutoTerrainDesignationsMod.ExcavatorCompletionNotificationsEnabled}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetExcavatorCompletionNotificationsEnabled(parsed);
        return $"[ATD] ExcavatorCompletionNotifications set to {AutoTerrainDesignationsMod.ExcavatorCompletionNotificationsEnabled}.";
    }

    [ConsoleCommand(false, false, "Enables/disables ramp access warning notifications on mine towers (true/false, on/off, 1/0).", null)]
    private string atdSetRampNotifications(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"RampNotifications currently set to {AutoTerrainDesignationsMod.RampNotificationsEnabled}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetRampNotificationsEnabled(parsed);
        return $"[ATD] RampNotifications set to {AutoTerrainDesignationsMod.RampNotificationsEnabled}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default for both Auto-release when idle toggles on new towers (true/false, on/off, 1/0).", null)]
    private string atdSetAutoReleaseVehiclesWhenIdle(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"AutoReleaseVehiclesWhenIdle currently set to {AutoTerrainDesignationsMod.AutoReleaseVehiclesWhenIdle}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetAutoReleaseVehiclesWhenIdle(parsed);
        return $"[ATD] AutoReleaseExcavatorsWhenIdle and AutoReleaseTrucksWhenIdle set to {parsed}.";
    }

    [ConsoleCommand(false, false, "Sets the World safety policy (MIN, LOW, MED, HIGH, or MAX).", null)]
    private string atdSetSafetyPolicy(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"SafetyPolicy currently set to {AutoTerrainDesignationsMod.GetSafetyPolicy().ToString().ToUpperInvariant()}.");

        if (!System.Enum.TryParse(value, true, out SafetyPolicy parsed)
            || parsed < SafetyPolicy.Min || parsed > SafetyPolicy.Max)
            return $"[ATD] Invalid safety policy '{value}'. Use MIN, LOW, MED, HIGH, or MAX.";
        AutoTerrainDesignationsMod.SetSafetyPolicy(parsed);
        return $"[ATD] Safety policy set to {parsed.ToString().ToUpperInvariant()}.";
    }

    [ConsoleCommand(false, false, "Sets the landslide predictor slope factor (0-1.5). This is the expert value behind Safety policy.", null)]
    private string atdSetLandslidePredictorSlopeFactor(float? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"LandslidePredictorSlopeFactor currently set to {AutoTerrainDesignationsMod.AccessRaySlopeConservatism}.");

        AutoTerrainDesignationsMod.SetAccessRaySlopeConservatism(value.Value);
        return $"[ATD] Landslide predictor slope factor set to {AutoTerrainDesignationsMod.AccessRaySlopeConservatism}.";
    }

    [ConsoleCommand(false, false, "Sets the landslide safety buffer (0-16 tiles). This is the expert value behind Safety policy.", null)]
    private string atdSetLandslideBuffer(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"LandslideBuffer currently set to {AutoTerrainDesignationsMod.AccessRayEndBuffer}.");

        AutoTerrainDesignationsMod.SetAccessRayEndBuffer(value.Value);
        return $"[ATD] Landslide buffer set to {AutoTerrainDesignationsMod.AccessRayEndBuffer}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default for Auto-release excavators when idle on new towers (true/false, on/off, 1/0).", null)]
    private string atdSetAutoReleaseExcavatorsWhenIdle(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"AutoReleaseExcavatorsWhenIdle currently set to {AutoTerrainDesignationsMod.AutoReleaseExcavatorsWhenIdle}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetAutoReleaseExcavatorsWhenIdle(parsed);
        return $"[ATD] AutoReleaseExcavatorsWhenIdle set to {AutoTerrainDesignationsMod.AutoReleaseExcavatorsWhenIdle}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default for Auto-release trucks when idle on new towers (true/false, on/off, 1/0).", null)]
    private string atdSetAutoReleaseTrucksWhenIdle(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"AutoReleaseTrucksWhenIdle currently set to {AutoTerrainDesignationsMod.AutoReleaseTrucksWhenIdle}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetAutoReleaseTrucksWhenIdle(parsed);
        return $"[ATD] AutoReleaseTrucksWhenIdle set to {AutoTerrainDesignationsMod.AutoReleaseTrucksWhenIdle}.";
    }

    [ConsoleCommand(false, false, "Sets this world's default truck idle behavior (ParkAtTower, StayPut, HelpDumping, or SoftRelease).", null)]
    private string atdSetTruckIdlePolicy(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"TruckIdlePolicy currently set to {AutoTerrainDesignationsMod.TruckIdlePolicy}.");

        if (!System.Enum.TryParse(value, true, out TruckIdleBehavior parsed)
            || parsed < TruckIdleBehavior.ParkAtTower
            || parsed > TruckIdleBehavior.HelpDumping)
            return $"[ATD] Invalid truck idle behavior '{value}'. Use ParkAtTower, StayPut, HelpDumping, or SoftRelease.";

        AutoTerrainDesignationsMod.SetTruckIdlePolicy(parsed);
        return $"[ATD] TruckIdlePolicy set to {AutoTerrainDesignationsMod.TruckIdlePolicy}.";
    }

    [ConsoleCommand(false, false, "Sets the current world's Mine Tower dumping priority (1-15, or Passive for vanilla dumping).", null)]
    private string atdSetDumpingPriority(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"DumpingPriority currently set to {FormatDumpingPriority(AutoDepthDesignation.DumpingPriorityWorldDefault)}.");

        int parsed;
        if (string.Equals(value, "passive", StringComparison.OrdinalIgnoreCase))
            parsed = AutoDepthDesignation.DumpingPriorityPassive;
        else if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
            || parsed < 1 || parsed > AutoDepthDesignation.DumpingPriorityMaximum)
            return $"[ATD] Invalid dumping priority '{value}'. Use an integer from 1 to 15, or Passive.";

        AutoDepthDesignation.SetDumpingPriorityWorldDefault(parsed);
        return $"[ATD] DumpingPriority set to {FormatDumpingPriority(AutoDepthDesignation.DumpingPriorityWorldDefault)}.";
    }

    private static string FormatDumpingPriority(int priority) =>
        priority == AutoDepthDesignation.DumpingPriorityPassive
            ? "Passive"
            : priority.ToString(CultureInfo.InvariantCulture);

    [ConsoleCommand(false, false, "Sets the key used to enter corner designation mode (Unity KeyCode name, e.g. K, Alpha1, F1).", null)]
    private string atdSetCornerDesignationKey(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"CornerDesignationMode currently set to {AutoTerrainDesignationsMod.CornerDesignationMode.ToNiceStringLong()}.");

        if (!System.Enum.TryParse<KeyCode>(value, true, out KeyCode parsed))
            return $"[ATD] Unknown key '{value}'. Use a valid Unity KeyCode name (e.g. K, Alpha1, F1).";

        AutoTerrainDesignationsMod.SetCornerDesignationMode(AutoTerrainDesignationsMod.FromPrimaryKeys(parsed));
        return $"[ATD] CornerDesignationMode set to {AutoTerrainDesignationsMod.CornerDesignationMode.ToNiceStringLong()}.";
    }

    [ConsoleCommand(false, false, "Enables/disables the legacy straight-ramp generator fallback (true/false, on/off, 1/0).", null)]
    private string atdSetSuppressLegacyRamps(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"SuppressLegacyAccessRamps currently set to {AutoTerrainDesignationsMod.SuppressLegacyAccessRamps}.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetSuppressLegacyAccessRamps(parsed);
        return $"[ATD] SuppressLegacyAccessRamps set to {AutoTerrainDesignationsMod.SuppressLegacyAccessRamps}.";
    }

    [ConsoleCommand(false, false, "Sets the session-only A* access search mode (true/false, on/off, 1/0). A* is enabled by default and lasts for the current session.", "atd_set_access_astar")]
    private string atdSetAccessAStar(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"AccessAStar currently set to {AutoTerrainDesignationsMod.ExperimentalAccessUseAStar} for this session.");

        if (!TryParseConsoleBool(value, out bool parsed))
            return $"[ATD] Invalid value '{value}'. Use true/false, on/off, yes/no, or 1/0.";

        AutoTerrainDesignationsMod.SetExperimentalAccessUseAStar(parsed);
        return $"[ATD] AccessAStar set to {AutoTerrainDesignationsMod.ExperimentalAccessUseAStar} for this session.";
    }

    [ConsoleCommand(false, false, "Sets the estimated retained-memory ceiling for one access snapshot in MiB (128-8192). Use atd_save_settings to persist it in player preferences.", null)]
    private string atdSetAccessSnapshotMemoryCeiling(int? value = null)
    {
        if (!value.HasValue)
            return ReportCurrentValue($"AccessSnapshotMemoryCeilingMiB currently set to {AutoTerrainDesignationsMod.AccessSnapshotMemoryCeilingMiB}.");

        AutoTerrainDesignationsMod.SetAccessSnapshotMemoryCeilingMiB(value.Value);
        return $"[ATD] AccessSnapshotMemoryCeilingMiB set to {AutoTerrainDesignationsMod.AccessSnapshotMemoryCeilingMiB}. Use atd_save_settings to persist it.";
    }

    [ConsoleCommand(false, false, "Sets minBottomOreDensity for a purity level (0-4), clamped 0-1. Minimum ore/(ore+waste) ratio a zone must have to be included. E.g. atd_set_min_bottom_ore_density 2 0.25", null)]
    private string atdSetMinBottomOreDensity(int? level = null, float? value = null)
    {
        if (!level.HasValue && !value.HasValue)
            return ReportCurrentValue(AutoDepthDesignation.FormatPurityArrays());
        if (!level.HasValue || !value.HasValue)
            return "[ATD] Usage: atd_set_min_bottom_ore_density level value.";
        if (!AutoDepthDesignation.TrySetMinBottomOreDensityForLevel(level.Value, value.Value))
            return $"[ATD] Level {level.Value} out of range (0-{AutoDepthDesignation.PurityLevelCount - 1}).";
        return $"[ATD] minBottomOreDensity[{level.Value}] set to {value.Value}.";
    }

    [ConsoleCommand(false, false, "Sets minOrePurity ratio for a purity level (0-4), clamped 0-1. E.g. atd_set_min_ore_purity 2 0.25", null)]
    private string atdSetMinOrePurity(int? level = null, float? value = null)
    {
        if (!level.HasValue && !value.HasValue)
            return ReportCurrentValue(AutoDepthDesignation.FormatPurityArrays());
        if (!level.HasValue || !value.HasValue)
            return "[ATD] Usage: atd_set_min_ore_purity level value.";
        if (!AutoDepthDesignation.TrySetMinOrePurityForLevel(level.Value, value.Value))
            return $"[ATD] Level {level.Value} out of range (0-{AutoDepthDesignation.PurityLevelCount - 1}).";
        return $"[ATD] minOrePurity[{level.Value}] set to {value.Value}.";
    }

    [ConsoleCommand(false, false, "Sets minComponentSize for a purity level (0-4). E.g. atd_set_min_component_size 2 8", null)]
    private string atdSetMinComponentSize(int? level = null, int? value = null)
    {
        if (!level.HasValue && !value.HasValue)
            return ReportCurrentValue(AutoDepthDesignation.FormatPurityArrays());
        if (!level.HasValue || !value.HasValue)
            return "[ATD] Usage: atd_set_min_component_size level value.";
        if (!AutoDepthDesignation.TrySetMinComponentSizeForLevel(level.Value, value.Value))
            return $"[ATD] Level {level.Value} out of range (0-{AutoDepthDesignation.PurityLevelCount - 1}).";
        return $"[ATD] minComponentSize[{level.Value}] set to {value.Value}.";
    }

    [ConsoleCommand(true, true, "Save current player, ore quality and pathfinder preferences. Use This World to copy world settings to new-world defaults.", null)]
    private string atdSaveSettings()
    {
        if (AutoDepthDesignation.SavePlayerPreferences())
            return "[ATD] Player preferences saved.";
        return "[ATD] Failed to save settings. Check the log for details.";
    }

    [ConsoleCommand(false, false, "Analyzes one flat farming level-designation origin. Coordinates snap to the 4x4 designation origin.", null)]
    private string atdFarmingAnalyzeOrigin(int x, int y)
    {
        return AutoDepthDesignation.AnalyzeFarmingOriginForDebug(x, y);
    }

    [ConsoleCommand(false, false, "Dumps complete farming preparation/session and read-only analysis details for every mine tower.", null)]
    private string atdFarmingDumpAllTowers()
    {
        return AutoDepthDesignation.FormatAllTowersFarmingDesignationDump();
    }

    [ConsoleCommand(false, false, "Stage 2 debug: prepares one NeedsPreparation farming origin by replacing it with target-1 leveling.", null)]
    private string atdFarmingPrepareOrigin(int x, int y)
    {
        return AutoDepthDesignation.PrepareFarmingOriginForDebug(x, y);
    }

    [ConsoleCommand(false, false, "Stage 2 debug: restores the original level designation stored by atd_farming_prepare_origin.", null)]
    private string atdFarmingRestoreOrigin(int x, int y)
    {
        return AutoDepthDesignation.RestoreFarmingOriginForDebug(x, y);
    }

    [ConsoleCommand(true, true, "Reset player, ore and pathfinder preferences in memory. Use atd_save_settings to persist.", null)]
    private string atdResetToDefaults()
    {
        AutoDepthDesignation.ResetPlayerSettingsInMemory();
        return "[ATD] Player settings reset in memory. Use atd_save_settings to save them.";
    }

    [ConsoleCommand(false, false, "Lists all mine towers with their assigned vehicles and ATD auto-release state.", null)]
    private string atdGetAssignedVehicles()
    {
        return AutoDepthDesignation.FormatAssignedVehiclesDump();
    }

    [ConsoleCommand(false, false, "Gets or sets the session-only ATD diagnostic level. Allowed: default, warning, info, debug, trace.", "atd_diagnostic_level")]
    private string atdDiagnosticLevel(string value = "")
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"Diagnostic level: {AtdDiagnostics.Describe()}.");

        if (!AtdDiagnostics.TrySetSessionLevel(value, out string error))
            return $"[ATD] Invalid diagnostic level '{value}'. {error}";

        return $"[ATD] Diagnostic level set for this session: {AtdDiagnostics.Describe()}.";
    }

    [ConsoleCommand(false, false, "Toggles the cursor tile-position overlay (bottom-left corner) for this session. Optionally pass 'on' or 'off'; use atd_save_settings to persist it.", null)]
    private string atdCursorOverlay(string value = "")
    {
        bool current = AutoDepthDesignation.ShowCursorOverlay;
        if (!TryParseConsoleBool(value, out bool parsed))
            parsed = !current;
        AutoDepthDesignation.ShowCursorOverlay = parsed;
        return parsed
            ? "[ATD] Cursor overlay ON."
            : "[ATD] Cursor overlay OFF.";
    }

    [ConsoleCommand(false, false, "Toggles the fading explored-node frontier. Optionally pass 'on' or 'off'; use atd_save_settings to persist it.", null)]
    private string atdAccessSearchOverlay(string value = "")
    {
        bool current = AutoDepthDesignation.ShowExperimentalAccessSearchOverlay;
        if (!TryParseConsoleBool(value, out bool parsed))
            parsed = !current;
        AutoDepthDesignation.ShowExperimentalAccessSearchOverlay = parsed;
        if (!parsed)
            AutoDepthDesignation.ClearExperimentalAccessSearchOverlay();
        return parsed
            ? "[ATD] Access search overlay ON. Re-run accessway generation to populate it."
            : "[ATD] Access search overlay OFF.";
    }

    [ConsoleCommand(false, false, "Toggles the persistent sparse P-field trace. Optionally pass 'on' or 'off'; use atd_save_settings to persist it.", null)]
    private string atdAccessPotentialOverlay(string value = "")
    {
        bool current = AutoDepthDesignation
            .ShowExperimentalAccessPotentialOverlay;
        if (!TryParseConsoleBool(value, out bool parsed))
            parsed = !current;
        AutoDepthDesignation.ShowExperimentalAccessPotentialOverlay = parsed;
        if (!parsed)
            AutoDepthDesignation
                .ClearExperimentalAccessPotentialOverlay();
        return parsed
            ? "[ATD] Access P-field overlay ON. Re-run accessway generation to populate it."
            : "[ATD] Access P-field overlay OFF.";
    }

    [ConsoleCommand(false, false, "Clears all stored ATD diagnostic overlays without changing which overlays are enabled.", null)]
    private string atdClearDiagnosticOverlays()
    {
        AutoDepthDesignation.ClearDiagnosticOverlays();
        return "[ATD] Diagnostic overlays cleared.";
    }

    [ConsoleCommand(false, false, "Loads the current laboratory ore-spike marker CSV, or clears its persistent overlay.", "atd_ore_spike_review_markers")]
    private string atdOreSpikeReviewMarkers(string action = "load")
    {
        if (string.Equals(action, "clear", StringComparison.OrdinalIgnoreCase)
            || string.Equals(action, "off", StringComparison.OrdinalIgnoreCase))
        {
            AutoDepthDesignation.ClearOreSpikeReviewMarkers();
            return "[ATD] Ore-spike review markers cleared.";
        }
        return AutoDepthDesignation.LoadOreSpikeReviewMarkers();
    }

    [ConsoleCommand(false, false, "Toggles a persistent V2 Mega-handoff overlay for the latest access search: red = locally pathable but disconnected from the tower, green = tower-reachable, cyan = selected route. Session-only.", null)]
    private string atdV2PathabilityOverlay(string value = "")
    {
        bool current = AutoDepthDesignation.ShowV2PathabilityOverlay;
        if (!TryParseConsoleBool(value, out bool parsed))
            parsed = !current;
        AutoDepthDesignation.ShowV2PathabilityOverlay = parsed;
        if (!parsed)
            AutoDepthDesignation.ClearV2PathabilityOverlay();
        return parsed
            ? "[ATD] V2 Mega pathability overlay ON. Re-run accessway generation to populate it."
            : "[ATD] V2 Mega pathability overlay OFF.";
    }

    [ConsoleCommand(false, false, "Toggles the access-cluster overlay: identity, state, origin count, arithmetic center, and tied center roots. Optionally pass 'on' or 'off'; use atd_save_settings to persist it.", null)]
    private string atdAccessClusterOverlay(string value = "")
    {
        bool current = AutoDepthDesignation.ShowAccessClusterOverlay;
        if (!TryParseConsoleBool(value, out bool parsed))
            parsed = !current;
        AutoDepthDesignation.ShowAccessClusterOverlay = parsed;
        if (!parsed)
            AutoDepthDesignation.ClearAccessClusterOverlay();
        return parsed
            ? "[ATD] Access cluster overlay ON. Re-run designation generation to populate it."
            : "[ATD] Access cluster overlay OFF.";
    }

    [ConsoleCommand(false, false, "Toggles the developer-only mining hazard fence-post preview for this world. Optionally pass 'on' or 'off'; the setting is saved with the world.", "atd_mining_hazard_fence_preview")]
    private string atdMiningHazardFencePreview(string value = "")
    {
        bool current = AutoDepthDesignation.MiningHazardFencePreviewEnabled;
        if (string.IsNullOrWhiteSpace(value))
            value = (!current).ToString();
        if (!TryParseConsoleBool(value, out bool parsed))
            return "[ATD] Invalid value. Use true/false, on/off, yes/no, or 1/0.";

        AutoDepthDesignation.SetMiningHazardFencePreviewEnabled(parsed);
        return parsed
            ? "[ATD] Mining hazard fence-post preview ON."
            : "[ATD] Mining hazard fence-post preview OFF.";
    }

    [ConsoleCommand(false, false, "Builds the access useful-height hull and prunes generated-profile centers for newly created snapshots. Session-only. Optionally pass 'on' or 'off'.", null)]
    private string atdAccessHeightEnvelope(string value = "")
    {
        bool current = AutoTerrainDesignationsMod.ExperimentalAccessUsefulHeightEnvelope;
        if (!TryParseConsoleBool(value, out bool parsed))
            parsed = !current;
        AutoTerrainDesignationsMod.SetExperimentalAccessUsefulHeightEnvelope(parsed);
        return parsed
            ? "[ATD] Access useful-height hull and V1/V2 center pruning ON."
            : "[ATD] Access useful-height hull and V1/V2 center pruning OFF.";
    }

    [ConsoleCommand(false, false, "Sets the session-only V1 fixed-endpoint lower hull extension. Nonnegative; rounded to 1/32 height. Default 1.0. Applies to newly built snapshots.", "atd_access_height_envelope_v1_lower_allowance")]
    private string atdAccessHeightEnvelopeV1LowerAllowance(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"V1 fixed-endpoint lower hull extension currently set to {AutoTerrainDesignationsMod.ExperimentalAccessV1HeightEnvelopeLowerAllowance}.");

        if (!TryParseConsoleFloat(value, out float parsed))
            return $"[ATD] Invalid V1 lower allowance '{value}'. Use a finite nonnegative number, for example 1.0.";
        if (!AutoTerrainDesignationsMod
                .TrySetExperimentalAccessV1HeightEnvelopeLowerAllowance(parsed))
            return $"[ATD] Invalid V1 lower allowance '{value}'. Use a finite nonnegative number, for example 1.0.";
        return $"[ATD] V1 fixed-endpoint lower hull extension set to {AutoTerrainDesignationsMod.ExperimentalAccessV1HeightEnvelopeLowerAllowance}. New snapshots will use this value.";
    }

    [ConsoleCommand(false, false, "Sets the session-only V2 fixed-endpoint lower hull extension. Nonnegative; rounded to 1/32 height. Default 1.5. Applies to newly built snapshots.", "atd_access_height_envelope_v2_lower_allowance")]
    private string atdAccessHeightEnvelopeV2LowerAllowance(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"V2 fixed-endpoint lower hull extension currently set to {AutoTerrainDesignationsMod.ExperimentalAccessV2HeightEnvelopeLowerAllowance}.");

        if (!TryParseConsoleFloat(value, out float parsed))
            return $"[ATD] Invalid V2 lower allowance '{value}'. Use a finite nonnegative number, for example 1.5.";
        if (!AutoTerrainDesignationsMod
                .TrySetExperimentalAccessV2HeightEnvelopeLowerAllowance(parsed))
            return $"[ATD] Invalid V2 lower allowance '{value}'. Use a finite nonnegative number, for example 1.5.";
        return $"[ATD] V2 fixed-endpoint lower hull extension set to {AutoTerrainDesignationsMod.ExperimentalAccessV2HeightEnvelopeLowerAllowance}. New snapshots will use this value.";
    }

    [ConsoleCommand(false, false, "Sets the session-only V1 fixed-endpoint upper hull extension. Nonnegative; rounded to 1/32 height. Default 1.0. Applies to newly built snapshots.", "atd_access_height_envelope_v1_upper_allowance")]
    private string atdAccessHeightEnvelopeV1UpperAllowance(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"V1 fixed-endpoint upper hull extension currently set to {AutoTerrainDesignationsMod.ExperimentalAccessV1HeightEnvelopeUpperAllowance}.");

        if (!TryParseConsoleFloat(value, out float parsed))
            return $"[ATD] Invalid V1 upper allowance '{value}'. Use a finite nonnegative number, for example 1.0.";
        if (!AutoTerrainDesignationsMod
                .TrySetExperimentalAccessV1HeightEnvelopeUpperAllowance(parsed))
            return $"[ATD] Invalid V1 upper allowance '{value}'. Use a finite nonnegative number, for example 1.0.";
        return $"[ATD] V1 fixed-endpoint upper hull extension set to {AutoTerrainDesignationsMod.ExperimentalAccessV1HeightEnvelopeUpperAllowance}. New snapshots will use this value.";
    }

    [ConsoleCommand(false, false, "Sets the session-only V2 fixed-endpoint upper hull extension. Nonnegative; rounded to 1/32 height. Default 1.5. Applies to newly built snapshots.", "atd_access_height_envelope_v2_upper_allowance")]
    private string atdAccessHeightEnvelopeV2UpperAllowance(string? value = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ReportCurrentValue($"V2 fixed-endpoint upper hull extension currently set to {AutoTerrainDesignationsMod.ExperimentalAccessV2HeightEnvelopeUpperAllowance}.");

        if (!TryParseConsoleFloat(value, out float parsed))
            return $"[ATD] Invalid V2 upper allowance '{value}'. Use a finite nonnegative number, for example 1.5.";
        if (!AutoTerrainDesignationsMod
                .TrySetExperimentalAccessV2HeightEnvelopeUpperAllowance(parsed))
            return $"[ATD] Invalid V2 upper allowance '{value}'. Use a finite nonnegative number, for example 1.5.";
        return $"[ATD] V2 fixed-endpoint upper hull extension set to {AutoTerrainDesignationsMod.ExperimentalAccessV2HeightEnvelopeUpperAllowance}. New snapshots will use this value.";
    }

    private static string ReportCurrentValue(string message)
    {
        AutoDepthDesignation.s_log.Info(message);
        return $"[ATD] {message}";
    }

    private static bool TryParseConsoleBool(string? value, out bool parsed)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "true":
            case "on":
            case "yes":
            case "1":
                parsed = true;
                return true;
            case "false":
            case "off":
            case "no":
            case "0":
                parsed = false;
                return true;
            default:
                parsed = false;
                return false;
        }
    }

    private static bool TryParseConsoleFloat(string? value, out float parsed)
    {
        string text = (value ?? string.Empty).Trim();
        return float.TryParse(
                text, NumberStyles.Float, CultureInfo.InvariantCulture,
                out parsed)
            || float.TryParse(
                text, NumberStyles.Float, CultureInfo.CurrentCulture,
                out parsed);
    }
}
