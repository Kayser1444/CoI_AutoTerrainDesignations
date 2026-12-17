// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using Mafi;
using Mafi.Core.Prototypes;
using Mafi.Core.Terrain.Designation;
using Mafi.Localization;
using Mafi.Unity.Terrain.Designation;
using Mafi.Unity.Utils;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static readonly Dictionary<Tile2i, DesignationData> s_farmlandProbeCells = new();
    private static readonly Dictionary<Tile2i, DesignationData> s_farmlandIntentPreviewCells = new();
    private static readonly Dictionary<Tile2i, int> s_farmlandBrushHeights = new();
    private static readonly Dictionary<Tile2i, int> s_farmlandBrushDesired = new();
    private static readonly List<Tile2i> s_farmlandBrushExpired = new();
    private static Dictionary<Tile2i, int>? s_farmlandRenderedSnapshot;
    private static readonly Dictionary<Tile2i, TerrainDesignationProto> s_farmlandProbeDrawn = new();
    private static readonly HashSet<Tile2i> s_farmlandProbeCovered = new();
    private static TerrainDesignationProto? s_farmlandProbeProto;
    private static TerrainDesignationProto? s_readyFarmlandPreviewProto;
    private static TerrainDesignationProto? s_farmlandRemovalPreviewProto;
    private static bool s_farmlandBrushShowsRemoval;
    private static IActivator? s_farmlandProbeActivator;
    private static bool s_farmlandProbeWriting;

    internal static void ApplyFarmlandOverlayProbePatches(Harmony harmony)
    {
        Patch("syncUpdate", nameof(FarmlandProbeSync));
        harmony.Patch(
            AccessTools.Method(typeof(TerrainDesignationsRenderer), "deactivate"),
            prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(FarmlandProbeDeactivate)));
        Patch(nameof(TerrainDesignationsRenderer.AddOrUpdatePreviewDesignation), nameof(FarmlandProbePreviewAdded));
        Patch(nameof(TerrainDesignationsRenderer.RemovePreviewDesignation), nameof(FarmlandProbePreviewRemoved));

        void Patch(string methodName, string postfixName)
        {
            harmony.Patch(
                AccessTools.Method(typeof(TerrainDesignationsRenderer), methodName),
                postfix: new HarmonyMethod(typeof(AutoDepthDesignation), postfixName));
        }
    }

    internal static string SetFarmlandOverlayProbeCell(int x, int y, int height)
    {
        if (s_desigRenderer == null || s_desigManager == null)
            return "Terrain renderer is unavailable.";
        Tile2i origin = new Tile2i(x, y);
        var size = s_desigManager.TerrainManager.TerrainSize;
        if (x < 0 || y < 0 || x >= size.X - 4 || y >= size.Y - 4
            || SnapToDesignationGrid(origin) != origin)
            return "Use a 4x4-aligned origin inside the map.";

        s_farmlandProbeCells[origin] = new DesignationData(origin, new HeightTilesI(height));
        RemoveFarmlandProbePreview(origin);
        return FarmlandOverlayProbeStatus();
    }

    internal static string SetFarmlandOverlayProbeVisible(bool visible)
    {
        if (s_desigRenderer == null)
            return "Terrain renderer is unavailable.";
        s_farmlandProbeActivator ??= s_desigRenderer.CreateActivator();
        s_farmlandProbeActivator.SetActive(visible);
        return FarmlandOverlayProbeStatus();
    }

    internal static string CoverFarmlandOverlayProbeCell(int x, int y, bool cover)
    {
        Tile2i origin = new Tile2i(x, y);
        if (s_desigRenderer == null || s_miningProto == null ||
            !s_desigRenderer.IsActive || !s_farmlandProbeCells.TryGetValue(origin, out var data))
            return "Show the overlay and add the probe cell first.";
        if (cover)
            s_desigRenderer.AddOrUpdatePreviewDesignation(s_miningProto, data);
        else
            s_desigRenderer.RemovePreviewDesignation(origin);
        return FarmlandOverlayProbeStatus();
    }

    internal static string FarmlandOverlayProbeStatus()
    {
        string status = $"[ATD Farmland Overlay Probe] active={s_desigRenderer?.IsActive == true}, "
            + $"cells={s_farmlandProbeCells.Count}, drawn={s_farmlandProbeDrawn.Count}, "
            + $"coveredByPreview={s_farmlandProbeCovered.Count}";
        Log.Info(status);
        return status;
    }

    internal static string ClearFarmlandOverlayProbe()
    {
        foreach (Tile2i origin in s_farmlandProbeCells.Keys)
            RemoveFarmlandProbePreview(origin);
        ResetFarmlandOverlayProbe();
        return FarmlandOverlayProbeStatus();
    }

    internal static void ResetFarmlandOverlayProbe()
    {
        s_farmlandProbeActivator?.DeactivateIfActive();
        s_farmlandProbeActivator = null;
        s_farmlandProbeCells.Clear();
        s_farmlandIntentPreviewCells.Clear();
        s_farmlandRenderedSnapshot = null;
        s_farmlandProbeDrawn.Clear();
        s_farmlandProbeCovered.Clear();
    }

    private static void DrawFarmlandBrushPreview(Tile2i start, Tile2i end, int height)
    {
        s_farmlandBrushDesired.Clear();
        foreach (Tile2i origin in FarmlandRectangle(start, end))
            s_farmlandBrushDesired.Add(origin, height);
        UpdateFarmlandBrushPreview(showRemoval: false);
    }

    private static void DrawFarmlandRemovalPreview(Tile2i start, Tile2i end)
    {
        s_farmlandBrushDesired.Clear();
        // The native renderer highlights live designations, including an intent's materialized work.
        foreach (FarmlandIntent cell in GetFarmlandRemovalCells(start, end))
            if (s_desigManager?.GetDesignationAt(cell.Origin).HasValue == false)
                s_farmlandBrushDesired.Add(cell.Origin, cell.Height);
        UpdateFarmlandBrushPreview(showRemoval: true);
    }

    private static void UpdateFarmlandBrushPreview(bool showRemoval)
    {
        if (s_desigRenderer is not { IsActive: true } renderer)
            return;

        foreach (Tile2i origin in s_farmlandBrushHeights.Keys)
        {
            if (!s_farmlandBrushDesired.ContainsKey(origin))
                s_farmlandBrushExpired.Add(origin);
        }
        foreach (Tile2i origin in s_farmlandBrushExpired)
        {
            WriteFarmlandProbePreview(() => renderer.RemovePreviewDesignation(origin));
            s_farmlandBrushHeights.Remove(origin);
        }
        s_farmlandBrushExpired.Clear();

        if (s_farmlandBrushDesired.Count == 0)
            return;

        var proto = showRemoval
            ? (s_farmlandRemovalPreviewProto ??= CreateFarmlandPreviewProto("ATD_FarmlandRemovalPreview",
                new ColorRgba(255, 66, 66, 220)))
            : (s_farmlandProbeProto ??= CreateFarmlandProbeProto());
        foreach (var cell in s_farmlandBrushDesired)
        {
            Tile2i origin = cell.Key;
            int height = cell.Value;
            if (s_farmlandProbeCovered.Contains(origin)
                || (showRemoval == s_farmlandBrushShowsRemoval
                    && s_farmlandBrushHeights.TryGetValue(origin, out int current) && current == height))
                continue;

            var data = new DesignationData(origin, new HeightTilesI(height));
            WriteFarmlandProbePreview(() => renderer.AddOrUpdatePreviewDesignation(proto, data));
            // Both layers use the same renderer slot. The next sync restores
            // any standing intent when the brush leaves this origin.
            s_farmlandProbeDrawn.Remove(origin);
            s_farmlandBrushHeights[origin] = height;
        }
        s_farmlandBrushShowsRemoval = showRemoval;
    }

    private static void ClearFarmlandBrushPreview()
    {
        if (s_desigRenderer is { IsActive: true } renderer)
            foreach (Tile2i origin in s_farmlandBrushHeights.Keys)
                WriteFarmlandProbePreview(() => renderer.RemovePreviewDesignation(origin));
        s_farmlandBrushHeights.Clear();
    }

    private static void FarmlandProbeSync(TerrainDesignationsRenderer __instance)
    {
        if (__instance != s_desigRenderer || !__instance.IsActive || s_desigManager == null)
            return;

        var snapshot = Volatile.Read(ref s_farmlandSnapshot);
        if (snapshot != s_farmlandRenderedSnapshot)
        {
            // Don't tear down every existing plot when another farm is painted.
            if (s_farmlandRenderedSnapshot != null)
                foreach (var cell in s_farmlandRenderedSnapshot)
                    if (!snapshot.TryGetValue(cell.Key, out int height) || height != cell.Value)
                    {
                        RemoveFarmlandProbePreview(cell.Key);
                        s_farmlandIntentPreviewCells.Remove(cell.Key);
                    }
            foreach (var cell in snapshot)
                if (!s_farmlandIntentPreviewCells.ContainsKey(cell.Key))
                    s_farmlandIntentPreviewCells.Add(cell.Key, new DesignationData(cell.Key, new HeightTilesI(cell.Value)));
            s_farmlandRenderedSnapshot = snapshot;
        }

        // Vanilla stores the color in each preview instance. Rewriting the slots
        // we own updates existing cells even while the simulation is paused.
        var color = FarmlandColor.SetA(220);
        bool recolor = s_farmlandProbeProto == null || !s_farmlandProbeProto.Graphics.ColorCanBeFulfilled.Equals(color);
        if (recolor)
        {
            s_farmlandProbeProto = CreateFarmlandProbeProto();
            if (!s_farmlandBrushShowsRemoval)
                foreach (var brush in s_farmlandBrushHeights)
                    if (!s_farmlandProbeCovered.Contains(brush.Key))
                    {
                        var data = new DesignationData(brush.Key, new HeightTilesI(brush.Value));
                        WriteFarmlandProbePreview(() => __instance.AddOrUpdatePreviewDesignation(s_farmlandProbeProto, data));
                    }
        }
        var readyColor = ReadyFarmlandColor.SetA(220);
        if (s_readyFarmlandPreviewProto == null || !s_readyFarmlandPreviewProto.Graphics.ColorCanBeFulfilled.Equals(readyColor))
            s_readyFarmlandPreviewProto = CreateFarmlandPreviewProto("ATD_ReadyFarmlandPreview", readyColor);

        var ready = Volatile.Read(ref s_readyFarmlandSnapshot);
        foreach (var cell in s_farmlandProbeCells)
            DrawFarmlandPreview(__instance, cell.Key, cell.Value, s_farmlandProbeProto!);
        foreach (var cell in s_farmlandIntentPreviewCells)
            if (!s_farmlandProbeCells.ContainsKey(cell.Key))
                DrawFarmlandPreview(__instance, cell.Key, cell.Value,
                    ready.TryGetValue(cell.Key, out int height) && height == cell.Value.OriginTargetHeight.Value
                        ? s_readyFarmlandPreviewProto : s_farmlandProbeProto!);
    }

    private static void DrawFarmlandPreview(TerrainDesignationsRenderer renderer, Tile2i origin, DesignationData data,
        TerrainDesignationProto proto)
    {
        if (s_farmlandBrushHeights.ContainsKey(origin))
            return;

        if (s_farmlandProbeCovered.Contains(origin) || s_desigManager!.GetDesignationAt(origin).HasValue)
        {
            RemoveFarmlandProbePreview(origin);
        }
        else if (!s_farmlandProbeDrawn.TryGetValue(origin, out var drawn) || !ReferenceEquals(drawn, proto))
        {
            WriteFarmlandProbePreview(() => renderer.AddOrUpdatePreviewDesignation(proto, data));
            s_farmlandProbeDrawn[origin] = proto;
        }
    }

    private static TerrainDesignationProto CreateFarmlandProbeProto() =>
        CreateFarmlandPreviewProto("ATD_FarmlandOverlayProbe", FarmlandColor.SetA(220));

    private static TerrainDesignationProto CreateFarmlandPreviewProto(string id, ColorRgba color) =>
        new TerrainDesignationProto(
            new Proto.ID(id), Proto.Str.Empty, false, 1, false,
            LocStr.Empty, false, false,
            new TerrainDesignationProto.Gfx(color, color, color, color),
            isFulfilledFn: (_, _, _, _) => false);

    private static void FarmlandProbeDeactivate(TerrainDesignationsRenderer __instance)
    {
        if (__instance != s_desigRenderer)
            return;
        // Clear our slots before vanilla discards empty chunks. Nonempty chunks
        // retain their previews and could otherwise show stale farmland.
        ClearFarmlandBrushPreview();
        foreach (Tile2i origin in s_farmlandProbeCells.Keys)
            RemoveFarmlandProbePreview(origin);
        foreach (Tile2i origin in s_farmlandIntentPreviewCells.Keys)
            RemoveFarmlandProbePreview(origin);
        s_farmlandProbeCovered.Clear();
    }

    private static void FarmlandProbePreviewAdded(
        TerrainDesignationsRenderer __instance, DesignationData __1, bool __runOriginal)
    {
        if (__runOriginal && !s_farmlandProbeWriting && __instance == s_desigRenderer
            && (s_farmlandProbeCells.ContainsKey(__1.OriginTile)
                || s_farmlandIntentPreviewCells.ContainsKey(__1.OriginTile)
                || s_farmlandBrushHeights.ContainsKey(__1.OriginTile)))
        {
            s_farmlandProbeDrawn.Remove(__1.OriginTile);
            s_farmlandBrushHeights.Remove(__1.OriginTile);
            s_farmlandProbeCovered.Add(__1.OriginTile);
        }
    }

    private static void FarmlandProbePreviewRemoved(
        TerrainDesignationsRenderer __instance, Tile2i __0, bool __runOriginal)
    {
        if (__runOriginal && !s_farmlandProbeWriting && __instance == s_desigRenderer)
        {
            s_farmlandProbeDrawn.Remove(__0);
            s_farmlandBrushHeights.Remove(__0);
            s_farmlandProbeCovered.Remove(__0);
        }
    }

    private static void RemoveFarmlandProbePreview(Tile2i origin)
    {
        if (s_farmlandProbeDrawn.Remove(origin) && s_desigRenderer != null)
            WriteFarmlandProbePreview(() => s_desigRenderer.RemovePreviewDesignation(origin));
    }

    private static void WriteFarmlandProbePreview(System.Action write)
    {
        bool wasAtdPreviewActive = s_atdPreviewActive;
        s_atdPreviewActive = s_farmlandProbeWriting = true;
        try { write(); }
        finally
        {
            s_farmlandProbeWriting = false;
            s_atdPreviewActive = wasAtdPreviewActive;
        }
    }
}
