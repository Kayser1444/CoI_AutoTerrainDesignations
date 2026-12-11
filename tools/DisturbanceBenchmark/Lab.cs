// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Mafi;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.SaveGame;
using Mafi.Unity;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Console;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mathf = UnityEngine.Mathf;
using Vector2 = UnityEngine.Vector2;

namespace AutoTerrainDesignations;

// Explicit test build only. Use paused test worlds and save only to a new fixture.
[GlobalDependency(RegistrationMode.AsSelf, false, false)]
public sealed class DisturbanceLab
{
    private readonly IMain m_main;
    private readonly SaveManager m_saves;

    [ConsoleCommand(true, true, "Exercise the fence checkbox in the world settings tab.", "atd_bench_fence_checkbox")]
    private string TestFenceCheckbox()
    {
        var tab = AtdModSettingsTab.BuildWorldSettingsTab().BuildContent();
        IEnumerable<Mafi.Unity.UiToolkit.Component.UiComponent> Walk(Mafi.Unity.UiToolkit.Component.UiComponent element)
        {
            yield return element;
            foreach (var child in element.AllChildren)
                foreach (var descendant in Walk(child)) yield return descendant;
        }
        string label = AtdLocalization.SettingsHazardFenceLabel.TranslatedString;
        var toggle = Walk(tab).OfType<Mafi.Unity.UiToolkit.Library.Toggle>().Single(t =>
            Walk(t).Any(child => child is Mafi.Unity.UiToolkit.Library.Label text && text.GetText().Value == label));
        bool saved = AutoDepthDesignation.HazardFenceEnabled;
        if (toggle.GetValue() != saved) return "Fence checkbox initial value mismatch";
        toggle.clicked();
        bool changed = AutoDepthDesignation.HazardFenceEnabled != saved;
        toggle.clicked();
        return changed && AutoDepthDesignation.HazardFenceEnabled == saved ? $"Fence checkbox verified: {label}" : "Fence checkbox failed";
    }

    public DisturbanceLab(IMain main, SaveManager saves)
    {
        m_main = main;
        m_saves = saves;
    }

    [ConsoleCommand(true, true, "Save a new preview fixture or reload it with ATD removed.", "atd_bench_preview_save")]
    private string TestSave(string action, string name)
    {
        if (!name.StartsWith("ATD-35-", StringComparison.Ordinal) || name.Length > 64
            || name.Any(ch => !char.IsLetterOrDigit(ch) && ch != '-')
            || m_main.IsInitializingScene || m_saves.IsSavePending)
            return "Expected an idle world and an ATD-35- fixture name.";
        SaveFileInfo? match = null;
        foreach (var group in m_main.FileSystemHelper.GetAllSavesGroupedAndSorted())
            if (group.GameName == m_saves.GameName)
                foreach (var save in group.Saves)
                    if (save.NameNoExtension == name && !save.IsRecoverySave) match = save;
        if (action == "create" && !match.HasValue)
        {
            m_saves.RequestGameSave(name);
            return $"Creating preview fixture {name}";
        }
        if (action == "without" && match.HasValue)
        {
            var mods = m_main.LoadedMods.Where(mod => !mod.Manifest.IsCoreMod &&
                mod.Manifest.Id != "AutoTerrainDesignations").Select(mod =>
                m_main.AvailableMods.Single(available => available.Manifest.Id == mod.Manifest.Id)).ToImmutableArray();
            m_main.LoadGame(match.Value, mods);
            return $"Loading preview fixture {name} without ATD";
        }
        return "Unexpected fixture name or action.";
    }

    [ConsoleCommand(true, true, "Run a detached terrain overlay case. See tools/DisturbanceBenchmark.", "atd_bench_case")]
    private string Run(string tag, string shape, string view, string mode) =>
        AutoDepthDesignation.RunBenchmark(tag, shape, view, mode);

    [ConsoleCommand(true, true, "Change one tower in a disposable paused test. Restore before exiting without saving.", "atd_bench_tower")]
    private string Tower(string action) => AutoDepthDesignation.BenchmarkTower(action);
}

