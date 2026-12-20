#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations.Clipboard;

internal static partial class TerrainDesignationPatternFixtures
{
    private static void CornerAlignment()
    {
        var kinds = (Kind[])Enum.GetValues(typeof(Kind));
        foreach (var high in kinds)
        foreach (var low in kinds)
        {
            bool conflict = high is Kind.Dumping or Kind.Leveling or Kind.Farmland
                && low is Kind.Mining or Kind.Leveling or Kind.Farmland;
            Require(CornerAlignmentSweep.Conflicts(high, low) == conflict, $"Wrong compatibility {high}/{low}.");
        }

        var random = new Random(407);
        var sweep = new CornerAlignmentSweep();
        for (int test = 0; test < 2000; test++)
        {
            int ground = random.Next(-9, 10);
            int min = random.Next(-7, 2), max = random.Next(1, 8);
            var contacts = new List<(Kind Incoming, int Delta, Kind Other, int Target, bool Previous)>();
            sweep.Clear();
            for (int i = 0; i < test % 21; i++)
            {
                var a = kinds[random.Next(4)];
                var b = kinds[random.Next(4)];
                int delta = random.Next(-4, 5), target = random.Next(-10, 11);
                bool previous = random.Next(4) == 0;
                contacts.Add((a, delta, b, target, previous));
                sweep.Add(a, delta, b, target, previous);
            }
            (int, int, int) Rank(int level, bool previous)
            {
                int conflicts = 0, exact = 0, distance = 0;
                foreach (var c in contacts)
                {
                    if (c.Previous != previous) continue;
                    int diff = level + c.Delta - c.Target;
                    if (diff == 0) { exact++; continue; }
                    var higher = diff > 0 ? c.Incoming : c.Other;
                    var lower = diff > 0 ? c.Other : c.Incoming;
                    if (higher == Kind.Mining || lower == Kind.Dumping) continue;
                    conflicts++;
                    distance += Math.Abs(diff);
                }
                return (conflicts, -exact, distance);
            }
            int expected = Enumerable.Range(min, max - min + 1)
                .OrderBy(x => (Rank(x, true), Rank(x, false), Math.Abs(x - ground), x)).First();
            Require(sweep.Best(ground, min, max) == expected, $"Snap sweep differs from exhaustive case {test}.");
        }
    }

    private sealed class Sites : ITerrainPlacementSites
    {
        internal readonly Dictionary<(int, int), TerrainDesignationSample> World = new();
        internal readonly HashSet<(int, int)> Occupied = new();
        internal readonly HashSet<Kind> Locked = new();
        public bool IsUnlocked(Kind kind) => !Locked.Contains(kind);
        public bool Allows((int X, int Y) origin, Kind kind) => !Occupied.Contains(origin);
        public TerrainDesignationSample? Read((int X, int Y) origin) =>
            World.TryGetValue(origin, out var item) ? item : null;
        internal void Existing(int x, int y, int h, Kind type = Kind.Leveling) =>
            World[(x, y)] = Flat(x, y, type, h);
    }

    private static void GuardedCut()
    {
        var sites = new Sites();
        var history = new ClipboardHistory();
        Require(TerrainCut.Capture(sites.World.Values) == null, "Empty Cut created a request.");
        for (int x = 0; x < 40; x += 4)
        for (int y = 0; y < 40; y += 4)
            sites.Existing(x, y, 10, x == 0 ? Kind.Farmland : Kind.Mining);
        var cut = TerrainCut.Capture(sites.World.Values)!;
        history.Add(cut.Pattern);
        sites.Existing(0, 0, 11, Kind.Farmland);
        sites.Existing(4, 0, 10, Kind.Dumping);
        sites.World[(8, 0)] = new TerrainDesignationSample(8, 0, Kind.Mining, (10, 10, 11, 10));
        sites.World.Remove((12, 0));
        sites.Existing(40, 0, 10);
        foreach (var source in cut.MatchingSources(sites.Read)) sites.World.Remove(source.Origin);
        Require(sites.World.Count == 4 && sites.World.ContainsKey((0, 0)) && sites.World.ContainsKey((4, 0))
            && sites.World.ContainsKey((8, 0)) && sites.World.ContainsKey((40, 0)),
            "Cut removed changed intent, type, corner or unrelated work.");
        var layout = new TerrainPatternLayout(history.Current!.Terrain!);
        for (int i = 0; i < 5; i++) sites.Occupied.Add((100 + i * 4, 100));
        var plan = new TerrainPlacementPlanner(0, 20, 2).Plan(new[] { layout.AtCursor(120, 120, 10) },
            sites, null, 0, true);
        plan.Apply(sites, cell => { sites.World.Add(cell.Origin, cell); return true; }, out int pasted);
        history.Add(default(Mafi.Unity.Ui.Controllers.LayoutEntityPlacing.EntityPlacementHistoryEntry));
        Require(pasted == 95 && history.Move(false) && history.Current!.Terrain!.Cells.Count == 100
            && sites.World.Count == 99, "Partial paste or browsing changed the captured pattern or source.");
    }

