// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Access;

// Separate physical work from the clearance buffers and capped rays used
// for scoring. Keep the first contact height too. A bank that stops a
// fill today can be removed by a cut on the same route.
internal sealed class AccessRouteWork
{
    private readonly HashSet<Tile2i> m_groundWork = new();
    internal bool OpposingWork { get; private set; }

    // Bank heights are only needed while casting rays. The projection cache
    // retains the conflict result and disturbed footprint after that.
    private sealed class BankHeights
    {
        private readonly Dictionary<Tile2i, float> m_cut = new();
        private readonly Dictionary<Tile2i, float> m_fill = new();
        internal bool Conflict { get; private set; }

        internal void Cut(Tile2i tile, float ceiling)
        {
            if (m_cut.TryGetValue(tile, out float old) && old <= ceiling) return;
            m_cut[tile] = ceiling;
            if (m_fill.TryGetValue(tile, out float floor) && floor > ceiling) Conflict = true;
        }

        internal void Fill(Tile2i tile, float floor)
        {
            if (m_fill.TryGetValue(tile, out float old) && old >= floor) return;
            m_fill[tile] = floor;
            if (m_cut.TryGetValue(tile, out float ceiling) && floor > ceiling) Conflict = true;
        }
    }

    internal static bool HasConflict(AccessSearchSnapshot snapshot,
        IReadOnlyList<AccessPlannedDesignation> cells,
        IReadOnlyDictionary<Tile2i, AccessHandoffOperation> operations)
        => Project(snapshot, cells, operations).OpposingWork;

    // On the first surface pass, favor cutting a bench into the hill. Test
    // each edge as if exposed, once per cached profile. Later passes can
    // use longer banks. All passes check the finished route below.
    internal static bool HasLongFillRay(AccessSearchSnapshot snapshot,
        Tile2i origin, AccessHeightProfile profile)
    {
        for (int i = 0; i < 4; i++)
            if (Long(0, i, -1, 0) || Long(4, i, 1, 0)
                || Long(i, 0, 0, -1) || Long(i, 4, 0, 1))
                return true;
        return Long(0, 0, -1, -1) || Long(4, 0, 1, -1)
            || Long(0, 4, -1, 1) || Long(4, 4, 1, 1);

        bool Long(int x, int y, int sx, int sy)
        {
            var tile = origin + new RelTile2i(x, y);
            float height = profile.GetHeight2NumeratorAt(x, y) / 32f;
            if (!snapshot.TryGetPreciseTerrainHeight(tile, out float terrain) || height <= terrain)
                return false;
            tile += new RelTile2i(Math.Min(0, sx), Math.Min(0, sy));
            // Seed with the same conservative bank grade as the guide.
            // Refinement prices actual permitted fill on the completed route.
            float drop = Math.Min(snapshot.DumpingMaterialSlope, snapshot.FallbackMiningSlope)
                * (sx != 0 && sy != 0 ? 1.41421356f : 1f);
            var step = new RelTile2i(sx, sy);
            for (int i = 0; i <= AccessCorridor.CellSize; i++, tile += step)
            {
                height -= drop;
                if (!snapshot.TryGetPreciseTerrainHeight(tile, out terrain) || height <= terrain)
                    return false;
            }
            return true;
        }
    }

    internal static AccessRouteWork Project(AccessSearchSnapshot snapshot,
        IReadOnlyList<AccessPlannedDesignation> cells,
        IReadOnlyDictionary<Tile2i, AccessHandoffOperation> operations)
    {
#if ATD_REPLAY_LAB
        using var workTiming = GlobalSearchProfile.Current?.Projection.Measure();
#endif
        var work = new AccessRouteWork();
        if (cells.Count == 0) return work;
        var banks = new BankHeights();
        var origins = new HashSet<Tile2i>();
        foreach (var cell in cells)
            origins.Add(cell.Origin);
        var cut = new MiningCutProjection(snapshot.TerrainColumnAt, snapshot.FallbackMiningSlope, integrateLayers: true);
        foreach (var cell in cells)
        {
            operations.TryGetValue(cell.Origin, out var operation);
            work.Project(snapshot, cut, cell.Origin, cell.Profile, operation, origins, banks);
            if (banks.Conflict) break;
        }
        work.OpposingWork = banks.Conflict;
        return work;
    }

    // A null step interrupts ground travel. Never sweep a diagonal between
    // the foot of a ramp and the point where it returns to the surface.
    internal bool BlocksGroundPath(AccessSearchSnapshot snapshot, IEnumerable<Tile2i?> steps)
        => BlocksGroundPath(snapshot, steps, out _);

    internal bool BlocksGroundPath(AccessSearchSnapshot snapshot, IEnumerable<Tile2i?> steps, out int blockedAt)
    {
        blockedAt = -1;
        if (m_groundWork.Count == 0) return false;
        Tile2i? previous = null;
        foreach (var step in steps)
        {
            blockedAt++;
            if (step is Tile2i center)
            {
                if (BlocksGround(snapshot, center)) return true;
                if (previous is Tile2i from && from.X != center.X && from.Y != center.Y
                    && (BlocksGround(snapshot, new Tile2i(from.X, center.Y))
                        || BlocksGround(snapshot, new Tile2i(center.X, from.Y))))
                    return true;
            }
            previous = step;
        }
        blockedAt = -1;
        return false;
    }

