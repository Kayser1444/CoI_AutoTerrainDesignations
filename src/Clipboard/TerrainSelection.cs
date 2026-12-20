// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.UiState;

namespace AutoTerrainDesignations.Clipboard;

/// <summary>One tool's filtered world cells. Highlight and capture share these exact origins.</summary>
internal sealed class TerrainSelection
{
    private readonly Action<string, bool> m_save;
    private readonly string m_key;
    private readonly bool[] m_enabled = new bool[(int)TerrainDesignationKind.Farmland + 1];
    private readonly Dictionary<Tile2i, TerrainDesignationSample> m_cells = new();
    private RectangleTerrainArea2i m_bounds;
    private bool m_dirty;

    public IReadOnlyDictionary<Tile2i, TerrainDesignationSample> Cells => m_cells;
    public event Action<Tile2i, TerrainDesignationSample?>? HighlightChanged;
    public bool PreferTerrain { get; private set; }

    public TerrainSelection(HudStateManager hud, bool isCut)
        : this(hud, isCut ? "Cut" : "Copy") { }

    public TerrainSelection(HudStateManager hud, string tool)
        : this(tool, hud.GetFilterBoxState_Entities, (key, value) => hud.SetFilterBoxState_Entities(key, value)) { }

    internal TerrainSelection(bool isCut, Func<string, bool?> load, Action<string, bool> save)
        : this(isCut ? "Cut" : "Copy", load, save) { }

    internal TerrainSelection(string tool, Func<string, bool?> load, Action<string, bool> save)
    {
        m_save = save;
        m_key = "ATD.Terrain." + tool + ".";
        PreferTerrain = load(m_key + "TerrainOnly") ?? false;
        foreach (TerrainDesignationKind type in Enum.GetValues(typeof(TerrainDesignationKind)))
            m_enabled[(int)type] = load(m_key + type) ?? true;
    }

    // Entering from a designation tool temporarily selects Terrain. Only an
    // explicit toggle should change the default for later toolbar openings.
    public void RememberMode(bool terrain)
    {
        m_save(m_key + "TerrainOnly", terrain);
        PreferTerrain = terrain;
    }

    public bool this[TerrainDesignationKind type]
    {
        get => m_enabled[(int)type];
        set
        {
            m_save(m_key + type, value);
            m_enabled[(int)type] = value;
            m_dirty = true;
        }
    }

    // AreaSelectionTool applies its displacement budget before this preprocessor.
    // Its initial mouse-down rectangle has zero size and still selects one cell.
    public static RectangleTerrainArea2i Align(RectangleTerrainArea2i area)
    {
        var min = TerrainDesignation.GetOrigin(area.Origin);
        var max = TerrainDesignation.GetOrigin(area.IsEmpty ? area.Origin : area.PlusXyTileIncl);
        const int size = TerrainDesignationPattern.CellSize;
        return new RectangleTerrainArea2i(min, max - min + new RelTile2i(size, size));
    }

    public void Refresh(RectangleTerrainArea2i area, IReadOnlyDictionary<Tile2i, int> farmland,
        Func<Tile2i, TerrainDesignationSample?> readOrdinary)
    {
        // Release must recheck even the part of the drag that hasn't moved.
        m_dirty = true;
        Preview(area, tile => ReadSource(tile, farmland, readOrdinary));
    }

    public void InvalidatePreview() => m_dirty = true;

    public void UpdatePreviewCell(Tile2i tile, TerrainDesignationSample? sample)
    {
        if (m_bounds.ContainsTile(tile)) SetCell(tile, sample);
    }

    public void Clear()
    {
        if (HighlightChanged != null)
            foreach (var tile in m_cells.Keys) HighlightChanged(tile, null);
        m_cells.Clear();
        m_bounds = default;
        m_dirty = false;
    }

    public void Preview(RectangleTerrainArea2i area, Func<Tile2i, TerrainDesignationSample?> read)
    {
        var bounds = Align(area);
        if (!m_dirty && bounds == m_bounds) return;
        var overlap = bounds.Intersect(m_bounds);
        if (overlap.IsEmpty) Clear();
        else VisitOutside(m_bounds, overlap, null);
        VisitOutside(bounds, m_dirty ? default : overlap, read);
        m_bounds = bounds;
        m_dirty = false;
    }

    // Visit only the strips that entered or left the rectangle this frame.
    // A null reader removes cells without consulting the world or snapshot.
    private void VisitOutside(RectangleTerrainArea2i area, RectangleTerrainArea2i overlap,
        Func<Tile2i, TerrainDesignationSample?>? read)
    {
        var min = area.Origin;
        var max = area.PlusXyCoordExcl;
        if (overlap.IsEmpty)
        {
            Visit(min.X, min.Y, max.X, max.Y);
            return;
        }
        var a = overlap.Origin;
        var b = overlap.PlusXyCoordExcl;
        Visit(min.X, min.Y, a.X, max.Y);
        Visit(b.X, min.Y, max.X, max.Y);
        Visit(a.X, min.Y, b.X, a.Y);
        Visit(a.X, b.Y, b.X, max.Y);

        void Visit(int x0, int y0, int x1, int y1)
        {
            if (y0 == y1) return;
            for (int x = x0; x < x1; x += TerrainDesignationPattern.CellSize)
            for (int y = y0; y < y1; y += TerrainDesignationPattern.CellSize)
            {
                var tile = new Tile2i(x, y);
                SetCell(tile, read?.Invoke(tile));
            }
        }
    }

    private void SetCell(Tile2i tile, TerrainDesignationSample? value)
    {
        if (value is { } sample && this[sample.OriginalType])
        {
            if (m_cells.TryGetValue(tile, out var old) && old.OriginalType == sample.OriginalType
                && old.Targets == sample.Targets) return;
            m_cells[tile] = sample;
            HighlightChanged?.Invoke(tile, sample);
        }
        else if (m_cells.Remove(tile)) HighlightChanged?.Invoke(tile, null);
    }

    internal static TerrainDesignationSample? ReadSource(Tile2i origin, IReadOnlyDictionary<Tile2i, int> farmland,
        Func<Tile2i, TerrainDesignationSample?> readOrdinary) =>
        farmland.TryGetValue(origin, out int h)
            ? new TerrainDesignationSample(origin.X, origin.Y, TerrainDesignationKind.Farmland, (h, h, h, h))
            : readOrdinary(origin);

    public TerrainDesignationPattern? Capture() => TerrainDesignationPattern.Capture(m_cells.Values, out _);
}
