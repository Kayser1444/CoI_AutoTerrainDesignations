#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using AutoTerrainDesignations.Access.V2;
using AutoTerrainDesignations.Access.Worker;
using AutoTerrainDesignations.Mining;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Access;

/// <summary>A bounded live terrain sample. Only inputs cross the replay boundary.
/// The zone, quality threshold, depth cap and destination are supplied by the test.</summary>
internal sealed partial class TerrainRegression
{
    internal const int Radius = 96;
    private const string Format = "ATD_TERRAIN_2";
    private readonly int m_x, m_y;
    private readonly Tile2i m_size;
    private readonly float m_dumpSlope, m_mineSlope;
    internal readonly Dictionary<Tile2i, CapturedTerrainColumn> Columns = new();
    internal readonly HashSet<Tile2i> Buildings = new(), Small = new(), Large = new();

    internal TerrainRegression(int x, int y, Tile2i size, float dump, float mine)
    { m_x = x; m_y = y; m_size = size; m_dumpSlope = dump; m_mineSlope = mine; }

    internal IEnumerable<Tile2i> Tiles()
    {
        for (int y = m_y - Radius; y <= m_y + Radius; y++)
        for (int x = m_x - Radius; x <= m_x + Radius; x++)
            yield return new Tile2i(x, y);
    }

    // Row-major, fixed extent. Keep cumulative depth and thickness independently,
    // just as the game's planning capture does. Never replace an accepted input.
    internal string Save(string path)
    {
        if (File.Exists(path)) throw new IOException("Terrain snapshot already exists: " + path);
        using (var file = new FileStream(path + ".partial", FileMode.CreateNew, FileAccess.Write))
            Write(file);
        File.Move(path + ".partial", path);
        return $"columns={Columns.Count} small={Small.Count} large={Large.Count}";
    }

    private void Write(Stream stream)
    {
        using (var gzip = new GZipStream(stream, CompressionLevel.Fastest, leaveOpen: true))
        using (var w = new BinaryWriter(gzip))
        {
            w.Write(Format);
            w.Write(m_x); w.Write(m_y); w.Write(m_size.X); w.Write(m_size.Y);
            w.Write(m_dumpSlope); w.Write(m_mineSlope);
            foreach (var t in Tiles())
            {
                var c = Columns[t];
                w.Write(Buildings.Contains(t)); w.Write(Small.Contains(t)); w.Write(Large.Contains(t));
                w.Write(c.SurfaceHeight); w.Write(c.IsOcean); w.Write(c.IsRetained); w.Write(c.LayerCount);
                for (int i = 0; i < c.LayerCount; i++)
                {
                    var l = c.LayerAt(i);
                    w.Write(l.MaterialId); w.Write(l.ProductId);
                    w.Write(l.Top); w.Write(l.Bottom); w.Write(l.Thickness);
                    w.Write(l.ResourceDepth); w.Write(l.Slope); w.Write(l.IsBedrock);
                }
            }
        }
    }

    private static TerrainRegression Read(Stream stream)
    {
        using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var r = new BinaryReader(gzip);
        string format = r.ReadString();
        if (format != Format && format != "ATD_TERRAIN_1") throw new InvalidDataException("Unknown terrain format.");
        var facts = new TerrainRegression(r.ReadInt32(), r.ReadInt32(), new Tile2i(r.ReadInt32(), r.ReadInt32()),
            r.ReadSingle(), r.ReadSingle());
        foreach (var t in facts.Tiles())
        {
            if (r.ReadBoolean()) facts.Buildings.Add(t);
            if (r.ReadBoolean()) facts.Small.Add(t);
            if (r.ReadBoolean()) facts.Large.Add(t);
            float surface = r.ReadSingle();
            bool ocean = r.ReadBoolean();
            bool retained = format == Format && r.ReadBoolean();
            int count = r.ReadInt32();
            if (count < 0 || count > 4096) throw new InvalidDataException("Invalid layer count.");
            var layers = new CapturedTerrainLayer[count];
            for (int i = 0; i < count; i++)
                layers[i] = new CapturedTerrainLayer(r.ReadString(), r.ReadString(), r.ReadSingle(),
                    r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean());
            facts.Columns.Add(t, new CapturedTerrainColumn(surface, ocean, layers, retained));
        }
        if (gzip.ReadByte() != -1) throw new InvalidDataException("Trailing terrain data.");
        return facts;
    }

