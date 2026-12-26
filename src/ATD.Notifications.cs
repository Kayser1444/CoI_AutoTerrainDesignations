// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
//
// Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
// related trademarks, code, and assets belong to MaFi Games. This repository is
// intended to contain only original mod code/configuration; if MaFi Games material
// is included by mistake, I intend to correct it promptly upon discovery or notice.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Entities;
using Mafi.Core.Mods;
using Mafi.Core.Notifications;
using Mafi.Core.Prototypes;
using Mafi.Unity.UiStatic.Notifications;

namespace AutoTerrainDesignations
{
    [GlobalDependency(RegistrationMode.AsAllInterfaces, false, false)]
    public sealed class BlockedAccessClickHandler : INotificationClickHandler
    {
        public void Register(GenericNotificationHandlersManager manager)
            => manager.RegisterHandler(AtdNotifications.BlockedAccessId, _ => AutoDepthDesignation.FocusNextBlockedCluster());
    }

    internal static class AtdNotifications
    {
        internal static readonly GeneralNotificationProto<int>.ID BlockedAccessId =
            new GeneralNotificationProto<int>.ID("AutoTerrainDesignations.BlockedAccess");
        internal static readonly EntityNotificationProto<string>.ID RampAccessFailedId =
            new EntityNotificationProto<string>.ID("ATD_RampAccessFailed");
        internal static readonly EntityNotificationProto<string>.ID RampAccessTruncatedId =
            new EntityNotificationProto<string>.ID("ATD_RampAccessTruncated");
        internal static readonly EntityNotificationProto<string>.ID RampAccessNotAccessibleId =
            new EntityNotificationProto<string>.ID("ATD_RampAccessNotAccessible");
        internal static readonly EntityNotificationProto<string>.ID RampAccessSnapshotTooLargeId =
            new EntityNotificationProto<string>.ID("ATD_RampAccessSnapshotTooLarge");
        internal static readonly EntityNotificationProto<string>.ID FarmingCompleteId =
            new EntityNotificationProto<string>.ID("ATD_FarmingComplete");
        internal static readonly EntityNotificationProto<string>.ID ExcavatorCompletedId =
            new EntityNotificationProto<string>.ID("ATD_ExcavatorCompleted");
        internal static readonly EntityNotificationProto<string>.ID DebrisCleanupNoneFoundId =
            new EntityNotificationProto<string>.ID("ATD_DebrisCleanupNoneFound");
        internal static readonly EntityNotificationProto<string>.ID DebrisCleanupNoneReachableId =
            new EntityNotificationProto<string>.ID("ATD_DebrisCleanupNoneReachable");

        private static readonly HashSet<string> s_protoIds = new HashSet<string>
        {
            BlockedAccessId.Value,
            "ATD_RampAccessWarning",
            RampAccessFailedId.Value,
            RampAccessTruncatedId.Value,
            RampAccessNotAccessibleId.Value,
            RampAccessSnapshotTooLargeId.Value,
            FarmingCompleteId.Value,
            ExcavatorCompletedId.Value,
            DebrisCleanupNoneFoundId.Value,
            DebrisCleanupNoneReachableId.Value,
        };

