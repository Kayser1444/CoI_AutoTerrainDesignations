// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System.Linq;
using Mafi;
using Mafi.Unity.Ui.Blueprints;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Component.Manipulators;
using Mafi.Unity.UiToolkit.Library;
using UnityEngine;
using UI = UnityEngine.UIElements;
using AutoTerrainDesignations.Blueprints;
using UiAssets = Mafi.Unity.Assets.Unity.UserInterface;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed partial class TerrainBookTab
    {
        private sealed class TerrainTile : ButtonRow
        {
            internal readonly TerrainLibraryItem Item;
            internal readonly bool Up;

            internal TerrainTile(TerrainLibraryItem item, bool up) : base(Button.Area)
            {
                Item = item;
                Up = up;
            }
        }

        private enum Drop { None, Before, After, Inside }

        private static readonly ColorRgba DropColor = ColorRgba.Gold.SetA(180);
        private readonly UiComponent m_placeholder = new UiComponent().Background(ColorRgba.Black.SetA(100))
            .Size(BlueprintsWindow.TILE_SIZE).MarginTopBottom(1.pt()).MarginRight(1.pt());
        private readonly UiComponent m_marker = new UiComponent
        {
            new Icon(UiAssets.General.Next_svg).Color(DropColor).Small().AbsolutePositionMiddle(right: 6.px()),
            new Icon(UiAssets.General.Return_svg).Color(DropColor).Small().AbsolutePositionMiddle(left: 6.px())
        }.Background(DropColor).Width(2.px()).Height(BlueprintsWindow.TILE_SIZE);
        private TileDrag? m_drag;

        public bool InputUpdate()
        {
            if (m_drag == null || !Input.GetKeyDown(KeyCode.Escape)) return false;
            m_drag.CancelDrag();
            return true;
        }

        private sealed class TileDrag : DragManipulatorBase
        {
            private readonly TerrainBookTab m_tab;
            private readonly TerrainTile m_tile;
            private int m_slot;
            private Vector2 m_grabOffset;
            private TerrainTile? m_target;
            private Drop m_drop;

            internal TileDrag(TerrainBookTab tab, TerrainTile tile) : base(10f)
            {
                m_tab = tab;
                m_tile = tile;
            }

            public override bool CanBeginDrag(UI.PointerDownEvent e)
            {
                m_grabOffset = (Vector2)e.position - m_tile.WorldBound.position;
                return true;
            }

            public override void OnDragStarted()
            {
                m_tab.m_drag = this;
                var grid = m_tab.m_items;
                m_slot = grid.AllChildren.TakeWhile(c => c != m_tile).Count();
                grid.InsertAt(m_slot, m_tab.m_placeholder);
                m_tile.RemoveFromHierarchy();
                m_tile.AbsolutePosition(top: 0.px(), left: 0.px());
                m_tile.RootElement.style.opacity = 0.7f;
                m_tab.Root.Value.AddFloatingComponent(m_tile);
            }

            public override void OnDragMoved(UI.PointerMoveEvent e)
            {
                Vector2 pointer = e.position;
                var position = pointer - m_grabOffset;
                m_tile.RootElement.style.left = position.x;
                m_tile.RootElement.style.top = position.y;
                if (m_tab.m_list.Element.contentViewport.worldBound.Contains(pointer))
                {
                    foreach (var child in m_tab.m_items.AllChildren)
                    {
                        if (child is not TerrainTile tile) continue;
                        var bounds = tile.WorldBound;
                        // Include the small gutter to the right of a tile.
                        if (pointer.y < bounds.yMin || pointer.y >= bounds.yMax ||
                            pointer.x < bounds.xMin || pointer.x >= bounds.xMax + 2f) continue;
                        // Terrain has one mixed order. Both kinds can go beside any sibling.
                        bool inside = tile.Up || (tile.Item.IsFolder &&
                            pointer.x >= bounds.xMin + 20f && pointer.x <= bounds.xMax - 20f);
                        Highlight(tile, inside ? Drop.Inside : pointer.x < bounds.center.x ? Drop.Before : Drop.After);
                        return;
                    }
                }
                Highlight(null, Drop.None);
            }

            private void Highlight(TerrainTile? tile, Drop drop)
            {
                if (tile == m_target && drop == m_drop) return;
                if (m_drop == Drop.Inside) m_target!.BorderColor(ColorRgba.Empty);
                else if (m_drop != Drop.None) m_tab.m_marker.RemoveFromHierarchy();
                m_target = tile;
                m_drop = drop;
                if (tile == null) return;
                if (drop == Drop.Inside)
                {
                    tile.BorderColor(DropColor);
                    return;
                }
                var bounds = tile.LocalBound;
                float x = drop == Drop.Before ? bounds.xMin - 4f : bounds.xMax;
                m_tab.m_items.Add(m_tab.m_marker.AbsolutePosition(top: bounds.yMin.px(), left: x.px()));
            }

            public override void OnDragEnded(bool cancelled)
            {
                var destination = m_target?.Item;
                var drop = m_drop;
                Highlight(null, Drop.None);
                m_tab.m_drag = null;
                m_tile.RemoveFromHierarchy();
                m_tab.m_placeholder.RemoveFromHierarchy();
                var style = m_tile.RootElement.style;
                style.left = style.top = UI.StyleKeyword.Null;
                style.opacity = UI.StyleKeyword.Null;
                m_tab.m_items.InsertAt(m_slot, m_tile.RelativePosition());
                if (cancelled || destination == null) return;

                try
                {
                    if (drop == Drop.Inside)
                    {
                        m_tab.m_library.Move(m_tile.Item.Id, destination.Id, destination.Children.Count);
                        // Stay in the source folder for further drops.
                        m_tab.m_selected = System.Guid.Empty;
                    }
                    else
                    {
                        if (!m_tab.m_library.MoveBeside(m_tile.Item.Id, destination.Id, drop == Drop.After)) return;
                        m_tab.m_selected = m_tile.Item.Id;
                    }
                    m_tab.ShowItems();
                }
                catch (System.Exception ex) when (LibraryError(ex)) { m_tab.Report(ex); }
            }
        }
    }
}