    internal static string Replay(string path, string recipe)
    {
        TerrainRegression facts;
        using (var file = File.OpenRead(path)) facts = Read(file);
        // Reuse the captured ground and destination with a wider scan and an AUTO
        // mega excavator. A narrow mine corridor left no valid two-lane exit.
        if (recipe.StartsWith("nh-iron,", StringComparison.Ordinal))
            facts.Evaluate("nh-iron-auto,Product_IronOre,1464,1768,64,30,4,2,1388,1768", minElevation: 0);
        string route = facts.Evaluate(recipe);
        return route + Environment.NewLine + string.Join(Environment.NewLine, facts.YieldRows(recipe));
    }

    private static Tile2i[] Square(int centerX, int centerY, int size)
    {
        var origins = new List<Tile2i>();
        for (int y = -size / 2; y < size / 2; y += 4)
        for (int x = -size / 2; x < size / 2; x += 4)
            origins.Add(new Tile2i(centerX + x, centerY + y));
        return origins.ToArray();
    }

    internal string Evaluate(string recipe, int? minElevation = null)
    {
        var row = recipe.Split(',');
        if (row.Length != 10) throw new InvalidDataException("Expected ten terrain recipe fields.");
        int Number(int index) => int.Parse(row[index], CultureInfo.InvariantCulture);
        int side = Number(4), depth = Number(5), quality = Number(6), width = Number(7);
        if (Number(2) != m_x || Number(3) != m_y || side is < 8 or > 96 || side % 8 != 0
            || depth is < 1 or > 60 || quality is < 0 or > 4 || width is not (1 or 2))
            throw new InvalidDataException("Invalid zone or mismatched terrain.");
        Tile2i[] Zone(int size) => Square(m_x, m_y, size);
        var zone = Zone(side);
        var products = new[] { row[1] };
        int vehicleWidth = 2 * width + 1;
        MiningPlan Plan(int strength, MiningStage stage = MiningStage.Complete)
        {
            var policy = AutoDepthDesignation.RegressionPolicy(depth, quality, m_dumpSlope, m_mineSlope,
                strength, minElevation, vehicleWidth);
            if (policy.CorridorClearance != width)
                throw new InvalidDataException($"{row[0]}: AUTO mine clearance {policy.CorridorClearance} " +
                    $"does not match the {width}-lane route.");
            return MiningPlanner.Execute(new MiningRequest(zone, products, policy, m_size, Columns, Buildings), stage);
        }
        var mine = Plan(5);
        if (mine.Outcome != "Planned" || mine.Depths.Count == 0)
            throw new InvalidDataException("Mining failed: " + mine.Outcome);

        // A flat floor can still have the expected footprint, maximum cut and a valid ramp.
        // Sample the final shared corners from the deep end through the slope to the rim.
        if (row[0] == "nh-iron")
            CheckContour(new(-12, -12), new(-8, 0), new(-8, 12), minimumRise: 4, floor: -4);
        if (row[0] == "ys-coal")
            CheckContour(new(16, -8), new(0, 0), new(-16, 16), minimumRise: 11, floor: 35);
        if (row[0] == "ys-copper")
        {
            CheckRecovery(zone, depth, 0, mine, 400, 0);
            CheckRecovery(Zone(96), depth, 0, null, 9000, 0);
            CheckRecovery(Zone(96), depth, 2, null, 2900, 9);
        }
        if (row[0] == "nh-sand")
        {
            CheckRecovery(Zone(96), 15, 0, null, 700, 0);
            CheckRecovery(Zone(96), 15, 2, null, 200, 1);
        }
        if (row[0] == "nh-uranium")
        {
            CheckRecovery(Zone(96), 14, 0, null, 750, 0);
            // The shallow uranium traces and the buried deposit are separated
            // by bedrock across this entire 4x4 square.
            var origin = new Tile2i(2160, 2380);
            CheckBuried(origin, "Product_UraniumOre", 14, 23);
            CheckBuried(origin, "Product_UraniumOre", 40, -16);
            CheckBuried(origin, "Product_Coal", 14, null);
            CheckBuried(origin, "Product_Coal", 40, -16);
        }
        if (row[0] == "dt-quartz")
        {
            CheckBuried(new Tile2i(644, 1184), "Product_Quartz", 40, 28);
            CheckBuried(new Tile2i(644, 1184), "Product_Quartz", 60, -15);
        }
        if (row[0] == "nh-iron")
        {
            CheckRecovery(Zone(96), 20, 0, null, 3900, 0);
            CheckMaterial("Product_Dirt", 0, 256);
            CheckMaterial("Product_Dirt", 2, 104);
            CheckMaterial("Product_Rock", 0, 252);
            CheckMaterial("Product_Rock", 2, 78);
        }

        void CheckBuried(Tile2i origin, string product, int layers, int? expectedFloor)
        {
            var policy = AutoDepthDesignation.RegressionPolicy(layers, 0, m_dumpSlope, m_mineSlope, 0, null, 3);
            var request = new MiningRequest(new[] { origin }, new[] { product }, policy, m_size, Columns, Buildings);
            var body = MiningPlanner.Execute(request, MiningStage.Body);
            int? floor = body.Depths.TryGetValue(origin, out int h) ? h : null;
            if (floor != expectedFloor)
                throw new InvalidDataException($"{product} at {origin}, {layers} layers: expected floor " +
                    $"{expectedFloor?.ToString() ?? "none"}, got {floor?.ToString() ?? "none"}.");
        }

        void CheckMaterial(string product, int level, int expected)
        {
            var policy = AutoDepthDesignation.RegressionPolicy(20, level, m_dumpSlope, m_mineSlope, 5, null, 3);
            var request = new MiningRequest(Zone(64), new[] { product }, policy, m_size, Columns, Buildings);
            var result = MiningPlanner.Execute(request);
            if (result.Depths.Count != expected)
                throw new InvalidDataException($"{product} quality {level} expected {expected} squares, got {result.Depths.Count}.");
            if (!request.IsRockScan) return;
            foreach (var o in result.Depths.Keys)
            for (int y = 0; y <= 4; y++)
            for (int x = 0; x <= 4; x++)
            {
                var t = o + new RelTile2i(x, y);
                var column = Columns[t];
                if (!column.TryGetBedrockTop(out float top) || MiningSafety.Height(result, o, x, y) < top)
                    throw new InvalidDataException($"Rock floor crosses bedrock at {t}.");
            }
        }

        void CheckRecovery(Tile2i[] area, int layers, int level, MiningPlan? result,
            double minimumSaving, double maximumLoss)
        {
            string label = $"{row[0]} quality {level}";
            var policy = AutoDepthDesignation.RegressionPolicy(layers, level, m_dumpSlope, m_mineSlope,
                5, minElevation, vehicleWidth);
            var request = new MiningRequest(area, products, policy, m_size, Columns, Buildings);
            var baseline = MiningPlanner.Execute(request, MiningStage.BeforeContour);
            result ??= MiningPlanner.Execute(request);
            // Mimic the in-game capture coroutine starting with just the tower area.
            var captured = area.SelectMany(MiningPlanner.Cells).ToDictionary(t => t, t => Columns[t]);
            var staged = new MiningRequest(area, products, policy, m_size, captured, Buildings);
            var stage = MiningStage.Body;
            while (true)
            {
                var plan = MiningPlanner.Execute(staged.Seal(), stage);
                var facts = MiningPlanner.NextCapture(staged, stage, plan);
                if (facts == null)
                {
                    if (!MiningFixtures.HaveSameGeometry(plan, result))
                        throw new InvalidDataException($"{label} staged and complete contours differ.");
                    break;
                }
                int before = captured.Count;
                foreach (var tile in facts) captured[tile] = Columns[tile];
                if (stage != MiningStage.Body && captured.Count == before)
                    throw new InvalidDataException($"{label} staged capture made no progress.");
                stage = MiningStage.SafetyCoverage;
            }
            var removed = baseline.Depths.Keys.Where(t => !result.Depths.ContainsKey(t)).ToArray();
            if (removed.Length == 0 || result.Depths.Count + removed.Length != baseline.Depths.Count ||
                result.Corners.Any(p => !baseline.Corners.TryGetValue(p.Key, out int h) || h != p.Value))
                throw new InvalidDataException($"{label} did not trim the original footprint cleanly.");

            // Measure the entire change against a fresh untrimmed projection.
            // Resetting the budgets after each square would fail this check.
            foreach (float factor in new[] { 1f, 1.25f })
            {
                var copy = new Mafi.Collections.Dict<Tile2i, int>();
                foreach (var pair in baseline.Depths) copy.Add(pair.Key, pair.Value);
                var comparison = new MiningContourProjection(request,
                    new MiningPlan(copy, baseline.Corners, baseline.Outcome), baseline.Depths.Keys.ToArray(),
                    new HashSet<string>(products), factor, new HashSet<Tile2i>(), () => { });
                if (!comparison.Initialize()) throw new InvalidDataException($"{label} bank was outside capture.");
                foreach (var o in removed)
                {
                    copy.Remove(o);
                    comparison.SetRemoved(o, true);
                }
                if (!comparison.Evaluate() || comparison.AdditionalLoss > maximumLoss ||
                    comparison.Savings < minimumSaving)
                    throw new InvalidDataException($"{label} slope {factor} " +
                        $"lost {comparison.AdditionalLoss} target material and avoided {comparison.Savings} waste.");
            }
        }

        void CheckContour(RelTile2i deep, RelTile2i middle, RelTile2i rim, int minimumRise, int floor)
        {
            var center = new Tile2i(m_x, m_y);
            // A deeper floor can bring an extra rim cell into collapse range.
            // Test the flattening footprint before that independent decision.
            var baseline = Plan(5, MiningStage.BeforeContour);
            var footprint = new HashSet<Tile2i>(baseline.Depths.Keys);
            // Check the actual route input first, before running additional scans.
            foreach (int strength in new[] { 5, 0, 1, 2, 3, 4, 6, 7, 8, 9, 10 })
            {
                var plan = strength == 5 ? baseline : Plan(strength, MiningStage.BeforeContour);
                string label = $"{row[0]} bottom flattening {strength}";
                if (plan.Outcome != "Planned" || !footprint.SetEquals(plan.Depths.Keys)
                    || plan.Corners.Count != baseline.Corners.Count)
                    throw new InvalidDataException($"{label} changed the mine footprint.");
                var trimmed = strength == 5 ? mine : Plan(strength);
                if (trimmed.Depths.Count == 0 || !footprint.IsSupersetOf(trimmed.Depths.Keys)
                    || trimmed.Corners.Any(p => !plan.Corners.TryGetValue(p.Key, out int h) || h != p.Value))
                    throw new InvalidDataException($"{label} contour pass changed the retained floor.");
                if (strength == 10)
                {
                    if (plan.Corners.Values.Any(h => h != floor))
                        throw new InvalidDataException($"{label} must level all corners at {floor}.");
                    continue;
                }
                int low = plan.Corners[center + deep];
                int mid = plan.Corners[center + middle];
                int high = plan.Corners[center + rim];
                if (mid <= low || mid >= high || high - low < minimumRise)
                    throw new InvalidDataException($"{label} expected a rise of at least {minimumRise} " +
                        $"through three ordered corners, got {low}, {mid}, {high}.");
            }
        }

        var profiles = new Dictionary<Tile2i, AccessHeightProfile>();
        foreach (var pair in mine.Depths)
        {
            var t = pair.Key;
            int Height(int dx, int dy) => 2 * mine.Corners[t + new RelTile2i(dx, dy)];
            profiles.Add(t, new AccessHeightProfile(Height(0, 0), Height(4, 0), Height(4, 4), Height(0, 4)));
        }
        var goal = new Tile2i(Number(8), Number(9));
        var ground = width == 1 ? Small : Large;
        if (!ground.Contains(goal) || profiles.ContainsKey(new Tile2i(goal.X & -4, goal.Y & -4)))
            throw new InvalidDataException($"Destination {goal} not on accessible ground.");
        var heights = Columns.ToDictionary(p => p.Key, p => p.Value.SurfaceHeight);
        var ocean = new HashSet<Tile2i>(Columns.Where(p => p.Value.IsOcean).Select(p => p.Key));
        var half = heights.ToDictionary(p => p.Key, p => (int)Math.Round(p.Value * 2));
        var centers = new Dictionary<Tile2i, int>();
        var min = new Tile2i(m_x - Radius, m_y - Radius);
        var max = new Tile2i(m_x + Radius, m_y + Radius);
        for (int y = min.Y; y < max.Y; y += 4)
        for (int x = min.X; x < max.X; x += 4)
            centers.Add(new Tile2i(x, y), half[new Tile2i(x + 2, y + 2)]);
        if (!AccessUsefulHeightEnvelope.TryCreate(heights, ocean, profiles, out var envelope, out var reason))
            throw new InvalidDataException(reason);
        var goals = new[] { goal };
        var snapshot = new AccessSearchSnapshot(min, max, goal,
            Math.Min(half.Values.Min(), 2 * mine.Corners.Values.Min()) - 2, half.Values.Max() + 2,
            true, true, true, 1, 1, half, centers, profiles, profiles.Keys,
            ground.Where(t => !profiles.ContainsKey(new Tile2i(t.X & -4, t.Y & -4))),
            goals, Buildings, ocean, Array.Empty<AccessDurabilityCorner>(),
            preciseTerrainHeights: heights, terrainColumns: Columns.ToDictionary(p => p.Key, p => p.Value.ToAccessColumn()),
            physicalTerrainMin: Tile2i.Zero, physicalTerrainMax: m_size + new RelTile2i(-1, -1),
            dumpingMaterialSlope: m_dumpSlope, fallbackMiningSlope: m_mineSlope,
            rayMiningDesignationOrigins: profiles.Keys, rayLevelingDesignationOrigins: Array.Empty<Tile2i>(),
            vehicleClearanceRadius: width, vehicleWidth: vehicleWidth, usefulHeightEnvelope: envelope,
            terrainPathableWithoutBlockers: ground, policy: AccessSearchPolicySnapshot.MiningExperiment(1));
        var access = new AccessPathRequest(row[0], snapshot,
            new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, profiles.Keys),
            new AccessPathEndpoint(AccessPathEndpointKind.GroundTiles, goals), width,
            AccessPathIntent.ConstructAccessway,
            v2Endpoints: width == 1 ? null : AccessV2FrontageDiscovery.Build(snapshot, profiles.Keys));

