// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using Mafi;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations.Clipboard;

internal static class TerrainPatternGameAdapter
{
    /// <summary>
    /// Sample the terrain at the fractional cursor position. Only horizontal
    /// alignment uses the floored tile, even when the center lies in a gap.
    /// </summary>
    public static TerrainPatternPlacement AtCursor(this TerrainPatternLayout layout, Tile2f cursor,
        Func<Tile2f, HeightTilesF> getHeight)
    {
        var tile = cursor.Tile2i;
        int elevation = getHeight(cursor).TilesHeightRounded.Value;
        return layout.AtCursor(tile.X, tile.Y, elevation);
    }

    /// <summary>Geometry only. Farmland still requires an intent edit when applied.</summary>
    public static DesignationData ToDesignationData(this TerrainDesignationSample cell)
    {
        var (nw, ne, se, sw) = cell.Targets;
        return new DesignationData(new Tile2i(cell.Origin.X, cell.Origin.Y),
            new HeightTilesI(nw), new HeightTilesI(ne), new HeightTilesI(se), new HeightTilesI(sw));
    }
}
