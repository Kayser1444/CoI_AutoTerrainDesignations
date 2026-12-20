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
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Access searches are per tower. A shared origin only needs one search,
    // while all covering towers can service its vanilla work.
    private static readonly Dictionary<EntityId, (FarmingPreparationSession Session, bool IsFilling)> s_farmlandAccessSessions = new();
    private static readonly Dictionary<Tile2i, (TerrainDesignationProto Prototype, DesignationData Data, EntityId Tower)> s_farmlandAccessRamps = new();

    private static bool IsFarmlandAccessSession(FarmingPreparationSession session) =>
        s_farmlandAccessSessions.Values.Any(entry => ReferenceEquals(session, entry.Session));

    private static bool IsLiveFarmlandAccessOwner(IAreaManagingTower tower, FarmingPreparationSession session, bool isFilling) =>
        !s_farmlandSaveSuspended && tower is MineTower { IsDestroyed: false, IsEnabled: true } mine
        && s_farmlandAccessSessions.TryGetValue(mine.Id, out var current)
        && ReferenceEquals(session, current.Session) && isFilling == current.IsFilling;

    private static void AddFarmlandAccessWork(
        Dictionary<MineTower, (bool IsFilling, List<FarmingOriginSession> Origins)> work,
        IEnumerable<MineTower> coverage, Tile2i origin, DesignationData data, int height, bool isFilling)
    {
        var tower = coverage.Where(tower => tower.IsEnabled)
            .OrderByDescending(tower => isFilling || HasUnpausedAssignedExcavator(tower))
            .ThenBy(tower => tower.CenterTile.Tile2i.DistanceToOrtho(origin).Value).ThenBy(tower => tower.Id).FirstOrDefault();
        if (tower == null)
            return;
        if (!work.TryGetValue(tower, out var entry))
        {
            entry = (isFilling, new List<FarmingOriginSession>());
            work.Add(tower, entry);
        }
        entry.Origins.Add(new FarmingOriginSession(origin, data, height)
        {
            Phase = isFilling ? FarmingOriginPhase.Filling : FarmingOriginPhase.Preparing,
        });
    }

    private static void UpdateFarmlandAccess(
        Dictionary<MineTower, (bool IsFilling, List<FarmingOriginSession> Origins)> work, StringBuilder status)
    {
        var active = work.ToDictionary(entry => entry.Key.Id, entry => entry.Value.IsFilling);
        foreach (var previous in s_farmlandAccessSessions.ToArray())
            if (!active.TryGetValue(previous.Key, out bool filling) || filling != previous.Value.IsFilling)
                StopFarmlandAccess(previous.Key, "FarmlandAccessPhaseChanged");

        foreach (var pair in work.OrderBy(pair => pair.Key.Id))
        {
            var tower = pair.Key;
            if (!s_farmlandAccessSessions.TryGetValue(tower.Id, out var entry))
            {
                entry = (new FarmingPreparationSession(), pair.Value.IsFilling);
                s_farmlandAccessSessions.Add(tower.Id, entry);
            }
            var session = entry.Session;
            session.Tower = tower;
            // An empty preparation list keeps the owned ramp alive while its
            // cut is the only work offered to this tower.
            if (pair.Value.Origins.Count == 0)
            {
                int count = GetOwnedFarmingAccessRamps(session, isFilling: false).Count;
                status.AppendLine($"Tower {tower.Id}: Accessway terrain work is pending at {count} designation(s).");
                continue;
            }
            session.Origins.Clear();
            foreach (var origin in pair.Value.Origins)
                session.Origins[origin.Origin] = origin;
            EnsureFarmingAccessForCurrentPhase(tower, session, entry.IsFilling);
            if (!string.IsNullOrEmpty(session.LastAccessRampDetail))
                status.AppendLine($"Tower {tower.Id}: {session.LastAccessRampDetail}");
        }
    }

    private static bool IsFarmlandDumpWork(FarmlandWork role) => role is FarmlandWork.Fill or FarmlandWork.RoughFill;

    private static void StopFarmlandAccess(string reason)
    {
        foreach (var tower in s_farmlandAccessSessions.Keys.ToArray())
            StopFarmlandAccess(tower, reason);
    }

    private static void StopFarmlandAccess(EntityId tower, string reason)
    {
        if (!s_farmlandAccessSessions.TryGetValue(tower, out var current))
            return;
        CancelAllFarmingAccessRequests(current.Session, reason);
        RemoveOwnedFarmingAccessRamps(current.Session, current.IsFilling);
        s_farmlandAccessSessions.Remove(tower);
    }

    private static void SuspendFarmlandAccessForSave()
    {
        foreach (var entry in s_farmlandAccessSessions.Values)
            CancelAllFarmingAccessRequests(entry.Session, FARMING_ACCESS_SAVE_BOUNDARY_REASON);
    }

    private static void InvalidateFarmlandAccessPlan()
    {
        ResetFarmlandVehicleClearOut();
        if (s_farmlandIntent.Count == 0)
        {
            s_farmlandClearedSupportOrigins.Clear();
            StopFarmlandAccess("OwnerWorkCompleted");
            ClearFarmlandRim();
            ClearFarmlandShoulders();
        }
        else
        {
            foreach (var entry in s_farmlandAccessSessions.Values)
            {
                CancelAllFarmingAccessRequests(entry.Session, "FarmlandIntentChanged");
                entry.Session.PreparationAccessSuppressedByUser = false;
                entry.Session.FillingAccessSuppressedByUser = false;
                ClearFarmingAccessCache(entry.Session);
            }
        }
    }

    private static bool FarmlandAccessRampMatches(TerrainDesignation live) =>
        s_farmlandAccessRamps.TryGetValue(live.OriginTileCoord, out var expected)
        && live.Prototype == expected.Prototype && live.Data.Equals(expected.Data);

    private static bool HasFarmlandRampToExcavate(MineTower tower)
    {
        if (!tower.IsEnabled || !s_farmlandAccessSessions.TryGetValue(tower.Id, out var entry) || entry.IsFilling)
            return false;

        foreach (var origin in GetOwnedFarmingAccessRamps(entry.Session, isFilling: false))
        {
            var live = s_desigManager!.GetDesignationAt(origin);
            if (!live.HasValue || !FarmlandAccessRampMatches(live.Value) || live.Value.IsMiningFulfilled)
                continue;
            foreach (var excavator in tower.AllAssignedExcavators)
                if (live.Value.IsReadyToBeMined(excavator.Prototype))
                    return true;
        }
        return false;
    }

    // Sharing a tower does not mean sharing a ramp. Only a contiguous plot
    // at the same grade needs a clear floor all the way from its entrance.
    private static HashSet<Tile2i>? FindFarmlandWithPreparationAccess()
    {
        if (s_farmlandAccessRamps.Count == 0)
            return null;

        var served = new HashSet<Tile2i>();
        var pending = new Queue<Tile2i>();
        foreach (var cell in s_farmlandIntent)
        {
            foreach (var dir in NeighborCoord.All4Neighbors)
            {
                var neighbor = cell.Key + new RelTile2i(dir.Dx * 4, dir.Dy * 4);
                if (!s_farmlandAccessRamps.TryGetValue(neighbor, out var ramp)
                    || !s_farmlandAccessSessions.TryGetValue(ramp.Tower, out var access) || access.IsFilling)
                    continue;
                var live = s_desigManager!.GetDesignationAt(neighbor);
                if (!live.HasValue || !FarmlandAccessRampMatches(live.Value))
                    continue;
                served.Add(cell.Key);
                pending.Enqueue(cell.Key);
                break;
            }
        }
        while (pending.Count > 0)
        {
            var origin = pending.Dequeue();
            foreach (var dir in NeighborCoord.All4Neighbors)
            {
                var neighbor = origin + new RelTile2i(dir.Dx * 4, dir.Dy * 4);
                if (s_farmlandIntent.TryGetValue(neighbor, out int height)
                    && height == s_farmlandIntent[origin] && served.Add(neighbor))
                    pending.Enqueue(neighbor);
            }
        }
        return served;
    }

    private static void TrackFarmlandAccessRamps(FarmingPreparationSession session, bool isFilling,
        IEnumerable<Tile2i> placedOrigins)
    {
        if (session.Tower is not MineTower tower)
            return;
        var owned = GetOwnedFarmingAccessRamps(session, isFilling);
        foreach (Tile2i origin in placedOrigins)
        {
            var live = s_desigManager!.GetDesignationAt(origin);
            if (live.HasValue)
            {
                s_farmlandAccessRamps[origin] = (live.Value.Prototype, live.Value.Data, tower.Id);
                owned.Add(origin);
            }
        }
    }

    private static void RemoveFarmlandAccessRampAt(Tile2i origin)
    {
        if (!s_farmlandAccessRamps.ContainsKey(origin))
            return;
        var live = s_desigManager!.GetDesignationAt(origin);
        if (live.HasValue && FarmlandAccessRampMatches(live.Value))
            s_desigManager.RemoveDesignation(origin);
        ForgetFarmlandAccessRamp(origin);
    }

    private static bool ForgetFarmlandAccessRamp(Tile2i origin)
    {
        if (!s_farmlandAccessRamps.TryGetValue(origin, out var ramp))
            return false;
        s_farmlandAccessRamps.Remove(origin);
        if (s_farmlandAccessSessions.TryGetValue(ramp.Tower, out var entry))
            GetOwnedFarmingAccessRamps(entry.Session, entry.IsFilling).Remove(origin);
        return true;
    }

    private static void SaveFarmlandAccessRamps(StringBuilder json)
    {
        if (s_farmlandAccessRamps.Count == 0 || s_desigManager == null)
            return;

        json.Append(",\"accessRamps\":[");
        bool first = true;
        foreach (var ramp in s_farmlandAccessRamps.OrderBy(ramp => ramp.Key.X).ThenBy(ramp => ramp.Key.Y))
        {
            var live = s_desigManager.GetDesignationAt(ramp.Key);
            if (!live.HasValue || !FarmlandAccessRampMatches(live.Value)
                || !s_farmlandAccessSessions.TryGetValue(ramp.Value.Tower, out var entry))
                continue;
            if (!first)
                json.Append(',');
            first = false;
            var data = ramp.Value.Data;
            string kind = ramp.Value.Prototype == s_levelingProto ? "level"
                : ramp.Value.Prototype == s_dumpingProto ? "dump" : "mine";
            json.Append(FormattableString.Invariant($"{{\"tower\":{ramp.Value.Tower.Value},\"filling\":{(entry.IsFilling ? "true" : "false")},\"x\":{ramp.Key.X},\"y\":{ramp.Key.Y},\"kind\":\"{kind}\",\"z\":{data.OriginTargetHeight.Value},\"zx\":{data.PlusXTargetHeight.Value},\"zxy\":{data.PlusXyTargetHeight.Value},\"zy\":{data.PlusYTargetHeight.Value}}}"));
        }
        json.Append(']');
    }

    private static void LoadFarmlandAccessRamps(Dict<string, object> root)
    {
        if (!s_farmlandEnabled || s_desigManager == null || !root.TryGetValue("accessRamps", out object raw) || raw is not object[] ramps)
            return;
        TryGetInt(root, "accessTower", out int legacyTowerId);
        TryGetBool(root, "accessFilling", out bool legacyFilling);

        foreach (object value in ramps)
        {
            if (value is not Dict<string, object> ramp || !TryGetInt(ramp, "x", out int x)
                || !TryGetInt(ramp, "y", out int y) || !TryGetString(ramp, "kind", out string kind)
                || !TryGetInt(ramp, "z", out int z) || !TryGetInt(ramp, "zx", out int zx)
                || !TryGetInt(ramp, "zxy", out int zxy) || !TryGetInt(ramp, "zy", out int zy))
                continue;

            var origin = new Tile2i(x, y);
            if (!IsFarmlandOriginValid(origin) || s_farmlandIntent.ContainsKey(origin))
                continue;
            var proto = kind switch { "level" => s_levelingProto, "dump" => s_dumpingProto, "mine" => s_miningProto, _ => null };
            var live = s_desigManager.GetDesignationAt(origin);
            if (proto == null || !live.HasValue || live.Value.Prototype != proto)
                continue;
            var data = live.Value.Data;
            if (z != data.OriginTargetHeight.Value || zx != data.PlusXTargetHeight.Value
                || zxy != data.PlusXyTargetHeight.Value || zy != data.PlusYTargetHeight.Value)
                continue;
            int towerId = TryGetInt(ramp, "tower", out int id) ? id : legacyTowerId;
            bool isFilling = TryGetBool(ramp, "filling", out bool filling) ? filling : legacyFilling;
            if (towerId <= 0 || s_farmlandAccessRamps.ContainsKey(origin))
                continue;
            var tower = new EntityId(towerId);
            if (!s_farmlandAccessSessions.TryGetValue(tower, out var entry))
            {
                entry = (new FarmingPreparationSession(), isFilling);
                s_farmlandAccessSessions.Add(tower, entry);
            }
            if (entry.IsFilling != isFilling)
                continue;
            s_farmlandAccessRamps.Add(origin, (proto, data, tower));
            GetOwnedFarmingAccessRamps(entry.Session, isFilling).Add(origin);
        }
        if (s_farmlandAccessRamps.Count > 0)
            Log.Info($"[ATD Farmland Intent] Adopted {s_farmlandAccessRamps.Count} matching access ramp designations.");
    }
}
