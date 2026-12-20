// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Collections.Generic;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Published with the display. A cancelled job owns only its new traces.
    private sealed class ProjectionHistory
    {
        public readonly Dictionary<Tile2i, TerrainDesignation> Layout;
        public readonly float Conservatism = AutoTerrainDesignationsMod.AccessRaySlopeConservatism;
        public readonly int TerrainVersion;
        public readonly HashSet<Tile2i>? Fulfilled;
        public readonly List<KeyValuePair<Tile2i, TerrainDesignation>> FillOrigins = new();
        public readonly Dictionary<Tile2i, OriginTrace> Traces;
        public Dictionary<Tile2i, float> Cuts = new();

        public ProjectionHistory(Dictionary<Tile2i, TerrainDesignation> layout, ProjectionHistory? rulesBase, int version,
            HashSet<Tile2i>? fulfilled)
        {
            Layout = layout;
            Fulfilled = fulfilled;
            TerrainVersion = rulesBase?.TerrainVersion ?? version;
            Traces = rulesBase == null ? new(layout.Count) : new(rulesBase.Traces);
            if (rulesBase != null) Cuts = rulesBase.Cuts;
        }
    }

    private sealed class SurfaceTrace
    {
        public readonly List<(Tile2i Tile, float Height)> Work = new();
        // Keep the first blocked contact too. A removed pile can uncover a
        // continuation which was never present in the old work list.
        public readonly List<(Tile2i Tile, float? Height)> Reads = new();
        public List<(Tile2i Corner, int X, int Y, float Height, int Reach)>? Corners;

        public bool Matches(Dictionary<Tile2i, float> prefix)
        {
            foreach (var read in Reads)
                if (prefix.TryGetValue(read.Tile, out float height)
                    ? read.Height != height : read.Height.HasValue)
                    return false;
            return true;
        }

        public void Replay(ProjectedDesignationDisturbance result, AccessSideRayOperation operation)
        {
            foreach (var item in Work)
                result.AddHeight(operation, item.Tile, item.Height);
        }
    }

    private sealed class OriginTrace
    {
        public readonly float Slope;
        public readonly int Exposed;
        public readonly SurfaceTrace Cut;
        public readonly SurfaceTrace Fill = new();
        private int m_left, m_top, m_right, m_bottom;

        public OriginTrace(Tile2i origin, float slope, int exposed, OriginTrace? retained)
        {
            Slope = slope;
            Exposed = exposed;
            Cut = retained?.Cut ?? new SurfaceTrace();
            m_left = retained?.m_left ?? origin.X;
            m_top = retained?.m_top ?? origin.Y;
            m_right = retained?.m_right ?? origin.X + 4;
            m_bottom = retained?.m_bottom ?? origin.Y + 4;
        }

        public void Include(int x, int y)
        {
            m_left = System.Math.Min(m_left, x);
            m_top = System.Math.Min(m_top, y);
            m_right = System.Math.Max(m_right, x);
            m_bottom = System.Math.Max(m_bottom, y);
        }

        // Include neighboring terrain used to drape and smooth the fence.
        public bool NearChange(DisturbanceCutBounds bounds, int since) => Exposed != 0
            && bounds.ChangedRectangle(m_left - 6, m_top - 6, m_right + 7, m_bottom + 7, since);
    }

    private sealed class ProjectionPass
    {
        private readonly ProjectionHistory? m_previous;
        private OriginTrace? m_current;
        public readonly ProjectionHistory Next;
        public readonly DisturbanceCutBounds? Bounds;
        public readonly DisturbanceColumns? Columns;
        public readonly HashSet<Tile2i> ChangedTiles = new();
        public bool IsUpdate => m_previous != null;
        public readonly bool RulesOnly;
        public readonly bool TerrainChanged;
        public IEnumerable<KeyValuePair<Tile2i, TerrainDesignation>>? Origins => RulesOnly ? m_previous!.FillOrigins : null;
        public int Retraced { get; private set; }

        public ProjectionPass(Dictionary<Tile2i, TerrainDesignation> layout, ProjectionHistory? previous,
            DisturbanceCutBounds? bounds = null, bool refreshTerrain = false, HashSet<Tile2i>? fulfilled = null,
            DisturbanceColumns? columns = null)
        {
            Bounds = bounds;
            Columns = columns;
            if (previous?.Conservatism == AutoTerrainDesignationsMod.AccessRaySlopeConservatism)
                m_previous = previous;
            RulesOnly = !refreshTerrain && m_previous != null && ReferenceEquals(layout, m_previous.Layout)
                && ReferenceEquals(fulfilled, m_previous.Fulfilled);
            Next = new ProjectionHistory(layout, RulesOnly ? m_previous : null, bounds?.Version ?? 0, fulfilled);
            TerrainChanged = !RulesOnly && m_previous != null && Next.TerrainVersion != m_previous.TerrainVersion;
            if (m_previous != null && !RulesOnly)
                foreach (var pair in m_previous.Traces)
                    if (!layout.ContainsKey(pair.Key))
                        MarkOld(pair.Value);
        }

        private void MarkOld(OriginTrace trace)
        {
            if (!RulesOnly)
                foreach (var item in trace.Cut.Work) ChangedTiles.Add(item.Tile);
            foreach (var item in trace.Fill.Work) ChangedTiles.Add(item.Tile);
        }

        private bool TerrainMatches(Tile2i origin, OriginTrace old, MiningCutProjection cut)
        {
            if (!TerrainChanged || old.Exposed == 0) return true;
            int since = m_previous!.TerrainVersion;
            if (Bounds!.Changed(origin, 1, 1, 5, since)) return false;
            foreach (var read in old.Cut.Reads)
                if (Bounds.Changed(read.Tile, since)) return false;
            foreach (var read in old.Fill.Reads)
                if (Bounds.Changed(read.Tile, since)) return false;
            // Corners use terrain directly. A raised bank beyond the old
            // footprint can extend the reach even if no sampled tile moved.
            if (old.Cut.Corners != null)
                foreach (var c in old.Cut.Corners)
                    if (Bounds.Changed(c.Corner, c.X, c.Y, c.Reach, since)
                        || Bounds.Reach(c.Corner, c.X, c.Y, c.Height, cut) != c.Reach)
                        return false;
            return true;
        }

        // Each origin's edge lanes and corner quadrants are disjoint. Replay in
        // manager order and validate the prefix each lane originally saw. This
        // also handles insertions into recycled slots and distant blockers.
        public bool Begin(KeyValuePair<Tile2i, TerrainDesignation> pair, float slope, int exposed,
            ProjectedDesignationDisturbance result, MiningCutProjection cut)
        {
            if (pair.Value.Prototype != s_miningProto) Next.FillOrigins.Add(pair);
            else slope = 0;
            var origin = pair.Key;
            OriginTrace? retained = null;
            if (m_previous != null && m_previous.Traces.TryGetValue(origin, out var old))
            {
                var before = m_previous.Layout[origin];
                if (old.Slope == slope && old.Exposed == exposed && before.Prototype == pair.Value.Prototype
                    && before.Data.Equals(pair.Value.Data)
                    && TerrainMatches(origin, old, cut)
                    && (RulesOnly || old.Cut.Matches(result.CutSupportCeilings))
                    && old.Fill.Matches(result.FillSurfaceFloors))
                {
                    Next.Traces[origin] = old;
                    if (!RulesOnly) old.Cut.Replay(result, AccessSideRayOperation.Cut);
                    old.Fill.Replay(result, AccessSideRayOperation.Fill);
                    return false;
                }
                MarkOld(old);
                if (RulesOnly) retained = old;
            }
            Retraced++;
            m_current = new OriginTrace(origin, slope, exposed, retained);
            Next.Traces[origin] = m_current;
            return true;
        }

        private SurfaceTrace Trace(AccessSideRayOperation operation)
            => operation == AccessSideRayOperation.Cut ? m_current!.Cut : m_current!.Fill;

        public void Sample(AccessSideRayOperation operation, Tile2i tile, float? height)
        {
            m_current!.Include(tile.X, tile.Y);
            Trace(operation).Reads.Add((tile, height));
        }

        public void CutCorner(Tile2i corner, int sx, int sy, float height, int reach)
        {
            m_current!.Include(corner.X + sx * reach, corner.Y + sy * reach);
            (m_current.Cut.Corners ??= new()).Add((corner, sx, sy, height, reach));
        }

        public void Record(AccessSideRayOperation operation, Tile2i tile, float height)
        {
            Trace(operation).Work.Add((tile, height));
            if (IsUpdate) ChangedTiles.Add(tile);
        }
    }
}
