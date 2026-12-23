// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Collections.ReadonlyCollections;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    internal static bool ValidateDisturbanceCorners(out string failure)
    {
        if (!ValidateDisturbanceMarkings(out failure) || !ValidateOpposingWork(out failure)
            || !ValidateRefreshBuffers(out failure) || !ValidateOreCorners(out failure))
            return false;
        var empty = new Dictionary<Tile2i, float>();
        var origin = new Tile2i(128, 128);
        foreach (int sx in new[] { -1, 1 })
        foreach (int sy in new[] { -1, 1 })
        {
            Tile2i At(int dx, int dy) => new Tile2i(
                origin.X + sx * dx - (sx > 0 ? 1 : 0), origin.Y + sy * dy - (sy > 0 ? 1 : 0));
            int samples = 0;
            float Ground(Tile2i tile)
            {
                samples++;
                return tile == At(2, 2) ? 10f : 0f;
            }
            var fill = DisturbanceFillCorner(origin, sx, sy, new Tile2i(255, 255), 8f, 1f, Ground, empty)
                .ToDictionary(item => item.Tile, item => item.Height);
            if (samples > 80 || fill.ContainsKey(At(3, 3)) || fill.ContainsKey(At(2, 2))
                || !fill.TryGetValue(At(3, 2), out float surface)
                || Math.Abs(surface - (8f - 3f - 2f * 0.41421356f)) > 0.0001f)
            {
                failure = "Fill must stop at a ridge, retain its origin slope and avoid scanning the whole quadrant.";
                return false;
            }
            var cuts = new Dictionary<Tile2i, float> { [At(1, 1)] = 1f, [At(3, 2)] = surface };
            if (!OpposingWorkTiles(cuts, fill).SetEquals(new[] { At(1, 1) }))
            {
                failure = "Only incompatible cut and fill surfaces should warn.";
                return false;
            }

            // A steep fill dominates at the first step, but a shallower
            // one reaches farther if it runs first. Preserve manager order.
            var earlier = new Dictionary<Tile2i, float>();
            void Deposit(float height, float slope)
            {
                foreach (var sample in DisturbanceFillCorner(origin, sx, sy, new Tile2i(255, 255),
                    height, slope, _ => 0f, earlier))
                    earlier[sample.Tile] = sample.Height;
            }
            Deposit(10, 2);
            Deposit(8, 1);
            bool blocked = !earlier.ContainsKey(At(4, 4));
            earlier.Clear();
            Deposit(8, 1);
            Deposit(10, 2);
            if (!blocked || !earlier.ContainsKey(At(4, 4)))
            {
                failure = "An earlier fill must stop a later ray at first contact without erasing prior coverage.";
                return false;
            }
            var contact = new Dictionary<Tile2i, float> { [At(1, 1)] = 12f };
            samples = 0;
            if (DisturbanceFillCorner(origin, sx, sy, new Tile2i(255, 255), 8f, 1f, Ground, contact).Any()
                || samples != 0)
            {
                failure = "A blocking fill at first contact should skip terrain reads for the entire corner.";
                return false;
            }
        }

        // A bank beyond the old 18-tile margin is reachable. A remote
        // mountain cannot affect the same cut, even with a larger map.
        var cut = new MiningCutProjection((_, __) => null, 0.5f);
        // Two separate banks form an L. Preserve the paths to both banks
        // without visiting the empty far corner of their bounding square.
        foreach (int sx in new[] { -1, 1 })
        foreach (int sy in new[] { -1, 1 })
        {
            var heights = new HeightTilesF[256 * 256];
            void Bank(int dx, int dy)
            {
                int x = origin.X + sx * dx - (sx > 0 ? 1 : 0);
                int y = origin.Y + sy * dy - (sy > 0 ? 1 : 0);
                heights[y * 256 + x] = new HeightTilesF(40);
            }
            Bank(70, 5);
            Bank(5, 70);
            var bounds = new DisturbanceCutBounds(new RelTile2i(256, 256));
            foreach (int _ in bounds.Capture(new ReadOnlyArray<HeightTilesF>(heights))) { }
            var widths = new int[257];
            int reach = bounds.Reach(origin, sx, sy, 0, cut, widths);
            if (reach < 70 || widths[5] < 70 || widths[70] < 5 || widths[70] > 32
                || Enumerable.Range(2, reach - 1).Any(i => widths[i] > widths[i - 1]))
            {
                failure = $"Marker row bounds lost a predecessor or scanned the empty corner ({sx},{sy}).";
                return false;
            }
        }
        foreach (int width in new[] { 70, 4097 })
        {
            var heights = new HeightTilesF[width * 35];
            heights[32 * width + 60] = new HeightTilesF(18);
            if (width > 70)
                heights[34 * width + width - 1] = new HeightTilesF(310);
            var bounds = new DisturbanceCutBounds(new RelTile2i(width, 35));
            foreach (int _ in bounds.Capture(new ReadOnlyArray<HeightTilesF>(heights))) { }
            var widths = new int[width + 1];
            int reach = bounds.Reach(new Tile2i(32, 32), 1, 1, 0f, cut, widths);
            if (reach < 29 || reach > 37 || widths[1] < 29 || widths[33] != 0)
            {
                failure = $"A distant edit changed the reachable local cut area (width={width}, reach={reach}).";
                return false;
            }
        }
        failure = string.Empty;
        return true;
    }

    private static bool ValidateOreCorners(out string failure)
    {
        var layers = new ArraySegment<AccessTerrainLayer>(new[] {
            new AccessTerrainLayer(24, 6, 0.5f, "dirt"),
            new AccessTerrainLayer(6, -8, 1.5f, "rock")
        });
        var cut = new MiningCutProjection(0.5f, (_, _) => layers);
        var max = new Tile2i(22, 14);
        foreach (bool wall in new[] { false, true })
        foreach (var corner in new[] { new Tile2i(9, 8), Tile2i.Zero, max })
        foreach (int sx in new[] { -1, 1 })
        foreach (int sy in new[] { -1, 1 })
        {
            // Compare the sparse traversal to the full marker grid, including
            // islands of high ground behind breaks on axes and diagonals.
            float Ground(Tile2i tile) => (tile.X * 5 + tile.Y * 7) % 13 == 3 ? 0f : 20f;
            bool Retained(Tile2i tile) => wall && tile.X == 12 && tile.Y != 7;
            var actual = cut.ConnectedCorner(corner, sx, sy, max, 0f, Ground, Retained)
                .ToDictionary(item => item.Tile, item => item.Height);
            var previous = new float[max.X + 2];
            var current = new float[previous.Length];
            int y = corner.Y - (sy < 0 ? 1 : 0);
            for (int dy = 1; y >= 0 && y <= max.Y; dy++, y += sy)
            {
                int x = corner.X - (sx < 0 ? 1 : 0);
                for (int dx = 1; x >= 0 && x <= max.X; dx++, x += sx)
                {
                    var tile = new Tile2i(x, y);
                    float height = cut.AdvanceCorner(tile, dx, dy, 0f, previous, current);
                    current[dx] = !Retained(tile) && Ground(tile) > height ? height : float.PositiveInfinity;
                    if (float.IsPositiveInfinity(current[dx])) continue;
                    if (!actual.TryGetValue(tile, out float value) || value != height)
                    {
                        failure = $"Ore forecast disagrees with the marker grid at {tile}.";
                        return false;
                    }
                    actual.Remove(tile);
                }
                (previous, current) = (current, previous);
            }
            if (actual.Count != 0)
            {
                failure = "Ore corner crossed a gap or the map boundary.";
                return false;
            }
        }
        int reads = 0;
        if (cut.ConnectedCorner(Tile2i.Zero, 1, 1, new Tile2i(8191, 8191), 0f,
                _ => { reads++; return 0f; }).Any() || reads != 1)
        {
            failure = "An empty ore corner must stop at the first tile, regardless of map size.";
            return false;
        }
        failure = string.Empty;
        return true;
    }

    private static bool ValidateRefreshBuffers(out string failure)
    {
        var layers = new[]
        {
            new AccessTerrainLayer(30, 0, 3f, "previous"),
            new AccessTerrainLayer(14, 11, 0.5f, "dirt"),
            new AccessTerrainLayer(11, 9, 1.5f, "rock"),
            new AccessTerrainLayer(9, 0, 0f, "bedrock"),
            new AccessTerrainLayer(20, 0, 2f, "next")
        };
        var bank = new ArraySegment<AccessTerrainLayer>(layers, 1, 3);
        var reference = new AccessTerrainColumn(new[] { layers[1], layers[2], layers[3] });
        var empty = new AccessTerrainColumn(Array.Empty<AccessTerrainLayer>());
        foreach (float height in new[] { 8.75f, 9f, 10.25f, 11f, 14f, 15f })
        foreach (float run in new[] { 1f, 1.41421356f, 5f })
        {
            if (AccessTerrainColumn.AdvanceCutMarker(bank, height, run, 0.5f)
                    != reference.AdvanceCutMarker(height, run, 0.5f)
                || AccessTerrainColumn.AdvanceCutMarker(default, height, run, 0.5f) != empty.AdvanceCutMarker(height, run, 0.5f))
            {
                failure = "A live marker read outside its terrain column.";
                return false;
            }
        }

        var buffers = new FencePerimeter.Workspace();
        var old = new HashSet<Tile2i> { new(32, 32) };
        var origins = Enumerable.Range(0, 128).Select(x => new Tile2i(x * 4, 16));
        // Cancel inside the flood fill, leaving a partially consumed stack.
        var interrupted = new FencePerimeter().Trace(old, null, null, origins, buffers);
        foreach (var _ in interrupted)
            if (buffers.Stack.Count != 0) break;
        var cuts = new HashSet<Tile2i> { new(64, 64), new(65, 64) };
        var fills = new HashSet<Tile2i> { new(65, 64), new(66, 64) };
        var fresh = new FencePerimeter();
        var reused = new FencePerimeter();
        foreach (var _ in fresh.Trace(cuts, fills, null, Array.Empty<Tile2i>())) { }
        foreach (var _ in reused.Trace(cuts, fills, null, Array.Empty<Tile2i>(), buffers)) { }
        if (reused.Loops.Count != 1 || !reused.Anchors.SequenceEqual(fresh.Anchors)
            || !reused.Loops[0].SpanPatterns.SequenceEqual(fresh.Loops[0].SpanPatterns))
        {
            failure = "A cancelled perimeter leaked tiles into the next refresh.";
            return false;
        }
        failure = string.Empty;
        return true;
    }

    private static bool ValidateOpposingWork(out string failure)
    {
        var tile = new Tile2i(16, 16);
        var neighbor = new Tile2i(17, 16);
        foreach (bool fillFirst in new[] { false, true })
        {
            var result = new ProjectedDesignationDisturbance();
            var first = fillFirst ? AccessSideRayOperation.Fill : AccessSideRayOperation.Cut;
            var second = fillFirst ? AccessSideRayOperation.Cut : AccessSideRayOperation.Fill;
            result.AddHeight(first, tile, fillFirst ? 11 : 13);
            result.AddHeight(first, tile, 12);
            result.AddHeight(second, neighbor, 12);
            result.Add(second, tile, neighbor, isSafetyOnly: true);
            bool Warns() => OpposingWorkTiles(result.CutSupportCeilings, result.FillSurfaceFloors).Contains(tile);
            if (Warns())
            {
                failure = "Same-operation work, contact or a safety tail produced a warning.";
                return false;
            }
            result.AddHeight(second, tile, fillFirst ? 13 : 11);
            bool compatible = !Warns();
            result.AddHeight(second, tile, 12);
            bool touching = !Warns();
            result.AddHeight(second, tile, fillFirst ? 11 : 13);
            if (!compatible || !touching || !Warns())
            {
                failure = $"Opposing work must compare the highest fill with the lowest cut (first={first}).";
                return false;
            }
        }
        failure = string.Empty;
        return true;
    }

