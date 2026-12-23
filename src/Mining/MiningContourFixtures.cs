// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Planning;
using Mafi;
using Mafi.Collections;

namespace AutoTerrainDesignations.Mining;

internal static partial class MiningFixtures
{
    internal static bool ValidateContour(out string failure)
    {
        const string rock = "Product_Rock";
        var core = new Tile2i(12, 12);
        var edge = core.AddX(4);
        var origins = new[] { core, edge };
        var world = new Dictionary<Tile2i, CapturedTerrainColumn>();
        var flat = new CapturedTerrainColumn(0, false, Array.Empty<CapturedTerrainLayer>());
        for (int x = 0; x < 32; x++)
        for (int y = 0; y < 32; y++) world.Add(new Tile2i(x, y), flat);

        CapturedTerrainLayer Layer(string product, float top, float bottom) =>
            new(product, product, top, bottom, top - bottom, 10 - top, 1, false);
        foreach (var t in MiningPlanner.Cells(core))
            world[t] = new CapturedTerrainColumn(10, false, new[] { Layer("Iron", 10, 0) });

        MiningRequest Request(int quality, float farBottom = 5, string waste = rock, bool building = false,
            bool wall = false)
        {
            foreach (var t in MiningPlanner.Cells(edge))
            {
                float bottom = t == edge.AddX(3) ? farBottom : 5;
                world[t] = new CapturedTerrainColumn(10, false, new[] {
                    Layer(waste, 10, 8), Layer("Iron", 8, bottom), Layer(waste, bottom, 0)
                }, isRetained: wall && t.X == edge.X);
            }
            var policy = new MiningPolicy(quality, 1, 0, null, 1, 0, 0, 0, 0, true, 10,
                false, building, false, 0, 0, 1, 1);
            return new MiningRequest(origins, new[] { "Iron" }, policy, new Tile2i(32, 32),
                world, building ? new HashSet<Tile2i> { new(18, 10) } : new HashSet<Tile2i>()).Seal();
        }

        // Two flat squares. Removing the east one leaves a bank rising 1,2,3,4
        // (1.25,2.5,3.75,5 in the steep check). All 48 cubic tiles of edge iron
        // still slide in. The four lanes save 40 cubic tiles of rock, not the
        // 112 that a direct-only comparison would report.
        var request = Request(0);
        var original = MiningPlanner.Execute(request, MiningStage.DirectSafety);
        var final = MiningPlanner.Execute(request);
        if (original.Depths.Count != 2 || final.Depths.Count != 1 || !final.Depths.ContainsKey(core)
            || final.Corners.Count != 4 || final.Corners.Values.Any(h => h != 0))
        {
            failure = "Off should trim a recoverable ore-bearing edge and preserve the original floor.";
            return false;
        }
        if (MiningPlanner.Execute(Request(0, wall: true)).Depths.Count != 2)
        {
            failure = "Trimming counted iron held behind the retaining wall as recoverable by collapse.";
            return false;
        }
        var projection = new MiningContourProjection(request, original, origins,
            new HashSet<string> { "Iron" }, 1f, new HashSet<Tile2i>(), () => { });
        if (!projection.Initialize())
        {
            failure = "Complete mine contour fixture unexpectedly requested outside terrain.";
            return false;
        }
        original.Depths.Remove(edge);
        projection.SetRemoved(edge, true);
        if (!projection.Evaluate() || projection.HasLoss || projection.Savings != 40)
        {
            failure = "Contour projection double-counted waste, or lost iron above the projected bank.";
            return false;
        }

        // Just one outer column is slightly deeper. Only the steeper bank
        // strands ore. Check the actual layer, not a center sample or bar.
        if (MiningPlanner.Execute(Request(0, 4.875f)).Depths.Count != 2
            || MiningPlanner.Execute(Request(1, 4.875f)).Depths.Count != 1
            || MiningPlanner.Execute(Request(2, 4)).Depths.Count != 2
            || MiningPlanner.Execute(Request(3, 4)).Depths.Count != 1
            || MiningPlanner.Execute(Request(4, 0)).Depths.Count != 2
            || MiningPlanner.Execute(Request(4, 5, "Sand")).Depths.Count != 2)
        {
            failure = "Ore quality, a deep edge seam or the rock/dirt saving guard changed.";
            return false;
        }

        // A sparse worker snapshot must request the missing bank columns
        // without changing the source request. Standalone replay keeps the rim.
        var sparse = new Dictionary<Tile2i, CapturedTerrainColumn>();
        foreach (var o in origins)
        foreach (var t in MiningPlanner.Cells(o)) sparse.Add(t, request.Column(t));
        var staged = new MiningRequest(origins, request.ProductIds, request.Policy, request.TerrainSize,
            sparse, new HashSet<Tile2i>());
        var first = staged.Seal();
        var pending = MiningPlanner.Execute(first, MiningStage.SafetyCoverage);
        if (pending.ContourPages == null || MiningPlanner.Execute(first).Depths.Count != 2)
        {
            failure = "A partially captured bank was treated as if it were empty.";
            return false;
        }
        foreach (var tile in MiningContour.CaptureFacts(staged, pending.ContourPages))
            sparse.Add(tile, request.Column(tile));
        if (!HaveSameGeometry(final, MiningPlanner.Execute(staged.Seal(), MiningStage.SafetyCoverage))
            || MiningPlanner.Execute(first).Depths.Count != 2)
        {
            failure = "Staged bank capture changed the sealed input or disagreed with full terrain.";
            return false;
        }

        // The original north face stops short of the building. A new
        // north-east corner at (16,12) would reach it through (17,11).
        world[new Tile2i(17, 11)] = new CapturedTerrainColumn(10, false, new[] { Layer(rock, 10, 0) });
        if (MiningPlanner.Execute(Request(0)).Depths.Count != 1
            || MiningPlanner.Execute(Request(0, building: true)).Depths.Count != 2)
        {
            failure = "Trimming must not expose a new collapse path to a building.";
            return false;
        }

        var live = new Dict<Tile2i, int>();
        live.Add(core.AddX(-4), 0);
        live.Add(core.AddX(4), 0);
        if (MiningContour.PreservesAccess(live, core, 1))
        {
            failure = "Trimming severed a one-square corridor.";
            return false;
        }
        foreach (int x in new[] { -4, 0, 4 }) live.Add(core.AddX(x).AddY(4), 0);
        if (!MiningContour.PreservesAccess(live, core, 1) || MiningContour.PreservesAccess(live, core, 2))
        {
            failure = "A one-lane detour was mistaken for a two-lane corridor.";
            return false;
        }
        return ValidateContourBudgets(out failure);
    }

