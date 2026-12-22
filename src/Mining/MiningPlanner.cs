using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Access.Worker;
using AutoTerrainDesignations.Planning;
using Mafi;
using Mafi.Collections;

namespace AutoTerrainDesignations.Mining
{
    /// <summary>Legacy ore decisions, preserved over captured values. No live game access.</summary>
    internal sealed partial class MiningPlanner
    {
        private readonly MiningRequest m_request;
        private readonly MiningPolicy m_policy;
        private readonly IAccessSearchExecutionControl? m_control;
        private string m_action = nameof(AtdLocalization.MineScanOre);
        private static readonly Tile2i[] s_cardinalDirections = {
            new Tile2i(4, 0), new Tile2i(-4, 0), new Tile2i(0, 4), new Tile2i(0, -4) };
        private MiningPlanner(MiningRequest request, IAccessSearchExecutionControl? control)
        { m_request = request; m_policy = request.Policy; m_control = control; }
        private void Checkpoint()
        {
            if (m_control?.CancellationRequested == true)
                throw new OperationCanceledException("Mining cancelled");
            m_control?.Publish(m_action, string.Empty, 0, 0);
        }

        private void BeginAction(string action)
        {
            m_action = action;
            Checkpoint();
        }
        // Geometry diagnostics are observational and never call the game logger on a worker.
        private void LogDebug(string message) { }

        internal static MiningPlan Execute(MiningRequest request,
            MiningStage stage = MiningStage.Complete, IAccessSearchExecutionControl? control = null)
            => new MiningPlanner(request, control).Run(stage);

        internal static IEnumerable<Tile2i>? NextCapture(MiningRequest request, MiningStage stage, MiningPlan plan)
        {
            if (stage == MiningStage.Body) return MiningSafety.DirectFacts(request, plan);
            if (plan.NeedsSafetyCoverage)
                return MiningSafety.TraceExterior(request, plan, new List<Tile2i>());
            return plan.ContourPages is { } pages ? MiningContour.CaptureFacts(request, pages) : null;
        }

