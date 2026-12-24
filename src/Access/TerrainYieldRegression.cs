// Copyright (c) 2026 Kayser. Licensed under the MIT License.
#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AutoTerrainDesignations.Mining;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Access;

internal sealed partial class TerrainRegression
{
    // The pinned terrain cases predate the retained flag. Round-trip a bank
    // with an opening through the current capture format before measuring it.
    internal static bool ValidateRetainedYield(out string failure)
    {
        var core = new Tile2i(128, 128);
        var edge = core.AddX(4);
        var sample = new TerrainRegression(core.X, core.Y, new Tile2i(256, 256), 1, 1);
        var flat = new CapturedTerrainColumn(0, false, Array.Empty<CapturedTerrainLayer>());
        foreach (var t in sample.Tiles()) sample.Columns[t] = flat;
        static CapturedTerrainLayer Layer(string id, int top, int bottom)
            => new(id, id, top, bottom, top - bottom, 10 - top, 1, false);
        var ore = new CapturedTerrainColumn(10, false, new[] { Layer("Iron", 10, 0) });
        foreach (var t in MiningPlanner.Cells(core)) sample.Columns[t] = ore;
        var layers = new[] { Layer("Product_Rock", 10, 8), Layer("Iron", 8, 5), Layer("Product_Rock", 5, 0) };
        var bank = new CapturedTerrainColumn(10, false, layers);
        var wall = new CapturedTerrainColumn(10, false, layers, isRetained: true);
        foreach (var t in MiningPlanner.Cells(edge)) sample.Columns[t] = bank;
        var barrier = MiningPlanner.Cells(edge).Where(t => t.X == edge.X + 1).ToArray();
        var gap = edge.AddXy(1);
        foreach (var t in barrier)
            if (t != gap) sample.Columns[t] = wall;

        using var buffer = new MemoryStream();
        sample.Write(buffer);
        buffer.Position = 0;
        var facts = Read(buffer);
        failure = "The terrain capture moved a retaining wall or lost its opening.";
        if (facts.Columns.Any(p => p.Value.IsRetained != sample.Columns[p.Key].IsRetained)) return false;

        // 160 directly mined. The first column contributes 4 x 3 iron,
        // then each open lane adds three more columns of 3 iron each.
        var area = new[] { core };
        var stock = facts.Inventory(area, 10, "Iron");
        var policy = AutoDepthDesignation.RegressionPolicy(10, 0, facts.m_dumpSlope, facts.m_mineSlope, 10, null, 3);
        MiningRequest Request(Tile2i[] scan) => new(scan, new[] { "Iron" }, policy, facts.m_size,
            facts.Columns, facts.Buildings);
        foreach (int openings in new[] { 1, 0, 4 })
        {
            if (openings == 0) facts.Columns[gap] = wall;
            if (openings == 4)
                foreach (var t in barrier) facts.Columns[t] = bank;
            var measured = Measure(Request(area), MiningStage.Complete, stock.Floors);
            var plan = MiningPlanner.Execute(Request(new[] { core, edge }));
            if (measured.InScan != 160 || measured.Target != 172 + 9 * openings
                || !plan.Depths.ContainsKey(core) || plan.Depths.ContainsKey(edge) != (openings < 4))
            {
                failure = $"Retaining wall: open lanes={openings}, in-scan iron={measured.InScan}/160, "
                    + $"total iron={measured.Target}/{172 + 9 * openings}, mine squares={plan.Depths.Count}.";
                return false;
            }
        }
        failure = string.Empty;
        return true;
    }

