// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using Mafi.Unity.Ui.Controllers.LayoutEntityPlacing;

namespace AutoTerrainDesignations.Clipboard;

/// <summary>One world's history, oldest first. Browsing never changes insertion order.</summary>
internal sealed class ClipboardHistory
{
    internal sealed class Entry
    {
        public readonly EntityPlacementHistoryEntry Building;
        public readonly TerrainDesignationPattern? Terrain;

        internal Entry(EntityPlacementHistoryEntry building) => Building = building;
        internal Entry(TerrainDesignationPattern terrain) => Terrain = terrain;
    }

    private const int Capacity = 50;
    private readonly List<Entry> m_entries = new(Capacity);
    public int Count => m_entries.Count;
    public int BuildingCount { get; private set; }
    public int Offset { get; private set; }
    public Entry? Current => Count == 0 ? null : m_entries[Count - 1 - Offset];

    public void Add(EntityPlacementHistoryEntry building) =>
        Append(new Entry(building), e => e.Terrain == null && e.Building.Checksum == building.Checksum);

    public void Add(TerrainDesignationPattern pattern) =>
        Append(new Entry(pattern), e => pattern.Equals(e.Terrain));

    private void Append(Entry item, Predicate<Entry> matches)
    {
        int remove = m_entries.FindIndex(matches);
        if (remove < 0 && Count == Capacity) remove = 0;
        if (remove >= 0)
        {
            if (m_entries[remove].Terrain == null) BuildingCount--;
            m_entries.RemoveAt(remove);
        }
        m_entries.Add(item);
        if (item.Terrain == null) BuildingCount++;
        Newest();
    }

    public void Newest() => Offset = 0;

    public bool Move(bool next)
    {
        int offset = Offset + (next ? -1 : 1);
        if (offset < 0 || offset >= Count) return false;
        Offset = offset;
        return true;
    }
}