    // The first bank contact matters to opposing work, but only an actual
    // height change obstructs ground. Check the full vehicle footprint.
    internal bool BlocksGround(AccessSearchSnapshot snapshot, Tile2i center)
    {
        int radius = snapshot.VehicleClearanceRadius;
        for (int x = -radius; x <= radius; x++)
        for (int y = -radius; y <= radius; y++)
        {
            if (m_groundWork.Contains(center + new RelTile2i(x, y)))
            {
#if ATD_REPLAY_LAB
                GlobalSearchProfile.Current?.Blocked(center, center + new RelTile2i(x, y));
#endif
                return true;
            }
        }
        return false;
    }

    private void Project(AccessSearchSnapshot snapshot, MiningCutProjection cut,
        Tile2i origin, AccessHeightProfile profile, AccessHandoffOperation operation,
        HashSet<Tile2i> origins, BankHeights banks)
    {
        bool Exposed(int x, int y) => !origins.Contains(origin + new RelTile2i(x, y));

        bool west = Exposed(-4, 0), east = Exposed(4, 0);
        bool north = Exposed(0, -4), south = Exposed(0, 4);
        for (int i = 0; i < 4; i++)
        {
            if (west) Trace(0, i, -1, 0);
            if (east) Trace(4, i, 1, 0);
            if (north) Trace(i, 0, 0, -1);
            if (south) Trace(i, 4, 0, 1);
            for (int j = 0; j < 4; j++)
            {
                var tile = origin + new RelTile2i(i, j);
                if (!snapshot.TryGetPreciseTerrainHeight(tile, out float terrain)) continue;
                float target = profile.GetHeight2NumeratorAt(i, j) / 32f;
                // Handoffs validate driving on the finished designation.
                // Only outward spread changes the surrounding ground.
                if (target > terrain && operation != AccessHandoffOperation.Mining) banks.Fill(tile, target);
                if (target < terrain && operation != AccessHandoffOperation.Dumping) banks.Cut(tile, target);
            }
        }
        if (west && north) Trace(0, 0, -1, -1);
        if (east && north) Trace(4, 0, 1, -1);
        if (west && south) Trace(0, 4, -1, 1);
        if (east && south) Trace(4, 4, 1, 1);

        void Trace(int x, int y, int sx, int sy)
        {
            var start = origin + new RelTile2i(x, y);
            if (!snapshot.TryGetPreciseTerrainHeight(start, out float ground)) return;
            float target = profile.GetHeight2NumeratorAt(x, y) / 32f;
            bool fill = target > ground;
            if (Math.Abs(target - ground) <= 0.0001f
                || (fill ? operation == AccessHandoffOperation.Mining : operation == AccessHandoffOperation.Dumping))
                return;

            // Positive-facing edges start on the boundary tile. A corner
            // follows the first row or column and then a diagonal, just as
            // the world marker grid does. Never cross a gap in the bank.
            var first = start + new RelTile2i(Math.Min(0, sx), Math.Min(0, sy));
            bool diagonal = sx != 0 && sy != 0;
            float initialStep = diagonal ? 1.41421356f : 1f;
            float height = target;
            if (!Advance(first, initialStep, ref height)) return;
            if (!diagonal)
            {
                var step = new RelTile2i(sx, sy);
                var tile = first;
                do { tile += step; } while (Advance(tile, 1f, ref height));
                return;
            }
            Diagonal(first, height);
            for (int side = 0; side < 2; side++)
            {
                var step = side == 0 ? new RelTile2i(sx, 0) : new RelTile2i(0, sy);
                float edgeHeight = height;
                for (var tile = first + step; Advance(tile, 1f, ref edgeHeight); tile += step)
                    Diagonal(tile, edgeHeight);
            }

            void Diagonal(Tile2i tile, float value)
            {
                var step = new RelTile2i(sx, sy);
                do { tile += step; } while (Advance(tile, 1.41421356f, ref value));
            }

            bool Advance(Tile2i tile, float distance, ref float value)
            {
                // Compare the spread to the surface the vehicle will use.
                // The mine may already remove this material before travel.
                bool hasSurface = snapshot.V2GroundGraph != null
                    ? snapshot.TryGetV2BaseHeight(tile, out float terrain)
                    : snapshot.TryGetPreciseTerrainHeight(tile, out terrain);
                if (!hasSurface) return false;
                if (fill)
                {
                    value -= snapshot.DumpingMaterialSlope * distance;
                    banks.Fill(tile, value);
                    if (value <= terrain) return false;
                }
                else
                {
                    value = cut.Advance(tile, value, distance);
                    banks.Cut(tile, value);
                    if (value >= terrain) return false;
                }
                m_groundWork.Add(tile);
#if ATD_REPLAY_LAB
                GlobalSearchProfile.Current?.Spread(tile, origin, fill);
#endif
                return true;
            }
        }
    }
}
