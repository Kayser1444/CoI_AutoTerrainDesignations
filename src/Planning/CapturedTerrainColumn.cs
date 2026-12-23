using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Access;

namespace AutoTerrainDesignations.Planning
{
    /// <summary>
    /// Primitive full-column facts. Thickness and cumulative resource depth are
    /// captured independently of float elevation endpoints: subtracting the latter
    /// would change the legacy mining arithmetic. No prototype or world reference.
    /// </summary>
    internal readonly struct CapturedTerrainLayer
    {
        public readonly string MaterialId;
        public readonly string ProductId;
        public readonly float Top;
        public readonly float Bottom;
        public readonly float Thickness;
        public readonly float ResourceDepth;
        public readonly float Slope;
        public readonly bool IsBedrock;

        public CapturedTerrainLayer(string materialId, string productId,
            float top, float bottom, float thickness, float resourceDepth,
            float slope, bool isBedrock)
        {
            MaterialId = materialId;
            ProductId = productId;
            Top = top;
            Bottom = bottom;
            Thickness = thickness;
            ResourceDepth = resourceDepth;
            Slope = slope;
            IsBedrock = isBedrock;
        }
    }

    internal sealed class CapturedTerrainColumn
    {
        public readonly float SurfaceHeight;
        public readonly bool IsOcean;
        public readonly bool IsRetained;
        private readonly CapturedTerrainLayer[] m_layers;
        public int LayerCount => m_layers.Length;
        public CapturedTerrainLayer LayerAt(int index) => m_layers[index];

        public CapturedTerrainColumn(float surfaceHeight, bool isOcean,
            IEnumerable<CapturedTerrainLayer> layers, bool isRetained = false)
        {
            SurfaceHeight = surfaceHeight;
            IsOcean = isOcean;
            IsRetained = isRetained;
            m_layers = new List<CapturedTerrainLayer>(layers).ToArray();
        }

        // The game appends one synthetic bedrock layer after the stored
        // layers. A stored layer may itself be bedrock, even above an ore body.
        // Partial fixture columns without a synthetic bottom keep all layers.
        public int MiningLayerCount(bool stopAtFirstBedrock)
        {
            if (stopAtFirstBedrock)
                for (int i = 0; i < m_layers.Length; i++)
                    if (m_layers[i].IsBedrock) return i;
            return m_layers.Length > 0 && m_layers[m_layers.Length - 1].IsBedrock
                ? m_layers.Length - 1 : m_layers.Length;
        }

        public bool TryGetBedrockTop(out float top, bool stopAtFirstBedrock = true)
        {
            int boundary = MiningLayerCount(stopAtFirstBedrock);
            if (boundary == m_layers.Length)
            {
                top = 0f;
                return false;
            }
            // Consecutive bedrock at the bottom is one continuous floor.
            while (boundary > 0 && m_layers[boundary - 1].IsBedrock) boundary--;
            top = m_layers[boundary].Top;
            return true;
        }

        // Preserve the existing access replay representation and its numeric
        // endpoints while both live consumers use the same primitive collector.
        public AccessTerrainColumn ToAccessColumn()
        {
            var layers = new AccessTerrainLayer[m_layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                CapturedTerrainLayer layer = m_layers[i];
                layers[i] = new AccessTerrainLayer(layer.Top, layer.Bottom,
                    layer.Slope, layer.MaterialId);
            }
            return new AccessTerrainColumn(layers);
        }

        public bool TryGetSlope(float elevation, out float slope)
        {
            for (int i = 0; i < m_layers.Length; i++)
            {
                CapturedTerrainLayer layer = m_layers[i];
                if (elevation > layer.Top + 0.0001f
                    || (elevation <= layer.Bottom + 0.0001f
                        && i < m_layers.Length - 1)) continue;
                slope = layer.Slope;
                return true;
            }
            slope = 0f;
            return false;
        }
    }
}
