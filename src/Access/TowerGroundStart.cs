// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Access;

// A pathable tile beside a tower may belong to a small pocket enclosed
// by buildings. Choose one ground component before flooding the mine.
internal static class TowerGroundStart
{
    internal static bool TryFind(Tile2i origin, int radius, Func<Tile2i, bool> pathable,
        out Tile2i start, bool requireExit = false)
    {
        start = origin;
        var seen = new HashSet<Tile2i>();
        var queue = new Queue<Tile2i>();
        int Distance(Tile2i t) => Math.Max(Math.Abs(t.X - origin.X), Math.Abs(t.Y - origin.Y));
        void Visit(Tile2i tile)
        {
            if (Distance(tile) <= radius && seen.Add(tile) && pathable(tile)) queue.Enqueue(tile);
        }

        bool found = false;
        int bestRing = int.MaxValue, bestSize = 0;
        foreach (var seed in Candidates(origin, radius))
        {
            int ring = Distance(seed);
            if (ring > bestRing) break;
            Visit(seed);
            if (queue.Count == 0) continue;

            // Check each component only once. Keep the ordinary nearest
            // start as soon as its component reaches the search perimeter.
            int size = 0;
            bool open = false;
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                size++;
                if (Distance(t) == radius) open = true;
                Visit(t.AddX(1));
                Visit(t.AddX(-1));
                Visit(t.AddY(1));
                Visit(t.AddY(-1));
                if (!found && open && (!requireExit || size > 1 || queue.Count > 0))
                {
                    start = seed;
                    return true;
                }
            }

            // In an enclosed mine keep the original start when there is
            // no better option. A lone tile on the rim cannot rescue it.
            if (requireExit && size < 2) continue;
            if (!found)
            {
                start = seed;
                found = true;
            }
            if (open && ring < radius && size > bestSize)
            {
                start = seed;
                bestRing = ring;
                bestSize = size;
            }
        }
        return found;
    }

    // Preserve the original ordering for equal-distance starts.
    internal static IEnumerable<Tile2i> Candidates(Tile2i origin, int radius)
    {
        yield return origin;
        for (int r = 1; r <= radius; r++)
        {
            for (int y = -r; y <= r; y++)
            {
                yield return origin + new RelTile2i(-r, y);
                yield return origin + new RelTile2i(r, y);
            }
            for (int x = 1 - r; x < r; x++)
            {
                yield return origin + new RelTile2i(x, -r);
                yield return origin + new RelTile2i(x, r);
            }
        }
    }
}
