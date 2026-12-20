// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using HarmonyLib;
using Mafi;
using Mafi.Collections;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Input;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity.Audio;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui.Controllers.Designations;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static TerrainDesignationController? s_farmlandRemovalPreviewController;
    private static readonly HashSet<Tile2i> s_farmlandClearedSupportOrigins = new();

    internal static void ApplyFarmlandRemovalPatches(Harmony harmony)
    {
        PatchController("handleInitialState", nameof(BeginNativeRemoval), prefix: false);
        PatchController("sync", nameof(PreviewFilteredRemoval), prefix: true);
        PatchController("handleUndesignation", nameof(IncludeFarmlandInNativeRemoval), prefix: true);
        PatchController("sync", nameof(PreviewFarmlandInNativeRemoval), prefix: false);
        PatchController("clearPreview", nameof(ClearNativeFarmlandRemovalPreview), prefix: false);

        // Only the explicit removal command cancels painted intent. The manager also
        // removes designations when switching work phases or replacing native work.
        var target = typeof(TerrainDesignationsManager).GetInterfaceMap(typeof(IAction<RemoveDesignationsCmd>));
        int invoke = Array.FindIndex(target.InterfaceMethods, method => method.Name == nameof(IAction<RemoveDesignationsCmd>.Invoke));
        harmony.Patch(target.TargetMethods[invoke],
            prefix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(CaptureFarmlandBeforeNativeRemoval)),
            postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(ClearFarmlandAfterNativeRemoval)));

        void PatchController(string name, string patchName, bool prefix)
        {
            var patch = new HarmonyMethod(typeof(AutoDepthDesignation), patchName);
            harmony.Patch(AccessTools.Method(typeof(TerrainDesignationController), name),
                prefix: prefix ? patch : null, postfix: prefix ? null : patch);
        }
    }

    private static IEnumerable<FarmlandIntent> GetFarmlandRemovalCells(Tile2i start, Tile2i end)
    {
        TerrainDesignationsManager.GetCanonicalDesignationRange(start, end, out Tile2i min, out Tile2i max);
        var snapshot = Volatile.Read(ref s_farmlandSnapshot);
        foreach (var origin in FarmlandRectangle(min, max))
            if (snapshot.TryGetValue(origin, out int height))
                yield return new FarmlandIntent(origin, height);
    }

    internal static void ClearFarmlandDesignationsInTower(IAreaManagingTower tower)
    {
        if (!s_farmlandEnabled || s_desigManager == null)
            return;

        var origins = new HashSet<Tile2i>();
        origins.UnionWith(s_farmlandIntent.Keys.Where(origin => IsOriginInsideTower(tower, origin)));
        origins.UnionWith(s_farmlandWork.Keys.Where(origin => IsOriginInsideTower(tower, origin)));
        origins.UnionWith(s_farmlandRim.Keys.Where(origin => IsOriginInsideTower(tower, origin)));
        origins.UnionWith(s_farmlandShoulders.Keys.Where(origin => IsOriginInsideTower(tower, origin)));
        origins.UnionWith(s_farmlandAccessRamps.Keys.Where(origin => IsOriginInsideTower(tower, origin)));
        if (origins.Count == 0)
            return;

        foreach (Tile2i origin in origins)
        {
            s_farmlandClearedSupportOrigins.Add(origin);
            CancelFarmlandPlacementsAt(origin);
            if (s_farmlandIntent.TryGetValue(origin, out int height))
                RemoveOwnedFarmlandWork(origin, height);
            else
                s_farmlandWork.Remove(origin);
            RemoveFarmlandRimAt(origin);
            RemoveFarmlandShoulderAt(origin);
            RemoveFarmlandAccessRampAt(origin);
            s_farmlandIntent.Remove(origin);
        }

        FinishFarmlandIntentEdits();
    }

    private static Tile2i GetDesignationRemovalEnd(Tile2i start, Tile2i cursor)
    {
        int limit = TerrainDesignationController.MAX_AREA_SIZE_REMOVE.Value;
        return start + (cursor - start).Clamp(-limit, limit);
    }

    private static Option<IInputCommand> ScheduleSharedDesignationRemoval(IInputScheduler input,
        IEnumerable<Tile2i> ordinaryOrigins, IEnumerable<Tile2i> farmlandOrigins)
    {
        Tile2i[] origins = ordinaryOrigins.Concat(farmlandOrigins).Distinct().ToArray();
        if (origins.Length == 0)
            return Option<IInputCommand>.None;

        var builder = new ImmutableArrayBuilder<Tile2i>(origins.Length);
        for (int i = 0; i < origins.Length; i++)
            builder[i] = origins[i];
        return input.ScheduleInputCmd(new RemoveDesignationsCmd(builder.GetImmutableArrayAndClear()));
    }

    private static bool IncludeFarmlandInNativeRemoval(TerrainDesignationController __instance,
        ref TerrainDesignationController.State? __result)
    {
        if (!__instance.m_shortcutsManager.IsUp(Shortcuts.ClearDesignation))
            return true;
        if (__instance == s_filteredController)
        {
            __instance.m_ongoingCommand = s_filteredRemoval!.Submit(__instance.m_inputScheduler);
            __instance.m_uiSounds.Play(__instance.m_ongoingCommand.HasValue ? UiSound.DesignationRemove : UiSound.InvalidOp);
            EndFilteredRemoval(__instance);
            __result = TerrainDesignationController.State.Initial;
            return false;
        }
        if (!s_farmlandEnabled) return true;

        Tile2i start = __instance.m_areaStart;
        Tile2i end = __instance.m_terrainCursor.HasValue
            ? GetDesignationRemovalEnd(start, __instance.m_terrainCursor.Tile2iClampedToLimits)
            : __instance.m_areaEnd;
        var farmlandOrigins = GetFarmlandRemovalCells(start, end)
            .Select(cell => cell.Origin).ToArray();
        if (farmlandOrigins.Length == 0)
            return true;

        __instance.m_ongoingCommand = ScheduleSharedDesignationRemoval(__instance.m_inputScheduler,
            __instance.m_manager.SelectDesignationsInArea(start, end)
                .Where(designation => __instance.m_isAllowedToRemovePred(designation))
                .Select(designation => designation.OriginTileCoord), farmlandOrigins);
        __instance.m_uiSounds.Play(UiSound.DesignationRemove);
        __result = TerrainDesignationController.State.Initial;
        return false;
    }

    private static void PreviewFarmlandInNativeRemoval(TerrainDesignationController __instance)
    {
        if (__instance == s_filteredController) return;
        if (!s_farmlandEnabled || __instance.m_state != TerrainDesignationController.State.Undesignation)
        {
            ClearNativeFarmlandRemovalPreview(__instance);
            return;
        }

        s_farmlandRemovalPreviewController = __instance;
        DrawFarmlandRemovalPreview(__instance.m_areaStart, __instance.m_areaEnd);
    }

    private static void ClearNativeFarmlandRemovalPreview(TerrainDesignationController __instance)
    {
        EndFilteredRemoval(__instance);
        if (s_farmlandRemovalPreviewController != __instance)
            return;
        s_farmlandRemovalPreviewController = null;
        ClearFarmlandBrushPreview();
    }

    private static bool CaptureFarmlandBeforeNativeRemoval(TerrainDesignationsManager __instance,
        RemoveDesignationsCmd __0, out List<Tile2i>? __state)
    {
        __state = null;
        if (!RecheckRemoval(__instance, __0)) return false;
        if (!s_farmlandEnabled || s_farmlandIntent.Count == 0 || s_desigManager is not { } manager)
            return true;

        foreach (Tile2i origin in __0.Origins)
        {
            var live = manager.GetDesignationAt(origin);
            if (s_farmlandIntent.ContainsKey(origin) || (live.HasValue
                && (FarmlandShoulderMatches(origin, live.Value) || FarmlandAccessRampMatches(live.Value)
                    || (s_farmlandRim.TryGetValue(origin, out int rim) && FarmlandRimMatches(origin, rim)))))
                (__state ??= new List<Tile2i>()).Add(origin);
        }
        return true;
    }

    private static void ClearFarmlandAfterNativeRemoval(List<Tile2i>? __state)
    {
        if (__state == null)
            return;

        foreach (Tile2i origin in __state)
            RetireDisplacedFarmland(origin);

        FinishFarmlandIntentEdits();
    }

    // Vanilla already removed the old order. The new one can have exactly
    // the same shape as the old preparation or ramp. Only retire ownership.
    private static bool RetireDisplacedFarmland(Tile2i origin)
    {
        bool displaced = s_farmlandRim.Remove(origin);
        displaced |= s_farmlandShoulders.Remove(origin);
        displaced |= ForgetFarmlandAccessRamp(origin);
        displaced |= s_farmlandWork.Remove(origin);
        if (s_farmlandIntent.Remove(origin))
        {
            CancelFarmlandPlacementsAt(origin);
            displaced = true;
        }
        if (displaced) s_farmlandClearedSupportOrigins.Add(origin);
        return displaced;
    }

    private static void AllowFarmlandSupportNear(Tile2i origin)
    {
        if (s_farmlandClearedSupportOrigins.Count == 0) return;
        for (int x = -4; x <= 4; x += 4)
            for (int y = -4; y <= 4; y += 4)
                s_farmlandClearedSupportOrigins.Remove(origin + new RelTile2i(x, y));
    }

    private static void SaveFarmlandClearedSupportOrigins(StringBuilder json)
    {
        if (s_farmlandClearedSupportOrigins.Count == 0)
            return;
        json.Append(",\"clearedSupport\":[");
        bool first = true;
        foreach (Tile2i origin in s_farmlandClearedSupportOrigins.OrderBy(cell => cell.X).ThenBy(cell => cell.Y))
        {
            if (!first)
                json.Append(',');
            first = false;
            json.Append(FormattableString.Invariant($"{{\"x\":{origin.X},\"y\":{origin.Y}}}"));
        }
        json.Append(']');
    }

    private static void LoadFarmlandClearedSupportOrigins(Dict<string, object> root)
    {
        if (s_farmlandIntent.Count == 0 || !root.TryGetValue("clearedSupport", out object raw) || raw is not object[] records)
            return;
        foreach (object value in records)
            if (value is Dict<string, object> cell && TryGetInt(cell, "x", out int x) && TryGetInt(cell, "y", out int y))
            {
                var origin = new Tile2i(x, y);
                if (IsFarmlandOriginValid(origin) && !s_farmlandIntent.ContainsKey(origin))
                    s_farmlandClearedSupportOrigins.Add(origin);
            }
    }

}
