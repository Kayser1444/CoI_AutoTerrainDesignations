// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Collections.Generic;
using Mafi;
using UnityEngine;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private enum DisturbancePattern { Cut, Fill, Shared, Conflict }
    [System.Flags]
    private enum DisturbanceLayers { None = 0, Cut = 1, Fill = 2, Both = Cut | Fill }

    private static DisturbancePattern? VisiblePattern(DisturbancePattern pattern, DisturbanceLayers layers)
        => layers switch
        {
            DisturbanceLayers.Both => pattern,
            DisturbanceLayers.Cut when pattern != DisturbancePattern.Fill => DisturbancePattern.Cut,
            DisturbanceLayers.Fill when pattern != DisturbancePattern.Cut => DisturbancePattern.Fill,
            _ => null,
        };
    private const int DisturbanceTextureSize = 32;

    // Partition the union so every tile gets exactly one terrain quad.
    private static IEnumerable<(Tile2i Tile, DisturbancePattern Pattern)> DisturbanceMarkings(
        HashSet<Tile2i> cuts, HashSet<Tile2i>? fills, HashSet<Tile2i>? conflicts)
    {
        foreach (var tile in cuts)
        {
            if (fills == null || !fills.Contains(tile))
                yield return (tile, DisturbancePattern.Cut);
            else
                yield return (tile, conflicts?.Contains(tile) == true
                    ? DisturbancePattern.Conflict : DisturbancePattern.Shared);
        }
        if (fills != null)
            foreach (var tile in fills)
                if (!cuts.Contains(tile))
                    yield return (tile, DisturbancePattern.Fill);
    }

    private static Color DisturbancePixel(DisturbancePattern pattern, int x, int y)
    {
        // Reflect the second diagonal through the texel centres. Both boundaries
        // continue at the same phase across tile edges and into the checks.
        const int size = DisturbanceTextureSize;
        bool cutYellow = (x + y) % size < size / 2;
        bool fillYellow = (x + size - 1 - y) % size < size / 2;
        var yellow = new Color(1f, 0.72f, 0.04f, 0.52f);
        var black = new Color(0.015f, 0.012f, 0.006f, 0.46f);
        var brown = new Color(0.32f, 0.092f, 0.018f, 0.76f);
        if (pattern == DisturbancePattern.Cut)
            return cutYellow ? yellow : black;
        if (pattern == DisturbancePattern.Fill)
            return fillYellow ? yellow : brown;
        if (pattern == DisturbancePattern.Conflict)
            return cutYellow == fillYellow
                ? new Color(1f, 0.72f, 0.04f, 0.96f)
                : new Color(1f, 0.012f, 0.006f, 0.96f);
        return cutYellow == fillYellow ? yellow : cutYellow ? brown : black;
    }
}