        internal static void RegisterPrototypes(ProtoRegistrator registrator)
        {
            registrator.NotificationProtoBuilder.StartFormatted("{0}", BlockedAccessId)
                .SetType(NotificationType.Continuous)
                .SetStyle(NotificationStyle.Warning)
                .MuteAudio()
                .AddIcon("Assets/Unity/UserInterface/EntityIcons/Designation.png")
                .SetMessageFormatter((_, count) => count == 1
                    ? AtdLocalization.BlockedCluster.TranslatedString
                    : AtdLocalization.BlockedClusters.TranslatedString.Replace("{0}", count.ToString()))
                .BuildAndAdd();
            // A global destination request can fail without any designation
            // cluster. Report that command separately from the live work list.
            RegisterLocalizedEntity(
                registrator,
                () => AtdLocalization.GlobalAccessFailed.TranslatedString,
                RampAccessFailedId,
                NotificationType.OneTimeOnly,
                NotificationStyle.Warning,
                "Assets/Unity/UserInterface/EntityIcons/Designation.png",
                timeToLive: Duration.FromSec(20));
            RegisterLocalizedEntity(
                registrator,
                () => AtdLocalization.NotifRampTruncated.TranslatedString,
                RampAccessTruncatedId,
                NotificationType.Continuous,
                NotificationStyle.Warning,
                "Assets/Unity/UserInterface/EntityIcons/Designation.png",
                "Assets/Unity/UserInterface/EntityIcons/Warning.png");
            RegisterLocalizedEntity(
                registrator,
                () => AtdLocalization.NotifRampNotAccessible.TranslatedString,
                RampAccessNotAccessibleId,
                NotificationType.Continuous,
                NotificationStyle.Warning,
                "Assets/Unity/UserInterface/EntityIcons/Designation.png",
                "Assets/Unity/UserInterface/EntityIcons/Warning.png");
            RegisterLocalizedEntity(
                registrator,
                () => AtdLocalization.NotifRampSnapshotTooLarge.TranslatedString,
                RampAccessSnapshotTooLargeId,
                NotificationType.Continuous,
                NotificationStyle.Warning,
                "Assets/Unity/UserInterface/EntityIcons/Designation.png",
                "Assets/Unity/UserInterface/EntityIcons/Warning.png");
            RegisterLocalizedEntity(
                registrator,
                () => AtdLocalization.NotifFarmingComplete.TranslatedString,
                FarmingCompleteId,
                NotificationType.OneTimeOnly,
                NotificationStyle.Success,
                "Assets/Unity/UserInterface/EntityIcons/Designation.png",
                timeToLive: Duration.FromSec(20));
            RegisterSuccessFormatted(
                registrator,
                () => AtdLocalization.NotifExcavatorCompleted.TranslatedString,
                ExcavatorCompletedId,
                "Assets/Unity/UserInterface/Toolbar/Mining.svg");
            RegisterLocalizedEntity(
                registrator,
                () => AtdLocalization.NotifDebrisCleanupNoneFound.TranslatedString,
                DebrisCleanupNoneFoundId,
                NotificationType.OneTimeOnly,
                NotificationStyle.Success,
                "Assets/Unity/UserInterface/Toolbar/Sweep.svg",
                timeToLive: Duration.FromSec(20));
            RegisterLocalizedEntity(
                registrator,
                () => AtdLocalization.NotifDebrisCleanupNoneReachable.TranslatedString,
                DebrisCleanupNoneReachableId,
                NotificationType.OneTimeOnly,
                NotificationStyle.Warning,
                "Assets/Unity/UserInterface/Toolbar/Sweep.svg",
                timeToLive: Duration.FromSec(20));
        }

        private static void RegisterLocalizedEntity(
            ProtoRegistrator registrator,
            Func<string> messageProvider,
            EntityNotificationProto<string>.ID id,
            NotificationType type,
            NotificationStyle style,
            string iconPath,
            string? entityIconPath = null,
            Duration timeToLive = default(Duration))
        {
            var state = registrator.NotificationProtoBuilder
                .StartFormatted("{entity}", id)
                .SetType(type)
                .SetStyle(style)
                .SetTimeToLive(timeToLive)
                .MuteAudio()
                .AddIcon(iconPath);
            if (entityIconPath != null)
                state.AddEntityIcon(entityIconPath);
            state
                .SetMessageFormatter((entityTitle, _) =>
                    FormatEntityMessage(messageProvider(), entityTitle))
                .BuildAndAdd(doNotRequireEntityIcon: entityIconPath == null);
        }

        private static void RegisterSuccessFormatted<T>(
            ProtoRegistrator registrator,
            Func<string> messageProvider,
            EntityNotificationProto<T>.ID id,
            string iconPath = "Assets/Unity/UserInterface/EntityIcons/Designation.png")
        {
            registrator.NotificationProtoBuilder
                // Keep the entity placeholder as the formatter input. The game expands it
                // before invoking SetMessageFormatter; passing the localized template here
                // would make the callback receive the whole (stale) English message.
                .StartFormatted("{entity}", id)
                .SetType(NotificationType.OneTimeOnly)
                .SetStyle(NotificationStyle.Success)
                .SetTimeToLive(Duration.FromSec(20))
                .MuteAudio()
                .AddIcon(iconPath)
                .SetMessageFormatter((entityTitle, parameter) =>
                    FormatMessage(messageProvider(), entityTitle, parameter))
                .BuildAndAdd(doNotRequireEntityIcon: true);
        }

        private static string FormatEntityMessage(string message, string entityTitle)
        {
            return message.Replace("{entity}", entityTitle);
        }

