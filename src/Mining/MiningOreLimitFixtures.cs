using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining
{
    internal static partial class MiningFixtures
    {
        internal static bool ValidateOreLimits(out string failure)
        {
            // A continuous seam below three levels of rock passes Max at full depth
            // (12/15 iron), but digging to sea level removes only rock.
            var origins = new List<Tile2i>();
            for (int y = 56; y < 88; y += 4)
            for (int x = 56; x < 88; x += 4) origins.Add(new Tile2i(x, y));

            MiningPlan Scan(float top, int? floor, int layers, float surface = 3)
            {
                var column = new CapturedTerrainColumn(surface, false, new[]
                {
                    new CapturedTerrainLayer("Rock", "Rock", surface, top, surface - top, 0, 1, false),
                    new CapturedTerrainLayer("Iron", "Iron", top, -12, top + 12, surface - top, 1, false),
                    new CapturedTerrainLayer("Bedrock", "Rock", -12, -60, 48, surface + 12, 1, true)
                });
                var columns = new Dictionary<Tile2i, CapturedTerrainColumn>();
                // Include the terrain around the zone for the final slope checks.
                for (int y = 0; y < 144; y++)
                for (int x = 0; x < 144; x++) columns.Add(new Tile2i(x, y), column);
                var policy = new MiningPolicy(4, 1, layers, floor, 2, 3, .75f, .75f, 40,
                    true, 5, true, true, true, 2, 2, .34f, .45f);
                return MiningPlanner.Execute(new MiningRequest(origins.ToArray(), new[] { "Iron" },
                    policy, new Tile2i(144, 144), columns, new HashSet<Tile2i>()));
            }

            bool Check(MiningPlan plan, int? expected, string label, out string error)
            {
                bool ok = expected.HasValue
                    ? plan.Outcome == "Planned" && plan.Depths.Count == 64 && plan.Corners.Count == 81
                        && plan.Corners.Values.All(h => h == expected.Value)
                    : plan.Outcome == "NoQualifyingOre" && plan.Depths.Count == 0;
                error = ok ? "" : $"Ore limits ({label}): {plan.Outcome}, {plan.Depths.Count} cells";
                return ok;
            }

            return Check(Scan(0, 0, 30), null, "all iron below floor", out failure)
                && Check(Scan(0, null, 0), -12, "unlimited", out failure)
                && Check(Scan(0, -12, 3), null, "layer cap wins", out failure)
                && Check(Scan(2, 0, 30), null, "only two thirds iron above floor", out failure)
                && Check(Scan(2.25f, 0, 30), 0, "exactly 75% above floor", out failure)
                && Check(Scan(3, 0, 2, 4), null, "half iron within two layers", out failure)
                && Check(Scan(3, -8, 4, 4), 0, "75% within four layers", out failure);
        }
    }
}
