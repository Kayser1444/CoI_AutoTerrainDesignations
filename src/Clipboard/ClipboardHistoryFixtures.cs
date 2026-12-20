#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using Mafi.Unity.Ui.Controllers.LayoutEntityPlacing;

namespace AutoTerrainDesignations.Clipboard;

internal static partial class TerrainDesignationPatternFixtures
{
    private static void UnifiedHistory()
    {
        var history = new ClipboardHistory();
        TerrainDesignationPattern Pattern(int step, int x = 0, int z = 0) =>
            TerrainDesignationPattern.Capture(new[]
            {
                Flat(x, 0, TerrainDesignationKind.Mining, z),
                Flat(x + 4, 0, TerrainDesignationKind.Dumping, z + step)
            }, out _)!;

        Require(history.Current == null && !history.Move(false), "A fresh clipboard must be empty.");
        var first = Pattern(0);
        history.Add(first);
        Require(history.Current?.Terrain == first && !history.Move(false) && !history.Move(true),
            "Terrain must be usable without any building entries.");
        history.Add(default(EntityPlacementHistoryEntry));
        history.Add(Pattern(1));
        Require(history.Move(false) && history.Current!.Terrain == null && history.Offset == 1
            && history.Move(false) && history.Current!.Terrain == first && !history.Move(false)
            && history.Move(true) && history.Current!.Terrain == null,
            "Browsing mixed history must move exactly one entry without wrapping.");
        history.Newest();
        Require(history.Current!.Terrain!.Equals(Pattern(1)), "Browsing reordered history.");
        history.Add(default(EntityPlacementHistoryEntry));
        Require(history.Count == 3 && history.BuildingCount == 1 && history.Current!.Terrain == null,
            "A repeated building checksum must move to the front.");
        for (int i = 2; i < 49; i++) history.Add(Pattern(i));
        history.Add(Pattern(0, 100, 25));
        Require(history.Count == 50 && history.Current!.Terrain!.Equals(first), "Duplicate evicted a distinct entry.");
        history.Add(Pattern(49));
        Require(history.BuildingCount == 1 && history.Count == 50, "Terrain eviction removed a building.");
        history.Add(Pattern(50));
        Require(history.BuildingCount == 0 && history.Count == 50, "The oldest building must also be evictable.");
        var fresh = new ClipboardHistory();
        Require(fresh.Current == null && fresh.Count == 0, "Clipboard history leaked into a fresh world.");
    }
}
#endif