public static partial class AutoDepthDesignation
{
    internal static string BenchmarkTower(string action) =>
        s_miningHazardOverlay?.ChangeBenchmarkTower(action) ?? "No world loaded.";

    internal static string RunBenchmark(string tag, string shape, string view, string mode)
    {
        bool fence = view == "fence" || view.EndsWith("-fence", StringComparison.Ordinal);
        if (fence) view = view == "fence" ? "none" : view.Substring(0, view.Length - "-fence".Length);
        SetHazardFenceEnabled(fence);
        bool baseline = view == "baseline" || view == "posts";
        var renderer = baseline ? s_miningBaseline : s_miningHazardOverlay;
        if (renderer == null)
            return "Load a test world.";
        s_overlayMode = baseline ? OverlayMode.Baseline : OverlayMode.Settings;
        SetMiningHazardFencePreviewEnabled(view == "posts" || view == "preview" || view.EndsWith("-preview", StringComparison.Ordinal));
        SetMiningHazardOverlayEnabled(view == "both" || view == "cut" || view == "cut-preview" || view == "both-preview");
        SetDumpingHazardOverlayEnabled(view == "both" || view == "fill" || view == "fill-preview" || view == "both-preview");
        s_measureDisturbance = mode != "plain";
        renderer.SelectCase(tag, shape, mode);
        return $"Lab start {tag} shape={shape} view={view} mode={mode} budgetMs={(baseline ? 30 : renderer.LabBudget)}";
    }

    private sealed partial class MiningHazardOverlayRuntime
    {
        private MineTower? m_testTower;
        private LooseProductProto[]? m_original;
        private PolygonTerrainArea2i? m_originalArea;
        private LooseProductProto[]? m_originalGlobal;

        public string ChangeBenchmarkTower(string action)
        {
            if (action == "verify") return VerifyTowerUpdate();
            if (action == "lod-auto") return m_published?.Fence?.ForceFenceLod(-1) ?? "Fence unavailable";
            if (action.StartsWith("lod-") && int.TryParse(action.Substring(4), out int level) && level >= 0 && level <= 2)
                return m_published?.Fence?.ForceFenceLod(level) ?? "Fence unavailable";
            if (m_testTower == null)
            {
                var counts = new Dictionary<MineTower, int>();
                foreach (var cell in m_manager.Designations)
                    if (cell.Prototype == s_dumpingProto)
                        foreach (var owner in cell.ManagedByTowers)
                            if (owner is MineTower t && t.IsEnabled && !t.IsDestroyed)
                                counts[t] = counts.TryGetValue(t, out int n) ? n + 1 : 1;
                m_testTower = counts.OrderByDescending(p => p.Value).First().Key;
                m_original = m_testTower.DumpableProducts.OfType<LooseProductProto>().ToArray();
            }
            var products = s_protosDb!.All<LooseProductProto>()
                .Where(p => p.CanBeOnTerrain && p.TerrainMaterial.HasValue)
                .OrderBy(p => DumpingRulesSnapshot.MarkerSlope(p.TerrainMaterial.Value)).ToArray();
            switch (action)
            {
                case "area-away":
                    m_originalArea ??= m_testTower.Area;
                    m_testTower.SetNewArea(PolygonTerrainArea2i.FromRectOriginSize(new Tile2i(128, 128), new RelTile2i(4, 4)));
                    return "Tower test area-away";
                case "area-back":
                    if (!m_originalArea.HasValue) return "No area captured";
                    m_testTower.SetNewArea(m_originalArea.Value);
                    return "Tower test area-back";
                case "area-same":
                    m_testTower.SetNewArea(m_testTower.Area);
                    return "Tower test area-same";
                case "global-steep":
                case "global-restore":
                    var global = m_dumpingManager!;
                    m_originalGlobal ??= global.ProductsAllowedToDump.OfType<LooseProductProto>().ToArray();
                    var allowed = action == "global-restore" ? m_originalGlobal : new[] { products.Last() };
                    foreach (var product in global.ProductsAllowedToDump.OfType<LooseProductProto>().Except(allowed).ToArray())
                        global.RemoveProductToDump(product);
                    foreach (var product in allowed.Where(p => !global.ProductsAllowedToDump.Contains(p)))
                        global.AddProductToDump(product);
                    return $"Tower test {action}";
                case "pause":
                case "enable":
                    m_testTower.SetPaused(action == "pause");
                    return $"Tower test {action}";
                case "steep": case "shallow": case "restore": break;
                default: return "Unknown tower benchmark action";
            }
            var desired = action == "restore" ? m_original! :
                new[] { action == "steep" ? products.Last() : products.First() };
            foreach (var product in m_testTower.DumpableProducts.OfType<LooseProductProto>().Except(desired).ToArray())
                m_testTower.RemoveProductToDump(product);
            foreach (var product in desired.Where(p => !m_testTower.DumpableProducts.Contains(p)))
                m_testTower.AddProductToDump(product);
            return $"Tower test {action} id={m_testTower.Id} products={string.Join(",", desired.Select(p => p.Id))}";
        }

