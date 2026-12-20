#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;

namespace AutoTerrainDesignations.Clipboard;

internal static partial class TerrainDesignationPatternFixtures
{
    internal static bool ValidateAll(out string failure)
    {
        try
        {
            RingAndFarmland();
            PerimeterVotes();
            IslandContours();
            PatternIdentity();
            SelectionValidation();
            QuarterTurns();
            Reflections();
            CursorPlacement();
            PlacementLimits();
            FilteredAlignment();
            VanillaPlacementGeometry();
            SelectionFilters();
            SelectionFeedback();
            SelectionExtents();
            UnifiedHistory();
            CornerAlignment();
            PlacementPlanning();
            DragGeometry();
            DragAlignment();
            DragGestures();
            BudgetPlans();
            PartialPaste();
            GuardedCut();
            Blueprints.TerrainLibraryFixtures.Run();
            failure = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            failure = ex.ToString();
            return false;
        }
    }

    private static void PerimeterVotes()
    {
        // The two western corners each vote twice, as does the northeastern
        // corner of the second cell. The four 10s on the seam vote once each.
        var ramp = new[]
        {
            new TerrainDesignationSample(0, 0, TerrainDesignationKind.Mining, (16, 10, 10, 16)),
            new TerrainDesignationSample(4, 0, TerrainDesignationKind.Dumping, (10, 16, 30, 10))
        };
        TerrainDesignationPattern.Capture(ramp, out var votes);
        Require(votes == (16, 12), $"Expected six votes for 16, four for 10 and two for 30, got {votes}.");

        ramp[0] = Flat(0, 0, TerrainDesignationKind.Mining, 16);
        ramp[1] = Flat(4, 0, TerrainDesignationKind.Dumping, 10);
        TerrainDesignationPattern.Capture(ramp, out var tie);
        Require(tie == (10, 12), $"The lower tied elevation must win, got {tie}.");
    }

    private static void IslandContours()
    {
        var islands = Ring(99);
        islands.Add(Flat(8, 8, TerrainDesignationKind.Mining, 3));
        islands.Add(Flat(20, 20, TerrainDesignationKind.Dumping, 9));
        TerrainDesignationPattern.Capture(islands, out var nested);
        Require(nested == (10, 56), $"An island in a hole and a diagonal contact each add eight votes, got {nested}.");

        // The missing NW cell touches the central hole at just one point.
        var pinched = new List<TerrainDesignationSample>();
        for (int x = 0; x < 3; x++)
        for (int y = 0; y < 3; y++)
            if (x != y || x == 2)
                pinched.Add(Flat(4 * x, 4 * y, TerrainDesignationKind.Leveling, -2));
        TerrainDesignationPattern.Capture(pinched, out var outside);
        Require(outside == (-2, 24), $"A corner contact exposed the central hole, got {outside}.");

        var sparse = TerrainDesignationPattern.Capture(new[]
        {
            Flat(int.MinValue, 0, TerrainDesignationKind.Mining, -3),
            Flat(-8, 0, TerrainDesignationKind.Farmland, 1)
        }, out var distant);
        Require(sparse?.Width == 2147483644 && distant == (-3, 16),
            "A long, sparse row lost an island or overflowed a neighbor probe.");
    }

    private static void SelectionValidation()
    {
        Require(TerrainDesignationPattern.Capture(Array.Empty<TerrainDesignationSample>(), out var empty) == null
            && empty.EndpointCount == 0, "Excluding every cell must produce no pattern.");
        var cell = Flat(0, 0, TerrainDesignationKind.Leveling, 10);
        Reject<ArgumentException>("misaligned X", Flat(2, 0, TerrainDesignationKind.Mining, 0));
        Reject<ArgumentException>("misaligned Y", Flat(0, -1, TerrainDesignationKind.Mining, 0));
        Reject<ArgumentException>("duplicate origin", cell, Flat(0, 0, TerrainDesignationKind.Farmland, 7));
        Reject<ArgumentException>("uninitialized type", default(TerrainDesignationSample));
        Reject<ArgumentException>("unknown type", Flat(0, 0, (TerrainDesignationKind)99, 0));
        Reject<ArgumentException>("sloping Farmland",
            new TerrainDesignationSample(0, 0, TerrainDesignationKind.Farmland, (7, 7, 7, 8)));
        Reject<OverflowException>("width overflow", cell, Flat(int.MaxValue - 3, 0, TerrainDesignationKind.Mining, 0));
        Reject<OverflowException>("height overflow", cell, Flat(0, int.MinValue, TerrainDesignationKind.Mining, 0));
        Reject<OverflowException>("delta overflow",
            new TerrainDesignationSample(0, 0, TerrainDesignationKind.Mining, (int.MinValue, 0, 0, 0)),
            Flat(8, 0, TerrainDesignationKind.Dumping, 1));
    }

