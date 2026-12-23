// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Threading;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Collections.ReadonlyCollections;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Physics;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Vanilla registers the structural vertices on construction and clears
    // a shared vertex only when its last supporting entity goes away.
    private static TileFlagReporter? RetainingVertices(TerrainManager terrain)
        => (terrain.m_physicsSimulator as TerrainPhysicsSimulator)?.m_disabledPhysicsReporter;

    // Rays need the interfaces and slopes, without product IDs, resource
    // depths or a planning snapshot per tile. Only offsets survive a resize.
    private sealed class DisturbanceColumns
    {
        private readonly Dictionary<Tile2i, (int First, int Count)> m_ranges = new();
        private AccessTerrainLayer[] m_layers = Array.Empty<AccessTerrainLayer>();
        private int m_length;

        public void Clear()
        {
            m_ranges.Clear();
            m_length = 0;
        }

        public ArraySegment<AccessTerrainLayer> Get(TerrainManager terrain, Tile2i tile, DisturbanceTiming? timing)
        {
            if (!m_ranges.TryGetValue(tile, out var range))
            {
                long start = timing == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
                int first = m_length;
                float top = terrain.GetHeight(tile).Value.ToFloat();
                var layers = terrain.EnumerateLayers(terrain.GetTileIndex(tile));
                while (layers.MoveNext())
                {
                    var layer = layers.Current;
                    float bottom = top - layer.Thickness.Value.ToFloat();
                    if (m_length == m_layers.Length)
                        Array.Resize(ref m_layers, Math.Max(256, m_length * 2));
                    m_layers[m_length++] = new AccessTerrainLayer(top, bottom,
                        GetCutMaterialSlope(layer.SlimId.ToFull(terrain)), string.Empty);
                    top = bottom;
                }
                range = (first, m_length - first);
                m_ranges.Add(tile, range);
                if (timing != null)
                {
                    timing.SamplingTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
                    timing.Columns++;
                }
            }
            return new ArraySegment<AccessTerrainLayer>(m_layers, range.First, range.Count);
        }
    }

    // Keep each terrain sample stable across render slices. Nearby rays
    // share compact pages, so a sparse overlay needs no map-sized copy.
    private sealed class DisturbanceHeights
    {
        private readonly int m_width, m_columns;
        private readonly ReadOnlyArray<HeightTilesF> m_source;
        private readonly float?[][] m_pages;
        private readonly DisturbanceTiming? m_timing;

        public DisturbanceHeights(RelTile2i size, ReadOnlyArray<HeightTilesF> source, DisturbanceTiming? timing)
        {
            m_width = size.X;
            m_columns = (size.X + 31) / 32;
            m_pages = new float?[m_columns * ((size.Y + 31) / 32)][];
            m_source = source;
            m_timing = timing;
        }

        public float Get(Tile2i tile)
        {
            int index = (tile.Y >> 5) * m_columns + (tile.X >> 5);
            var page = m_pages[index];
            if (page == null)
            {
                m_pages[index] = page = new float?[1024];
                if (m_timing != null) m_timing.HeightPages++;
            }
            ref float? sample = ref page[(tile.Y & 31) * 32 + (tile.X & 31)];
            if (sample.HasValue) return sample.Value;
            long start = m_timing == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
            float height = m_source[tile.Y * m_width + tile.X].Value.ToFloat();
            sample = height;
            if (m_timing != null)
            {
                m_timing.SamplingTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
                m_timing.Heights++;
            }
            return height;
        }
    }

    // The corner grid uses one-based distances. Each octile path starts
    // at (1,1), follows the first row or column, then continues diagonally.
    // A blocked prefix cannot supply material to any of its descendants.
    private static IEnumerable<(Tile2i Tile, float Height)> DisturbanceFillCorner(
        Tile2i corner, int sx, int sy, Tile2i mapMax, float originHeight, float slope,
        Func<Tile2i, float> ground, IReadOnlyDictionary<Tile2i, float> previousFill,
        DisturbanceTiming? timing = null, ProjectionPass? projectionPass = null,
        Func<Tile2i, bool>? retained = null)
    {
        int width = sx > 0 ? mapMax.X - corner.X + 1 : corner.X;
        int height = sy > 0 ? mapMax.Y - corner.Y + 1 : corner.Y;
        if (width <= 0 || height <= 0)
            yield break;

        for (int side = 0; side < 2; side++)
        {
            // Only the first side owns the shared main diagonal.
            int count = side == 0 ? width : height;
            for (int offset = side; offset < count; offset++)
            {
                int dx = 1 + (side == 0 ? offset : 0);
                int dy = 1 + (side == 1 ? offset : 0);
                bool reachedStart = false;
                for (; dx <= width && dy <= height; dx++, dy++)
                {
                    var tile = new Tile2i(corner.X + sx * dx - (sx > 0 ? 1 : 0),
                        corner.Y + sy * dy - (sy > 0 ? 1 : 0));
                    float distance = Math.Max(dx, dy) + Math.Min(dx, dy) * 0.41421356f;
                    float surface = originHeight - distance * slope;
                    bool hasFill = previousFill.TryGetValue(tile, out float filled);
                    projectionPass?.Sample(AccessSideRayOperation.Fill, tile, hasFill ? filled : null);
                    if (timing != null)
                        timing.FillCells++;
                    if (retained?.Invoke(tile) == true || (hasFill && surface <= filled) || surface <= ground(tile))
                        break;
                    reachedStart = true;
                    yield return (tile, surface);
                }
                if (!reachedStart)
                {
                    if (offset == 0)
                        yield break;
                    break;
                }
            }
        }
    }

    // A remote mountain can only extend a corner that could
    // actually reach that mountain at the shallowest known cut slope.
    private sealed class DisturbanceCutBounds
    {
        private const int Size = 32;
        private readonly int m_width, m_height, m_columns;
        private readonly float[] m_peaks;
        private readonly int[] m_changed, m_captured;
        private int m_version = 1;
        public int Version => Volatile.Read(ref m_version);
        private float m_highest = float.MinValue;

        public DisturbanceCutBounds(RelTile2i size)
        {
            m_width = size.X;
            m_height = size.Y;
            m_columns = (m_width + Size - 1) / Size;
            m_peaks = new float[m_columns * ((m_height + Size - 1) / Size)];
            m_changed = new int[m_peaks.Length];
            m_captured = new int[m_peaks.Length];
            for (int i = 0; i < m_changed.Length; i++) m_changed[i] = 1;
        }

        // The simulation owns this slice. Publish the batch number after all
        // writes. A change during a sliced job remains visible to the next edit.
        public void Invalidate(ReadOnlyArraySlice<Tile2iAndIndex> tiles)
        {
            int version = Version + 1;
            foreach (var tile in tiles)
                Volatile.Write(ref m_changed[tile.Y / Size * m_columns + tile.X / Size], version);
            Volatile.Write(ref m_version, version);
        }

        public void InvalidateVertex(Tile2iAndIndex tile)
        {
            int version = Version + 1;
            Volatile.Write(ref m_changed[tile.Y / Size * m_columns + tile.X / Size], version);
            Volatile.Write(ref m_version, version);
        }

        public bool Changed(Tile2i tile, int since)
            => Volatile.Read(ref m_changed[tile.Y / Size * m_columns + tile.X / Size]) > since;

        public bool Changed(Tile2i corner, int sx, int sy, int reach, int since)
        {
            int minX = Math.Max(0, sx > 0 ? corner.X : corner.X - reach);
            int minY = Math.Max(0, sy > 0 ? corner.Y : corner.Y - reach);
            int maxX = Math.Min(m_width, sx > 0 ? corner.X + reach : corner.X);
            int maxY = Math.Min(m_height, sy > 0 ? corner.Y + reach : corner.Y);
            return ChangedRectangle(minX, minY, maxX, maxY, since);
        }

        public bool ChangedRectangle(int left, int top, int right, int bottom, int since)
        {
            int minX = Math.Max(0, left), minY = Math.Max(0, top);
            int maxX = Math.Min(m_width, right), maxY = Math.Min(m_height, bottom);
            for (int y = minY / Size; y * Size < maxY; y++)
            for (int x = minX / Size; x * Size < maxX; x++)
                if (Volatile.Read(ref m_changed[y * m_columns + x]) > since) return true;
            return false;
        }

        public IEnumerable<int> Capture(ReadOnlyArray<HeightTilesF> heights)
        {
            m_highest = float.MinValue;
            for (int y = 0; y < m_height; y += Size)
            {
                for (int x = 0; x < m_width; x += Size)
                {
                    int index = y / Size * m_columns + x / Size;
                    int version = Volatile.Read(ref m_changed[index]);
                    if (m_captured[index] == version)
                    {
                        m_highest = Math.Max(m_highest, m_peaks[index]);
                        continue;
                    }
                    int high = int.MinValue;
                    int width = Math.Min(Size, m_width - x);
                    for (int row = y; row < Math.Min(m_height, y + Size); row++)
                    {
                        int start = row * m_width + x;
                        for (int i = start; i < start + width; i++)
                            high = Math.Max(high, heights[i].Value.RawValue);
                    }
                    float peak = Fix32.FromRaw(high).ToFloat();
                    m_peaks[index] = peak;
                    m_captured[index] = version;
                    m_highest = Math.Max(m_highest, peak);
                }
                yield return y;
            }
        }

        public int Reach(Tile2i corner, int sx, int sy, float plannedHeight, MiningCutProjection cut,
            int[]? rowWidths = null)
        {
            int limit = Math.Min(Math.Max(m_width, m_height), cut.MaximumReach(plannedHeight, m_highest));
            if (rowWidths != null) Array.Clear(rowWidths, 0, limit + 1);
            int minX = Math.Max(0, sx > 0 ? corner.X : corner.X - limit);
            int minY = Math.Max(0, sy > 0 ? corner.Y : corner.Y - limit);
            int maxX = Math.Min(m_width, sx > 0 ? corner.X + limit : corner.X);
            int maxY = Math.Min(m_height, sy > 0 ? corner.Y + limit : corner.Y);
            int reach = 0;
            for (int y = minY / Size; y * Size < maxY; y++)
            for (int x = minX / Size; x * Size < maxX; x++)
            {
                float peak = m_peaks[y * m_columns + x];
                if (peak <= plannedHeight)
                    continue;
                // Distance in either axis is a lower bound on octile travel.
                int dx = sx > 0 ? x * Size - corner.X + 1 : corner.X - (x + 1) * Size + 1;
                int dy = sy > 0 ? y * Size - corner.Y + 1 : corner.Y - (y + 1) * Size + 1;
                int possible = cut.MaximumReach(plannedHeight, peak);
                if (Math.Max(dx, dy) <= possible)
                {
                    int bound = Math.Min(possible, limit);
                    int lastX = Math.Min(dx + Size - 1, bound);
                    int lastY = Math.Min(dy + Size - 1, bound);
                    reach = Math.Max(reach, Math.Max(lastX, lastY));
                    if (rowWidths != null)
                        rowWidths[lastY] = Math.Max(rowWidths[lastY], lastX);
                }
            }
            // Every path to a candidate block stays inside the rectangle
            // from the corner to that block. Keep those rectangles' union,
            // including the entire predecessor row needed by AdvanceCorner.
            if (rowWidths != null)
                for (int row = reach - 1; row > 0; row--)
                    rowWidths[row] = Math.Max(rowWidths[row], rowWidths[row + 1]);
            return reach;
        }
    }
}
