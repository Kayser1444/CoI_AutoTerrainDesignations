// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
// Auto Terrain Designations - Spatial Geometry: Flood Fill, Hull, Smoothing
using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Collections;


namespace AutoTerrainDesignations.Mining
{
    internal sealed partial class MiningPlanner
    {
        private void FilterIsolatedDesignations(
            Dict<Tile2i, int> maxOreDepths,
            HashSet<string> targetProductIds,
            Dictionary<Tile2i, List<MiningOreInterval>> resourceDetailsByTile,
            int purityLevel)
        {
            if (maxOreDepths.Count == 0)
                return;

            int clampedPurityLevel = Math.Max(0, Math.Min(4, purityLevel));
            int minComponentSize = m_policy.MinComponentSize;

            // Find all connected components
            var visited = new HashSet<Tile2i>();
            var components = new List<List<Tile2i>>();

            foreach (var tile in maxOreDepths.Keys)
            {
                Checkpoint();
                if (!visited.Contains(tile))
                {
                    var component = new List<Tile2i>();
                    FloodFill(tile, maxOreDepths, visited, component);
                    components.Add(component);
                }
            }

            if (components.Count <= 1)
                return; // No isolated components to prune

            // Always keep the largest component; prune the rest by size + ore height
            var mainComponent = components.OrderByDescending(c => c.Count).First();

            var tilesToRemove = new List<Tile2i>();
            foreach (var component in components)
            {
                Checkpoint();
                if (component == mainComponent)
                    continue;

                // Size-based filter (aggressiveness scales with purity level)
                if (minComponentSize > 0 && component.Count < minComponentSize)
                {
                    tilesToRemove.AddRange(component);
                    continue;
                }

                // Ore-height filter
                if (IsIsolatedComponentBelowThreshold(component, targetProductIds, resourceDetailsByTile, clampedPurityLevel))
                    tilesToRemove.AddRange(component);
            }

            foreach (var tile in tilesToRemove)
                maxOreDepths.Remove(tile);

            if (tilesToRemove.Count > 0)
                LogDebug(string.Format("Filtered out {0} tiles from isolated designations below threshold", tilesToRemove.Count));
        }

        // A cubic tile of selected material pays for one additional 4x4 corridor
        // square. Charge the gap at the vehicle's full width, not the endpoints.
        // This is a construction budget only. All selected depths remain in place.
        private void FillRectilinearHull(
            Dict<Tile2i, int> depths,
            HashSet<string> targets,
            Dictionary<Tile2i, List<MiningOreInterval>> resources,
            int width)
        {
            if (width <= 0) return;
            var components = new List<List<Tile2i>>();
            var visited = new HashSet<Tile2i>();
            foreach (var tile in depths.Keys)
            {
                if (visited.Contains(tile)) continue;
                var component = new List<Tile2i>();
                FloodFill(tile, depths, visited, component);
                components.Add(component);
            }
            if (components.Count == 1)
            {
                FinishHull(depths, width);
                return;
            }

            // Start with the richest patch. A rejected patch must not become
            // a stepping stone, or be joined again by the two-lane clearance pass.
            var groups = new List<Dict<Tile2i, int>>();
            bool hasDetachedTraces = false;
            var ranked = components.Select(c => (Tiles: c, Volume: c.Sum(t =>
                (double)GetTargetProductAmount(t, targets, resources))))
                .OrderByDescending(c => c.Volume).ThenByDescending(c => c.Tiles.Count)
                .ThenBy(c => c.Tiles[0].Y).ThenBy(c => c.Tiles[0].X);
            foreach (var patch in ranked)
            {
                Checkpoint();
                Dict<Tile2i, int>? nearest = null;
                Tile2i from = default, to = default;
                long bestDistance = long.MaxValue;
                bool needsPath = false;
                if (patch.Volume >= width)
                {
                    foreach (var group in groups)
                    foreach (var a in group.Keys)
                    foreach (var b in patch.Tiles)
                    {
                        Checkpoint();
                        // Keep the usual closest-pair choice among affordable
                        // routes, but charge for both legs of the actual L.
                        long dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
                        long distance = dx * dx + dy * dy;
                        long gap = (dx + dy) / 4 - 1;
                        if (distance >= bestDistance || gap * width > patch.Volume) continue;
                        bestDistance = distance;
                        needsPath = gap > 0;
                        nearest = group;
                        from = a;
                        to = b;
                    }
                }

                if (nearest == null)
                {
                    // A trace that can't justify even one row stays at its
                    // selected footprint. A larger distant patch gets its own mine.
                    if (groups.Count > 0 && patch.Volume <= width)
                    {
                        hasDetachedTraces = true;
                        continue;
                    }
                    nearest = new Dict<Tile2i, int>();
                    groups.Add(nearest);
                }
                foreach (var tile in patch.Tiles) nearest[tile] = depths[tile];
                if (needsPath)
                    JoinPatches(nearest, from, to, width);
            }

            // Clearance ties depend on scan order. Keep the original order of
            // ore squares when every patch shares one connected mine.
            if (groups.Count == 1 && !hasDetachedTraces)
            {
                foreach (var pair in groups[0])
                    if (!depths.ContainsKey(pair.Key)) depths.Add(pair.Key, pair.Value);
                FinishHull(depths, width);
                return;
            }
            foreach (var group in groups)
            {
                FinishHull(group, width);
                foreach (var pair in group)
                {
                    Checkpoint();
                    // A route to another patch may cross an original ore square.
                    // Keep the ore depth instead of the corridor's estimate.
                    if (!depths.ContainsKey(pair.Key)) depths.Add(pair.Key, pair.Value);
                }
            }
        }