        private MiningPlan Run(MiningStage stage)
        {
            BeginAction(nameof(AtdLocalization.MineScanOre));
            var targets = new HashSet<string>(m_request.ProductIds, StringComparer.Ordinal);
            var spikeFilter = MiningSpikeFilterParameters.VanillaCorrection;
            var resources = new Dictionary<Tile2i, List<MiningOreInterval>>();
            var depths = new Dict<Tile2i, int>();
            var columns = new (Tile2i tile, CapturedTerrainColumn column)[16];
            foreach (Tile2i origin in m_request.Origins)
            {
                Checkpoint();
                var intervals = new List<MiningOreInterval>();
                float surface = float.MaxValue, total = 0f, ore = 0f;
                int count = 0;
                foreach (Tile2i cell in Cells(origin))
                {
                    CapturedTerrainColumn column = m_request.Column(cell);
                    surface = Math.Min(surface, column.SurfaceHeight);
                    columns[count++] = (cell, column);
                }
                // The layer budget starts at the lowest surface of the 4x4 designation.
                // Score only material above the same floor used to constrain the target.
                int floor = m_policy.MinElevation ?? int.MinValue;
                if (m_policy.MaxLayers > 0)
                    floor = Math.Max(floor, (int)surface - m_policy.MaxLayers);
                for (int j = 0; j < count; j++)
                {
                    var (cell, column) = columns[j];
                    bool hasSpike = MiningSpikeFilter.TryGetCutoff(m_request, cell, column, targets,
                        floor, spikeFilter, out float cutoff);
                    float columnTotal = 0f, columnOre = 0f;
                    int layerCount = column.MiningLayerCount(m_request.IsRockScan);
                    float traversed = 0f;
                    bool belowSeam = false;
                    for (int i = 0; i < layerCount; i++)
                    {
                        CapturedTerrainLayer layer = column.LayerAt(i);
                        if (layer.Top <= floor) break;
                        // Keep the captured thickness for uncut layers. Spike rejection
                        // discounts ore only, while depth limits also exclude waste.
                        float thickness = layer.Bottom >= floor ? layer.Thickness
                            : Math.Min(layer.Thickness, layer.Top - floor);
                        // Preserve the old score above the first seam. Charge the
                        // intervening bedrock and waste only if we actually reach
                        // another target below it, never for a buried barren tail.
                        traversed += thickness;
                        belowSeam |= layer.IsBedrock;
                        if (!belowSeam) columnTotal = traversed;
                        if (layer.IsBedrock) continue;
                        float visibleTargetThickness = MiningSpikeFilter.VisibleTargetThickness(
                            layer, targets.Contains(layer.ProductId), hasSpike, cutoff);
                        visibleTargetThickness = Math.Min(visibleTargetThickness, thickness);
                        if (visibleTargetThickness <= 0f) continue;
                        columnTotal = traversed;
                        columnOre += visibleTargetThickness;
                        intervals.Add(new MiningOreInterval(layer.ProductId,
                            visibleTargetThickness, layer.ResourceDepth));
                    }
                    // Preserve the original per-column sums before aggregating purity.
                    total += columnTotal;
                    ore += columnOre;
                }
                if (intervals.Count == 0) continue;
                resources.Add(origin, intervals);
                if (m_policy.MinPurity > 0f
                    && (total > 0f ? ore / total : 0f) < m_policy.MinPurity) continue;
                if (m_policy.MinOreHeight > 0f
                    && GetTargetProductAmount(intervals, targets) < m_policy.MinOreHeight) continue;
                bool found = m_policy.MinBottomDensity > 0f
                    ? TryGetPurityAdjustedDepth(intervals, targets, surface,
                        m_policy.MinBottomDensity, out int depth)
                    : TryGetDeepestResourceDepth(intervals, targets, surface, out depth);
                if (!found) continue;
                depths[origin] = Math.Max(depth, floor);
            }
            if (depths.Count == 0) return Empty("NoQualifyingOre");
            BeginAction(nameof(AtdLocalization.MineFilterOre));
            FilterIsolatedDesignations(depths, targets, resources, m_policy.PurityLevel);
            if (depths.Count == 0) return Empty("NoComponents");
            BeginAction(nameof(AtdLocalization.MineShape));
            // Hull, junction and clearance cells are structural work. Only
            // ore-selected squares are candidates for the later edge pass.
            var selected = new HashSet<Tile2i>(depths.Keys);
            FillRectilinearHull(depths, targets, resources, m_policy.CorridorClearance);
            if (m_policy.FlattenBottom)
                FlattenDesignationBottom(depths, m_policy.PurityLevel, m_policy.FlatteningStrength);
            if (stage == MiningStage.Body)
                return new MiningPlan(depths, new Dict<Tile2i, int>(), "Body");
            BeginAction(nameof(AtdLocalization.MineCheckProtected));
            int removed = 0;
            foreach (Tile2i origin in depths.Keys.ToArray())
            {
                Checkpoint();
                if (MiningSafety.IsDirectlyProtected(m_request, origin))
                { depths.Remove(origin); removed++; }
            }
            if (removed > 0)
                FilterIsolatedDesignations(depths, targets, resources, m_policy.PurityLevel);
            if (depths.Count == 0) return Empty("SafetyRemovedAll", true);
            BeginAction(nameof(AtdLocalization.MineSmoothCorners));
            var plan = BuildFloor(depths);
            if (stage == MiningStage.DirectSafety) return plan;
            // Removing a boundary exposes previously shared faces. Only publish a
            // complete plan after its rebuilt geometry passes an entire safety pass.
            // Every unsuccessful pass removes at least one origin, so this converges
            // without an arbitrary iteration limit that could publish unsafe work.
            BeginAction(nameof(AtdLocalization.MineCheckSlopes));
            while (true)
            {
                var rejected = new List<Tile2i>();
                foreach (Tile2i fact in MiningSafety.TraceExterior(m_request, plan, rejected))
                {
                    Checkpoint();
                    // Coverage discovery returns the untouched start-of-pass plan.
                    // The main thread captures its rays, seals the enlarged facts,
                    // and retries on the worker. Complete/replay still fail closed.
                    if (stage == MiningStage.SafetyCoverage && !m_request.TryGetColumn(fact, out _))
                        return new MiningPlan(depths, plan.Corners, MiningPlan.SafetyCoverageRequired);
                    m_request.Column(fact);
                }
                if (rejected.Count == 0)
                {
                    Checkpoint();
                    if (stage == MiningStage.BeforeContour) return plan;
                    return MiningContour.Tighten(m_request, plan, selected, targets,
                        stage == MiningStage.SafetyCoverage, Checkpoint);
                }
                foreach (Tile2i origin in rejected) depths.Remove(origin);
                FilterIsolatedDesignations(depths, targets, resources, m_policy.PurityLevel);
                if (depths.Count == 0) return Empty("SafetyRemovedAll", true);
                plan = BuildFloor(depths);
            }
        }

        private static MiningPlan Empty(string reason, bool reconcile = false)
            => new MiningPlan(new Dict<Tile2i, int>(), new Dict<Tile2i, int>(), reason, reconcile);

        internal static IEnumerable<Tile2i> Cells(Tile2i origin)
        {
            // Preserve aggregation order: rows first, columns within each row.
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    yield return origin + new RelTile2i(x, y);
        }
    }
}