        private string VerifyTowerUpdate()
        {
            var display = m_published;
            if (display?.Coverage.History == null || display.Revision != m_revision)
                return "Tower verification needs a completed case.";
            if (m_expectedCoverage != null && !ReferenceEquals(m_expectedCoverage, display.Coverage))
                return "Tower verification coverage replaced during view change";
            var rules = new DumpingRulesSnapshot(m_dumpingManager);
            var inputs = BenchmarkInputs().Where(d => rules.Include(d)).ToDictionary(d => d.OriginTileCoord);
            ApplyLabMaterial(rules);
            if (!TryPrepareDisturbanceProjection(inputs, rules, null, out var job, out var output, out var error))
                return error;
            while (job.MoveNext()) { }
            if (!string.IsNullOrEmpty(output.FailureReason)) return output.FailureReason;
            var full = output.Disturbance!;
            var fills = full.FillSurfaceFloors;
            var cuts = full.CutSupportCeilings;
            var replay = new ProjectedDesignationDisturbance();
            foreach (var trace in display.Coverage.History.Traces.Values)
                foreach (var item in trace.Fill.Work)
                    replay.AddHeight(Access.AccessSideRayOperation.Fill, item.Tile, item.Height);
            var visibleCuts = new HashSet<Tile2i>(cuts.Keys);
            var visibleFills = new HashSet<Tile2i>(fills.Keys);
            var hidden = new HashSet<Tile2i>();
            foreach (var _ in FindSmallHazardAreas(visibleCuts, visibleFills, hidden)) { }
            visibleCuts.ExceptWith(hidden);
            visibleFills.ExceptWith(hidden);
            foreach (var done in inputs.Values.Where(d => d.IsFulfilled))
            {
                var trace = display.Coverage.History.Traces[done.OriginTileCoord];
                if (trace.Exposed != 0 || trace.Cut.Work.Count != 0 || trace.Fill.Work.Count != 0)
                    return "Tower verification traced a fulfilled designation";
            }
            if (!display.Coverage.SmallAreas.SetEquals(hidden)
                || !display.Coverage.CutTiles.SetEquals(visibleCuts) || !display.Coverage.FillTiles!.SetEquals(visibleFills)
                || !display.Coverage.Conflicts!.SetEquals(OpposingWorkTiles(cuts, fills).Except(hidden))
                || !fills.All(p => replay.FillSurfaceFloors.TryGetValue(p.Key, out float h) && h == p.Value)
                || !cuts.All(p => display.Coverage.History.Cuts.TryGetValue(p.Key, out float h) && h == p.Value))
                return "Tower verification surface mismatch";
            int count = 0;
            if ((display.Fence?.IsShown ?? false) != FenceVisible || (display.Preview?.IsShown ?? false) != PreviewVisible)
                return "Tower verification fence visibility mismatch";
            if (FenceVisible || PreviewVisible)
            {
                var perimeter = VerifyPerimeter(visibleCuts, visibleFills,
                    display.Coverage.Conflicts!, inputs.Keys);
                var land = new LandFence(perimeter, m_manager.TerrainManager);
                var terrain = m_manager.TerrainManager;
                int allSpans = perimeter.Loops.Sum(loop => loop.Posts.Count);
                if (m_shape == "mapedge" && land.Spans.Count == allSpans)
                    return "Tower verification failed to exclude map edge";
                foreach (var span in land.Spans)
                {
                    int steps = Mathf.CeilToInt(Vector2.Distance(span.A, span.B) * 16);
                    for (int i = 0; i <= steps; i++)
                    {
                        var p = Vector2.Lerp(span.A, span.B, (float)i / steps);
                        var tile = new Tile2i(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));
                        if (tile.X < 0 || tile.Y < 0 || tile.X >= terrain.TerrainSize.X || tile.Y >= terrain.TerrainSize.Y
                            || terrain.IsOceanOrOnMapBoundary(terrain.GetTileIndex(tile))) return "Tower verification span crosses water or map edge";
                    }
                }
                LogInfo($"Fence land check {m_shape}: retained {land.Spans.Count}/{allSpans} spans, {land.Anchors.Count} posts, {land.Terminals.Count} terminals, {land.Signs.Count} signs.");
                if (m_shape == "overlap" || m_shape == "live")
                {
                    foreach (var group in land.Signs.GroupBy(s => s.Value.Landslide))
                    {
                        var sign = group.OrderBy(s => (s.Key - new Vector2(369, 144)).sqrMagnitude).First();
                        var center = ToSurfacePoint(sign.Key, terrain) + UnityEngine.Vector3.up * sign.Value.Height;
                        var normal = land.Outward[sign.Key];
                        foreach (var side in new[] { 1, -1 })
                        {
                            var eye = center + normal * (5 * side) + UnityEngine.Vector3.up * 2;
                            var rot = UnityEngine.Quaternion.LookRotation(center - eye);
                            string label = side == 1 ? "sign" : "back";
                            LogInfo(FormattableString.Invariant($"Fence {label} {group.Key} pose={eye.x},{eye.y},{eye.z},{rot.x},{rot.y},{rot.z},{rot.w}"));
                        }
                    }
                }
                if (m_shape == "overlap" && land.Anchors.Count > 0)
                {
                    var p = land.Anchors.OrderBy(p => (p - new Vector2(369, 144)).sqrMagnitude).First();
                    var ground = ToSurfacePoint(p, terrain);
                    LogInfo(FormattableString.Invariant($"Timber closeup target={ground.x},{ground.y},{ground.z}"));
                }
                if (PreviewVisible && !display.Preview!.MatchesPreview(land.Anchors, m_manager.TerrainManager))
                    return "Tower verification preview mismatch";
                if (FenceVisible && !display.Fence!.MatchesFence(land, m_manager.TerrainManager, m_timberMaterial, m_signMaterial, m_stopSignMaterial))
                    return "Tower verification fence geometry mismatch";
                if (m_shape == "mapedge" || m_shape == "live")
                    ReportPerimeterLocation(perimeter);
            }
            if (display.BuiltLayers == DisturbanceLayers.None && m_lastLayers == DisturbanceLayers.None)
                return $"Tower verified preview coverage {visibleCuts.Count + visibleFills.Count - display.Coverage.Overlap}";
            foreach (var (tile, pattern) in DisturbanceMarkings(display.Coverage.CutTiles, display.Coverage.FillTiles, display.Coverage.Conflicts))
            {
                var key = (pattern, new UnityEngine.Vector2Int(tile.X / ChunkSize, tile.Y / ChunkSize));
                if (!display.Groups.TryGetValue(key, out var group) || !group.Contains(tile)
                    || (VisiblePattern(pattern, m_lastLayers).HasValue && !display.Views.ContainsKey(key)))
                    return $"Tower verification chunk mismatch at {tile}";
                count++;
            }
            return display.Groups.Values.Sum(g => g.Count) == count
                ? $"Tower verified {count} tiles against full rebuild" : "Tower verification extra tiles";
        }

