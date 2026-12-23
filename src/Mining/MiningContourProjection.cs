// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Planning;
using Mafi;

namespace AutoTerrainDesignations.Mining;

/// <summary>
/// Project the mine's cut on sealed terrain. Retained corners never move, so a
/// lane's path through intact material is reusable. Its stopping point against
/// earlier projected work must be evaluated again for each proposed layout.
/// </summary>
internal sealed class MiningContourProjection
{
    private sealed class Column
    {
        internal readonly Tile2i Square;
        internal readonly CapturedTerrainColumn Terrain;
        internal float Direct, Work, Original, Accepted;
        internal bool Removed, Tracked;
        internal float Floor => Removed ? Work : Math.Min(Direct, Work);

        internal Column(Tile2i tile, CapturedTerrainColumn terrain)
        {
            Square = new Tile2i(tile.X & ~3, tile.Y & ~3);
            Terrain = terrain;
            Direct = Work = Original = Accepted = terrain.SurfaceHeight;
        }
    }

    private sealed class Ray
    {
        internal readonly List<(Column Column, float Height)> Steps = new();
        internal bool Missing;
    }

    private readonly MiningRequest m_request;
    private readonly MiningPlan m_plan;
    private readonly Tile2i[] m_front;
    private readonly Action m_checkpoint;
    private readonly MiningContourBudget m_budget;
    private readonly MiningCutProjection m_cut;
    private readonly Dictionary<Tile2i, Column> m_columns = new();
    private readonly Dictionary<Tile2i, ArraySegment<AccessTerrainLayer>> m_layers = new();
    private readonly Dictionary<(Tile2i, int, int), Ray> m_rays = new();
    private readonly List<Column> m_tracked = new();
    private readonly float m_factor;
    private readonly HashSet<Tile2i> m_missingPages;
    private bool m_missing;

    internal MiningContourProjection(MiningRequest request, MiningPlan plan, Tile2i[] front,
        HashSet<string> targets, float factor, HashSet<Tile2i> missingPages, Action checkpoint)
    {
        m_request = request;
        m_plan = plan;
        m_front = front;
        m_factor = factor;
        m_missingPages = missingPages;
        m_checkpoint = checkpoint;
        m_budget = new MiningContourBudget(request.Policy.PurityLevel, targets);
        m_cut = new MiningCutProjection(request.Policy.FallbackMiningSlope * factor, LayersAt);
    }

    private Column? At(Tile2i tile)
    {
        if (m_columns.TryGetValue(tile, out var column)) return column;
        if (!m_request.IsValid(tile)) return null;
        if (!m_request.TryGetColumn(tile, out var terrain))
        {
            m_missing = true;
            m_missingPages.Add(MiningContour.Page(tile));
            return null;
        }
        m_columns.Add(tile, column = new Column(tile, terrain));
        return column;
    }

    private float Ground(Tile2i tile) => At(tile)?.Terrain.SurfaceHeight ?? float.NegativeInfinity;
    private bool Retained(Tile2i tile) => At(tile)?.Terrain.IsRetained == true;

    private ArraySegment<AccessTerrainLayer> LayersAt(Tile2i tile, float height)
    {
        var terrain = At(tile)?.Terrain;
        if (terrain == null || terrain.SurfaceHeight + 0.0001f < height) return default;
        if (m_layers.TryGetValue(tile, out var cached)) return cached;
        var layers = new AccessTerrainLayer[terrain.LayerCount];
        for (int i = 0; i < terrain.LayerCount; i++)
        {
            var layer = terrain.LayerAt(i);
            layers[i] = new AccessTerrainLayer(layer.Top, layer.Bottom, layer.Slope * m_factor, layer.MaterialId);
        }
        m_layers.Add(tile, cached = new ArraySegment<AccessTerrainLayer>(layers));
        return cached;
    }

