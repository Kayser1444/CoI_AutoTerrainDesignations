// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining;

internal static partial class MiningFixtures
{
    internal static bool ValidateBuriedResources(out string failure)
    {
        const string rock = "Product_Rock", iron = "Product_IronOre", coal = "Product_Coal";
        var origin = new Tile2i(12, 12);
        CapturedTerrainLayer Layer(string product, float top, float bottom, bool bedrock = false) =>
            new(bedrock ? "Bedrock" : product, product, top, bottom, top - bottom, 12 - top, 1, bedrock);
        var column = new CapturedTerrainColumn(12, false, new[] {
            Layer(rock, 12, 11), Layer(rock, 11, 8, true), Layer(iron, 8, 4),
            Layer(rock, 4, 3.75f, true), Layer(coal, 3.75f, 0), Layer(rock, 0, -1000, true)
        });
        var world = new Dictionary<Tile2i, CapturedTerrainColumn>();
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++) world[new Tile2i(x, y)] = column;
        MiningRequest Request(string[] targets, int layers = 0, int? limit = null, float purity = 0)
        {
            var policy = new MiningPolicy(0, 1, layers, limit, 0, 0, purity, 0, 0,
                false, 0, true, false, false, 0, 0, 1, 1);
            return new MiningRequest(new[] { origin }, targets, policy, new Tile2i(32, 32),
                world, new HashSet<Tile2i>());
        }
        bool Reaches(MiningRequest request, int h)
        {
            var plan = MiningPlanner.Execute(request);
            return plan.Depths.Count == 1 && plan.Corners.Count == 4 && plan.Corners.Values.All(v => v == h);
        }
        var ore = new[] { iron };
        var mixed = new[] { iron, coal };
        if (!Reaches(Request(ore), 4) || !Reaches(Request(new[] { coal }), 0)
            || !Reaches(Request(mixed), 0) || !Reaches(Request(new[] { rock }), 11))
        { failure = "Finite bedrock hid ore, or explicit Rock crossed the first seam."; return false; }
        if (!Reaches(Request(ore, layers: 6), 6) || !Reaches(Request(mixed, limit: 3), 3)
            || MiningPlanner.Execute(Request(ore, layers: 4)).Depths.Count != 0
            || MiningPlanner.Execute(Request(ore, limit: 9)).Depths.Count != 0)
        { failure = "A buried resource bypassed a relative or absolute excavation limit."; return false; }
        // Exactly four units of iron, three of bedrock and one of ordinary rock.
        if (!Reaches(Request(ore, limit: 4, purity: 0.5f), 4)
            || MiningPlanner.Execute(Request(ore, limit: 4, purity: 0.51f)).Depths.Count != 0)
        { failure = "Ore quality must include finite bedrock as overburden exactly once."; return false; }
        var budget = new MiningContourBudget(0, new HashSet<string>(mixed));
        budget.Record(origin, column, 0);
        budget.BeginTrial();
        if (budget.Compare(origin, column, 0, 0, 1))
        { failure = "Contour trimming lost buried coal with quality Off."; return false; }
        budget.BeginTrial();
        if (!budget.Compare(origin, column, 8, 8, 11) || budget.WasteSaved != 3)
        { failure = "Finite bedrock was not counted as waste."; return false; }
        budget.BeginTrial();
        if (!budget.Compare(origin, column, -50, -50, 0) || budget.WasteSaved != 0)
        { failure = "The synthetic bottom counted as recoverable material."; return false; }

        // A spike in a lower deposit must not influence the shallow scan.
        // The first seam is level. The deeper floor drops from 0 to -15.
        var spike = new CapturedTerrainColumn(12, false, new[] {
            Layer(iron, 12, 11), Layer(rock, 11, 8, true),
            Layer(iron, 8, -15), Layer(rock, -15, -1015, true)
        });
        world[origin] = spike;
        var targets = new HashSet<string>(ore);
        var filter = MiningSpikeFilterParameters.VanillaCorrection;
        if (MiningSpikeFilter.TryGetCutoff(Request(ore), origin, spike, targets, 8, filter, out _)
            || !MiningSpikeFilter.TryGetCutoff(Request(ore), origin, spike, targets, -15, filter, out float cutoff)
            || cutoff != -4)
        { failure = "Spike filtering compared different bedrock surfaces across a seam."; return false; }
        failure = string.Empty;
        return true;
    }
}