    private static void PartialPaste()
    {
        var sites = new Sites();
        var cells = new[]
        {
            Flat(0, 0, Kind.Leveling, 10), Flat(4, 0, Kind.Mining, 10),
            Flat(8, 0, Kind.Leveling, 10), Flat(12, 0, Kind.Farmland, 10),
            Flat(16, 0, Kind.Dumping, 10), Flat(20, 0, Kind.Leveling, 10),
            Flat(24, 0, Kind.Farmland, 10), new TerrainDesignationSample(32, 0, Kind.Mining, (10, 11, 11, 10))
        };
        var layout = new TerrainPatternLayout(TerrainDesignationPattern.Capture(cells, out _)!);
        var copy = layout.AtCursor(layout.Width / 2, layout.Height / 2, 10);
        sites.Existing(0, 0, 10);
        sites.Occupied.Add((4, 0));
        sites.Existing(24, 0, 9, Kind.Farmland);
        sites.Existing(28, 0, 7);
        var plan = new TerrainPlacementPlanner(0, 20, 2).Plan(new[] { copy }, sites, null, 0, true);
        // Both directions of a race between the displayed frame and the sim.
        sites.World.Remove((0, 0));
        sites.Occupied.Clear();
        sites.Occupied.Add((8, 0));
        sites.Existing(12, 0, 10, Kind.Farmland);
        sites.Locked.Add(Kind.Dumping);
        sites.Existing(36, 0, 18);
        var attempted = new List<int>();
        bool Write(TerrainDesignationSample cell)
        {
            attempted.Add(cell.Origin.X);
            if (cell.Origin.X == 20) return false;
            sites.World[cell.Origin] = cell;
            return true;
        }
        plan.Apply(sites, Write, out int changed);
        Require(changed == 2 && attempted.SequenceEqual(new[] { 20, 24, 32 })
            && sites.World[(24, 0)].Targets.NW == 10 && sites.World[(28, 0)].Targets.NW == 7
            && sites.World[(32, 0)].Targets == (10, 11, 11, 10),
            "A paste expanded, moved, counted a rejected write or disturbed a gap.");
        attempted.Clear();
        plan.Apply(sites, Write, out changed);
        Require(changed == 0 && attempted.SequenceEqual(new[] { 20 }),
            "An unchanged or rejected retry counted as placement.");
    }