        private string m_tag = "", m_shape = "live";
        private DisturbanceCoverage? m_expectedCoverage;
        public int LabBudget { get; private set; } = MarkerProjectionBudgetMs;

        public void SelectCase(string tag, string shape, string mode)
        {
            m_expectedCoverage = mode == "view" ? m_published?.Coverage : null;
            m_tag = tag;
            m_shape = shape;
            LabBudget = mode switch
            {
                "ms2" => 2, "ms8" => 8, "ms15" => 15, "ms30" => 30,
                "edit" or "view" => LabBudget,
                _ => MarkerProjectionBudgetMs
            };
            if (mode == "view")
                return;
            if (mode != "edit")
                DiscardForBenchmark();
            Interlocked.Increment(ref m_revision);
        }

        // Override only the detached snapshot. Simulate a single allowed
        // product without modifying a tower or the world's global rules.
        private void ApplyLabMaterial(DumpingRulesSnapshot? rules)
        {
            if (rules == null || (m_shape != "steep" && m_shape != "tower-steep"))
                return;
            rules.Slopes[new Tile2i(368, 144)] = s_protosDb!.All<LooseProductProto>()
                .Where(product => product.TerrainMaterial.HasValue)
                .Max(product => DumpingRulesSnapshot.MarkerSlope(product.TerrainMaterial.Value));
        }

