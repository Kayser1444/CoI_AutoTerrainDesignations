using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static readonly RelTile2i[] HazardNeighbors =
        { new(-1, 0), new(1, 0), new(0, -1), new(0, 1) };

    // Components are measured on the union of cut and fill before choosing a
    // stripe pattern. A connected sample of one designation's area suffices.
    private static IEnumerable<bool> FindSmallHazardAreas(HashSet<Tile2i> cuts, HashSet<Tile2i> fills,
        HashSet<Tile2i> small, HashSet<Tile2i>? previousSmall = null, IEnumerable<Tile2i>? changed = null)
    {
        int minimum = TerrainDesignation.SIZE_TILES * TerrainDesignation.SIZE_TILES;
        var large = new HashSet<Tile2i>();
        var sample = new List<Tile2i>(minimum);
        bool Covered(Tile2i tile) => cuts.Contains(tile) || fills.Contains(tile);

        IEnumerable<Tile2i> UpdateSeeds()
        {
            // A new small component either was small already or borders an
            // edited tile (including the surviving sides of a removed bridge).
            foreach (var tile in previousSmall!) yield return tile;
            foreach (var tile in changed!)
            {
                yield return tile;
                foreach (var offset in HazardNeighbors) yield return tile + offset;
            }
        }

        int visits = 0;
        foreach (var seed in changed == null ? cuts.Concat(fills) : UpdateSeeds())
        {
            if (++visits % 256 == 0) yield return true;
            if (!Covered(seed) || small.Contains(seed) || large.Contains(seed)) continue;
            sample.Clear();
            sample.Add(seed);
            bool keep = false;
            for (int i = 0; i < sample.Count && !keep; i++)
                foreach (var offset in HazardNeighbors)
                {
                    var tile = sample[i] + offset;
                    if (large.Contains(tile)) { keep = true; break; }
                    if (!Covered(tile) || sample.Contains(tile)) continue;
                    sample.Add(tile);
                    if (sample.Count == minimum) { keep = true; break; }
                }
            (keep ? large : small).UnionWith(sample);
        }
    }
}
