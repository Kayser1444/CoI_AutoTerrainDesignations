// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTerrainDesignations.Clipboard;

internal enum TerrainDesignationKind
{
    Mining = 1,
    Dumping,
    Leveling,
    Farmland
}

/// <summary>One eligible world cell. Farmland supplies its flat intended final height.</summary>
internal readonly struct TerrainDesignationSample
{
    public (int X, int Y) Origin { get; }
    public TerrainDesignationKind OriginalType { get; }
    public (int NW, int NE, int SE, int SW) Targets { get; }

    public TerrainDesignationSample(int x, int y, TerrainDesignationKind originalType,
        (int NW, int NE, int SE, int SW) targets)
    {
        Origin = (x, y);
        OriginalType = originalType;
        Targets = targets;
    }
}

internal readonly struct TerrainPatternCell : IEquatable<TerrainPatternCell>
{
    public (int X, int Y) RelativeOrigin { get; }
    public TerrainDesignationKind OriginalType { get; }
    public (int NW, int NE, int SE, int SW) Deltas { get; }

    internal TerrainPatternCell((int X, int Y) relativeOrigin, TerrainDesignationKind originalType,
        (int NW, int NE, int SE, int SW) deltas)
    {
        RelativeOrigin = relativeOrigin;
        OriginalType = originalType;
        Deltas = deltas;
    }

    internal TerrainPatternCell(TerrainDesignationSample source, int minX, int minY, int reference)
    {
        OriginalType = source.OriginalType;
        var h = source.Targets;
        checked
        {
            RelativeOrigin = (source.Origin.X - minX, source.Origin.Y - minY);
            Deltas = (h.NW - reference, h.NE - reference, h.SE - reference, h.SW - reference);
        }
    }

    public bool Equals(TerrainPatternCell other) => RelativeOrigin == other.RelativeOrigin
        && OriginalType == other.OriginalType && Deltas == other.Deltas;

    public override bool Equals(object? obj) => obj is TerrainPatternCell other && Equals(other);
    public override int GetHashCode() => (RelativeOrigin, OriginalType, Deltas).GetHashCode();
}

/// <summary>Immutable footprint in tile units, ordered by X then Y. All heights are relative.</summary>
internal sealed class TerrainDesignationPattern : IEquatable<TerrainDesignationPattern>
{
    internal const int CellSize = 4;
    private readonly int m_hashCode;
    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<TerrainPatternCell> Cells { get; }

    private TerrainDesignationPattern(int width, int height, TerrainPatternCell[] cells)
    {
        Width = width;
        Height = height;
        Cells = Array.AsReadOnly(cells);
        int hash = (width, height).GetHashCode();
        foreach (var cell in cells)
            hash = unchecked(hash * 31 + cell.GetHashCode());
        m_hashCode = hash;
    }

    public bool Equals(TerrainDesignationPattern? other) => ReferenceEquals(this, other)
        || (other != null && m_hashCode == other.m_hashCode && Width == other.Width
            && Height == other.Height && Cells.Count == other.Cells.Count && Cells.SequenceEqual(other.Cells));

    public override bool Equals(object? obj) => Equals(obj as TerrainDesignationPattern);
    public override int GetHashCode() => m_hashCode;

    /// <summary>
    /// Select original types from a stored pattern. Keep its complete bounds
    /// and existing deltas so separate passes align even when an edge is empty.
    /// </summary>
    public TerrainDesignationPattern? FilterForPlacement(Predicate<TerrainDesignationKind> include)
    {
        if (include == null) throw new ArgumentNullException(nameof(include));
        var cells = Cells.Where(cell => include(cell.OriginalType)).ToArray();
        if (cells.Length == 0) return null;
        return cells.Length == Cells.Count ? this : new TerrainDesignationPattern(Width, Height, cells);
    }

    /// <summary>
    /// Capture after selection filters. The absolute reference belongs to this capture only.
    /// An empty selection produces no clipboard entry.
    /// </summary>
    /// <exception cref="ArgumentException">A cell is invalid or two cells occupy the same origin.</exception>
    /// <exception cref="OverflowException">The bounds or a signed corner delta cannot fit in an integer.</exception>
    public static TerrainDesignationPattern? Capture(IEnumerable<TerrainDesignationSample> selection,
        out (int ReferenceElevation, int EndpointCount) perimeter)
    {
        var source = selection.ToArray();
        if (source.Length == 0)
        {
            perimeter = default;
            return null;
        }

        Array.Sort(source, (a, b) => a.Origin.CompareTo(b.Origin));
        int minX = source[0].Origin.X;
        int minY = source[0].Origin.Y, maxY = minY;
        for (int i = 0; i < source.Length; i++)
        {
            var sample = source[i];
            var origin = sample.Origin;
            if (origin.X % CellSize != 0 || origin.Y % CellSize != 0)
                throw new ArgumentException($"Off-grid designation at {origin}.", nameof(selection));
            if (i > 0 && origin == source[i - 1].Origin)
                throw new ArgumentException($"Duplicate designation at {origin}.", nameof(selection));
            if (sample.OriginalType is < TerrainDesignationKind.Mining or > TerrainDesignationKind.Farmland)
                throw new ArgumentException($"Unknown designation type at {origin}.", nameof(selection));
            var h = sample.Targets;
            if (sample.OriginalType == TerrainDesignationKind.Farmland
                && (h.NW != h.NE || h.NW != h.SE || h.NW != h.SW))
                throw new ArgumentException($"Farmland needs one target elevation at {origin}.", nameof(selection));
            minY = Math.Min(minY, origin.Y);
            maxY = Math.Max(maxY, origin.Y);
        }

        int width = checked(source[source.Length - 1].Origin.X - minX + CellSize);
        int height = checked(maxY - minY + CellSize);
        perimeter = PatternPerimeter.Measure(source);
        var cells = new TerrainPatternCell[source.Length];
        for (int i = 0; i < source.Length; i++)
            cells[i] = new TerrainPatternCell(source[i], minX, minY, perimeter.ReferenceElevation);
        return new TerrainDesignationPattern(width, height, cells);
    }
}