        private IEnumerable<TerrainDesignation> BenchmarkInputs()
        {
            // Actual manager order, then optional detached edits. No manager
            // writes, tower setting changes, or modifications to live entries.
            if (m_shape == "live" || m_shape.StartsWith("live-", StringComparison.Ordinal))
            {
                foreach (var designation in m_manager.Designations)
                    yield return designation;
                if (m_shape == "live")
                    yield break;
            }
            bool golden = m_shape.StartsWith("live-g", StringComparison.Ordinal);
            var origin = golden ? new Tile2i(348, 244) : new Tile2i(368, 144);
            int height = (int)m_manager.TerrainManager.GetHeight(origin).Value.ToFloat();
            TerrainDesignation Flat(int x, int y, bool fill, int delta) =>
                new TerrainDesignation(fill ? s_dumpingProto! : s_miningProto!,
                    BuildFlatLevelDesignationData(origin + new RelTile2i(x, y), height + delta));
            switch (m_shape)
            {
                case "building-fence":
                    var site = s_entitiesManager!.GetAllEntitiesOfType<MineTower>().First(t => t.IsEnabled && !t.IsDestroyed);
                    var position = site.Position2f.Tile2i;
                    var cell = new Tile2i(position.X / 4 * 4, position.Y / 4 * 4);
                    var ground = ToSurfacePoint(position, m_manager.TerrainManager);
                    LogInfo(FormattableString.Invariant($"Fence building target={ground.x},{ground.y},{ground.z}"));
                    yield return new TerrainDesignation(s_dumpingProto!, BuildFlatLevelDesignationData(cell,
                        6 + (int)m_manager.TerrainManager.GetHeight(cell).Value.ToFloat()));
                    break;
                case "mapedge":
                    // A detached fill eight tiles inside the eastern boundary.
                    // Choose the highest point on that side for camera inspection.
                    var map = m_manager.TerrainManager;
                    int east = (map.TerrainSize.X - 8) / 4 * 4;
                    var rim = Enumerable.Range(1, map.TerrainSize.Y / 4 - 2)
                        .Select(i => new Tile2i(east, i * 4))
                        .OrderByDescending(t => map.GetHeight(t).Value.ToFloat()).First();
                    int target = 20 + (int)map.GetHeight(rim).Value.ToFloat();
                    yield return new TerrainDesignation(s_dumpingProto!, BuildFlatLevelDesignationData(rim, target));
                    break;
                case "generated-overlap":
                    var owned = new HashSet<Tile2i>(s_generatedDesignationOriginsByTowerEntityId.Values.SelectMany(v => v));
                    var terrain = m_manager.TerrainManager;
                    var cut = m_manager.Designations.First(d => d.Prototype == s_miningProto
                        && owned.Contains(d.OriginTileCoord) && d.OriginTileCoord.X > 12
                        && terrain.GetHeight(d.OriginTileCoord).Value.ToFloat() - d.Data.OriginTargetHeight.Value >= 3);
                    yield return cut;
                    var dumpAt = cut.OriginTileCoord + new RelTile2i(-8, 0);
                    int dumpHeight = 16 + (int)Math.Max(terrain.GetHeight(cut.OriginTileCoord).Value.ToFloat(),
                        terrain.GetHeight(dumpAt).Value.ToFloat());
                    yield return new TerrainDesignation(s_dumpingProto!, BuildFlatLevelDesignationData(dumpAt, dumpHeight));
                    break;
                case "empty":
                    yield break;
                case "live-gzero":
                    yield return new TerrainDesignation(s_levelingProto!, BuildFlatLevelDesignationData(origin, height));
                    break;
                case "level":
                    var low = new HeightTilesI(height - 4);
                    var high = new HeightTilesI(height + 4);
                    yield return new TerrainDesignation(s_levelingProto!, new DesignationData(origin, low, high, high, low));
                    break;
                case "small":
                case "small-add":
                    for (int y = 0; y < 8; y += 4)
                    for (int x = 0; x < 8; x += 4)
                        yield return Flat(x, y, false, -4);
                    if (m_shape == "small-add")
                        yield return Flat(8, 0, false, -4);
                    break;
                case "landfill":
                    for (int y = 0; y < 96; y += 4)
                    for (int x = 0; x < 96; x += 4)
                        yield return Flat(x, y, true, 8);
                    break;
                case "adjacent":
                case "overlap":
                    yield return Flat(0, 0, true, 4);
                    yield return Flat(m_shape == "adjacent" ? 4 : 8, 0, false, -4);
                    break;
                case "tower":
                case "tower-steep":
                case "towers":
                    var fill = Flat(0, 0, true, 4);
                    foreach (var tower in s_entitiesManager!.GetAllEntitiesOfType<MineTower>()
                        .Where(t => t.IsEnabled && !t.IsDestroyed).Take(m_shape == "towers" ? 2 : 1))
                        fill.AddManagingTower(tower);
                    yield return fill;
                    break;
                case "live-cut":
                case "live-gcut":
                    yield return Flat(0, 0, false, -4);
                    break;
                case "dump":
                case "steep":
                case "live-dump":
                case "live-gdump":
                    yield return Flat(0, 0, true, 4);
                    break;
                default: throw new ArgumentException(m_shape);
            }
        }

