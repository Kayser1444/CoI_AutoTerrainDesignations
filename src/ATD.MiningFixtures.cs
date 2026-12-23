using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using AutoTerrainDesignations.Mining;
using AutoTerrainDesignations.Planning;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Products;
using Mafi.Core.Prototypes;
using Mafi.Core.Terrain.Resources;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // Compare the extracted planner with the independent geometry helpers.
        internal static bool ValidateMiningExtractionFixtures(out string failure)
        {
            if (!ValidateRetainingWalls(out failure)) return false;
            if (!ValidateManualRampAccess(out failure)) return false;
            if (!ValidateSharedMineAccess(out failure)) return false;
            if (!MiningFixtures.ValidateConnections(out failure)) return false;
            if (!MiningFixtures.ValidateBuriedResources(out failure)) return false;
            if (!MiningFixtures.ValidateCommonMaterials(out failure)) return false;
            if (!MiningFixtures.ValidateOreLimits(out failure)) return false;
            if (!MiningFixtures.ValidateContour(out failure)) return false;
            if (!MiningFixtures.ValidateBottomFlattening(out failure)) return false;
            // A bank can extend beyond the footprint, or cut under a sloped
            // designation. Both stages together must count each layer once.
            foreach (float target in new[] { -3f, 0f, 4.25f, 8f, 13f, float.PositiveInfinity })
            foreach (float cut in new[] { -5f, 0f, 6.75f, 10f, 14f })
            foreach (var (top, bottom) in new[] { (12f, 8f), (8f, 0f), (0f, -5f) })
            {
                float direct = OreForecast.LayerDepth(top, bottom, target, float.PositiveInfinity);
                float extra = OreForecast.LayerDepth(top, bottom, cut, target);
                float expected = Math.Max(0, top - Math.Max(bottom, Math.Min(target, cut)));
                if (direct + extra != expected || direct != Math.Max(0, top - Math.Max(bottom, target)))
                {
                    failure = "Direct and landslide quantities must partition the projected ore column.";
                    return false;
                }
            }
            static LooseProductProto Product(string id)
            {
                var product = (LooseProductProto)FormatterServices.GetUninitializedObject(typeof(LooseProductProto));
                typeof(Proto).GetField("<Id>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(product, new Proto.ID(id));
                return product;
            }
            var oreProduct = Product("ATD_FixtureOre");
            var dirt = Product("Product_Dirt");
            var rock = Product("Product_Rock");
            var mixed = Product(Mafi.Core.IdsCore.Products.MixedMinedMaterial.ToString());
            var products = new[] { oreProduct, dirt, rock };
            foreach (var selected in products)
            {
                var scan = SelectScanProducts(products, selected);
                if (scan.Count != 1 || scan[0] != selected)
                { failure = "Explicit mining selection lost " + selected.Id; return false; }
            }
            var ores = SelectScanProducts(products, mixed);
            if (ores.Count != 1 || ores[0] != oreProduct || SelectScanProducts(new[] { dirt, rock }, mixed).Count != 0)
            { failure = "Mixed must never select Rock or Dirt, even in an ore-free area."; return false; }
            string oreId = oreProduct.Id.ToString();
            for (int seed = 0; seed < 12; seed++)
            for (int level = 0; level < 5; level++)
            for (int clearance = 0; clearance < 3; clearance++)
            {
                var random = new Random(seed);
                var origins = new List<Tile2i>();
                var columns = new Dictionary<Tile2i, CapturedTerrainColumn>();
                var resources = new Dictionary<Tile2i, List<ProductResource>>();
                var depths = new Dict<Tile2i, int>();
                var targetIds = new HashSet<string> { oreId };
                int? minElevation = seed % 3 == 0 ? (int?)12 : null;
                int maxLayers = seed % 2 == 0 ? 0 : 20;
                var policy = new MiningPolicy(level, 1 + seed % 3, maxLayers,
                    minElevation, clearance, s_minOreHeightByLevel[level],
                    s_minOrePurityByLevel[level], s_minBottomOreDensityByLevel[level],
                    s_minComponentSizeByLevel[level], seed % 2 == 0, 1 + seed % 10,
                    false, false, false, 0, 0, 1f, 1f);
                for (int y = 20; y < 40; y += 4)
                for (int x = 20; x < 40; x += 4)
                {
                    var origin = new Tile2i(x, y);
                    origins.Add(origin);
                    var oreResources = new List<ProductResource>();
                    float surface = float.MaxValue, total = 0, ore = 0;
                    foreach (Tile2i cell in EnumerateDesignatableTileCells(origin))
                    {
                        float height = 40 + random.Next(4);
                        surface = Math.Min(surface, height);
                        int amount = random.Next(0, 8);
                        // A narrow deep interval, mixed surfaces, disjoint deposits,
                        // and empty columns exercise the existing spike behavior.
                        float oreThickness = cell == new Tile2i(24, 24) ? 27.25f : amount * 0.25f;
                        float overburden = random.Next(1, 12) * 0.25f;
                        var layers = new List<CapturedTerrainLayer> {
                            new CapturedTerrainLayer("Rock", "Rock", height, height-overburden,
                                overburden, 0, 1f, false) };
                        float bottom = height - overburden;
                        if (oreThickness > 0)
                        {
                            layers.Add(new CapturedTerrainLayer("Ore", oreId, bottom,
                                bottom-oreThickness, oreThickness, overburden, 1f, false));
                            oreResources.Add(new ProductResource(oreProduct,
                                new ThicknessTilesF(Fix32.FromFloat(oreThickness)),
                                new ThicknessTilesF(Fix32.FromFloat(overburden))));
                            bottom -= oreThickness;
                        }
                        layers.Add(new CapturedTerrainLayer("Bedrock", "Rock", bottom,
                            bottom-10, 10, overburden+oreThickness, 1f, true));
                        columns.Add(cell, new CapturedTerrainColumn(height, false, layers));
                        total += overburden + oreThickness;
                        ore += oreThickness;
                    }
                    if (oreResources.Count == 0) continue;
                    resources.Add(origin, oreResources);
                    if (policy.MinPurity > 0 && ore / total < policy.MinPurity) continue;
                    if (policy.MinOreHeight > 0
                        && GetTargetProductAmount(oreResources, targetIds) < policy.MinOreHeight) continue;
                    bool found = policy.MinBottomDensity > 0
                        ? TryGetPurityAdjustedDepth(oreResources, targetIds, surface,
                            policy.MinBottomDensity, out int depth)
                        : TryGetDeepestResourceDepth(oreResources, targetIds, surface, out depth);
                    if (!found) continue;
                    if (maxLayers > 0) depth = Math.Max(depth, (int)surface-maxLayers);
                    if (minElevation.HasValue) depth = Math.Max(depth, minElevation.Value);
                    depths[origin] = depth;
                }
                FilterIsolatedDesignations(depths, targetIds, resources, level);
                FillRectilinearHull(depths, targetIds, resources, clearance);
                if (policy.FlattenBottom)
                    FlattenDesignationBottom(depths, level, policy.FlatteningStrength, policy.MaxHeightDiff);
                var corners = BuildAndSmoothCornerHeights(depths, policy.MaxHeightDiff, level == 0);
                var request = new MiningRequest(origins.ToArray(), new[] { oreId }, policy,
                    new Tile2i(100, 100), columns, new HashSet<Tile2i>());
                MiningPlan actual = MiningPlanner.Execute(request);
                if (!Same(depths, actual.Depths) || !Same(corners, actual.Corners))
                {
                    failure = $"Mining parity seed={seed} quality={level} clearance={clearance}";
                    return false;
                }
#if ATD_REPLAY_LAB
                if (seed == 0 && level == 0 && clearance == 0
                    && !AccessSearchReplayRecorder.ValidateMiningContainer(request, actual, out failure)) return false;
                var restored = (MiningRequest)AccessReplayGraphCodec.Deserialize(
                    AccessReplayGraphCodec.Serialize(request), typeof(MiningRequest));
                if (!MiningReplayFacade.Canonical(actual).SequenceEqual(
                    MiningReplayFacade.Canonical(MiningPlanner.Execute(restored))))
                {
                    failure = "Mining captured-input round trip changed geometry.";
                    return false;
                }
#endif
            }
            if (!MiningFixtures.ValidateSafetyAndWorker(out failure)) return false;
            failure = string.Empty;
            return true;

            bool Same(Dict<Tile2i, int> expected, Dict<Tile2i, int> actual)
                => expected.Count == actual.Count && expected.All(pair =>
                    actual.TryGetValue(pair.Key, out int value) && value == pair.Value);
        }

        private static bool ValidateSharedMineAccess(out string failure)
        {
            // Sand replay, relative to the two-lane mouth of the main floor.
            Tile2i Cell(int x, int y) => new(64 + x * 4, 64 + y * 4);
            var floor = new HashSet<Tile2i> { Cell(0,0), Cell(1,0), Cell(0,1), Cell(1,1) };
            var targets = new Dictionary<Tile2i, int>
            {
                [Cell(-2,1)] = 8, [Cell(-2,2)] = 8, [Cell(-2,4)] = 10, [Cell(0,4)] = 11,
                [Cell(-3,5)] = 13, [Cell(-1,6)] = 14, [Cell(-2,7)] = 15, [Cell(-12,1)] = 99
            };
            var costs = targets.Values.Distinct().ToDictionary(id => id, id => id == 8 ? 2 : 3);
            var branches = SharedMineCorridors.Plan(2, floor, targets, costs, _ => true)
                .OfType<SharedMineCorridors.Branch>().ToArray();
            failure = "The six sand patches should share a bounded two-lane corridor. Got "
                + string.Join(" / ", branches.Select(b => string.Join(",", b.Served) + " cuts=" + b.Cuts.Count));
            if (branches.Length != 1 || !branches[0].Served.SetEquals(new[] { 8, 10, 11, 13, 14, 15 })
                || branches[0].Cuts.Count > branches[0].Budget || branches[0].Budget != 17
                || branches[0].Cuts.Any(p => floor.Contains(p) || targets.ContainsKey(p))) return false;
            failure = "The shared corridor did not carry T3 through every turn to the original mining squares.";
            var profiles = floor.Concat(targets.Keys).Concat(branches[0].Cuts)
                .ToDictionary(p => p, p => new AccessHeightProfile(0, 0, 0, 0));
            var review = new RampAccessReview(profiles, new HashSet<Tile2i> { Cell(0, 0) },
                5, _ => 1, _ => false);
            foreach (var p in profiles.Keys) review.Add(p, (_, _) => false);
            review.Enter(Cell(0, 0).AddXy(2));
            while (review.Step(_ => { })) { }
            if (targets.Any(t => review.Accessible.Contains(t.Key) != (t.Value != 99))) return false;
            failure = "Reversing the patch order changed the shared corridor.";
            var reverse = SharedMineCorridors.Plan(2, floor, targets.Reverse().ToDictionary(t => t.Key, t => t.Value),
                costs, _ => true, () => true).OfType<SharedMineCorridors.Branch>().ToArray();
            if (reverse.Length != 1 || !reverse[0].Cuts.SetEquals(branches[0].Cuts)) return false;
            failure = "A single speck, an unavailable crossing or a spent budget bought a shared route.";
            if (SharedMineCorridors.Plan(2, floor, targets, costs, _ => false).Any()
                || SharedMineCorridors.Plan(2, floor, targets, costs.ToDictionary(k => k.Key, k => 0), _ => true).Any()
                || SharedMineCorridors.Plan(2, floor, targets.Where(t => t.Value == 8 || t.Value == 99)
                    .ToDictionary(t => t.Key, t => t.Value), costs, _ => true).Any()) return false;
            failure = "A large budget must never extend a corridor across a long empty gap.";
            var distant = new Dictionary<Tile2i, int> { [Cell(5, 0)] = 1, [Cell(7, 0)] = 2 };
            if (SharedMineCorridors.Plan(1, floor, distant,
                    new Dictionary<int, int> { [1] = 100, [2] = 100 }, _ => true).Any()) return false;
            failure = "A one-lane approach should share two short crossings without widening.";
            var close = new Dictionary<Tile2i, int> { [Cell(3, 0)] = 1, [Cell(5, 0)] = 2 };
            var narrow = SharedMineCorridors.Plan(1, floor, close,
                new Dictionary<int, int> { [1] = 1, [2] = 1 }, _ => true).SingleOrDefault();
            if (narrow == null || !narrow.Cuts.SetEquals(new[] { Cell(2, 0), Cell(4, 0) })) return false;
            failure = string.Empty;
            return true;
        }

        private static bool ValidateManualRampAccess(out string failure)
        {
            // A second island and a reachable but unrelated ramp must not hide a failure.
            var mine = new Tile2i(16, 16);
            var ramp = new Tile2i(20, 16);
            var mouth = new Tile2i(24, 16);
            var island = new Tile2i(16, 32);
            var pending = new[] { mine, island };
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>
            {
                [mine] = new AccessHeightProfile(0, 0, 0, 0),
                [island] = new AccessHeightProfile(0, 0, 0, 0),
                [mouth] = new AccessHeightProfile(2, 2, 2, 2)
            };
            var reachable = new HashSet<Tile2i> { mouth, island };
            failure = "Overlapping towers must report shared work once and keep any unshared ends.";
            var west = new AccessWatch { Blocked = { new() { mine }, new() { mouth, island } } };
            var east = new AccessWatch { Blocked = { new() { mine, ramp, mouth } }, Accessible = { island } };
            var shared = MergeBlockedClusters(new List<AccessWatch> { west, east }).ToList();
            if (shared.Count != 1 || shared[0].Count != 3 ||
                !new HashSet<Tile2i>(shared[0]).SetEquals(new[] { mine, ramp, mouth })) return false;
            List<List<Tile2i>> Blocked()
            {
                var review = new RampAccessReview(profiles, reachable, 3, _ => float.NaN, _ => false);
                foreach (var p in profiles.Keys) review.Add(p, (_, _) => false);
                foreach (var p in reachable) review.Enter(p.AddXy(1));
                while (review.Step(_ => { })) { }
                return FindBlockedClusters(pending, profiles, review.Accessible);
            }
            bool Resolved() => Blocked().Count == 0;
            reachable.Remove(island);
            failure = "Every isolated square needs access, including one-cell mining traces.";
            var disconnected = Blocked();
            if (disconnected.Count != 2 || !disconnected[0].SequenceEqual(new[] { mine })
                || !disconnected[1].SequenceEqual(new[] { island })) return false;
            reachable.Add(island);
            failure = "A disconnected ramp cleared a warning.";
            if (Resolved()) return false;
            profiles[ramp] = new AccessHeightProfile(0, 2, 0, 0);
            failure = "One mismatched corner cleared a warning.";
            if (Resolved()) return false;
            profiles[ramp] = new AccessHeightProfile(0, 2, 2, 0);
            failure = "A continuous manual ramp to reachable ground left a stale warning.";
            if (!Resolved()) return false;
            // New Haven. Only one corner of the current bank is pathable.
            // The first valid finished center is one tile diagonally inward.
            var bank = new Dictionary<Tile2i, AccessHeightProfile>
            {
                [mine] = profiles[mine], [mine.AddY(4)] = new AccessHeightProfile(0, 0, 2, 2)
            };
            var lip = new RampAccessReview(bank, new HashSet<Tile2i> { mine.AddY(4) }, 3,
                _ => 3, _ => false);
            foreach (var p in bank.Keys) lip.Add(p, (_, _) => false);
            lip.Enter(mine.AddY(7));
            while (lip.Step(_ => { })) { }
            failure = "The ready lip must allow the excavator to move onto its finished ramp.";
            if (!lip.Accessible.Contains(mine)) return false;
            // A vehicle can enter and leave via different level lips. The
            // outside terrain is flat across each lip but drops off at the sides.
            var ground = new Tile2i(29, 17);
            var farSide = new Tile2i(14, 17);
            bool MatchesGround(Tile2i tile, int h2) =>
                (tile == ground && h2 == 2) || (tile == farSide && h2 == 0) || tile == new Tile2i(25, 17);
            var groundFlood = new HashSet<Tile2i> { ground };
            List<List<Tile2i>> Across()
            {
                var review = new RampAccessReview(profiles, new HashSet<Tile2i>(profiles.Keys), 3,
                    t => t.X >= 28 ? 1 : 0, _ => false);
                foreach (var p in profiles.Keys) review.Add(p, MatchesGround);
                foreach (var p in groundFlood) review.Enter(p);
                while (review.Step(t => groundFlood.Add(t))) { }
                return FindBlockedClusters(pending, profiles, review.Accessible);
            }
            failure = "An accessible ramp must extend the search across ground without hiding unrelated islands.";
            var remaining = Across();
            if (!groundFlood.Contains(farSide) || groundFlood.Contains(new Tile2i(25, 17))
                || remaining.Count != 1 || remaining[0].Single() != island) return false;
            groundFlood.Clear();
            failure = "Disconnected ramps must never establish access for each other.";
            if (Across().Count != 2 || groundFlood.Count != 0) return false;
            failure = "The connected approach and its target must count as one blocked cluster when the entrance is lost.";
            reachable.Remove(mouth);
            var joined = FindBlockedClusters(new[] { ramp, mine, mouth, island }, profiles, reachable);
            if (joined.Count != 1 || !new HashSet<Tile2i>(joined[0]).SetEquals(new[] { mine, ramp, mouth })) return false;
            reachable.Add(mouth);
            reachable.Remove(island);
            failure = "One connected island hid the remaining blocked work.";
            if (Blocked().Count != 1 || Blocked()[0].Single() != island) return false;
            profiles.Remove(island);
            reachable.Remove(mouth);
            failure = "An unreachable ramp entrance cleared a warning.";
            if (Resolved()) return false;
            reachable.Add(mouth);
            failure = "Removed work kept a stale warning.";
            if (!Resolved()) return false;

            var flat = new AccessHeightProfile(0, 0, 0, 0);
            profiles.Clear();
            for (int x = 0; x <= 20; x += 4)
            {
                profiles[mine.AddX(x)] = flat;
                if (x < 8 || x >= 16) profiles[mine.AddX(x).AddY(4)] = flat;
            }
            bool Reached(int width, bool obstacle = false)
            {
                var test = new RampAccessReview(profiles, new HashSet<Tile2i> { mine }, width,
                    _ => 2, t => obstacle && t.X == mine.X + 11);
                foreach (var p in profiles.Keys) test.Add(p, (_, _) => false);
                test.Enter(mine.AddXy(2));
                while (test.Step(_ => { })) { }
                return test.Accessible.Contains(mine.AddX(20));
            }
            failure = "A single-width neck should carry T1, but must leave the far T3 pocket blocked.";
            if (!Reached(3) || Reached(5)) return false;
            profiles[mine.AddX(8).AddY(4)] = profiles[mine.AddX(12).AddY(4)] = flat;
            failure = "A widened path must carry T3 unless an obstruction breaks its center line.";
            if (!Reached(5) || Reached(5, true)) return false;
            profiles.Remove(mine.AddX(12).AddY(4));
            failure = "Removing even one companion square must close the T3 crossing.";
            if (Reached(5)) return false;
            failure = string.Empty;
            return true;
        }
    }
}
