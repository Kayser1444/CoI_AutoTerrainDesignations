// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Core.Buildings.Mine;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static readonly Dictionary<MineTower, FarmingPreparationSession> s_farmlandVehicleClearOut = new();
    private static bool s_farmlandResumingFill;

    private static void ResetFarmlandVehicleClearOut()
    {
        s_farmlandVehicleClearOut.Clear();
        s_farmlandResumingFill = false;
    }

    private static void RetainFarmlandVehicleClearOut(HashSet<MineTower> clearingTowers)
    {
        foreach (MineTower tower in s_farmlandVehicleClearOut.Keys.ToArray())
            if (!clearingTowers.Contains(tower))
                s_farmlandVehicleClearOut.Remove(tower);
        s_farmlandResumingFill = false;
    }

    private static bool EnsureFarmlandVehiclesCleared(MineTower tower, List<FarmlandPlan> plans)
    {
        if (!s_farmlandVehicleClearOut.TryGetValue(tower, out var current))
        {
            var session = new FarmingPreparationSession { Tower = tower };
            s_farmlandVehicleClearOut.Add(tower, session);
            if (s_farmlandResumingFill && plans.Any(plan => s_farmlandWork.TryGetValue(plan.Intent.Origin, out var work)
                && work == FarmlandWork.Fill))
                return true;

            var area = new HashSet<Tile2i>();
            foreach (var plan in plans)
                if (plan.Work == FarmlandWork.Fill || plan.Ready)
                    AddFarmingClearOutOrigin(area, plan.Intent.Origin);

            int parked = OrderVehiclesOutOfFillingAreaForTransition(tower, session, area);
            if (parked == 0)
                return true;

            session.FillingVehicleClearOutPending = true;
            session.FillingVehicleClearOutStartTick = s_farmingAutomationTickIndex;
            LogDebug($"[ATD Farmland Intent] Waiting for {parked} vehicle(s) to clear the fill area for tower {tower.Id}.");
            return false;
        }

        if (!current.FillingVehicleClearOutPending)
            return true;

        // Give the native parking job time to find its route before treating a stationary vehicle as stuck.
        bool checkMovement = s_farmingAutomationTickIndex - current.FillingVehicleClearOutStartTick >= 3;
        int remaining = PruneAndCountVehiclesInPendingFillingArea(current, out int stuck, checkMovement);
        if (remaining > stuck)
            return false;

        ClearFarmingFillingVehicleClearOut(current);
        LogDebug($"[ATD Farmland Intent] Vehicle clear-out complete for tower {tower.Id}; stuck={stuck}.");
        return true;
    }
}
