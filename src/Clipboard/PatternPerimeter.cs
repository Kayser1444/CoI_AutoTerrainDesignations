// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Collections.Generic;

namespace AutoTerrainDesignations.Clipboard;

internal static class PatternPerimeter
{
    // Outward normals of the four clockwise edges, starting at NW → NE.
    private static readonly (int X, int Y)[] Normals = { (0, -1), (1, 0), (0, 1), (-1, 0) };

    /// <summary>
    /// The first cell in X,Y order on each island has an exterior north edge.
    /// Label edge-connected cells first, then walk only that exterior contour.
    /// This skips holes without allocating the empty space between cells, even
    /// for an island nested inside another's hole.
    /// </summary>
    internal static (int ReferenceElevation, int EndpointCount) Measure(TerrainDesignationSample[] sorted)
    {
        var index = new Dictionary<(int X, int Y), int>(sorted.Length);
        for (int i = 0; i < sorted.Length; i++)
            index.Add(GridPosition(sorted[i]), i);

        var islands = new int[sorted.Length];
        var pending = new Stack<int>();
        var counts = new Dictionary<int, int>();
        int reference = 0, highestCount = 0, endpoints = 0;
        for (int start = 0; start < sorted.Length; start++)
        {
            if (islands[start] != 0) continue;
            int island = start + 1;
            islands[start] = island;
            pending.Push(start);
            while (pending.Count != 0)
            {
                var p = GridPosition(sorted[pending.Pop()]);
                foreach (var n in Normals)
                {
                    if (!index.TryGetValue((p.X + n.X, p.Y + n.Y), out int next) || islands[next] != 0)
                        continue;
                    islands[next] = island;
                    pending.Push(next);
                }
            }

            int current = start, side = 0;
            do
            {
                var cell = sorted[current];
                var h = cell.Targets;
                switch (side)
                {
                    case 0: Count(h.NW); Count(h.NE); break;
                    case 1: Count(h.NE); Count(h.SE); break;
                    case 2: Count(h.SE); Count(h.SW); break;
                    case 3: Count(h.SW); Count(h.NW); break;
                }

                // Keep exterior space on the left. At a pinched corner follow
                // the left turn only if the diagonal belongs to this island.
                var p = GridPosition(cell);
                var outward = Normals[side];
                var forward = Normals[(side + 1) % 4];
                var ahead = (X: p.X + forward.X, Y: p.Y + forward.Y);
                if (index.TryGetValue((ahead.X + outward.X, ahead.Y + outward.Y), out int diagonal)
                    && islands[diagonal] == island)
                {
                    current = diagonal;
                    side = (side + 3) % 4;
                }
                else if (index.TryGetValue(ahead, out int next))
                    current = next;
                else
                    side = (side + 1) % 4;
            } while (current != start || side != 0);
        }
        return (reference, endpoints);

        void Count(int height)
        {
            endpoints = checked(endpoints + 1);
            counts.TryGetValue(height, out int count);
            count++;
            counts[height] = count;
            if (count > highestCount || (count == highestCount && height < reference))
            {
                reference = height;
                highestCount = count;
            }
        }
    }

    // Work in cells so neighbor probes remain in range even at extreme tile coordinates.
    private static (int X, int Y) GridPosition(TerrainDesignationSample sample)
        => (sample.Origin.X / TerrainDesignationPattern.CellSize, sample.Origin.Y / TerrainDesignationPattern.CellSize);
}
