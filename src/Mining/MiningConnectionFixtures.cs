// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining;

internal static partial class MiningFixtures
{
    internal static bool ValidateConnections(out string failure)
    {
        const string sand = "Product_Sand";
        var start = new Tile2i(12, 12);
        var core = new[] { start, start.AddX(4), start.AddY(4), start.AddXy(4) };
        var world = new Dictionary<Tile2i, CapturedTerrainColumn>();
        var dirt = Column(0);
        for (int y = 0; y < 48; y++)
        for (int x = 0; x < 96; x++) world.Add(new Tile2i(x, y), dirt);
        foreach (var o in core)
        foreach (var t in MiningPlanner.Cells(o)) world[t] = Column(2);

        CapturedTerrainColumn Column(float amount) => new(4, false, new[] {
            new CapturedTerrainLayer("Sand", sand, 4, 4 - amount, amount, 0, 1, false),
            new CapturedTerrainLayer("Dirt", "Product_Dirt", 4 - amount, 0, 4 - amount, amount, 1, false)
        });

        MiningPlan Plan(int width, Tile2i patch, float amount, MiningStage stage = MiningStage.Body)
        {
            world[patch] = Column(amount);
            var policy = new MiningPolicy(0, 1, 0, null, width, 0, 0, 0, 0,
                false, 1, false, false, false, 0, 0, 1, 1);
            var request = new MiningRequest(core.Append(patch).ToArray(), new[] { sand },
                policy, new Tile2i(96, 48), world, new HashSet<Tile2i>());
            var plan = MiningPlanner.Execute(request, stage);
            world[patch] = dirt;
            return plan;
        }

        var far = new Tile2i(72, 12);
        foreach (int width in new[] { 1, 2 })
        foreach (float amount in new[] { 1f / 1024, 1f })
        {
            var plan = Plan(width, far, amount);
            failure = $"A {amount} sand patch triggered a {width}-wide corridor or lost its order.";
            if (plan.Depths.Count != 5 || !plan.Depths.TryGetValue(far, out int depth)
                || depth != 3 || !core.All(plan.Depths.ContainsKey)) return false;
        }
        var near = new Tile2i(24, 12);
        var gap = new Tile2i(20, 12);
        failure = "Corridor cost must account for distance, clearance and selected material only.";
        if (!Plan(1, near, 1).Depths.ContainsKey(gap)
            || Plan(2, near, 1).Depths.ContainsKey(gap)
            || !Plan(2, near, 2).Depths.ContainsKey(gap)
            || Plan(0, near, 2).Depths.ContainsKey(gap)) return false;

        var complete = Plan(2, far, 1f / 1024, MiningStage.Complete);
        failure = "The final floor lost the isolated trace or reconnected it during smoothing.";
        if (complete.Depths.Count != 5 || !complete.Corners.TryGetValue(far, out int floor)
            || floor != 3) return false;
        failure = string.Empty;
        return true;
    }
}
