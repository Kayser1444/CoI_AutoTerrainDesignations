// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Buildings.FuelStations;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Entities.Static;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Jobs;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Core.Vehicles.Trucks.JobProviders;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static TruckJobProviderContext? s_idleDumpingContext;
    private static ITruckJobsFilterManager? s_idleDumpingFilters;
    private static IOceanEntitiesManager? s_idleDumpingOcean;
    private static object? s_idleDumpingOutputIndex;
    private static MethodInfo? s_idleDumpingFindProductBuffers;
    private static FieldInfo? s_idleDumpingOutputBuffers;
    private static ProductProto[] s_idleDumpingMixedProducts = Array.Empty<ProductProto>();

    internal static void ConfigureIdleTruckDumping(DependencyResolver resolver, ITruckJobsFilterManager? filters)
    {
        ResetIdleTruckDumping();
        try
        {
            var context = resolver.Resolve<TruckJobProviderContext>();
            var ocean = resolver.Resolve<IOceanEntitiesManager>();
            var index = AccessTools.Field(typeof(VehicleBuffersRegistry), "m_registeredBuffersPerProduct");
            var findBuffers = index?.FieldType.GetMethod("TryGetValue");
            var outputs = index == null ? null : AccessTools.Field(index.FieldType.GetGenericArguments()[1], "OutputBuffers");
            var outputIndex = index?.GetValue(context.VehicleBuffersRegistry);
            if (filters == null || findBuffers == null || outputs?.FieldType != typeof(Lyst<RegisteredOutputBuffer>)
                || outputIndex == null)
            {
                s_log.Warning("[ATD Dumping] The vanilla source index is unavailable. Help dumping trucks will stay put.");
                return;
            }
            s_idleDumpingFilters = filters;
            s_idleDumpingOcean = ocean;
            s_idleDumpingOutputIndex = outputIndex;
            s_idleDumpingFindProductBuffers = findBuffers;
            s_idleDumpingOutputBuffers = outputs;
            s_idleDumpingMixedProducts = s_protosDb!.All<ProductProto>()
                .Where(product => product.MixedCategory.ValueOrNull is { MembersCarryStats: true } category
                    && category.MemberProducts.All(member => member.DumpableProduct.HasValue))
                .ToArray();
            s_idleDumpingContext = context;
        }
        catch (Exception ex)
        {
            s_log.Warning("[ATD Dumping] Help dumping is unavailable. " + ex.Message);
        }
    }

    private static void ResetIdleTruckDumping()
    {
        s_idleDumpingContext = null;
        s_idleDumpingFilters = null;
        s_idleDumpingOcean = null;
        s_idleDumpingOutputIndex = null;
        s_idleDumpingFindProductBuffers = null;
        s_idleDumpingOutputBuffers = null;
        s_idleDumpingMixedProducts = Array.Empty<ProductProto>();
    }

    private static Lyst<RegisteredOutputBuffer>? GetIdleDumpingSources(ProductProto product)
    {
        object?[] args = { product, null };
        return s_idleDumpingFindProductBuffers!.Invoke(s_idleDumpingOutputIndex, args) is true
            ? s_idleDumpingOutputBuffers!.GetValue(args[1]) as Lyst<RegisteredOutputBuffer>
            : null;
    }

    internal static bool TryAssignIdleTruckDumpingJob(Truck truck, StringBuilder? diagnostics = null)
    {
        if (s_idleDumpingContext is not { } context || !s_activeDumpingCompatibilityAvailable)
        {
            diagnostics?.AppendLine("Help dumping dependencies are unavailable.");
            return false;
        }
        if (truck.AssignedTo.ValueOrNull is not MineTower { IsEnabled: true, IsConstructed: true, IsDestroyed: false } tower
            || GetTowerTruckIdlePolicy(tower) != TruckIdleBehavior.HelpDumping)
        {
            diagnostics?.AppendLine("The truck has no enabled tower using Help dumping.");
            return false;
        }
        if (HasPendingExcavationJobs(tower))
        {
            diagnostics?.AppendLine("Waiting for tower excavation work:");
            if (diagnostics != null)
                foreach (var designation in tower.ManagedDesignations)
                    if ((IsMiningDesignation(designation) || IsLevelingDesignation(designation)) && designation.IsMiningNotFulfilled)
                        diagnostics.AppendLine($"  {designation.Prototype.Id} at {designation.OriginTileCoord}");
            return false;
        }

        try
        {
            if (diagnostics == null)
                context.VehicleLastOutputBufferManager.ClearOutputBufferFor(truck);
            var targets = GetIdleDumpingTargets(tower, truck);
            diagnostics?.AppendLine($"Eligible dumping targets: {targets.Length}/{tower.ManagedDumpingDesignations.Count}.");
            if (targets.Length == 0)
                return false;

            bool active = GetEffectiveTowerDumpingPriority(tower) < DumpingPriorityPassive;
            var unreachable = context.UnreachablesManager.GetUnreachableEntitiesFor(truck);
            var registry = (VehicleBuffersRegistry)context.VehicleBuffersRegistry;
            Quantity minLoad = active && registry.AllowPartialTrucks && registry.GetBalancingLatency() < 10.Seconds()
                ? truck.Capacity.ScaledBy(50.Percent()) : truck.Capacity;
            diagnostics?.AppendLine($"Effective priority: {GetEffectiveTowerDumpingPriority(tower)}. Minimum load: {minLoad}. Truck zone: {truck.ZoneMask}, tower zone: {tower.ZoneMask}.");
            RegisteredOutputBuffer? selectedSource = null;
            TerrainDesignation? selectedTarget = null;
            int bestScore = int.MaxValue;
            var members = new Lyst<ProductQuantity>();

            foreach (ProductProto product in tower.DumpableProducts.Concat(s_idleDumpingMixedProducts).Distinct())
            {
                if (!truck.CanLoad(product))
                    continue;
                var loose = product.DumpableProduct.ValueOrNull;
                if ((loose != null && (!loose.CanBeOnTerrain || !tower.DumpableProducts.Contains(loose)))
                    || GetIdleDumpingSources(product) is not { } sources)
                    continue;

                foreach (RegisteredOutputBuffer source in sources)
                {
                    source.RefreshPriorities();
                    string? blocker = source.IsConstructionBuffer ? "construction output"
                        : unreachable.Contains(source.Entity) ? "source unreachable"
                        : !truck.Prototype.IsAmphibious && s_idleDumpingOcean!.IsFullyOnOcean(source.Entity) ? "source offshore"
                        : !CanSourceSupplyIdleDumping(source, tower, truck) ? "route or zone excludes this source"
                        : !source.IsAvailableCached ? "output unavailable or protected"
                        : !active && source.RawPriorityCached >= DumpingPriorityMaximum ? "passive source"
                        : !source.IsTruckAllowed(truck, s_idleDumpingFilters!) ? "truck group excluded"
                        : !source.CanBeServedBy(truck, isBalancingJob: true) ? "requires assigned trucks"
                        : source.AvailableQuantityCached < source.OptimalQuantityOrMaxCached.Min(minLoad) ? "below minimum load"
                        : null;
                    if (blocker != null)
                    {
                        if (source.Buffer.Quantity.IsPositive)
                            diagnostics?.AppendLine($"  {product.Id} at {source.Entity.Id}: {blocker} (stock={source.Buffer.Quantity}, available={source.AvailableQuantityCached}, priority={source.RawPriorityCached}, zone={source.ZoneMask}).");
                        continue;
                    }

                    int score = 80 * source.RawPriorityCached + 10 * source.JobsCount
                        + source.Entity.Position2f.DistanceTo(truck.Position2f).ToIntFloored();
                    if (score > bestScore || (score == bestScore && selectedSource != null
                        && source.Entity.Id.CompareTo(selectedSource.Entity.Id) >= 0))
                        continue;
                    if (loose == null)
                    {
                        if (source.Buffer is not IMixedProductBuffer mix)
                            continue;
                        members.Clear();
                        mix.GetMixedBreakdown(members);
                        if (!CanTowerDumpIdleMix(tower, members))
                            continue;
                    }
                    if (!context.TerrainDesignationManager.TryFindBestReadyToFulfill(
                        targets, source.Entity.CenterTile.Tile2i, truck, out TerrainDesignation target))
                        continue;
                    bestScore = score;
                    selectedSource = source;
                    selectedTarget = target;
                }
            }

            if (selectedSource == null || selectedTarget == null)
            {
                diagnostics?.AppendLine("No eligible source and target pair.");
                return false;
            }
            if (diagnostics != null)
            {
                diagnostics.AppendLine($"Eligible trip: {selectedSource.Product.Id} from {selectedSource.Entity.Id} to {selectedTarget.OriginTileCoord}.");
                return true;
            }

            Quantity load = truck.Capacity.Min(selectedSource.AvailableQuantityCached);
            context.VehicleLastOutputBufferManager.ReportOutputBufferFor(truck, selectedSource);
            CargoPickUpJob pickup = context.PickUpJobFactory.EnqueueJob(truck,
                selectedSource.Product.WithQuantity(load), selectedSource, Option<Lyst<SecondaryOutputBufferSpec>>.None);
            Option<ProductProto> dumpProduct = selectedSource.Product.DumpableProduct.IsNone
                ? Option<ProductProto>.None : selectedSource.Product;
            DumpingJob dump = context.DumpJobFactory.EnqueueJob(truck, dumpProduct, selectedTarget,
                NearbyIdleDumpingTargets(targets, selectedTarget));
            context.ChainedNavJobFactory.EnqueueAsFirstJob(truck, pickup, dump);
            s_activeDumpingClaims[selectedTarget.OriginTileCoord] = new ActiveDumpingClaim(tower, selectedTarget, truck);
            LogDebug($"[ATD Dumping] Idle truck {truck.Id} helping tower {tower.Id}: {load} {selectedSource.Product.Id} from {selectedSource.Entity.Id} to {selectedTarget.OriginTileCoord}.");
            return true;
        }
        catch (Exception ex)
        {
            if (diagnostics == null)
            {
                if (truck.HasJobs)
                    truck.CancelAllJobsAndResetState();
                context.VehicleLastOutputBufferManager.ClearOutputBufferFor(truck);
            }
            diagnostics?.AppendLine(ex.ToString());
            s_log.Warning("[ATD Dumping] Could not assign a tower truck to local dumping. " + ex.Message);
            return false;
        }
    }

    internal static string DescribeIdleTruckDumping(int towerId)
    {
        if (s_entitiesManager == null || !s_entitiesManager.TryGetEntity(new EntityId(towerId), out MineTower tower))
            return $"Mine tower {towerId} was not found.";

        var report = new StringBuilder($"[ATD Dumping] Tower {towerId}, policy={GetTowerTruckIdlePolicy(tower)}");
        foreach (Vehicle vehicle in tower.AllVehicles)
        {
            if (vehicle is not Truck truck)
                continue;
            report.AppendLine().AppendLine($"Truck {truck.Id}: jobs={truck.HasJobs}, trueJob={truck.HasTrueJob}, fuelLimited={truck.CannotWorkDueToLowFuel}, cargo={truck.Cargo}.");
            report.AppendLine($"  Dumping pending={truck.DumpingOfAllCargoPending}, cannot deliver={truck.IsCannotDeliverNotificationActive}.");
            for (int i = 0; i < truck.Jobs.Count; i++)
                report.AppendLine($"  Native job: {truck.Jobs[i].GetType().Name}.");
            if (truck.IsEmpty && !truck.HasTrueJob && !truck.CannotWorkDueToLowFuel)
                TryAssignIdleTruckDumpingJob(truck, report);
        }
        return report.ToString().TrimEnd();
    }

