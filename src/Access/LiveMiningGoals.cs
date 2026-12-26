// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi;
using Mafi.Collections;
using Mafi.Core.PathFinding.Goals;

namespace AutoTerrainDesignations.Access;

// A ready cut may need a fresh navigation job after a slide. A point
// previously clipped by the shovel is now the target in its own right.
internal sealed class LiveMiningGoals
{
    // 0.8.8 uses a lowercase initial. Bind once and keep the native goal calculation.
    private delegate bool ExpandGoals(Tile2i start, Lyst<Tile2i> points, RelTile1i radius, Set<Tile2i> goals);
    private static readonly ExpandGoals Expand = (ExpandGoals)Delegate.CreateDelegate(
        typeof(ExpandGoals), typeof(TerrainDesignationVehicleGoal), "ExpandGoalTilesByRadius", ignoreCase: true);

    private readonly Func<Tile2i, (int FirstRadius, bool InOcean)> m_approach;
    private readonly Func<Tile2i, float> m_vehicleSurface;
    private readonly Func<Tile2i, bool> m_pathable;
    private readonly Lyst<Tile2i> m_points = new();
    private readonly Set<Tile2i> m_candidates = new();
    private readonly HashSet<Tile2i> m_stands = new();

    internal LiveMiningGoals(Func<Tile2i, (int FirstRadius, bool InOcean)> approach,
        Func<Tile2i, float> vehicleSurface, Func<Tile2i, bool> pathable)
    {
        m_approach = approach;
        m_vehicleSurface = vehicleSurface;
        m_pathable = pathable;
    }

    // Only the live side-dig check consumes these positions. Predicted
    // entrances through unfinished work have their own projected floor.
    internal HashSet<Tile2i> Collect(Tile2i origin, AccessHeightProfile profile, uint remaining,
        int reach, HashSet<Tile2i> connected)
    {
        m_stands.Clear();
        m_points.Clear();
        for (int i = 0; i < 25; i++)
            if ((remaining & (1u << i)) != 0)
                m_points.Add(origin + new RelTile2i(i % 5, i / 5));

        var (firstRadius, inOcean) = m_approach(origin);
        // TerrainDesignationVehicleGoal pads the target range by one level
        // and VehicleGoalBase adds another. Both limits are exclusive.
        float low = Math.Min(Math.Min(profile.Nw2, profile.Ne2), Math.Min(profile.Sw2, profile.Se2)) * 0.5f - 2;
        float high = Math.Max(Math.Max(profile.Nw2, profile.Ne2), Math.Max(profile.Sw2, profile.Se2)) * 0.5f + 2;
        AddGoals(firstRadius);
        if (reach != firstRadius) AddGoals(reach);
        return m_stands;

        void AddGoals(int radius)
        {
            // Generate every destination for a new job. No particular
            // excavator is assumed to be standing within range already.
            m_candidates.Clear();
            Expand(origin.AddX(-radius - 1),
                m_points, new RelTile1i(radius), m_candidates);
            foreach (var stand in m_candidates)
            {
                if (!connected.Contains(stand) || !m_pathable(stand)) continue;
                if (!inOcean)
                {
                    float height = m_vehicleSurface(stand);
                    if (!(height > low && height < high)) continue;
                }
                m_stands.Add(stand);
            }
        }
    }
}