    internal bool Initialize()
    {
        bool complete = true;
        foreach (var origin in m_plan.Depths.Keys)
        {
            m_checkpoint();
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                var column = At(origin + new RelTile2i(x, y));
                if (column == null) { complete = false; continue; }
                column.Direct = Math.Min(column.Direct, MiningSafety.Height(m_plan, origin, x, y));
            }
        }
        if (!Project() || !complete) return false;
        foreach (var column in m_columns.Values)
        {
            column.Original = column.Accepted = column.Floor;
            m_budget.Record(column.Square, column.Terrain, column.Original);
        }
        return true;
    }

    private void Track(Column column)
    {
        if (column.Tracked) return;
        column.Tracked = true;
        m_tracked.Add(column);
    }

    internal void SetRemoved(Tile2i origin, bool removed)
    {
        foreach (var tile in MiningPlanner.Cells(origin))
        {
            var column = m_columns[tile];
            Track(column);
            column.Removed = removed;
        }
    }

    internal bool Evaluate()
    {
        if (!Project()) return false;
        m_budget.BeginTrial();
        foreach (var c in m_tracked)
            if (!m_budget.Compare(c.Square, c.Terrain, c.Original, c.Accepted, c.Floor))
                return false;
        return m_budget.WorthRemoving;
    }

    internal double Savings => m_budget.WasteSaved;
    internal double AdditionalLoss => m_budget.AdditionalLoss;
    internal bool HasLoss => m_budget.HasLoss;

#if ATD_REPLAY_LAB
    // One final cut per source column, even where direct work and several banks overlap.
    internal IEnumerable<(Tile2i Tile, float Floor)> ProjectedCuts()
    {
        foreach (var pair in m_columns)
            if (pair.Value.Floor < pair.Value.Terrain.SurfaceHeight)
                yield return (pair.Key, pair.Value.Floor);
    }
#endif

    internal void Accept()
    {
        foreach (var column in m_tracked) column.Accepted = column.Floor;
    }

    private bool Project()
    {
        foreach (var c in m_tracked) c.Work = c.Terrain.SurfaceHeight;
        var live = m_plan.Depths;
        bool complete = true;
        foreach (var o in m_front)
        {
            if (!live.ContainsKey(o)) continue;
            bool west = !live.ContainsKey(o.AddX(-4)), east = !live.ContainsKey(o.AddX(4));
            bool north = !live.ContainsKey(o.AddY(-4)), south = !live.ContainsKey(o.AddY(4));
            // Match the inspector's lane order, then its connected corners.
            if (west) complete &= Face(o, -1, 0);
            if (east) complete &= Face(o, 1, 0);
            if (north) complete &= Face(o, 0, -1);
            if (south) complete &= Face(o, 0, 1);
            if (west && north) complete &= Trace(o, 0, 0, -1, -1);
            if (east && north) complete &= Trace(o, 4, 0, 1, -1);
            if (west && south) complete &= Trace(o, 0, 4, -1, 1);
            if (east && south) complete &= Trace(o, 4, 4, 1, 1);
        }
        return complete;
    }

    private bool Face(Tile2i o, int sx, int sy)
    {
        bool complete = true;
        for (int i = 0; i < 4; i++)
            complete &= Trace(o, sx == 0 ? i : sx > 0 ? 4 : 0, sy == 0 ? i : sy > 0 ? 4 : 0, sx, sy);
        return complete;
    }

    private bool Trace(Tile2i o, int x, int y, int sx, int sy)
    {
        var start = o + new RelTile2i(x, y);
        bool corner = sx != 0 && sy != 0;
        var key = (start, sx, sy);
        if (!m_rays.TryGetValue(key, out var ray))
        {
            ray = new Ray();
            m_missing = false;
            float height = MiningSafety.Height(m_plan, o, x, y);
            if (height < Ground(start) - 0.0001f && !Retained(start))
            {
                if (corner)
                {
                    var max = m_request.TerrainSize + new RelTile2i(-1, -1);
                    foreach (var sample in m_cut.ConnectedCorner(start, sx, sy, max, height, Ground, Retained))
                    {
                        if ((ray.Steps.Count & 255) == 0) m_checkpoint();
                        ray.Steps.Add((m_columns[sample.Tile], sample.Height));
                    }
                }
                else
                {
                    // Positive axes start on the boundary tile. Negative axes
                    // start one tile beyond it.
                    for (int i = sx > 0 || sy > 0 ? 0 : 1; ; i++)
                    {
                        var tile = start + new RelTile2i(i * sx, i * sy);
                        var column = At(tile);
                        if (column == null || column.Terrain.IsRetained) break;
                        height = m_cut.Advance(tile, height);
                        if (height >= column.Terrain.SurfaceHeight) break;
                        ray.Steps.Add((column, height));
                    }
                }
            }
            ray.Missing = m_missing;
            m_rays.Add(key, ray);
        }
        foreach (var (column, height) in ray.Steps)
        {
            if (height >= column.Work)
            {
                if (!corner && height >= 1f) return true;
                continue;
            }
            Track(column);
            column.Work = height;
        }
        return !ray.Missing;
    }
}
