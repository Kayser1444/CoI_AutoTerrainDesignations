// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Mafi;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles.Excavators;

namespace AutoTerrainDesignations;

internal sealed class OreMix
{
    internal readonly Dictionary<ExcavatorProto, (int Frame, double? Transfers, double Value)> Rates = new();
    internal readonly Dictionary<TerrainMaterialProto, double> Volume = new();
    internal readonly Dictionary<LooseProductProto, float> Products = new();

    internal void Add(TerrainMaterialProto material, float depth)
    {
        if (depth <= 0 || material.MinedProduct == LooseProductProto.Phantom) return;
        Volume.TryGetValue(material, out double volume);
        Volume[material] = volume + depth;
    }

    internal void Finish()
    {
        foreach (var pair in Volume)
        {
            var product = pair.Key.MinedProduct;
            Products.TryGetValue(product, out float quantity);
            Products[product] = quantity + (float)(pair.Value * pair.Key.MinedQuantityPerTileCubed.Value.ToFloat());
        }
    }
}

internal sealed class OreForecast
{
    internal readonly OreMix Direct = new();
    internal readonly OreMix Expected = new();
}

public static partial class AutoDepthDesignation
{
    // One projection per tower. Adjacent towers must not close this tower's exposed edges.
    internal static IEnumerator ScanOre(IAreaManagingTower tower, OreForecast forecast)
    {
        var terrain = s_desigManager!.TerrainManager;
        // Let the inspector paint before walking the designation set. Snapshot it
        // in a single sync phase so no live set enumerator crosses an update.
        yield return null;
        var timer = Stopwatch.StartNew();
        var snapshot = tower.ManagedDesignations.ToArray();
        var layout = new Dictionary<Tile2i, TerrainDesignation>(snapshot.Length);
        foreach (TerrainDesignation d in snapshot)
        {
            if (d.Prototype != s_dumpingProto && !d.IsDestroyed)
                layout[d.OriginTileCoord] = d;
            if (timer.ElapsedMilliseconds >= 2) { yield return null; timer.Restart(); }
        }

        yield return null;
        if (!TryPrepareDisturbanceProjection(layout, null, null, out var routine,
                out var result, out var error, oreForecast: true))
            throw new InvalidOperationException(error);
        while (routine.MoveNext()) yield return null;
        var cuts = result.Disturbance?.CutSupportCeilings
            ?? throw new InvalidOperationException(result.FailureReason);
        yield return null;
        timer.Restart();
        foreach (var pair in layout)
        {
            for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++)
            {
                var tile = new Tile2i(pair.Key.X + x, pair.Key.Y + y);
                float target = pair.Value.GetTargetHeightAt(tile).Value.ToFloat();
                // Consume each projected column once, even where a ray crosses a designation.
                float floor = cuts.TryGetValue(tile, out float cut) ? Math.Min(target, cut) : target;
                cuts.Remove(tile);
                Count(tile, target, floor);
            }
            if (timer.ElapsedMilliseconds >= 2) { yield return null; timer.Restart(); }
        }
        foreach (var pair in cuts)
        {
            Count(pair.Key, float.PositiveInfinity, pair.Value);
            if (timer.ElapsedMilliseconds >= 2) { yield return null; timer.Restart(); }
        }
        forecast.Direct.Finish();
        forecast.Expected.Finish();

        void Count(Tile2i tile, float direct, float expected)
        {
            float top = terrain.GetHeight(tile).Value.ToFloat();
            var column = terrain[tile];
            var layers = column.EnumerateLayers();
            while (top > expected && layers.MoveNext())
            {
                var layer = layers.Current;
                var material = layer.SlimId.ToFull(column.TerrainManager);
                float bottom = material == s_bedrockTerrainMaterial ? expected : top - layer.Thickness.Value.ToFloat();
                forecast.Direct.Add(material, top - Math.Max(direct, bottom));
                forecast.Expected.Add(material, top - Math.Max(expected, bottom));
                top = bottom;
            }
        }
    }
}
