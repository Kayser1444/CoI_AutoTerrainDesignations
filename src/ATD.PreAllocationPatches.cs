// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.Entities;
using Mafi.Core.Entities.Dynamic;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Vehicles;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Core.Vehicles.Trucks;
using Mafi.Core.Vehicles.Commands;
using Mafi.Collections;
using Mafi.Core.Input;
using Mafi.Core.PathFinding;
using Mafi.Core.Syncers;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.InputControl;
using Mafi.Unity.Ui;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.UiToolkit.Library.FloatingPanel;
using Mafi.Unity.Ui.Library;
using Mafi.Unity.Ui.Library.Inspectors;
using UnityEngine;
using EntityId = Mafi.Core.EntityId;

namespace AutoTerrainDesignations
{
    public static class PreAllocationPatches
    {
        private static FloatingColumn? s_activePopup;
        // UI-only prototype state, shared by the cards within each vehicle panel.
        private sealed class OrderCardsState { public bool ShowUnowned; }
        private static readonly ConditionalWeakTable<UiComponent, OrderCardsState> s_orderCards =
            new ConditionalWeakTable<UiComponent, OrderCardsState>();
        private sealed class OwnedQueueDecoration
        {
            public readonly string Text;
            public readonly ButtonIcon? DeleteOverlay;

            public OwnedQueueDecoration(string text, ButtonIcon? deleteOverlay)
            {
                Text = text;
                DeleteOverlay = deleteOverlay;
            }
        }

        private sealed class OrderShortcutHintDecoration { }
        private static readonly ConditionalWeakTable<UiComponent, OwnedQueueDecoration> s_ownedQueueDecorations =
            new ConditionalWeakTable<UiComponent, OwnedQueueDecoration>();
        private static readonly ConditionalWeakTable<UiComponent, OrderShortcutHintDecoration> s_orderShortcutHints =
            new ConditionalWeakTable<UiComponent, OrderShortcutHintDecoration>();

        private static void SetQueueTooltip(UiComponent component, string text)
        {
            if (component.ExistingTooltip.ValueOrNull is { } existing && !(existing is SimpleTooltipPromise))
                ((IUiComponent)component).SetTooltip(Option<ITooltipPromise>.None);
            component.Tooltip(new LocStrFormatted(text));
        }

        private static bool ClearQueueTooltip(UiComponent component, string text)
        {
            // ATD and AFD reuse the same promise. Only clear our own write, even for identical tower names.
            if (!(component.ExistingTooltip.ValueOrNull is SimpleTooltipPromise tooltip)
                || !ReferenceEquals(tooltip.Text.Value, text))
                return false;

            component.Tooltip(LocStrFormatted.Empty);
            return true;
        }

