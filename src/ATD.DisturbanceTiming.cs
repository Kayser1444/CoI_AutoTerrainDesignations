// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Diagnostics;
using System.Globalization;
using Mafi;
using UnityEngine;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private static bool s_measureDisturbance;

#if DEBUG
    internal static string BenchmarkDisturbance(string action)
    {
        switch (action.ToLowerInvariant())
        {
            case "on": s_measureDisturbance = true; break;
            case "off": s_measureDisturbance = false; break;
            case "cold":
                s_miningHazardOverlay?.DiscardForBenchmark();
                s_miningBaseline?.DiscardForBenchmark();
                break;
            case "status": break;
            default: return "[ATD] Use on, off, cold or status.";
        }
        return $"[ATD] Detailed terrain timing enabled={s_measureDisturbance}.";
    }
#endif

    // One instance per measured job. Only the overlay opts in. The projection
    // clock stops across every yield, including a yield inside a corner scan.
    private sealed class DisturbanceTiming
    {
        public enum Phase { Setup, Edge, Bounds, Cut, LevelCut, Fill }
        public readonly Stopwatch Projection = new();
        private readonly long[] m_elapsed = new long[6];
        private Phase m_phase;
        private long m_last, m_active, m_frameTicks, m_peak, m_lastStart, m_interval;
        private int m_frame = -1, m_advances;
        private readonly long m_start;
        private long m_renderStart;
        public int HeightPages;
        public long SamplingTicks, CommitTicks;
        public int Width, Height, Heights, Columns, EdgeSteps, CutCells, LevelCells, FillCells;

        public DisturbanceTiming(long captureStart, long captureTicks, int captureFrame)
        {
            m_start = captureStart;
            Record(captureTicks, captureFrame);
        }

        public void Enter(Phase phase)
        {
            long now = Projection.ElapsedTicks;
            m_elapsed[(int)m_phase] += now - m_last;
            m_last = now;
            m_phase = phase;
        }

        public void BeginRender()
        {
            long now = Stopwatch.GetTimestamp();
            if (m_lastStart != 0)
                m_interval = Math.Max(m_interval, now - m_lastStart);
            m_renderStart = m_lastStart = now;
            m_advances++;
        }

        public void EndRender() => Record(Stopwatch.GetTimestamp() - m_renderStart, Time.frameCount);

        private void Record(long ticks, int frame)
        {
            if (m_frame != frame)
                m_frameTicks = 0;
            m_frame = frame;
            m_frameTicks += ticks;
            m_active += ticks;
            m_peak = Math.Max(m_peak, m_frameTicks);
        }

        public static double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;

        public string Summary(long captureTicks, int slices, double mesh, int meshSlices,
            double preview, long publishTicks)
        {
            EndRender();
            long wall = Stopwatch.GetTimestamp() - m_start;
            Enter(Phase.Setup);
            double Elapsed(Phase p) => Ms(m_elapsed[(int)p]);
            double other = Ms(m_active - captureTicks - Projection.ElapsedTicks - publishTicks) - mesh - preview;
            var summary = string.Format(CultureInfo.InvariantCulture,
                "rect={0}x{1} capture={2:F2} project={3:F2} slices={4} edge={5:F2} bounds={6:F2} cutCorner={7:F2} levelCorner={8:F2} fillCorner={9:F2} setup={10:F2} sample={11:F2} commit={12:F2} mesh={13:F2} meshSlices={14} preview={15:F2} publish={16:F2} other={17:F2} active={18:F2} wait={19:F2} wall={20:F2} peak={21:F2} interval={22:F2} advances={23} heights={24} columns={25} steps={26} cutCells={27} levelCells={28} fillCells={29}",
                Width, Height, Ms(captureTicks), Projection.Elapsed.TotalMilliseconds, slices,
                Elapsed(Phase.Edge), Elapsed(Phase.Bounds), Elapsed(Phase.Cut), Elapsed(Phase.LevelCut),
                Elapsed(Phase.Fill), Elapsed(Phase.Setup), Ms(SamplingTicks), Ms(CommitTicks),
                mesh, meshSlices, preview, Ms(publishTicks), other, Ms(m_active), Ms(wall - m_active),
                Ms(wall), Ms(m_peak), Ms(m_interval), m_advances, Heights, Columns, EdgeSteps,
                CutCells, LevelCells, FillCells);
            return summary + $" heightPages={HeightPages}";
        }
    }
}
