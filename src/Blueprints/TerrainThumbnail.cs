// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations.Blueprints;

/// <summary>Orthographic view of saved target surfaces. No world terrain or scene camera is needed.</summary>
internal sealed class TerrainThumbnail
{
    internal int Width { get; }
    internal int Height { get; }
    internal int Min { get; } = int.MaxValue;
    internal int Max { get; } = int.MinValue;
    internal byte[] Pixels { get; }

    // View the grid from 35 degrees around the vertical and 30 degrees above the horizontal.
    // XY and elevation are in terrain tiles, with four tiles along each designation edge.
    private const float CosYaw = .819152f, SinYaw = .5735764f, CosPitch = .8660254f, SinPitch = .5f;
    private const int Step = TerrainDesignationPattern.CellSize;
    private const int Samples = 2;

    private static float ProjectX(float x, float y) => CosYaw * x - SinYaw * y;
    private static float ProjectY(float x, float y, float z) => (SinYaw * x + CosYaw * y) * SinPitch - z * CosPitch;

    internal TerrainThumbnail(TerrainDesignationPattern pattern, int size, ColorRgba? mining = null,
        ColorRgba? dumping = null, ColorRgba? farmland = null, bool chevrons = true)
    {
        if (size < 4) throw new ArgumentOutOfRangeException(nameof(size));
        float left = float.MaxValue, right = float.MinValue, top = float.MaxValue, bottom = float.MinValue;
        foreach (var cell in pattern.Cells)
        {
            var (x, y) = cell.RelativeOrigin;
            var (nw, ne, se, sw) = cell.Deltas;
            Min = Math.Min(Min, Math.Min(Math.Min(nw, ne), Math.Min(se, sw)));
            Max = Math.Max(Max, Math.Max(Math.Max(nw, ne), Math.Max(se, sw)));
            left = Math.Min(left, ProjectX(x, y + Step));
            right = Math.Max(right, ProjectX(x + Step, y));
            Include(ProjectY(x, y, nw));
            Include(ProjectY(x + Step, y, ne));
            Include(ProjectY(x + Step, y + Step, se));
            Include(ProjectY(x, y + Step, sw));
        }
        void Include(float y)
        {
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y);
        }

        float scale = (size - 2) / Math.Max(right - left, bottom - top);
        Width = Math.Min(size, 2 + (int)Math.Ceiling((right - left) * scale));
        Height = Math.Min(size, 2 + (int)Math.Ceiling((bottom - top) * scale));
        var raster = new Raster(Width, Height, scale, Min, Max, chevrons);
        var gold = mining ?? new ColorRgba(255, 208, 64);
        var green = dumping ?? new ColorRgba(96, 192, 64);
        var farm = farmland ?? new ColorRgba(227, 170, 132);
        foreach (var cell in pattern.Cells)
        {
            var (x, y) = cell.RelativeOrigin;
            var (nw, ne, se, sw) = cell.Deltas;
            var center = Point(x + Step / 2, y + Step / 2, (nw + (float)ne + se + sw) / 4, .5f, .5f);
            var color = cell.OriginalType switch
            {
                Kind.Farmland => farm,
                Kind.Dumping => green,
                _ => gold
            };
            if (scale * Step < 1)
            {
                // A very long, narrow pattern can fall entirely between pixel centers.
                raster.Dot(center, color, cell.OriginalType == Kind.Leveling ? green : color);
                continue;
            }
            var a = Point(x, y, nw, 0, 0);
            var b = Point(x + Step, y, ne, 1, 0);
            var c = Point(x + Step, y + Step, se, 1, 1);
            var d = Point(x, y + Step, sw, 0, 1);
            // Use the same corner order and mean center height as DesignationData.
            // Splitting on the NE–SW diagonal gives Leveling a half of each color.
            raster.SetSlope(ne + se - nw - sw, sw + se - nw - ne);
            raster.Triangle(a, b, center, color);
            raster.Triangle(d, a, center, color);
            if (cell.OriginalType == Kind.Leveling) color = green;
            raster.Triangle(b, c, center, color);
            raster.Triangle(c, d, center, color);
        }
        Pixels = raster.Resolve();

