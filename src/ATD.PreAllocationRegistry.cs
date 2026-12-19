// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using CoI.AutoHelpers.Persistence;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Input;
using Mafi.Core.Prototypes;
using Mafi.Core.Vehicles.Commands;
using Mafi.Serialization;

namespace AutoTerrainDesignations
{
    internal static class PendingVehicleAllocations
    {
        private static readonly object s_lock = new object();

        public class BuildQueueItem
        {
            public readonly DynamicEntityProto.ID ProtoId;
            public EntityId TowerId; // Can be Invalid if the tower was destroyed

            public BuildQueueItem(DynamicEntityProto.ID protoId, EntityId towerId)
            {
                ProtoId = protoId;
                TowerId = towerId;
            }
        }

        // Runtime references only. The scheduler always owns an ordinary vanilla command.
        private sealed class Ticket
        {
            public readonly AddVehicleToBuildQueueCmd Command;
            public readonly EntityId TowerId;
            public int Remaining;

            public Ticket(AddVehicleToBuildQueueCmd command, EntityId towerId, int remaining)
            {
                Command = command;
                TowerId = towerId;
                Remaining = remaining;
            }
        }

        private static readonly Dictionary<EntityId, List<BuildQueueItem>> s_depotBuildQueues =
            new Dictionary<EntityId, List<BuildQueueItem>>();
        private static readonly List<Ticket> s_pendingTickets = new List<Ticket>();

        public static void ClearAll()
        {
            lock (s_lock)
            {
                s_depotBuildQueues.Clear();
                s_pendingTickets.Clear();
            }
        }

        public static void Schedule(IInputScheduler scheduler, AddVehicleToBuildQueueCmd command, EntityId towerId)
        {
            var ticket = new Ticket(command, towerId, Math.Min(command.Count, AddVehicleToBuildQueueCmd.MAX_COUNT));
            lock (s_lock) s_pendingTickets.Add(ticket);
            try
            {
                scheduler.ScheduleInputCmd(command);
            }
            catch
            {
                lock (s_lock) s_pendingTickets.Remove(ticket);
                throw;
            }
        }

        // The vanilla processor calls the depot synchronously for each unit in the batch.
        [ThreadStatic] private static AddVehicleToBuildQueueCmd? s_buildCommand;

        public static void BeginBuildCommand(AddVehicleToBuildQueueCmd __0, out AddVehicleToBuildQueueCmd? __state)
        {
            __state = s_buildCommand;
            s_buildCommand = __0;
        }

        // Harmony finalizer runs even on rejection, partial success or an exception.
        public static void EndBuildCommand(AddVehicleToBuildQueueCmd __0, AddVehicleToBuildQueueCmd? __state)
        {
            s_buildCommand = __state;
            lock (s_lock)
            {
                int index = FindTicket(__0);
                if (index >= 0) s_pendingTickets.RemoveAt(index);
            }
        }

        private static int FindTicket(AddVehicleToBuildQueueCmd command)
        {
            for (int i = 0; i < s_pendingTickets.Count; i++)
                if (ReferenceEquals(s_pendingTickets[i].Command, command)) return i;
            return -1;
        }

        public static int CancelPendingTickets(EntityId towerId, DynamicEntityProto.ID protoId, int maxToCancel)
        {
            int cancelled = 0;
            lock (s_lock)
            {
                for (int i = 0; i < s_pendingTickets.Count && cancelled < maxToCancel; i++)
                {
                    var ticket = s_pendingTickets[i];
                    if (ticket.TowerId != towerId || ticket.Command.ProtoId != protoId) continue;
                    int count = Math.Min(ticket.Remaining, maxToCancel - cancelled);
                    ticket.Remaining -= count;
                    cancelled += count;
                    if (ticket.Remaining == 0) s_pendingTickets.RemoveAt(i--);
                }
            }
            return cancelled;
        }

        public static void OnVehicleAddedToQueue(EntityId depotId, DynamicEntityProto.ID protoId)
        {
            lock (s_lock)
            {
                // A manual order, repeat production or another mod's order still occupies a slot.
                var command = s_buildCommand;
                EntityId towerId = EntityId.Invalid;
                if (command != null && command.VehicleDepotId == depotId && command.ProtoId == protoId)
                {
                    int index = FindTicket(command);
                    if (index >= 0)
                    {
                        var ticket = s_pendingTickets[index];
                        towerId = ticket.TowerId;
                        if (--ticket.Remaining == 0) s_pendingTickets.RemoveAt(index);
                    }
                }

                if (!s_depotBuildQueues.TryGetValue(depotId, out var queueList))
                {
                    queueList = new List<BuildQueueItem>();
                    s_depotBuildQueues[depotId] = queueList;
                }
                queueList.Add(new BuildQueueItem(protoId, towerId));
            }
        }