        private void JoinPatches(Dict<Tile2i, int> depths, Tile2i from, Tile2i to, int width)
        {
            var path = ComputeRectilinearPath(from, to);
            foreach (var tile in path)
                if (!depths.ContainsKey(tile)) depths[tile] = NearestDepth(tile, depths);
            if (width < 2) return;

            // Complete 2x2 junctions with a single missing square at the bend
            // or where the corridor meets an existing body.
            foreach (var tile in path)
            {
                Checkpoint();
                for (int dy = 0; dy >= -4; dy -= 4)
                for (int dx = 0; dx >= -4; dx -= 4)
                {
                    var anchor = tile + new RelTile2i(dx, dy);
                    if (CountMissingInAnchor(anchor, depths) != 1) continue;
                    GetTwoByTwoBlock(anchor, out var a, out var b, out var c, out var d);
                    var missing = !depths.ContainsKey(a) ? a : !depths.ContainsKey(b) ? b
                        : !depths.ContainsKey(c) ? c : d;
                    depths[missing] = NearestDepth(missing, depths);
                }
            }
        }

        private void FinishHull(Dict<Tile2i, int> depths, int width)
        {
            FillInteriorHoles(depths);
            if (width < 2) return;
            EnforceMinimumClearanceTwo(depths);
            FillInteriorHoles(depths);
        }

