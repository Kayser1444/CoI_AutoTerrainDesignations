// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;

namespace AutoTerrainDesignations.Clipboard;

/// <summary>
/// Oriented view of an immutable pattern. Cell indices always refer to the
/// source, including after a turn. Only included cells occupy space.
/// </summary>
internal sealed class TerrainPatternLayout
{
    private readonly TerrainDesignationPattern m_pattern;
    private readonly bool m_swapAxes;
    private readonly bool m_reverseX;
    private readonly bool m_reverseY;

    public int Width => m_swapAxes ? m_pattern.Height : m_pattern.Width;
    public int Height => m_swapAxes ? m_pattern.Width : m_pattern.Height;
    public int Count => m_pattern.Cells.Count;

    // Vanilla reflects the local X axis and adds a half turn for the
    // opposite axis. Convert that local choice to our already rotated view.
    public TerrainPatternLayout FlipFromCamera(float yaw, bool opposite)
    {
        bool sideways = (yaw > 45f && yaw < 135f) || (yaw > 225f && yaw < 315f);
        bool halfTurn = sideways ^ m_swapAxes ^ opposite;
        return (halfTurn ^ m_swapAxes) ? FlipVertical() : FlipHorizontal();
    }

    public TerrainPatternLayout(TerrainDesignationPattern pattern) : this(pattern, false, false, false) { }

    private TerrainPatternLayout(TerrainDesignationPattern pattern, bool swapAxes, bool reverseX, bool reverseY)
    {
        m_pattern = pattern ?? throw new ArgumentNullException(nameof(pattern));
        m_swapAxes = swapAxes;
        m_reverseX = reverseX;
        m_reverseY = reverseY;
    }

    // In NW-origin coordinates, clockwise maps the current Y to reversed X
    // and the current X to Y. Compose those axes without copying any cells.
    public TerrainPatternLayout RotateClockwise() => new(m_pattern, !m_swapAxes, !m_reverseY, m_reverseX);

    // Both flips operate in the current layout's axes. The controller picks
    // the axis once, using the camera orientation at the time of the action.
    public TerrainPatternLayout FlipHorizontal() => new(m_pattern, m_swapAxes, !m_reverseX, m_reverseY);
    public TerrainPatternLayout FlipVertical() => new(m_pattern, m_swapAxes, m_reverseX, !m_reverseY);

    /// <summary>Position the full bounds using the hovered tile and one resolved reference elevation.</summary>
    public TerrainPatternPlacement AtCursor(int tileX, int tileY, int baseElevation)
        => new(this, tileX, tileY, baseElevation);

    public TerrainPatternCell this[int index]
    {
        get
        {
            var cell = m_pattern.Cells[index];
            var (x, y) = cell.RelativeOrigin;
            var (nw, ne, se, sw) = cell.Deltas;
            if (m_swapAxes)
            {
                (x, y) = (y, x);
                (ne, sw) = (sw, ne);
            }
            if (m_reverseX)
            {
                x = Width - TerrainDesignationPattern.CellSize - x;
                (nw, ne, se, sw) = (ne, nw, sw, se);
            }
            if (m_reverseY)
            {
                y = Height - TerrainDesignationPattern.CellSize - y;
                (nw, ne, se, sw) = (sw, se, ne, nw);
            }
            return new TerrainPatternCell((x, y), cell.OriginalType, (nw, ne, se, sw));
        }
    }
}

/// <summary>Translate cells on demand so cursor motion needs no new footprint or array of targets.</summary>
internal readonly struct TerrainPatternPlacement
{
    private readonly TerrainPatternLayout m_layout;
    public (int X, int Y) Origin { get; }
    public (int X, int Y) Center { get; }
    public int BaseElevation { get; }
    public int Count => m_layout.Count;
    internal TerrainPatternLayout Layout => m_layout;

    internal TerrainPatternPlacement(TerrainPatternLayout layout, int tileX, int tileY, int baseElevation)
    {
        m_layout = layout;
        BaseElevation = baseElevation;
        Origin = (SnapOrigin(tileX, layout.Width), SnapOrigin(tileY, layout.Height));
        Center = (checked(Origin.X + layout.Width / 2), checked(Origin.Y + layout.Height / 2));
    }

    // Round the desired minimum to a grid line. This centers odd spans on
    // a cell and even spans on a line. Exact ties go to the higher coordinate.
    private static int SnapOrigin(int tile, int span)
    {
        const int size = TerrainDesignationPattern.CellSize;
        long minimum = (long)tile - span / 2;
        return checked((int)((minimum + size / 2) & -size));
    }

    public TerrainDesignationSample this[int index]
    {
        get
        {
            var cell = m_layout[index];
            var (x, y) = cell.RelativeOrigin;
            var (nw, ne, se, sw) = cell.Deltas;
            checked
            {
                return new TerrainDesignationSample(Origin.X + x, Origin.Y + y, cell.OriginalType,
                    (BaseElevation + nw, BaseElevation + ne, BaseElevation + se, BaseElevation + sw));
            }
        }
    }
}
