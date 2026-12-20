// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository
// is intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
// Auto Terrain Designations - Truck idle policy
using System;
using System.Reflection;
using HarmonyLib;
using Mafi;
using Mafi.Collections;
using Mafi.Collections.ReadonlyCollections;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Core.Vehicles.Trucks.JobProviders;

namespace AutoTerrainDesignations;

internal static class TruckIdlePolicyPatches
{
    internal static void Apply(Harmony harmony)
    {
        try
        {
            MethodInfo? parkingMethod = typeof(ParkAndWaitJobFactory).GetMethod(
                nameof(ParkAndWaitJobFactory.TryEnqueueParkingJobIfNeeded),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (parkingMethod == null)
            {
                AutoDepthDesignation.s_log.Warning("ParkAndWaitJobFactory.TryEnqueueParkingJobIfNeeded not found; Stay put is unavailable.");
                return;
            }

            harmony.Patch(
                parkingMethod,
                prefix: new HarmonyMethod(
                    typeof(TruckIdlePolicyPatches),
                    nameof(TryEnqueueParkingJobIfNeeded_Prefix)));
            LogDebug("Patched mine-tower truck parking for Stay put and Help dumping.");

            var mineProvider = typeof(MineTowerTruckJobProvider);
            MethodInfo? getJob = AccessTools.Method(mineProvider, nameof(MineTowerTruckJobProvider.TryGetJobFor));
            // 0.8.9 reports when a truck must keep its cargo for an assigned tower.
            const string deliveryMethod = "tryGetExcavatorDeliveryJob";
            MethodInfo? deliveryWithWait = AccessTools.DeclaredMethod(mineProvider, deliveryMethod,
                new[] { typeof(Truck), typeof(bool).MakeByRefType() });
            MethodInfo? deliverCargo = deliveryWithWait
                ?? AccessTools.DeclaredMethod(mineProvider, deliveryMethod, new[] { typeof(Truck) });
            MethodInfo? findDump = AccessTools.Method(typeof(TerrainDumpingManager),
                nameof(TerrainDumpingManager.TryFindClosestReadyToDump), new[]
                {
                    typeof(Tile2i), typeof(RegisteredOutputBuffer), typeof(Option<LooseProductProto>),
                    typeof(Option<IIndexable<ProductQuantity>>), typeof(Truck), typeof(TerrainDesignation).MakeByRefType(),
                    typeof(Lyst<TerrainDesignation>),
                });
            if (getJob == null || deliverCargo == null || findDump == null)
            {
                AutoDepthDesignation.s_log.Warning("Mine-tower dumping hooks are unavailable. Help dumping trucks will stay put.");
                return;
            }
            harmony.Patch(deliverCargo,
                prefix: new HarmonyMethod(typeof(TruckIdlePolicyPatches),
                    deliveryWithWait != null ? nameof(IdleDumpingCargoWithWaitPrefix) : nameof(IdleDumpingCargoPrefix)),
                postfix: new HarmonyMethod(typeof(TruckIdlePolicyPatches),
                    deliveryWithWait != null ? nameof(IdleDumpingCargoWithWaitPostfix) : nameof(IdleDumpingCargoPostfix)));
            harmony.Patch(findDump, prefix: new HarmonyMethod(typeof(TruckIdlePolicyPatches), nameof(IdleDumpingContinuationPrefix)));
            harmony.Patch(getJob, postfix: new HarmonyMethod(typeof(TruckIdlePolicyPatches), nameof(TryGetMineTowerJobPostfix)));
        }
        catch (Exception ex)
        {
            AutoDepthDesignation.s_log.Error("Exception applying truck idle policy patch: " + ex);
        }
    }

    private static bool TryEnqueueParkingJobIfNeeded_Prefix(
        Vehicle vehicle,
        ILayoutEntity staticEntity)
    {
        if (vehicle is Truck
            && staticEntity is MineTower mineTower
            && AutoDepthDesignation.GetTowerTruckIdlePolicy(mineTower)
                is TruckIdleBehavior.StayPut or TruckIdleBehavior.HelpDumping)
        {
            return false;
        }

        return true;
    }

    private static void TryGetMineTowerJobPostfix(Truck truck, ref bool __result)
    {
        if (!__result && truck.IsEmpty && !truck.HasJobs && !truck.CannotWorkDueToLowFuel)
            __result = AutoDepthDesignation.TryAssignIdleTruckDumpingJob(truck);
    }

    private static bool IdleDumpingCargoPrefix(Truck truck, ref bool __result)
    {
        if (!AutoDepthDesignation.TryContinueIdleTruckDumping(truck))
            return true;
        __result = true;
        return false;
    }

    private static void IdleDumpingCargoPostfix(MineTowerTruckJobProvider __instance, Truck truck, ref bool __result)
    {
        if (!__result)
            __result = AutoDepthDesignation.TryRouteSurplusDumpingCargo(__instance, truck);
    }

    private static bool IdleDumpingCargoWithWaitPrefix(Truck truck, out bool waitsForAssignedTowers, ref bool __result)
    {
        // A successful ATD continuation skips the original method, including its out assignment.
        waitsForAssignedTowers = false;
        return IdleDumpingCargoPrefix(truck, ref __result);
    }

    private static void IdleDumpingCargoWithWaitPostfix(MineTowerTruckJobProvider __instance, Truck truck,
        bool waitsForAssignedTowers, ref bool __result)
    {
        if (!waitsForAssignedTowers)
            IdleDumpingCargoPostfix(__instance, truck, ref __result);
    }

    private static bool IdleDumpingContinuationPrefix(TerrainDumpingManager __instance, Tile2i position,
        RegisteredOutputBuffer outputBuffer, Option<LooseProductProto> product, Option<IIndexable<ProductQuantity>> members,
        Truck servicingVehicle, ref TerrainDesignation bestDesignation, Lyst<TerrainDesignation>? additionalNearbyDesignations,
        ref bool __result)
    {
        MineTower? tower = AutoDepthDesignation.GetIdleTruckDumpingContinuationTower(servicingVehicle, outputBuffer);
        if (tower == null)
            return true;

        __result = __instance.TryFindClosestReadyToDump(position, product, members, servicingVehicle,
            servicingVehicle.ZoneMask & tower.ZoneMask, out bestDesignation, new Lyst<MineTower> { tower },
            additionalNearbyDesignations: additionalNearbyDesignations);
        return false;
    }

    private static void LogDebug(string message)
    {
        AtdDiagnostics.Debug(AutoDepthDesignation.s_log, message);
    }
}
