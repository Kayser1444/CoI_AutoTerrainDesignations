using System.Collections.Concurrent;
using System.Linq;
using System.Text;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // One world-wide entry per order, even where several watches overlap.
    private static readonly ConcurrentDictionary<Tile2i, AccessHeightProfile> s_mutedAccess = new();

    private static void ForgetMutedOrder(TerrainDesignation order)
    {
        s_mutedAccess.TryRemove(order.OriginTileCoord, out _);
        OnRampWorkChanged(order);
    }

    private static void CheckMutedOrder(TerrainDesignation order)
    {
        if (s_mutedAccess.TryGetValue(order.OriginTileCoord, out var saved)
            && (order.IsFulfilled || !IsTerrainWorkDesignationProto(order.Prototype)
                || !saved.Equals(ProfileFromDesignation(order))))
            s_mutedAccess.TryRemove(order.OriginTileCoord, out _);
        OnRampWorkChanged(order);
    }

    internal static bool CanMuteAccess(IAreaManagingTower tower) =>
        s_lastFocusedCluster is Tile2i focus && s_blockedClusters.Any(c =>
            c.Contains(focus) && c.Any(t => IsOriginInsideTower(tower, t)));

    internal static bool HasMutedAccess(IAreaManagingTower tower) =>
        s_mutedAccess.Keys.Any(t => IsOriginInsideTower(tower, t));

    internal static void ChangeAccessMute(IAreaManagingTower tower, bool mute)
    {
        if (mute)
        {
            if (!CanMuteAccess(tower) || s_desigManager == null) return;
            foreach (var t in s_blockedClusters.First(c => c.Contains(s_lastFocusedCluster!.Value)))
                if (s_desigManager.GetDesignationAt(t).ValueOrNull is TerrainDesignation d && !d.IsFulfilled)
                    s_mutedAccess[t] = ProfileFromDesignation(d);
        }
        else
        {
            foreach (var t in s_mutedAccess.Keys)
                if (IsOriginInsideTower(tower, t)) s_mutedAccess.TryRemove(t, out _);
        }
        PublishBlockedClusters();
    }

    private static void AppendAccessMutes(StringBuilder sb)
    {
        if (s_mutedAccess.IsEmpty) return;
        sb.Append(",\"mutedAccess\":[");
        bool first = true;
        foreach (var item in s_mutedAccess.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X))
        {
            if (!first) sb.Append(',');
            first = false;
            var t = item.Key;
            var p = item.Value;
            sb.Append($"[{t.X},{t.Y},{p.Nw2},{p.Ne2},{p.Se2},{p.Sw2}]");
        }
        sb.Append(']');
    }

    private static void RestoreAccessMutes(Dict<string, object> root)
    {
        s_mutedAccess.Clear();
        if (!root.TryGetValue("mutedAccess", out var value) || value is not object[] rows) return;
        foreach (var row in rows)
        {
            if (row is not object[] a || a.Length != 6) continue;
            var n = new int[6];
            bool valid = true;
            for (int i = 0; i < n.Length; i++)
                valid &= int.TryParse(a[i]?.ToString(), out n[i]);
            if (valid) s_mutedAccess[new Tile2i(n[0], n[1])] = new AccessHeightProfile(n[2], n[3], n[4], n[5]);
        }
    }
}
