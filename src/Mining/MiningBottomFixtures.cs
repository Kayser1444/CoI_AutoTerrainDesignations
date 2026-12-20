using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining
{
    internal static partial class MiningFixtures
    {
        internal static bool ValidateBottomFlattening(out string failure)
        {
            // Exercise the real scan, including ore-quality selection and the final corner pass.
            Tile2i Origin(int x, int y) => new Tile2i(16 + 4 * x, 16 + 4 * y);
            var columns = new Dictionary<Tile2i, CapturedTerrainColumn>();
            var origins = new List<Tile2i>();
            void Add(int x, int y, int elevation)
            {
                var origin = Origin(x, y);
                origins.Add(origin);
                var column = new CapturedTerrainColumn(10, false, new[]
                {
                    new CapturedTerrainLayer("Ore", "Ore", 10, elevation, 10 - elevation, 0, 1, false),
                    new CapturedTerrainLayer("Bedrock", "Rock", elevation, -60, elevation + 60, 10 - elevation, 1, true)
                });
                foreach (var tile in MiningPlanner.Cells(origin)) columns.Add(tile, column);
            }

            MiningPlan Plan(int strength, int quality = 2)
            {
                var policy = new MiningPolicy(quality, 1, 0, null, 0, 0, 0,
                    quality == 0 ? 0f : 0.2f, 0, strength != 0, Math.Max(1, strength),
                    false, false, false, 0, 0, 1f, 1f);
                return MiningPlanner.Execute(new MiningRequest(origins.ToArray(), new[] { "Ore" },
                    policy, new Tile2i(128, 128), columns, new HashSet<Tile2i>()));
            }

            for (int y = 0; y < 5; y++)
            for (int x = 0; x < 11; x++)
                Add(x, y, -13 + x);
            var slope = Plan(0);
            for (int strength = 1; strength <= 9; strength++)
            {
                if (slope.Depths.Count != 55 || slope.Corners.Values.Distinct().Count() < 5
                    || !HaveSameGeometry(slope, Plan(strength)))
                {
                    failure = $"Bottom flattening {strength} changed a steady ore slope.";
                    return false;
                }
            }

            columns.Clear();
            origins.Clear();
            for (int y = 0; y < 7; y++)
            for (int x = 0; x < 15; x++)
                Add(x, y, y == 3 && x == 3 ? 0 : y == 3 && x == 11 ? -16 : -8);
            Add(16, 3, -23);
            Add(17, 3, -25);
            var bump = Origin(3, 3);
            var pit = Origin(11, 3);
            var raw = Plan(0);
            var mild = Plan(1);
            var normal = Plan(5);
            var strong = Plan(9);
            if (raw.Depths[bump] != 0 || raw.Depths[pit] != -16
                || mild.Depths[bump] >= 0 || mild.Depths[pit] <= -16
                || normal.Depths[bump] >= mild.Depths[bump] || normal.Depths[pit] <= mild.Depths[pit]
                || strong.Depths[bump] > normal.Depths[bump] || strong.Depths[pit] < normal.Depths[pit]
                || normal.Depths[Origin(7, 3)] != -8 || strong.Depths[Origin(16, 3)] != -23)
            {
                failure = "Bottom smoothing did not reduce local bumps and pits independently.";
                return false;
            }
            var lowerOnly = Plan(5, 0);
            if (lowerOnly.Depths[bump] >= 0 || lowerOnly.Depths[pit] != -16
                || lowerOnly.Depths.Any(p => p.Value > raw.Depths[p.Key]))
            {
                failure = "Ore quality Off must smooth bumps without raising any mining target.";
                return false;
            }
            origins.Reverse();
            if (!HaveSameGeometry(normal, Plan(5)))
            {
                failure = "Bottom smoothing depends on scan order.";
                return false;
            }
            var flat = Plan(10);
            if (flat.Depths.Count != origins.Count || flat.Depths.Any(p =>
                p.Value != (p.Key.X < Origin(16, 3).X ? -16 : -25)))
            {
                failure = "Strength 10 did not flatten each deposit to its own deepest target.";
                return false;
            }
            // A steep low corner on the New Haven bauxite deposit used to pin
            // every corner to a diagonal slope, leaving no two-lane ramp start.
            origins.Clear();
            columns.Clear();
            int[,] edge = { { -8, -6, -3, -1 }, { -4, -2, -1, 0 },
                            { -1, -1,  0,  0 }, {  0,  0,  0, 0 } };
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                Add(x, y, edge[y, x]);
            var limited = Plan(5);
            if (limited.Depths[Origin(0, 0)] <= -8 || limited.Depths[Origin(3, 3)] != 0)
            {
                failure = "Bottom smoothing pinned a steep edge or erased the opposite plateau.";
                return false;
            }
            failure = string.Empty;
            return true;
        }
    }
}
