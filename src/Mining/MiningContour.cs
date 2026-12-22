// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Collections;

namespace AutoTerrainDesignations.Mining;

/// <summary>Peel at most the original outside ring, preserving the accepted floor.</summary>
internal static class MiningContour
{
    private static readonly RelTile2i[] s_steps =
        { new(-4, 0), new(4, 0), new(0, -4), new(0, 4) };
    private const int PageSize = 16;
    internal static Tile2i Page(Tile2i tile) => new(tile.X / PageSize * PageSize, tile.Y / PageSize * PageSize);

    internal static IEnumerable<Tile2i> CaptureFacts(MiningRequest request, Tile2i[] pages)
    {
        foreach (var page in pages)
        for (int y = 0; y < PageSize; y++)
        for (int x = 0; x < PageSize; x++)
        {
            var tile = page + new RelTile2i(x, y);
            if (request.IsValid(tile) && !request.TryGetColumn(tile, out _)) yield return tile;
        }
    }

    internal static MiningPlan Tighten(MiningRequest request, MiningPlan original,
        HashSet<Tile2i> selected, HashSet<string> targets, bool discover, Action checkpoint)
    {
        if (original.Depths.Count < 2 || targets.Count == 0 || !(request.Policy.FallbackMiningSlope > 0f))
            return original;
        var depths = new Dict<Tile2i, int>();
        foreach (var pair in original.Depths) depths.Add(pair.Key, pair.Value);
        var plan = new MiningPlan(depths, original.Corners, original.Outcome);
        var edge = OutsideRing(depths, checkpoint);
        edge.IntersectWith(selected);
        if (edge.Count == 0) return original;

        // Only a current boundary or a neighbor of a candidate can cast a ray.
        // Keep the plan's iteration order because earlier cuts can stop later ones.
        var front = depths.Keys.Where(o => s_steps.Any(d =>
            !depths.ContainsKey(o + d) || edge.Contains(o + d))).ToArray();
        var missing = new HashSet<Tile2i>();
        var normal = new MiningContourProjection(request, plan, front, targets, 1f, missing, checkpoint);
        // A steeper intact bank sheds less ore. Require the same limits against
        // its own baseline as well as against the ordinary collapse forecast.
        var steep = new MiningContourProjection(request, plan, front, targets, 1.25f, missing, checkpoint);
        if (!normal.Initialize() || !steep.Initialize()) return Untrimmed();

        // Rank once, then recheck the complete revised contour after each
        // accepted change. Independent forecasts cannot simply be added up.
        var candidates = new List<(Tile2i Origin, bool Loss, double Saving)>();
        foreach (var o in edge)
        {
            checkpoint();
            if (TryRemove(o, commit: false))
                candidates.Add((o, normal.HasLoss || steep.HasLoss, normal.Savings));
        }
        foreach (var candidate in candidates.OrderBy(c => c.Loss).ThenByDescending(c => c.Saving)
                     .ThenBy(c => c.Origin.Y).ThenBy(c => c.Origin.X))
        {
            checkpoint();
            TryRemove(candidate.Origin, commit: true);
        }
        // A newly exposed face or corner can reach beyond the original bank.
        // Retry from the original plan so missing facts cannot bias the order.
        if ((discover && missing.Count > 0) || depths.Count == original.Depths.Count || !Safe(null))
            return Untrimmed();

        // Discard orphaned vertices. Resmoothing after a removal would change
        // the surface used for the volume, clearance and safety decisions.
        var retained = new Dict<Tile2i, int>();
        var corners = new Dict<Tile2i, int>();
        foreach (var pair in original.Depths)
        {
            var o = pair.Key;
            if (!depths.ContainsKey(o)) continue;
            retained.Add(o, pair.Value);
            corners[o] = original.Corners[o];
            corners[o.AddX(4)] = original.Corners[o.AddX(4)];
            corners[o.AddY(4)] = original.Corners[o.AddY(4)];
            corners[o.AddXy(4)] = original.Corners[o.AddXy(4)];
        }
        return new MiningPlan(retained, corners, original.Outcome);

        MiningPlan Untrimmed() => discover && missing.Count > 0
            ? new MiningPlan(original.Depths, original.Corners, original.Outcome,
                contourPages: missing.OrderBy(p => p.Y).ThenBy(p => p.X).ToArray())
            : original;

        bool TryRemove(Tile2i origin, bool commit)
        {
            int depth = depths[origin];
            depths.Remove(origin);
            normal.SetRemoved(origin, true);
            steep.SetRemoved(origin, true);
            bool pass = normal.Evaluate() && steep.Evaluate()
                && PreservesAccess(depths, origin, request.Policy.CorridorClearance)
                && Safe(Neighbors(origin, depths));
            if (pass && commit)
            {
                normal.Accept();
                steep.Accept();
            }
            else
            {
                depths.Add(origin, depth);
                normal.SetRemoved(origin, false);
                steep.SetRemoved(origin, false);
            }
            return pass;
        }

        bool Safe(IEnumerable<Tile2i>? origins)
        {
            var rejected = new List<Tile2i>();
            foreach (var tile in MiningSafety.TraceExterior(request, plan, rejected, origins))
            {
                if (!request.TryGetColumn(tile, out _))
                {
                    if (discover && request.IsValid(tile)) missing.Add(Page(tile));
                    return false;
                }
                checkpoint();
            }
            return rejected.Count == 0;
        }
    }

