// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Runtime.CompilerServices;
using Mafi;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Trucks;

namespace AutoTerrainDesignations;

internal static class ExcavationRate
{
    // Shared assumptions from the level-face benchmark in docs/dev/done/ore-throughput.md.
    private const double SwingDegrees = 140;
    private const double VolumePerReachTile = 20;
    private const double TypicalFill = 0.985;
    private const double ReferenceUnitsPerExtraDump = 85;
    private const double SplitFactor = 0.75;
    private const int TransitionTicks = 10;

    private sealed class Cycle
    {
        internal readonly double Bucket, DigTicks, DumpTicks, TravelTicks, ReachVolume, Sweep;

        internal Cycle(ExcavatorProto p)
        {
            var cab = p.RotatingCabinDriverProto;
            var drive = p.DrivingData;
            Bucket = p.Capacity.Value;
            int span = p.MaxMiningDistance.Value - p.MinMiningDistance.Value + 1;
            if (Bucket <= 0 || p.MinMiningDistance.Value < 0 || span <= 0 ||
                p.MaxMiningDistance.Value > 46340 || p.MineAnimations.Length == 0 || p.DumpAnimations.Length == 0)
                throw new ArgumentException("Invalid excavator reach or timings.");
            // A strip of the working face accessible without changing position.
            ReachVolume = span * VolumePerReachTile;
            double swing = Transit(SwingDegrees, cab.MaxSpeedPerTick.Degrees.ToFloat(),
                cab.MaxAccelerationPerTick.Degrees.ToFloat(), cab.MaxBrakingPerTick.Degrees.ToFloat());
            TravelTicks = Transit(6, drive.MaxForwardsSpeed.Value.ToFloat(),
                drive.Acceleration.Value.ToFloat(), drive.Braking.Value.ToFloat())
                + Transit(90, drive.MaxSteeringAngle.Degrees.ToFloat(),
                    drive.MaxSteeringSpeed.Degrees.ToFloat(), drive.MaxSteeringSpeed.Degrees.ToFloat());
            // Sample level ground at each reachable distance. Arm preparation
            // and cabin rotation run concurrently. All durations are game ticks.
            for (int d = p.MinMiningDistance.Value; d <= p.MaxMiningDistance.Value; d++)
            {
                var mine = p.MineAnimations[p.GetMineTimingsIndex(new RelTile1f(d * d), RelTile1f.Zero)];
                var dump = p.DumpAnimations[p.GetDumpTimingsIndex(new RelTile1f(25), RelTile1f.Zero)];
                DumpTicks += (double)dump.DumpDuration.Ticks / span;
                DigTicks += (Math.Max(swing, mine.PrepareToMineDuration.Ticks) + mine.MineDuration.Ticks
                    + Math.Max(swing, dump.PrepareToDumpDuration.Ticks) + dump.DumpDuration.Ticks
                    + TransitionTicks) / span;
                for (int i = 0; i < p.MinedThicknessByDistance.Length; i++)
                    Sweep += p.MinedThicknessByDistance[i].Value.ToFloat() * (i == 0 ? 1 : 4 * (i + 1))
                        * mine.MineIterations / span;
            }
        }

        // Triangular velocity curve on short moves, otherwise cruise between ramps.
        private static double Transit(double distance, double speed, double acceleration, double braking)
        {
            if (speed <= 0 || acceleration <= 0 || braking <= 0)
                throw new ArgumentException("Invalid movement characteristics.");
            double ramp = 1 / acceleration + 1 / braking;
            double peak = Math.Min(speed, Math.Sqrt(2 * distance / ramp));
            return distance / peak + peak * ramp / 2;
        }

        internal double Estimate(OreMix mix, double? transfers)
        {
            // Moving to the next truck adds a handoff as well as a dump animation.
            double extraTicks = !transfers.HasValue
                ? DumpTicks * Bucket / ReferenceUnitsPerExtraDump
                : (DumpTicks + TransitionTicks) * transfers.Value;
            double ticks = 0, quantity = 0;
            foreach (var pair in mix.Volume)
            {
                double density = pair.Key.MinedQuantityPerTileCubed.Value.ToFloat();
                double units = density * pair.Value;
                double payload = Math.Min(Bucket * TypicalFill, Sweep * density);
                if (payload <= 0) return double.NaN;
                ticks += units / payload * (DigTicks + extraTicks) + pair.Value / ReachVolume * TravelTicks;
                quantity += units;
            }
            return 600 * quantity / ticks;
        }
    }

    private static readonly ConditionalWeakTable<ExcavatorProto, Cycle> s_cycles = new();

    // Each assigned compatible truck gets one vote. Averaging the extra time
    // preserves the cost of a small truck even when much larger ones are present.
    private static double? ExtraTransfers(ExcavatorProto proto, MineTower? tower)
    {
        double sum = 0;
        int count = 0;
        double bucket = proto.Capacity.Value;
        if (tower != null)
        {
            foreach (var vehicle in tower.AllVehicles)
            {
                if (vehicle is not Truck truck || truck.Capacity.Value <= 0 ||
                    !proto.IsTruckSupported(truck.Prototype)) continue;
                double ratio = bucket / truck.Capacity.Value;
                // Even an empty truck cannot take more than its capacity.
                sum += Math.Max(SplitFactor * ratio, Math.Ceiling(ratio) - 1);
                count++;
            }
        }
        // Keep the planning estimate available before any trucks are assigned.
        return count == 0 ? (double?)null : sum / count;
    }

    private static double GetRate(OreMix mix, ExcavatorProto proto, MineTower? tower)
    {
        int frame = UnityEngine.Time.frameCount;
        bool cached = mix.Rates.TryGetValue(proto, out var previous);
        if (cached && (previous.Frame == frame || double.IsNaN(previous.Value)))
            return previous.Value;
        try
        {
            var transfers = ExtraTransfers(proto, tower);
            double value = cached && previous.Transfers == transfers
                ? previous.Value
                : s_cycles.GetValue(proto, p => new Cycle(p)).Estimate(mix, transfers);
            mix.Rates[proto] = (frame, transfers, value);
            return value;
        }
        catch (Exception ex)
        {
            Log.Warning($"[ATD] Cannot estimate {proto.Id}: {ex.Message}");
            mix.Rates[proto] = (frame, null, double.NaN);
            return double.NaN;
        }
    }

    internal static (double Rate, int Missing) For(OreMix mix, MineTower? tower, Excavator? individual)
    {
        if (mix.Products.Count == 0) return (0, 0);
        double rate = 0;
        int missing = 0;
        void Include(Excavator excavator)
        {
            double value = GetRate(mix, excavator.Prototype, tower);
            if (value > 0 && !double.IsInfinity(value)) rate += value;
            else missing++;
        }
        if (individual != null) Include(individual);
        else if (tower != null)
            foreach (var e in tower.AllAssignedExcavators)
                if (!e.IsPaused) Include(e);
        return (missing > 0 && rate == 0 ? double.NaN : rate, missing);
    }
}
