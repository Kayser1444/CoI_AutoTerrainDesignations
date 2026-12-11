// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Core.Console;
using UnityEngine;

namespace AutoTerrainDesignations;

[GlobalDependency(RegistrationMode.AsSelf, false, false)]
public sealed class PerimeterLab
{
    [ConsoleCommand(true, true, "Verify fence-post topology on fixed tile masks.", "atd_bench_perimeters")]
    private string Run() => AutoDepthDesignation.VerifyPerimeterFixtures();
}

public static partial class AutoDepthDesignation
{
    private sealed partial class MiningHazardOverlayRuntime
    {
        private void ReportPerimeterLocation(FencePerimeter perimeter)
        {
            var terrain = m_manager.TerrainManager;
            if (m_shape == "live")
            {
                var runs = perimeter.Loops.SelectMany(loop => loop.Corners.Select((start, i) =>
                {
                    int end = loop.Corners[(i + 1) % loop.Corners.Count];
                    var a = loop.Edges[start].Start;
                    var b = loop.Edges[end].Start;
                    var center = ToSurfacePoint(new Vector2((a.X + b.X) / 2f, (a.Y + b.Y) / 2f), terrain);
                    int count = (end - start + loop.Edges.Count) % loop.Edges.Count;
                    float depth = 0;
                    for (int j = 1; j < count; j++)
                    {
                        var p = loop.Edges[(start + j) % loop.Edges.Count].Start;
                        depth = Math.Max(depth, ((b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X))
                            / new Vector2(b.X - a.X, b.Y - a.Y).magnitude);
                    }
                    return (center, depth);
                })).Where(run => run.center.y > 4).OrderByDescending(run => run.depth).FirstOrDefault();
                if (runs.depth > 0) LogInfo(FormattableString.Invariant(
                    $"Fence setback={runs.depth:F2} cameraTarget={runs.center.x},{runs.center.y},{runs.center.z}"));
            }
            var routes = new HashSet<Tile2i>(s_generatedAccesswayOriginsByTowerEntityId.Values.SelectMany(v => v));
            var near = perimeter.Anchors.Where(p => m_shape == "mapedge"
                ? p.x == terrain.TerrainSize.X
                : routes.Contains(new Tile2i((int)p.x / 4 * 4, (int)p.y / 4 * 4)))
                .OrderByDescending(p => ToSurfacePoint(p, terrain).y).ToList();
            if (near.Count == 0 && m_shape == "mapedge")
                throw new InvalidOperationException("Detached dump did not reach the east map edge");
            if (near.Count > 0)
            {
                var location = ToSurfacePoint(near[0], terrain);
                LogInfo(FormattableString.Invariant($"Perimeter {m_shape} anchors={near.Count} cameraTarget={location.x},{location.y},{location.z}"));
            }
            else LogInfo($"Perimeter has no anchors inside the {routes.Count} registered accessway origins.");
        }
    }