    private static IEnumerable<Tile2i> Neighbors(Tile2i o, Dict<Tile2i, int> depths)
    {
        for (int y = -4; y <= 4; y += 4)
        for (int x = -4; x <= 4; x += 4)
        {
            var p = o + new RelTile2i(x, y);
            if (depths.ContainsKey(p)) yield return p;
        }
    }

    private static HashSet<Tile2i> OutsideRing(Dict<Tile2i, int> depths, Action checkpoint)
    {
        int left = depths.Keys.Min(o => o.X) - 4, right = depths.Keys.Max(o => o.X) + 4;
        int top = depths.Keys.Min(o => o.Y) - 4, bottom = depths.Keys.Max(o => o.Y) + 4;
        var edge = new HashSet<Tile2i>();
        var seen = new HashSet<Tile2i>();
        var queue = new Queue<Tile2i>();
        var first = new Tile2i(left, top);
        seen.Add(first);
        queue.Enqueue(first);
        while (queue.Count != 0)
        {
            var o = queue.Dequeue();
            if ((seen.Count & 255) == 0) checkpoint();
            foreach (var d in s_steps)
            {
                var t = o + d;
                if (t.X < left || t.X > right || t.Y < top || t.Y > bottom || !seen.Add(t)) continue;
                if (depths.ContainsKey(t)) edge.Add(t);
                else queue.Enqueue(t);
            }
        }
        return edge;
    }

    internal static bool PreservesAccess(Dict<Tile2i, int> live, Tile2i removed, int width)
    {
        // Only paths through the removed square can break. Its remaining
        // neighbors must still be able to reach each other.
        var neighbors = new HashSet<Tile2i>();
        foreach (var step in s_steps)
            if (live.ContainsKey(removed + step)) neighbors.Add(removed + step);
        if (neighbors.Count == 0 || !Connected(neighbors, live.ContainsKey)) return false;
        if (width < 2) return true;

        // The two-wide planner needs a full 2x2 anchor at every adjacency.
        // For each broken block the two surviving edges need alternate blocks,
        // and those anchors must remain connected by cardinal moves.
        bool Full(Tile2i p) => live.ContainsKey(p) && live.ContainsKey(p.AddX(4))
            && live.ContainsKey(p.AddY(4)) && live.ContainsKey(p.AddXy(4));
        var anchors = new HashSet<Tile2i>();
        for (int x = -4; x <= 4; x += 8)
        for (int y = -4; y <= 4; y += 8)
        {
            if (!live.ContainsKey(removed.AddX(x)) || !live.ContainsKey(removed.AddY(y))
                || !live.ContainsKey(removed + new RelTile2i(x, y))) continue;
            var anchor = removed + new RelTile2i(Math.Min(0, x), Math.Min(0, y));
            if (!Full(anchor.AddX(x)) || !Full(anchor.AddY(y))) return false;
            anchors.Add(anchor.AddX(x));
            anchors.Add(anchor.AddY(y));
        }
        return anchors.Count > 0 && Connected(anchors, Full);
    }

    private static bool Connected(HashSet<Tile2i> remaining, Func<Tile2i, bool> passable)
    {
        if (remaining.Count == 1) return true;
        var queue = new Queue<Tile2i>();
        var seen = new HashSet<Tile2i>();
        var first = remaining.First();
        remaining.Remove(first);
        seen.Add(first);
        queue.Enqueue(first);
        while (queue.Count > 0)
        {
            var o = queue.Dequeue();
            foreach (var step in s_steps)
            {
                var t = o + step;
                if (!seen.Add(t) || !passable(t)) continue;
                remaining.Remove(t);
                if (remaining.Count == 0) return true;
                queue.Enqueue(t);
            }
        }
        return false;
    }
}