#if DEBUG
    internal static string DescribeIdleDumpingRoute(int towerId, int sourceId, string productId)
    {
        if (s_entitiesManager == null || s_protosDb == null
            || !s_entitiesManager.TryGetEntity(new EntityId(towerId), out MineTower tower)
            || !s_protosDb.TryGetProto(new Mafi.Core.Prototypes.Proto.ID(productId), out ProductProto product))
            return "The tower or product was not found.";
        var source = GetIdleDumpingSources(product)?.AsEnumerable().FirstOrDefault(buffer => buffer.Entity.Id.Value == sourceId);
        if (source == null)
            return "The source buffer was not found.";
        var assignee = source.EntityAsAssignee.ValueOrNull;
        string sourceRoutes = assignee == null ? string.Empty : string.Join(", ", assignee.AssignedInputs.Select(entity => $"{entity.Id}:{entity.GetType().Name}"));
        string towerRoutes = string.Join(", ", tower.AssignedOutputs.Select(entity => $"{entity.Id}:{entity.GetType().Name}"));
        return $"[ATD Dumping] Source {sourceId} targets=[{sourceRoutes}], hasTargets={source.HasAssignedInputEntities}, ignoresRoutes={source.IgnoreAssignedEntities}, zone={source.ZoneMask}.\n"
            + $"Tower {towerId} sources=[{towerRoutes}], allowOtherSources={tower.AllowNonAssignedOutput}, mutual={assignee != null && tower.AssignedOutputs.Contains(assignee)}, zone={tower.ZoneMask}.";
    }

    internal static string SetIdleTruckDumpingTestPolicy(int towerId, TruckIdleBehavior policy)
    {
        if (s_entitiesManager == null || !s_entitiesManager.TryGetEntity(new EntityId(towerId), out MineTower tower))
            return $"Mine tower {towerId} was not found.";
        SetTowerTruckIdlePolicy(tower, policy);
        return $"Tower {towerId} idle-truck policy is {GetTowerTruckIdlePolicy(tower)}.";
    }
