// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Access.V2;

// Only the two guided Global Pathfinder passes weight the queue.
// Local grading and unrestricted fallback keep the normal priorities.
internal sealed class AccessV2GlobalGuide
{
    private const float MaxWeight = 128f;
    private readonly AccessSearchSnapshot m_snapshot;
    internal float Weight { get; }

    internal AccessV2GlobalGuide(AccessSearchSnapshot snapshot)
    {
        m_snapshot = snapshot;
        // The potential charges for travel and fixed work, but misses most
        // earthmoving on a long climb. Cap the bias and taper it to ordinary
        // A* when the player has turned down the landscaping cost.
        Weight = 1f + (MaxWeight - 1f) * Math.Min(1f, snapshot.LandscapingCostDistanceScale);
    }

    // Allow one designation of lateral movement and one level of
    // regrading. At a turn retain the grades from both approaches.
    internal static IReadOnlyDictionary<Tile2i, (int Min2, int Max2)> LocalGrades(AccessV2RouteData route)
    {
        const int slack2 = 2;
        var grades = new Dictionary<Tile2i, (int Min2, int Max2)>();
        foreach (var state in route.States)
        {
            var center = AccessPathSearch.GetV2CanonicalCenter(state);
            int height2 = state.Band.Lane0.Center2;
            for (int dx = -4; dx <= 4; dx += 4)
            for (int dy = -4; dy <= 4; dy += 4)
            {
                var tile = center + new RelTile2i(dx, dy);
                grades[tile] = grades.TryGetValue(tile, out var previous)
                    ? (Math.Min(previous.Min2, height2 - slack2), Math.Max(previous.Max2, height2 + slack2))
                    : (height2 - slack2, height2 + slack2);
            }
        }
        return grades;
    }

    // Test the first pair before it can dominate another entrance. Later
    // cells can change the exposed banks, so this is strictly a guide.
    // The full plan still needs a fresh projection and clearance check.
    internal bool BlocksEntry(Tile2i approach, AccessV2Transition transition, AccessV2HandoffCandidate handoff)
    {
        if (transition.Delta.Count == 0) return false;
        var operations = new Dictionary<Tile2i, AccessHandoffOperation>();
        foreach (var origin in handoff.Lane0TerminalOrigins) operations[origin] = handoff.Lane0Operation;
        foreach (var origin in handoff.Lane1TerminalOrigins) operations[origin] = handoff.Lane1Operation;
        var cells = new AccessPlannedDesignation[transition.Delta.Count];
        for (int i = 0; i < cells.Length; i++)
        {
            var item = transition.Delta[i];
            if (!AccessV2BandProfile.TryGetProfileMode(item.Profile, out var mode))
                mode = AccessSearchMode.VPrime;
            cells[i] = new AccessPlannedDesignation(item.Origin, mode, item.Profile);
        }
        var work = AccessRouteWork.Project(m_snapshot, cells, operations);
        if (work.BlocksGround(m_snapshot, approach)) return true;
        foreach (var center in handoff.EscapeCenters)
            if (work.BlocksGround(m_snapshot, center)) return true;
        return false;
    }
}
