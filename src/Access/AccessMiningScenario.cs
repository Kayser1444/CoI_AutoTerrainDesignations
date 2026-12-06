#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AutoTerrainDesignations.Access.V2;
using AutoTerrainDesignations.Mining;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    // Offline terrain counterfactuals, never canonical recorded access cases.
    internal static class AccessMiningScenario
    {
        private const string Magic = "ATD_MINE_TERRAIN_1";

        internal static string Export(string directory, string path)
        {
            // Old captures are data sources only. The loader checks the payload,
            // request and canonical hashes, even across game and mod builds.
            MiningRequest mine = MiningReplayFacade.Load(directory, true, true, out _);
            var columns = mine.CapturedColumns.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X).ToArray();
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write(Magic);
            writer.Write(mine.TerrainSize.X);
            writer.Write(mine.TerrainSize.Y);
            writer.Write(mine.Policy.DumpingSlope);
            writer.Write(mine.Policy.FallbackMiningSlope);
            writer.Write(columns.Length);
            foreach (var pair in columns)
            {
                writer.Write(pair.Key.X);
                writer.Write(pair.Key.Y);
                writer.Write(pair.Value.SurfaceHeight);
                writer.Write(pair.Value.IsOcean);
                writer.Write(mine.BuildingAt(pair.Key));
                writer.Write(pair.Value.LayerCount);
                for (int i = 0; i < pair.Value.LayerCount; i++)
                {
                    var layer = pair.Value.LayerAt(i);
                    writer.Write(layer.Top);
                    writer.Write(layer.Bottom);
                    writer.Write(layer.Slope);
                    writer.Write(layer.MaterialId);
                    writer.Write(layer.ProductId);
                    writer.Write(layer.IsBedrock);
                }
            }
            return $"size={mine.TerrainSize.X}x{mine.TerrainSize.Y} columns={columns.Length}";
        }

        // The 8x8 fixed mining pad is centered at a captured ore column.
        // A training file only needs the cache name, without a pad or a goal.
        internal static AccessPathRequest Load(string path, bool training)
        {
            string[] spec = File.ReadAllText(path).Trim().Split(' ');
            bool single = spec[spec.Length - 1] == "v1";
            int radius = single ? 1 : 2;
            if (spec.Length != (training ? 1 : 8) + (single ? 1 : 0))
                throw new InvalidDataException("Expected cache [product cx cy goalX goalY depth scale] [v1].");
            int Number(int i) => int.Parse(spec[i], CultureInfo.InvariantCulture);
            Tile2i pad = training ? default : new Tile2i(Number(2), Number(3));
            Tile2i goal = training ? default : new Tile2i(Number(4), Number(5));
            int depth = training ? 0 : Number(6);
            float scale = training ? 1 : float.Parse(spec[7], CultureInfo.InvariantCulture);
            if (!(scale >= 0 && scale <= 100) || depth < 0 || depth > 100
                || (pad.X & 3) != 0 || (pad.Y & 3) != 0)
                throw new InvalidDataException("Invalid scale, depth or unaligned pad.");

            using var input = new BinaryReader(File.OpenRead(Path.Combine(Path.GetDirectoryName(path)!, spec[0])));
            if (input.ReadString() != Magic) throw new InvalidDataException("Wrong terrain format.");
            var size = new Tile2i(input.ReadInt32(), input.ReadInt32());
            float dumpSlope = input.ReadSingle(), mineSlope = input.ReadSingle();
            var heights = new Dictionary<Tile2i, float>();
            var columns = new Dictionary<Tile2i, AccessTerrainColumn>();
            var ocean = new HashSet<Tile2i>();
            var buildings = new HashSet<Tile2i>();
            bool deposit = false;
            float bedrock = float.NegativeInfinity;
            int count = input.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                var tile = new Tile2i(input.ReadInt32(), input.ReadInt32());
                heights.Add(tile, input.ReadSingle());
                if (input.ReadBoolean()) ocean.Add(tile);
                if (input.ReadBoolean()) buildings.Add(tile);
                int layers = input.ReadInt32();
                var material = new List<AccessTerrainLayer>();
                for (int j = 0; j < layers; j++)
                {
                    float top = input.ReadSingle(), bottom = input.ReadSingle(), slope = input.ReadSingle();
                    material.Add(new AccessTerrainLayer(top, bottom, slope, input.ReadString()));
                    string product = input.ReadString();
                    if (!training && tile == pad && spec[1] == product) deposit = true;
                    if (input.ReadBoolean() && Math.Abs(tile.X - pad.X) <= 4 && Math.Abs(tile.Y - pad.Y) <= 4)
                        bedrock = Math.Max(bedrock, top);
                }
                columns.Add(tile, new AccessTerrainColumn(material));
            }
            if (input.BaseStream.Position != input.BaseStream.Length || heights.Count == 0)
                throw new InvalidDataException("Malformed terrain cache.");
            var min = new Tile2i(heights.Keys.Min(t => t.X), heights.Keys.Min(t => t.Y));
            var max = new Tile2i(heights.Keys.Max(t => t.X), heights.Keys.Max(t => t.Y));
            var ground = new HashSet<Tile2i>();
            var centers = new Dictionary<Tile2i, int>();
            var half = heights.ToDictionary(p => p.Key, p => (int)Math.Round(p.Value * 2));
            var fixedWork = new Dictionary<Tile2i, AccessHeightProfile>();
            var goals = new List<Tile2i>();
            int floor = training ? 0 : (int)Math.Round(heights[pad]) - depth;
            foreach (Tile2i tile in heights.Keys)
            {
                if ((tile.X & 3) == 0 && (tile.Y & 3) == 0 && Complete(tile))
                    centers.Add(tile, half[tile + new RelTile2i(2, 2)]);
                if (!training && Pathable(tile)) ground.Add(tile);
            }
            if (!training)
            {
                if (!deposit || floor < bedrock || !ground.Contains(goal))
                    throw new InvalidDataException($"Ore={deposit}, floor={floor}, bedrock={bedrock}, goalPathable={ground.Contains(goal)}");
                AccessHeightProfile.TryForMode(AccessSearchMode.Flat, 2 * floor, out var profile);
                for (int dy = -4; dy <= 0; dy += 4)
                for (int dx = -4; dx <= 0; dx += 4)
                {
                    Tile2i origin = pad + new RelTile2i(dx, dy);
                    if (!centers.ContainsKey(origin)) throw new InvalidDataException("Incomplete mining pad.");
                    fixedWork.Add(origin, profile);
                }
                goals.Add(goal);
            }
            if (!AccessUsefulHeightEnvelope.TryCreate(heights, ocean, fixedWork, out var envelope, out string failure))
                throw new InvalidDataException(failure);
            var snapshot = new AccessSearchSnapshot(min, max, training ? min : goal,
                Math.Min(half.Values.Min(), 2 * floor) - 2, half.Values.Max() + 2,
                true, true, true, scale, 1f, half, centers, fixedWork, fixedWork.Keys,
                ground, goals, buildings, ocean, Array.Empty<AccessDurabilityCorner>(),
                preciseTerrainHeights: heights, terrainColumns: columns,
                physicalTerrainMin: Tile2i.Zero, physicalTerrainMax: size + new RelTile2i(-1, -1),
                dumpingMaterialSlope: dumpSlope, fallbackMiningSlope: mineSlope,
                rayMiningDesignationOrigins: fixedWork.Keys, rayLevelingDesignationOrigins: Array.Empty<Tile2i>(),
                vehicleClearanceRadius: radius, vehicleWidth: 2 * radius + 1, usefulHeightEnvelope: envelope,
                terrainPathableWithoutBlockers: ground, policy: AccessSearchPolicySnapshot.MiningExperiment(scale));
            return new AccessPathRequest(Path.GetFileNameWithoutExtension(path), snapshot,
                new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, fixedWork.Keys),
                new AccessPathEndpoint(AccessPathEndpointKind.GroundTiles, goals), single ? 1 : 2,
                AccessPathIntent.ConstructAccessway,
                v2Endpoints: training || single ? null : AccessV2FrontageDiscovery.Build(snapshot, fixedWork.Keys));

            bool Complete(Tile2i origin)
            {
                for (int dy = 0; dy <= 4; dy++)
                for (int dx = 0; dx <= 4; dx++)
                    if (!heights.ContainsKey(origin + new RelTile2i(dx, dy))) return false;
                return true;
            }

            // Mining captures have no truck navigation mask. Reconstruct a
            // terrain-only center with the selected vehicle footprint.
            bool Pathable(Tile2i center)
            {
                for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    Tile2i t = center + new RelTile2i(dx, dy);
                    if (buildings.Contains(t) || ocean.Contains(t) || !heights.TryGetValue(t, out float z)
                        || !heights.TryGetValue(t + new RelTile2i(1, 0), out float x)
                        || !heights.TryGetValue(t + new RelTile2i(0, 1), out float y)
                        || Math.Abs(z - x) > 0.5f || Math.Abs(z - y) > 0.5f) return false;
                }
                return true;
            }
        }
    }
}
#endif
