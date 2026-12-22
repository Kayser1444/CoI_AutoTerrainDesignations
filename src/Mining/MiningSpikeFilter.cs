using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining
{
    internal readonly struct MiningSpikeFilterParameters
    {
        public readonly float AllowedBedrockResidual;
        public readonly int MinimumBedrockNeighbors;

        public MiningSpikeFilterParameters(float allowedBedrockResidual,
            int minimumBedrockNeighbors)
        {
            AllowedBedrockResidual = Math.Max(0f, allowedBedrockResidual);
            MinimumBedrockNeighbors = Math.Max(1, Math.Min(8, minimumBedrockNeighbors));
        }

        public static MiningSpikeFilterParameters VanillaCorrection =>
            new MiningSpikeFilterParameters(4f, 8);
    }

    /// <summary>
    /// Derives a filtered ore interpretation without changing captured terrain facts.
    /// A cutoff is the lowest elevation at which selected ore remains visible to the
    /// ordinary mining planner.
    /// </summary>
    internal static class MiningSpikeFilter
    {
        private const float Epsilon = 0.0001f;

        internal static bool TryGetCutoff(MiningRequest request, Tile2i tile,
            CapturedTerrainColumn center, HashSet<string> targets, int floor,
            MiningSpikeFilterParameters parameters, out float cutoff)
        {
            cutoff = 0f;
            if (!request.Policy.FilterOreSpikes || targets.Count == 0
                || !center.TryGetBedrockTop(out float firstBedrock)) return false;

            // Compare like surfaces. A deeper base below an unrelated seam must
            // not turn a shallow target into a spike. Only use that base when
            // we can actually reach the selected product below the seam.
            int count = center.MiningLayerCount(request.IsRockScan);
            float deepest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var layer = center.LayerAt(i);
                if (layer.Top <= floor) break;
                if (!layer.IsBedrock && targets.Contains(layer.ProductId)) deepest = layer.Bottom;
            }
            if (float.IsPositiveInfinity(deepest)) return false;
            bool buried = deepest < firstBedrock;
            float reference = firstBedrock;
            if (buried && !center.TryGetBedrockTop(out reference, stopAtFirstBedrock: false)) return false;

            var neighbors = new List<float>(8);
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                Tile2i neighbor = tile + new RelTile2i(x, y);
                if (request.TryGetColumn(neighbor, out var column)
                    && column.TryGetBedrockTop(out float top, stopAtFirstBedrock: !buried))
                    neighbors.Add(top);
            }
            if (neighbors.Count < parameters.MinimumBedrockNeighbors) return false;

            neighbors.Sort();
            int middle = neighbors.Count / 2;
            float median = neighbors.Count % 2 == 0
                ? (neighbors[middle - 1] + neighbors[middle]) * 0.5f
                : neighbors[middle];
            float raise = median - reference - parameters.AllowedBedrockResidual;
            if (raise <= Epsilon) return false;
            cutoff = buried ? Math.Min(firstBedrock, deepest + raise) : deepest + raise;
            return true;
        }

        internal static float VisibleTargetThickness(CapturedTerrainLayer layer,
            bool isTarget, bool hasCutoff, float cutoff)
        {
            if (!isTarget) return 0f;
            if (!hasCutoff) return layer.Thickness;
            // Keep captured thickness verbatim when the complete layer remains.
            // Top-bottom subtraction is not guaranteed to reproduce the game's
            // independently captured thickness arithmetic.
            if (layer.Bottom >= cutoff - Epsilon) return layer.Thickness;
            return Math.Max(0f, Math.Min(layer.Thickness, layer.Top - cutoff));
        }
    }
}