    internal static string VerifyPerimeterFixtures()
    {
        FencePerimeter Check(string[] rows, int loops, params Tile2i[] pinned)
        {
            var cuts = new HashSet<Tile2i>();
            var fills = new HashSet<Tile2i>();
            var conflicts = new HashSet<Tile2i>();
            for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
            {
                char c = rows[y][x];
                var p = new Tile2i(x, y);
                if ("cb!".Contains(c)) cuts.Add(p);
                if ("fb!".Contains(c)) fills.Add(p);
                if (c == '!') conflicts.Add(p);
            }
            var result = VerifyPerimeter(cuts, fills, conflicts);
            if (result.Loops.Count != loops || pinned.Select(p => new Vector2(p.X, p.Y)).Except(result.Anchors).Any())
                throw new InvalidOperationException("Unexpected loops or missing corner for " + string.Join("/", rows));
            return result;
        }
        Check(new[] { "." }, 0);
        if (Check(new[] { "fffffffff", "fff...fff", "fff...fff", "fff...fff" }, 1).Loops[0].Corners.Count != 4
            || Check(new[] { "ccccccc", "ccc.ccc", "ccc.ccc" }, 1).Loops[0].Corners.Count != 4)
            throw new InvalidOperationException("Shallow bay retained an inward bend");
        var fringe = new HashSet<Tile2i>(Enumerable.Range(0, 4).Select(x => new Tile2i(x, 4)));
        var border = VerifyPerimeter(fringe, new(), new(), new[] { new Tile2i(0, 0) });
        var rim = border.Loops.Single();
        for (int i = 0; i < rim.Posts.Count; i++)
        {
            var a = rim.Posts[i]; var b = rim.Posts[(i + 1) % rim.Posts.Count];
            bool exposed = a.y >= 4 && b.y >= 4 && (a.y > 4 || b.y > 4);
            if (rim.SpanPatterns[i].HasValue != exposed)
                throw new InvalidOperationException("Fence failed to separate the projected rim from designated ground");
        }
        Check(new[] { "ccccc", "c...c", "c...c", "ccccc" }, 1);
        Check(new[] { "ccc", "c.c", "cc." }, 1);
        Check(new[] { "ccccccc", "c.....c", "c..f..c", "c.....c", "ccccccc" }, 2);
        Check(new[] { "cc.cc", "cc.cc", "cc.cc" }, 2);
        Check(new[] { "c.", ".f" }, 2, new Tile2i(1, 1));
        Check(new[] { "ccbb!!ff" }, 1, new Tile2i(2, 0), new Tile2i(4, 0), new Tile2i(6, 1));
        Check(new[] { "cccc", ".cccc", "..cccc", "...cccc" }, 1);
        FencePerimeter Notch(int depth) => Check(new[] { new string('c', 24) }
            .Concat(Enumerable.Repeat("cccc................cccc", depth)).ToArray(), 1);
        if (Notch(5).Loops[0].Corners.Count != 4 || Notch(6).Loops[0].Corners.Count <= 4)
            throw new InvalidOperationException("Expected a straight fence across only the five-tile notch");
        // A separate island occupies the pocket between the two outer lips.
        var island = Check(new[] { "cccccccccccccccccccccccc", "cccc................cccc",
            "cccc................cccc", "cccc.......f........cccc", "cccc................cccc" }, 2);
        if (island.Loops.First(l => l.Edges.Count > 4).Corners.Count <= 4)
            throw new InvalidOperationException("Shortcut enclosed a separate hazard island");
        return "Perimeters verified for bay, hole, passage, diagonal contact, layers, stairs, islands and the five-tile limit.";
    }

