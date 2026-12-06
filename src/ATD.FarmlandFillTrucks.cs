// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Vehicles.Trucks;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Truck assignments are vanilla state. Keep the return-to-tower records in ATD's cache.
    private static readonly Dictionary<MineTower, FarmingPreparationSession> s_farmlandTruckReleases = new();

    internal static void TickFarmlandFillTrucks()
    {
        if (s_farmlandSaveSuspended)
            return;

        var fillingTowers = new HashSet<MineTower>(s_farmlandOriginalDumpRules.Keys.Where(tower =>
            s_activeDumpingCompatibilityAvailable && !tower.IsDestroyed && tower.IsEnabled
            && GetTowerTruckIdlePolicy(tower) != TruckIdleBehavior.HelpDumping
            && !tower.ManagedDesignations.Any(designation =>
                FarmlandAccessRampMatches(designation) && designation.IsReadyToMineNonAmphibious())));

        foreach (var release in s_farmlandTruckReleases.ToArray())
        {
            if (fillingTowers.Contains(release.Key))
                continue;

            if (!release.Key.IsDestroyed)
                RestoreTowerTrucksReleasedForFilling(release.Key, release.Value, reassign: true, onlyIdle: true);
            if (release.Key.IsDestroyed || release.Value.ReleasedFillingTrucks.Count == 0)
                s_farmlandTruckReleases.Remove(release.Key);
        }

        foreach (MineTower tower in fillingTowers.OrderBy(tower => tower.Id))
        {
            if (!tower.AllVehicles.Any(vehicle =>
                vehicle is Truck { IsDestroyed: false, HasTrueJob: false, IsNotEmpty: false } truck
                && tower.ManagedDumpingDesignations.Any(designation => designation.IsReadyToDump(truck.Prototype))))
                continue;

            if (!s_farmlandTruckReleases.TryGetValue(tower, out var session))
            {
                session = new FarmingPreparationSession();
                s_farmlandTruckReleases.Add(tower, session);
            }
            ReleaseEmptyTowerTrucksForFilling(tower, session, onlyIdle: true);
        }
    }

    private static void SaveFarmlandTruckReleases(StringBuilder json)
    {
        json.Append(",\"releasedTrucks\":[");
        bool first = true;
        foreach (var release in s_farmlandTruckReleases.OrderBy(release => release.Key.Id))
        {
            if (release.Key.IsDestroyed)
                continue;
            foreach (Truck truck in release.Value.ReleasedFillingTrucks.OrderBy(truck => truck.Id))
            {
                if (truck.IsDestroyed || truck.AssignedTo.HasValue)
                    continue;
                if (!first)
                    json.Append(',');
                first = false;
                json.Append(FormattableString.Invariant($"{{\"tower\":{release.Key.Id.Value},\"truck\":{truck.Id.Value}}}"));
            }
        }
        json.Append(']');
    }

    private static void LoadFarmlandTruckReleases(Dict<string, object> root)
    {
        if (!s_farmlandEnabled || s_entitiesManager == null
            || !root.TryGetValue("releasedTrucks", out object raw) || raw is not object[] records)
            return;

        var seenTrucks = new HashSet<EntityId>();
        foreach (object value in records)
        {
            if (value is not Dict<string, object> record || !TryGetInt(record, "tower", out int towerId)
                || !TryGetInt(record, "truck", out int truckId) || towerId <= 0 || truckId <= 0
                || !s_entitiesManager.TryGetEntity(new EntityId(towerId), out MineTower tower)
                || !s_entitiesManager.TryGetEntity(new EntityId(truckId), out Truck truck)
                || truck.AssignedTo.HasValue || !seenTrucks.Add(truck.Id))
                continue;

            if (!s_farmlandTruckReleases.TryGetValue(tower, out var session))
            {
                session = new FarmingPreparationSession();
                s_farmlandTruckReleases.Add(tower, session);
            }
            session.ReleasedFillingTrucks.Add(truck);
            session.FillingTruckAssignmentsReleased = true;
        }
    }
}
