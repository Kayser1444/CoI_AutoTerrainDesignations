// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;
using Origin = System.ValueTuple<int, int>;

namespace AutoTerrainDesignations.Clipboard;

internal interface ITerrainPlacementSites
{
    bool IsUnlocked(Kind kind);
    bool Allows((int X, int Y) origin, Kind kind);
    TerrainDesignationSample? Read((int X, int Y) origin);
}

internal enum TerrainCellStatus { Blocked, Identical, New, Replace }

internal readonly struct TerrainPlannedCell
{
    public (int X, int Y) Origin { get; }
    // Null means the four heights cannot be represented together. Such a
    // cell only has a blocked marker and must never become a write.
    public TerrainDesignationSample? Target { get; }
    public TerrainCellStatus Status { get; }
    public bool RequiresWrite => Status is TerrainCellStatus.New or TerrainCellStatus.Replace;

    public TerrainPlannedCell(Origin origin, TerrainDesignationSample? target, TerrainCellStatus status)
        => (Origin, Target, Status) = (origin, target, status);
}

internal sealed class TerrainCopyPlan
{
    // The anchor elevation and every cell in copy order, including blocked sites.
    public int Elevation { get; }
    public IReadOnlyList<TerrainPlannedCell> Cells { get; }

    internal TerrainCopyPlan(int elevation, TerrainPlannedCell[] cells)
        => (Elevation, Cells) = (elevation, Array.AsReadOnly(cells));

    internal static TerrainCellStatus Compare(TerrainDesignationSample? old, TerrainDesignationSample target) =>
        old == null ? TerrainCellStatus.New
            : old.Value.OriginalType == target.OriginalType && old.Value.Targets == target.Targets
                ? TerrainCellStatus.Identical : TerrainCellStatus.Replace;

    // A changed site can veto a write, but can never add a write or move it.
    // In particular, do not rerun alignment against the partially placed copy.
    // Keep progress visible to the caller if a later native write throws.
    internal void Apply(ITerrainPlacementSites sites, Func<TerrainDesignationSample, bool> tryWrite, out int changed)
    {
        changed = 0;
        foreach (var cell in Cells)
        {
            if (!cell.RequiresWrite || cell.Target is not { } target
                || !sites.IsUnlocked(target.OriginalType) || !sites.Allows(cell.Origin, target.OriginalType)
                || Compare(sites.Read(cell.Origin), target) == TerrainCellStatus.Identical) continue;
            if (tryWrite(target)) changed++;
        }
    }
}

/// <summary>Reusable scratch space. Plans contain only values and survive subsequent passes.</summary>
internal sealed class TerrainPlacementPlanner
{
    private readonly struct Destination
    {
        public readonly (int X, int Y) Origin;
        public readonly Kind Type;
        public readonly (int NW, int NE, int SE, int SW) Delta;
        public readonly bool Allowed;
        public readonly long MinBase, MaxBase;

        public Destination(TerrainPatternPlacement copy, int index, ITerrainPlacementSites sites,
            Kind? type, int offset, int min, int max, int minFarm)
        {
            var cell = copy.Layout[index];
            Origin = (checked(copy.Origin.X + cell.RelativeOrigin.X), checked(copy.Origin.Y + cell.RelativeOrigin.Y));
            Type = type ?? cell.OriginalType;
            Allowed = sites.IsUnlocked(Type) && sites.Allows(Origin, Type);
            Delta = cell.Deltas;
            var (a, b, c, d) = Delta;
            MinBase = (long)(Type == Kind.Farmland ? minFarm : min) - Math.Min(Math.Min(a, b), Math.Min(c, d)) - offset;
            MaxBase = (long)max - Math.Max(Math.Max(a, b), Math.Max(c, d)) - offset;
        }

        public bool Fits(int level) => level >= MinBase && level <= MaxBase;
        public bool Included(int? level) => Allowed && (!level.HasValue || Fits(level.Value));

        public TerrainDesignationSample At(int elevation)
        {
            var (a, b, c, d) = Delta;
            checked
            {
                return new TerrainDesignationSample(Origin.X, Origin.Y, Type,
                    (a + elevation, b + elevation, c + elevation, d + elevation));
            }
        }
    }

    private readonly int m_min, m_max, m_minFarm;
    private readonly List<Destination> m_cells = new();
    private readonly List<int> m_levels = new();
    private int m_first, m_end;
    private readonly HashSet<Origin> m_replaced = new();
    private readonly Dictionary<Origin, TerrainDesignationSample?> m_world = new();
    private readonly Dictionary<Origin, TerrainDesignationSample> m_previous = new();
    private readonly CornerAlignmentSweep m_sweep = new();

    public TerrainPlacementPlanner(int min, int max, int minFarm)
        => (m_min, m_max, m_minFarm) = (min, max, minFarm);