        /// <summary>
        /// Ensures every tile in the designation is reachable by a 2×2 brush (clearance=2),
        /// adding the minimum number of extra tiles needed.
        ///
        /// Concepts:
        ///   Anchor – the lower-left corner of a 2×2 block.  An anchor at (ax,ay) covers
        ///     tiles t00=(ax,ay), t10=(ax+4,ay), t01=(ax,ay+4), t11=(ax+4,ay+4).
        ///   Passable anchor – one where all 4 tiles are present in maxOreDepths.
        ///   A tile is "covered" iff at least one of its 4 containing anchors is passable.
        ///   The designation is traversable iff every tile is covered AND the graph of
        ///   passable anchors (edges between cardinally adjacent anchors) is connected.
        ///
        /// Three-phase algorithm:
        ///   Phase 1 – Coverage: single pass over all original tiles; for each uncovered
        ///     tile, activate the cheapest containing anchor (fewest missing tiles).
        ///   Phase 1.5 – Adjacency: for every pair of cardinal-adjacent tiles that share
        ///     no passable anchor, activate the cheaper of the two shared anchors.  Loops
        ///     until stable.  This fixes "mouth" junctions where a corridor meets an ore
        ///     body at an edge the previous phase chose a non-overlapping anchor for.
        ///   Phase 2 – Connectivity: Dijkstra from the largest passable-anchor component
        ///     across all anchor positions in the expanded bounding box (edge cost =
        ///     missing tiles per anchor).  When another component is reached, activate
        ///     anchors along the cheapest path.  Repeats until one component remains.
        /// </summary>
        private int EnforceMinimumClearanceTwo(Dict<Tile2i, int> maxOreDepths)
        {
            if (maxOreDepths.Count == 0)
                return 0;

            int totalAdded = 0;

            // ── Phase 1: Coverage ─────────────────────────────────────────────────────
            // For every original tile that isn't covered by any passable anchor, activate
            // the cheapest candidate anchor (fewest missing tiles).  One pass suffices
            // because tiles added for earlier entries are immediately visible.
            var originalTiles = new HashSet<Tile2i>(maxOreDepths.Keys);
            foreach (var tile in originalTiles)
            {
                Checkpoint();
                if (IsTileCovered(tile, maxOreDepths))
                    continue;

                // Pick the cheapest (fewest missing tiles) of the 4 candidate anchors.
                Tile2i bestAnchor = default;
                int fewestMissing = int.MaxValue;
                var candidateAnchors = new Tile2i[]
                {
                    new Tile2i(tile.X,     tile.Y    ),
                    new Tile2i(tile.X - 4, tile.Y    ),
                    new Tile2i(tile.X,     tile.Y - 4),
                    new Tile2i(tile.X - 4, tile.Y - 4),
                };
                foreach (var anchor in candidateAnchors)
                {
                Checkpoint();
                    int missing = CountMissingInAnchor(anchor, maxOreDepths);
                    if (missing < fewestMissing)
                    {
                        fewestMissing = missing;
                        bestAnchor = anchor;
                    }
                }

                var toAdd = new Dict<Tile2i, int>();
                AddMissingTilesForAnchor(bestAnchor, maxOreDepths, toAdd);
                foreach (var kvp in toAdd)
                    maxOreDepths[kvp.Key] = kvp.Value;
                totalAdded += toAdd.Count;
            }

            // ── Phase 1.5: Adjacency passability ─────────────────────────────────────
            // For every pair of cardinal-adjacent tiles, ensure they share a passable anchor.
            bool adjacencyChanged = true;
            while (adjacencyChanged)
            {
                Checkpoint();
                adjacencyChanged = false;
                var tilesNow = maxOreDepths.Keys.ToList();
                foreach (var tile in tilesNow)
                {
                Checkpoint();
                    foreach (var dir in s_cardinalDirections)
                    {
                Checkpoint();
                        var nb = Offset(tile, dir);
                        if (!maxOreDepths.ContainsKey(nb)) continue;

                        Tile2i shared1, shared2;
                        if (dir.X != 0)
                        {
                            int minX2 = Math.Min(tile.X, nb.X);
                            shared1 = new Tile2i(minX2, tile.Y);
                            shared2 = new Tile2i(minX2, tile.Y - 4);
                        }
                        else
                        {
                            int minY2 = Math.Min(tile.Y, nb.Y);
                            shared1 = new Tile2i(tile.X, minY2);
                            shared2 = new Tile2i(tile.X - 4, minY2);
                        }

                        if (IsFullTwoByTwoAtAnchor(shared1, maxOreDepths) ||
                            IsFullTwoByTwoAtAnchor(shared2, maxOreDepths))
                            continue;

                        int m1 = CountMissingInAnchor(shared1, maxOreDepths);
                        int m2 = CountMissingInAnchor(shared2, maxOreDepths);
                        var chosen = m1 <= m2 ? shared1 : shared2;
                        var toAdd2 = new Dict<Tile2i, int>();
                        AddMissingTilesForAnchor(chosen, maxOreDepths, toAdd2);
                        if (toAdd2.Count > 0)
                        {
                            foreach (var kvp in toAdd2)
                                maxOreDepths[kvp.Key] = kvp.Value;
                            totalAdded += toAdd2.Count;
                            adjacencyChanged = true;
                        }
                    }
                }
            }

            // ── Phase 2: Connectivity ─────────────────────────────────────────────────
            // Build a graph of passable anchors (cardinal adjacency).  If there are
            // multiple connected components, run Dijkstra from the largest component
            // outward through all anchor positions in the bounding box (edge cost =
            // missing tiles per anchor).  Activate anchors on the cheapest path when
            // another component is reached.  Repeat until the graph is fully connected.
            int minX = int.MaxValue, maxX = int.MinValue;
            int minY = int.MaxValue, maxY = int.MinValue;
            foreach (var tile in maxOreDepths.Keys)
            {
                Checkpoint();
                if (tile.X < minX) minX = tile.X;
                if (tile.X > maxX) maxX = tile.X;
                if (tile.Y < minY) minY = tile.Y;
                if (tile.Y > maxY) maxY = tile.Y;
            }
            minX -= 4; minY -= 4; maxX += 4; maxY += 4;

            while (true)
            {
                Checkpoint();
                // Collect all fully-passable anchors.
                var passable = new HashSet<Tile2i>();
                foreach (var tile in maxOreDepths.Keys)
                {
                Checkpoint();
                    var cas = new Tile2i[]
                    {
                        new Tile2i(tile.X,     tile.Y    ),
                        new Tile2i(tile.X - 4, tile.Y    ),
                        new Tile2i(tile.X,     tile.Y - 4),
                        new Tile2i(tile.X - 4, tile.Y - 4),
                    };
                    foreach (var a in cas)
                        if (IsFullTwoByTwoAtAnchor(a, maxOreDepths))
                            passable.Add(a);
                }

                if (passable.Count == 0)
                    break;

                // BFS to label connected components of passable anchors.
                var componentOf = new Dictionary<Tile2i, int>();
                int numComponents = 0;
                foreach (var start in passable)
                {
                Checkpoint();
                    if (componentOf.ContainsKey(start)) continue;
                    var bfsQ = new Queue<Tile2i>();
                    bfsQ.Enqueue(start);
                    componentOf[start] = numComponents;
                    while (bfsQ.Count > 0)
                    {
                Checkpoint();
                        var cur = bfsQ.Dequeue();
                        foreach (var dir in s_cardinalDirections)
                        {
                Checkpoint();
                            var nb = Offset(cur, dir);
                            if (passable.Contains(nb) && !componentOf.ContainsKey(nb))
                            {
                                componentOf[nb] = numComponents;
                                bfsQ.Enqueue(nb);
                            }
                        }
                    }
                    numComponents++;
                }

                if (numComponents <= 1)
                    break;

                // Largest component = Dijkstra source.
                var compSizes = new Dictionary<int, int>();
                foreach (var kvp in componentOf)
                    compSizes[kvp.Value] = (compSizes.ContainsKey(kvp.Value) ? compSizes[kvp.Value] : 0) + 1;
                int srcComp = -1, srcSize = -1;
                foreach (var kvp in compSizes)
                    if (kvp.Value > srcSize) { srcSize = kvp.Value; srcComp = kvp.Key; }

                // Dijkstra: seed with source-component passable anchors (cost 0).
                // Expand to any adjacent anchor within bounding box.
                // Stop when a passable anchor in another component is dequeued.
                var dist = new Dictionary<Tile2i, int>();
                var prev = new Dictionary<Tile2i, Tile2i>();
                var pq = new SortedSet<(int cost, int x, int y)>();
                foreach (var anchor in passable)
                {
                Checkpoint();
                    if (componentOf[anchor] != srcComp) continue;
                    dist[anchor] = 0;
                    pq.Add((0, anchor.X, anchor.Y));
                }

                bool found = false;
                Tile2i target = default;
                while (pq.Count > 0)
                {
                Checkpoint();
                    var entry = pq.Min;
                    pq.Remove(entry);
                    var (curCost, cx, cy) = entry;
                    var cur = new Tile2i(cx, cy);

                    if (dist.TryGetValue(cur, out int knownCost) && knownCost < curCost)
                        continue; // stale

                    if (componentOf.TryGetValue(cur, out int cid) && cid != srcComp)
                    {
                        target = cur;
                        found = true;
                        break;
                    }

                    foreach (var dir in s_cardinalDirections)
                    {
                Checkpoint();
                        var nb = Offset(cur, dir);
                        if (nb.X < minX || nb.X > maxX || nb.Y < minY || nb.Y > maxY)
                            continue;
                        int stepCost = CountMissingInAnchor(nb, maxOreDepths);
                        int newCost = curCost + stepCost;
                        if (!dist.TryGetValue(nb, out int oldCost) || newCost < oldCost)
                        {
                            dist[nb] = newCost;
                            prev[nb] = cur;
                            pq.Add((newCost, nb.X, nb.Y));
                        }
                    }
                }

                if (!found)
                    break;

                // Trace back and activate non-passable anchors on the path.
                var pathPos = target;
                while (true)
                {
                Checkpoint();
                    if (!IsFullTwoByTwoAtAnchor(pathPos, maxOreDepths))
                    {
                        var toAdd = new Dict<Tile2i, int>();
                        AddMissingTilesForAnchor(pathPos, maxOreDepths, toAdd);
                        foreach (var kvp in toAdd)
                            maxOreDepths[kvp.Key] = kvp.Value;
                        totalAdded += toAdd.Count;
                    }
                    if (!prev.TryGetValue(pathPos, out Tile2i prevPos))
                        break;
                    pathPos = prevPos;
                }
            }

            return totalAdded;
        }

