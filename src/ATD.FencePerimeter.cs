// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using UnityEngine;
using Mafi;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed class FencePerimeter
    {
        private const int PostSpacing = 4;
        private const int MaxSetback = 5;
        // Counterclockwise around a covered tile, with the hazard on the left.
        private static readonly RelTile2i[] Steps = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
        private static readonly RelTile2i[] Starts = { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };

        public readonly struct Edge
        {
            public readonly Tile2i Start;
            public readonly int Direction;
            public readonly DisturbancePattern? Pattern;
            public Tile2i End => Start + Steps[Direction];
            public Edge(Tile2i start, int direction, DisturbancePattern? pattern)
            {
                Start = start;
                Direction = direction;
                Pattern = pattern;
            }
        }

        public sealed class Loop
        {
            public readonly List<Edge> Edges = new();
            // Each corner indexes the first source edge of a straight fence run.
            public readonly List<int> Corners = new();
            public readonly List<Vector2> Posts = new();
            // Pattern of the span from each post to the next (including the closing span).
            public readonly List<DisturbancePattern?> SpanPatterns = new();
        }

        public readonly List<Loop> Loops = new();
        public readonly List<Vector2> Anchors = new();

        // Scratch belongs to one rebuild iterator at a time. A published rim
        // owns its loops and posts, never the temporary tile index.
        public sealed class Workspace
        {
            public readonly Dictionary<Tile2i, int> Covered = new();
            public bool[] Visited = Array.Empty<bool>();
            public readonly Stack<(Tile2i Tile, int Index)> Stack = new();
            public readonly Dictionary<(Tile2i, int), Edge> Sides = new();
        }

        public IEnumerable<bool> Trace(HashSet<Tile2i> cuts, HashSet<Tile2i>? fills, HashSet<Tile2i>? conflicts,
            IEnumerable<Tile2i> designationOrigins, Workspace? workspace = null)
        {
            if (cuts.Count == 0 && (fills == null || fills.Count == 0)) yield break;
            workspace ??= new Workspace();
            var covered = workspace.Covered;
            var stack = workspace.Stack;
            var sides = workspace.Sides;
            // A cancelled trace may have stopped at any yield, including mid-island.
            covered.Clear();
            stack.Clear();
            sides.Clear();
            // Index designation tiles first. Overlapping cuts and fills retain
            // the designation's index and therefore its neutral tape pattern.
            void Cover(Tile2i tile)
            {
                if (!covered.ContainsKey(tile)) covered.Add(tile, covered.Count);
            }
            int visits = 0;
            foreach (var origin in designationOrigins)
            {
                for (int y = 0; y < TerrainDesignation.SIZE_TILES; y++)
                for (int x = 0; x < TerrainDesignation.SIZE_TILES; x++)
                    Cover(origin + new RelTile2i(x, y));
                if (++visits % 64 == 0) yield return true;
            }
            int workCount = covered.Count;
            foreach (var tile in cuts)
            {
                Cover(tile);
                if (++visits % 512 == 0) yield return true;
            }
            if (fills != null)
                foreach (var tile in fills)
                {
                    Cover(tile);
                    if (++visits % 512 == 0) yield return true;
                }
            if (workspace.Visited.Length < covered.Count)
                workspace.Visited = new bool[Math.Max(covered.Count, workspace.Visited.Length * 2)];
            else
                Array.Clear(workspace.Visited, 0, covered.Count);
            var visited = workspace.Visited;
            bool Covered(Tile2i p) => covered.ContainsKey(p);
            bool DiagonalContact(Tile2i vertex)
            {
                bool ne = Covered(vertex);
                bool sw = Covered(vertex + new RelTile2i(-1, -1));
                bool nw = Covered(vertex + new RelTile2i(-1, 0));
                bool se = Covered(vertex + new RelTile2i(0, -1));
                return ne == sw && nw == se && ne != nw;
            }

            foreach (var seed in covered)
            {
                if (++visits % 512 == 0) yield return true;
                if (visited[seed.Value]) continue;
                visited[seed.Value] = true;
                stack.Push((seed.Key, seed.Value));
                sides.Clear();
                var exterior = seed.Key;
                while (stack.Count != 0)
                {
                    var (tile, index) = stack.Pop();
                    if (++visits % 512 == 0) yield return true;
                    if (tile.X < exterior.X || (tile.X == exterior.X && tile.Y < exterior.Y))
                        exterior = tile;
                    DisturbancePattern? pattern = index < workCount ? null : !cuts.Contains(tile) ? DisturbancePattern.Fill
                        : fills?.Contains(tile) != true ? DisturbancePattern.Cut
                        : conflicts?.Contains(tile) == true ? DisturbancePattern.Conflict : DisturbancePattern.Shared;
                    for (int d = 0; d < 4; d++)
                    {
                        var neighbor = tile + Steps[(d + 3) % 4];
                        if (covered.TryGetValue(neighbor, out int adjacent))
                        {
                            if (visited[adjacent]) continue;
                            visited[adjacent] = true;
                            stack.Push((neighbor, adjacent));
                        }
                        else
                        {
                            var start = tile + Starts[d];
                            sides.Add((start, d), new Edge(start, d, pattern));
                        }
                    }
                }

                // The south side of the lowest westernmost tile is always on the
                // outside. One walk from it visits the outer rim and never starts
                // a loop around an enclosed hole. Right-first at a diagonal pinch
                // keeps the exterior on the right, even for a one-corner opening.
                var loop = new Loop();
                var edge = sides[(exterior, 0)];
                do
                {
                    loop.Edges.Add(edge);
                    if (++visits % 512 == 0) yield return true;
                    var end = edge.End;
                    int dir = edge.Direction;
                    if (!sides.TryGetValue((end, (dir + 3) % 4), out edge)
                        && !sides.TryGetValue((end, dir), out edge))
                        edge = sides[(end, (dir + 1) % 4)];
                } while (edge.Start != exterior || edge.Direction != 0);

                Loops.Add(loop);
            }
            foreach (var progress in SmoothAndPlacePosts(DiagonalContact)) yield return progress;
        }

        // Grow the enclosure by removing reflex corners, smallest triangle first.
        // Every proposed chord is measured against the original unsmoothed rim.
        private sealed class Corner
        {
            public readonly int Id, Index;
            public readonly Loop Loop;
            public Tile2i Point => Loop.Edges[Index].Start;
            public Corner Prev = null!, Next = null!;
            public bool Pinned;
            public long Turn => Cross(Prev.Point, Point, Next.Point);
            public (long Area, int X, int Y, int Id) Priority => (-Turn, Point.X, Point.Y, Id);
            public Corner(int id, int index, Loop loop)
            {
                Id = id;
                Index = index;
                Loop = loop;
            }
        }

        private static long Cross(Tile2i a, Tile2i b, Tile2i c) =>
            (long)(b.X - a.X) * (c.Y - a.Y) - (long)(b.Y - a.Y) * (c.X - a.X);

        private static double DistanceSquared(Tile2i a, Tile2i b) =>
            (double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y);

        private IEnumerable<bool> SmoothAndPlacePosts(Func<Tile2i, bool> diagonalContact)
        {
            var corners = new List<Corner>();
            // The index covers every region, so a shortcut cannot engulf another
            // island or cross an already straightened bank of the same region.
            const int binSize = 8;
            var bins = new Dictionary<(int, int), List<Corner>>();
            foreach (var loop in Loops)
            {
                int first = corners.Count;
                var edges = loop.Edges;
                for (int i = 0; i < edges.Count; i++)
                {
                    if (i % 512 == 0) yield return true;
                    var before = edges[(i + edges.Count - 1) % edges.Count];
                    var edge = edges[i];
                    bool pin = before.Pattern.HasValue != edge.Pattern.HasValue || diagonalContact(edge.Start);
                    if (!pin && before.Direction == edge.Direction) continue;
                    var corner = new Corner(corners.Count, i, loop) { Pinned = pin };
                    corners.Add(corner);
                    var key = (edge.Start.X / binSize, edge.Start.Y / binSize);
                    if (!bins.TryGetValue(key, out var bin)) bins.Add(key, bin = new List<Corner>());
                    bin.Add(corner);
                }
                for (int i = first; i < corners.Count; i++)
                {
                    corners[i].Prev = corners[i == first ? corners.Count - 1 : i - 1];
                    corners[i].Next = corners[i + 1 == corners.Count ? first : i + 1];
                }
            }

            var queue = new SortedSet<(long Area, int X, int Y, int Id)>();
            void Offer(Corner c)
            {
                if (!c.Pinned && c.Turn <= 0) queue.Add(c.Priority);
            }
            foreach (var c in corners) Offer(c);
            bool Obstructed(Corner c)
            {
                var a = c.Prev.Point; var b = c.Point; var d = c.Next.Point;
                int x0 = Math.Min(a.X, Math.Min(b.X, d.X)), x1 = Math.Max(a.X, Math.Max(b.X, d.X));
                int y0 = Math.Min(a.Y, Math.Min(b.Y, d.Y)), y1 = Math.Max(a.Y, Math.Max(b.Y, d.Y));
                for (int x = x0 / binSize; x <= x1 / binSize; x++)
                for (int y = y0 / binSize; y <= y1 / binSize; y++)
                {
                    if (!bins.TryGetValue((x, y), out var bin)) continue;
                    foreach (var other in bin)
                    {
                        var p = other.Point;
                        if (other == c || p == a || p == d || p.X < x0 || p.X > x1 || p.Y < y0 || p.Y > y1) continue;
                        if (Cross(a, b, p) <= 0 && Cross(b, d, p) <= 0 && Cross(d, a, p) <= 0) return true;
                    }
                }
                return false;
            }
            while (queue.Count > 0)
            {
                var item = queue.Min;
                yield return true;
                queue.Remove(item);
                var c = corners[item.Id];
                var prev = c.Prev; var next = c.Next;
                if (!WithinSetback(prev, next) || (item.Area > 0 && Obstructed(c))) continue;
                queue.Remove(prev.Priority);
                queue.Remove(next.Priority);
                prev.Next = next;
                next.Prev = prev;
                bins[(c.Point.X / binSize, c.Point.Y / binSize)].Remove(c);
                c.Next = c; // Mark removed for ordered output.
                Offer(prev);
                Offer(next);
            }

            var unique = new HashSet<Vector2>();
            foreach (var c in corners)
            {
                if (c.Id % 128 == 0) yield return true;
                if (c.Next == c) continue;
                c.Loop.Corners.Add(c.Index);
                var a = new Vector2(c.Point.X, c.Point.Y);
                var b = new Vector2(c.Next.Point.X, c.Next.Point.Y);
                // Place tape color transitions along the straightened run. A change
                // of hazard color must not pull the fence back into a shallow bay.
                var edges = c.Loop.Edges;
                int count = (c.Next.Index - c.Index + edges.Count) % edges.Count;
                for (int start = 0; start < count;)
                {
                    var pattern = edges[(c.Index + start) % edges.Count].Pattern;
                    int end = start + 1;
                    while (end < count && edges[(c.Index + end) % edges.Count].Pattern == pattern) end++;
                    var from = Vector2.Lerp(a, b, (float)start / count);
                    var to = Vector2.Lerp(a, b, (float)end / count);
                    int spans = Mathf.CeilToInt(Vector2.Distance(from, to) / PostSpacing);
                    for (int i = 0; i < spans; i++)
                    {
                        var post = Vector2.Lerp(from, to, (float)i / spans);
                        c.Loop.Posts.Add(post);
                        c.Loop.SpanPatterns.Add(pattern);
                        if (unique.Add(post)) Anchors.Add(post);
                    }
                    start = end;
                }
            }
        }

        private static bool WithinSetback(Corner start, Corner end)
        {
            var a = start.Point; var b = end.Point;
            double length2 = DistanceSquared(a, b);
            var edges = start.Loop.Edges;
            int count = (end.Index - start.Index + edges.Count) % edges.Count;
            if (length2 == 0) return false;
            for (int i = 1; i < count; i++)
            {
                var p = edges[(start.Index + i) % edges.Count].Start;
                long along = (long)(p.X - a.X) * (b.X - a.X) + (long)(p.Y - a.Y) * (b.Y - a.Y);
                double side = Cross(a, b, p);
                if (side < 0) return false;
                double distance2 = along <= 0 ? DistanceSquared(a, p) : along >= length2
                    ? DistanceSquared(b, p) : side * side / length2;
                if (distance2 > MaxSetback * MaxSetback) return false;
            }
            return true;
        }
    }
}
