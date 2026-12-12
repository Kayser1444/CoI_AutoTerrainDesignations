// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Threading;
using Mafi;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    [Flags]
    private enum TowerVisual { None = 0, Collapse = 1, Spread = 2, Fence = 4 }

    private static TowerVisual WorldVisuals =>
        (MiningHazardOverlayEnabled ? TowerVisual.Collapse : 0)
        | (DumpingHazardOverlayEnabled ? TowerVisual.Spread : 0)
        | (HazardFenceEnabled ? TowerVisual.Fence : 0);

    private static volatile bool s_hasVisualOverrides;
    private static TowerVisual s_enabledByTowers;
    private static int s_visualRevision;

    internal static void RefreshTowerVisuals()
    {
        bool any = false;
        TowerVisual enabled = TowerVisual.None;
        foreach (var settings in s_towerSettingsByEntityId.Values)
        {
            var v = settings.Overlays;
            if (v.InheritsAll) continue;
            any = true;
            if (v.Collapse == true) enabled |= TowerVisual.Collapse;
            if (v.Spread == true) enabled |= TowerVisual.Spread;
            if (v.Fence == true) enabled |= TowerVisual.Fence;
        }
        s_enabledByTowers = enabled;
        s_hasVisualOverrides = any;
        s_visualRevision++;
    }

    // Called only during synchronized capture. A designation without a mine
    // tower inherits the world, as does each unset choice on a shared tower.
    private static TowerVisual ResolveVisuals(TerrainDesignation designation, MineTower? invertFence = null)
    {
        TowerVisual? visible = null;
        foreach (var owner in designation.ManagedByTowers)
        {
            if (owner is not MineTower tower || tower.IsDestroyed) continue;
            s_towerSettingsByEntityId.TryGetValue(tower.Id, out var settings);
            var v = settings?.Overlays;
            var flags = ((v?.Collapse ?? MiningHazardOverlayEnabled) ? TowerVisual.Collapse : 0)
                | ((v?.Spread ?? DumpingHazardOverlayEnabled) ? TowerVisual.Spread : 0)
                | ((v?.Fence ?? HazardFenceEnabled) ? TowerVisual.Fence : 0);
            if (tower == invertFence) flags ^= TowerVisual.Fence;
            visible = (visible ?? TowerVisual.None) | flags;
        }
        return visible ?? WorldVisuals;
    }

    internal static void PrepareTowerFence(IAreaManagingTower? tower) =>
        s_miningHazardOverlay?.SetFenceTarget(tower as MineTower);

    private sealed partial class MiningHazardOverlayRuntime
    {
        // Only the open settings popup needs an alternate fence. Its geometry
        // belongs to the same projection as the displayed fence.
        private MineTower? m_fenceTarget;
        private Display? m_alternate;
        private IEnumerator<bool>? m_preparing;

        public void SetFenceTarget(MineTower? tower)
        {
            m_fenceTarget = tower;
            ClearAlternate();
        }

        private void ClearAlternate()
        {
            m_preparing?.Dispose();
            m_preparing = null;
            m_alternate?.Dispose();
            m_alternate = null;
        }

        private void PrepareAlternate()
        {
            if (m_fenceTarget == null || m_disposed) return;
            try
            {
                var current = m_published?.Coverage;
                if (current?.History == null || current.Revision != Interlocked.Read(ref m_revision)) return;
                if (m_alternate?.Coverage.History != current.History)
                {
                    ClearAlternate();
                    var masks = new Dictionary<Tile2i, TowerVisual>(current.History.Traces.Count);
                    foreach (var origin in current.History.Traces.Keys)
                    {
                        var d = m_manager.GetDesignationAt(origin).ValueOrNull;
                        if (d == null) return;
                        masks.Add(origin, ResolveVisuals(d, m_fenceTarget) & TowerVisual.Fence);
                    }
                    m_alternate = new Display(current.WithNewVisuals(current.Revision));
                    m_preparing = BuildAlternate(m_alternate, masks).GetEnumerator();
                    return;
                }
            }
            catch (Exception ex)
            {
                SetFenceTarget(null);
                s_log.Warning($"Could not prepare alternate tower fence: {ex.Message}");
            }
        }

        private void AdvanceAlternate(bool finish)
        {
            if (m_preparing == null) return;
            try
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (m_preparing.MoveNext())
                    if (!finish && timer.ElapsedMilliseconds >= MarkerMeshBudgetMs) return;
                m_preparing.Dispose();
                m_preparing = null;
            }
            catch (Exception ex)
            {
                SetFenceTarget(null);
                s_log.Warning($"Could not build alternate tower fence: {ex.Message}");
            }
        }

        private IEnumerable<bool> BuildAlternate(Display alternate, Dictionary<Tile2i, TowerVisual> masks)
        {
            var coverage = alternate.Coverage;
            coverage.Visible = new VisibleHazards();
            foreach (var step in coverage.Visible.Collect(masks, coverage)) yield return step;
            foreach (var step in coverage.PrepareFence(m_manager.TerrainManager)) yield return step;
            alternate.Fence = new View("ATD Terrain Hazard Fence");
            foreach (var step in BuildFence(alternate.Fence, coverage.LandPerimeter!)) yield return step;
        }

        private int m_visualRevision;
        private long m_visualOnlyRevision = -1;
        private TowerVisual m_worldVisuals;
        private Dictionary<Tile2i, TowerVisual>? m_visuals;

        private void CheckVisualSettings()
        {
            if (m_visualRevision != s_visualRevision || (s_hasVisualOverrides && m_worldVisuals != WorldVisuals))
            {
                m_visualRevision = s_visualRevision;
                m_worldVisuals = WorldVisuals;
                long previous = Interlocked.Read(ref m_revision);
                long revision = Interlocked.Increment(ref m_revision);
                // A visual edit only needs new owner masks. Keep the published
                // cut/fill traces, including their overlap and small-patch decisions.
                if (m_published?.Revision != previous || m_capturedDesignationRevision != previous
                    || m_coverageChanges.Count != 0 || m_capturedDesignations == null) return;
                Dictionary<Tile2i, TowerVisual>? visuals = null;
                if (s_hasVisualOverrides)
                {
                    visuals = new(m_capturedDesignations.Count);
                    foreach (var origin in m_capturedDesignations.Keys)
                    {
                        var designation = m_manager.GetDesignationAt(origin).ValueOrNull;
                        if (designation == null) return;
                        visuals.Add(origin, ResolveVisuals(designation));
                    }
                }
                m_visuals = visuals;
                m_visualOnlyRevision = m_capturedDesignationRevision = revision;
            }
        }

        // Filter after the shared terrain projection and small-patch test.
        // Every contributing trace can make a tile visible, even outside the
        // tower's area. Fence visibility is independent of the two stripe layers.
        private sealed class VisibleHazards
        {
            public readonly HashSet<Tile2i> Cuts = new(), Fills = new(), FenceCuts = new(), FenceFills = new();

            public IEnumerable<bool> Collect(Dictionary<Tile2i, TowerVisual> visuals, DisturbanceCoverage coverage)
            {
                int visited = 0;
                foreach (var pair in coverage.History!.Traces)
                {
                    var flags = visuals[pair.Key];
                    bool fence = (flags & TowerVisual.Fence) != 0;
                    foreach (var item in pair.Value.Cut.Work)
                    {
                        if (coverage.CutTiles.Contains(item.Tile))
                        {
                            if ((flags & TowerVisual.Collapse) != 0) Cuts.Add(item.Tile);
                            if (fence) FenceCuts.Add(item.Tile);
                        }
                        if (++visited % ChunkGroupingYieldInterval == 0) yield return true;
                    }
                    foreach (var item in pair.Value.Fill.Work)
                    {
                        if (coverage.FillTiles!.Contains(item.Tile))
                        {
                            if ((flags & TowerVisual.Spread) != 0) Fills.Add(item.Tile);
                            if (fence) FenceFills.Add(item.Tile);
                        }
                        if (++visited % ChunkGroupingYieldInterval == 0) yield return true;
                    }
                    if (++visited % ChunkGroupingYieldInterval == 0) yield return true;
                }
            }
        }
    }
}
