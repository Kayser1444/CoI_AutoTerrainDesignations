// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations.Clipboard;

/// <summary>Rank all shared corners without rescanning them for each possible elevation.</summary>
internal sealed class CornerAlignmentSweep
{
    private struct Changes
    {
        public int Exact, Below, Above;
    }

    // At level h, each still-higher neighbor contributes (point - h) to
    // conflicting distance, and each lower neighbor contributes (h - point).
    private struct Totals
    {
        public int Below, Above;
        public long BelowSum, AboveSum;

        public (int Conflicts, int NegativeMatches, long Distance) At(long h, Changes changes)
        {
            Below -= changes.Below;
            BelowSum -= h * changes.Below;
            var score = (Below + Above, -changes.Exact, BelowSum - AboveSum + h * (Above - Below));
            Above += changes.Above;
            AboveSum += h * changes.Above;
            return score;
        }
    }

    private readonly Dictionary<long, (Changes Previous, Changes World)> m_events = new();
    private readonly List<long> m_points = new();
    private Totals m_previous, m_world;

    public void Clear()
    {
        m_events.Clear();
        m_points.Clear();
        m_previous = m_world = default;
    }

    public static bool Conflicts(Kind higher, Kind lower) =>
        higher != Kind.Mining && lower != Kind.Dumping;

    public void Add(Kind incoming, int delta, Kind neighbor, int target, bool previous)
    {
        long point = (long)target - delta;
        m_events.TryGetValue(point, out var group);
        ref var changes = ref (previous ? ref group.Previous : ref group.World);
        changes.Exact++;
        if (Conflicts(neighbor, incoming))
        {
            changes.Below++;
            ref var totals = ref (previous ? ref m_previous : ref m_world);
            totals.Below++;
            totals.BelowSum += point;
        }
        if (Conflicts(incoming, neighbor)) changes.Above++;
        m_events[point] = group;
    }

    public int Best(int ground, int min, int max)
    {
        int nearest = Math.Max(min, Math.Min(max, ground));
        if (m_events.Count == 0) return nearest;
        // Between equality points conflict counts are constant and distance
        // is linear. Endpoints, equalities and the terrain tie-break suffice.
        m_points.Clear();
        m_points.AddRange(m_events.Keys);
        if (!m_events.ContainsKey(min)) m_points.Add(min);
        if (max != min && !m_events.ContainsKey(max)) m_points.Add(max);
        if (nearest != min && nearest != max && !m_events.ContainsKey(nearest)) m_points.Add(nearest);
        m_points.Sort();
        var previous = m_previous;
        var world = m_world;
        ((int, int, long), (int, int, long), long)? best = null;
        int result = nearest;
        foreach (long point in m_points)
        {
            if (point > max) break;
            m_events.TryGetValue(point, out var group);
            var score = (previous.At(point, group.Previous), world.At(point, group.World), Math.Abs(point - ground));
            if (point < min || best.HasValue && score.CompareTo(best.Value) >= 0) continue;
            best = score;
            result = (int)point;
        }
        return result;
    }
}
