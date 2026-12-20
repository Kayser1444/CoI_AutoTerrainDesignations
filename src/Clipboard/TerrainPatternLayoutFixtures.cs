#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Clipboard;

internal static partial class TerrainDesignationPatternFixtures
{
    // Three columns by four rows. The raised NW corner is asymmetric and
    // the four different types make each occupied cell easy to follow.
    private static TerrainDesignationPattern AsymmetricPattern() =>
        TerrainDesignationPattern.Capture(new[]
        {
            new TerrainDesignationSample(0, 0, TerrainDesignationKind.Mining, (13, 8, 11, 10)),
            Flat(0, 12, TerrainDesignationKind.Dumping, 10),
            Flat(4, 4, TerrainDesignationKind.Leveling, 10),
            Flat(8, 12, TerrainDesignationKind.Farmland, 7)
        }, out _)!;

    private static void QuarterTurns()
    {
        var source = AsymmetricPattern();
        var initial = new TerrainPatternLayout(source);
        var turn = initial.RotateClockwise();
        Require(turn.Width == 16 && turn.Height == 12 && turn.Count == 4,
            "The quarter turn must swap the full dimensions and preserve the gaps.");
        Require(turn[0].RelativeOrigin == (12, 0) && turn[0].Deltas == (0, 3, -2, 1)
            && turn[0].OriginalType == TerrainDesignationKind.Mining, "The raised NW corner must turn to NE.");
        Require(turn[1].RelativeOrigin == (0, 0) && turn[1].OriginalType == TerrainDesignationKind.Dumping
            && turn[2].RelativeOrigin == (8, 4) && turn[2].OriginalType == TerrainDesignationKind.Leveling
            && turn[3].RelativeOrigin == (0, 8) && turn[3].OriginalType == TerrainDesignationKind.Farmland
            && turn[3].Deltas == (-3, -3, -3, -3), "The quarter turn changed the mixed footprint.");
        var half = turn.RotateClockwise();
        Require(half[0].RelativeOrigin == (8, 12) && half[0].Deltas == (1, 0, 3, -2),
            "The raised NW corner must turn to SE after two turns.");
        var third = half.RotateClockwise();
        Require(third[0].RelativeOrigin == (0, 8) && third[0].Deltas == (-2, 1, 0, 3),
            "The raised NW corner must turn to SW after three turns.");
        SameLayout(initial, third.RotateClockwise(), "four turns");
        Require(source.Equals(AsymmetricPattern()) && initial[0].Equals(source.Cells[0]),
            "Rotation changed the captured pattern or the initial layout.");
    }

    private static void Reflections()
    {
        var source = AsymmetricPattern();
        var initial = new TerrainPatternLayout(source);
        var horizontal = initial.FlipHorizontal();
        var vertical = initial.FlipVertical();
        Require(horizontal[0].RelativeOrigin == (8, 0) && horizontal[0].Deltas == (-2, 3, 0, 1)
            && horizontal[3].RelativeOrigin == (0, 12), "Horizontal reflection must exchange west and east.");
        Require(vertical[0].RelativeOrigin == (0, 12) && vertical[0].Deltas == (0, 1, -2, 3)
            && vertical[3].RelativeOrigin == (8, 0), "Vertical reflection must exchange north and south.");
        SameLayout(initial, horizontal.FlipHorizontal(), "two horizontal flips");
        SameLayout(initial, vertical.FlipVertical(), "two vertical flips");

        var turn = initial.RotateClockwise();
        var across = turn.FlipHorizontal();
        var down = turn.FlipVertical();
        Require(across[0].RelativeOrigin == (0, 0) && across[0].Deltas == (3, 0, 1, -2)
            && across[2].RelativeOrigin == (4, 4), "Turn then horizontal flip used the wrong axis.");
        Require(down[0].RelativeOrigin == (12, 8) && down[0].Deltas == (1, -2, 3, 0)
            && down[2].RelativeOrigin == (8, 4), "Turn then vertical flip used the wrong axis.");
        SameLayout(across, vertical.RotateClockwise(), "vertical flip then turn");
        SameLayout(down, horizontal.RotateClockwise(), "horizontal flip then turn");
        SameLayout(turn.RotateClockwise(), horizontal.FlipVertical(), "both flips");
        Require(source.Equals(AsymmetricPattern()), "Reflection changed the captured pattern.");
    }

