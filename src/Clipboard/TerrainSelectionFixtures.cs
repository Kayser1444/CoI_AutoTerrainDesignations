#if ATD_REPLAY_LAB
// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using Mafi;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.UiState;
using Mafi.Serialization;

namespace AutoTerrainDesignations.Clipboard;

internal static partial class TerrainDesignationPatternFixtures
{
    private static void SelectionFilters()
    {
        var hud = new HudStateManager();
        // The game's dictionary uses Array.Fill, absent from the standalone
        // .NET Framework host. The regular .NET 8 suite exercises the native HUD.
        var stored = new Dictionary<string, bool>();
        TerrainSelection Open(bool isCut) => Environment.Version.Major >= 8
            ? new TerrainSelection(hud, isCut)
            : new TerrainSelection(isCut, key => stored.TryGetValue(key, out var value) ? value : null,
                (key, value) => stored[key] = value);
        var copy = Open(isCut: false);
        var cut = Open(isCut: true);
        Require(!copy.PreferTerrain && !cut.PreferTerrain, "A new save should open both tools in automatic mode.");
        copy.RememberMode(true);
        Require(Open(false).PreferTerrain && !Open(true).PreferTerrain, "Copy changed Cut's mode.");
        var farm = new Dictionary<Tile2i, int> { [new Tile2i(12, 4)] = 16 };
        var area = RectangleTerrainArea2i.FromTwoPositions(new Tile2i(15, 5), new Tile2i(3, 7));
        TerrainDesignationSample? Read(Tile2i tile)
        {
            if (farm.ContainsKey(tile)) throw new InvalidOperationException("Farm preparation leaked into selection.");
            return Flat(tile.X, tile.Y, (TerrainDesignationKind)(tile.X / 4 + 1), 10);
        }

        copy.Refresh(area, farm, Read);
        Require(copy.Cells.Count == 4 && copy.Capture()?.Width == 16,
            "All four types should be included by default across the inclusive snapped rectangle.");
        foreach (TerrainDesignationKind only in Enum.GetValues(typeof(TerrainDesignationKind)))
        {
            foreach (TerrainDesignationKind kind in Enum.GetValues(typeof(TerrainDesignationKind)))
                copy[kind] = kind == only;
            copy.Refresh(area, farm, Read);
            var pattern = copy.Capture()!;
            var cell = copy.Cells[new Tile2i(4 * ((int)only - 1), 4)];
            Require(copy.Cells.Count == 1 && cell.OriginalType == only && pattern.Width == 4
                && pattern.Cells[0].OriginalType == only, $"Selection and capture disagree for {only}.");
            if (only == TerrainDesignationKind.Farmland)
                Require(cell.Targets == (16, 16, 16, 16), "Farmland must keep its final height.");
        }
        cut[TerrainDesignationKind.Farmland] = false;
        if (Environment.Version.Major >= 8)
        {
            using var stream = new MemoryStream();
            using (var writer = new BlobWriter(stream))
            {
                HudStateManager.Serialize(hud, writer);
                writer.FinalizeSerialization();
            }
            var reader = new BlobReader(stream.ToArray(), loadedSaveVersion: 361);
            hud = HudStateManager.Deserialize(reader);
            reader.FinalizeLoading(Option.None);
        }
        var reopenedCopy = Open(isCut: false);
        var reopenedCut = Open(isCut: true);
        Require(reopenedCopy.PreferTerrain && !reopenedCut.PreferTerrain, "Reload lost the saved tool modes.");
        reopenedCopy.RememberMode(false);
        reopenedCut.RememberMode(true);
        Require(!Open(false).PreferTerrain && Open(true).PreferTerrain
            && !new TerrainSelection(new HudStateManager(), isCut: true).PreferTerrain,
            "Changing a mode crossed tools or saves.");
        reopenedCopy.Refresh(area, farm, Read);
        reopenedCut.Refresh(area, farm, Read);
        Require(reopenedCopy.Cells.Count == 1 && reopenedCut.Cells.Count == 3
            && reopenedCopy[TerrainDesignationKind.Farmland] && !reopenedCut[TerrainDesignationKind.Farmland],
            "Copy and Cut must restore their own preferences.");
        reopenedCopy[TerrainDesignationKind.Farmland] = false;
        reopenedCopy.Refresh(area, farm, Read);
        Require(reopenedCopy.Cells.Count == 0 && reopenedCopy.Capture() == null,
            "Turning every filter off left a stale selection.");
        Require(new TerrainSelection(new HudStateManager(), isCut: false)[TerrainDesignationKind.Leveling],
            "A new world inherited disabled filters.");
    }

