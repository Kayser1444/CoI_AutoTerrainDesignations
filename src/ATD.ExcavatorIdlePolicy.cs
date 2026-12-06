// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mafi;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Entities.Static;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using OpCodes = System.Reflection.Emit.OpCodes;

namespace AutoTerrainDesignations;

internal static class ExcavatorIdlePolicyPatches
{
    internal static void Apply(Harmony harmony)
    {
        try
        {
            harmony.Patch(AccessTools.Method(typeof(ExcavatorJobProvider), nameof(ExcavatorJobProvider.TryGetJobFor)),
                transpiler: new HarmonyMethod(typeof(ExcavatorIdlePolicyPatches), nameof(UseIdleParkingPolicy)),
                postfix: new HarmonyMethod(typeof(ExcavatorIdlePolicyPatches), nameof(ParkIdleExcavatorInsideTowerArea)));
        }
        catch (Exception ex)
        {
            AutoDepthDesignation.s_log.Exception(ex, "Excavator idle parking hooks unavailable");
        }
    }

    private static IEnumerable<CodeInstruction> UseIdleParkingPolicy(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var park = AccessTools.Method(typeof(ParkAndWaitJobFactory), nameof(ParkAndWaitJobFactory.TryEnqueueParkingJobIfNeeded));
        var calls = code.Where(instruction => instruction.Calls(park)).ToArray();
        if (calls.Length != 1)
            throw new InvalidOperationException("Expected one native idle parking call in the excavator job provider.");

        // Change only idle jobs. Farmland clear-out can still explicitly move a vehicle.
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.Method(typeof(ExcavatorIdlePolicyPatches), nameof(TryParkIdleExcavator));
        return code;
    }

    private static bool TryParkIdleExcavator(ParkAndWaitJobFactory factory, Vehicle vehicle,
        ILayoutEntity destination, RelTile1f? parkingDistance) =>
        (destination is not MineTower tower || AutoDepthDesignation.GetTowerExcavatorIdlePolicy(tower) != ExcavatorIdleBehavior.StayPut)
        && factory.TryEnqueueParkingJobIfNeeded(vehicle, destination, parkingDistance);

    private static void ParkIdleExcavatorInsideTowerArea(ExcavatorJobProvider __instance, Excavator excavator, ref bool __result)
    {
        if (__result || excavator.HasJobs || excavator.CannotWorkDueToLowFuel
            || excavator.MineTower.ValueOrNull is not MineTower { IsDestroyed: false, IsConstructed: true } tower
            || !tower.Area.ContainsTile(excavator.GroundPositionTile2i)
            || AutoDepthDesignation.GetTowerExcavatorIdlePolicy(tower) != ExcavatorIdleBehavior.ParkAtTower)
            return;

        __result = __instance.m_parkAndWaitJobFactory.TryEnqueueParkingJobIfNeeded(excavator, tower);
    }
}

internal static class ExcavatorIdlePolicyUi
{
    internal static UiComponent Option(ExcavatorIdleBehavior policy, int index, bool isInDropdown)
    {
        return policy switch
        {
            ExcavatorIdleBehavior.ParkAtTower => new Label(AtdLocalization.FarmingTruckIdlePolicyParkAtTower.AsFormatted)
                .Tooltip(AtdLocalization.ExcavatorIdleParkTip.AsFormatted),
            ExcavatorIdleBehavior.SoftRelease => new Label(AtdLocalization.FarmingTruckIdlePolicySoftRelease.AsFormatted)
                .Tooltip(AtdLocalization.ExcavatorIdleSoftReleaseTip.AsFormatted),
            _ => new Label(AtdLocalization.FarmingTruckIdlePolicyStayPut.AsFormatted)
                .Tooltip(AtdLocalization.ExcavatorIdleStayPutTip.AsFormatted),
        };
    }
}
