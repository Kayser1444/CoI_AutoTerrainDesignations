// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;

namespace AutoTerrainDesignations.Clipboard;

internal sealed class TerrainDragGesture
{
    private bool m_grid, m_free, m_cancelled;
    private float m_scroll;
    public bool Active { get; private set; }
    public int Gap { get; private set; }
    public TerrainDragMode Mode => m_grid ? TerrainDragMode.Grid : m_free ? TerrainDragMode.Free : TerrainDragMode.Axis;

    public void Begin(bool requireKey, bool grid)
    {
        Active = !requireKey || grid;
        m_grid = grid;
    }

    public void Update(bool grid, bool toggleAngle, float scroll)
    {
        m_grid = grid;
        if (toggleAngle) m_free = !m_free;
        m_scroll += scroll;
        if (Math.Abs(m_scroll) <= 0.08f) return;
        Gap = Math.Max(0, Gap + Math.Sign(m_scroll));
        m_scroll = 0;
    }

    public bool CancelOrSuppress(bool secondaryDown, bool primaryHeld, bool secondaryHeld)
    {
        if (Active && secondaryDown)
        {
            End();
            m_cancelled = true;
        }
        if (!m_cancelled) return false;
        // Consume this frame even if it contains both releases.
        m_cancelled = primaryHeld || secondaryHeld;
        return true;
    }

    public void End()
    {
        Active = m_grid = false;
        m_scroll = 0;
    }

    public void Reset()
    {
        End();
        m_free = m_cancelled = false;
        Gap = 0;
    }
}
