using System;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    /// <summary>March a mining cut through successive terrain columns.</summary>
    internal sealed class MiningCutProjection
    {
        private const float Diagonal = 1.41421356f;
        private readonly Func<Tile2i, float, AccessTerrainColumn?>? m_columnAt;
        private readonly Func<Tile2i, float, ArraySegment<AccessTerrainLayer>>? m_markerLayers;
        private readonly float m_fallbackSlope;
        private readonly bool m_integrateLayers;

        internal MiningCutProjection(
            Func<Tile2i, float, AccessTerrainColumn?> columnAt,
            float fallbackSlope, bool integrateLayers = false)
        {
            m_columnAt = columnAt;
            m_fallbackSlope = fallbackSlope;
            m_integrateLayers = integrateLayers;
        }

        internal MiningCutProjection(float fallbackSlope,
            Func<Tile2i, float, ArraySegment<AccessTerrainLayer>> markerLayers)
        {
            m_fallbackSlope = fallbackSlope;
            m_markerLayers = markerLayers;
        }

        // The fallback is the minimum slope over all terrain materials.
        // Even a bank made entirely of that material rises above the highest
        // relevant tile at this distance. Allow an extra step for rounding.
        internal int MaximumReach(float plannedHeight, float highestTerrain)
        {
            if (m_fallbackSlope <= 0f)
                return int.MaxValue;
            double reach = Math.Ceiling(
                Math.Max(0d, (double)highestTerrain - plannedHeight) / m_fallbackSlope);
            return reach >= int.MaxValue - 1 ? int.MaxValue : (int)reach + 1;
        }

        internal float Advance(Tile2i tile, float height, float distance = 1f)
        {
            if (m_markerLayers != null)
                return AccessTerrainColumn.AdvanceCutMarker(m_markerLayers(tile, height), height, distance, m_fallbackSlope);
            AccessTerrainColumn? column = m_columnAt!(tile, height);
            if (m_integrateLayers && column != null)
                return column.AdvanceCutMarker(height, distance, m_fallbackSlope);
            float slope = column != null
                && column.TryGetNormalSlopeAt(height, out float sampled, out _)
                && sampled > 0f ? sampled : m_fallbackSlope;
            return height + distance * slope;
        }

        // One-based distances. Follow the existing octile path back toward
        // the corner, retaining only the previous row and the current row.
        internal float AdvanceCorner(
            Tile2i tile, int dx, int dy, float plannedHeight,
            float[] previousRow, float[] currentRow)
        {
            if (dx == 1 && dy == 1)
                return Advance(tile, plannedHeight, Diagonal);
            float previous = dy == 1 ? currentRow[dx - 1]
                : dx == 1 ? previousRow[dx] : previousRow[dx - 1];
            // A marker can only inherit a cut from a predecessor in solid ground.
            if (float.IsPositiveInfinity(previous)) return previous;
            return Advance(tile, previous, dx == 1 || dy == 1 ? 1f : Diagonal);
        }
    }
}
