// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Access;

// Fixed target sampling shared by route validation and incremental access
// reviews. A vehicle needs both forward slopes at every tile under its mask.
internal sealed class ProjectedVehicleFloor
{
    private readonly Dictionary<Tile2i, float> m_targets = new();
    private readonly int m_width;
    private readonly float m_limit;
    private readonly Func<Tile2i, float> m_surface;
    private readonly Func<Tile2i, bool> m_blocked;

    internal ProjectedVehicleFloor(int width, float maxStep, Func<Tile2i, float> surface,
        Func<Tile2i, bool> blocked)
    {
        m_width = Math.Max(1, width);
        m_limit = maxStep + 0.0001f;
        m_surface = surface;
        m_blocked = blocked;
    }

    internal void Add(Tile2i origin, AccessHeightProfile profile)
    {
        for (int y = 0; y <= 4; y++)
        for (int x = 0; x <= 4; x++)
        {
            var tile = origin + new RelTile2i(x, y);
            float h = profile.GetHeight2NumeratorAt(x, y) / 32f;
            // Numerators are integers and /32 is exact. A third matching
            // profile must not erase a conflict at a shared corner.
            m_targets[tile] = m_targets.TryGetValue(tile, out float prev) && prev != h
                ? float.NaN : h;
        }
    }

    private float Height(Tile2i tile) => m_targets.TryGetValue(tile, out float h) ? h : m_surface(tile);

    internal bool Fits(Tile2i center)
    {
        var corner = center + new RelTile2i(-(m_width / 2), -(m_width / 2));
        for (int y = 0; y < m_width; y++)
        for (int x = 0; x < m_width; x++)
        {
            var p = corner + new RelTile2i(x, y);
            if (m_blocked(p)) return false;
            float h = Height(p);
            // Includes NaN for missing terrain or incompatible target samples.
            if (!(Math.Abs(h - Height(p.AddX(1))) <= m_limit)
                || !(Math.Abs(h - Height(p.AddY(1))) <= m_limit)) return false;
        }
        return true;
    }
}