#if DEBUG
    private sealed partial class MiningHazardOverlayRuntime
    {
        internal static bool CheckTowerVisuals()
        {
            var a = new Tile2i(12, 12);
            var b = new Tile2i(20, 12);
            var shared = new Tile2i(17, 12);
            var hidden = new Tile2i(11, 12);
            var history = new ProjectionHistory(new(), null, 0, null);
            foreach (var origin in new[] { a, b })
            {
                var trace = new OriginTrace(origin, 1, 1, null);
                trace.Cut.Work.Add((shared, 1));
                trace.Fill.Work.Add((shared, 2));
                history.Traces.Add(origin, trace);
            }
            history.Traces[a].Cut.Work.Add((hidden, 1));
            history.Traces[a].Fill.Work.Add((hidden, 2));
            var tiles = new HashSet<Tile2i> { shared, hidden };
            var coverage = new DisturbanceCoverage(0, tiles, tiles, new(), history, null, history.Traces.Keys, new());
            var choices = new Dictionary<Tile2i, TowerVisual>
            {
                [a] = TowerVisual.Spread,
                [b] = TowerVisual.Collapse | TowerVisual.Fence
            };
            var visible = new VisibleHazards();
            foreach (var _ in visible.Collect(choices, coverage)) { }
            return visible.Cuts.SetEquals(new[] { shared }) && visible.Fills.SetEquals(tiles)
                && visible.FenceCuts.SetEquals(visible.Cuts) && visible.FenceFills.SetEquals(visible.Cuts);
        }
    }

    internal static string CheckDisturbanceBoundaries()
    {
        if (!MiningHazardOverlayRuntime.CheckTowerVisuals())
            return "[ATD] Overlapping tower visual filters failed.";
        if (s_desigManager == null || s_miningProto == null || s_dumpingProto == null || s_levelingProto == null)
            return "[ATD] Load a world before running the disturbance fixture.";
        var terrain = s_desigManager.TerrainManager;
        // The overlay bounds cut corners by live 32-tile block peaks. Keep all
        // origins inside one block with a peak at least as high as our fixture.
        for (int y = 12; y + 20 < terrain.TerrainSize.Y; y += 32)
        for (int x = 12; x + 20 < terrain.TerrainSize.X; x += 32)
        {
            if (terrain.GetHeight(new Tile2i(x, y)).Value.ToFloat() < 14f)
                continue;
            return CompareAt(new Tile2i(x, y));
        }
        return "[ATD] No suitable block for the height-14 disturbance fixture.";

        string CompareAt(Tile2i origin)
        {
            Tile2i At(int dx, int dy) => origin + new RelTile2i(dx, dy);
            var heights = new Dictionary<Tile2i, float>();
            var columns = new Dictionary<Tile2i, AccessTerrainColumn>();
            var column = new AccessTerrainColumn(new[] { new AccessTerrainLayer(14, 0, 1, "fixture") });
            for (int y = -10; y <= 18; y++)
            for (int x = -10; x <= 18; x++)
            {
                heights.Add(At(x, y), 14);
                columns.Add(At(x, y), column);
            }
            TerrainDesignation Flat(Tile2i p, bool fill) => new TerrainDesignation(
                fill ? s_dumpingProto : s_miningProto, BuildFlatLevelDesignationData(p, fill ? 18 : 10));
            var mixed = new TerrainDesignation(s_levelingProto, new DesignationData(origin,
                new HeightTilesI(10), new HeightTilesI(18), new HeightTilesI(18), new HeightTilesI(10)));
            int cases = 0;
            foreach (bool vertical in new[] { false, true })
            foreach (bool reverse in new[] { false, true })
            foreach (string scenario in new[] { "cut", "fill", "opposite", "level", "gap" })
            {
                int distance = scenario == "gap" ? 8 : 4;
                var other = vertical ? At(0, distance) : At(distance, 0);
                var a = scenario == "level" ? mixed : Flat(origin, scenario == "fill");
                var b = Flat(other, scenario != "cut");
                var inputs = (reverse ? new[] { b, a } : new[] { a, b }).ToDictionary(d => d.OriginTileCoord);
                string label = $"{scenario} vertical={vertical} reverse={reverse}";
                var min = At(-10, -10);
                var max = At(18, 18);
                var access = BuildProjectedDesignationDisturbedTiles(inputs, terrain, heights, columns,
                    min, max, min, max, 1, 1, 0, out string error);
                var output = new ProjectedDesignationBuildResult();
                var routine = BuildProjectedDesignationDisturbedTilesSliced(inputs, terrain, heights, columns,
                    min, max, min, max, 1, 1, 0, output, null, worldHazards: true);
                while (routine.MoveNext()) { }
                var overlay = output.Disturbance;
                if (!string.IsNullOrEmpty(error) || !string.IsNullOrEmpty(output.FailureReason) || overlay == null)
                    return $"[ATD] Failed {label} {error} {output.FailureReason}";
                var cuts = overlay.CutSupportCeilings;
                var fills = overlay.FillSurfaceFloors;
                if (overlay.CutTiles.Count + overlay.FillTiles.Count + overlay.CutSafetyTiles.Count
                    + overlay.FillSafetyTiles.Count + overlay.CutSourcesByTile.Count + overlay.FillSourcesByTile.Count
                    + overlay.CutSafetySourcesByTile.Count + overlay.FillSafetySourcesByTile.Count != 0)
                    return $"[ATD] Marker projection retained planner-only data for {label}.";
                static bool Match(Dictionary<Tile2i, float> left, Dictionary<Tile2i, float> right) =>
                    left.Count == right.Count && left.All(p => right.TryGetValue(p.Key, out float h)
                        && Math.Abs(p.Value - h) < 0.0001f);
                if (!Match(cuts, access.CutSupportCeilings) || !Match(fills, access.FillSurfaceFloors))
                    return $"[ATD] Access and overlay surfaces differ for {label}.";
                int warnings = OpposingWorkTiles(cuts, fills).Count;
                // Three exposed edges (4 lanes x 3 steps) and two outside
                // corners (8 tiles each) contribute 52 tiles per flat cell.
                bool expected = scenario switch
                {
                    "cut" => cuts.Count == 104 && fills.Count == 0,
                    "fill" => fills.Count == 104 && cuts.Count == 0,
                    "opposite" => cuts.Count == 52 && fills.Count == 52,
                    "level" => cuts.ContainsKey(At(0, -1)) && fills.ContainsKey(At(3, -1))
                        && !cuts.ContainsKey(At(2, -1)) && !fills.ContainsKey(At(2, -1)),
                    "gap" => cuts.Count == 80 && fills.Count == 80,
                    _ => false
                };
                // Four tiles of separation leave two overlapping lanes,
                // four tiles along the edge and two more beyond either end.
                if (!expected || warnings != (scenario == "gap" ? 16 : 0))
                    return $"[ATD] Unexpected {label} cuts={cuts.Count} fills={fills.Count} warnings={warnings}.";
                cases++;
            }
            // End the physical map two steps from each face, before the
            // third work step. All four lanes must reach the last tile.
            foreach (bool fill in new[] { false, true })
            {
                var inputs = new Dictionary<Tile2i, TerrainDesignation> { [origin] = Flat(origin, fill) };
                var min = At(-2, -2);
                var max = At(5, 5);
                BuildProjectedDesignationDisturbedTiles(inputs, terrain, heights, columns,
                    min, max, min, max, 1, 1, 0, out string error);
                if (!error.StartsWith("ProjectedRayUnresolvedAtMapEdge:", StringComparison.Ordinal))
                    return "[ATD] Access accepted a ray that ran off the map.";
                var output = new ProjectedDesignationBuildResult();
                var routine = BuildProjectedDesignationDisturbedTilesSliced(inputs, terrain, heights, columns,
                    min, max, min, max, 1, 1, 0, output, null, worldHazards: true);
                while (routine.MoveNext()) { }
                if (!string.IsNullOrEmpty(output.FailureReason) || output.Disturbance == null)
                    return $"[ATD] Overlay rejected the map boundary. {output.FailureReason}";
                var work = fill ? output.Disturbance.FillSurfaceFloors : output.Disturbance.CutSupportCeilings;
                for (int y = -2; y <= 5; y++)
                for (int x = -2; x <= 5; x++)
                    if (work.ContainsKey(At(x, y)) != (x < 0 || y < 0 || x >= 4 || y >= 4))
                        return $"[ATD] Unexpected boundary work at {At(x, y)} fill={fill}.";
                if (work.Count != 48)
                    return "[ATD] Work extended beyond the map.";
            }
            // A shallow first pile blocks a later one across a four-tile gap.
            // Shrink it, then restore it. The isolated third origin must stay cached.
            foreach (var offset in new[] { At(8, 0), At(8, 8) })
            {
                var isolated = At(-8, 12);
                var layout = new Dictionary<Tile2i, TerrainDesignation>
                {
                    [origin] = Flat(origin, true), [offset] = Flat(offset, true),
                    [isolated] = Flat(isolated, true)
                };
                var slopes = layout.Keys.ToDictionary(p => p, p => p.Equals(isolated) ? 2f : 1f);
                ProjectionHistory? history = null;
                foreach (float slope in new[] { 0.5f, 2f, 0.5f })
                {
                    slopes[origin] = slope;
                    var pass = new ProjectionPass(layout, history);
                    Dictionary<Tile2i, float> Run(ProjectionPass? cache)
                    {
                        var result = new ProjectedDesignationBuildResult();
                        var routine = BuildProjectedDesignationDisturbedTilesSliced(layout, terrain, heights, columns,
                            At(-10,-10), At(18,18), At(-10,-10), At(18,18), 1, 1, 0, result, null,
                            slopes, worldHazards: true, projectionPass: cache);
                        while (routine.MoveNext()) { }
                        if (!string.IsNullOrEmpty(result.FailureReason)) throw new InvalidOperationException(result.FailureReason);
                        return result.Disturbance!.FillSurfaceFloors;
                    }
                    var full = Run(null);
                    var local = Run(pass);
                    if (local.Count != full.Count || full.Any(p => !local.TryGetValue(p.Key, out float h) || h != p.Value)
                        || (history != null && (pass.Retraced != 2 ||
                            !ReferenceEquals(pass.Next.Traces[isolated], history.Traces[isolated]))))
                        return $"[ATD] Fill replay failed at {offset} slope={slope} traced={pass.Retraced}.";
                    history = pass.Next;
                }
            }
            var remote = Flat(At(-8, 12), false);
            var first = Flat(origin, true);
            var neighbor = Flat(At(4, 0), false);
            var later = Flat(At(8, 0), true);
            var diagonal = Flat(At(8, 8), true);
            ProjectionHistory? previous = null;
            int edits = 0;
            foreach (var cells in new[]
            {
                new[] { remote, later, diagonal }, new[] { first, remote, later, diagonal },
                new[] { first, neighbor, remote, later, diagonal }, new[] { later, diagonal, first, remote },
                new[] { mixed, later, diagonal, remote }, new[] { mixed, neighbor, remote },
                new[] { Flat(origin, false), neighbor, remote }, new[] { remote }, new[] { remote, first }
            })
            {
                var inputs = cells.ToDictionary(d => d.OriginTileCoord);
                var pass = new ProjectionPass(inputs, previous);
                ProjectedDesignationDisturbance Project(ProjectionPass? cache)
                {
                    var output = new ProjectedDesignationBuildResult();
                    var routine = BuildProjectedDesignationDisturbedTilesSliced(inputs, terrain, heights, columns,
                        At(-10,-10), At(18,18), At(-10,-10), At(18,18), 0.5f, 1, 0, output, null,
                        worldHazards: true, projectionPass: cache);
                    while (routine.MoveNext()) { }
                    if (!string.IsNullOrEmpty(output.FailureReason)) throw new InvalidOperationException(output.FailureReason);
                    return output.Disturbance!;
                }
                var full = Project(null);
                var local = Project(pass);
                static bool Equal(Dictionary<Tile2i, float> a, Dictionary<Tile2i, float> b)
                    => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out float value) && p.Value == value);
                if (!Equal(full.CutSupportCeilings, local.CutSupportCeilings)
                    || !Equal(full.FillSurfaceFloors, local.FillSurfaceFloors)
                    || (previous != null && !ReferenceEquals(previous.Traces[remote.OriginTileCoord], pass.Next.Traces[remote.OriginTileCoord])))
                    return $"[ATD] Designation replay failed at edit {edits}.";
                previous = pass.Next;
                edits++;
            }
            // Raise the ground under a previously successful fill lane.
            // Deliver the same dirty batch as the game without modifying the save.
            var bounds = new DisturbanceCutBounds(terrain.TerrainSize);
            var raised = At(-1, 0);
            ProjectionHistory? historyBeforeRaise = null;
            var unchangedLayout = new Dictionary<Tile2i, TerrainDesignation> { [origin] = first };
            foreach (bool changed in new[] { false, true })
            {
                if (changed)
                {
                    heights[raised] = 20;
                    bounds.Invalidate(new Mafi.Collections.ReadonlyCollections.ReadOnlyArraySlice<Tile2iAndIndex>(
                        new[] { new Tile2iAndIndex((ushort)raised.X, (ushort)raised.Y, raised.Y * terrain.TerrainSize.X + raised.X) }));
                }
                var pass = new ProjectionPass(unchangedLayout, historyBeforeRaise, bounds, refreshTerrain: changed);
                var output = new ProjectedDesignationBuildResult();
                var routine = BuildProjectedDesignationDisturbedTilesSliced(unchangedLayout, terrain, heights, columns,
                    At(-10,-10), At(18,18), At(-10,-10), At(18,18), 1, 1, 0, output, null,
                    worldHazards: true, projectionPass: pass);
                while (routine.MoveNext()) { }
                if (output.Disturbance == null || output.Disturbance.FillSurfaceFloors.ContainsKey(raised) == changed)
                    return "[ATD] Stale fill projection after a terrain change.";
                historyBeforeRaise = pass.Next;
            }
            var ramp = new TerrainDesignation(s_levelingProto, BuildFlatLevelDesignationData(origin, 8));
            var bank = new AccessTerrainColumn(new[] {
                new AccessTerrainLayer(14, 11, 0.5f, "dirt"), new AccessTerrainLayer(11, 0, 1.5f, "rock") });
            // Half the step is in rock and half in dirt.
            if (Math.Abs(bank.AdvanceCutMarker(10.25f, 1f, 0.5f) - 11.25f) > 0.0001f)
                return "[ATD] Cut step crossed the dirt interface using the rock slope.";
            foreach (var tile in columns.Keys.ToArray()) columns[tile] = bank;
            heights[raised] = 14;
            var layered = new ProjectedDesignationBuildResult();
            var rampLayout = new Dictionary<Tile2i, TerrainDesignation> { [origin] = ramp };
            var layeredJob = BuildProjectedDesignationDisturbedTilesSliced(rampLayout,
                terrain, heights, columns, At(-10,-10), At(18,18), At(-10,-10), At(18,18),
                1, 0.5f, 0, layered, null, worldHazards: true);
            while (layeredJob.MoveNext()) { }
            if (layered.Disturbance?.CutSupportCeilings.ContainsKey(At(-5, 1)) != true)
                return "[ATD] Leveling cut stopped at the rock-only rim under a dirt cap.";
            ProjectionHistory? completionHistory = null;
            foreach (bool done in new[] { false, true, false })
            {
                var completed = new HashSet<Tile2i>();
                if (done) completed.Add(origin);
                var pass = new ProjectionPass(rampLayout, completionHistory, fulfilled: completed);
                var output = new ProjectedDesignationBuildResult();
                var job = BuildProjectedDesignationDisturbedTilesSliced(rampLayout, terrain, heights, columns,
                    At(-10,-10), At(18,18), At(-10,-10), At(18,18), 1, 0.5f, 0, output, null,
                    worldHazards: true, projectionPass: pass);
                while (job.MoveNext()) { }
                if (output.Disturbance!.CutSupportCeilings.ContainsKey(At(-5, 1)) == done
                    || (done && pass.Next.Traces[origin].Cut.Reads.Count != 0))
                    return "[ATD] Fulfilled ramp replay retained or failed to restore a cut ray.";
                completionHistory = pass.Next;
            }
            // A mixed 15-tile strip touches a separate one-tile patch diagonally.
            // Joining and removing the bridge must update both entire patches.
            var strip = new HashSet<Tile2i>(Enumerable.Range(0, 8).Select(x => At(x, 0)));
            var tail = new HashSet<Tile2i>(Enumerable.Range(7, 8).Select(x => At(x, 0))) { At(15, 1) };
            HashSet<Tile2i>? previousSmall = null;
            var bridge = At(15, 0);
            foreach (bool joined in new[] { false, true, false })
            {
                if (joined) strip.Add(bridge); else strip.Remove(bridge);
                var small = new HashSet<Tile2i>();
                foreach (var _ in FindSmallHazardAreas(strip, tail, small, previousSmall,
                    previousSmall == null ? null : new[] { bridge })) { }
                if (small.Count != (joined ? 0 : 16)) return "[ATD] Small hazard split or merge failed.";
                previousSmall = small;
            }
            strip.Add(bridge);
            tail.Remove(At(15, 1));
            var exact = new HashSet<Tile2i>();
            foreach (var _ in FindSmallHazardAreas(strip, tail, exact)) { }
            if (exact.Count != 0) return "[ATD] A connected 16-tile hazard was suppressed.";
            // A low strip separates an excavated ramp from an intact opposite
            // bank. Check an edge lane and a diagonal from the same source.
            foreach (int target in new[] { -15, 4 })
            {
                for (int y = -10; y <= 18; y++) heights[At(-3, y)] = target - 1;
                var source = new TerrainDesignation(s_miningProto, BuildFlatLevelDesignationData(origin, target));
                var inputs = new Dictionary<Tile2i, TerrainDesignation> { [origin] = source };
                var output = new ProjectedDesignationBuildResult();
                var job = BuildProjectedDesignationDisturbedTilesSliced(inputs, terrain, heights, columns,
                    At(-10,-10), At(18,18), At(-10,-10), At(18,18), 1, 0.5f, 0, output, null, worldHazards: true);
                while (job.MoveNext()) { }
                var cuts = output.Disturbance!.CutSupportCeilings;
                if (cuts.ContainsKey(At(-4, 1)) || cuts.ContainsKey(At(-4, -4))
                    || !cuts.ContainsKey(At(-2, 1)) || !cuts.ContainsKey(At(-1, -3)))
                    return $"[ATD] Ramp gap failed at {target}: far edge={cuts.ContainsKey(At(-4, 1))}, far corner={cuts.ContainsKey(At(-4, -4))}.";
            }
            return $"[ATD] Passed {cases} disturbance boundary comparisons, layered ramp, both map-edge checks, fill replay, {edits} layouts and terrain refresh at {origin}.";
        }
    }