        Vertex Point(int x, int y, float z, float u, float v) => new(
            ((ProjectX(x, y) - left) * scale + 1) * Samples,
            ((ProjectY(x, y, z) - top) * scale + 1) * Samples, z, u, v);
    }

    private readonly struct Vertex(float x, float y, float z, float u, float v)
    {
        internal readonly float X = x, Y = y, Z = z, U = u, V = v;
    }

    // Scratch data lives only for the duration of a render. The grid and chevrons
    // are drawn in cell coordinates so they follow the actual folds in the terrain.
    private sealed class Raster(int width, int height, float scale, int min, int max, bool chevrons)
    {
        private readonly int m_stride = width * Samples;
        private readonly float[] m_depth = new float[width * height * Samples * Samples];
        private readonly byte[] m_rgba = new byte[width * height * Samples * Samples * 4];
        private readonly float m_cellSize = scale * Step;
        private float m_upX, m_upY;

        internal void SetSlope(float x, float y)
        {
            float length = (float)Math.Sqrt(x * x + y * y);
            m_upX = length > 0 ? x / length : 0;
            m_upY = length > 0 ? y / length : 0;
        }

        internal void Dot(Vertex center, ColorRgba first, ColorRgba second)
        {
            int x = (int)center.X / Samples * Samples, y = (int)center.Y / Samples * Samples;
            for (int j = 0; j < Samples; j++)
            for (int i = 0; i < Samples; i++)
            {
                int index = (y + j) * m_stride + x + i;
                if (m_rgba[4 * index + 3] != 0 && center.Z < m_depth[index]) continue;
                m_depth[index] = center.Z;
                Shade(index * 4, i == 0 ? first : second, .9f, .5f, .5f);
            }
        }

        internal void Triangle(Vertex a, Vertex b, Vertex c, ColorRgba color)
        {
            float bx = b.X - a.X, by = b.Y - a.Y, cx = c.X - a.X, cy = c.Y - a.Y;
            float area = bx * cy - by * cx;
            if (Math.Abs(area) < 1e-7f) return;
            float inv = 1 / area;
            int x0 = (int)Math.Min(a.X, Math.Min(b.X, c.X)), x1 = (int)Math.Max(a.X, Math.Max(b.X, c.X));
            int y0 = (int)Math.Min(a.Y, Math.Min(b.Y, c.Y)), y1 = (int)Math.Max(a.Y, Math.Max(b.Y, c.Y));
            float du = b.U - a.U, dv = b.V - a.V, eu = c.U - a.U, ev = c.V - a.V;
            float dz = b.Z - a.Z, ez = c.Z - a.Z;
            // Each fan triangle covers half a unit of signed double area in UV.
            float dx = 2 * (dz * ev - ez * dv), dy = 2 * (du * ez - eu * dz);
            float light = .64f + .24f * (dx + .46f * dy) / (float)Math.Sqrt(1 + .3f * (dx * dx + dy * dy));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + .5f - a.X, py = y + .5f - a.Y;
                float s = (px * cy - py * cx) * inv, t = (py * bx - px * by) * inv;
                if (s < -1e-5f || t < -1e-5f || s + t > 1.00001f) continue;
                float z = a.Z + s * dz + t * ez;
                int index = y * m_stride + x;
                // On an orthographic ray from above, the highest surface is nearest.
                if (m_rgba[4 * index + 3] != 0 && z < m_depth[index]) continue;
                m_depth[index] = z;
                float u = a.U + s * du + t * eu, v = a.V + s * dv + t * ev;
                float elevation = min == max ? .55f : (z - min) / (max - min);
                Shade(index * 4, color, light + .34f * elevation, u, v);
            }
        }

        private void Shade(int pixel, ColorRgba color, float light, float u, float v)
        {
            float edge = Math.Min(Math.Min(u, 1 - u), Math.Min(v, 1 - v));
            float highlight = 0;
            if (m_cellSize >= 5 && edge < Math.Min(.04f, .7f / m_cellSize))
                light *= .35f;
            else if (m_cellSize >= 9 && edge < Math.Min(.072f, 1.7f / m_cellSize))
                highlight = .42f;
            else if (chevrons && m_cellSize >= 30 && (m_upX != 0 || m_upY != 0))
            {
                float along = (u - .5f) * m_upX + (v - .5f) * m_upY;
                float across = Math.Abs((u - .5f) * m_upY - (v - .5f) * m_upX);
                float tip = along + .53f * across;
                if (across < .185f && (Math.Abs(tip - .41f) < .02f || Math.Abs(tip + .31f) < .02f))
                    highlight = .61f;
            }
            light *= 1 - highlight;
            m_rgba[pixel] = (byte)Math.Min(255, color.R * light + 255 * highlight);
            m_rgba[pixel + 1] = (byte)Math.Min(255, color.G * light + 250 * highlight);
            m_rgba[pixel + 2] = (byte)Math.Min(255, color.B * light + 218 * highlight);
            m_rgba[pixel + 3] = 240;
        }

        // Resolve coverage separately from RGB to avoid black fringes at transparent edges.
        internal byte[] Resolve()
        {
            var result = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int count = 0, red = 0, green = 0, blue = 0;
                for (int j = 0; j < Samples; j++)
                for (int i = 0; i < Samples; i++)
                {
                    int p = ((y * Samples + j) * m_stride + x * Samples + i) * 4;
                    if (m_rgba[p + 3] == 0) continue;
                    count++;
                    red += m_rgba[p];
                    green += m_rgba[p + 1];
                    blue += m_rgba[p + 2];
                }
                if (count == 0) continue;
                int offset = ((height - 1 - y) * width + x) * 4;
                result[offset] = (byte)(red / count);
                result[offset + 1] = (byte)(green / count);
                result[offset + 2] = (byte)(blue / count);
                result[offset + 3] = (byte)(240 * count / (Samples * Samples));
            }
            return result;
        }
    }
}