    // Use the existing capture and its vehicle clearance. Only the original
    // terrain recipe runs the access search. Yield excludes access construction.
    private IEnumerable<string> YieldRows(string recipe)
    {
        var row = recipe.Split(',');
        int Number(int index) => int.Parse(row[index], CultureInfo.InvariantCulture);
        int width = 2 * Number(7) + 1;
        var scans = new List<(string Name, string Product, Tile2i[] Area, int Depth)>
        {
            ("standard", row[1], Square(m_x, m_y, Number(4)), Number(5))
        };
        int wideDepth = row[0] switch
        {
            "ys-copper" or "nh-iron" or "nh-uranium" => Number(5),
            "nh-sand" => 15,
            "dt-bauxite" => 30, // A measurable waste saving even at Max.
            _ => 0
        };
        if (wideDepth > 0) scans.Add(("wide", row[1], Square(m_x, m_y, 96), wideDepth));

        switch (row[0])
        {
            case "nh-iron":
                scans.Add(("dirt", "Product_Dirt", Square(m_x, m_y, 64), 20));
                scans.Add(("rock", "Product_Rock", Square(m_x, m_y, 64), 20));
                break;
            case "nh-uranium":
                scans.Add(("buried-uranium", row[1], Square(2160, 2380, 8), 40));
                scans.Add(("buried-coal", "Product_Coal", Square(2162, 2382, 4), 40));
                break;
            case "dt-quartz":
                scans.Add(("buried-quartz", row[1], Square(646, 1186, 4), 60));
                break;
            case "dt-iron":
                scans.Add(("buried-iron", row[1], Square(m_x, m_y, 64), 14));
                break;
        }

        string[] levels = { "Off", "Low", "Med", "High", "Max" };
        foreach (var scan in scans)
        {
            // Fix the denominator before any quality, spike, component or safety filtering.
            var stock = Inventory(scan.Area, scan.Depth, scan.Product);
            if (!(stock.Total > 0) || (scan.Name.StartsWith("buried-", StringComparison.Ordinal) && !(stock.Buried > 0)))
                throw new InvalidDataException($"{row[0]} {scan.Name} has no expected target inventory.");

            for (int level = 0; level < levels.Length; level++)
            {
                var policy = AutoDepthDesignation.RegressionPolicy(scan.Depth, level, m_dumpSlope, m_mineSlope,
                    5, null, width);
                var request = new MiningRequest(scan.Area, new[] { scan.Product }, policy, m_size, Columns, Buildings);
                var before = Measure(request, MiningStage.BeforeContour, stock.Floors);
                var after = Measure(request, MiningStage.Complete, stock.Floors);
                string recovery = Percent(after.InScan, stock.Total);
                string efficiency = Percent(after.Target, after.Total);
                string reduction = Percent(before.Waste - after.Waste, before.Waste);
                // The first eight fields form the baseline. Retain the component
                // volumes in the report so each percentage can be audited.
                yield return $"yield={row[0]},{scan.Name},{levels[level]}," +
                    FormattableString.Invariant($"{stock.Total:F4},{stock.Buried:F4},{recovery},{efficiency},{reduction},") +
                    FormattableString.Invariant($"{after.InScan:F6},{after.Target:F6},{after.Total:F6},{before.Waste:F6},{after.Waste:F6}");
            }
        }
    }

    private static string Percent(double amount, double basis)
    {
        if (basis == 0) return "NA";
        if (basis < 0 || amount > basis || double.IsNaN(amount) || double.IsInfinity(amount))
            throw new InvalidDataException($"Invalid yield fraction {amount}/{basis}.");
        return (100 * amount / basis).ToString("F4", CultureInfo.InvariantCulture);
    }

    // Count raw source layers independently of the planner's bedrock and ore filters.
    // The depth cap starts at the lowest surface of each 4x4 designation.
    private (double Total, double Buried, Dictionary<Tile2i, int> Floors) Inventory(
        Tile2i[] area, int depth, string product)
    {
        var floors = new Dictionary<Tile2i, int>();
        double total = 0, buried = 0;
        foreach (var origin in area)
        {
            int floor = (int)MiningPlanner.Cells(origin).Min(t => Columns[t].SurfaceHeight) - depth;
            foreach (var tile in MiningPlanner.Cells(origin))
            {
                floors.Add(tile, floor);
                var column = Columns[tile];
                bool below = false;
                for (int i = 0; i < column.LayerCount; i++)
                {
                    var layer = column.LayerAt(i);
                    if (layer.Top <= floor) break;
                    if (layer.IsBedrock)
                    {
                        if (product == "Product_Rock") break;
                        below = true;
                        continue;
                    }
                    if (layer.ProductId != product) continue;
                    double amount = layer.Top - Math.Max(floor, layer.Bottom);
                    total += amount;
                    if (below) buried += amount;
                }
            }
        }
        return (total, buried, floors);
    }

    private static (double InScan, double Target, double Total, double Waste) Measure(
        MiningRequest request, MiningStage stage, Dictionary<Tile2i, int> floors)
    {
        var plan = MiningPlanner.Execute(request, stage);
        var projection = new MiningContourProjection(request, plan, plan.Depths.Keys.ToArray(),
            new HashSet<string>(request.ProductIds), 1f, new HashSet<Tile2i>(), () => { });
        if (!projection.Initialize()) throw new InvalidDataException("Yield projection extends beyond captured terrain.");

        double inScan = 0, target = 0, total = 0, waste = 0;
        foreach (var (tile, cut) in projection.ProjectedCuts())
        {
            var column = request.Column(tile);
            int count = column.MiningLayerCount(request.IsRockScan);
            for (int i = 0; i < count; i++)
            {
                var layer = column.LayerAt(i);
                if (layer.Top <= cut) break;
                float bottom = Math.Max(layer.Bottom, cut);
                double amount = layer.Top - bottom;
                total += amount;
                if (!layer.IsBedrock && layer.ProductId == request.ProductIds[0])
                {
                    target += amount;
                    // Ore pulled in from outside or below the scan contributes to
                    // efficiency, but cannot compensate for missed ore inside it.
                    if (floors.TryGetValue(tile, out int floor))
                        inScan += Math.Max(0, layer.Top - Math.Max(bottom, floor));
                }
                else if (layer.IsBedrock || layer.ProductId is "Product_Rock" or "Product_Dirt")
                    waste += amount;
            }
        }
        return (inScan, target, total, waste);
    }
}
#endif