        private static string FormatMessage<T>(string message, string entityTitle, T parameter)
        {
            object? boxedParameter = parameter;
            return message
                .Replace("{entity}", entityTitle)
                .Replace("{0}", boxedParameter?.ToString() ?? string.Empty);
        }

#if DEBUG
        internal static IEnumerable<string> NotificationIds => s_protoIds;
#endif
        internal static void ApplySaveFilter(Harmony harmony)
        {
            var getter = AccessTools.PropertyGetter(typeof(UnlockedProtosDb), "UnlockedProtosForSerialization")
                ?? throw new MissingMemberException(nameof(UnlockedProtosDb), "UnlockedProtosForSerialization");
            harmony.Patch(getter, postfix: new HarmonyMethod(typeof(AtdNotifications), nameof(FilterSavedUnlocks)));
        }

        // Vanilla rebuilds this scratch list from every unlock, even for notifications
        // that have never fired. Leave the live unlock state and other mods intact.
        private static void FilterSavedUnlocks(Mafi.Collections.Lyst<Proto> __result)
        {
            __result.RemoveAll(proto => proto is NotificationProto notification && IsAtdProto(notification));
        }

        internal static bool IsAtdProto(NotificationProto proto)
        {
            return s_protoIds.Contains(proto.Id.Value);
        }
    }

    public static partial class AutoDepthDesignation
    {
        private static readonly Dictionary<EntityId, NotificationId> s_snapshotAlerts = new();
        private static readonly HashSet<EntityId> s_oversizedTowers = new();
        private static NotificationId? s_blockedAccessId;
        private static int s_blockedAccessCount;
        private static GeneralNotificationProto<int>? s_blockedAccessProto;
        private static INotificationsManager? s_notificationsManager;
        private static EntityNotificationProto<string>? s_rampAccessFailedNotificationProto;
        private static EntityNotificationProto<string>? s_rampAccessSnapshotTooLargeNotificationProto;
        private static EntityNotificationProto<string>? s_farmingCompleteNotificationProto;
        private static EntityNotificationProto<string>? s_excavatorCompletedNotificationProto;
        private static EntityNotificationProto<string>? s_debrisCleanupNoneFoundNotificationProto;
        private static EntityNotificationProto<string>? s_debrisCleanupNoneReachableNotificationProto;

        private static void InitializeTransientNotifications(INotificationsManager? notificationsManager, ProtosDb protosDb)
        {
            s_notificationsManager = notificationsManager;

            TryInitializeTransientNotificationProto(protosDb, AtdNotifications.RampAccessFailedId, ref s_rampAccessFailedNotificationProto);
            TryInitializeTransientNotificationProto(protosDb, AtdNotifications.BlockedAccessId, ref s_blockedAccessProto);
            TryInitializeTransientNotificationProto(protosDb, AtdNotifications.RampAccessSnapshotTooLargeId, ref s_rampAccessSnapshotTooLargeNotificationProto);
            TryInitializeTransientNotificationProto(protosDb, AtdNotifications.FarmingCompleteId, ref s_farmingCompleteNotificationProto);
            TryInitializeTransientNotificationProto(protosDb, AtdNotifications.ExcavatorCompletedId, ref s_excavatorCompletedNotificationProto);
            TryInitializeTransientNotificationProto(protosDb, AtdNotifications.DebrisCleanupNoneFoundId, ref s_debrisCleanupNoneFoundNotificationProto);
            TryInitializeTransientNotificationProto(protosDb, AtdNotifications.DebrisCleanupNoneReachableId, ref s_debrisCleanupNoneReachableNotificationProto);
        }

        private static void TryInitializeTransientNotificationProto<TProto>(
            ProtosDb protosDb,
            Proto.ID id,
            ref TProto? proto) where TProto : NotificationProto
        {
            if (protosDb.TryGetProto(id, out TProto resolvedProto))
                proto = resolvedProto;
            else
                Log.Warning("[ATD] Transient notification proto not found: " + id.Value);
        }

        private static void ResetTransientNotifications()
        {
            s_notificationsManager = null;
            s_snapshotAlerts.Clear();
            s_oversizedTowers.Clear();
            s_rampAccessFailedNotificationProto = null;
            s_blockedAccessProto = null;
            s_blockedAccessCount = 0;
            s_blockedAccessId = null;
            s_rampAccessSnapshotTooLargeNotificationProto = null;
            s_farmingCompleteNotificationProto = null;
            s_excavatorCompletedNotificationProto = null;
            s_debrisCleanupNoneFoundNotificationProto = null;
            s_debrisCleanupNoneReachableNotificationProto = null;
        }

