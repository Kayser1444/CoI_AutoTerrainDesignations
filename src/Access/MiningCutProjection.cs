using System;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    /// <summary>March a mining cut through successive terrain columns.</summary>
    internal sealed class MiningCutProjection
    {
        private const float Diagonal = 1.41421356f;
        private readonly Func<Tile2i, float, AccessTerrainColumn?> m_columnAt;
        private readonly float m_fallbackSlope;

        internal MiningCutProjection(
            Func<Tile2i, float, AccessTerrainColumn?> columnAt,
            float fallbackSlope)
        {
            m_columnAt = columnAt;
            m_fallbackSlope = fallbackSlope;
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
            AccessTerrainColumn? column = m_columnAt(tile, height);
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
            if (dy == 1)
                return Advance(tile, currentRow[dx - 1]);
            if (dx == 1)
                return Advance(tile, previousRow[dx]);
            return Advance(tile, previousRow[dx - 1], Diagonal);
        }
    }
}