        private static void SetQueueDecoration(UiComponent queueItem, string text)
        {
            var deleteOverlay = queueItem.GetType().GetField("m_deleteOverlay", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(queueItem) as ButtonIcon;
            SetQueueTooltip(queueItem, text);
            if (deleteOverlay != null)
                SetQueueTooltip(deleteOverlay, text);
            s_ownedQueueDecorations.Remove(queueItem);
            s_ownedQueueDecorations.Add(queueItem, new OwnedQueueDecoration(text, deleteOverlay));
        }

        private static bool ClearQueueDecoration(UiComponent queueItem)
        {
            if (!s_ownedQueueDecorations.TryGetValue(queueItem, out var decoration)) return false;
            s_ownedQueueDecorations.Remove(queueItem);

            // The button is detached between hovers, but vanilla reuses it with the slot.
            if (decoration.DeleteOverlay != null)
                ClearQueueTooltip(decoration.DeleteOverlay, decoration.Text);
            return ClearQueueTooltip(queueItem, decoration.Text);
        }

        public static void Apply(Harmony harmony)
        {
            try
            {
                AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Applying pre-allocation patches...");

                var assembly = typeof(Mafi.Unity.Entities.EntityMb).Assembly;
                var mineInspectorCtor = assembly.GetType("Mafi.Unity.Ui.Inspectors.MineTowerInspector")?
                    .GetConstructors().FirstOrDefault();
                if (mineInspectorCtor != null)
                    harmony.Patch(mineInspectorCtor, postfix: new HarmonyMethod(
                        typeof(PreAllocationPatches), nameof(MineTowerInspector_Ctor_Postfix)));

                // Patch VehicleProtoAssignerUi constructor
                var assignerUiType = assembly.GetType("Mafi.Unity.Ui.Library.Inspectors.VehicleProtoAssignerUi");
                var assignerCtor = assignerUiType?.GetConstructor(new[] {
                    typeof(UiComponent),
                    typeof(DrivingEntityProto),
                    typeof(UiContext),
                    typeof(Func<IEntityAssignedWithVehicles>)
                });
                if (assignerCtor != null)
                {
                    harmony.Patch(assignerCtor,
                        postfix: new HarmonyMethod(typeof(PreAllocationPatches), nameof(VehicleProtoAssignerUi_Ctor_Postfix)));
                    AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Patched VehicleProtoAssignerUi constructor");
                }
                else
                {
                    Log.Warning("[ATD] VehicleProtoAssignerUi constructor not found.");
                }

                // Patch concrete closed VehicleDepotInspector constructor
                var depotInspectorType = assembly.GetType("Mafi.Unity.Ui.Inspectors.VehicleDepotInspector");
                var ctor = depotInspectorType?.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault();
                if (ctor != null)
                {
                    harmony.Patch(ctor,
                        postfix: new HarmonyMethod(typeof(PreAllocationPatches), nameof(VehicleDepotInspector_Ctor_Postfix)));
                    AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Patched VehicleDepotInspector constructor");
                }
                else
                {
                    Log.Warning("[ATD] VehicleDepotInspector constructor not found.");
                }

                // The explicit IAction implementation is also used for depot and other mods' orders.
                var buildHandler = typeof(VehicleCommandsProcessor)
                    .GetInterfaceMap(typeof(IAction<AddVehicleToBuildQueueCmd>)).TargetMethods.Single();
                harmony.Patch(buildHandler,
                    prefix: new HarmonyMethod(typeof(PendingVehicleAllocations), nameof(PendingVehicleAllocations.BeginBuildCommand)),
                    finalizer: new HarmonyMethod(typeof(PendingVehicleAllocations), nameof(PendingVehicleAllocations.EndBuildCommand)));

                // Patch VehicleDepotBase.AddVehicleToBuildQueue
                var addQueueMethod = typeof(VehicleDepotBase).GetMethod("AddVehicleToBuildQueue",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (addQueueMethod != null)
                {
                    harmony.Patch(addQueueMethod,
                        postfix: new HarmonyMethod(typeof(PreAllocationPatches), nameof(VehicleDepotBase_AddVehicleToBuildQueue_Postfix)));
                    AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Patched VehicleDepotBase.AddVehicleToBuildQueue");
                }

                // Patch VehicleDepotBase.TryBuildVehicle (both Prefix and Postfix with state variable to track build type)
                var tryBuildVehicleMethod = typeof(VehicleDepotBase).GetMethod("TryBuildVehicle",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (tryBuildVehicleMethod != null)
                {
                    harmony.Patch(tryBuildVehicleMethod,
                        prefix: new HarmonyMethod(typeof(PreAllocationPatches), nameof(VehicleDepotBase_TryBuildVehicle_Prefix)),
                        postfix: new HarmonyMethod(typeof(PreAllocationPatches), nameof(VehicleDepotBase_TryBuildVehicle_Postfix)));
                    AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Patched VehicleDepotBase.TryBuildVehicle");
                }

                // Patch VehicleDepotBase.RemoveVehicleFromBuildOrReplaceQueue
                var removeQueueMethod = typeof(VehicleDepotBase).GetMethod("RemoveVehicleFromBuildOrReplaceQueue",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (removeQueueMethod != null)
                {
                    harmony.Patch(removeQueueMethod,
                        prefix: new HarmonyMethod(typeof(PreAllocationPatches), nameof(VehicleDepotBase_RemoveVehicleFromBuildOrReplaceQueue_Prefix)));
                    AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Patched VehicleDepotBase.RemoveVehicleFromBuildOrReplaceQueue");
                }
            }
            catch (Exception ex)
            {
                Log.Error("[ATD] Exception applying pre-allocation patches: " + ex);
            }
        }



        // Postfix for VehicleProtoAssignerUi constructor
        public static void VehicleProtoAssignerUi_Ctor_Postfix(UiComponent __instance, UiComponent parent, DrivingEntityProto proto, UiContext context, Func<IEntityAssignedWithVehicles> entityProvider)
        {
            try
            {
                if (parent.GetType().Name != "MineTowerInspector") return;
                if (!(proto is ExcavatorProto) && !(proto is TruckProto)) return;

                var orderCards = new OrderCardsState();
                s_orderCards.Add(__instance, orderCards);
                var hiddenBecauseUnowned = __instance.GetType().GetProperty("IsHiddenBecauseOwnedIsZero",
                    BindingFlags.Instance | BindingFlags.NonPublic);

                // Find the column inside row
                var col = __instance.AllChildren.OfType<Column>().FirstOrDefault();
                if (col == null) return;

                var buttons = col.AllChildren.OfType<ButtonIcon>().ToList();
                if (buttons.Count < 2) return;

                var plusBtn = buttons[0];
                TryAppendOrderShortcutHint(plusBtn, proto, context, entityProvider);

                // Retrieve original click action
                var mOnClickField = typeof(Mafi.Unity.UiToolkit.Library.Button).GetField("m_onClick", BindingFlags.Instance | BindingFlags.NonPublic);
                if (mOnClickField == null) return;

                var originalOnClick = ((Option<Action>)mOnClickField.GetValue(plusBtn)).ValueOrNull;

                // Bind click handler: assigns if assignable vehicles exist; pops confirmation to build new otherwise
                plusBtn.OnClick(() =>
                {
                    var entity = entityProvider();
                    var stats = context.VehiclesManager.GetStats(proto, GetAssignmentZoneMask(entity));
                    if (stats.Assignable > 0)
                    {
                        originalOnClick?.Invoke();
                    }
                    else
                    {
                        int buildCount = NotMappedShortcuts.GetBuildCount();
                        ShowEnqueueConfirmation(context, proto, entity, buildCount, plusBtn);
                    }
                }, true);

                // Register MouseUpEvent callback directly to capture Shift-Alt click (bypassing Clickable manipulator filters)
                plusBtn.ButtonElement.RegisterCallback<UnityEngine.UIElements.MouseUpEvent>(evt =>
                {
                    if (evt.button == 0 && evt.shiftKey && evt.altKey)
                    {
                        var entity = entityProvider();
                        EnqueueAtNearestDepot(context, proto, entity);
                        evt.StopImmediatePropagation();
                    }
                }, UnityEngine.UIElements.TrickleDown.TrickleDown);

                var minusBtn = buttons[1];
                var originalOnMinusClick = ((Option<Action>)mOnClickField.GetValue(minusBtn)).ValueOrNull;

                // Bind click handler: unassigns if assigned vehicles exist; cancels enqueued orders otherwise
                minusBtn.OnClick(() =>
                {
                    var entity = entityProvider();
                    if (FindAssignedVehicles(entity, proto))
                    {
                        originalOnMinusClick?.Invoke();
                    }
                    else
                    {
                        int cancelCount = NotMappedShortcuts.GetBuildCount();
                        CancelEnqueuedVehicles(context, proto, entity, cancelCount);
                    }
                }, true);

                // Register MouseUpEvent callback directly to capture Shift-Alt click (bypassing Clickable manipulator filters)
                minusBtn.ButtonElement.RegisterCallback<UnityEngine.UIElements.MouseUpEvent>(evt =>
                {
                    if (evt.button == 0 && evt.shiftKey && evt.altKey)
                    {
                        var entity = entityProvider();
                        CancelEnqueuedVehicles(context, proto, entity, 1);
                        evt.StopImmediatePropagation();
                    }
                }, UnityEngine.UIElements.TrickleDown.TrickleDown);

                // Setup unified observer to update assigned display count and plus button enabled state/tooltip safely.
                // We observe everything the base game observes + our additions, so we always run last and overwrite correctly.
                var assignedDisplay = __instance.AllChildren.OfType<Mafi.Unity.Ui.Library.Display>().FirstOrDefault();
                if (assignedDisplay != null)
                {
                    // Observe from the inspector parent, as vanilla does. Observing from the
                    // assigner row creates a visibility cycle: once the row is hidden, its
                    // observer may no longer run to make the row visible again.
                    // Keep observing identities so vanilla redraws after a same-count swap also refresh queued orders.
                    var matches = new Lyst<Vehicle>();
                    parent.ObserveIndexable(() =>
                    {
                        FindAssignedVehicles(entityProvider(), proto, matches);
                        return matches;
                    })
                        .Observe(() => context.VehiclesManager.GetStats(proto, GetAssignmentZoneMask(entityProvider())))
                        .Observe(() => entityProvider().CanVehicleBeAssigned(proto))
                        .Observe(() => context.UnlockedProtosDbForUi.IsUnlocked(proto))
                        .Observe(() => (PendingVehicleAllocations.GetQueuedCountForTower(entityProvider().Id, proto.Id), orderCards.ShowUnowned))
                        .Do(delegate(Lyst<Vehicle> assignedVehicles, VehicleStats stats, bool canBeAssigned, bool isUnlocked, (int Count, bool ShowUnowned) orders)
                        {
                            int queuedCount = orders.Count;
                            int assignedCount = assignedVehicles.Count;
                            if (queuedCount > 0)
                            {
                                assignedDisplay.SetValue(new LocStrFormatted($"{assignedCount} (+{queuedCount})"));
                                assignedDisplay.State(DisplayState.Important);
                            }
                            else
                            {
                                assignedDisplay.SetValue(new LocStrFormatted(assignedCount.ToString()));
                                assignedDisplay.State((assignedCount <= 0) ? DisplayState.Inactive : DisplayState.Important);
                            }
                            
                            bool enabled = stats.Assignable > 0 || (canBeAssigned && isUnlocked);
                            plusBtn.Enabled(enabled);
                            // Suppress vanilla's fallback that reveals one unowned card in an empty panel.
                            hiddenBecauseUnowned?.SetValue(__instance, false);
                            __instance.Visible(assignedCount > 0 || queuedCount > 0
                                || (canBeAssigned && (stats.Owned > 0 || (orders.ShowUnowned && isUnlocked))));
                            
                            bool minusEnabled = assignedCount > 0 || queuedCount > 0;
                            minusBtn.Enabled(minusEnabled);
                        });
                }
            }
            catch (Exception ex)
            {
                Log.Error("[ATD] Error in VehicleProtoAssignerUi constructor postfix: " + ex);
            }
        }

        public static void MineTowerInspector_Ctor_Postfix(UiComponent __instance)
        {
            try
            {
                AttachOrderCardToggles(__instance);
            }
            catch (Exception ex)
            {
                Log.Error("[ATD] Could not attach vehicle order toggles: " + ex);
            }
        }

        private static void AttachOrderCardToggles(UiComponent component)
        {
            if (component is PanelWithHeader panel)
            {
                var assigner = panel.Body.AllChildren.OfType<VehicleAssignerUi>().FirstOrDefault();
                if (assigner != null)
                {
                    var states = assigner.AllChildren
                        .Select(card => s_orderCards.TryGetValue(card, out var state) ? state : null)
                        .Where(state => state != null).ToList();
                    if (states.Count == 0) return;
                    bool showUnowned = false;
                    var toggle = new ButtonText(Button.IconOnly, new LocStrFormatted("∪"))
                        .Size(24.px()).Padding(2.px())
                        .MinWidth(24.px()).MaxWidth(24.px())
                        .MinHeight(24.px()).MaxHeight(24.px())
                        .Background(new ColorRgba(3355443).SetA(150))
                        .Border(1.px(), Theme.BorderColor, 4);
                    // A button's pressed styling can replace its transform. Center a
                    // non-button container so that animation cannot replace the
                    // vertical-centering transform on the header control itself.
                    var togglePosition = new Column().Size(24.px())
                        .AbsolutePositionMiddle(right: 3.pt());
                    togglePosition.Add(toggle);
                    // Keep the hit target and glyph box independent of text measurement
                    // and of header/body layout changes when cards are revealed.
                    toggle.AllChildren.OfType<Label>().First()
                        .AbsolutePositionFillParent().Margin(0.px()).TextCenterMiddle();
                    toggle.Tooltip(AtdLocalization.PanelTip(AtdLocalization.ShowUnownedVehicles));
                    toggle.OnClick(() =>
                    {
                        showUnowned = !showUnowned;
                        foreach (var state in states) state!.ShowUnowned = showUnowned;
                        ((IComponentWithText)toggle).SetValue(new LocStrFormatted(showUnowned ? "∩" : "∪"));
                        toggle.Tooltip(AtdLocalization.PanelTip(showUnowned
                            ? AtdLocalization.HideUnownedVehicles : AtdLocalization.ShowUnownedVehicles));
                    });
                    panel.TitleRow.PaddingRight(30.px());
                    panel.Header.Add(togglePosition);
                    return;
                }
            }
            foreach (var child in component.AllChildren) AttachOrderCardToggles(child);
        }

        /// <summary>
        /// Matches the vanilla assigner's Alt override: while Left Alt is held, vehicles are
        /// assigned from the default logistics zone instead of the inspected entity's zone.
        /// </summary>
        private static bool FindAssignedVehicles(IEntityAssignedWithVehicles entity, DrivingEntityProto proto, Lyst<Vehicle>? matches = null)
        {
            matches?.Clear();
            foreach (var vehicle in entity.AllVehicles)
            {
                if (vehicle.Prototype != proto) continue;
                if (matches == null) return true;
                matches.Add(vehicle);
            }
            return matches != null && matches.Count > 0;
        }

        private static ulong GetAssignmentZoneMask(IEntityAssignedWithVehicles entity)
            => Input.GetKey(KeyCode.LeftAlt) ? LogisticsZone.DEFAULT_ZONE_MASK : entity.ZoneMask;

        private static void TryAppendOrderShortcutHint(
            ButtonIcon plusBtn,
            DrivingEntityProto proto,
            UiContext context,
            Func<IEntityAssignedWithVehicles> entityProvider)
        {
            try
            {
                if (s_orderShortcutHints.TryGetValue(plusBtn, out _)) return;

                var tooltip = plusBtn.ExistingTooltip.ValueOrNull;
                if (!(tooltip is FloatingPanelPromise floatingPanel)) return;

                var factoryProperty = typeof(FloatingPanelPromise).GetProperty(
                    "Factory",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var factory = factoryProperty?.GetValue(floatingPanel) as Func<Option<UiComponent>>;
                if (factory == null || factoryProperty == null) return;

                Func<Option<UiComponent>> decoratedFactory = delegate
                {
                    var content = factory();
                    var floater = content.ValueOrNull;
                    if (floater == null || s_orderShortcutHints.TryGetValue(floater, out _))
                        return content;

                    try
                    {
                        var target = entityProvider();
                        if (target == null || target.IsDestroyed) return content;

                        var closestDepot = FindClosestDepot(context, proto, target, logSelection: false);
                        if (closestDepot == null) return content;

                        string formattedHint = string.Format(
                            AtdLocalization.OrderConstructionShortcutHint.TranslatedString,
                            $"<b>{proto.Strings.Name}</b>",
                            $"<b>{PendingVehicleAllocations.GetEntityDescription(closestDepot)}</b>",
                            $"<b>{PendingVehicleAllocations.GetEntityDescription(target)}</b>");
                        floater.Add(
                            new HorizontalDivider().MarginTopBottom(4),
                            new Label(new LocStrFormatted(formattedHint)).TextCenterMiddle());
                        s_orderShortcutHints.Add(floater, new OrderShortcutHintDecoration());
                    }
                    catch (Exception ex)
                    {
                        AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Could not append vehicle-order shortcut hint on hover: " + ex.Message);
                    }
                    return content;
                };

                factoryProperty.SetValue(floatingPanel, decoratedFactory);
                s_orderShortcutHints.Add(plusBtn, new OrderShortcutHintDecoration());
            }
            catch (Exception ex)
            {
                AtdDiagnostics.Debug(AutoDepthDesignation.s_log, "Could not prepare vehicle-order shortcut hint: " + ex.Message);
            }
        }

        private static VehicleDepotBase? FindClosestDepot(
            UiContext context,
            DrivingEntityProto proto,
            IEntityAssignedWithVehicles tower,
            bool logSelection = true)
        {
            var depots = context.EntitiesManager.GetAllEntitiesOfType<VehicleDepotBase>();
            VehicleDepotBase? closestDepot = null;
            float minDistanceSqr = float.MaxValue;
            int eligibleCount = 0;
            foreach (var depot in depots)
            {
                if (depot.CanWork && depot.Prototype.BuildableEntities.Contains(proto))
                {
                    eligibleCount++;
                    float distSqr = tower.Position2f.DistanceSqrTo(depot.Position2f).ToFloat();
                    if (distSqr < minDistanceSqr)
                    {
                        minDistanceSqr = distSqr;
                        closestDepot = depot;
                    }
                }
            }
            if (logSelection)
                AtdDiagnostics.Debug(AutoDepthDesignation.s_log, $"Vehicle order depot selection: tower={tower.Id.Value} proto={proto.Id.Value} eligible={eligibleCount} method=StraightLine result={(closestDepot == null ? "None" : closestDepot.Id.Value.ToString())} distanceSqr={(closestDepot == null ? "n/a" : minDistanceSqr.ToString("F3"))}");
            return closestDepot;
        }

        private static void EnqueueAtNearestDepot(UiContext context, DrivingEntityProto proto, IEntityAssignedWithVehicles tower)
        {
            VehicleDepotBase? closestDepot = FindClosestDepot(context, proto, tower);
            if (tower.IsDestroyed) return;
            if (closestDepot != null)
            {
                PendingVehicleAllocations.Schedule(context.InputScheduler,
                    new AddVehicleToBuildQueueCmd(proto, closestDepot, 1), tower.Id);
            }
            else
                PlayInvalidOpSound(context);
        }

        private static void ShowEnqueueConfirmation(UiContext context, DrivingEntityProto proto, IEntityAssignedWithVehicles tower, int count, Button plusBtn)
        {
            VehicleDepotBase? closestDepot = FindClosestDepot(context, proto, tower);

            if (closestDepot == null || tower.IsDestroyed)
            {
                PlayInvalidOpSound(context);
                return;
            }

            if (s_activePopup != null)
            {
                try { s_activePopup.Close(); } catch { }
                s_activePopup = null;
            }

            string vehicleDesc = $"<b>{proto.Strings.Name}</b>";
            string depotDesc = $"<b>{PendingVehicleAllocations.GetEntityDescription(closestDepot)}</b>";
            string towerDesc = $"<b>{PendingVehicleAllocations.GetEntityDescription(tower)}</b>";
            string promptText;
            if (count == 1)
            {
                promptText = string.Format(AtdLocalization.EnqueueConfirmPromptSingular.TranslatedString, vehicleDesc, depotDesc, towerDesc);
            }
            else
            {
                promptText = string.Format(AtdLocalization.EnqueueConfirmPromptPlural.TranslatedString, $"<b>{count}</b>", vehicleDesc, depotDesc, towerDesc);
            }

            var policy = new DropdownPositionPolicy();
            var popup = new FloatingColumn(policy, keepOpenOnHover: false, openAfterDelay: false, closeOnClickOutside: true);
            s_activePopup = popup;

            var panel = new Panel(noBolts: true)
                .ClassRoot(Cls.floater, Cls.interactive)
                .BrightText();

            var row = new Row();
            
            var leftCol = new Column { (Action<Column>)delegate(Column c) { c.Padding(2.pt()); } };
            leftCol.Add(new Label(new LocStrFormatted(promptText)).TextCenterTop().MarginBottom(2.pt()));
            
            var buttonsRow = new Row { (Action<Row>)delegate(Row r) { r.AlignItemsCenter().JustifyItemsCenter(); } }.AlignSelfCenter();

            var confirmBtn = new ButtonText(
                Mafi.Unity.UiToolkit.Library.Button.Primary,
                new LocStrFormatted(AtdLocalization.EnqueueConfirmBtnText.TranslatedString),
                delegate
                {
                    if (closestDepot.CanWork)
                    {
                        PendingVehicleAllocations.Schedule(context.InputScheduler,
                            new AddVehicleToBuildQueueCmd(proto.Id, closestDepot.Id, count), tower.Id);
                        AtdDiagnostics.Info(AutoDepthDesignation.s_log, $"Queued {count} vehicle(s) {proto.Id.Value} at depot {closestDepot.Id.Value} for tower {tower.Id.Value}");
                    }
                    else
                    {
                        PlayInvalidOpSound(context);
                    }
                    popup.Close();
                }
            ).AlignSelfCenter();
            buttonsRow.Add(confirmBtn);

            var zoomBtn = new ButtonIcon(
                Mafi.Unity.UiToolkit.Library.Button.General,
                "Assets/Unity/UserInterface/Toolbar/MapPin.svg",
                delegate
                {
                    context.CameraController.PanTo(closestDepot.Position2f);
                }
            ).IconSize(16.px()).Padding(2.pt()).MarginLeft(6.pt());

            string zoomTooltip = string.Format(AtdLocalization.ZoomToDepotTooltip.TranslatedString, depotDesc);
            zoomBtn.Tooltip(new LocStrFormatted(zoomTooltip));
            buttonsRow.Add(zoomBtn);

            leftCol.Add(buttonsRow);

            var rightCol = new Column { (Action<Column>)delegate(Column c) { c.AlignSelfStretch().AlignItemsCenter().BorderLeft(2.px(), Theme.BorderColor).Background(Theme.BackgroundDark); } };
            var closeBtn = new ButtonIcon(
                Mafi.Unity.UiToolkit.Library.Button.IconOnly,
                "Assets/Unity/UserInterface/General/CloseThin.svg",
                delegate { popup.Close(); }
            ).IconSize(16.px()).FillRow().PaddingLeftRight(2.pt()).Fill();
            rightCol.Add(closeBtn);

            row.Add(leftCol);
            row.Add(rightCol);

            panel.BodyAdd(delegate(Column c) { c.Padding(0.pt()); }, row);
            popup.Add(panel);
            popup.MaxWidth(450.px());

            popup.OnCloseDone += delegate
            {
                if (s_activePopup == popup) s_activePopup = null;
            };

            popup.Open(plusBtn);
        }

        private static void CancelEnqueuedVehicles(UiContext context, DrivingEntityProto proto, IEntityAssignedWithVehicles tower, int cancelCount)
        {
            int cancelled = PendingVehicleAllocations.CancelPendingTickets(tower.Id, proto.Id, cancelCount);

            if (cancelled < cancelCount)
            {
                var enqueuedItems = PendingVehicleAllocations.GetEnqueuedItemsForTowerAndProto(tower.Id, proto.Id);
                for (int i = enqueuedItems.Count - 1; i >= 0 && cancelled < cancelCount; i--)
                {
                    var itemInfo = enqueuedItems[i];
                    if (context.EntitiesManager.TryGetEntity<VehicleDepotBase>(itemInfo.DepotId, out var depot) && !depot.IsDestroyed)
                    {
                        if (PendingVehicleAllocations.TryGetBuildIndexForItem(depot.Id, itemInfo.Item, out int buildIndex))
                        {
                            context.InputScheduler.ScheduleInputCmd(new RemoveVehicleFromBuildQueueCmd(buildIndex, depot));
                            itemInfo.Item.TowerId = EntityId.Invalid;
                            cancelled++;
                        }
                    }
                }
            }

            if (cancelled > 0)
            {
                AtdDiagnostics.Info(AutoDepthDesignation.s_log, $"Cancelled {cancelled} enqueued vehicle(s) for tower {tower.Id.Value}");
            }
            else
            {
                PlayInvalidOpSound(context);
            }
        }

        private static void PlayInvalidOpSound(UiContext context)
        {
            CoI.AutoHelpers.Compatibility.UiAudio.Bind(context.UiRoot, "InvalidOp")();
        }

        private static void FindQueueItems(UiComponent parent, List<UiComponent> results)
        {
            foreach (var child in parent.AllChildren)
            {
                if (child.GetType().Name == "QueueItemUi")
                {
                    results.Add(child);
                }
                FindQueueItems(child, results);
            }
        }

        // Postfix for VehicleDepotInspector constructor to register tooltip updating observer
        public static void VehicleDepotInspector_Ctor_Postfix(UiComponent __instance)
        {
            try
            {
                var entityProp = __instance.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (entityProp == null) return;

                var contextProp = __instance.GetType().GetProperty("Context", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (contextProp == null) return;

                var context = (UiContext)contextProp.GetValue(__instance);
                if (context == null) return;

                // Vanilla creates a fixed row of reusable slots in the base inspector constructor.
                var currentItems = new List<UiComponent>();
                FindQueueItems(__instance, currentItems);
                var towerIds = new Lyst<EntityId>();
                __instance.Observe(() => {
                        var d = (VehicleDepotBase)entityProp.GetValue(__instance);
                        return d?.ReplaceQueue.Count ?? 0;
                    })
                    .Observe(() => {
                        var d = (VehicleDepotBase)entityProp.GetValue(__instance);
                        return d?.BuildQueue.Count ?? 0;
                    })
                    .ObserveIndexable<EntityId>(() => {
                        var d = (VehicleDepotBase)entityProp.GetValue(__instance);
                        PendingVehicleAllocations.CopyBuildQueueTowerIds(d?.Id ?? EntityId.Invalid, currentItems.Count, towerIds);
                        return towerIds;
                    })
                    .Do(delegate(int replaceCount, int buildCount, Lyst<EntityId> targets)
                    {
                        for (int i = 0; i < currentItems.Count; i++)
                        {
                            var queueItem = currentItems[i];
                            int buildIndex = i - replaceCount;

                            if (buildIndex < 0 || buildIndex >= buildCount || buildIndex >= targets.Count ||
                                !targets[buildIndex].IsValid ||
                                !context.EntitiesManager.TryGetEntity<IEntityAssignedWithVehicles>(targets[buildIndex], out var tower) ||
                                tower.IsDestroyed)
                            {
                                if (ClearQueueDecoration(queueItem))
                                    queueItem.Border(1.px(), ColorRgba.Empty, 4);
                                continue;
                            }

                            string towerDesc = PendingVehicleAllocations.GetEntityDescription(tower);
                            string text = string.Format(AtdLocalization.PreAssignedTooltipFmt.TranslatedString, $"<b>{towerDesc}</b>");
                            SetQueueDecoration(queueItem, text);
                            queueItem.Border(2.px(), Theme.PrimaryColor.SetA(120), 4);
                        }
                    });

                // Observe construction progress to override the first building item border color
                __instance.Observe(() => {
                        var d = (VehicleDepotBase)entityProp.GetValue(__instance);
                        return d?.VehicleConstructionProgress ?? Option<Mafi.Core.Entities.Static.IConstructionProgress>.None;
                    })
                    .Do(delegate(Option<Mafi.Core.Entities.Static.IConstructionProgress> progress)
                    {
                        var depot = (VehicleDepotBase)entityProp.GetValue(__instance);
                        if (depot == null) return;

                        var replaceCount = depot.ReplaceQueue.Count;
                        if (currentItems.Count > replaceCount)
                        {
                            var firstBuildItem = currentItems[replaceCount];
                            if (PendingVehicleAllocations.TryGetTowerForBuildIndex(context.EntitiesManager, depot.Id, 0, out string towerDesc))
                            {
                                firstBuildItem.Border(2.px(), Theme.PrimaryColor.SetA(120), 4);
                            }
                        }
                    });
            }
            catch (Exception ex)
            {
                Log.Error("[ATD] Error in VehicleDepotInspector constructor postfix: " + ex);
            }
        }

        public static void VehicleDepotBase_AddVehicleToBuildQueue_Postfix(VehicleDepotBase __instance, DrivingEntityProto vehicleProto, bool __result)
        {
            try
            {
                if (__result && vehicleProto != null)
                {
                    PendingVehicleAllocations.OnVehicleAddedToQueue(__instance.Id, vehicleProto.Id);
                }
            }
            catch (Exception ex)
            {
                Log.Error("[ATD] Error in VehicleDepotBase.AddVehicleToBuildQueue postfix: " + ex);
            }
        }

        // Prefix for VehicleDepotBase.TryBuildVehicle to capture BuildQueue count before dequeueing
        public static void VehicleDepotBase_TryBuildVehicle_Prefix(VehicleDepotBase __instance, out int __state)
        {
            __state = __instance.BuildQueue.Count;
        }

        // Postfix for VehicleDepotBase.TryBuildVehicle to assign the built vehicle to the pre-allocated tower
        public static void VehicleDepotBase_TryBuildVehicle_Postfix(VehicleDepotBase __instance, bool __result, ref Vehicle vehicle, int __state)
        {
            try
            {
                if (__result && vehicle != null && __instance.BuildQueue.Count < __state)
                {
                    if (PendingVehicleAllocations.TryDequeueCompleted(__instance.Id, vehicle.Prototype.Id, out var towerId))
                    {
                        var entitiesManager = __instance.Context.EntitiesManager;
                        if (entitiesManager.TryGetEntity<IEntityAssignedWithVehicles>(towerId, out var tower))
                        {
                            if (!tower.IsDestroyed && tower.CanVehicleBeAssigned(vehicle.Prototype))
                            {
                                tower.AssignVehicle(vehicle);
                                AtdDiagnostics.Info(AutoDepthDesignation.s_log, $"Assigned newly built vehicle {vehicle.Id.Value} ({vehicle.Prototype.Id.Value}) to tower {tower.Id.Value}.");
                            }
                            else
                            {
                                AutoDepthDesignation.s_log.Warning($"Could not assign newly built vehicle {vehicle.Id.Value} ({vehicle.Prototype.Id.Value}) to tower {tower.Id.Value} (IsDestroyed: {tower.IsDestroyed}, CanBeAssigned: {tower.CanVehicleBeAssigned(vehicle.Prototype)}). Vehicle left unassigned.");
                            }
                        }
                        else
                        {
                            AutoDepthDesignation.s_log.Warning($"Could not find target tower {towerId.Value} for newly built vehicle {vehicle.Id.Value} ({vehicle.Prototype.Id.Value}). Vehicle left unassigned.");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("[ATD] Error in VehicleDepotBase.TryBuildVehicle postfix: " + ex);
            }
        }

        // Prefix for VehicleDepotBase.RemoveVehicleFromBuildOrReplaceQueue to remove pending allocation when order is cancelled
        public static void VehicleDepotBase_RemoveVehicleFromBuildOrReplaceQueue_Prefix(VehicleDepotBase __instance, int index)
        {
            try
            {
                int buildIndex = index - __instance.ReplaceQueue.Count;
                if (buildIndex >= 0)
                {
                    PendingVehicleAllocations.OnVehicleRemovedFromQueue(__instance.Id, buildIndex);
                }
            }
            catch (Exception ex)
            {
                Log.Error("[ATD] Error in VehicleDepotBase.RemoveVehicleFromBuildOrReplaceQueue prefix: " + ex);
            }
        }
    }
}
