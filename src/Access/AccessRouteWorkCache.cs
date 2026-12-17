// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Collections.Generic;
using Mafi;

namespace AutoTerrainDesignations.Access;

// One workspace owns one immutable terrain snapshot. Keep only the most
// recent projection and one proven obstruction, regardless of search size.
internal sealed class AccessRouteWorkCache
{
    private readonly AccessSearchSnapshot m_snapshot;
    private (Tile2i, int, int, int, int, AccessHandoffOperation)[]? m_cells;
    private AccessRouteWork? m_work;
    private Tile2i m_start;
    private AccessSearchNode[]? m_blocked;

    internal AccessRouteWorkCache(AccessSearchSnapshot snapshot) => m_snapshot = snapshot;

    internal AccessRouteWork Project(IReadOnlyList<AccessPlannedDesignation> cells,
        IReadOnlyDictionary<Tile2i, AccessHandoffOperation> operations)
    {
        // Project uses the origin set to find exposed edges. Even a single
        // added cell can change the other cells' outward rays.
        if (m_cells == null || m_cells.Length != cells.Count)
        {
            m_work = null;
            m_cells = new (Tile2i, int, int, int, int, AccessHandoffOperation)[cells.Count];
        }
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            var p = cell.Profile;
            operations.TryGetValue(cell.Origin, out var operation);
            var entry = (cell.Origin, p.Nw2, p.Ne2, p.Se2, p.Sw2, operation);
            if (m_cells[i] != entry) m_work = null;
            m_cells[i] = entry;
        }
#if ATD_REPLAY_LAB
        GlobalSearchProfile.Current?.RecordProjection(m_work != null, cells.Count);
        if (GlobalSearchProfile.Current?.DisableCache == true) m_work = null;
#endif
        return m_work ??= AccessRouteWork.Project(m_snapshot, cells, operations);
    }

    // Keep the entire approach through both the conflicting step (including
    // the incoming diagonal) and the last work/handoff. A plain ground suffix
    // cannot change the work or avoid a conflict already in that prefix.
    internal void RememberBlockedApproach(Tile2i start, IReadOnlyList<AccessSearchNode> path, int blockedAt)
    {
        int length = path.Count;
        while (length > blockedAt + 1 && PlainGround(path[length - 1])) length--;
        m_start = start;
        if (m_blocked == null || m_blocked.Length != length)
            m_blocked = new AccessSearchNode[length];
        for (int i = 0; i < length; i++) m_blocked[i] = path[i];
    }

    // Walk the current predecessor chain. A relaxation can replace an
    // ancestor without changing the last handoff or the current node.
    internal bool BlocksGroundFinish(AccessSearchNode start, AccessSearchNode current,
        Dictionary<AccessSearchNode, AccessSearchNode> previous)
    {
        if (m_blocked == null || m_start != start.Position) return false;
        int remaining = previous.Count;
        while (!current.Equals(m_blocked[m_blocked.Length - 1]))
        {
            if (remaining-- <= 0 || !PlainGround(current) || current.Equals(start)
                || !previous.TryGetValue(current, out current)) return false;
        }
        for (int i = m_blocked.Length - 1; i >= 0; i--)
            if (!current.Equals(m_blocked[i]) || current.Equals(start)
                || !previous.TryGetValue(current, out current)) return false;
        return current.Equals(start);
    }

    private static bool PlainGround(AccessSearchNode node)
        => node.IsGround && node.HandoffOperation == AccessHandoffOperation.None && node.HandoffSpanLength == 0;
}