        // World-level alert. A tower attached as its subject would take
        // precedence over the registered click handler in the vanilla HUD.
        private static void UpdateBlockedAccessNotification(int count)
        {
            if (s_notificationsManager == null || s_blockedAccessProto == null) return;
            if (!AutoTerrainDesignationsMod.RampNotificationsEnabled) count = 0;
            if (s_blockedAccessCount == count) return;
            RemoveBlockedAccessNotification();
            if (count == 0) return;
            s_blockedAccessId = s_notificationsManager.AddNotification(
                s_blockedAccessProto, Option.None, Option<object>.Create(count));
            s_blockedAccessCount = count;
        }

        private static void RemoveBlockedAccessNotification()
        {
            if (s_blockedAccessId.HasValue)
                s_notificationsManager?.RemoveNotification(s_blockedAccessId.Value);
            s_blockedAccessId = null;
            s_blockedAccessCount = 0;
        }

        private static void UpdateTowerSnapshotTooLargeWarningNotification(IAreaManagingTower tower)
        {
            if (!TryGetTowerEntityId(tower, out var id)) return;
            s_oversizedTowers.Add(id);
            if (!AutoTerrainDesignationsMod.RampNotificationsEnabled || s_notificationsManager == null
                || s_rampAccessSnapshotTooLargeNotificationProto == null || s_snapshotAlerts.ContainsKey(id)
                || tower is not IObjectWithTitle title) return;
            s_snapshotAlerts[id] = s_notificationsManager.AddNotification(s_rampAccessSnapshotTooLargeNotificationProto,
                Option<IObjectWithTitle>.Create(title), string.Empty);
        }

        private static void ClearTowerSnapshotWarning(IAreaManagingTower tower)
        {
            if (!TryGetTowerEntityId(tower, out var id)) return;
            s_oversizedTowers.Remove(id);
            if (s_snapshotAlerts.TryGetValue(id, out var alert))
                s_notificationsManager?.RemoveNotification(alert);
            s_snapshotAlerts.Remove(id);
        }

        private static void NotifyAccessPlanningFailure(IAreaManagingTower tower, EntityNotificationProto<string>? proto)
        {
            if (AutoTerrainDesignationsMod.RampNotificationsEnabled && proto != null && tower is IObjectWithTitle title)
                s_notificationsManager?.AddNotification(proto, Option<IObjectWithTitle>.Create(title), string.Empty);
        }

        internal static void PurgeTransientNotificationsForSave()
        {
            if (s_notificationsManager == null)
                return;

            RemoveBlockedAccessNotification();
            foreach (var alert in s_snapshotAlerts.Values) s_notificationsManager.RemoveNotification(alert);
            s_snapshotAlerts.Clear();

            foreach (INotification notification in s_notificationsManager.FetchAllNotifications().ToList())
            {
                if (AtdNotifications.IsAtdProto(notification.Proto))
                    s_notificationsManager.RemoveNotification(notification.NotificationId);
            }
        }

        internal static void RestoreTransientNotificationsAfterSave()
        {
            UpdateBlockedAccessNotification(s_blockedClusters.Count);
            if (s_entitiesManager == null) return;
            foreach (var id in s_oversizedTowers.ToArray())
                if (s_entitiesManager.TryGetEntity<IEntity>(id, out var entity) && entity is IAreaManagingTower tower)
                    UpdateTowerSnapshotTooLargeWarningNotification(tower);
        }

        private static void AddTowerDebrisCleanupEmptyNotification(
            IAreaManagingTower tower, bool debrisWasFound)
        {
            if (s_notificationsManager == null)
                return;
            EntityNotificationProto<string>? proto = debrisWasFound
                ? s_debrisCleanupNoneReachableNotificationProto
                : s_debrisCleanupNoneFoundNotificationProto;
            if (proto == null || !(tower is IObjectWithTitle objectWithTitle))
                return;
            s_notificationsManager.AddNotification(
                proto,
                Option<IObjectWithTitle>.Create(objectWithTitle),
                string.Empty);
        }

        private static void AddFarmingCompleteNotification(IAreaManagingTower tower)
        {
            if (s_notificationsManager == null || s_farmingCompleteNotificationProto == null)
                return;

            if (!(tower is IObjectWithTitle objectWithTitle))
                return;

            s_notificationsManager.AddNotification(
                s_farmingCompleteNotificationProto,
                Option<IObjectWithTitle>.Create(objectWithTitle),
                string.Empty);
        }

        private static void AddExcavatorCompletedNotification(IObjectWithTitle objectWithTitle, string vehicleTypeName)
        {
            if (s_notificationsManager == null || s_excavatorCompletedNotificationProto == null)
                return;

            s_notificationsManager.AddNotification(
                s_excavatorCompletedNotificationProto,
                Option<IObjectWithTitle>.Create(objectWithTitle),
                vehicleTypeName);
        }

    }
}