    private static void SelectionFeedback()
    {
        var tool = new TerrainSelection(false, _ => null, (_, _) => { });
        var highlights = new Dictionary<Tile2i, TerrainDesignationSample>();
        int reads = 0, changes = 0;
        tool.HighlightChanged += (tile, sample) =>
        {
            changes++;
            if (sample.HasValue) highlights[tile] = sample.Value;
            else Require(highlights.Remove(tile), "Removed an absent highlight.");
        };
        var start = new Tile2i(16, 16);
        void Move(int x, int y) => tool.Preview(RectangleTerrainArea2i.FromTwoPositions(start, new Tile2i(x, y)), tile =>
        {
            reads++;
            return Flat(tile.X, tile.Y, TerrainDesignationKind.Mining, 3);
        });

        Move(16, 16);
        Move(19, 19);
        Require(reads == 1 && changes == 1 && highlights.ContainsKey(start),
            "Starting a drag or moving within one cell rebuilt the hover highlight.");
        Move(27, 23);
        Require(reads == 6 && changes == 6 && highlights.Count == 6, "Expansion revisited the overlap.");
        Move(20, 27);
        Require(reads == 8 && changes == 10 && highlights.Count == 6 && !highlights.ContainsKey(start.AddX(8))
            && highlights.ContainsKey(start.AddY(8)), "Changing both edges missed part of a strip.");
        Move(12, 12);
        Require(reads == 11 && highlights.Count == 4 && highlights.ContainsKey(start), "Reverse drag lost the anchor.");
        tool[TerrainDesignationKind.Mining] = false;
        Move(12, 12);
        Require(highlights.Count == 0 && tool.Cells.Count == 0, "A stationary filter change was ignored.");
        tool[TerrainDesignationKind.Mining] = true;
        Move(12, 12);
        tool.Refresh(new RectangleTerrainArea2i(start, RelTile2i.Zero), new Dictionary<Tile2i, int> { [start] = 9 }, _ => null);
        Require(tool.Cells.Count == 1 && highlights[start].OriginalType == TerrainDesignationKind.Farmland
            && highlights[start].Targets.NW == 9, "Release trusted a stale preview.");
        tool.Clear();
        Require(highlights.Count == 0 && tool.Cells.Count == 0, "Highlight survived cancellation.");

        // A 1,024 x 256 displacement includes both endpoint cells. Expanding
        // by the last column should inspect 65 new cells, not 16,705.
        Move(1039, 272);
        reads = changes = 0;
        Move(1040, 272);
        tool.UpdatePreviewCell(new Tile2i(12, 16), Flat(12, 16, TerrainDesignationKind.Leveling, 8));
        Move(1040, 272);
        Require(highlights.Count == 16705 && reads == 65 && changes == 65,
            "A large drag revisited unchanged cells or reacted to unrelated work.");
        tool.UpdatePreviewCell(start, null);
        tool.Preview(RectangleTerrainArea2i.FromTwoPositions(start, new Tile2i(1040, 272)),
            _ => throw new InvalidOperationException("Single-cell edit rescanned a stationary selection."));
        Require(highlights.Count == 16704 && !highlights.ContainsKey(start) && changes == 66,
            "A stationary selection missed a removal or redrew unchanged work.");
        tool.UpdatePreviewCell(start, Flat(16, 16, TerrainDesignationKind.Dumping, 5));
        Require(highlights[start].OriginalType == TerrainDesignationKind.Dumping && changes == 67,
            "The replacement never appeared under a stationary cursor.");
    }

    private static void SelectionExtents()
    {
        var tool = new TerrainSelection(new HudStateManager(), isCut: false);
        var farm = new Dictionary<Tile2i, int>();
        var anchor = new Tile2i(1051, 1051);
        var single = TerrainSelection.Align(new RectangleTerrainArea2i(anchor, RelTile2i.Zero));
        Require(single.Origin == new Tile2i(1048, 1048) && single.PlusXyTileIncl == anchor,
            "The initial zero-size mouse-down rectangle must select the hovered cell.");

        // These are the endpoints after vanilla's budget (1024×257 becomes
        // 1024×256). Do not apply a second displacement limit during capture.
        foreach (int dx in new[] { -1024, 1024 })
        foreach (int dy in new[] { -256, 0, 256 })
        foreach (bool swap in new[] { false, true })
        {
            var end = anchor + (swap ? new RelTile2i(dy, dx) : new RelTile2i(dx, dy));
            var area = RectangleTerrainArea2i.FromTwoPositions(anchor, end);
            int visits = 0;
            tool.Refresh(area, farm, tile =>
            {
                visits++;
                if (tile != TerrainDesignation.GetOrigin(anchor) && tile != TerrainDesignation.GetOrigin(end)) return null;
                return Flat(tile.X, tile.Y, TerrainDesignationKind.Leveling, 5);
            });
            var pattern = tool.Capture()!;
            Require(visits == 257 * (dy == 0 ? 1 : 65) && tool.Cells.Count == 2
                && pattern.Cells.Count == 2 && (swap ? pattern.Height : pattern.Width) == 1028,
                $"Wrong selection extent from {anchor} to {end}.");
        }
    }
}
#endif
