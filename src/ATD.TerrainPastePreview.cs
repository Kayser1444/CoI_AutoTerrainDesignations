// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity.InputControl;
using Mafi.Unity.Terrain.Designation;
using Mafi.Unity.Ui;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.UiToolkit.Component;
using UnityEngine.EventSystems;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed partial class TerrainPastePreview : TerrainPasteSites, IDisposable
    {
        private readonly TerrainPlacementPlanner m_planner = new(HeightTilesF.MinValue.TilesHeightCeiled.Value,
            HeightTilesF.MaxValue.TilesHeightFloored.Value, s_minFarmlandTarget);
        private readonly TerrainDragPositions m_positions;
        internal readonly TerrainDragGesture Drag = new();
        private Tile2f m_lastCursor, m_anchor;
        private (TerrainDesignationKind? Type, int Offset, bool Suppressed, int Unlocked, long Revision) m_planInputs;
        private Dictionary<Tile2i, int>? m_planIntents;
        internal TerrainCopyPlan? Plan { get; private set; }
        internal bool CanClick => Plan != null && m_cursor.HasValue && !EventSystem.current.IsPointerOverGameObject();
        internal void InvalidatePlan() => Plan = null;
        private readonly TerrainCursor m_cursor;
        private readonly TerrainDesignationsRenderer m_renderer;
        private readonly TerrainDesignationProto m_blocked =
            CreateFarmlandPreviewProto("ATD_BlockedPastePreview", new ColorRgba(255, 48, 48, 235));
        private readonly TerrainDesignationProto m_farm =
            CreateFarmlandPreviewProto("ATD_FarmlandPastePreview", FarmlandColor.SetA(220));
        private readonly Dictionary<Tile2i, (TerrainDesignationProto Proto, DesignationData Data)> m_drawn = new();
        private readonly HashSet<Tile2i> m_visible = new();
        private readonly List<Tile2i> m_expired = new();
        private readonly List<Tile2i> m_groundMarkers = new();
        private TerrainPatternLayout? m_layout;

        internal TerrainPastePreview(TerrainCursor cursor, UiContext context, ToolbarHud toolbar)
        {
            m_cursor = cursor;
            m_positions = new TerrainDragPositions(SampleCenter);
            m_context = context;
            m_renderer = context.TerrainDesignationsRenderer;
            (m_snapButton, m_gridButton) = BuildToolbar();
            toolbar.AddToolbox(m_toolbar);
            m_toolbar.Hide();
        }

        internal void Activate(TerrainDesignationPattern pattern)
        {
            m_cursor.Activate();
            m_toolbar.Show();
            Select(pattern);
        }

        internal void Select(TerrainDesignationPattern pattern)
        {
            Clear();
            Drag.Reset();
            m_layout = new TerrainPatternLayout(pattern);
            m_override = null;
            m_offset = 0;
            m_suppressed = false;
            UpdateControls();
        }

        internal void Deactivate()
        {
            Clear();
            Drag.Reset();
            m_layout = null;
            m_toolbar.Hide();
            m_cursor.Deactivate();
        }

        public void Dispose() => m_toolbar.RemoveFromHierarchy();

        internal void BeginPress(bool requireKey, bool grid)
        {
            // Reproject the original world cursor after a turn changes the
            // center parity. Keep its fractional position for height sampling.
            m_anchor = m_lastCursor;
            Drag.Begin(requireKey, grid);
        }

        internal void EndDrag()
        {
            Drag.End();
            // A retry can arrive before the next synchronized draw. Preserve
            // a single displayed stamp, but never let a retry submit a grid.
            if (m_positions.Copies.Count > 1) InvalidatePlan();
            else m_lastCursor = m_anchor;
        }

        private int SampleCenter(int x, int y)
        {
            var terrain = m_cursor.TerrainManager;
            var center = new Tile2i(x, y);
            if (!terrain.IsValidCoord(center)) center = terrain.ClampToTerrainLimits(center);
            return terrain.GetHeight(center).TilesHeightRounded.Value;
        }

        internal void Sync()
        {
            UpdateControls();
            if (!m_cursor.HasValue || EventSystem.current.IsPointerOverGameObject())
            {
                Clear();
                return;
            }
            DrawAt(m_cursor.Tile2f);
        }

        private void DrawAt(Tile2f cursor)
        {
            var terrain = m_cursor.TerrainManager;
            if (!terrain.IsValidCoord(cursor.Tile2i))
            {
                Clear();
                return;
            }
            m_lastCursor = cursor;
            var start = m_layout!.AtCursor(Drag.Active ? m_anchor : cursor, terrain.GetHeight);
            var end = cursor.Tile2i;
            bool moved = m_positions.Update(start, end.X, end.Y, Drag.Active ? Drag.Mode : TerrainDragMode.Axis,
                Drag.Gap, m_suppressed);
            var inputs = (m_override, m_offset, m_suppressed, m_unlocked, CurrentTerrainDesignationRevision);
            if (!moved && Plan != null && m_planInputs == inputs && m_planIntents == s_farmlandSnapshot
                && m_planner.SitesUnchanged(this))
            {
                foreach (var tile in m_groundMarkers)
                    DrawGhost(tile, m_blocked, new DesignationData(tile, terrain.GetHeight(tile).TilesHeightRounded));
                return;
            }
            m_planInputs = inputs;
            m_planIntents = s_farmlandSnapshot;
            Plan = m_planner.Plan(m_positions.Copies, this, m_override, m_offset, m_suppressed);
            m_visible.Clear();
            m_groundMarkers.Clear();
            foreach (var cell in Plan.Cells)
            {
                var tile = new Tile2i(cell.Origin.X, cell.Origin.Y);
                // There is no renderer chunk outside the world. In-world cells
                // outside playable limits still have a slot for a red preview.
                if (!terrain.IsValidCoord(tile)) continue;
                // An out-of-range shape has no native geometry. Mark its site
                // at ground level without converting or clipping any corner.
                if (!cell.Target.HasValue) m_groundMarkers.Add(tile);
                var data = cell.Target?.ToDesignationData()
                    ?? new DesignationData(tile, terrain.GetHeight(tile).TilesHeightRounded);
                var proto = cell.Status == TerrainCellStatus.Blocked ? m_blocked
                    : cell.Target!.Value.OriginalType == TerrainDesignationKind.Farmland ? m_farm
                    : NativeProto(cell.Target.Value.OriginalType)!;
                m_visible.Add(tile);
                DrawGhost(tile, proto, data);
            }
            foreach (var tile in m_drawn.Keys)
                if (!m_visible.Contains(tile)) m_expired.Add(tile);
            foreach (var tile in m_expired)
            {
                m_renderer.RemovePreviewDesignation(tile);
                m_drawn.Remove(tile);
            }
            m_expired.Clear();
        }

        private void DrawGhost(Tile2i tile, TerrainDesignationProto proto, DesignationData data)
        {
            if (m_drawn.TryGetValue(tile, out var old) && old.Proto == proto && old.Data.Equals(data)) return;
            m_renderer.AddOrUpdatePreviewDesignation(proto, data);
            m_drawn[tile] = (proto, data);
        }

        private void Clear()
        {
            Plan = null;
            m_planIntents = null;
            m_positions.Clear();
            m_groundMarkers.Clear();
            foreach (var tile in m_drawn.Keys) m_renderer.RemovePreviewDesignation(tile);
            m_drawn.Clear();
        }
    }
}
