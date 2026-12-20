#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Core.SaveGame;
using Mafi.Unity.InputControl;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Large writes and save tests are intentionally limited to disposable
    // copies, never the pinned regression save or an ordinary playthrough.
    private static TerrainClipboard IdleClipboardLab()
    {
        if (!s_regressionPaused || s_selectionLabResolver is not { } resolver
            || !resolver.Resolve<SaveManager>().GameName.StartsWith("ATD-Clipboard-Lab-", StringComparison.Ordinal)
            || s_clipboard is not { } clipboard || clipboard.IsActive || clipboard.History.Count != 0
            || clipboard.Native.m_context.InputMgr.ActiveControllers.Any(c => c.Config.Group == ControllerGroup.Tool)
            || !s_terrainEdits.IsEmpty || s_farmlandSaveSuspended || s_farmlandIntent.Count != 0
            || GetPendingFarmPlacementBatchCount() != 0)
            throw new InvalidOperationException("Use a fresh paused ATD-Clipboard-Lab- copy with no open tools, clipboard or farms.");
        return clipboard;
    }

    private const string BenchLog = "[ATD Regression] terrain-bench ";

    internal static void TestTerrainBenchmark(string shape)
    {
        try
        {
            var clipboard = IdleClipboardLab();
            var (pattern, cols, rows) = TerrainDesignationPatternFixtures.BenchmarkPattern(shape);
            clipboard.Benchmark(shape, pattern, cols, rows);
        }
        catch (Exception ex) { s_log.Warning(BenchLog + "FAIL " + ex); }
    }

    private sealed partial class TerrainClipboard
    {
        internal void Benchmark(string shape, TerrainDesignationPattern pattern, int cols, int rows)
        {
            StoreTerrain(pattern);
            try
            {
                ShowTerrain();
                var plan = m_preview.Measure(shape, cols, rows, out string measurements);
                s_terrainEdits.Enqueue(new TerrainEdit(new MeasuredPaste(m_world, plan, measurements)));
            }
            finally
            {
                if (m_active) m_input.DeactivateController(this);
                History = new ClipboardHistory();
            }
        }
    }

    private static string TimeClipboardStep(Action step)
    {
        var clock = new Stopwatch();
        // The shipping Unity Mono runtime reports zero per-thread bytes
        // even for a newly allocated 16k-cell plan. Keep heap deltas separate.
        int collections = GC.CollectionCount(0);
        long heap = GC.GetTotalMemory(false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        clock.Start();
        step();
        clock.Stop();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        long delta = GC.GetTotalMemory(false) - heap;
        var memory = before > 0 ? $"{bytes}B" : $"heap{delta:+0;-0;0}B/gc{GC.CollectionCount(0) - collections}";
        return FormattableString.Invariant($"{clock.Elapsed.TotalMilliseconds:F2}ms/{memory}");
    }

    private sealed partial class TerrainPastePreview
    {
        internal TerrainCopyPlan Measure(string shape, int cols, int rows, out string measurements)
        {
            var terrain = m_cursor.TerrainManager;
            var origin = SnapToDesignationGrid(terrain.MinOnLimits.AddXy(32));
            var layout = m_layout!;
            var center = origin.AddX(layout.Width / 2).AddY(layout.Height / 2);
            var end = center.AddX((cols - 1) * layout.Width).AddY((rows - 1) * layout.Height);
            CheckClipboard(terrain.IsValidCoord(end), "Test map too small.");
            m_anchor = center.CornerTile2f;
            Drag.Begin(false, true);
            void Draw() => DrawAt(end.CornerTile2f);
            var initial = TimeClipboardStep(Draw);
            int expected = shape == "oversize" ? 16512 : 16384;
            CheckClipboard(Plan!.Cells.Count == expected && m_drawn.Count == expected, "Unexpected benchmark footprint.");
            var previous = Plan;
            var idle = TimeClipboardStep(Draw);
            CheckClipboard(previous == Plan, "Stationary preview rebuilt.");
            m_offset++;
            var changed = TimeClipboardStep(Draw);
            CheckClipboard(Plan != previous && Plan!.Cells.Count == expected, "Offset failed to refresh.");
            measurements = $"shape={shape} cells={expected} copies={m_positions.Copies.Count} origin={origin} initial={initial} idle={idle} offset={changed}";
            return Plan!;
        }
    }

    private sealed class MeasuredPaste(int world, TerrainCopyPlan plan, string measurements) : ITerrainClipboardEdit
    {
        public void Apply()
        {
            try
            {
                var paste = new TerrainPasteRequest(world, plan);
                CheckClipboard(paste.InCurrentWorld && s_regressionPaused, "Benchmark world changed.");
                var surfaces = s_desigManager!.m_surfaceDesignationsManager.Value;
                var targets = new List<TerrainDesignationSample>();
                foreach (var cell in plan.Cells)
                {
                    if (cell.Status == TerrainCellStatus.Blocked) continue;
                    CheckClipboard(cell.Status == TerrainCellStatus.New && !paste.Read(cell.Origin).HasValue,
                        $"Occupied benchmark site {cell.Origin}.");
                    for (int x = 0; x < 4; x++)
                    for (int y = 0; y < 4; y++)
                        CheckClipboard(!surfaces.GetDesignationAt(new Tile2i(cell.Origin.X + x, cell.Origin.Y + y)).HasValue,
                            "Surface work in benchmark area.");
                    targets.Add(cell.Target!.Value);
                }
                var cleanup = TerrainCut.Capture(targets) ?? throw new InvalidOperationException("No valid benchmark sites.");
                string apply;
                try { apply = TimeClipboardStep(paste.Apply); }
                finally { new TerrainCutRequest(world, cleanup).Apply(); }
                CheckClipboard(paste.Changed == targets.Count && targets.All(t => !paste.Read(t.Origin).HasValue),
                    $"Expected {targets.Count} writes and complete cleanup, got {paste.Changed} writes.");
                s_log.Info(BenchLog + $"OK {measurements} apply={apply} changed={paste.Changed}");
            }
            catch (Exception ex) { s_log.Warning(BenchLog + "FAIL " + ex); }
        }
    }
}
#endif
