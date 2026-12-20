#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations.Clipboard;

internal static partial class TerrainDesignationPatternFixtures
{
    internal static (TerrainDesignationPattern Pattern, int Columns, int Rows) BenchmarkPattern(string shape)
    {
        var (width, height, cols, rows) = shape switch
        {
            "dense" => (1, 1, 128, 128),
            "sparse" => (2, 2, 128, 64),
            "mixed" => (2, 2, 64, 64),
            "oversize" => (129, 128, 2, 2),
            _ => throw new ArgumentException("Expected dense, sparse, mixed or oversize.")
        };
        var cells = new List<TerrainDesignationSample>();
        for (int x = 0; x < width; x++)
        for (int y = 0; y < height; y++)
        {
            if (shape == "sparse" && x != y) continue;
            var type = shape == "mixed" ? (Kind)(1 + 2 * x + y) : Kind.Leveling;
            cells.Add(new TerrainDesignationSample(4 * x, 4 * y, type, (8, 8, 8, 8)));
        }
        var pattern = TerrainDesignationPattern.Capture(cells, out _)!;
        return (pattern, cols, rows);
    }

    // Measure the portable planner separately from Unity's renderer and
    // simulation. Warm up all scratch buffers before counting a second plan.
    private static void BudgetPlans()
    {
        var sites = new Sites();
        foreach (var shape in new[] { "dense", "sparse", "mixed", "oversize" })
        {
            var (pattern, cols, rows) = BenchmarkPattern(shape);
            var layout = new TerrainPatternLayout(pattern);
            var start = layout.AtCursor(96 + layout.Width / 2, 96 + layout.Height / 2, 8);
            var drag = new TerrainDragPositions((x, y) => 8);
            bool Update() => drag.Update(start, start.Center.X + (cols - 1) * layout.Width,
                start.Center.Y + (rows - 1) * layout.Height, TerrainDragMode.Grid, 0, false);
            Update();
            var planner = new TerrainPlacementPlanner(0, 40, 2);
            var first = planner.Plan(drag.Copies, sites, null, 0, false);
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool changed = Update() || !planner.SitesUnchanged(sites);
            long idle = GC.GetAllocatedBytesForCurrentThread();
            var raised = planner.Plan(drag.Copies, sites, null, 1, false);
            long end = GC.GetAllocatedBytesForCurrentThread();
            int expected = shape == "oversize" ? 16512 : 16384;
            Require(!changed && first.Cells.Count == expected && raised.Cells.Count == expected
                && first.Cells.All(c => c.Target!.Value.Targets.NW == 8)
                && raised.Cells.All(c => c.Target!.Value.Targets.NW == 9), "Unstable budget plan: " + shape);
            var distinct = new HashSet<(int, int)>();
            raised.Apply(sites, cell => distinct.Add(cell.Origin), out int writes);
            Require(writes == expected, "Budget split or overlapped copies: " + shape);
            if (Environment.Version.Major >= 8)
                Console.WriteLine($"Terrain planner {shape} cells={expected} idleBytes={idle - before} offsetBytes={end - idle}");
        }
    }

    private static void DragGestures()
    {
        var drag = new TerrainDragGesture();
        drag.Begin(requireKey: true, grid: false);
        Require(!drag.Active, "Require key allowed a drag without grid fill.");
        drag.Begin(requireKey: true, grid: true);
        Require(drag.Active && drag.Mode == TerrainDragMode.Grid && drag.Gap == 0, "Missing initial grid.");
        drag.Update(grid: true, toggleAngle: true, scroll: 0.05f);
        Require(drag.Mode == TerrainDragMode.Grid && drag.Gap == 0, "Free angle overrode grid or consumed a partial step.");
        drag.Update(false, false, 0.05f);
        Require(drag.Mode == TerrainDragMode.Free && drag.Gap == 1, "Grid release or accumulated spacing failed.");
        drag.Update(false, true, 0);
        Require(drag.Mode == TerrainDragMode.Axis && drag.Gap == 1, "Angle or spacing changed twice.");
        drag.End();
        drag.Begin(false, false);
        Require(drag.Active && drag.Gap == 1, "Repeat lost spacing.");
        drag.Update(true, false, -0.1f);
        drag.Update(true, false, -0.1f);
        Require(drag.Gap == 0, "Negative gap allowed overlap.");
        foreach (var held in new[] { (true, false), (false, true), (false, false) })
        {
            drag.Begin(false, true);
            Require(drag.CancelOrSuppress(true, true, true) && !drag.Active, "Secondary press failed to cancel.");
            if (held != (false, false))
                Require(drag.CancelOrSuppress(false, held.Item1, held.Item2), "First release leaked.");
            Require(drag.CancelOrSuppress(false, false, false) && !drag.CancelOrSuppress(true, false, true),
                "Last release leaked or fresh right-click was swallowed.");
        }
        drag.Begin(false, true);
        drag.Update(true, true, 0.1f);
        drag.Reset();
        Require(!drag.Active && drag.Gap == 0 && drag.Mode == TerrainDragMode.Axis, "New placement inherited a drag.");
    }