        private bool IsTileCovered(Tile2i tile, Dict<Tile2i, int> maxOreDepths)
        {
            if (IsFullTwoByTwoAtAnchor(new Tile2i(tile.X,     tile.Y    ), maxOreDepths)) return true;
            if (IsFullTwoByTwoAtAnchor(new Tile2i(tile.X - 4, tile.Y    ), maxOreDepths)) return true;
            if (IsFullTwoByTwoAtAnchor(new Tile2i(tile.X,     tile.Y - 4), maxOreDepths)) return true;
            if (IsFullTwoByTwoAtAnchor(new Tile2i(tile.X - 4, tile.Y - 4), maxOreDepths)) return true;
            return false;
        }


        private int CountMissingInAnchor(Tile2i anchor, Dict<Tile2i, int> maxOreDepths)
        {
            GetTwoByTwoBlock(anchor, out Tile2i t00, out Tile2i t10, out Tile2i t01, out Tile2i t11);
            int missing = 0;
            if (!maxOreDepths.ContainsKey(t00)) missing++;
            if (!maxOreDepths.ContainsKey(t10)) missing++;
            if (!maxOreDepths.ContainsKey(t01)) missing++;
            if (!maxOreDepths.ContainsKey(t11)) missing++;
            return missing;
        }

        private bool IsFullTwoByTwoAtAnchor(Tile2i anchor, Dict<Tile2i, int> maxOreDepths)
        {
            GetTwoByTwoBlock(anchor, out Tile2i t00, out Tile2i t10, out Tile2i t01, out Tile2i t11);
            return maxOreDepths.ContainsKey(t00) && maxOreDepths.ContainsKey(t10)
                && maxOreDepths.ContainsKey(t01) && maxOreDepths.ContainsKey(t11);
        }