    public TerrainCopyPlan Plan(IReadOnlyList<TerrainPatternPlacement> positions,
        ITerrainPlacementSites sites, Kind? type, int offset, bool suppress)
    {
        if (type == Kind.Farmland) throw new ArgumentException("Farmland requires Original.", nameof(type));
        m_world.Clear();
        m_cells.Clear();
        m_levels.Clear();
        m_replaced.Clear();
        // A later destination can be a neighbor of the anchor. Exclude its
        // displaced work before scoring even the first copy.
        for (int i = 0; i < positions.Count; i++)
        {
            var position = positions[i];
            for (int j = 0; j < position.Count; j++)
            {
                var cell = new Destination(position, j, sites, type, offset, m_min, m_max, m_minFarm);
                m_cells.Add(cell);
                if (!suppress && cell.Allowed) m_replaced.Add(cell.Origin);
            }
        }

        var cells = new TerrainPlannedCell[m_cells.Count];
        if (Resolve(restrict: false))
        {
            // A later height rejection exposed existing work. Rescore against
            // the final mask, staying in each copy's valid height interval so
            // contacts cannot oscillate between blocked and replaced.
            Resolve(restrict: true);
        }
        return new TerrainCopyPlan(checked(m_levels[0] + offset), cells);

        bool Resolve(bool restrict)
        {
            m_previous.Clear();
            m_end = 0;
            bool exposed = false;
            for (int i = 0; i < positions.Count; i++)
            {
                var position = positions[i];
                m_first = m_end;
                m_end += position.Count;
                int level = suppress ? positions[0].BaseElevation
                    : restrict ? Score(position.BaseElevation, sites, m_levels[i], restrict: true)
                    : Align(position.BaseElevation, sites);
                if (restrict) m_levels[i] = level;
                else m_levels.Add(level);
                int elevation = checked(level + offset);
                for (int j = m_first; j < m_end; j++)
                {
                    var cell = m_cells[j];
                    TerrainDesignationSample? target = cell.Fits(level) ? cell.At(elevation) : null;
                    var status = TerrainCellStatus.Blocked;
                    if (cell.Allowed && target.HasValue)
                    {
                        status = TerrainCopyPlan.Compare(Read(cell.Origin, sites), target.Value);
                        if (!suppress && i + 1 < positions.Count) m_previous[cell.Origin] = cell.At(level);
                    }
                    else if (!suppress && !restrict && i > 0 && cell.Allowed && Read(cell.Origin, sites).HasValue)
                        exposed = true;
                    cells[j] = new TerrainPlannedCell(cell.Origin, target, status);
                }
            }
            return exposed;
        }
    }

    // Buildings can appear without changing the designation journal. A
    // height rejection alone must not force a full replan every update.
    public bool SitesUnchanged(ITerrainPlacementSites sites)
    {
        foreach (var cell in m_cells)
            if (cell.Allowed != (sites.IsUnlocked(cell.Type) && sites.Allows(cell.Origin, cell.Type))) return false;
        return true;
    }

    private TerrainDesignationSample? Read(Origin origin, ITerrainPlacementSites sites)
    {
        if (!m_world.TryGetValue(origin, out var value)) m_world.Add(origin, value = sites.Read(origin));
        return value;
    }

    private int Align(int ground, ITerrainPlacementSites sites)
    {
        int first = Score(ground, sites, null);
        if (!Changed(null, first)) return first;
        int second = Score(ground, sites, first);
        if (!Changed(first, second)) return second;

        // A cell can pull itself out of range and then back in when its
        // contacts disappear. In that case keep the membership at terrain
        // height and search only the interval where that membership holds.
        return Score(ground, sites, Math.Max(m_min, Math.Min(m_max, ground)), restrict: true);
    }

    private bool Changed(int? before, int after)
    {
        for (int i = m_first; i < m_end; i++)
            if (m_cells[i].Included(before) != m_cells[i].Included(after)) return true;
        return false;
    }

    private int Score(int ground, ITerrainPlacementSites sites, int? membership, bool restrict = false)
    {
        long min = m_min, max = m_max;
        m_sweep.Clear();
        for (int i = m_first; membership.HasValue && i < m_end; i++)
        {
            var cell = m_cells[i];
            if (cell.Included(membership)) m_replaced.Add(cell.Origin);
            else m_replaced.Remove(cell.Origin);
            if (!restrict || !cell.Allowed || cell.MinBase > cell.MaxBase) continue;
            if (membership < cell.MinBase) max = Math.Min(max, cell.MinBase - 1);
            else if (membership > cell.MaxBase) min = Math.Max(min, cell.MaxBase + 1);
            else
            {
                min = Math.Max(min, cell.MinBase);
                max = Math.Min(max, cell.MaxBase);
            }
        }

        for (int i = m_first; i < m_end; i++)
        {
            var cell = m_cells[i];
            if (!cell.Included(membership)) continue;
            var (x, y) = cell.Origin;
            const int size = TerrainDesignationPattern.CellSize;
            for (int corner = 0; corner < 4; corner++)
            {
                int dx = corner is 1 or 2 ? size : -size;
                int dy = corner >= 2 ? size : -size;
                int delta = Corner(cell.Delta, corner);
                // NW, NE, SE, SW. The other three incident cells share this
                // vertex through an X edge, a Y edge or a diagonal respectively.
                Add((x + dx, y), corner ^ 1, cell.Type, delta);
                Add((x, y + dy), corner ^ 3, cell.Type, delta);
                Add((x + dx, y + dy), corner ^ 2, cell.Type, delta);
            }
        }
        return m_sweep.Best(ground, (int)min, (int)max);

        void Add(Origin origin, int corner, Kind kind, int delta)
        {
            bool prior = m_previous.TryGetValue(origin, out var neighbor);
            if (!prior)
            {
                if (m_replaced.Contains(origin) || Read(origin, sites) is not { } live) return;
                neighbor = live;
            }
            m_sweep.Add(kind, delta, neighbor.OriginalType, Corner(neighbor.Targets, corner), prior);
        }
    }

    private static int Corner((int NW, int NE, int SE, int SW) h, int index) =>
        index switch { 0 => h.NW, 1 => h.NE, 2 => h.SE, _ => h.SW };
}