    private static void PlacementPlanning()
    {
        var sites = new Sites();
        var planner = new TerrainPlacementPlanner(0, 20, 2);
        TerrainPatternPlacement At(params TerrainDesignationSample[] samples)
        {
            var layout = new TerrainPatternLayout(TerrainDesignationPattern.Capture(samples, out _)!);
            return layout.AtCursor(layout.Width / 2, layout.Height / 2, 10);
        }
        TerrainCopyPlan Plan(TerrainPatternPlacement copy, int offset = 0, bool suppress = false, Kind? type = null) =>
            planner.Plan(new[] { copy }, sites, type, offset, suppress);
        var single = At(Flat(0, 0, Kind.Leveling, 8));
        sites.Existing(0, 0, 19);
        Require(Plan(single).Elevation == 10, "A destination snapped to its own old work.");
        sites.Existing(-4, -4, 15, Kind.Farmland);
        var saved = Plan(single, 1);
        Require(saved.Elevation == 16 && Plan(single, 1, true).Elevation == 11 && Plan(single, 1).Elevation == 16,
            "Diagonal Farmland, K or manual offset was lost.");
        Require(saved.Cells[0].Status == TerrainCellStatus.Replace && saved.Cells[0].Target!.Value.Targets.NW == 16,
            "An earlier plan changed after replanning.");
        sites.Existing(0, 0, 15);
        Require(Plan(single).Cells[0].Status == TerrainCellStatus.Identical, "Exact work was not preserved.");
        sites.World[(0, 0)] = new TerrainDesignationSample(0, 0, Kind.Leveling, (15, 15, 16, 15));
        Require(Plan(single).Cells[0].Status == TerrainCellStatus.Replace, "Ignored a different corner.");
        sites.World.Clear();
        sites.Existing(0, 0, 10, Kind.Farmland);
        Require(Plan(At(Flat(0, 0, Kind.Farmland, 7))).Cells[0].Status == TerrainCellStatus.Identical
            && Plan(single).Cells[0].Status == TerrainCellStatus.Replace, "Farmland and Leveling lost their identity.");

        sites.World.Clear();
        var mixed = At(Flat(0, 0, Kind.Mining, 0), Flat(4, 0, Kind.Leveling, 0), Flat(8, 0, Kind.Farmland, 0));
        sites.Locked.UnionWith(new[] { Kind.Leveling, Kind.Farmland });
        sites.Existing(12, 0, 16);
        var original = Plan(mixed);
        var mining = Plan(mixed, type: Kind.Mining);
        var restored = Plan(mixed);
        Require(original.Elevation == 10 && original.Cells.Count(c => c.Status == TerrainCellStatus.Blocked) == 2
            && mining.Elevation == 16 && mining.Cells.All(c => c.Status == TerrainCellStatus.New
                && c.Target!.Value.OriginalType == Kind.Mining)
            && restored.Elevation == 10 && restored.Cells[2].Status == TerrainCellStatus.Blocked
            && restored.Cells[2].Target!.Value.OriginalType == Kind.Farmland, "Override did not restore eligibility and snap.");
        sites.Locked.Clear();
        sites.Occupied.Add((8, 0));
        Require(Plan(mixed).Elevation == 10, "Blocked end attracted the preview.");
        sites.Existing(8, 0, 12);
        Require(Plan(mixed).Elevation == 12, "Work under the blocked end must survive.");
        sites.World.Clear();
        sites.Occupied.Clear();
        sites.Existing(4, 4, 17);
        var ring = At((from x in new[] { 0, 4, 8 } from y in new[] { 0, 4, 8 }
                       where x != 4 || y != 4 select Flat(x, y, Kind.Leveling, 0)).ToArray());
        Require(Plan(ring).Elevation == 17, "Ignored surviving hole.");
        sites.World.Clear();
        var slope = At(new TerrainDesignationSample(0, 0, Kind.Mining, (0, 0, 1, 0)));
        Require(Plan(slope, 10).Cells[0].Target == null, "A high corner was clipped.");
        Require(Plan(At(Flat(0, 0, Kind.Farmland, 1)), -9).Cells[0].Target == null
            && Plan(single, -9).Cells[0].Status == TerrainCellStatus.New, "Farmland preparation depth was ignored.");
        int bottom = HeightTilesF.MinValue.TilesHeightCeiled.Value;
        int top = HeightTilesF.MaxValue.TilesHeightFloored.Value;
        var native = new TerrainPlacementPlanner(bottom, top, bottom + 2);
        TerrainPlannedCell Extreme(TerrainPatternPlacement copy, int level) =>
            native.Plan(new[] { copy }, sites, null, level - 10, true).Cells[0];
        var farm = At(Flat(0, 0, Kind.Farmland, 12));
        Require(Extreme(slope, top).Target == null && Extreme(slope, top - 1).RequiresWrite
            && Extreme(single, bottom - 1).Target == null && Extreme(single, bottom).RequiresWrite
            && Extreme(farm, bottom + 1).Target == null && Extreme(farm, bottom + 2).RequiresWrite,
            "The native height limits or Farmland preparation depth are off by one.");
        // A surviving designation under the out-of-range end becomes
        // the only remaining neighbor. It must set the new alignment.
        HeightResnap(19, 3, 18, 18, true);
        HeightResnap(1, -3, 2, 2, true);
        // Here the second alignment admits the end again, bringing back
        // the original pull. Resolve within the stable terrain interval.
        HeightResnap(19, 3, 10, 17, false);
        HeightResnap(1, -3, 10, 3, false);

        sites.World.Clear();
        sites.Existing(-4, 0, 7);
        sites.Existing(4, 0, 13);
        Require(Plan(single).Elevation == 7 && Plan(single).Cells[0].RequiresWrite,
            "An unresolved tie must use the lower elevation and still allow placement.");
        sites.World.Clear();
        sites.World[(-4, -4)] = new TerrainDesignationSample(-4, -4, Kind.Leveling, (1, 2, 14, 3));
        var islands = At(Flat(0, 0, Kind.Leveling, 4), Flat(12, 0, Kind.Leveling, 2));
        var moved = Plan(islands);
        Require(moved.Cells[0].Target!.Value.Targets.NW == 14 && moved.Cells[1].Target!.Value.Targets.NW == 12,
            "Diagonal corner selection or the shared shift between islands was lost.");
        sites.World.Clear();
        sites.Existing(-4, 0, 8);
        sites.Existing(8, 0, 16);
        var line = new[] { single, single.Layout.AtCursor(6, 2, 14) };
        var connected = planner.Plan(line, sites, null, 1, false);
        var fixedHeight = planner.Plan(line, sites, null, 1, true);
        Require(connected.Cells.All(c => c.Target!.Value.Targets.NW == 9)
            && fixedHeight.Cells.All(c => c.Target!.Value.Targets.NW == 11),
            "Earlier copies must take priority, and the offset must only be added once.");
        sites.World.Clear();
        sites.Existing(4, 0, 17);
        Require(planner.Plan(line, sites, null, 0, false).Elevation == 10,
            "The first copy snapped to work replaced by a later copy.");
        sites.Occupied.Add((4, 0));
        Require(planner.Plan(line, sites, null, 0, false).Elevation == 17,
            "A later blocked copy hid a surviving neighbor.");
        sites.Occupied.Clear();

        var view = new TerrainPatternLayout(AsymmetricPattern());
        for (int turn = 0; turn < 4; turn++, view = view.RotateClockwise())
        foreach (float yaw in new[] { 0f, 45f, 46f, 90f, 135f, 180f, 225f, 270f, 315f })
        foreach (bool shift in new[] { false, true })
        {
            bool vertical = ((yaw > 45 && yaw < 135) || (yaw > 225 && yaw < 315)) ^ shift;
            var expected = vertical ? view.FlipVertical() : view.FlipHorizontal();
            var actual = view.FlipFromCamera(yaw, shift);
            for (int i = 0; i < view.Count; i++)
                Require(actual[i].Equals(expected[i]), $"Wrong reflection at turn {turn}, yaw {yaw}, shift {shift}.");
        }

        void HeightResnap(int neighbor, int delta, int survivor, int expected, bool blocked)
        {
            sites.World.Clear();
            var pair = At(Flat(0, 0, Kind.Leveling, 0), new TerrainDesignationSample(4, 0, Kind.Leveling, (0, 0, delta, 0)));
            sites.Existing(8, -4, neighbor);
            sites.Existing(4, 0, survivor);
            var plan = Plan(pair);
            Require(plan.Cells[0].RequiresWrite && plan.Elevation == expected
                && (plan.Cells[1].Status == TerrainCellStatus.Blocked) == blocked,
                "Height rejection left the excluded end pulling the placement.");
        }
    }
}
#endif