        private void AddMissingTilesForAnchor(
            Tile2i anchor,
            Dict<Tile2i, int> maxOreDepths,
            Dict<Tile2i, int> toAdd)
        {
            GetTwoByTwoBlock(anchor, out Tile2i t00, out Tile2i t10, out Tile2i t01, out Tile2i t11);
            TryAdd(t00);
            TryAdd(t10);
            TryAdd(t01);
            TryAdd(t11);

            void TryAdd(Tile2i tile)
            {
                if (maxOreDepths.ContainsKey(tile) || toAdd.ContainsKey(tile))
                    return;

                // For clearance-added tiles: if any cardinal edge has no designated neighbour
                // (i.e. the tile is at the lateral edge of the widened corridor), use the
                // shallowest (highest-value) neighbour depth instead of copying the nearest
                // ore depth.  BuildAndSmoothCornerHeights will then slope-clamp the tile
                // just deep enough to stay within maxAllowedDiff of the ore — effectively
                // tilting the clearance edge upward and minimising unnecessary excavation.
                bool hasFreeEdge = false;
                int shallowest = int.MinValue;
                foreach (var dir in s_cardinalDirections)
                {
                Checkpoint();
                    var nb = Offset(tile, dir);
                    int d;
                    if (maxOreDepths.TryGetValue(nb, out d) || toAdd.TryGetValue(nb, out d))
                    {
                        if (d > shallowest) shallowest = d;
                    }
                    else
                    {
                        hasFreeEdge = true;
                    }
                }

                toAdd[tile] = (hasFreeEdge && shallowest != int.MinValue)
                    ? shallowest
                    : NearestDepth(tile, maxOreDepths);
            }
        }

        private void GetTwoByTwoBlock(
            Tile2i anchor,
            out Tile2i t00,
            out Tile2i t10,
            out Tile2i t01,
            out Tile2i t11)
        {
            t00 = anchor;
            t10 = new Tile2i(anchor.X + 4, anchor.Y);
            t01 = new Tile2i(anchor.X, anchor.Y + 4);
            t11 = new Tile2i(anchor.X + 4, anchor.Y + 4);
        }

        private Tile2i SelectBestCandidateByTargetProduct(
            Tile2i first,
            Tile2i second,
            HashSet<string> targetProductIds,
            Dictionary<Tile2i, List<MiningOreInterval>> resourceDetailsByTile,
            Dict<Tile2i, int> maxOreDepths)
        {
            float firstAmount = GetTargetProductAmount(first, targetProductIds, resourceDetailsByTile);
            float secondAmount = GetTargetProductAmount(second, targetProductIds, resourceDetailsByTile);

            if (firstAmount > secondAmount)
                return first;
            if (secondAmount > firstAmount)
                return second;

            // Tie-break with neighbor density for deterministic, coherent shapes.
            return CountExistingNeighbors(first, maxOreDepths) >= CountExistingNeighbors(second, maxOreDepths)
                ? first
                : second;
        }

        private float GetTargetProductAmount(
            Tile2i tile,
            HashSet<string> targetProductIds,
            Dictionary<Tile2i, List<MiningOreInterval>> resourceDetailsByTile)
        {
            if (!resourceDetailsByTile.TryGetValue(tile, out var resources))
                return 0f;

            return GetTargetProductAmount(resources, targetProductIds);
        }

        private float GetTargetProductAmount(
            List<MiningOreInterval> resources,
            HashSet<string> targetProductIds)
        {
            if (resources == null || resources.Count == 0)
                return 0f;

            float total = 0f;
            for (int i = 0; i < resources.Count; i++)
            {
                Checkpoint();
                MiningOreInterval resource = resources[i];
                if (targetProductIds.Contains(resource.ProductId))
                    total += resource.Height;
            }

            return total;
        }

        private int CountExistingNeighbors(Tile2i tile, Dict<Tile2i, int> tiles)
        {
            int count = 0;
            if (tiles.ContainsKey(new Tile2i(tile.X, tile.Y + 4))) count++;
            if (tiles.ContainsKey(new Tile2i(tile.X, tile.Y - 4))) count++;
            if (tiles.ContainsKey(new Tile2i(tile.X + 4, tile.Y))) count++;
            if (tiles.ContainsKey(new Tile2i(tile.X - 4, tile.Y))) count++;
            return count;
        }

