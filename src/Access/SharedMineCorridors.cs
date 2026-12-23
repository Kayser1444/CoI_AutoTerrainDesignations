// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;

namespace AutoTerrainDesignations.Access;

// Grow from an existing flat mine floor. A step moves the entire vehicle
// footprint by one designation, including at a bend. A contact across a
// single edge is not enough to extend a two-lane route.
internal static class SharedMineCorridors
{
    internal sealed class Branch
    {
        internal readonly HashSet<Tile2i> Cuts = new();
        internal readonly HashSet<int> Served = new();
        internal readonly HashSet<Tile2i> Anchors = new();
        internal int Budget;
    }

    private static readonly RelTile2i[] Directions = {
        new(4, 0), new(-4, 0), new(0, 4), new(0, -4) };

    // Patches and floor are disjoint, at the same elevation. Budget is in
    // new designation squares. Never spend the same approach twice.
    internal static IEnumerable<Branch?> Plan(int width, HashSet<Tile2i> floor,
        IReadOnlyDictionary<Tile2i, int> patches, IReadOnlyDictionary<int, int> budgets,
        Func<Tile2i, bool> canCut, Func<bool>? yieldDue = null)
    {
        if (width is not (1 or 2) || budgets.Count < 2) yield break;
        var offsets = width == 1 ? new[] { new RelTile2i(0, 0) }
            : new[] { new RelTile2i(0, 0), new RelTile2i(4, 0),
                new RelTile2i(0, 4), new RelTile2i(4, 4) };
        var roots = new HashSet<Tile2i>(floor.Where(p => offsets.All(d => floor.Contains(p + d))));
        var claimed = new HashSet<int>();
        var occupied = new HashSet<Tile2i>();
        var allowed = new Dictionary<Tile2i, bool>();

        // Only start near a patch. Try each distinct attachment once.
        var starts = new HashSet<Tile2i>();
        foreach (var p in patches.Keys)
        {
            foreach (var offset in offsets)
            for (int dy = -3; dy <= 3; dy++)
            for (int dx = Math.Abs(dy) - 3; dx <= 3 - Math.Abs(dy); dx++)
            {
                var a = p + new RelTile2i(dx * 4 - offset.X, dy * 4 - offset.Y);
                if (roots.Contains(a)) starts.Add(a);
            }
        }

        foreach (var start in starts.OrderBy(a => a.Y).ThenBy(a => a.X))
        {
            if (claimed.Count + 2 > budgets.Count) yield break;
            var branch = new Branch();
            branch.Anchors.Add(start);
            var frontier = new Queue<Tile2i>();
            frontier.Enqueue(start);
            while (frontier.Count > 0)
            {
                if (yieldDue?.Invoke() == true) yield return null;
                var anchor = frontier.Dequeue();
                var link = CheapestLink(anchor, branch);
                if (link == null) continue;
                branch.Cuts.UnionWith(link.Cuts);
                branch.Budget += link.Budget;
                branch.Served.UnionWith(link.Served);
                foreach (var a in link.Anchors.OrderBy(p => p.Y).ThenBy(p => p.X))
                    if (branch.Anchors.Add(a)) frontier.Enqueue(a);
                // A fork can serve two different patches from the same elbow.
                frontier.Enqueue(anchor);
            }
            if (branch.Served.Count < 2 || branch.Cuts.Count == 0) continue;
            // A later fork can make an earlier shoulder redundant. Remove it
            // only if all the original destinations still have full clearance.
            foreach (var p in branch.Cuts.OrderByDescending(p => p.Y).ThenByDescending(p => p.X).ToArray())
            {
                if (yieldDue?.Invoke() == true) yield return null;
                branch.Cuts.Remove(p);
                if (!Connected(start, branch)) branch.Cuts.Add(p);
            }
            if (branch.Cuts.Count == 0 || branch.Cuts.Count > branch.Budget) continue;
            // Do not join an unserved patch by a thin side contact. It must
            // remain a separate source for the ordinary ramp search.
            if (branch.Cuts.Any(p => Directions.Any(d =>
                patches.TryGetValue(p + d, out int id) && !branch.Served.Contains(id)))) continue;
            claimed.UnionWith(branch.Served);
            occupied.UnionWith(branch.Cuts);
            yield return branch;
        }

        bool Connected(Tile2i start, Branch tree)
        {
            var seen = new HashSet<Tile2i> { start };
            var reached = new HashSet<int>();
            var queue = new Queue<Tile2i>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var anchor = queue.Dequeue();
                foreach (var d in Directions)
                {
                    var a = anchor + d;
                    if (!tree.Anchors.Contains(a) || !seen.Add(a)) continue;
                    if (!offsets.All(delta => floor.Contains(a + delta)
                        || patches.ContainsKey(a + delta) || tree.Cuts.Contains(a + delta))) continue;
                    foreach (var delta in offsets)
                        if (patches.TryGetValue(a + delta, out int id)) reached.Add(id);
                    queue.Enqueue(a);
                }
            }
            return reached.IsSupersetOf(tree.Served);
        }

        Branch? CheapestLink(Tile2i source, Branch tree)
        {
            Branch? best = null;
            var path = new Tile2i[3];
            Search(source, 0);
            return best;

            void Search(Tile2i anchor, int length)
            {
                foreach (var dir in Directions)
                {
                    var next = anchor + dir;
                    if (roots.Contains(next) || tree.Anchors.Contains(next)
                        || (length >= 2 && next == path[length - 2])) continue;
                    path[length] = next;
                    if (!offsets.Any(d => patches.TryGetValue(next + d, out int id) && !tree.Served.Contains(id)))
                    {
                        // At most two empty rows between successive patches,
                        // even if previous links came in under budget.
                        if (length + 1 < path.Length) Search(next, length + 1);
                        continue;
                    }
                    var link = new Branch();
                    for (int i = 0; i <= length; i++)
                    {
                        link.Anchors.Add(path[i]);
                        foreach (var delta in offsets)
                        {
                            var p = path[i] + delta;
                            if (tree.Cuts.Contains(p) || floor.Contains(p)) continue;
                            if (patches.TryGetValue(p, out int id))
                            {
                                if (!tree.Served.Contains(id) && link.Served.Add(id))
                                    link.Budget += budgets[id];
                            }
                            else link.Cuts.Add(p);
                        }
                    }
                    // A turn may need an extra companion. Only accept it
                    // if the shared route pays that cost back in full.
                    int allowance = width - 1;
                    if (link.Cuts.Count > link.Budget + allowance || link.Served.Overlaps(claimed)
                        || (best != null && link.Cuts.Count * best.Served.Count >=
                            best.Cuts.Count * link.Served.Count)) continue;
                    if (link.Cuts.All(Available)) best = link;
                }
            }
        }

        bool Available(Tile2i p)
        {
            if (occupied.Contains(p)) return false;
            if (!allowed.TryGetValue(p, out bool ok)) allowed[p] = ok = canCut(p);
            return ok;
        }
    }
}