        // Stop at the first published, in-budget solution. Spending the remaining
        // time optimizing it would test a different property.
        var control = new FirstOffer();
        var outcome = AccessHybridSearch.Execute(access, 24, 3,
            () => AccessBandCostNetwork.LoadEmbedded(width == 1), control,
            (offer, _, _) => control.Offer = offer);
        var best = control.Offer ?? throw new InvalidDataException(
            $"{row[0]}: No offer for {profiles.Count} origins: {outcome.SearchResult.FailureReason}");
        var result = best.SearchResult;
        var check = AccessPathMaterializer.Materialize(new AccessSearchWorkspace(snapshot), result);
        var end = result.V2Route?.GroundPath.LastOrDefault() ?? result.Path.Last().Position;
        if (!result.Success || !best.Plan.IsValid || !check.IsValid || end != goal
            || double.IsNaN(result.Cost) || double.IsInfinity(result.Cost) || result.Cost < 0
            || !AccessSearchReplayCanonical.Serialize(result, best.Plan)
                .SequenceEqual(AccessSearchReplayCanonical.Serialize(result, check)))
            throw new InvalidDataException($"Invalid route to {end}: {check.FailureReason}");
        int ramps = check.Designations.Count(d => d.Profile.Nw2 != d.Profile.Ne2
            || d.Profile.Nw2 != d.Profile.Sw2 || d.Profile.Nw2 != d.Profile.Se2);
        if (ramps == 0) throw new InvalidDataException("Route generated no sloped work.");
        CheckFloorConnection(profiles, check, heights[goal]);
        int cut = profiles.Max(p => (int)Math.Round(heights[p.Key] - p.Value.Center2 / 2.0));
        // Mono formats a float through seven significant digits before F2.
        // Round the exact float value once on both the live and offline runtimes.
        double cost = Math.Round((double)result.Cost, 2, MidpointRounding.ToEven);
        return FormattableString.Invariant($"mine={profiles.Count} cut={cut} work={check.Designations.Count} ramps={ramps} cost={cost:F2} goal={goal.X},{goal.Y}");
    }

    // A request can contain several ore islands. A ramp serving only an isolated
    // shallow patch must not stand in for access from the mine floor. Neighbors
    // in the mining plan share their two corner heights by construction.
    private static void CheckFloorConnection(Dictionary<Tile2i, AccessHeightProfile> mine,
        AccessDesignationPlan plan, float surface)
    {
        int bottom = mine.Values.Min(p => p.Center2);
        if (surface * 2 <= bottom) throw new InvalidDataException("Destination is not above the floor.");
        var seen = new HashSet<Tile2i>(mine.Where(p => p.Value.Center2 == bottom).Select(p => p.Key));
        var queue = new Queue<Tile2i>(seen);
        var work = plan.Designations.ToDictionary(d => d.Origin, d => d.Profile);
        while (queue.Count != 0)
        {
            var t = queue.Dequeue();
            var p = mine[t];
            if (Connected(4, 0, q => p.Ne2 == q.Nw2 && p.Se2 == q.Sw2)
                || Connected(-4, 0, q => p.Nw2 == q.Ne2 && p.Sw2 == q.Se2)
                || Connected(0, 4, q => p.Sw2 == q.Nw2 && p.Se2 == q.Ne2)
                || Connected(0, -4, q => p.Nw2 == q.Sw2 && p.Ne2 == q.Se2)) return;

            bool Connected(int x, int y, Func<AccessHeightProfile, bool> matches)
            {
                var next = t + new RelTile2i(x, y);
                if (mine.ContainsKey(next) && seen.Add(next)) queue.Enqueue(next);
                return work.TryGetValue(next, out var profile) && matches(profile);
            }
        }
        throw new InvalidDataException("No access edge connected to the lowest mining component.");
    }

    private sealed class FirstOffer : IAccessSearchExecutionControl
    {
        internal AccessSearchExecutionOutcome? Offer;
        public bool CancellationRequested => Offer != null;
        public bool CaptureOverlay => false;
        public bool CaptureExpansionTrace => false;
        public void Publish(string phase, string subphase, int visited, int pending) { }
        public void RecordNode(Tile2i tile, int height2, bool isGround, int? priority) { }
        public void RecordExpansion(AccessV2ExpansionTrace expansion) { }
        public void RecordGroundExpansionOutcome(AccessV2GroundExpansionOutcomeTrace outcome) { }
    }
}
#endif