        private int FillInteriorHoles(Dict<Tile2i, int> maxOreDepths)
        {
            var visited = new HashSet<Tile2i>();
            var holesToAdd = new HashSet<Tile2i>();

            foreach (var tile in maxOreDepths.Keys)
            {
                Checkpoint();
                if (visited.Contains(tile))
                    continue;

                var component = new List<Tile2i>();
                FloodFill(tile, maxOreDepths, visited, component);

                int minX = int.MaxValue;
                int maxX = int.MinValue;
                int minY = int.MaxValue;
                int maxY = int.MinValue;

                var componentSet = new HashSet<Tile2i>();
                foreach (var compTile in component)
                {
                Checkpoint();
                    componentSet.Add(compTile);
                    if (compTile.X < minX) minX = compTile.X;
                    if (compTile.X > maxX) maxX = compTile.X;
                    if (compTile.Y < minY) minY = compTile.Y;
                    if (compTile.Y > maxY) maxY = compTile.Y;
                }

                var exteriorEmpty = new HashSet<Tile2i>();
                var queue = new Queue<Tile2i>();

                for (int y = minY; y <= maxY; y += 4)
                {
                Checkpoint();
                    for (int x = minX; x <= maxX; x += 4)
                    {
                Checkpoint();
                        var coord = new Tile2i(x, y);
                        if (componentSet.Contains(coord))
                            continue;

                        bool isBoundary = x == minX || x == maxX || y == minY || y == maxY;
                        if (isBoundary && exteriorEmpty.Add(coord))
                            queue.Enqueue(coord);
                    }
                }

                while (queue.Count > 0)
                {
                Checkpoint();
                    Tile2i empty = queue.Dequeue();
                    foreach (var direction in s_cardinalDirections)
                    {
                Checkpoint();
                        Tile2i neighbor = Offset(empty, direction);
                        if (neighbor.X < minX || neighbor.X > maxX || neighbor.Y < minY || neighbor.Y > maxY)
                            continue;
                        if (componentSet.Contains(neighbor))
                            continue;
                        if (exteriorEmpty.Add(neighbor))
                            queue.Enqueue(neighbor);
                    }
                }

                for (int y = minY; y <= maxY; y += 4)
                {
                Checkpoint();
                    for (int x = minX; x <= maxX; x += 4)
                    {
                Checkpoint();
                        var coord = new Tile2i(x, y);
                        if (componentSet.Contains(coord))
                            continue;
                        if (exteriorEmpty.Contains(coord))
                            continue;
                        holesToAdd.Add(coord);
                    }
                }
            }

            int added = 0;
            foreach (var holeTile in holesToAdd)
            {
                Checkpoint();
                if (maxOreDepths.ContainsKey(holeTile))
                    continue;

                maxOreDepths[holeTile] = NearestDepth(holeTile, maxOreDepths);
                added++;
            }

            return added;
        }

        /// <summary>
        /// Computes an L-shaped rectilinear path from A to B:
        /// first moves horizontally (X-axis) to align, then vertically (Y-axis) to reach B.
        /// Returns all designation-grid tiles along the path (world coordinates, 4-unit steps).
        /// </summary>
        private List<Tile2i> ComputeRectilinearPath(Tile2i from, Tile2i to)
        {
            var path = new List<Tile2i>();

            int x = from.X, y = from.Y;
            int tx = to.X, ty = to.Y;

            // Phase 1: move X towards target X (in 4-unit steps)
            int xStep = x < tx ? 4 : (x > tx ? -4 : 0);
            while (x != tx)
            {
                Checkpoint();
                path.Add(new Tile2i(x, y));
                x += xStep;
            }

            // Phase 2: move Y towards target Y (in 4-unit steps)
            int yStep = y < ty ? 4 : (y > ty ? -4 : 0);
            while (y != ty)
            {
                Checkpoint();
                path.Add(new Tile2i(x, y));
                y += yStep;
            }

            path.Add(to);

            return path;
        }

        private int NearestDepth(Tile2i query, Dict<Tile2i, int> existing)
        {
            int best = 0;
            long bestDist = long.MaxValue;
            foreach (var kvp in existing)
            {
                Checkpoint();
                long dx = (long)(kvp.Key.X - query.X);
                long dy = (long)(kvp.Key.Y - query.Y);
                long d = dx * dx + dy * dy;
                if (d < bestDist) { bestDist = d; best = kvp.Value; }
            }
            return best;
        }

        private void FloodFill(Tile2i start, Dict<Tile2i, int> tiles, HashSet<Tile2i> visited, List<Tile2i> component)
        {
            var queue = new Queue<Tile2i>();
            queue.Enqueue(start);
            visited.Add(start);

            while (queue.Count > 0)
            {
                Checkpoint();
                var current = queue.Dequeue();
                component.Add(current);

                // Check all 4 cardinal directions (4-tile grid offsets)
                foreach (var direction in s_cardinalDirections)
                {
                Checkpoint();
                    var neighbor = Offset(current, direction);
                    if (tiles.ContainsKey(neighbor) && !visited.Contains(neighbor))
                    {
                        visited.Add(neighbor);
                        queue.Enqueue(neighbor);
                    }
                }
            }
        }

        private void FloodFillOrigins(Tile2i start, HashSet<Tile2i> origins, HashSet<Tile2i> visited, List<Tile2i> component)
        {
            var queue = new Queue<Tile2i>();
            queue.Enqueue(start);
            visited.Add(start);

            while (queue.Count > 0)
            {
                Checkpoint();
                var current = queue.Dequeue();
                component.Add(current);

                foreach (var direction in s_cardinalDirections)
                {
                Checkpoint();
                    var neighbor = Offset(current, direction);
                    if (origins.Contains(neighbor) && !visited.Contains(neighbor))
                    {
                        visited.Add(neighbor);
                        queue.Enqueue(neighbor);
                    }
                }
            }
        }