    private static void CursorPlacement()
    {
        var layout = new TerrainPatternLayout(AsymmetricPattern());
        var first = layout.AtCursor(101, 202, 11);
        Require(first.Center == (102, 204) && first.Origin == (96, 196),
            "3×4 needs a column center and a row boundary, even when the center is empty.");
        Require(first.Count == 4 && first[0].Origin == (96, 196) && first[0].Targets == (14, 9, 12, 11)
            && first[3].Origin == (104, 208) && first[3].OriginalType == TerrainDesignationKind.Farmland
            && first[3].Targets == (8, 8, 8, 8), "The same base height must translate every island.");

        var turned = layout.RotateClockwise().AtCursor(101, 202, 11);
        Require(turned.Center == (100, 202) && turned.Origin == (92, 196)
            && turned[0].Origin == (104, 196) && turned[0].Targets == (11, 14, 9, 12),
            "The quarter turn must swap which axis snaps to a boundary.");
        var moved = layout.AtCursor(-1, -3, -5);
        Require(moved.Center == (-2, -4) && moved.Origin == (-8, -12)
            && moved[0].Targets == (-2, -7, -4, -5) && first[0].Targets == (14, 9, 12, 11),
            "Moving across zero must preserve grid alignment and leave earlier placements intact.");

        var single = new TerrainPatternLayout(TerrainDesignationPattern.Capture(
            new[] { Flat(8, 4, TerrainDesignationKind.Farmland, 6) }, out _)!);
        Require(single.AtCursor(3, 0, 0).Center == (2, 2) && single.AtCursor(4, -1, 0).Center == (6, -2),
            "A single designation must follow the hovered 4×4 cell.");
        var square = new TerrainPatternLayout(TerrainDesignationPattern.Capture(new[]
        {
            Flat(0, 0, TerrainDesignationKind.Mining, 0),
            Flat(4, 4, TerrainDesignationKind.Leveling, 0)
        }, out _)!);
        Require(square.AtCursor(1, -3, 0).Center == (0, -4) && square.AtCursor(2, -2, 0).Center == (4, 0),
            "Even dimensions must switch grid lines at the midpoint on each axis.");
    }

    private static void PlacementLimits()
    {
        var layout = new TerrainPatternLayout(AsymmetricPattern());
        RequireThrows<OverflowException>(() => layout.AtCursor(int.MinValue, 0, 0),
            "The minimum origin wrapped across the coordinate range.");
        RequireThrows<OverflowException>(() => _ = layout.AtCursor(int.MaxValue, 0, 0)[3],
            "The final column wrapped across the coordinate range.");
        RequireThrows<OverflowException>(() => _ = layout.AtCursor(0, 0, int.MaxValue)[0],
            "A raised corner overflowed the elevation range.");
        RequireThrows<OverflowException>(() => _ = layout.AtCursor(0, 0, int.MinValue)[3],
            "A lower Farmland target underflowed the elevation range.");
    }

