// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Collections;
using Mafi.Numerics;

namespace AutoTerrainDesignations.Clipboard;

internal enum TerrainDragMode { Axis, Free, Grid }

/// <summary>Step in designation cells. Only the bounded list of centers needs terrain samples.</summary>
internal sealed class TerrainDragPositions
{
    private const int Size = TerrainDesignationPattern.CellSize;
    private readonly Func<int, int, int> m_sample;
    private readonly Lyst<Vector2i> m_offsets = new();
    private readonly List<TerrainPatternPlacement> m_copies = new();

    public TerrainDragPositions(Func<int, int, int> sample) => m_sample = sample;
    public IReadOnlyList<TerrainPatternPlacement> Copies => m_copies;
    public void Clear() => m_copies.Clear();
    internal static int Limit(int includedCells) => Math.Max(1, 16384 / includedCells);

    public bool Update(TerrainPatternPlacement start, int endX, int endY, TerrainDragMode mode, int gap, bool suppress)
    {
        var layout = start.Layout;
        var end = layout.AtCursor(endX, endY, 0).Center;
        int dx = (end.X - start.Center.X) / Size;
        int dy = (end.Y - start.Center.Y) / Size;
        int width = layout.Width / Size, height = layout.Height / Size;
        int limit = Limit(layout.Count);
        int count = 0;
        bool changed = false;
        if (mode == TerrainDragMode.Free)
        {
            PlacementStepCalculator.ComputeFreeAnglePositions(dx, dy, width, height, gap, m_offsets, limit);
            foreach (var offset in m_offsets) Add(offset.X, offset.Y);
        }
        else
        {
            if (mode == TerrainDragMode.Axis)
            {
                if ((long)Math.Abs(dx) * height >= (long)Math.Abs(dy) * width) dy = 0;
                else dx = 0;
            }
            int cols = Math.Abs(dx) / (width + gap) + 1;
            int rows = Math.Abs(dy) / (height + gap) + 1;
            int stepX = Math.Sign(dx) * (width + gap), stepY = Math.Sign(dy) * (height + gap);
            for (int x = 0; x < cols && count < limit; x++)
            for (int y = 0; y < rows && count < limit; y++)
                Add(x * stepX, y * stepY);
        }
        if (count < m_copies.Count)
        {
            m_copies.RemoveRange(count, m_copies.Count - count);
            changed = true;
        }
        return changed;

        void Add(int ox, int oy)
        {
            int i = count++;
            int x = start.Center.X + ox * Size, y = start.Center.Y + oy * Size;
            int level = i == 0 || suppress ? start.BaseElevation : m_sample(x, y);
            if (i < m_copies.Count && m_copies[i].Layout == layout && m_copies[i].Center == (x, y)
                && m_copies[i].BaseElevation == level) return;
            changed = true;
            var copy = i == 0 ? start : layout.AtCursor(x, y, level);
            if (i < m_copies.Count) m_copies[i] = copy;
            else m_copies.Add(copy);
        }
    }
}
