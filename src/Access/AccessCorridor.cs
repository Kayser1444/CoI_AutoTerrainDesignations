using System;
using System.Collections.Generic;
using System.Diagnostics;
using AutoTerrainDesignations.Access.Worker;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    internal static class AccessCorridor
    {
        internal const int CellSize = 8;

        internal static Tile2i Cell(Tile2i tile) => new Tile2i(
            (int)Math.Floor((double)tile.X / CellSize),
            (int)Math.Floor((double)tile.Y / CellSize));

        internal sealed class SearchControl : IAccessSearchExecutionControl
        {
            private readonly Stopwatch m_timer;
            private readonly TimeSpan m_deadline;
            public Func<Tile2i, bool, int?, bool>? Contains { get; }
            internal bool PreferContainedFill { get; }
            internal bool Guided { get; }
            internal bool ExcludedCandidate { get; private set; }
            private readonly IAccessSearchExecutionControl? m_owner;
            public bool CancellationRequested => m_timer.Elapsed >= m_deadline
                || m_owner?.CancellationRequested == true;
            public bool CaptureOverlay => m_owner?.CaptureOverlay == true;
            public bool CaptureExpansionTrace => m_owner?.CaptureExpansionTrace == true;

            internal SearchControl(
                Stopwatch timer, TimeSpan deadline, HashSet<Tile2i>? corridor = null,
                bool keepGround = false, AccessNeuralCorridor? planner = null,
                IAccessSearchExecutionControl? owner = null,
                IReadOnlyDictionary<Tile2i, (int Min2, int Max2)>? localGrades = null)
            {
                m_owner = owner;
                m_timer = timer;
                m_deadline = deadline;
                Guided = planner != null && corridor != null;
                // Retain just the mask and grade limits. The proposal graph
                // can be large and is no longer needed during the exact search.
                var minimums = planner?.MinimumHeight2;
                var grades = planner?.CellHeights;
                PreferContainedFill = corridor != null && grades != null && grades.Count != 0;
                if (corridor != null)
                    Contains = (tile, ground, height2) =>
                    {
                        if (ground && keepGround) return true;
                        if (!ground && localGrades != null)
                            return Check(localGrades.TryGetValue(tile, out var band)
                                && (!height2.HasValue || height2.Value >= band.Min2 && height2.Value <= band.Max2));
                        Tile2i cell = Cell(tile);
                        if (!corridor.Contains(cell)) return Check(false);
                        if (ground || !height2.HasValue) return true;
                        if (grades != null && grades.TryGetValue(cell, out var range))
                            return Check(height2.Value >= range.Min2 && height2.Value <= range.Max2);
                        return Check(minimums == null || !minimums.TryGetValue(tile, out int minimum)
                            || height2.Value >= minimum);
                    };
            }

            private bool Check(bool allowed)
            {
                if (!allowed) ExcludedCandidate = true;
                return allowed;
            }

            public void Publish(string phase, string subphase, int visited, int pending)
                => m_owner?.Publish(phase, subphase, visited, pending);
            public void RecordNode(Tile2i tile, int height2, bool isGround, int? priority)
                => m_owner?.RecordNode(tile, height2, isGround, priority);
            public void RecordExpansion(V2.AccessV2ExpansionTrace expansion)
                => m_owner?.RecordExpansion(expansion);
            public void RecordGroundExpansionOutcome(V2.AccessV2GroundExpansionOutcomeTrace outcome)
                => m_owner?.RecordGroundExpansionOutcome(outcome);
        }
    }
}