        private bool IsIsolatedComponentBelowThreshold(
            List<Tile2i> component,
            HashSet<string> targetProductIds,
            Dictionary<Tile2i, List<MiningOreInterval>> resourceDetailsByTile,
            int purityLevel)
        {
            // Check if ALL tiles in this component have ore height < 1.0
            foreach (var tile in component)
            {
                Checkpoint();
                if (!resourceDetailsByTile.TryGetValue(tile, out var resources))
                    continue;

                float tileOreHeight = GetTargetProductAmount(resources, targetProductIds);

                float minOreHeight = m_policy.MinOreHeight;
                if (minOreHeight <= 0f || tileOreHeight >= minOreHeight)
                {
                    // At least one tile has sufficient ore height, keep this component
                    return false;
                }
            }

            // All tiles have insufficient ore height, remove this component
            return true;
        }

        private void FlattenDesignationBottom(Dict<Tile2i, int> depths, int purityLevel, int strength)
        {
            if (strength <= 0 || depths.Count == 0) return;

            var tiles = depths.Keys.ToArray();
            if (strength >= 10)
            {
                var visited = new HashSet<Tile2i>();
                var component = new List<Tile2i>();
                foreach (var tile in tiles)
                {
                    Checkpoint();
                    if (visited.Contains(tile)) continue;
                    component.Clear();
                    FloodFill(tile, depths, visited, component);
                    int floor = component.Min(t => depths[t]);
                    foreach (var t in component)
                    {
                        Checkpoint();
                        depths[t] = floor;
                    }
                }
                return;
            }

            // Index once. A missing neighbor points back to the center so a
            // boundary never borrows a height across an opening in the deposit.
            var index = new Dictionary<Tile2i, int>(tiles.Length);
            var current = new double[tiles.Length];
            var next = new double[tiles.Length];
            for (int i = 0; i < tiles.Length; i++)
            {
                Checkpoint();
                index.Add(tiles[i], i);
                current[i] = depths[tiles[i]];
            }

            var neighbors = new (int left, int right, int up, int down)[tiles.Length];
            for (int i = 0; i < tiles.Length; i++)
            {
                Checkpoint();
                var tile = tiles[i];
                if (!index.TryGetValue(tile.AddX(-4), out int left)) left = i;
                if (!index.TryGetValue(tile.AddX(4), out int right)) right = i;
                if (!index.TryGetValue(tile.AddY(-4), out int up)) up = i;
                if (!index.TryGetValue(tile.AddY(4), out int down)) down = i;
                neighbors[i] = (left, right, up, down);
            }

            // Half the weight stays at the center. Read one complete pass at
            // a time so results are independent of scan order. Round only once.
            for (int pass = 0; pass < strength; pass++)
            {
                for (int i = 0; i < tiles.Length; i++)
                {
                    Checkpoint();
                    var n = neighbors[i];
                    next[i] = current[i] + (AxisChange(i, n.left, n.right)
                        + AxisChange(i, n.up, n.down)) / 8;
                }
                (current, next) = (next, current);
            }

            for (int i = 0; i < tiles.Length; i++)
            {
                Checkpoint();
                int original = depths[tiles[i]];
                int change = (int)Math.Round(current[i] - original, MidpointRounding.AwayFromZero);
                // With Ore quality Off the plan must still reach every selected ore bottom.
                if (change < 0 || (change > 0 && purityLevel > 0))
                    depths[tiles[i]] = original + change;
            }

            double AxisChange(int center, int a, int b)
            {
                double delta = current[a] + current[b] - 2 * current[center];
                if (a != center && b != center) return delta;
                // With only one neighbor, preserve a legal ramp but smooth the
                // excess of a steep ledge. Otherwise a single low corner can
                // dictate the whole floor during the later slope clamp.
                int limit = m_policy.MaxHeightDiff;
                return delta - Math.Max(-limit, Math.Min(limit, delta));
            }
        }