#endif

    private static bool CanSourceSupplyIdleDumping(RegisteredOutputBuffer source, MineTower tower, Truck truck)
    {
        bool assignedRoute = source.EntityAsAssignee.HasValue && tower.AssignedOutputs.Contains(source.EntityAsAssignee.Value);
        if (assignedRoute)
            return (truck.ZoneMask & (source.ZoneMask | tower.ZoneMask)) != 0;
        // MineTower stores assigned fuel stations in AssignedOutputs alongside material routes.
        bool hasMaterialSource = tower.AssignedOutputs.Any(output => output is not FuelStation);
        return (!source.HasAssignedInputEntities || source.IgnoreAssignedEntities)
            && (!hasMaterialSource || tower.AllowNonAssignedOutput)
            && (source.ZoneMask & tower.ZoneMask & truck.ZoneMask) != 0;
    }

    private static TerrainDesignation[] GetIdleDumpingTargets(MineTower tower, Truck truck) =>
        tower.ManagedDumpingDesignations.Where(target => IsAvailableDumpingOrigin(tower, target, truck)).ToArray();

    private static bool CanTowerDumpIdleMix(MineTower tower, Lyst<ProductQuantity> members) =>
        members.Count > 0 && members.All(member =>
            member.Product.DumpableProduct.ValueOrNull is { CanBeOnTerrain: true } material
            && tower.DumpableProducts.Contains(material));

    private static IEnumerable<TerrainDesignation> NearbyIdleDumpingTargets(
        IEnumerable<TerrainDesignation> targets, TerrainDesignation primary) =>
        targets.Where(target => target != primary
            && target.OriginTileCoord.DistanceToOrtho(primary.OriginTileCoord).Value <= 12);

    // The vanilla last-output record survives saving an in-flight pickup. Vanilla clears
    // it when a truck changes assignment, so the recorded source stays scoped to this trip.
    internal static MineTower? GetIdleTruckDumpingContinuationTower(Truck truck, RegisteredOutputBuffer output)
    {
        return s_idleDumpingContext is { } context && truck.AssignedTo.ValueOrNull is MineTower tower
            && GetTowerTruckIdlePolicy(tower) == TruckIdleBehavior.HelpDumping
            && context.VehicleLastOutputBufferManager.TryGetLastOutputBufferFor(truck, out var savedOutput)
            && savedOutput == output ? tower : null;
    }

    internal static bool TryContinueIdleTruckDumping(Truck truck)
    {
        if (s_idleDumpingContext is not { } context || !truck.DumpingOfAllCargoPending
            || !context.VehicleLastOutputBufferManager.TryGetLastOutputBufferFor(truck, out var source)
            || GetIdleTruckDumpingContinuationTower(truck, source) is not { } tower)
            return false;

        if (HasPendingExcavationJobs(tower))
        {
            context.VehicleLastOutputBufferManager.ClearOutputBufferFor(truck);
            return false;
        }

        var product = truck.Cargo.Product;
        var material = product.DumpableProduct.ValueOrNull;
        if (material == null)
        {
            var members = new Lyst<ProductQuantity>();
            truck.GetCargoProducts(members);
            if (!CanTowerDumpIdleMix(tower, members))
                return false;
        }
        else if (!material.CanBeOnTerrain || !tower.DumpableProducts.Contains(material))
            return false;

        var targets = GetIdleDumpingTargets(tower, truck);
        if (!context.TerrainDesignationManager.TryFindBestReadyToFulfill(
            targets, truck.GroundPositionTile2i, truck, out TerrainDesignation target))
            return false;

        Option<ProductProto> dumpProduct = product.DumpableProduct.IsNone ? Option<ProductProto>.None : product;
        context.DumpJobFactory.EnqueueJob(truck, dumpProduct, target, NearbyIdleDumpingTargets(targets, target));
        s_activeDumpingClaims[target.OriginTileCoord] = new ActiveDumpingClaim(tower, target, truck);
        return true;
    }

    internal static bool TryRouteSurplusDumpingCargo(MineTowerTruckJobProvider provider, Truck truck)
    {
        if (s_idleDumpingContext is not { } context || !truck.DumpingOfAllCargoPending || truck.IsEmpty
            || truck.AssignedTo.ValueOrNull is not MineTower { IsEnabled: true, IsConstructed: true, IsDestroyed: false } tower
            || GetTowerTruckIdlePolicy(tower) != TruckIdleBehavior.HelpDumping)
            return false;

        // The tower has already tried its normal delivery routes. The pickup's
        // export routes would constrain the global search to the original trip.
        var lastOutputs = context.VehicleLastOutputBufferManager;
        bool ignorePickupRoute = lastOutputs.TryGetLastOutputBufferFor(truck, out var source)
            && source.HasAssignedInputEntities;
        if (ignorePickupRoute)
            lastOutputs.ClearOutputBufferFor(truck);
        try
        {
            return provider.TryGetRidOfCargo(truck, isCargoUnexpected: false, out _);
        }
        finally
        {
            if (ignorePickupRoute)
                lastOutputs.ReportOutputBufferFor(truck, source);
        }
    }
}