        private void ReportBenchmark(Display display)
        {
            if (m_tag.Length == 0)
                return;
            // Order-independent digest after publication, outside the clocks.
            static string Digest(HashSet<Tile2i>? tiles)
            {
                ulong hash = 0;
                if (tiles != null)
                    foreach (var tile in tiles)
                    {
                        ulong key = ((ulong)(uint)tile.X << 32) | (uint)tile.Y;
                        key = (key ^ (key >> 30)) * 0xbf58476d1ce4e5b9UL;
                        key = (key ^ (key >> 27)) * 0x94d049bb133111ebUL;
                        hash ^= key ^ (key >> 31);
                    }
                return hash.ToString("x16");
            }
            var p = m_shape.StartsWith("live-g", StringComparison.Ordinal)
                ? new Tile2i(348, 244) : new Tile2i(368, 144);
            float slope = 0;
            m_rules?.Slopes.TryGetValue(p, out slope);
            LogInfo($"Lab done {m_tag} shape={m_shape} cuts={display.Coverage.CutTiles.Count} fills={display.Coverage.FillTiles?.Count ?? 0}"
                + $" shared={display.Coverage.Overlap} warnings={display.Coverage.Conflicts?.Count ?? 0}"
                + $" digest={Digest(display.Coverage.CutTiles)}/{Digest(display.Coverage.FillTiles)}/{Digest(display.Coverage.Conflicts)}"
                + $" h={m_manager.TerrainManager.GetHeight(p).Value.ToFloat()} slope={slope} {m_rules}");
        }
    }
}
