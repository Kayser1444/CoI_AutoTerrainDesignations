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
using Mafi.Core.PathFinding;
using Mafi.Core.Products;
using Mafi.Core.Prototypes;
using Mafi.Core.Terrain.Props;
using Mafi.Core.Terrain.Resources;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // Compare the extracted planner with the independent geometry helpers.
        internal static bool ValidateMiningExtractionFixtures(out string failure)
        {
            if (!ValidateRetainingWalls(out failure)) return false;
#if ATD_REPLAY_LAB
            if (!TerrainRegression.ValidateRetainedYield(out failure)) return false;
#endif
            if (!ValidateTowerGroundStart(out failure)) return false;
            if (!ValidateManualRampAccess(out failure)) return false;
            if (!ValidateProjectedMiningAccess(out failure)) return false;
            if (!ValidateLastMiningPoint(out failure)) return false;
            if (!ValidateWarningVehicles(out failure)) return false;
            if (!ValidateDiagonalMining(out failure)) return false;
            if (!ValidateDiagonalTurn(out failure)) return false;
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

        private static bool ValidateTowerGroundStart(out string failure)
        {
            // Reproduce the 2 x 5 docking pocket and competing open approach
            // on the same search ring as tower 31612 in the December 21 save.
            var tower = new Tile2i(874, 1345);
            var pocket = new Tile2i(878, 1341);
            var open = new Tile2i(870, 1349);
            bool Pocket(Tile2i t) => t.X >= 878 && t.X <= 879 && t.Y >= 1341 && t.Y <= 1345;
            bool West(Tile2i t) => t.X <= open.X && t.Y >= open.Y;
            bool East(Tile2i t) => t.X >= 878 && t.Y == 1349;
            bool Ground(Tile2i t) => Pocket(t) || West(t) || East(t);
            failure = "A ten-tile pocket must yield to the larger of two equally near open approaches.";
            if (TowerGroundStart.Candidates(tower, 24).First(Ground) != pocket
                || !TowerGroundStart.TryFind(tower, 24, Ground, out var start) || start != open
                || !TowerGroundStart.TryFind(tower, 48, Ground, out start, requireExit: true) || start != open)
                return false;

            failure = "Keep the original approach when it already leads out, even with a larger alternative.";
            if (!TowerGroundStart.TryFind(tower, 24, t => Ground(t) || (t.X == 878 && t.Y < 1341),
                    out start) || start != pocket) return false;
            failure = "An enclosed area must keep its own start. Diagonal contact cannot open a route.";
            if (!TowerGroundStart.TryFind(tower, 24, Pocket, out start) || start != pocket
                || !TowerGroundStart.TryFind(tower, 24, t => t == tower || (t.Y == tower.Y + 1 && t.X > tower.X),
                    out start) || start != tower + new RelTile2i(1, 1)) return false;
            failure = "The route planner needs a cardinal exit. The search must respect the local bounds.";
            if (TowerGroundStart.TryFind(tower, 24, t => t == tower, out _, requireExit: true)
                || TowerGroundStart.TryFind(tower, 24, t => t.X > tower.X + 24, out _)) return false;
            failure = string.Empty;
            return true;
        }

        private static bool ValidateProjectedMiningAccess(out string failure)
        {
            var flat = new AccessHeightProfile(0, 0, 0, 0);
            var bank = new Tile2i(16, 16);
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>();
            for (int x = 0; x < 24; x += 4)
            for (int y = 0; y < 8; y += 4)
                profiles.Add(bank + new RelTile2i(x, y), flat);

            RampAccessReview Flood(Func<Tile2i, bool> obstacle)
            {
                var test = new RampAccessReview(profiles, new HashSet<Tile2i> { bank }, 5, _ => 4, obstacle);
                foreach (var t in profiles.Keys) test.Add(t, (_, _) => false);
                test.Enter(bank.AddXy(2));
                while (test.Step(_ => { })) { }
                return test;
            }

            // A boulder crosses the center of an eight-tile-wide cut. Every
            // T3 footprint through the cut would hit at least one of its tiles.
            const uint prop = 4, building = 8;
            var rock = bank + new RelTile2i(10, 3);
            var other = rock.AddX(8);
            bool OnRock(Tile2i t) => t == rock || t == rock.AddY(1);
            bool overlap = false;
            var obstacles = new ProjectedMineObstacles(prop, 0,
                t => OnRock(t) || t == other ? prop | (overlap && t == rock ? building : 0u) : 0u,
                t => OnRock(t) ? new TerrainPropId(rock.X, rock.Y) : new TerrainPropId(other.X, other.Y),
                _ => null);
            failure = "A blocking prop with no unfinished mining sample must stay in the projected footprint.";
            if (Flood(obstacles.Blocks).Accessible.Contains(bank.AddX(12))) return false;
            obstacles.AddCut(rock.AddY(1), new HeightTilesF(0));
            failure = "Mining one sample removes the entire boulder, leaving unrelated props in place.";
            if (obstacles.Blocks(rock) || !obstacles.Blocks(other)
                || !Flood(obstacles.Blocks).Accessible.Contains(bank.AddX(12))) return false;
            overlap = true;
            failure = "Removing a prop cannot clear overlapping building flags.";
            if (!obstacles.Blocks(rock) || Flood(obstacles.Blocks).Accessible.Contains(bank.AddX(12))) return false;

            // The trunk sits on a slope from +2 to +1. One quarter of
            // a level leaves it standing, half a level topples it.
            const uint tree = 16;
            var planted = new HeightTilesF(2);
            var low = new HeightTilesF(1);
            overlap = false;
            var trees = new ProjectedMineObstacles(0, tree,
                t => t == rock || t == other ? tree | (overlap ? building : 0u) : 0u,
                _ => null, t => t == rock ? planted : (HeightTilesF?)null);
            trees.AddCut(rock.AddY(1), low);
            trees.AddCut(rock, planted.Lerp(low, 1, 4));
            trees.AddCut(other, low);
            failure = "A shallow or neighboring cut, or missing tree data, cannot clear a standing tree.";
            if (!trees.Blocks(rock) || !trees.Blocks(other)
                || Flood(trees.Blocks).Accessible.Contains(bank.AddX(12))) return false;
            trees.AddCut(rock, planted.Lerp(low, 2, 4));
            failure = "The exact vanilla tree collapse threshold must open the projected T3 route.";
            if (trees.Blocks(rock) || !Flood(trees.Blocks).Accessible.Contains(bank.AddX(12))) return false;
            overlap = true;
            failure = "A falling tree cannot clear another obstacle in the same footprint.";
            if (!trees.Blocks(rock) || Flood(trees.Blocks).Accessible.Contains(bank.AddX(12))) return false;

            // Only the near lip is ready. A single square
            // projects out of a wide floor and cannot hold a T3 center.
            var tip = bank + new RelTile2i(12, 8);
            var beyond = tip.AddY(4);
            profiles.Add(tip, flat);
            profiles.Add(beyond, flat);
            const uint all = (1u << 25) - 1;
            var empty = new HashSet<Tile2i>();
            var edge = Flood(_ => false);
            failure = "The one-square tip must require side digging and cannot carry T3 traffic.";
            if (edge.Accessible.Contains(tip)) return false;
            edge.CheckDigReach(tip, all, 9, empty);
            edge.CheckDigReach(beyond, all, 9, empty);
            if (!edge.Accessible.Contains(tip) || edge.Accessible.Contains(beyond) || edge.Step(_ => { })) return false;
            profiles[tip] = new AccessHeightProfile(2, 2, 2, 2);
            var mismatch = Flood(_ => false);
            failure = "Neither the ground above buried work nor a mismatched edge can supply future access.";
            mismatch.CheckDigReach(tip, all, 9, new HashSet<Tile2i> { tip });
            if (mismatch.Accessible.Contains(tip)) return false;

            var ground = new HashSet<Tile2i> { bank.AddX(-5) };
            const uint near = 1u, far = 1u << 4, diagonal = 1u << 24;
            bool FromSide(uint remaining, int reach, bool wall = false)
            {
                var test = new RampAccessReview(profiles, new HashSet<Tile2i> { bank }, 5,
                    _ => 0, t => wall && t.X == bank.X - 2,
                    new LiveMiningGoals(_ => (5, false), _ => 0, _ => true));
                test.CheckDigReach(bank, remaining, reach, ground);
                return test.Accessible.Contains(bank);
            }
            failure = "Every unfinished mining point must be in circular bucket range without a permanent barrier.";
            if (!FromSide(near, 5) || FromSide(near | far, 5) || !FromSide(near | far, 9)
                || FromSide(far | diagonal, 9) || FromSide(near, 9, wall: true) || FromSide(0, 9)) return false;
            failure = "Different reachable stands may cover different unfinished points of the same cut.";
            ground.Add(bank.AddX(9));
            if (!FromSide(near | far, 5)) return false;
            failure = string.Empty;
            return true;
        }

        private static bool ValidateLastMiningPoint(out string failure)
        {
            // Tower 14419 after the late widening. The shovel clipped this
            // sample while targeting a neighbor. It now needs its own job.
            var origin = new Tile2i(1452, 1812);
            var profiles = new Dictionary<Tile2i, AccessHeightProfile> { [origin] = new(-6, -4, -4, -4) };
            const uint remaining = 1u << 23; // (1455, 1816)
            var upper = new Tile2i(1460, 1809);
            var lower = new Tile2i(1453, 1813);
            var bank = new HashSet<Tile2i> { upper, new(1449, 1809) };
            bool Reached(float height, bool clear = true, bool ocean = false)
            {
                var goals = new LiveMiningGoals(_ => (4, ocean), _ => height, _ => clear);
                var test = new RampAccessReview(profiles, new() { origin }, 5, _ => 1, _ => false, goals);
                test.Add(origin, (_, _) => false);
                test.CheckDigReach(origin, remaining, 9, bank);
                return FindBlockedClusters(profiles.Keys, profiles, test.Accessible).Count == 0;
            }

            failure = "A T3 cannot finish (1455, 1816) from the upper bank at +1.";
            if (Reached(1)) return false;
            failure = "A stand inside bucket range must be a vanilla navigation goal.";
            if (Reached(-2)) return false;
            bank.Add(new Tile2i(1464, 1816));
            failure = "The maximum-radius retry still needs an eligible surface and full vehicle clearance.";
            if (Reached(1) || !Reached(-2) || Reached(-2, clear: false)) return false;
            failure = "Ocean work skips the dry height filter but still requires clearance.";
            if (!Reached(1, ocean: true) || Reached(1, clear: false, ocean: true)) return false;
            bank.Clear();
            bank.Add(lower);
            failure = "Dry T3 goals for the -3 to -2 cut must be strictly between -5 and 0.";
            if (Reached(-5) || Reached(0) || !Reached(-4.75f) || !Reached(-0.25f)) return false;
            failure = "The reachable T3 position on the widened tip must clear the warning.";
            if (!Reached(-2.5625f) || Reached(-2.5625f, clear: false)) return false;
            failure = string.Empty;
            return true;
        }

        private static bool ValidateWarningVehicles(out string failure)
        {
            VehiclePathFindingParams Vehicle(int width) => new(new RelTile1i(width),
                SteepnessPathability.SlightSlopeAllowed, HeightClearancePathability.Require4TilesClearance,
                Percent.Hundred, Mafi.Core.Roads.RoadLaneType.MaskAllowAll);
            var t2 = Vehicle(3);
            var t3 = Vehicle(5);
            var watch = new AccessWatch();
            var flat = new AccessHeightProfile(-38, -38, -38, -38);
            var mouth = new Tile2i(1096, 740);
            var tip = mouth.AddY(-4);
            var last = tip.AddY(-4);
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>
            {
                [mouth] = flat, [mouth.AddX(4)] = flat, [mouth.AddY(4)] = flat, [mouth.AddXy(4)] = flat,
                [tip] = new(-36, -36, -38, -38), [last] = new(-34, -34, -36, -36)
            };
            const uint all = (1u << 25) - 1;
            var digs = new Dictionary<Tile2i, uint> { [tip] = all, [last] = all };
            bool ReachesEnd()
            {
                foreach (var (vehicle, _, reach) in WarningVehicles(watch, () => (t3, 4, 9)))
                {
                    var test = new RampAccessReview(profiles, new HashSet<Tile2i> { mouth },
                        GetVehicleClearance(vehicle), _ => 30, _ => false);
                    foreach (var origin in profiles.Keys) test.Add(origin, (_, _) => false);
                    test.Enter(mouth.AddXy(2));
                    while (test.Step(_ => { })) { }
                    var bank = new MiningBankAccess(GetVehicleClearance(vehicle), _ => 30,
                        new MiningCutProjection((_, _) => null, 1f), _ => false);
                    foreach (var _ in test.CheckMiningAccess(digs, reach, new HashSet<Tile2i>(), bank, _ => true)) { }
                    if (test.Accessible.Contains(last)) return true;
                }
                return false;
            }

            failure = "An unassigned tower must retain its planned T3 fallback or remain quiet without a vehicle.";
            if (ReachesEnd() || WarningVehicles(watch, () => null).Count != 0) return false;
            watch.Assigned.Add((t2, 3, 7));
            watch.Assigned.Add((t2, 3, 7));
            failure = "Assigned T2 clearance and bucket range must override the configured T3 for warnings.";
            if (WarningVehicles(watch, () => throw new InvalidOperationException()).Single() != (t2, 3, 7)
                || !ReachesEnd()) return false;
            watch.Assigned.Add((t3, 4, 9));
            failure = "A mixed fleet must preserve both real width and range pairs.";
            if (WarningVehicles(watch, () => null).Count != 2 || !ReachesEnd()) return false;
            watch.Assigned.Remove((t2, 3, 7));
            failure = "Tower 31793 needs a warning for the second square of the narrow T3 spur until widened.";
            if (ReachesEnd()) return false;
            profiles.Add(tip.AddX(4), profiles[tip]);
            if (!ReachesEnd()) return false;
            failure = string.Empty;
            return true;
        }

        private static bool ValidateDiagonalMining(out string failure)
        {
            // Northern end of tower 14419. Each cut exposes one matching
            // corner of the next. The order of the designations is reversed.
            var start = new Tile2i(1432, 1796);
            var a = start.AddXy(4);
            var b = a.AddXy(4);
            var c = b.AddXy(4);
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>
            {
                [start] = new(-4, -4, -4, -2), [a] = new(-4, -4, -4, -4),
                [b] = new(-4, -2, -2, -2), [c] = new(-2, -2, -2, -2)
            };
            const uint all = (1u << 25) - 1;
            var digs = new Dictionary<Tile2i, uint> { [c] = all, [b] = all, [a] = all, [start] = all };
            var bank = new HashSet<Tile2i>();
            for (int d = 6; d <= 24; d++)
            {
                bank.Add(a.AddX(d).AddY(1));
                bank.Add(b.AddX(d).AddY(1));
                bank.Add(c.AddX(2).AddY(d));
            }
            RampAccessReview Run(bool seed = true, int reach = 7, bool wall = false, bool ocean = false,
                float height = -0.5f, float slope = 1.5f, bool retained = false, Tile2i? from = null)
            {
                var source = from ?? start;
                var test = new RampAccessReview(profiles, new HashSet<Tile2i> { source },
                    3, _ => height, t => wall && t == a.AddX(4).AddY(1));
                var approach = new MiningBankAccess(3, _ => height,
                    new MiningCutProjection((_, _) => null, slope), t => retained && t.X == a.X + 5);
                foreach (var origin in profiles.Keys) test.Add(origin, (_, _) => false);
                if (seed) test.Enter(source.AddXy(2));
                while (test.Step(_ => { })) { }
                foreach (var _ in test.CheckMiningAccess(digs, reach, bank, approach, t => !ocean || t != b)) { }
                return test;
            }

            failure = "Matching mining corners can unlock successive cuts without opening a driving route.";
            var reached = Run();
            if (!reached.Accessible.SetEquals(profiles.Keys) || reached.Step(_ => { })) return false;
            failure = "A disconnected chain, a short bucket, a wall or a submerged cut must stop progression.";
            if (Run(seed: false).Accessible.Contains(c) || Run(reach: 5).Accessible.Contains(a)
                || Run(wall: true).Accessible.Contains(a) || Run(ocean: true).Accessible.Contains(c)) return false;
            failure = "A mismatched corner or a square that still requires dumping cannot advance the chain.";
            profiles[b] = new(-3, -2, -2, -2);
            if (Run().Accessible.Contains(b)) return false;
            profiles[b] = new(-4, -2, -2, -2);
            digs.Remove(b);
            if (Run().Accessible.Contains(c)) return false;
            digs[b] = all;
            failure = "A stable stand cut off from the outer bank cannot finish the job.";
            bank.Remove(a.AddX(9).AddY(1));
            if (Run().Accessible.Contains(a)) return false;
            bank.Add(a.AddX(9).AddY(1));
            failure = "The first two deep cuts must lose access when the bank slumps, even with bucket range.";
            if (Run(height: 1, slope: 0.75f).Accessible.Contains(a)
                || Run(height: 1, slope: 0.75f, from: a).Accessible.Contains(b)) return false;
            failure = "Once the preceding cut is reached, a surviving far bank must allow the last diagonal.";
            for (int x = 0; x <= 4; x++) bank.Add(c.AddX(x).AddY(7));
            if (!Run(height: 1, slope: 0.75f, from: b).Accessible.Contains(c)) return false;
            profiles.Remove(b);
            digs.Remove(b);
            failure = "Retained vertices must stop the slide before it takes out the approach.";
            if (Run(height: 1, slope: 0.75f).Accessible.Contains(a)
                || !Run(height: 1, slope: 0.75f, retained: true).Accessible.Contains(a)) return false;
            // A second cut alongside the route destroys its middle, while
            // the stand nearest A and the outer end are both still flat.
            var adjacent = a.AddX(8).AddY(4);
            profiles.Add(adjacent, new(-8, -8, -8, -8));
            digs.Add(adjacent, all);
            failure = "A neighbouring excavation can sever the route without changing the stand.";
            if (Run().Accessible.Contains(a)) return false;
            digs[adjacent] = 0;
            failure = "A finished neighbour must not start a fresh collapse.";
            if (!Run().Accessible.Contains(a)) return false;
            bank.Remove(a.AddX(6).AddY(1));
            bank.Add(a.AddXy(2));
            failure = "Ground directly over a future cut must never substitute for a reachable bank.";
            if (Run().Accessible.Contains(a)) return false;
            failure = string.Empty;
            return true;
        }

        private static bool ValidateDiagonalTurn(out string failure)
        {
            // December 23, tower 14419. Preserve the corner elevations of
            // the deep turn and simplify the surrounding bank to level +1.
            var start = new Tile2i(1436, 1792);
            var flat = new AccessHeightProfile(-8, -8, -8, -8);
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>
            {
                [start] = flat, [new(1440, 1792)] = flat,
                [new(1436, 1796)] = flat, [new(1440, 1796)] = flat,
                [new(1436, 1800)] = new(-8, -8, -6, -6), [new(1440, 1800)] = new(-8, -8, -8, -6),
                [new(1444, 1800)] = flat, [new(1448, 1800)] = flat,
                [new(1440, 1804)] = new(-6, -8, -6, -4), [new(1444, 1804)] = new(-8, -8, -8, -6),
                [new(1448, 1804)] = flat, [new(1444, 1808)] = new(-6, -8, -6, -4),
                [new(1448, 1808)] = new(-8, -8, -6, -6), [new(1448, 1812)] = new(-6, -6, -4, -4),
                [new(1452, 1812)] = new(-6, -4, -4, -4)
            };
            var ground = new HashSet<Tile2i>();
            for (int y = 1780; y <= 1832; y++)
            for (int x = 1424; x <= 1472; x++)
                ground.Add(new Tile2i(x, y));
            List<List<Tile2i>> Review()
            {
                var test = new RampAccessReview(profiles, new() { start }, 5, _ => 1, _ => false);
                foreach (var origin in profiles.Keys) test.Add(origin, (_, _) => false);
                test.Enter(start.AddXy(2));
                while (test.Step(_ => { })) { }
                var bank = new MiningBankAccess(5, _ => 1, new MiningCutProjection((_, _) => null, 0.66f), _ => false);
                var digs = profiles.Keys.ToDictionary(t => t, _ => (1u << 25) - 1);
                foreach (var _ in test.CheckMiningAccess(digs, 9, ground, bank, _ => true)) { }
                return FindBlockedClusters(profiles.Keys, profiles, test.Accessible);
            }

            var blocked = Review();
            failure = "The T3 cannot use a diagonal turn to cover the seven squares beyond the pinch point.";
            if (blocked.Count != 1 || blocked[0].Count != 7 || !blocked[0].Contains(new Tile2i(1448, 1800))
                || !blocked[0].Contains(new Tile2i(1452, 1812))) return false;
            var widening = new Tile2i(1444, 1796);
            profiles.Add(widening, flat);
            failure = "One extra flat square must open the T3 turn and clear the whole group.";
            if (Review().Count != 0) return false;
            profiles.Remove(widening);

            // Repeat the repairs after the T3 has stalled at 24/25. Keep
            // tower 31793 as an independent warning in the combined alert.
            var approach = new Tile2i(1452, 1808);
            var last = new Tile2i(1452, 1812);
            var near = new Tile2i(1449, 1809);
            var stand = new Tile2i(1453, 1813);
            var upper = new Tile2i(1464, 1816);
            var connected = new HashSet<Tile2i> { near, upper };
            const uint lastPoint = 1u << 23;
            var pending = new Dictionary<Tile2i, uint> { [last] = lastPoint };
            var spur = new Tile2i(1096, 732);
            var tower31793 = new AccessWatch { Blocked = { new() { spur } } };
            var tower14419 = new AccessWatch();
            bool lowerClear = false;
            bool AlertsMatch(params Tile2i[] expected)
            {
                var goals = new LiveMiningGoals(_ => (4, false), t => t == upper ? 1 : -2.5f,
                    t => t != stand || lowerClear);
                var test = new RampAccessReview(profiles, new(profiles.Keys), 5, _ => 1, _ => false,
                    goals, new(pending.Keys));
                foreach (var origin in profiles.Keys) test.Add(origin, (_, _) => false);
                foreach (var tile in connected) test.Enter(tile);
                while (test.Step(_ => { })) { }
                var bank = new MiningBankAccess(5, _ => 1, new MiningCutProjection((_, _) => null, 0.66f), _ => false);
                foreach (var _ in test.CheckMiningAccess(pending, 9, connected, bank, _ => true)) { }
                tower14419.Blocked = FindBlockedClusters(pending.Keys, profiles, test.Accessible);
                tower14419.Accessible = new(pending.Keys.Where(test.Accessible.Contains));
                var alerts = MergeBlockedClusters(new() { tower14419, tower31793 }).ToList();
                return alerts.Count == expected.Length && alerts.All(a => a.Count == 1)
                    && new HashSet<Tile2i>(alerts.Select(a => a[0])).SetEquals(expected);
            }
            failure = "Widening the upper turn after the stall cannot restore the last T3 goal.";
            if (!AlertsMatch(spur, last)) return false;
            profiles.Add(widening, flat);
            if (!AlertsMatch(spur, last)) return false;

            // A projected approach may still open the turn. Once finished,
            // its two patches touch only at a corner on the live surface.
            profiles.Add(approach, new(-8, -6, -4, -6));
            pending[approach] = 1u;
            failure = "The pending approach can still open the turn. Only tower 31793 should warn.";
            if (!AlertsMatch(spur)) return false;
            pending.Remove(approach);
            failure = "The completed turn cannot project T3 access across a corner to the last mining point.";
            if (!AlertsMatch(spur, last)) return false;
            profiles.Add(new Tile2i(1452, 1804), new(-8, -6, -6, -8));
            connected.Add(stand);
            failure = "The lower patch needs full T3 clearance to clear only tower 14419.";
            if (!AlertsMatch(spur, last)) return false;
            lowerClear = true;
            if (!AlertsMatch(spur)) return false;
            pending.Clear();
            connected.Remove(stand);
            failure = "Completed work must stay quiet until a slide reopens the stranded point.";
            if (!AlertsMatch(spur)) return false;
            pending[last] = lastPoint;
            if (!AlertsMatch(spur, last)) return false;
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
