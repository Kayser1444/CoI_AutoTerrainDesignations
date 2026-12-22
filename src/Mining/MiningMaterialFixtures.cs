// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining;

internal static partial class MiningFixtures
{
    internal static bool ValidateCommonMaterials(out string failure)
    {
        const string dirt = "Product_Dirt", rock = "Product_Rock";
        var origin = new Tile2i(12, 12);
        var area = new[] { origin, origin.AddX(4), origin.AddX(8) };
        var world = new Dictionary<Tile2i, CapturedTerrainColumn>();
        CapturedTerrainColumn Column(float bedrock)
        {
            var layers = new List<CapturedTerrainLayer> {
                new("Dirt", dirt, 10, 8, 2, 0, 0.44f, false)
            };
            if (bedrock < 8)
                layers.Add(new("Rock", rock, 8, bedrock, 8 - bedrock, 2, 1.53f, false));
            // Vanilla gives both layers the same product ID.
            // Some deposits have a finite bedrock seam above additional
            // ordinary rock. Neither that rock nor the final layer is a target.
            layers.Add(new("Bedrock", rock, bedrock, bedrock - 1, 1, 10 - bedrock, 1.53f, true));
            layers.Add(new("Rock", rock, bedrock - 1, -10, bedrock + 9, 11 - bedrock, 1.53f, false));
            layers.Add(new("Bedrock", rock, -10, -1010, 1000, 20, 1.53f, true));
            return new CapturedTerrainColumn(10, false, layers.ToArray());
        }
        void Fill(float bottom)
        {
            var column = Column(bottom);
            for (int y = 0; y < 40; y++)
            for (int x = 0; x < 40; x++) world[new Tile2i(x, y)] = column;
        }
        MiningRequest Request(string product, int layers = 0, int? limit = null, int strength = 0,
            Dictionary<Tile2i, CapturedTerrainColumn>? captured = null)
        {
            var policy = new MiningPolicy(0, 1, layers, limit, 0, 0, 0, 0, 0, strength > 0,
                strength, false, false, false, 0, 0, 1, 1);
            return new MiningRequest(area, new[] { product }, policy, new Tile2i(40, 40),
                captured ?? world, new HashSet<Tile2i>());
        }
        bool Flat(MiningRequest request, int height)
        {
            var plan = MiningPlanner.Execute(request);
            return plan.Depths.Count == area.Length && plan.Corners.Count == 8
                && plan.Corners.Values.All(h => h == height);
        }

        Fill(2);
        if (!Flat(Request(dirt), 8) || !Flat(Request(rock), 2) ||
            !Flat(Request(dirt, layers: 1), 9) || !Flat(Request(rock, layers: 4), 6) ||
            !Flat(Request(rock, limit: 5), 5) || MiningPlanner.Execute(Request(rock, layers: 2)).Depths.Count != 0)
        { failure = "Explicit Dirt/Rock must follow their own layer and respect both depth limits."; return false; }
        Fill(8);
        if (MiningPlanner.Execute(Request(rock)).Outcome != "NoQualifyingOre" || !Flat(Request(dirt), 8))
        { failure = "Bedrock or deeper layers qualified as ordinary Rock."; return false; }

        // Test a fractional high spot inside a square and on the outer edge,
        // beyond the 4x4 discovery scan. No ocean protection supplies extra facts.
        foreach (var high in new[] { origin.AddXy(2), origin.AddX(4).AddY(1), origin.AddX(12).AddY(3) })
        foreach (int strength in new[] { 0, 5, 10 })
        {
            Fill(2);
            world[high] = Column(6.25f);
            var facts = new Dictionary<Tile2i, CapturedTerrainColumn>();
            foreach (var o in area)
            foreach (var t in MiningPlanner.Cells(o)) facts[t] = world[t];
            var staged = Request(rock, strength: strength, captured: facts);
            var body = MiningPlanner.Execute(staged.Seal(), MiningStage.Body);
            foreach (var t in MiningPlanner.NextCapture(staged, MiningStage.Body, body)!) facts[t] = world[t];
            var direct = MiningPlanner.Execute(staged.Seal(), MiningStage.DirectSafety);
            var plan = MiningPlanner.Execute(Request(rock, strength: strength));
            if (plan.Depths.Count != area.Length || !HaveSameGeometry(direct, plan)
                || plan.Corners.Values.Max() != 7 || (strength == 10 ? plan.Corners.Values.Min() != 7 : plan.Corners.Values.Min() >= 7))
            { failure = $"Rock smoothing lost the local bedrock boundary at {high}."; return false; }
            foreach (var o in area)
            for (int y = 0; y <= 4; y++)
            for (int x = 0; x <= 4; x++)
            {
                var t = o + new RelTile2i(x, y);
                if (MiningSafety.Height(plan, o, x, y) < (t == high ? 6.25f : 2f))
                { failure = $"Rock excavation would cross bedrock at {t}."; return false; }
            }
            foreach (var corner in plan.Corners)
            foreach (var next in new[] { corner.Key.AddX(4), corner.Key.AddY(4) })
                if (plan.Corners.TryGetValue(next, out int h) && Math.Abs(corner.Value - h) > 1)
                { failure = "Bedrock protection violated the maximum slope."; return false; }
        }

        // A requested common product must be protected by the same recovery
        // budget as ore. Only the other common product can count as saved waste.
        foreach (var product in new[] { dirt, rock })
        {
            var budget = new MiningContourBudget(0, new HashSet<string> { product });
            var column = Column(2);
            budget.Record(origin, column, 0);
            budget.BeginTrial();
            // The first two units below the scan floor are a finite seam
            // and more rock. Only a Dirt scan can count them as waste.
            if (!budget.Compare(origin, column, 0, 0, 2) || budget.WasteSaved != (product == dirt ? 2 : 0) ||
                budget.Compare(origin, column, 0, 0, 10))
            { failure = $"Incorrect finite seam or target accounting for {product}."; return false; }
            budget.BeginTrial();
            int from = product == dirt ? 2 : 8;
            int to = product == dirt ? 8 : 10;
            if (!budget.Compare(origin, column, from, from, to) || budget.WasteSaved != to - from)
            { failure = $"Overburden accounting failed for {product}."; return false; }
        }
        failure = string.Empty;
        return true;
    }
}