#endif

    private static bool ValidateDisturbanceMarkings(out string failure)
    {
        var cut = new Tile2i(62, 0);
        var fill = new Tile2i(63, 0);
        var shared = new Tile2i(64, 0);
        var conflict = new Tile2i(65, 0);
        var cuts = new HashSet<Tile2i> { cut, shared, conflict };
        var fills = new HashSet<Tile2i> { fill, shared, conflict };
        var markings = DisturbanceMarkings(cuts, fills, new HashSet<Tile2i> { conflict })
            .ToDictionary(item => item.Tile, item => item.Pattern);
        if (markings.Count != 4 || markings[cut] != DisturbancePattern.Cut
            || markings[fill] != DisturbancePattern.Fill || markings[shared] != DisturbancePattern.Shared
            || markings[conflict] != DisturbancePattern.Conflict
            || DisturbanceMarkings(cuts, null, null).Any(item => item.Pattern != DisturbancePattern.Cut)
            || DisturbanceMarkings(new HashSet<Tile2i>(), fills, null).Count() != fills.Count)
        {
            failure = "Each covered tile needs one marking, including isolated fills and overlaps.";
            return false;
        }

        foreach (var item in markings)
        {
            if (VisiblePattern(item.Value, DisturbanceLayers.None) != null
                || VisiblePattern(item.Value, DisturbanceLayers.Both) != item.Value
                || VisiblePattern(item.Value, DisturbanceLayers.Cut) !=
                    (cuts.Contains(item.Key) ? DisturbancePattern.Cut : (DisturbancePattern?)null)
                || VisiblePattern(item.Value, DisturbanceLayers.Fill) !=
                    (fills.Contains(item.Key) ? DisturbancePattern.Fill : (DisturbancePattern?)null))
            {
                failure = $"Layer selection lost or duplicated coverage for {item.Value}.";
                return false;
            }
        }

        const int size = DisturbanceTextureSize;
        int red = 0, yellow = 0, brown = 0;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var mining = DisturbancePixel(DisturbancePattern.Cut, x, y);
            var dumping = DisturbancePixel(DisturbancePattern.Fill, x, y);
            var warning = DisturbancePixel(DisturbancePattern.Conflict, x, y);
            bool cutBand = mining.r > 0.9f;
            bool fillBand = dumping.r > 0.9f;
            bool yellowCheck = warning.g > 0.5f;
            if (cutBand != ((x + y) % size < size / 2)
                || fillBand != (DisturbancePixel(DisturbancePattern.Cut, x, size - 1 - y).r > 0.9f)
                || yellowCheck != (cutBand == fillBand) || warning.r < 0.9f || warning.a < 0.9f)
            {
                failure = $"Unexpected stripe direction or conflict check at ({x}, {y}).";
                return false;
            }
            if (!fillBand && dumping.r > dumping.g && dumping.g > dumping.b && dumping.r > 0.15f)
                brown++;
            if (yellowCheck) yellow++;
            else red++;
        }
        failure = red == size * size / 2 && yellow == red && brown == red
            ? string.Empty : "The two stripe colors and both warning colors must have equal coverage.";
        return failure.Length == 0;
    }
}