    private static bool ValidateContourBudgets(out string failure)
    {
        var a = new Tile2i(0, 0);
        var b = new Tile2i(4, 0);
        CapturedTerrainColumn Column(string product, int amount) => new(amount, false, new[] {
            new CapturedTerrainLayer(product, product, amount, 0, amount, 0, 1, false) });
        var iron = Column("Iron", 100);
        var copper = Column("Copper", 100);
        var dirt = Column("Product_Dirt", 200);
        foreach (var (quality, local, total) in new[] { (0, 0, 0), (1, 2, 4),
                     (2, 5, 10), (3, 10, 20), (4, 20, 40) })
        {
            var budget = new MiningContourBudget(quality, new HashSet<string> { "Iron", "Copper" });
            budget.Record(a, iron, 0);
            budget.Record(b, Column("Iron", 3900), 0);
            budget.Record(a, copper, 0);
            budget.BeginTrial();
            bool allowed = budget.Compare(a, iron, 0, 0, local)
                && budget.Compare(b, iron, 0, 0, total - local);
            budget.BeginTrial();
            bool overSquare = budget.Compare(a, iron, 0, 0, local + 1);
            budget.BeginTrial();
            // A previous removal already used part of the mine's allowance.
            bool overMine = budget.Compare(a, iron, 0, local, local)
                && budget.Compare(b, iron, 0, 0, total - local + 1);
            budget.BeginTrial();
            bool overCopper = budget.Compare(a, copper, 0, 0, 2);
            if (!allowed || overSquare || overMine || overCopper)
            {
                failure = $"Contour budget failed at quality {quality}. Check per-square, cumulative and multi-ore limits.";
                return false;
            }
            if (quality == 0) continue;
            budget.BeginTrial();
            budget.Compare(a, iron, 0, 0, 1);
            budget.Compare(a, dirt, 0, 0, 4);
            if (budget.WorthRemoving)
            {
                failure = "Four cubic tiles of avoided waste must not pay for one cubic tile of ore.";
                return false;
            }
            budget.Compare(b, dirt, 0, 0, 1);
            if (!budget.WorthRemoving)
            {
                failure = "The exact five-to-one trade should be accepted.";
                return false;
            }
        }
        failure = string.Empty;
        return true;
    }
}
