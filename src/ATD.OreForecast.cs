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

    // Freeze a separate mix for each display stage. Refining the estimate
    // must not change the quantities or cached rates of the direct cut.
    internal OreMix(TerrainManager terrain, double[] volumes, List<TerrainMaterialSlimId> materials,
        int tilesPerSample = 1)
    {
        // Several materials can yield the same product. Keep the original
        // encounter order when adding their single-precision quantities.
        foreach (var id in materials)
        {
            var material = id.ToFull(terrain);
            var product = material.MinedProduct;
            if (product == LooseProductProto.Phantom) continue;
            double volume = volumes[id.Value] * tilesPerSample;
            Volume.Add(material, volume);
            Products.TryGetValue(product, out float quantity);
            Products[product] = quantity + (float)(volume * material.MinedQuantityPerTileCubed.Value.ToFloat());
        }
    }
}

internal sealed class OreForecast
{
    // Smaller cuts usually finish in the first visible update.
    internal const int SampleThreshold = 512;
    internal OreMix? Estimate;
    internal OreMix? Direct;
    internal OreMix? Expected;

    internal static float LayerDepth(float top, float bottom, float floor, float upper) =>
        Math.Max(0f, Math.Min(top, upper) - Math.Max(floor, bottom));
}

public static partial class AutoDepthDesignation
{
    // One projection per tower. Adjacent towers must not close this tower's exposed edges.
    internal static IEnumerator ScanOre(IAreaManagingTower tower, OreForecast forecast, bool includeLandslides,
        bool preview)
    {
        var terrain = s_desigManager!.TerrainManager;
        // Snapshot in one sync phase. No live set enumerator crosses an update.
        var timer = Stopwatch.StartNew();
        var snapshot = tower.ManagedDesignations.ToArray();
        var layout = includeLandslides ? new Dictionary<Tile2i, TerrainDesignation>(snapshot.Length) : null;
        // The game's material IDs are bytes. Resolve the product and yield
        // once per distinct material instead of once per terrain layer.
        var volumes = new double[byte.MaxValue + 1];
        var materials = new List<TerrainMaterialSlimId>();
        if (preview && snapshot.Length >= OreForecast.SampleThreshold)
        {
            foreach (TerrainDesignation d in snapshot)
            {
                if (d.Prototype != s_dumpingProto && !d.IsDestroyed)
                {
                    var center = d.CenterTileCoord;
                    float target = d.IsFlat ? d.MinTargetHeight.Value
                        : d.GetTargetHeightAt(center - d.OriginTileCoord).Value.ToFloat();
                    Count(center, target, float.PositiveInfinity);
                }
                if (timer.ElapsedMilliseconds >= 2) { yield return null; timer.Restart(); }
            }
            var estimate = new OreMix(terrain, volumes, materials, tilesPerSample: 16);
            // A seam can miss every center. Never report an empty mine on a sample.
            if (estimate.Products.Count > 0) forecast.Estimate = estimate;
            // Recount in the original order to preserve exact product rounding.
            Array.Clear(volumes, 0, volumes.Length);
            materials.Clear();
        }
        foreach (TerrainDesignation d in snapshot)
        {
            if (d.Prototype != s_dumpingProto && !d.IsDestroyed)
            {
                var origin = d.OriginTileCoord;
                layout?.Add(origin, d);
                bool flat = d.IsFlat;
                float level = d.MinTargetHeight.Value;
                for (int x = 0; x < 4; x++)
                for (int y = 0; y < 4; y++)
                {
                    var offset = new RelTile2i(x, y);
                    Count(origin + offset, flat ? level : d.GetTargetHeightAt(offset).Value.ToFloat(), float.PositiveInfinity);
                }
            }
            if (timer.ElapsedMilliseconds >= 2) { yield return null; timer.Restart(); }
        }
        forecast.Direct = new OreMix(terrain, volumes, materials);
        forecast.Estimate = null;
        if (layout == null) yield break;
        if (layout.Count == 0)
        {
            forecast.Expected = forecast.Direct;
            yield break;
        }

        yield return null;
        if (!TryPrepareDisturbanceProjection(layout, null, null, out var routine,
                out var result, out var error, oreForecast: true))
            throw new InvalidOperationException(error);
        while (routine.MoveNext()) yield return null;
        var cuts = result.Disturbance?.CutSupportCeilings
            ?? throw new InvalidOperationException(result.FailureReason);
        if (cuts.Count == 0)
        {
            forecast.Expected = forecast.Direct;
            yield break;
        }
        yield return null;
        timer.Restart();
        // One lowest ceiling per tile. Inside the footprint the direct pass
        // already counted everything above the target, including sloped cuts.
        foreach (var pair in cuts)
        {
            var origin = TerrainDesignation.GetOrigin(pair.Key);
            float upper = layout.TryGetValue(origin, out var d)
                ? d.GetTargetHeightAt(pair.Key - origin).Value.ToFloat() : float.PositiveInfinity;
            if (upper > pair.Value) Count(pair.Key, pair.Value, upper);
            if (timer.ElapsedMilliseconds >= 2) { yield return null; timer.Restart(); }
        }
        forecast.Expected = new OreMix(terrain, volumes, materials);

        void Count(Tile2i tile, float floor, float upper) =>
            CountOreColumn(terrain, tile, floor, upper, volumes, materials);
    }

    private static void CountOreColumn(TerrainManager terrain, Tile2i tile, float floor, float upper,
        double[] volumes, List<TerrainMaterialSlimId> materials)
    {
        var index = terrain.GetTileIndex(tile);
        float top = terrain.GetHeight(index).Value.ToFloat();
        if (top <= floor) return;
        var layers = terrain.EnumerateLayers(index);
        // The final synthetic layer alone extends to any requested floor.
        // Stored bedrock seams have real thickness and their own Rock yield.
        int stored = terrain.GetLayersCountNoBedrock(index);
        for (int i = 0; top > floor && layers.MoveNext(); i++)
        {
            var layer = layers.Current;
            float bottom = i == stored ? floor : top - layer.Thickness.Value.ToFloat();
            float depth = OreForecast.LayerDepth(top, bottom, floor, upper);
            if (depth > 0)
            {
                if (volumes[layer.SlimId.Value] == 0) materials.Add(layer.SlimId);
                volumes[layer.SlimId.Value] += depth;
            }
            top = bottom;
        }
    }
}