    // Independent reference: flood empty ground from outside each edge-connected
    // component. An adjacent covered tile contributes one expected fence side.
    private static HashSet<(Tile2i, bool)> ExteriorSides(HashSet<Tile2i> cuts, HashSet<Tile2i> fills)
    {
        var pending = new HashSet<Tile2i>(cuts.Union(fills));
        var expected = new HashSet<(Tile2i, bool)>();
        var directions = new RelTile2i[] { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
        var queue = new Queue<Tile2i>();
        foreach (var seed in pending.ToArray())
        {
            if (!pending.Remove(seed)) continue;
            var component = new List<Tile2i>();
            queue.Enqueue(seed);
            while (queue.Count != 0)
            {
                var p = queue.Dequeue();
                component.Add(p);
                foreach (var step in directions)
                    if (pending.Remove(p + step)) queue.Enqueue(p + step);
            }
            int x0 = component.Min(p => p.X) - 1, y0 = component.Min(p => p.Y) - 1;
            int width = component.Max(p => p.X) - x0 + 2, height = component.Max(p => p.Y) - y0 + 2;
            var cells = new byte[width, height];
            foreach (var p in component) cells[p.X - x0, p.Y - y0] = 1;
            cells[0, 0] = 2;
            queue.Enqueue(new Tile2i(x0, y0));
            while (queue.Count != 0)
            {
                var p = queue.Dequeue();
                foreach (var step in directions)
                {
                    var q = p + step;
                    int x = q.X - x0, y = q.Y - y0;
                    if ((uint)x >= width || (uint)y >= height) continue;
                    if (cells[x, y] == 1)
                        expected.Add((new Tile2i(Math.Max(p.X, q.X), Math.Max(p.Y, q.Y)), p.X == q.X));
                    else if (cells[x, y] == 0)
                    {
                        cells[x, y] = 2;
                        queue.Enqueue(q);
                    }
                }
            }
        }
        return expected;
    }

    private static FencePerimeter VerifyPerimeter(HashSet<Tile2i> cuts, HashSet<Tile2i> fills, HashSet<Tile2i> conflicts,
        IEnumerable<Tile2i>? origins = null)
    {
        var layout = origins ?? Array.Empty<Tile2i>();
        var result = new FencePerimeter();
        foreach (var _ in result.Trace(cuts, fills, conflicts, layout)) { }
        var work = new HashSet<Tile2i>();
        if (cuts.Count + fills.Count > 0)
            foreach (var origin in layout)
                for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    work.Add(new Tile2i(origin.X + x, origin.Y + y));
        var expected = ExteriorSides(new HashSet<Tile2i>(cuts.Union(work)), fills);
        var posts = new HashSet<Vector2>();
        foreach (var loop in result.Loops)
        {
            var edges = loop.Edges;
            for (int i = 0; i < edges.Count; i++)
            {
                var edge = edges[i];
                var a = edge.Start;
                var b = edge.End;
                bool horizontal = a.Y == b.Y;
                var low = new Tile2i(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
                var tile = new Tile2i(low.X - (b.Y > a.Y ? 1 : 0), low.Y - (b.X < a.X ? 1 : 0));
                DisturbancePattern? pattern = work.Contains(tile) ? null : !cuts.Contains(tile) ? DisturbancePattern.Fill : !fills.Contains(tile)
                    ? DisturbancePattern.Cut : conflicts.Contains(tile) ? DisturbancePattern.Conflict : DisturbancePattern.Shared;
                if (b != edges[(i + 1) % edges.Count].Start || !expected.Remove((low, horizontal))
                    || (!work.Contains(tile) && !cuts.Contains(tile) && !fills.Contains(tile)) || pattern != edge.Pattern)
                    throw new InvalidOperationException("Disconnected, duplicate or mislabeled edge at " + a);
            }
            int total = 0;
            for (int i = 0; i < loop.Corners.Count; i++)
            {
                int start = loop.Corners[i], end = loop.Corners[(i + 1) % loop.Corners.Count];
                int span = (end - start + edges.Count) % edges.Count;
                var p = edges[start].Start; var q = edges[end].Start;
                var a = new Vector2(p.X, p.Y); var b = new Vector2(q.X, q.Y);
                var delta = b - a;
                for (int s = 1; s < span; s++)
                {
                    var side = edges[(start + s) % edges.Count];
                    var vertex = new Vector2(side.Start.X, side.Start.Y);
                    var nearest = Vector2.Lerp(a, b, Vector2.Dot(vertex - a, delta) / delta.sqrMagnitude);
                    if (side.Pattern.HasValue != edges[start].Pattern.HasValue || (vertex - nearest).sqrMagnitude > 25.002f
                        || delta.x * (vertex.y - a.y) - delta.y * (vertex.x - a.x) < 0)
                        throw new InvalidOperationException($"Invalid run {p} to {q} at {side.Start}, distance={Vector2.Distance(vertex, nearest)}");
                }
                for (int s = 1, n = Mathf.CeilToInt(delta.magnitude * 4); s < n; s++)
                {
                    var pos = a + delta * ((float)s / n);
                    if (pos.x == Mathf.Floor(pos.x) || pos.y == Mathf.Floor(pos.y)) continue;
                    var tile = new Tile2i(Mathf.FloorToInt(pos.x), Mathf.FloorToInt(pos.y));
                    if (cuts.Contains(tile) || fills.Contains(tile) || work.Contains(tile)) throw new InvalidOperationException("Run crosses marked ground");
                }
                total += span;
            }
            for (int i = 0; i < loop.Posts.Count; i++)
            {
                var post = loop.Posts[i];
                if (Vector2.Distance(post, loop.Posts[(i + 1) % loop.Posts.Count]) > 4.001f)
                    throw new InvalidOperationException("Invalid post spacing");
                posts.Add(post);
            }
            if (total != edges.Count) throw new InvalidOperationException("Incomplete post loop");
        }
        if (expected.Count != 0 || !posts.SetEquals(result.Anchors) || posts.Count != result.Anchors.Count)
            throw new InvalidOperationException("Missing edges or duplicate post coordinates");
        return result;
    }
}