        public static void OnVehicleRemovedFromQueue(EntityId depotId, int buildIndex)
        {
            lock (s_lock)
            {
                if (s_depotBuildQueues.TryGetValue(depotId, out var queueList) && buildIndex >= 0 && buildIndex < queueList.Count)
                {
                    queueList.RemoveAt(buildIndex);
                }
            }
        }

        public static bool TryGetTowerForBuildIndex(IEntitiesManager entitiesManager, EntityId depotId, int buildIndex, out string towerDescription)
        {
            towerDescription = "";
            lock (s_lock)
            {
                if (s_depotBuildQueues.TryGetValue(depotId, out var queueList) && buildIndex >= 0 && buildIndex < queueList.Count)
                {
                    var towerId = queueList[buildIndex].TowerId;
                    if (towerId.IsValid)
                    {
                        if (entitiesManager.TryGetEntity<IEntityAssignedWithVehicles>(towerId, out var tower) && !tower.IsDestroyed)
                        {
                            towerDescription = GetEntityDescription(tower);
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        public static bool TryDequeueCompleted(EntityId depotId, DynamicEntityProto.ID protoId, out EntityId towerId)
        {
            towerId = EntityId.Invalid;
            lock (s_lock)
            {
                if (s_depotBuildQueues.TryGetValue(depotId, out var queueList))
                {
                    if (queueList.Count > 0)
                    {
                        if (queueList[0].ProtoId == protoId)
                        {
                            towerId = queueList[0].TowerId;
                            queueList.RemoveAt(0);
                            return towerId.IsValid;
                        }
                        else
                        {
                            int matchIndex = -1;
                            for (int i = 1; i < queueList.Count; i++)
                            {
                                if (queueList[i].ProtoId == protoId)
                                {
                                    matchIndex = i;
                                    break;
                                }
                            }

                            if (matchIndex >= 0)
                            {
                                AutoDepthDesignation.s_log.Warning($"TryDequeueCompleted: Proto mismatch at head for depot {depotId.Value}. Expected: {protoId.Value}, Found: {queueList[0].ProtoId.Value}. Recovering by popping {matchIndex + 1} item(s) up to matching index {matchIndex}.");
                                towerId = queueList[matchIndex].TowerId;
                                queueList.RemoveRange(0, matchIndex + 1);
                                return towerId.IsValid;
                            }
                            else
                            {
                                AutoDepthDesignation.s_log.Warning($"TryDequeueCompleted: Proto mismatch at queue head for depot {depotId.Value}. Expected: {protoId.Value}, Found: {queueList[0].ProtoId.Value}. No match found in registry queue.");
                            }
                        }
                    }
                }
            }
            return false;
        }

        public static int GetQueuedCountForTower(EntityId towerId, DynamicEntityProto.ID protoId)
        {
            int count = 0;
            lock (s_lock)
            {
                // Count tickets
                foreach (var ticket in s_pendingTickets)
                {
                    if (ticket.TowerId == towerId && ticket.Command.ProtoId == protoId) count += ticket.Remaining;
                }

                // Count items in build queues
                foreach (var queueList in s_depotBuildQueues.Values)
                {
                    foreach (var item in queueList)
                    {
                        if (item.TowerId == towerId && item.ProtoId == protoId) count++;
                    }
                }
            }
            return count;
        }

        public static List<DynamicEntityProto.ID> GetQueuedProtoIdsForTower(EntityId towerId)
        {
            var result = new List<DynamicEntityProto.ID>();
            lock (s_lock)
            {
                foreach (var ticket in s_pendingTickets)
                    if (ticket.TowerId == towerId)
                        for (int i = 0; i < ticket.Remaining; i++) result.Add(ticket.Command.ProtoId);
                foreach (var queueList in s_depotBuildQueues.Values)
                    foreach (var item in queueList)
                        if (item.TowerId == towerId) result.Add(item.ProtoId);
            }
            return result;
        }

        // Keep unassigned positions so the inspector can detect shifts even when the counts stay equal.
        public static void CopyBuildQueueTowerIds(EntityId depotId, int maxSlots, Lyst<EntityId> destination)
        {
            destination.Clear();
            lock (s_lock)
            {
                if (!s_depotBuildQueues.TryGetValue(depotId, out var queue)) return;
                for (int i = 0; i < queue.Count && i < maxSlots; i++)
                    destination.Add(queue[i].TowerId);
            }
        }

        public static void OnTowerDestroyed(EntityId towerId)
        {
            lock (s_lock)
            {
                s_pendingTickets.RemoveAll(ticket => ticket.TowerId == towerId);

                // Clear towerId (set to Invalid) from all matching items in build queues
                foreach (var queueList in s_depotBuildQueues.Values)
                {
                    foreach (var item in queueList)
                    {
                        if (item.TowerId == towerId)
                        {
                            item.TowerId = EntityId.Invalid;
                        }
                    }
                }
            }
        }

        public static void OnDepotDestroyed(EntityId depotId)
        {
            lock (s_lock)
            {
                s_depotBuildQueues.Remove(depotId);

                s_pendingTickets.RemoveAll(ticket => ticket.Command.VehicleDepotId == depotId);
            }
        }

        public class EnqueuedItemInfo
        {
            public readonly EntityId DepotId;
            public readonly BuildQueueItem Item;

            public EnqueuedItemInfo(EntityId depotId, BuildQueueItem item)
            {
                DepotId = depotId;
                Item = item;
            }
        }

        public static Lyst<EnqueuedItemInfo> GetEnqueuedItemsForTowerAndProto(EntityId towerId, DynamicEntityProto.ID protoId)
        {
            var result = new Lyst<EnqueuedItemInfo>();
            lock (s_lock)
            {
                foreach (var kv in s_depotBuildQueues)
                {
                    foreach (var item in kv.Value)
                    {
                        if (item.TowerId == towerId && item.ProtoId == protoId)
                        {
                            result.Add(new EnqueuedItemInfo(kv.Key, item));
                        }
                    }
                }
            }
            return result;
        }

        public static bool TryGetBuildIndexForItem(EntityId depotId, BuildQueueItem item, out int buildIndex)
        {
            buildIndex = -1;
            lock (s_lock)
            {
                if (s_depotBuildQueues.TryGetValue(depotId, out var queueList))
                {
                    buildIndex = queueList.IndexOf(item);
                    return buildIndex >= 0;
                }
            }
            return false;
        }

        public static string GetEntityDescription(IEntity entity)
        {
            if (entity is IObjectWithCustomTitle customTitleObj && customTitleObj.CustomTitle.HasValue)
            {
                return customTitleObj.CustomTitle.Value;
            }

            return entity.Prototype.Strings.Name.ToString();
        }

        // SaveManager runs BeforeSave during sync, before CollectCommands. Vanilla serializes
        // these lists in order and restores them before mod initialization. Never search by value.
        private static readonly string[] s_commandLists = { "m_mainCommands", "m_simCommands", "m_commandsToProcess" };

        private static Lyst<IInputCommand>? CommandList(IInputScheduler scheduler, int list)
        {
            if ((uint)list >= (uint)s_commandLists.Length || !(scheduler is InputScheduler)) return null;
            return typeof(InputScheduler).GetField(s_commandLists[list], BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(scheduler) as Lyst<IInputCommand>;
        }

        private static void SavePendingTickets(StringBuilder sb, IInputScheduler scheduler)
        {
            if (s_pendingTickets.Count == 0) return;
            bool first = true;
            for (int list = 0; list < s_commandLists.Length; list++)
            {
                var commands = CommandList(scheduler, list);
                if (commands == null) continue;
                for (int slot = 0; slot < commands.Count; slot++)
                {
                    if (!(commands[slot] is AddVehicleToBuildQueueCmd cmd) || cmd.ResultSet || cmd.IsProcessed) continue;
                    int index = FindTicket(cmd);
                    if (index < 0) continue;
                    var ticket = s_pendingTickets[index];
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"list\":").Append(list).Append(",\"slot\":").Append(slot)
                      .Append(",\"depotId\":").Append(cmd.VehicleDepotId.Value)
                      .Append(",\"protoId\":\"").Append(JsonWriter.JsonEscapeString(cmd.ProtoId.Value))
                      .Append("\",\"count\":").Append(cmd.Count)
                      .Append(",\"towerId\":").Append(ticket.TowerId.Value)
                      .Append(",\"remaining\":").Append(ticket.Remaining).Append('}');
                }
            }
        }

        private static void RestoreTicket(IInputScheduler scheduler, Dict<string, object> entry)
        {
            if (!TryGetInt(entry, "list", out int list) || !TryGetInt(entry, "slot", out int slot) ||
                !TryGetInt(entry, "depotId", out int depotId) || !TryGetInt(entry, "towerId", out int towerId) ||
                !TryGetInt(entry, "count", out int count) || !TryGetInt(entry, "remaining", out int remaining) ||
                !entry.TryGetValue("protoId", out object rawProto) || !(rawProto is string protoId) ||
                towerId <= 0 || remaining <= 0 || remaining > Math.Min(count, AddVehicleToBuildQueueCmd.MAX_COUNT))
                return;

            var commands = CommandList(scheduler, list);
            if (commands == null || (uint)slot >= (uint)commands.Count ||
                !(commands[slot] is AddVehicleToBuildQueueCmd cmd) || cmd.IsProcessed || cmd.ResultSet ||
                cmd.VehicleDepotId.Value != depotId || cmd.ProtoId.Value != protoId || cmd.Count != count ||
                FindTicket(cmd) >= 0)
                return;

            s_pendingTickets.Add(new Ticket(cmd, new EntityId(towerId), remaining));
        }

        public static void LoadFromJsonStore(IModStateJsonStore store, IInputScheduler scheduler)
        {
            ClearAll();
            string json = store.LoadJson();
            if (string.IsNullOrWhiteSpace(json)) return;

            try
            {
                lock (s_lock)
                {
                    object parsed = new JsonParser().Parse(new StringReader(json));
                    if (parsed is Dict<string, object> root)
                    {
                        if (TryGetInt(root, "schemaVersion", out int schemaVersion) && (schemaVersion == 1 || schemaVersion == 2))
                        {
                            if (root.TryGetValue("queues", out object rawQueues) && rawQueues is object[] queues)
                            {
                                foreach (object rawQueue in queues)
                                {
                                    if (rawQueue is Dict<string, object> qEntry &&
                                        TryGetInt(qEntry, "depotId", out int depotIdVal) &&
                                        qEntry.TryGetValue("items", out object rawItems) &&
                                        rawItems is object[] items)
                                    {
                                        var list = new List<BuildQueueItem>();
                                        foreach (object rawItem in items)
                                        {
                                            if (rawItem is Dict<string, object> itemEntry &&
                                                itemEntry.TryGetValue("protoId", out object rawProto) && rawProto is string protoStr &&
                                                TryGetInt(itemEntry, "towerId", out int towerIdVal))
                                            {
                                                list.Add(new BuildQueueItem(new DynamicEntityProto.ID(protoStr), new EntityId(towerIdVal)));
                                            }
                                        }
                                        s_depotBuildQueues[new EntityId(depotIdVal)] = list;
                                    }
                                }
                            }

                            // V1 queue positions are usable, but its loose tickets cannot identify a command.
                            if (schemaVersion == 2 && root.TryGetValue("tickets", out object rawTickets) && rawTickets is object[] tickets)
                            {
                                foreach (object rawTicket in tickets)
                                    if (rawTicket is Dict<string, object> entry) RestoreTicket(scheduler, entry);
                            }
                        }
                    }
                }
                AtdDiagnostics.Info(AutoDepthDesignation.s_log, $"Pending allocations: loaded from {store.StorageKind}.");
            }
            catch (Exception ex)
            {
                AutoDepthDesignation.s_log.Warning($"Pending allocations: failed to load from {store.StorageKind}: {ex.Message}");
            }
        }

        public static void SaveToJsonStore(IModStateJsonStore store, IInputScheduler scheduler)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\"schemaVersion\":2,\"queues\":[");

                lock (s_lock)
                {
                    bool firstQueue = true;
                    foreach (var kvp in s_depotBuildQueues)
                    {
                        if (kvp.Value.Count == 0) continue;
                        if (!firstQueue) sb.Append(',');
                        firstQueue = false;

                        sb.Append("{\"depotId\":").Append(kvp.Key.Value).Append(",\"items\":[");
                        bool firstItem = true;
                        foreach (var item in kvp.Value)
                        {
                            if (!firstItem) sb.Append(',');
                            firstItem = false;
                            sb.Append("{\"protoId\":\"").Append(JsonWriter.JsonEscapeString(item.ProtoId.Value)).Append("\",\"towerId\":").Append(item.TowerId.Value).Append("}");
                        }
                        sb.Append("]}");
                    }
                    sb.Append("],\"tickets\":[");

                    SavePendingTickets(sb, scheduler);
                    sb.Append("]}");
                }

                ModStateJsonSaveResult result = store.SaveJson(sb.ToString());
                if (!result.Succeeded)
                {
                    AutoDepthDesignation.s_log.Warning($"Pending allocations: failed to stage in {result.StorageKind}: {result.ErrorMessage}");
                    return;
                }
                AtdDiagnostics.Info(AutoDepthDesignation.s_log, $"Pending allocations: staged in {store.StorageKind}.");
            }
            catch (Exception ex)
            {
                AutoDepthDesignation.s_log.Warning($"Pending allocations: failed to save to {store.StorageKind}: {ex.Message}");
            }
        }

        private static bool TryGetInt(Dict<string, object> dict, string key, out int value)
        {
            value = 0;
            if (dict.TryGetValue(key, out object rawValue))
            {
                if (rawValue is int intValue)
                {
                    value = intValue;
                    return true;
                }
                if (rawValue is long longValue && longValue >= int.MinValue && longValue <= int.MaxValue)
                {
                    value = (int)longValue;
                    return true;
                }
                if (rawValue is double doubleValue && doubleValue >= int.MinValue && doubleValue <= int.MaxValue &&
                    doubleValue == Math.Truncate(doubleValue))
                {
                    value = (int)doubleValue;
                    return true;
                }
            }
            return false;
        }

        public static void ReconcileQueues(IEntitiesManager entitiesManager)
        {
            lock (s_lock)
            {
                // A depot with only vanilla/other-mod queue entries may not exist in our
                // saved registry. Seed every live depot first so a later ATD order remains
                // aligned behind those existing entries instead of becoming index zero.
                foreach (VehicleDepotBase depot in entitiesManager.GetAllEntitiesOfType<VehicleDepotBase>())
                {
                    if (depot.IsDestroyed || s_depotBuildQueues.ContainsKey(depot.Id))
                        continue;
                    var seededQueue = new List<BuildQueueItem>();
                    for (int i = 0; i < depot.BuildQueue.Count; i++)
                        seededQueue.Add(new BuildQueueItem(
                            new DynamicEntityProto.ID(depot.BuildQueue[i].Id.Value),
                            EntityId.Invalid));
                    s_depotBuildQueues[depot.Id] = seededQueue;
                }

                var depotIdsToRemove = new List<EntityId>();
                foreach (var kvp in s_depotBuildQueues)
                {
                    EntityId depotId = kvp.Key;
                    var ourQueue = kvp.Value;

                    if (!entitiesManager.TryGetEntity<VehicleDepotBase>(depotId, out var depot) || depot.IsDestroyed)
                    {
                        depotIdsToRemove.Add(depotId);
                        continue;
                    }

                    int actualCount = depot.BuildQueue.Count;
                    if (ourQueue.Count != actualCount)
                    {
                        AutoDepthDesignation.s_log.Warning($"ReconcileQueues: Queue count mismatch for depot {depotId.Value}. Actual: {actualCount}, Registry: {ourQueue.Count}. Re-aligning...");

                        if (ourQueue.Count > actualCount)
                        {
                            ourQueue.RemoveRange(actualCount, ourQueue.Count - actualCount);
                        }
                        else
                        {
                            while (ourQueue.Count < actualCount)
                            {
                                ourQueue.Add(new BuildQueueItem(new DynamicEntityProto.ID(depot.BuildQueue[ourQueue.Count].Id.Value), EntityId.Invalid));
                            }
                        }
                    }

                    for (int i = 0; i < actualCount; i++)
                    {
                        string actualProtoId = depot.BuildQueue[i].Id.Value;
                        if (ourQueue[i].ProtoId.Value != actualProtoId)
                        {
                            AutoDepthDesignation.s_log.Warning($"ReconcileQueues: Proto mismatch at index {i} for depot {depotId.Value}. Actual: {actualProtoId}, Registry: {ourQueue[i].ProtoId.Value}. Resetting allocation target.");
                            ourQueue[i] = new BuildQueueItem(new DynamicEntityProto.ID(actualProtoId), EntityId.Invalid);
                        }
                    }
                }

                foreach (var depotId in depotIdsToRemove)
                {
                    s_depotBuildQueues.Remove(depotId);
                }
            }
        }
    }
}