    private static void FilteredAlignment()
    {
        var source = AsymmetricPattern();
        var subset = source.FilterForPlacement(kind => kind != TerrainDesignationKind.Farmland)!;
        var layout = new TerrainPatternLayout(subset);
        Require(layout.Count == 3 && layout.Width == 12 && layout.Height == 16 && source.Cells.Count == 4,
            "Excluding the rightmost column must keep the original bounds and source.");
        var flipped = layout.FlipHorizontal().AtCursor(101, 202, -5);
        Require(flipped.Center == (102, 204) && flipped[0].Origin == (104, 196)
            && flipped[0].Targets == (-7, -2, -5, -4), "Filtering changed the reflection axis or height deltas.");
        SameLayout(layout, layout.RotateClockwise().RotateClockwise().RotateClockwise().RotateClockwise(),
            "four turns of a filtered pattern");
        Require(source.FilterForPlacement(_ => false) == null && source.Equals(source.FilterForPlacement(_ => true)),
            "Placement filters must support both empty and full results.");

        // The two halves tie at 10 and 16. The captured square uses 10 as its
        // reference, while a fresh capture of just the right half uses 16.
        var square = new List<TerrainDesignationSample>();
        for (int x = 0; x < 10; x++)
        for (int y = 0; y < 10; y++)
            square.Add(x < 5 ? Flat(x * 4, y * 4, TerrainDesignationKind.Mining, 10)
                : Flat(x * 4, y * 4, TerrainDesignationKind.Dumping, 16));
        var full = TerrainDesignationPattern.Capture(square, out _)!;
        var filtered = full.FilterForPlacement(kind => kind == TerrainDesignationKind.Dumping)!;
        var copied = TerrainDesignationPattern.Capture(
            square.FindAll(c => c.OriginalType == TerrainDesignationKind.Dumping), out _)!;
        Require(copied.Width == 20 && copied.Cells.Count == 50 && copied.Cells[0].RelativeOrigin == (0, 0)
            && copied.Cells[0].Deltas == (0, 0, 0, 0), "Copy must trim the omitted half.");
        Require(filtered.Width == 40 && filtered.Cells.Count == 50 && filtered.Cells[0].RelativeOrigin == (20, 0)
            && filtered.Cells[0].Deltas == (6, 6, 6, 6) && !copied.Equals(filtered),
            "Filtering a captured square must preserve alignment and reference.");
        var turned = new TerrainPatternLayout(filtered).RotateClockwise().AtCursor(100, 100, 11);
        Require(turned.Center == (100, 100) && turned[0].Origin == (116, 100) && turned[49].Origin == (80, 116)
            && turned[0].Targets == (17, 17, 17, 17), "The right half must turn into the bottom half.");

        var history = new ClipboardHistory();
        history.Add(copied);
        history.Add(filtered);
        Require(history.Count == 2, "Different spacing and alignment were deduplicated.");
        var drag = new TerrainDragPositions((x, y) => 11);
        CheckRepeat(40, 17);
        Require(history.Move(false), "Missing trimmed capture.");
        CheckRepeat(20, 11);

        void CheckRepeat(int step, int height)
        {
            var layout = new TerrainPatternLayout(history.Current!.Terrain!);
            for (int turn = 0; turn < 2; turn++, layout = layout.RotateClockwise())
            {
                var start = layout.AtCursor(100, 100, 11);
                var next = turn == 0 ? (start.Center.X + step, start.Center.Y) : (start.Center.X, start.Center.Y + step);
                drag.Update(start, next.Item1, next.Item2, TerrainDragMode.Axis, 0, false);
                Require(drag.Copies.Count == 2 && drag.Copies[1].Center == next
                    && drag.Copies[1][0].Targets.NW == height, "Recall lost the full footprint or height reference.");
            }
        }
    }

    private static void VanillaPlacementGeometry()
    {
        var cursor = new Tile2f(Fix32.FromFraction(407, 4), Fix32.FromFraction(807, 4));
        var turned = new TerrainPatternLayout(AsymmetricPattern()).RotateClockwise();
        var placement = turned.AtCursor(cursor, position =>
        {
            Require(position.Equals(cursor), "Terrain must be sampled at the cursor before centering.");
            return HeightTilesF.FromFraction(21, 2);
        });
        Require(placement.Center == (100, 202) && placement.BaseElevation == 11,
            "The fractional cursor must use the hovered tile and vanilla terrain rounding.");
        var native = placement[0].ToDesignationData();
        Require(native.OriginTile == new Tile2i(104, 196)
            && native.OriginTargetHeight.Value == 11 && native.PlusXTargetHeight.Value == 14
            && native.PlusXyTargetHeight.Value == 9 && native.PlusYTargetHeight.Value == 12,
            "DesignationData lost the rotated NW, NE, SE, SW order.");

        var planar = TerrainDesignationPattern.Capture(new[]
        {
            new TerrainDesignationSample(0, 0, TerrainDesignationKind.Leveling, (11, 10, 9, 10))
        }, out _)!;
        var belowSea = new TerrainPatternLayout(planar).RotateClockwise()
            .AtCursor(cursor, _ => HeightTilesF.FromFraction(-5, 2));
        // Corner mode's PlusXHighPlusYLow at -3. Use the actual target values
        // here so the standalone runner never initializes the live mod.
        var corner = belowSea[0].ToDesignationData();
        Require(corner.OriginTile == new Tile2i(100, 200) && corner.OriginTargetHeight.Value == -3
            && corner.PlusXTargetHeight.Value == -2 && corner.PlusXyTargetHeight.Value == -3
            && corner.PlusYTargetHeight.Value == -4,
            "Negative half-level rounding or the rotated planar corner disagrees with Corner mode.");
    }

    private static void SameLayout(TerrainPatternLayout expected, TerrainPatternLayout actual, string operation)
    {
        Require(expected.Width == actual.Width && expected.Height == actual.Height && expected.Count == actual.Count,
            $"Different dimensions or cell count after {operation}.");
        for (int i = 0; i < expected.Count; i++)
            Require(expected[i].Equals(actual[i]), $"Different cell {i} after {operation}.");
    }
}
#endif
