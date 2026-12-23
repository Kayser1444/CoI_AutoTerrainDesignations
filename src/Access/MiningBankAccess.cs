// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Access;

// A shared corner can release a mining job without providing a driveable
// floor. Check the last approach to that job on the bank left by excavation.
internal sealed class MiningBankAccess
{
    private readonly int m_radius;
    private readonly Func<Tile2i, float> m_surface;
    private readonly MiningCutProjection m_cut;
    private readonly Func<Tile2i, bool> m_retained;
    private readonly ProjectedVehicleFloor m_after;
    private readonly Dictionary<Tile2i, float> m_lowered = new();
    private readonly Queue<Tile2i> m_queue = new();
    private readonly HashSet<Tile2i> m_tested = new();
    internal readonly HashSet<Tile2i> Reachable = new();

    internal MiningBankAccess(int width, Func<Tile2i, float> surface, MiningCutProjection cut,
        Func<Tile2i, bool> retained)
    {
        m_radius = width / 2;
        m_surface = surface;
        m_cut = cut;
        m_retained = retained;
        // The planned floor already checks obstacles and target conflicts.
        m_after = new ProjectedVehicleFloor(width, 0.5f, Height, _ => false);
    }

    private float Height(Tile2i tile) => m_lowered.TryGetValue(tile, out float h) ? h : m_surface(tile);

    // Reuse the scratch space for successive candidates. Yield work to the
    // tower's time slice during both the collapse projection and the walk.
    internal IEnumerable<Tile2i> Trace(Tile2i origin, int reach,
        IReadOnlyDictionary<Tile2i, AccessHeightProfile> profiles, IReadOnlyDictionary<Tile2i, uint> digs,
        HashSet<Tile2i> ground, ProjectedVehicleFloor planned)
    {
        m_lowered.Clear();
        m_queue.Clear();
        m_tested.Clear();
        Reachable.Clear();
        var center = origin.AddXy(2);
        // Start outside bucket range, with a halo for the full footprint
        // and the forward height samples used to check its slopes.
        int rim = 2 + reach + m_radius + 1;
        int halo = rim + m_radius + 1;
        int Distance(Tile2i p) => Math.Max(Math.Abs(p.X - center.X), Math.Abs(p.Y - center.Y));

        // Neighbouring cuts can sever the approach. Only unfinished mining
        // samples can lower the bank. Never create terrain to meet a target.
        int span = (halo + 2) / 4;
        for (int j = -span; j <= span; j++)
        for (int i = -span; i <= span; i++)
        {
            var cell = origin + new RelTile2i(i * 4, j * 4);
            if (!digs.TryGetValue(cell, out uint remaining)) continue;
            var profile = profiles[cell];
            for (int y = 0; y <= 4; y++)
            for (int x = 0; x <= 4; x++)
            {
                if ((remaining & (1u << (y * 5 + x))) == 0) continue;
                var tile = cell + new RelTile2i(x, y);
                float target = profile.GetHeight2NumeratorAt(x, y) / 32f;
                if (Distance(tile) > halo || !(target < Height(tile))) continue;
                m_lowered[tile] = target;
                m_queue.Enqueue(tile);
            }
            yield return cell;
        }

        // Propagate through connected material using the hazard predictor's
        // layer slopes. A supported vertex stops a slide at a retaining wall.
        while (m_queue.Count > 0)
        {
            var tile = m_queue.Dequeue();
            float h = m_lowered[tile];
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                var next = tile + new RelTile2i(x, y);
                if (Distance(next) > halo) continue;
                float top = Height(next);
                if (!(h < top) || m_retained(next)) continue;
                float after = m_cut.Advance(next, h, x * y == 0 ? 1f : 1.41421356f);
                if (after >= top - 0.00001f) continue;
                m_lowered[next] = after;
                m_queue.Enqueue(next);
            }
            yield return tile;
        }

        // A stand on a surviving island is useless. Require an unbroken
        // vehicle-width route from tower-reachable ground at the rim.
        void Visit(Tile2i tile)
        {
            if (Distance(tile) > rim || !m_tested.Add(tile) || !ground.Contains(tile)) return;
            int dx = tile.X - origin.X, dy = tile.Y - origin.Y;
            if (dx >= -m_radius && dx < 4 + m_radius && dy >= -m_radius && dy < 4 + m_radius) return;
            if (!planned.Fits(tile) || !m_after.Fits(tile)) return;
            Reachable.Add(tile);
            m_queue.Enqueue(tile);
        }

        for (int i = -rim; i <= rim; i++)
        {
            Visit(center + new RelTile2i(-rim, i));
            Visit(center + new RelTile2i(rim, i));
            Visit(center + new RelTile2i(i, -rim));
            Visit(center + new RelTile2i(i, rim));
            yield return center;
        }
        while (m_queue.Count > 0)
        {
            var tile = m_queue.Dequeue();
            Visit(tile.AddX(1));
            Visit(tile.AddX(-1));
            Visit(tile.AddY(1));
            Visit(tile.AddY(-1));
            yield return tile;
        }
    }
}