    private static void DragAlignment()
    {
        var ramp = new TerrainPatternLayout(TerrainDesignationPattern.Capture(new[] {
            new TerrainDesignationSample(0, 0, Kind.Leveling, (0, 4, 4, 0)) }, out _)!);
        var sites = new Sites();
        var planner = new TerrainPlacementPlanner(0, 40, 2);
        var drag = new TerrainDragPositions((x, y) => x + 10);
        drag.Update(ramp.AtCursor(2, 2, 10), 10, 2, TerrainDragMode.Axis, 0, false);
        TerrainCopyPlan Plan(bool suppress = false) => planner.Plan(drag.Copies, sites, null, 1, suppress);
        sites.Existing(12, 0, 30);
        var line = Plan();
        Require(line.Cells.Select(c => c.Target!.Value.Targets).SequenceEqual(new[] {
            (11, 15, 15, 11), (15, 19, 19, 15), (19, 23, 23, 19) }),
            "The offset accumulated or the world overrode an earlier join.");
        Require(Plan(true).Cells.All(c => c.Target!.Value.Targets == (11, 15, 15, 11)),
            "Suppression lost the common anchor.");
        sites.Occupied.Add((4, 0));
        Require(Plan().Cells[2].Target!.Value.Targets.NE == 31, "A disconnected end ignored the world.");
        sites.World.Clear();
        Require(Plan().Cells[2].Target!.Value.Targets.NW == 21, "A blocked join ignored the local terrain.");
        var writes = new List<TerrainDesignationSample>();
        line.Apply(sites, cell => { writes.Add(cell); return true; }, out int changed);
        Require(changed == 2 && writes[0].Origin == (0, 0) && writes[1].Origin == (8, 0)
            && writes[1].Targets.NW == 19, "Applying the preview reordered or resnapped it.");

        sites.Occupied.Clear();
        sites.Existing(4, 0, 39);
        drag = new TerrainDragPositions((x, y) => 38);
        drag.Update(ramp.AtCursor(2, 2, 32), 6, 2, TerrainDragMode.Axis, 0, false);
        var limited = Plan();
        Require(limited.Cells[1].Status == TerrainCellStatus.Blocked && limited.Cells[0].Target!.Value.Targets.NE == 40,
            "A later height rejection hid surviving work from the anchor.");
        Require(planner.SitesUnchanged(sites), "A height rejection invalidated a stationary drag.");
        sites.Occupied.Add((4, 0));
        Require(!planner.SitesUnchanged(sites), "A building under a height rejection did not invalidate the drag.");
    }

    private static void DragGeometry()
    {
        int samples = 0;
        var drag = new TerrainDragPositions((x, y) => { samples++; return x + y; });
        var positions = drag.Copies;
        var layout = new TerrainPatternLayout(AsymmetricPattern()).RotateClockwise().FlipHorizontal();
        var start = layout.AtCursor(32, 30, 7);
        void Draw(int x, int y, TerrainDragMode mode, int gap = 0) =>
            drag.Update(start, start.Center.X + 4 * x, start.Center.Y + 4 * y, mode, gap, false);

        Draw(9, -8, TerrainDragMode.Axis);
        Require(positions.Count == 3 && positions[2].Center == (32, 6), "Line ignored the rotated aspect ratio.");
        Draw(-8, 6, TerrainDragMode.Axis);
        Require(positions.Count == 3 && positions[2].Center == (0, 30), "Axis tie should prefer X.");
        // Vanilla's Lyst.Clear calls a RuntimeHelpers API absent on .NET Framework.
        bool nativeLines = typeof(System.Runtime.CompilerServices.RuntimeHelpers)
            .GetMethod("IsReferenceOrContainsReferences") != null;
        if (nativeLines)
        {
            Draw(-10, 4, TerrainDragMode.Free, 1);
            Require(positions.Count == 3 && positions[1].Center == (12, 38) && positions[2].Center == (-8, 46)
                && positions[0].BaseElevation == 7 && positions[1].BaseElevation == 50,
                "Free-angle stepping or sampling beneath a sparse center failed.");
        }
        Draw(-10, 4, TerrainDragMode.Grid, 1);
        Require(positions.Count == 6 && positions[1].Center == (32, 46) && positions[2].Center == (12, 30)
            && positions[5].Center == (-8, 46), "Rotated spacing or Y-first grid order changed.");
        Require(!drag.Update(start, -8, 46, TerrainDragMode.Grid, 1, false), "Unchanged positions invalidated the plan.");
        samples = 0;
        Require(drag.Update(start, -8, 46, TerrainDragMode.Grid, 1, true) && samples == 0
            && positions.All(p => p.BaseElevation == 7), "Suppression sampled disconnected heights.");

        var square = new List<TerrainDesignationSample>();
        for (int x = 0; x < 40; x++)
        for (int y = 0; y < 40; y++)
            square.Add(Flat(4 * x, 4 * y, Kind.Mining, 0));
        start = new TerrainPatternLayout(TerrainDesignationPattern.Capture(square, out _)!).AtCursor(0, 0, 7);
        foreach (int sx in new[] { -1, 1 })
        foreach (int sy in new[] { -1, 1 })
        {
            samples = 0;
            Draw(120 * sx, 120 * sy, TerrainDragMode.Grid);
            Require(positions.Count == 10 && samples == 9, "Omitted grid copies were sampled.");
            for (int i = 0; i < 10; i++)
                Require(positions[i].Center == (i / 4 * 160 * sx, i % 4 * 160 * sy) && positions[i].Count == 1600,
                    "Expected complete columns of four, four and two.");
        }
        foreach (var mode in new[] { TerrainDragMode.Axis, TerrainDragMode.Free })
        {
            if (mode == TerrainDragMode.Free && !nativeLines) continue;
            Draw(400, 40, mode);
            Require(positions.Count == 10, "Line budget changed.");
        }
        Require(TerrainDragPositions.Limit(1) == 16384 && TerrainDragPositions.Limit(100) == 163
            && TerrainDragPositions.Limit(16384) == 1 && TerrainDragPositions.Limit(8192) == 2
            && TerrainDragPositions.Limit(8193) == 1 && TerrainDragPositions.Limit(16385) == 1,
            "A drag can split a copy or exceed the budget.");
    }
}
#endif
