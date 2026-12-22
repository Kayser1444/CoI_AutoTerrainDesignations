// Copyright (c) 2026 Kayser. Licensed under the MIT License.
// Explicit Recovery.targets build only. Discard the world after every run.
#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Mining;
using Mafi;
using Mafi.Core.Console;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.Simulation;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Terrain.Trees;
using Mafi.Logging;

namespace AutoTerrainDesignations;

[GlobalDependency(RegistrationMode.AsSelf, false, false)]
public sealed class RecoveryLab
{
    private readonly IGameIdProvider m_world;
    private readonly ISimLoopEvents m_sim;

    public RecoveryLab(IGameIdProvider world, ISimLoopEvents sim)
    { m_world = world; m_sim = sim; }

    [ConsoleCommand(true, true, "Disposable ore recovery fixtures only. Never save.", "atd_recovery")]
    private string Run(string site, int side, int quality, int mode, string confirmation)
    {
        bool correctWorld = site == "copper"
            ? m_world.GameId == 1445110607088069125L && m_sim.CurrentStep.Value == 763807
            : m_world.GameId == 1607220160543127245L && m_sim.CurrentStep.Value == 224779;
        return correctWorld ? AutoDepthDesignation.MeasureRecovery(site, side, quality, mode, confirmation)
            : "Recovery refused. Wrong world or tick.";
    }
}

public static partial class AutoDepthDesignation
{
    private static int? s_recoveryGeneration;

