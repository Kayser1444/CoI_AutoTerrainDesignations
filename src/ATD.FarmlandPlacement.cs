// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mafi;
using Mafi.Collections.ImmutableCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Farms;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Static;
using Mafi.Core.Entities.Static.Commands;
using Mafi.Core.Entities.Static.Layout;
using Mafi.Core.Entities.Validators;
using Mafi.Core.Input;
using Mafi.Core.Prototypes;
using Mafi.Core.Terrain;
using Mafi.Localization;
using Mafi.Unity.InputControl.Factory;
using Mafi.Unity.Ui;
using Mafi.Unity.Utils;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static readonly List<PlacementIntentBatch> s_pendingFarmlandPlacements = new();
    private static BatchCreateStaticEntitiesCmd? s_farmlandReplay;
    private static EntitiesCommandsProcessor? s_farmlandPlacementProcessor;
    private static UiContext? s_farmlandPlacementUi;
    private static IActivator? s_farmlandHoverOverlay;
    private static bool s_farmlandHoverDrawn;

    [ThreadStatic] private static TerrainValidationScope? s_farmlandValidation;

    private sealed class TerrainValidationScope
    {
        public bool NeedsPreparation;
    }

    private sealed class FarmHover
    {
        public readonly FarmProto Proto;
        public readonly TileTransform Transform;
        public readonly int Version;

        public FarmHover(FarmProto proto, TileTransform transform, int version)
        {
            Proto = proto;
            Transform = transform;
            Version = version;
        }
    }

    // The preview manager pools objects. Tie the validation to both the proto
    // and transform, and let the next validation replace the previous snapshot.
    private static readonly ConditionalWeakTable<LayoutEntityPreview, FarmHover> s_farmlandHovers = new();

    internal static void InitializeFarmlandPlacement(DependencyResolver resolver)
    {
        if (resolver.TryResolve(out ICommandProcessor<BatchCreateStaticEntitiesCmd> commands)
            && commands is EntitiesCommandsProcessor processor)
            s_farmlandPlacementProcessor = processor;
        if (resolver.TryResolve(out UiContext context))
            s_farmlandPlacementUi = context;
    }

    private static void ResetFarmlandPlacement()
    {
        ClearFarmlandHover();
        s_farmlandHoverOverlay = null;
        s_pendingFarmlandPlacements.Clear();
        s_farmlandReplay = null;
        s_farmlandPlacementProcessor = null;
        s_farmlandPlacementUi = null;
    }

    private static bool FarmlandPlacementAvailable =>
        s_farmlandEnabled && s_farmlandPlacementProcessor != null && s_protosDb != null
        && s_protosDb.TryGetProto(IdsCore.Technology.TerrainLeveling, out Proto technology)
        && technology.IsUnlockedAndAvailable;

    // Farm-only batches share the same grid and target heights as the manual
    // tool. Existing legacy sessions retain their placement assist.
    private static bool TryDescribeFarmPlacementBatch(
        ImmutableArray<EntityConfigData> items, out Dictionary<Tile2i, int> footprint)
    {
        footprint = new Dictionary<Tile2i, int>();
        var occupiedTiles = new HashSet<Tile2i>();
        foreach (EntityConfigData item in items)
        {
            if (item.Prototype.ValueOrNull is not FarmProto farm || item.Transform is not TileTransform transform
                || !TryAddFarmFootprint(farm, transform, footprint, occupiedTiles))
                return false;
        }
        return footprint.Count != 0;
    }

    private static bool TryAddFarmFootprint(FarmProto farm, TileTransform transform,
        Dictionary<Tile2i, int> footprint, HashSet<Tile2i>? occupiedTiles = null)
    {
        int height = transform.Position.Z;
        if (!IsFarmlandHeightRepresentable(height))
            return false;
        foreach (OccupiedTileRelative tile in farm.Layout.GetOccupiedTilesRelative(transform))
        {
            Tile2i position = transform.Position.Xy + tile.RelCoord;
            if (occupiedTiles != null && !occupiedTiles.Add(position))
                return false;
            Tile2i origin = SnapToDesignationGrid(position);
            if (!IsFarmlandOriginValid(origin)
                || (footprint.TryGetValue(origin, out int existing) && existing != height))
                return false;
            footprint[origin] = height;
        }
        return footprint.Count <= FarmlandIntentLimit;
    }

    private static bool CanApplyFarmFootprint(Dictionary<Tile2i, int> footprint)
    {
        FarmlandIntent[] snapshot = System.Threading.Volatile.Read(ref s_farmlandSnapshot);
        foreach (FarmlandIntent intent in snapshot)
            if (footprint.TryGetValue(intent.Origin, out int height) && height != intent.Height)
                return false;

        int newCells = footprint.Count - snapshot.Count(cell => footprint.ContainsKey(cell.Origin));
        return snapshot.Length + newCells <= FarmlandIntentLimit;
    }

    private static bool TryHandleFarmlandPlacementCommand(
        EntitiesCommandsProcessor processor, BatchCreateStaticEntitiesCmd cmd, out bool runVanilla)
    {
        runVanilla = true;
        if (ReferenceEquals(cmd, s_farmlandReplay))
            return true;

        if (!s_farmlandEnabled || cmd.ConfigData.Any(item =>
            item.Prototype.ValueOrNull is FarmProto farm
            && item.Transform is TileTransform transform
            && GetFarmingTowerForFarm(farm, transform) is { } tower
            && IsUsingLegacyFarmland(tower)))
            return false;
        s_farmlandPlacementProcessor ??= processor;
        if (!FarmlandPlacementAvailable || !TryDescribeFarmPlacementBatch(cmd.ConfigData, out var footprint))
            return true;

        bool needsPreparation = false;
        foreach (EntityConfigData item in cmd.ConfigData)
        {
            if (item.Prototype.Value is not FarmProto { IsUnlockedAndAvailable: true })
                return true;
            var scope = new TerrainValidationScope();
            TerrainValidationScope? previous = s_farmlandValidation;
            s_farmlandValidation = scope;
            EntityValidationResult result;
            try { result = ValidateFarmPlacement(processor, item); }
            finally { s_farmlandValidation = previous; }
            if (!result.IsSuccess)
                return true; // Let the game report the actual placement error.
            needsPreparation |= scope.NeedsPreparation;
        }
        if (!needsPreparation)
            return true;

        runVanilla = false;
        if (!CanApplyFarmFootprint(footprint) || FarmFootprintIsOccupied(footprint))
        {
            cmd.SetResultError(AtdLocalization.FarmlandFootprintConflict.TranslatedString);
            return true;
        }

        foreach (var cell in footprint)
        {
            AllowFarmlandSupportNear(cell.Key);
            RemoveFarmlandAccessRampAt(cell.Key);
            RemoveFarmlandRimAt(cell.Key);
            RemoveFarmlandShoulderAt(cell.Key);
            s_farmlandIntent[cell.Key] = cell.Value;
        }
        var batch = new PlacementIntentBatch(cmd.ConfigData, cmd.ApplyConfiguration, new List<Tile2i>(footprint.Keys))
        {
            RequiredFarmland = footprint,
            BuildMiniZippers = cmd.BuildMiniZippers,
        };
        s_pendingFarmlandPlacements.Add(batch);
        InvalidateFarmlandAccessPlan();
        PublishFarmlandIntent();
        cmd.SetResultSuccess();
        LogDebug($"[ATD FarmPlacementAssist] Deferred farm placement for {footprint.Count} farmland cells.");
        return true;
    }

    private static EntityValidationResult ValidateFarmPlacement(EntitiesCommandsProcessor processor, EntityConfigData item)
    {
        var farm = (FarmProto)item.Prototype.Value;
        var request = processor.m_addRequestFactory.CreateRequestFor(farm, new EntityAddRequestData(item.Transform!.Value));
        try { return processor.m_entitiesManager.CanAdd(request, forceRunAllValidators: true); }
        finally { request.ReturnToPool(); }
    }

    private static bool FarmFootprintIsOccupied(Dictionary<Tile2i, int> footprint) =>
        s_farmlandOccupancy != null && footprint.Keys.Any(origin =>
            EnumerateDesignatableTileCells(origin).Any(tile => s_farmlandOccupancy.IsOccupied(tile)));

    private static void CancelFarmlandPlacementsAt(Tile2i origin)
    {
        s_pendingFarmlandPlacements.RemoveAll(batch => batch.RequiredFarmland!.ContainsKey(origin));
    }

    internal static void TickFarmlandPlacement()
    {
        if (!FarmlandPlacementAvailable || s_desigManager == null
            || s_farmlandPlacementProcessor is not { } processor || s_farmlandSaveSuspended)
            return;

        for (int i = 0; i < s_pendingFarmlandPlacements.Count; i++)
        {
            PlacementIntentBatch batch = s_pendingFarmlandPlacements[i];
            var footprint = batch.RequiredFarmland!;
            if (footprint.Any(cell => !s_farmlandIntent.TryGetValue(cell.Key, out int height) || height != cell.Value))
            {
                s_pendingFarmlandPlacements.RemoveAt(i--);
                continue;
            }
            if (FarmFootprintIsOccupied(footprint))
            {
                s_pendingFarmlandPlacements.RemoveAt(i--);
                ReportFarmlandPlacementFailure(AtdLocalization.FarmlandSiteOccupied.TranslatedString);
                continue;
            }
            if (footprint.Any(cell => !IsFarmlandReady(cell.Key, cell.Value, s_desigManager))
                || FarmlandFootprintHasPendingRim(footprint))
            {
                batch.FarmlandReadySinceTick = null;
                continue;
            }
            if (!batch.FarmlandReadySinceTick.HasValue)
            {
                batch.FarmlandReadySinceTick = s_farmingAutomationTickIndex;
                LogDebug($"[ATD FarmPlacementAssist] Farmland ready; waiting for {FARMING_FILLING_STABILIZATION_SECONDS:0} simulation seconds before placing the farm.");
            }
            if (s_farmingAutomationTickIndex - batch.FarmlandReadySinceTick.Value < FARMING_FILLING_STABILIZATION_SECONDS)
                continue;

            s_pendingFarmlandPlacements.RemoveAt(i);
            PlacePreparedFarmBatch(processor, batch, footprint);
            return;
        }
    }

    private static void PlacePreparedFarmBatch(EntitiesCommandsProcessor processor,
        PlacementIntentBatch batch, Dictionary<Tile2i, int> footprint)
    {
        foreach (EntityConfigData item in batch.Items)
        {
            var validation = ValidateFarmPlacement(processor, item);
            if (validation.IsSuccess)
                continue;
            ReportFarmlandPlacementFailure(validation.ErrorMessage);
            return;
        }

        // The native scheduler saves queued commands. Run the normal placement
        // processor here on the simulation thread so the cache is the sole
        // authority for pending placements across save/load.
        var cmd = new BatchCreateStaticEntitiesCmd(batch.Items, batch.BuildMiniZippers,
            allowValidationSuppression: false, applyConfiguration: batch.OriginalApplyConfiguration);
        s_farmlandReplay = cmd;
        try { processor.Invoke(cmd); }
        catch (Exception ex)
        {
            ReportFarmlandPlacementFailure(ex.Message);
            return;
        }
        finally { s_farmlandReplay = null; }
        if (!cmd.ResultSet || cmd.HasError)
        {
            ReportFarmlandPlacementFailure(cmd.ResultSet ? cmd.ErrorMessage : AtdLocalization.FarmlandPlacementUnconfirmed.TranslatedString);
            return;
        }
        LogDebug($"[ATD FarmPlacementAssist] Placed {batch.Items.Length} farm(s) after farmland settled.");

        foreach (var cell in footprint)
        {
            CancelFarmlandPlacementsAt(cell.Key);
            RemoveOwnedFarmlandWork(cell.Key, cell.Value);
            s_farmlandIntent.Remove(cell.Key);
        }
        InvalidateFarmlandAccessPlan();
        PublishFarmlandIntent();
    }

    private static void ReportFarmlandPlacementFailure(string detail)
    {
        s_log.Warning("[ATD FarmPlacementAssist] " + detail);
        if (s_farmlandPlacementUi is { } context)
            context.GameLoopEvents.InvokeInSyncNotSaved(() =>
                context.UiRoot.ToastNotifProvider.ShowFailure(AtdLocalization.FarmlandPlacementFailed, detail.AsLoc()));
    }

    private static void AllowFarmFertilityPreparation(FarmFertileGroundValidator __instance,
        LayoutEntityAddRequest addRequest, ref EntityValidationResult __result)
    {
        if (s_farmlandValidation == null || addRequest.Proto is not FarmProto || __result.IsSuccess)
            return;

        foreach (OccupiedTileRelative tile in addRequest.OccupiedTiles)
        {
            if (tile.TileSurface.IsNotPhantom)
                continue;
            __instance.m_farmableManager.GetFarmableThickness(addRequest.Origin.Xy + tile.RelCoord,
                ThicknessTilesF.One, ignoreAutoSurfaces: false, out bool surfaceInWay);
            if (surfaceInWay)
                return;
        }
        AllowFarmTerrainError(ref __result);
    }

    private static void AllowFarmHeightPreparation(IEntityWithOccupiedTilesAddRequest addRequest,
        ref EntityValidationResult __result)
    {
        if (addRequest.Proto is FarmProto && __result.IsError
            && (__result.ErrorMessageForPlayer.Equals((LocStrFormatted)Tr.AdditionError__TerrainTooLow)
                || __result.ErrorMessageForPlayer.Equals((LocStrFormatted)Tr.AdditionError__TerrainTooHigh)))
            AllowFarmTerrainError(ref __result);
    }

    private static void AllowFarmTerrainError(ref EntityValidationResult result)
    {
        if (s_farmlandValidation == null)
            return;
        s_farmlandValidation.NeedsPreparation = true;
        result = EntityValidationResult.Success;
    }

    private static void BeginFarmHoverValidation(LayoutEntityPreview __instance, out TerrainValidationScope? __state)
    {
        __state = null;
        if (__instance.LayoutEntityProto is not FarmProto farm || __instance.m_isForRemoval
            || __instance.m_disableValidation || __instance.m_simProcessedVersion == __instance.m_currentVersion)
            return;
        s_farmlandHovers.Remove(__instance);
        if (!FarmlandPlacementAvailable
            || (GetFarmingTowerForFarm(farm, __instance.Transform) is { } tower && IsUsingLegacyFarmland(tower)))
            return;
        var footprint = new Dictionary<Tile2i, int>();
        if (TryAddFarmFootprint(farm, __instance.Transform, footprint)
            && CanApplyFarmFootprint(footprint) && !FarmFootprintIsOccupied(footprint))
            s_farmlandValidation = __state = new TerrainValidationScope();
    }

    private static Exception? EndFarmHoverValidation(LayoutEntityPreview __instance,
        TerrainValidationScope? __state, Exception? __exception)
    {
        if (__state != null)
        {
            s_farmlandValidation = null;
            if (__exception == null && __state.NeedsPreparation
                && __instance.m_lastValidationResultOnSim is { IsSuccess: true }
                && !__instance.m_replacementStatusOnSim.HasValue
                && __instance.LayoutEntityProto is FarmProto farm)
                s_farmlandHovers.Add(__instance, new FarmHover(farm, __instance.Transform, __instance.m_simProcessedVersion));
        }
        return __exception;
    }

    private static void DrawFarmPlacementHover(LayoutEntityPreviewManager __instance)
    {
        if (s_farmlandTool?.IsActive == true)
        {
            ReleaseFarmlandHoverOverlay();
            return;
        }
        if (!s_farmlandEnabled || s_desigRenderer == null)
        {
            ClearFarmlandHover();
            return;
        }
        s_farmlandBrushDesired.Clear();
        foreach (LayoutEntityPreview preview in __instance.m_activePreviews)
        {
            if (preview.IsDestroyed)
                continue;
            if (preview.LayoutEntityProto is not FarmProto)
            {
                ClearFarmlandHover();
                return;
            }
            if (!s_farmlandHovers.TryGetValue(preview, out FarmHover hover)
                || !ReferenceEquals(hover.Proto, preview.LayoutEntityProto)
                || hover.Transform != preview.Transform || hover.Version != preview.m_currentVersion)
                continue;
            if (!TryAddFarmFootprint(hover.Proto, hover.Transform, s_farmlandBrushDesired))
            {
                ClearFarmlandHover();
                return;
            }
        }
        if (s_farmlandBrushDesired.Count == 0 || !CanApplyFarmFootprint(s_farmlandBrushDesired))
        {
            ClearFarmlandHover();
            return;
        }
        s_farmlandHoverOverlay ??= s_desigRenderer.CreateActivator();
        s_farmlandHoverOverlay.ActivateIfNotActive();
        s_farmlandHoverDrawn = true;
        UpdateFarmlandBrushPreview(showRemoval: false);
    }

    private static void ClearFarmlandHover()
    {
        if (s_farmlandHoverDrawn && s_farmlandTool?.IsActive != true)
            ClearFarmlandBrushPreview();
        ReleaseFarmlandHoverOverlay();
    }

    private static void ReleaseFarmlandHoverOverlay()
    {
        s_farmlandHoverDrawn = false;
        s_farmlandHoverOverlay?.DeactivateIfActive();
    }

    internal static void ApplyFarmlandPlacementPatches(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(FarmFertileGroundValidator), nameof(FarmFertileGroundValidator.CanAdd)),
            postfix: Hook(nameof(AllowFarmFertilityPreparation)));
        harmony.Patch(AccessTools.Method(typeof(StaticEntitiesTerrainInteractionManager), nameof(StaticEntitiesTerrainInteractionManager.CanAdd),
                new[] { typeof(IEntityWithOccupiedTilesAddRequest) }),
            postfix: Hook(nameof(AllowFarmHeightPreparation)));
        harmony.Patch(AccessTools.Method(typeof(LayoutEntityPreview), "SimUpdate"),
            prefix: Hook(nameof(BeginFarmHoverValidation)), finalizer: Hook(nameof(EndFarmHoverValidation)));
        harmony.Patch(AccessTools.Method(typeof(LayoutEntityPreviewManager), "renderUpdate"),
            postfix: Hook(nameof(DrawFarmPlacementHover)));

        HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(AutoDepthDesignation), method);
    }
}
