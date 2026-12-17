// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mafi;
using Mafi.Core.Buildings.OreSorting;
using Mafi.Core.Products;
using Mafi.Localization;
using Mafi.Unity.Ui;
using Mafi.Unity.Ui.Library;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using UnityEngine;
using UnityEngine.UIElements;
using PortRow = Mafi.Unity.Ui.Inspectors.OreSortingPlantInspector.SinglePortMap;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static void ApplyOreSorterDragPatch(Harmony harmony)
    {
        try
        {
            harmony.Patch(AccessTools.Constructor(typeof(PortRow), new[] { typeof(UiContext) }),
                postfix: new HarmonyMethod(typeof(AutoDepthDesignation), nameof(AttachOreSorterDrag)));
        }
        catch (Exception ex)
        {
            Log.Warning($"[ATD] Could not enable ore sorter output dragging: {ex}");
        }
    }

    // Port rows and product buttons are pooled. Bind once and read their current values on press.
    private static void AttachOreSorterDrag(PortRow __instance, UiContext __0)
        => _ = new OreSorterDrag(__instance, __0);

    private sealed class OreSorterDrag
    {
        private const float DragThreshold = 5f;
        private readonly PortRow m_row;
        private readonly UiContext m_context;
        private VisualElement Handle => m_row.RootElement;
        private int m_pointer = PointerId.invalidPointerId;
        private Vector2 m_start;
        private OreSortingPlant? m_plant;
        private int m_source;
        private ProtoIconWithRemove? m_button;
        private ProductProto? m_product;
        private bool m_plainClick;
        private DragPreview? m_preview;

        public OreSorterDrag(PortRow row, UiContext context)
        {
            m_row = row;
            m_context = context;
            // Take the press before the remove button's Clickable captures it. The game's
            // DragManipulatorBase rejects presses with Ctrl held.
            Handle.RegisterCallback<PointerDownEvent>(OnDown, TrickleDown.TrickleDown);
            Handle.RegisterCallback<PointerMoveEvent>(OnMove);
            Handle.RegisterCallback<PointerUpEvent>(OnUp);
            Handle.RegisterCallback<PointerCancelEvent>(e => Cancel(e.pointerId));
            Handle.RegisterCallback<PointerCaptureOutEvent>(e => Cancel(e.pointerId));
            Handle.RegisterCallback<DetachFromPanelEvent>(_ => Cancel(m_pointer));
        }

        private static MultipleProductsPickerUi? Picker(PortRow row)
            => row.AllChildren.OfType<MultipleProductsPickerUi>().FirstOrDefault();

        private static IEnumerable<ProtoIconWithRemove> Products(MultipleProductsPickerUi picker)
            => picker.AllChildren.OfType<Row>().SelectMany(row => row.AllChildren)
                .OfType<ProtoIconWithRemove>();

        private void OnDown(PointerDownEvent e)
        {
            if (e.button != 0 || m_pointer != PointerId.invalidPointerId || e.target is not VisualElement hit
                || e.shiftKey || e.altKey || e.commandKey || Picker(m_row) is not { } picker)
                return;

            var button = Products(picker).FirstOrDefault(b => b.RootElement == hit || b.RootElement.Contains(hit));
            if (button == null || !button.ButtonElement.enabledInHierarchy || !button.m_canRemove)
                return;

            m_pointer = e.pointerId;
            m_start = e.position;
            m_plant = m_row.Entity;
            m_source = m_row.m_portIndex;
            m_button = button;
            m_product = button.m_proto;
            m_plainClick = !e.ctrlKey;
            Handle.CapturePointer(m_pointer);
            e.StopPropagation();
        }

        private PortRow? Destination(VisualElement? hit)
        {
            if (hit == null || !m_row.HasParent)
                return null;

            foreach (var child in m_row.Parent.Value.AllChildren)
            {
                if (child is PortRow row && row.Entity == m_plant && row.m_portIndex != m_source
                    && (row.RootElement == hit || row.RootElement.Contains(hit)))
                    return row;
            }
            return null;
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != m_pointer || m_button == null)
                return;
            e.StopPropagation();
            Vector2 position = e.position;
            var size = m_button.m_icon.WorldBound.size;
            if (m_preview == null)
            {
                if ((position - m_start).sqrMagnitude < DragThreshold * DragThreshold || !m_row.HasParent
                    || Picker(m_row)?.AllChildren.OfType<ButtonIcon>().FirstOrDefault() is not { } addButton)
                    return;

                m_preview = new DragPreview(m_row.Parent.Value, m_button, addButton);
            }

            // Overlay the empty slot or the add button without changing the wrap layout
            // or moving the drop target under the cursor.
            var hit = Handle.panel.Pick(position);
            var destination = Destination(hit);
            var topLeft = position;
            UiComponent? tooltipTarget = null;
            if (destination != null && Picker(destination) is { } picker)
            {
                UiComponent? slot = picker.AllChildren.OfType<Icon>().FirstOrDefault(i => i.IsVisible());
                slot ??= picker.AllChildren.OfType<ButtonIcon>().FirstOrDefault();
                if (slot != null && slot.WorldBound.Contains(position))
                    tooltipTarget = slot;
                topLeft = (slot?.WorldBound ?? destination.WorldBound).center - size / 2f;
            }
            m_preview.ShowAt(topLeft, destination != null, tooltipTarget, e.ctrlKey);
        }

        private void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != m_pointer || e.button != 0)
                return;
            e.StopPropagation();
            try
            {
                if (m_plant == null || m_row.Entity != m_plant || m_row.m_portIndex != m_source
                    || m_button == null || m_product == null || m_button.m_proto != m_product
                    || !m_plant.GetPortProducts(m_source).Contains(m_product))
                    return;

                if (m_preview == null)
                {
                    if (m_plainClick && !e.ctrlKey && m_button.WorldBound.Contains(e.position))
                        m_button.clicked();
                    return;
                }

                var target = Destination(Handle.panel.Pick(e.position));
                if (target == null)
                    return;

                if (!m_plant.GetPortProducts(target.m_portIndex).Contains(m_product))
                    m_context.InputScheduler.ScheduleInputCmd(
                        new SetProductPortCmd(m_plant, m_product, target.m_portIndex, clearPortInstead: false));
                if (!e.ctrlKey)
                    m_context.InputScheduler.ScheduleInputCmd(
                        new SetProductPortCmd(m_plant, m_product, m_source, clearPortInstead: true));
            }
            finally
            {
                Cancel(e.pointerId);
            }
        }

        private void Cancel(int pointer)
        {
            if (pointer != m_pointer || pointer == PointerId.invalidPointerId)
                return;
            m_pointer = PointerId.invalidPointerId;
            m_preview?.Close();
            m_preview = null;
            m_button = null;
            m_product = null;
            m_plant = null;
            if (Handle.HasPointerCapture(pointer))
                Handle.ReleasePointer(pointer);
        }

        private sealed class DragPreview : VisualElement
        {
            private readonly VisualElement m_ports;
            private readonly VisualElement m_icon = new() { pickingMode = PickingMode.Ignore };
            private readonly VisualElement m_badge = new() { pickingMode = PickingMode.Ignore };
            private UiComponent? m_tooltipTarget;
            private bool m_copy;

            public DragPreview(UiComponent ports, ProtoIconWithRemove button, ButtonIcon addButton)
            {
                // Vanilla opens the trash overlay and its tooltip on mouse enter, even
                // while another row owns pointer capture. Suppress only this port map.
                m_ports = ports.RootElement;
                m_ports.RegisterCallback<MouseEnterEvent>(SuppressHover, TrickleDown.TrickleDown);
                foreach (var row in ports.AllChildren.OfType<PortRow>())
                {
                    if (Picker(row) is not { } picker)
                        continue;
                    foreach (var product in Products(picker))
                    {
                        product.TooltipHide();
                        product.m_clearIcon.TooltipHide();
                        product.m_clearIcon.Hide();
                    }
                }

                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.width = button.m_icon.WorldBound.width;
                style.height = button.m_icon.WorldBound.height;
                m_icon.style.flexGrow = 1;
                m_icon.style.backgroundImage = button.m_icon.RootElement.style.backgroundImage;
                Add(m_icon);

                // Keep the copy mark opaque even when the product preview is dimmed.
                m_badge.style.position = Position.Absolute;
                m_badge.style.right = m_badge.style.bottom = -3;
                m_badge.style.width = m_badge.style.height = 16;
                m_badge.style.borderTopLeftRadius = m_badge.style.borderTopRightRadius = 8;
                m_badge.style.borderBottomLeftRadius = m_badge.style.borderBottomRightRadius = 8;
                m_badge.style.backgroundColor = new Color(0.05f, 0.42f, 0.28f);
                m_badge.style.backgroundImage = addButton.Icon.RootElement.style.backgroundImage;
                m_badge.style.unityBackgroundImageTintColor = Color.white;
                m_badge.style.display = DisplayStyle.None;
                Add(m_badge);
                m_ports.panel.visualTree.Add(this);

                // Keep the action current even when the pointer stays still.
                schedule.Execute(() => SetCopyMode(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))).Every(32);
            }

            private static void SuppressHover(MouseEnterEvent e) => e.StopPropagation();

            public void ShowAt(Vector2 topLeft, bool valid, UiComponent? tooltipTarget, bool copy)
            {
                var local = parent.WorldToLocal(topLeft);
                style.left = local.x;
                style.top = local.y;
                m_icon.style.backgroundColor = valid ? new Color(0.08f, 0.12f, 0.16f) : Color.clear;
                m_icon.style.opacity = valid ? 0.75f : 0.4f;
                SetCopyMode(copy);
                if (m_tooltipTarget == tooltipTarget)
                    return;
                HideAction();
                m_tooltipTarget = tooltipTarget;
                m_tooltipTarget?.Tooltip(ActionText).TooltipShow();
            }

            private LocStrFormatted ActionText => m_copy ? AtdLocalization.OreSorterCopy : AtdLocalization.OreSorterMove;

            private void SetCopyMode(bool copy)
            {
                if (m_copy == copy)
                    return;
                m_copy = copy;
                m_badge.style.display = copy ? DisplayStyle.Flex : DisplayStyle.None;
                m_tooltipTarget?.Tooltip(ActionText);
            }

            private void HideAction()
            {
                m_tooltipTarget?.TooltipHide();
                m_tooltipTarget?.Tooltip(LocStrFormatted.Empty);
                m_tooltipTarget = null;
            }

            public void Close()
            {
                m_ports.UnregisterCallback<MouseEnterEvent>(SuppressHover, TrickleDown.TrickleDown);
                HideAction();
                RemoveFromHierarchy();
            }
        }
    }
}