    private static void Reject<TException>(string reason, params TerrainDesignationSample[] selection)
        where TException : Exception
        => RequireThrows<TException>(() => TerrainDesignationPattern.Capture(selection, out _),
            $"Capture accepted {reason}.");

    private static void RequireThrows<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static void PatternIdentity()
    {
        var source = new[]
        {
            new TerrainDesignationSample(16, -12, TerrainDesignationKind.Mining, (8, 9, 10, 11)),
            Flat(4, 8, TerrainDesignationKind.Farmland, 6),
            Flat(12, 4, TerrainDesignationKind.Leveling, 10),
            Flat(4, 0, TerrainDesignationKind.Dumping, 10)
        };
        var pattern = TerrainDesignationPattern.Capture(source, out _)!;
        var moved = TerrainDesignationPattern.Capture(new[]
        {
            Flat(-4, 12, TerrainDesignationKind.Dumping, -5),
            Flat(4, 16, TerrainDesignationKind.Leveling, -5),
            Flat(-4, 20, TerrainDesignationKind.Farmland, -9),
            new TerrainDesignationSample(8, 0, TerrainDesignationKind.Mining, (-7, -6, -5, -4))
        }, out _)!;
        Require(pattern.Equals(moved) && moved.Equals(pattern) && pattern.GetHashCode() == moved.GetHashCode(),
            "Reordering and translating the same selection must preserve pattern identity.");
        Require(pattern.Width == 16 && pattern.Height == 24
            && pattern.Cells[0].RelativeOrigin == (0, 12) && pattern.Cells[1].RelativeOrigin == (0, 20)
            && pattern.Cells[2].RelativeOrigin == (8, 16) && pattern.Cells[3].RelativeOrigin == (12, 0)
            && pattern.Cells[3].Deltas == (-2, -1, 0, 1), "Incorrect bounds, origin order or corner order.");

        source[0] = new TerrainDesignationSample(16, -12, TerrainDesignationKind.Mining, (8, 9, 11, 10));
        Require(!pattern.Equals(TerrainDesignationPattern.Capture(source, out _)), "Swapped corners were merged.");
        source[0] = new TerrainDesignationSample(16, -12, TerrainDesignationKind.Dumping, (8, 9, 10, 11));
        Require(!pattern.Equals(TerrainDesignationPattern.Capture(source, out _)), "Different types were merged.");
        source[0] = new TerrainDesignationSample(20, -12, TerrainDesignationKind.Mining, (8, 9, 10, 11));
        Require(!pattern.Equals(TerrainDesignationPattern.Capture(source, out _)), "Different gaps were merged.");
        Require(pattern.Equals(moved), "Editing the source changed the captured pattern.");
    }

    private static void RingAndFarmland()
    {
        var ring = Ring(30);
        TerrainDesignationPattern.Capture(ring, out var rim);
        Require(rim == (10, 40), $"Expected 40 exterior endpoints at 10, got {rim}.");

        var farm = Flat(32, 32, TerrainDesignationKind.Farmland, 7);
        TerrainDesignationPattern.Capture(new[] { farm }, out var plot);
        Require(plot == (7, 8), $"Expected eight Farmland endpoints at 7, got {plot}.");

        ring.Add(farm);
        var pattern = TerrainDesignationPattern.Capture(ring, out var perimeter);
        Require(perimeter == (10, 48), $"The two islands must share a reference, got {perimeter}.");
        Require(pattern != null && pattern.Width == 36 && pattern.Height == 36 && pattern.Cells.Count == 17,
            "The 5×5 ring and detached plot must retain the gap and the hole.");
        Require(pattern!.Cells[16].OriginalType == TerrainDesignationKind.Farmland
            && pattern.Cells[16].Deltas == (-3, -3, -3, -3), "The plot must use the ring's reference.");

        var changed = Ring(-20);
        changed.Add(farm);
        TerrainDesignationPattern.Capture(changed, out var changedPerimeter);
        Require(changedPerimeter == perimeter, "Moving the inside edge changed the perimeter.");
    }

    private static List<TerrainDesignationSample> Ring(int inside)
    {
        var cells = new List<TerrainDesignationSample>();
        for (int x = 0; x < 5; x++)
        for (int y = 0; y < 5; y++)
        {
            if (x != 0 && x != 4 && y != 0 && y != 4) continue;
            cells.Add(new TerrainDesignationSample(x * 4, y * 4, TerrainDesignationKind.Leveling,
                (At(x, y), At(x + 1, y), At(x + 1, y + 1), At(x, y + 1))));
        }
        return cells;

        int At(int x, int y) => x == 0 || x == 5 || y == 0 || y == 5 ? 10 : inside;
    }

    private static TerrainDesignationSample Flat(int x, int y, TerrainDesignationKind kind, int height)
        => new(x, y, kind, (height, height, height, height));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