    internal static string MeasureRecovery(string site, int side, int quality, int mode, string confirmation)
    {
        const int radius = TerrainRegression.Radius, inventoryRadius = 256;
        if (!s_regressionPaused || confirmation != "discard" || s_recoveryGeneration == CurrentWorldGeneration
            || quality is < 0 or > 4 || mode is < 0 or > 3)
            return "Recovery refused. Use a fresh paused fixture.";
        try
        {
            var (cx, cy, product, depth, expected) = (site, side, quality) switch
            {
                ("copper", 40, 0) => (808, 1112, "Product_CopperOre", 22, 45),
                ("copper", 96, _) => (808, 1112, "Product_CopperOre", 22, new[] {190, 172, 159, 123, 92}[quality]),
                ("sand", 96, 0 or 2) => (1784, 2328, "Product_Sand", 15, quality == 0 ? 576 : 571),
                ("iron", 96, 0) => (1464, 1768, "Product_IronOre", 20, 391),
                ("buried", 8, 0) => (2160, 2380, "Product_UraniumOre", 40, 4),
                ("uranium", 96, 0) => (2200, 2360, "Product_UraniumOre", 14, 392),
                ("dirt", 64, 0 or 2) => (1464, 1768, "Product_Dirt", 20, quality == 0 ? 256 : 104),
                ("rock", 64, 0 or 2) => (1464, 1768, "Product_Rock", 20, quality == 0 ? 254 : 78),
                _ => throw new ArgumentException("Unsupported fixture")
            };
            var selected = s_protosDb!.All<LooseProductProto>().Single(p => p.Id.ToString() == product);
            var targets = ScanProductsFor(selected);
            if (targets.Count != 1 || targets[0] != selected)
                throw new InvalidOperationException("Explicit product excluded from scan");
            var mixed = s_protosDb.All<LooseProductProto>().Single(p => p.Id == Mafi.Core.IdsCore.Products.MixedMinedMaterial);
            if (ScanProductsFor(mixed).Any(p => IsDirtProduct(p) || IsRockProduct(p)))
                throw new InvalidOperationException("Common material included in Mixed");
            var manager = s_desigManager!;
            var terrain = manager.TerrainManager;
            var materials = s_protosDb!.All<TerrainMaterialProto>();
            var size = new Tile2i(terrain.TerrainSize.X, terrain.TerrainSize.Y);
            float dump = materials.Min(GetDumpMaterialSlope), mine = materials.Min(GetCutMaterialSlope);
            var sample = new TerrainRegression(cx, cy, size, dump, mine);
            foreach (var e in s_entitiesManager!.GetAllEntitiesOfType<IStaticEntity>())
            foreach (var part in e.OccupiedTiles)
            {
                var t = e.CenterTile.Xy + part.RelCoord;
                if (Math.Abs(t.X - cx) <= radius && Math.Abs(t.Y - cy) <= radius) sample.Buildings.Add(t);
            }
            foreach (var tile in sample.Tiles()) sample.Columns.Add(tile, CapturePlanningTerrainColumn(terrain, tile));
            var area = new List<Tile2i>();
            for (int y = -side/2; y < side/2; y += 4)
            for (int x = -side/2; x < side/2; x += 4) area.Add(new Tile2i(cx+x, cy+y));
            var policy = RegressionPolicy(depth, quality, dump, mine, 5, null, 3);
            var request = new MiningRequest(area.ToArray(), BuildTargetProductIdSet(targets).ToArray(), policy, size,
                sample.Columns, sample.Buildings);
            var before = MiningPlanner.Execute(request, MiningStage.BeforeContour);
            var after = MiningPlanner.Execute(request);
            string prefix = site == "copper" ? "" : site + "-";
            foreach (var m in materials.Where(m => m.MinedProduct == selected))
                s_log.Info(FormattableString.Invariant($"RecoverySlope site={site} material={m.Id} cut={GetCutMaterialSlope(m):F5} loose={GetDumpMaterialSlope(m):F5}"));
            if (before.Depths.Count != expected || after.Depths.Count == 0
                || !after.Depths.Keys.All(before.Depths.ContainsKey))
                throw new InvalidOperationException($"Unexpected footprint {before.Depths.Count} / {after.Depths.Count}");
            var removed = before.Depths.Keys.Except(after.Depths.Keys).ToArray();
            bool trim = (mode & 1) != 0, reverse = mode >= 2;
            var plan = trim ? after : before;
            s_recoveryGeneration = CurrentWorldGeneration;
            void Settle()
            {
                terrain.StabilizeTerrainPhysics();
                if (terrain.IsProcessingPhysics) throw new InvalidOperationException("Unsettled terrain");
            }
            Settle();
            var startHeights = new float[2*inventoryRadius+1, 2*inventoryRadius+1];
            var startOre = new double[2*inventoryRadius+1, 2*inventoryRadius+1];
            var startFloor = new double[2*inventoryRadius+1, 2*inventoryRadius+1];
            var full = new HashSet<Tile2i>();
            foreach (var o in before.Depths.Keys)
            for (int v = 0; v <= 4; v++)
            for (int u = 0; u <= 4; u++) full.Add(o + new RelTile2i(u,v));
            var directory = Path.Combine(Path.GetDirectoryName(AccessSearchReplayRecorder.ResolveAssemblyPath(
                typeof(AutoDepthDesignation).Assembly))!, "artifacts", "regression", "recovery");
            Directory.CreateDirectory(directory);
            int reach = 0;
            var initial = Inventory("start");
            var active = new List<TerrainDesignation>();
            double ore = 0, waste = 0;
            int passes = 0, scoops = 0;
            void Place(IEnumerable<Tile2i> squares)
            {
                foreach (var o in squares)
                {
                    HeightTilesI H(Tile2i p) => new(before.Corners[p]);
                    var data = new DesignationData(o, H(o), H(o.AddX(4)), H(o.AddXy(4)), H(o.AddY(4)));
                    if (!manager.AddOrReplaceDesignation(s_miningProto!, data))
                        throw new InvalidOperationException($"Cannot designate {o}");
                    var placed = manager.GetDesignationAt(o).Value;
                    active.Add(placed);
                    if (request.IsRockScan)
                    for (int y = 0; y <= 4; y++)
                    for (int x = 0; x <= 4; x++)
                    {
                        var t = o + new RelTile2i(x, y);
                        var column = sample.Columns[t];
                        int i = 0;
                        while (i < column.LayerCount && !column.LayerAt(i).IsBedrock) i++;
                        if (i == column.LayerCount || placed.GetTargetHeightAt(t).Value.ToFloat() < column.LayerAt(i).Top)
                            throw new InvalidOperationException($"Rock target crosses bedrock at {t}");
                    }
                    // Above-ground debris is outside the column inventory.
                    foreach (var t in MiningPlanner.Cells(o))
                    {
                        var slim = terrain.ExtendTileIndex(t).TileCoordSlim;
                        if (manager.TerrainPropsManager.TerrainTileToProp.ContainsKey(slim))
                            manager.TerrainPropsManager.TryRemovePropAtTile(t);
                        if (manager.TreesManager.Stumps.ContainsKey(new TreeId(slim)))
                            manager.TreesManager.RemoveStumpAtTile(t);
                    }
                }
            }

            // Use the game's 5x5 point targets and mining completion predicate.
            // Simulate unlimited hauling. Take up to one layer and one tile of
            // thickness per point per sweep, then allow native slides to settle.
            void Excavate()
            {
                var visited = new HashSet<Tile2i>();
                var points = new List<(Tile2iAndIndex Tile, HeightTilesF Goal, bool FarEdge)>();
                foreach (var d in active.OrderBy(d => d.OriginTileCoord.Y).ThenBy(d => d.OriginTileCoord.X))
                for (int y = 0; y <= 4; y++)
                for (int x = 0; x <= 4; x++)
                {
                    var p = d.OriginTileCoord + new RelTile2i(x, y);
                    if (visited.Add(p)) points.Add((terrain.ExtendTileIndex(p), d.GetTargetHeightAt(p), x == 4 || y == 4));
                }
                if (reverse) points.Reverse();
                var fulfilled = s_miningProto!.IsFulfilledMiningFn.Value;
                for (int i = 0; i < 2048; i++)
                {
                    int old = scoops;
                    foreach (var (p, goal, edge) in points)
                    {
                        if (fulfilled(manager, p, goal, edge)) continue;
                        var thickness = terrain.GetHeight(p.Index) - goal;
                        if (thickness.IsNotPositive) continue;
                        var mined = terrain.MineMaterial(p, thickness.Min(ThicknessTilesF.One));
                        if (mined.IsEmpty) continue;
                        if (request.IsRockScan && mined.SlimId == terrain.Bedrock.SlimId)
                            throw new InvalidOperationException($"Direct bedrock extraction at {p.TileCoord}");
                        terrain.DisruptExactly(p, ThicknessTilesF.One);
                        scoops++;
                        var id = mined.SlimId.ToFull(terrain).MinedProduct.Id.ToString();
                        double volume = mined.Thickness.Value.ToFloat();
                        if (id == product) ore += volume;
                        else if (id == "Product_Rock" || id == "Product_Dirt") waste += volume;
                    }
                    Settle();
                    passes++;
                    if (old != scoops) continue;
                    foreach (var d in active) d.RecomputeFulfilledBitmaps();
                    int left = active.Count(d => !d.IsMiningFulfilled);
                    if (left != 0) throw new InvalidOperationException($"Unfulfilled designations {left} of {active.Count}");
                    return;
                }
                throw new InvalidOperationException("Excavation did not converge");
            }

            (double Ore, double Waste, double RimOre, double Floor) Inventory(string tag)
            {
                bool start = tag == "start";
                double target = 0, fill = 0, rim = 0, floor = 0;
                var rows = new List<string> { "x,y,zone,original,rim,initial,remaining,bedrockChange" };
                var rimTiles = new HashSet<Tile2i>(removed.SelectMany(MiningPlanner.Cells));
                // Include a wide collar around the captured planner input. Compare
                // to the settled pre-dig surface, including changes outside the zone.
                for (int dy = -inventoryRadius; dy <= inventoryRadius; dy++)
                for (int dx = -inventoryRadius; dx <= inventoryRadius; dx++)
                {
                    var t = new Tile2i(cx+dx, cy+dy);
                    float h = terrain.GetHeight(t).Value.ToFloat();
                    if (start) startHeights[dx+inventoryRadius,dy+inventoryRadius] = h;
                    else if (h != startHeights[dx+inventoryRadius,dy+inventoryRadius])
                        reach = Math.Max(reach, Math.Max(Math.Abs(dx),Math.Abs(dy)));
                    // Count every stored layer, including underground seams below
                    // finite bedrock. Only the appended synthetic bottom is infinite.
                    var index = terrain.GetTileIndex(t);
                    var layers = terrain.EnumerateLayers(index);
                    int count = terrain.GetLayersCountNoBedrock(index);
                    double here = 0, baseHeight = h;
                    for (int i = 0; i < count; i++)
                    {
                        if (!layers.MoveNext()) throw new InvalidOperationException("Missing stored layer");
                        var layer = layers.Current;
                        var id = layer.SlimId.ToFull(terrain).MinedProduct.Id.ToString();
                        double volume = layer.Thickness.Value.ToFloat();
                        baseHeight -= volume;
                        if (id == product)
                        {
                            target += volume;
                            here += volume;
                            if (rimTiles.Contains(t)) rim += volume;
                        }
                        else if (id is "Product_Rock" or "Product_Dirt") fill += volume;
                    }
                    // The last layer is a synthetic fixed thickness. Count the
                    // change in elevation of its top instead. Excavation can
                    // turn underlying bedrock into loose, explicit rock.
                    floor += baseHeight;
                    if (start)
                    {
                        startOre[dx+inventoryRadius,dy+inventoryRadius] = here;
                        startFloor[dx+inventoryRadius,dy+inventoryRadius] = baseHeight;
                    }
                    else
                    {
                        double original = startOre[dx+inventoryRadius,dy+inventoryRadius];
                        double change = startFloor[dx+inventoryRadius,dy+inventoryRadius] - baseHeight;
                        if (original != here || change != 0)
                        {
                            bool inside = dx >= -side/2 && dx < side/2 && dy >= -side/2 && dy < side/2;
                            rows.Add(FormattableString.Invariant($"{t.X},{t.Y},{inside},{full.Contains(t)},{rimTiles.Contains(t)},{original:R},{here:R},{change:R}"));
                        }
                    }
                }
                if (!start) File.WriteAllLines(Path.Combine(directory, $"{prefix}{side}-{quality}-{mode}-{tag}.csv"), rows);
                return (target, fill, rim, floor);
            }

            void Report(string tag)
            {
                var end = Inventory(tag);
                double oreError = initial.Ore - end.Ore - ore;
                double bedrock = initial.Floor - end.Floor;
                double wasteError = initial.Waste - end.Waste - waste;
                if (request.IsRockScan) oreError += bedrock;
                else wasteError += bedrock;
                s_log.Info(FormattableString.Invariant($"RecoveryFloor phase={tag} bedrock={bedrock:F6} product={terrain.Bedrock.MinedProduct.Id}"));
                s_log.Info(FormattableString.Invariant($"RecoveryRow site={site} side={side} quality={quality} mode={mode} phase={tag} cells={active.Count} removed={removed.Length} passes={passes} scoops={scoops} reach={reach} initial={initial.Ore:F6} ore={ore:F6} waste={waste:F6} remain={end.Ore:F6} rim={end.RimOre:F6} oreError={oreError:F6} wasteError={wasteError:F6}"));
                if (reach >= inventoryRadius - 2)
                    throw new InvalidOperationException("Movement at measurement boundary");
                if (Math.Abs(oreError) > 0.01 || Math.Abs(wasteError) > 0.01)
                    throw new InvalidOperationException("Material balance failed");
            }

            Place(plan.Depths.Keys);
            if (site == "buried")
            {
                var point = new Tile2i(2159, 2380);
                var designation = manager.GetDesignationAt(TerrainDesignation.GetOrigin(point)).Value;
                float floor = designation.GetTargetHeightAt(point).Value.ToFloat();
                var volumes = new double[byte.MaxValue + 1];
                var seen = new List<TerrainMaterialSlimId>();
                CountOreColumn(terrain, point, floor, float.PositiveInfinity, volumes, seen);
                double predicted = seen.Where(id => id.ToFull(terrain).MinedProduct == selected)
                    .Sum(id => volumes[id.Value]);
                double seam = volumes[terrain.Bedrock.SlimId.Value];
                s_log.Info(FormattableString.Invariant($"RecoveryBuried tile={point} floor={floor} uranium={predicted:F6} seam={seam:F6}"));
                if (predicted < 12 || seam < 0.2 || seam > 0.22)
                    throw new InvalidOperationException("Expected a thin seam above the lower uranium body.");
            }
            Excavate();
            Report("plan");
            if (trim && removed.Length != 0)
            {
                Place(removed);
                Excavate();
                Report("cleanup");
            }
            return $"Recovery done {site} {side} {quality} {mode}";
        }
        catch (Exception ex) { return $"Recovery failed {ex}"; }
    }
}
#endif