        private MiningPlan BuildFloor(Dict<Tile2i, int> depths)
        {
            var corners = BuildAndSmoothCornerHeights(depths, m_policy.MaxHeightDiff,
                m_policy.PurityLevel <= 0);
            var plan = new MiningPlan(depths, corners, "Planned");
            if (!m_request.IsRockScan) return plan;

            // Bedrock also yields Rock. Excluding bedrock layers in the
            // scan cannot prevent a rounded or smoothed floor from cutting it.
            // Check every point used by the game, including shared boundaries.
            var limits = new Dictionary<Tile2i, int>();
            foreach (var o in depths.Keys)
            {
                Checkpoint();
                for (int y = 0; y <= 4; y++)
                for (int x = 0; x <= 4; x++)
                {
                    var tile = o + new RelTile2i(x, y);
                    if (!m_request.IsValid(tile)) continue;
                    if (!m_request.Column(tile).TryGetBedrockTop(out float top)
                        || MiningSafety.Height(plan, o, x, y) >= top) continue;
                    int floor = (int)Math.Ceiling(top);
                    // Only corners with a positive interpolation weight matter.
                    if (x < 4 && y < 4) Limit(o, floor);
                    if (x > 0 && y < 4) Limit(o.AddX(4), floor);
                    if (x < 4 && y > 0) Limit(o.AddY(4), floor);
                    if (x > 0 && y > 0) Limit(o.AddXy(4), floor);
                }
            }

            // Propagate uphill corrections by raising deeper neighbors. Running
            // ordinary smoothing again would lower the protected points.
            bool flat = m_policy.FlattenBottom && m_policy.FlatteningStrength >= 10;
            foreach (var pair in limits) corners[pair.Key] = pair.Value;
            var raised = new Queue<Tile2i>(flat ? corners.Keys : limits.Keys);
            while (raised.Count != 0)
            {
                Checkpoint();
                var p = raised.Dequeue();
                foreach (var direction in s_cardinalDirections)
                {
                    var q = Offset(p, direction);
                    if (!corners.TryGetValue(q, out int h)) continue;
                    // At strength 10 keep a level floor up to the highest
                    // bedrock point. Do not spread that level across a gap.
                    int step = m_policy.MaxHeightDiff;
                    if (flat)
                    {
                        var start = new Tile2i(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y));
                        var other = p.X == q.X ? start.AddX(-4) : start.AddY(-4);
                        if (depths.ContainsKey(start) || depths.ContainsKey(other)) step = 0;
                    }
                    int minimum = corners[p] - step;
                    if (h >= minimum) continue;
                    corners[q] = minimum;
                    raised.Enqueue(q);
                }
            }
            return plan;

            void Limit(Tile2i p, int floor)
            {
                if (corners[p] < floor && (!limits.TryGetValue(p, out int current) || current < floor))
                    limits[p] = floor;
            }
        }

        private Dict<Tile2i, int> BuildAndSmoothCornerHeights(Dict<Tile2i, int> tileDepths, int maxAllowedDiff = 1, bool preserveDeepestTileBottom = false)
        {
            var corners = new Dict<Tile2i, int>();

            // Build initial corner heights by averaging tile depths at shared corners
            foreach (var kvp in tileDepths)
            {
                Checkpoint();
                var tile = kvp.Key;
                var depth = kvp.Value;

                UpdateCornerHeight(corners, tile,          depth, preserveDeepestTileBottom);
                UpdateCornerHeight(corners, tile.AddX(4),  depth, preserveDeepestTileBottom);
                UpdateCornerHeight(corners, tile.AddXy(4), depth, preserveDeepestTileBottom);
                UpdateCornerHeight(corners, tile.AddY(4),  depth, preserveDeepestTileBottom);
            }

            // Slope clamping: iterate over every adjacent corner pair (4 tiles apart in X or Y)
            // and raise the lower (deeper) corner whenever they violate the max slope constraint.
            // This propagates the constraint across the whole grid until no pair is violated.
            var adjacentOffsets = new Tile2i[]
            {
                new Tile2i(4, 0),
                new Tile2i(-4, 0),
                new Tile2i(0, 4),
                new Tile2i(0, -4),
            };

            bool changed = true;
            int iteration = 0;
            int maxIterations = 1000;

            while (changed && iteration < maxIterations)
            {
                Checkpoint();
                changed = false;
                iteration++;

                foreach (var corner in corners.Keys.ToList())
                {
                Checkpoint();
                    int h = corners[corner];
                    foreach (var offset in adjacentOffsets)
                    {
                Checkpoint();
                        var neighbor = Offset(corner, offset);
                        if (!corners.TryGetValue(neighbor, out int nh)) continue;

                        if (h - nh > maxAllowedDiff)
                        {
                            // This corner is too much shallower than neighbor; lower this corner (dig deeper)
                            corners[corner] = nh + maxAllowedDiff;
                            h = corners[corner];
                            changed = true;
                        }
                        else if (nh - h > maxAllowedDiff)
                        {
                            // Neighbor is too much shallower than this corner; lower neighbor (dig deeper)
                            corners[neighbor] = h + maxAllowedDiff;
                            changed = true;
                        }
                    }
                }
            }

            if (iteration >= maxIterations)
                LogDebug(string.Format("Corner smoothing did not converge after {0} iterations", maxIterations));
            else
                LogDebug(string.Format("Corner smoothing converged after {0} iterations", iteration));

            return corners;
        }

        private void UpdateCornerHeight(Dict<Tile2i, int> corners, Tile2i corner, int newHeight, bool preserveDeepestTileBottom)
        {
            if (corners.TryGetValue(corner, out int existingHeight))
            {
                corners[corner] = preserveDeepestTileBottom
                    ? Math.Min(existingHeight, newHeight)
                    : (existingHeight + newHeight) / 2;
            }
            else
            {
                corners[corner] = newHeight;
            }
        }

        private Tile2i Offset(Tile2i origin, Tile2i delta)
        {
            return new Tile2i(origin.X + delta.X, origin.Y + delta.Y);
        }
    }
}
