// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining;

/// <summary>Source volumes in cubic tiles. A deeper cut elsewhere cannot pay for lost ore.</summary>
internal sealed class MiningContourBudget
{
    private sealed class Amount
    {
        public double Original;
        public double Lost;
    }

    private readonly Dictionary<string, Amount> m_mine = new(StringComparer.Ordinal);
    private readonly Dictionary<(Tile2i, string), Amount> m_squares = new();
    private readonly List<Amount> m_changed = new();
    private readonly double m_squareLimit, m_mineLimit;
    private readonly bool m_rockScan;
    internal double AdditionalLoss { get; private set; }

    internal MiningContourBudget(int quality, HashSet<string> targets)
    {
        m_rockScan = targets.Count == 1 && targets.Contains("Product_Rock");
        (m_squareLimit, m_mineLimit) = quality switch
        {
            1 => (0.02, 0.001),
            2 => (0.05, 0.0025),
            3 => (0.10, 0.005),
            4 => (0.20, 0.01),
            _ => (0d, 0d)
        };
        foreach (string product in targets) m_mine.Add(product, new Amount());
    }

    internal double WasteSaved { get; private set; }
    internal bool HasLoss => m_changed.Count != 0;
    internal bool WorthRemoving => WasteSaved > 0 && WasteSaved >= 5 * AdditionalLoss;

    internal void Record(Tile2i square, CapturedTerrainColumn column, float floor)
    {
        int count = column.MiningLayerCount(m_rockScan);
        for (int i = 0; i < count; i++)
        {
            var layer = column.LayerAt(i);
            if (layer.Top <= floor) break;
            if (layer.IsBedrock || !m_mine.TryGetValue(layer.ProductId, out var mine)) continue;
            var key = (square, layer.ProductId);
            if (!m_squares.TryGetValue(key, out var local))
                m_squares.Add(key, local = new Amount());
            double depth = layer.Top - Math.Max(layer.Bottom, floor);
            mine.Original += depth;
            local.Original += depth;
        }
    }

    internal void BeginTrial()
    {
        foreach (var amount in m_changed) amount.Lost = 0;
        m_changed.Clear();
        WasteSaved = AdditionalLoss = 0;
    }

    // Always check the cumulative shortfall against the original plan. The
    // five-to-one trade is incremental, relative to the last accepted outline.
    internal bool Compare(Tile2i square, CapturedTerrainColumn column,
        float original, float accepted, float proposed)
    {
        if (proposed == accepted && proposed <= original) return true;
        int count = column.MiningLayerCount(m_rockScan);
        for (int i = 0; i < count; i++)
        {
            var layer = column.LayerAt(i);
            if (layer.Top <= Math.Min(original, Math.Min(accepted, proposed))) break;
            float next = Math.Min(layer.Top, Math.Max(layer.Bottom, proposed));
            float prior = Math.Min(layer.Top, Math.Max(layer.Bottom, accepted));
            if (!layer.IsBedrock && m_mine.TryGetValue(layer.ProductId, out var mine))
            {
                double lost = next - Math.Max(layer.Bottom, original);
                if (lost <= 0) continue;
                if (m_squareLimit == 0) return false;
                var local = m_squares[(square, layer.ProductId)];
                if (local.Lost == 0) m_changed.Add(local);
                if (mine.Lost == 0) m_changed.Add(mine);
                local.Lost += lost;
                mine.Lost += lost;
                if (local.Lost > m_squareLimit * local.Original || mine.Lost > m_mineLimit * mine.Original)
                    return false;
                AdditionalLoss += Math.Max(0, next - Math.Max(prior, original));
            }
            else if (layer.IsBedrock || layer.ProductId == "Product_Rock" || layer.ProductId == "Product_Dirt")
                WasteSaved += next - prior;
        }
        return true;
    }
}
