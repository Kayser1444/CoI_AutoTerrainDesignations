// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AutoTerrainDesignations.Access.Worker;
using Mafi;

namespace AutoTerrainDesignations.Access;

internal static partial class AccessPathSearch
{
    private static bool ValidateLocalRefinement(out string failure)
    {
        var heights = new Dictionary<Tile2i, int>();
        for (int y = 0; y <= 40; y++)
        for (int x = 0; x <= 40; x++)
            heights[new Tile2i(x, y)] = 8;
        var centers = new Dictionary<Tile2i, int>();
        for (int x = 8; x <= 28; x += 4) centers[new Tile2i(x, 16)] = 8;
        var start = new Tile2i(8, 16);
        var goal = new Tile2i(28, 16);
        var flat = new AccessHeightProfile(8, 8, 8, 8);
        var fixedProfiles = new Dictionary<Tile2i, AccessHeightProfile> { [start] = flat, [goal] = flat };
        var snapshot = new AccessSearchSnapshot(Tile2i.Zero, new Tile2i(40, 40), goal,
            4, 12, true, true, true, 1f, 1f, heights, centers, fixedProfiles, fixedProfiles.Keys,
            Array.Empty<Tile2i>(), Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
            Array.Empty<Tile2i>(), Array.Empty<AccessDurabilityCorner>(), vehicleWidth: 3);
        var request = new AccessPathRequest("unnecessary-fill", snapshot,
            new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { start }),
            new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { goal }),
            1, AccessPathIntent.ConstructAccessway);
        var east = new Tile2i(4, 0);
        var path = new[]
        {
            new AccessSearchNode(new Tile2i(12, 16), 8, AccessSearchMode.Flat, entryDirection: east),
            new AccessSearchNode(new Tile2i(16, 16), 9, AccessSearchMode.XPositive, entryDirection: east),
            new AccessSearchNode(new Tile2i(20, 16), 9, AccessSearchMode.XNegative, entryDirection: east),
            new AccessSearchNode(new Tile2i(24, 16), 8, AccessSearchMode.Flat, entryDirection: east),
            new AccessSearchNode(goal, 8, AccessSearchMode.Existing)
        };
        var seed = BuildResult(true, string.Empty, start,
            new AccessSearchNode(start, 8, AccessSearchMode.Existing), path,
            36f + 4f * snapshot.Policy.GeneratedVFixedCost, 5, new Dictionary<string, int>(),
            snapshot, AccessReachedGoalKind.FixedNetwork);
        var plan = AccessPathMaterializer.Materialize(snapshot, seed);
        var initial = AccessSearchExecutionOutcome.Completed(seed, plan, default, TimeSpan.Zero, 0);
        var best = initial;
        RefineRoute(request, initial, Stopwatch.StartNew(), TimeSpan.FromSeconds(2), null,
            outcome => best = outcome, null);
        if (!plan.IsValid || !best.Plan.IsValid || best.Plan.Designations.Count != 0
            || best.SearchResult.Cost >= seed.Cost || !best.SearchResult.Path.Last().Equals(path.Last())
            || path[1].Mode != AccessSearchMode.XPositive || plan.Designations.Count != 2)
        {
            failure = "local refinement must remove the hump without changing the offered route or goal";
            return false;
        }
        var stages = new List<AccessSearchStage>();
        AccessHybridSearch.Execute(request, 5, 3, () => AccessBandCostNetwork.LoadEmbedded(true),
            null, (_, _, _) => { }, stageChanged: stages.Add);
        if (stages.Count < 3 || stages[0] != AccessSearchStage.Guided
            || !stages.Contains(AccessSearchStage.Wider) || stages.Last() != AccessSearchStage.FullAStar)
        {
            failure = "hybrid progress must identify the guided passes and unrestricted algorithm";
            return false;
        }
        failure = string.Empty;
        return true;
    }
}
