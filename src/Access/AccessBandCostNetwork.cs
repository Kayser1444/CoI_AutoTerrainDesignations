using System;
using System.Globalization;
using System.IO;
using System.Linq;
using AutoTerrainDesignations.Access.V2;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    // A local cost model for the relaxed planner. Every retained transition
    // still goes through the normal width-specific checks with its actual route history.
    internal sealed class AccessBandCostNetwork
    {
        private static readonly int[] s_singleAcross = { -1, 0, 1, 3, 4, 5 };
        private static readonly int[] s_doubleAcross = { -1, 1, 3, 5, 7, 9 };
        private const int Inputs = 12;
        private const int Hidden = 16;
        private readonly float[] m_weights;

        internal static AccessBandCostNetwork LoadEmbedded(bool single)
        {
            using var stream = typeof(AccessBandCostNetwork).Assembly.GetManifestResourceStream(
                single ? "AutoTerrainDesignations.SingleLaneCost" : "AutoTerrainDesignations.DeepBandCost")
                ?? throw new InvalidDataException("Missing embedded access model.");
            using var reader = new StreamReader(stream);
            return new AccessBandCostNetwork(reader.ReadToEnd().TrimEnd().Split(
                new[] { "\r\n", "\n" }, StringSplitOptions.None), single);
        }

#if ATD_REPLAY_LAB
        internal AccessBandCostNetwork(string path, bool single = false) : this(File.ReadAllLines(path), single) { }
#endif

        private AccessBandCostNetwork(string[] lines, bool single)
        {
            if (lines.Length != 2 || lines[0] != (single ? "ATD_SINGLE_COST_V1" : "ATD_BAND_COST_V1"))
                throw new InvalidDataException("Wrong ATD model for the requested access width.");
            m_weights = lines[1].Split(' ').Select(value =>
                float.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            if (m_weights.Length != (Inputs + 2) * Hidden + 1
                || m_weights.Any(value => float.IsNaN(value) || float.IsInfinity(value)))
                throw new InvalidDataException("Invalid band cost weights.");
        }

        // Samples in travel coordinates. The interior and both flanks describe
        // the cut/fill and the side slopes at the proposed grade.
        internal static float[]? Sample(AccessSearchSnapshot snapshot,
            Tile2i anchor, AccessV2TravelAxis axis, bool single = false)
        {
            var samples = new float[Inputs];
            int index = 0;
            for (int along = 1; along <= 3; along += 2)
            foreach (int across in single ? s_singleAcross : s_doubleAcross)
            {
                Tile2i tile = anchor + (axis == AccessV2TravelAxis.X
                    ? new RelTile2i(along, across) : new RelTile2i(across, along));
                if (!snapshot.TryGetPreciseTerrainHeight(tile, out float height)
                    || float.IsNaN(height) || float.IsInfinity(height))
                    return null;
                samples[index++] = height;
            }
            return samples;
        }

        private static float Residual(float[] heights, int i, int start, int rise)
            => heights[i] - (start + (i < 6 ? 0.25f : 0.75f) * rise);

        internal float Predict(float[] heights, int start, int rise)
        {
            float sum = m_weights[m_weights.Length - 1];
            for (int j = 0; j < Hidden; j++)
            {
                int offset = j * (Inputs + 1);
                float activation = m_weights[offset + Inputs];
                for (int i = 0; i < Inputs; i++)
                    activation += m_weights[offset + i] * Residual(heights, i, start, rise);
                sum += Math.Max(0f, activation) * m_weights[(Inputs + 1) * Hidden + j];
            }
            return (float)Math.Exp(Math.Min(10f, Math.Max(0f, sum))) - 1f;
        }

#if ATD_REPLAY_LAB
        internal static string ExportTrainingExamples(AccessSearchSnapshot snapshot,
            string path)
        {
            bool single = snapshot.VehicleWidth <= 4;
            var random = new Random(6103);
            var origins = snapshot.PotentialGeneratedOrigins
                .OrderBy(tile => tile.X).ThenBy(tile => tile.Y).ToArray();
            int written = 0, valid = 0;
            using var writer = new StreamWriter(path);
            float scale = snapshot.LandscapingCostDistanceScale;
            if (scale <= 0) throw new InvalidDataException("Training needs nonzero landscaping cost.");
            for (int n = 0; n < Math.Min(origins.Length, 6000); n++)
            {
                int chosen = random.Next(n, origins.Length);
                (origins[n], origins[chosen]) = (origins[chosen], origins[n]);
                Tile2i anchor = origins[n];
                foreach (AccessV2TravelAxis axis in new[] { AccessV2TravelAxis.X, AccessV2TravelAxis.Y })
                {
                    Tile2i lane = AccessV2BandProfile.GetLaneDirection(axis);
                    if (!single && !snapshot.IsGeneratedVOriginEligible(AccessV2Geometry.Add(anchor, lane)))
                        continue;
                    float[]? heights = Sample(snapshot, anchor, axis, single);
                    if (heights == null) continue;
                    Tile2i travel = axis == AccessV2TravelAxis.X
                        ? new Tile2i(4, 0) : new Tile2i(0, 4);
                    int level = (int)Math.Round(heights.Average());
                    // Include the cuts encountered while climbing out of a deep pad.
                    foreach (int offset in new[] { 0, random.Next(-5, 6), -random.Next(6, 33) })
                    {
                        int start = level + offset;
                        if (single)
                        {
                            for (int rise = -1; rise <= 1; rise++)
                                WriteExample(anchor, heights, start, rise,
                                    AccessPathSearch.ProbeSingleLaneWork(snapshot, anchor, travel, start, rise));
                            continue;
                        }
                        var profile = new AccessHeightProfile(2 * start, 2 * start, 2 * start, 2 * start);
                        if (!AccessV2BandProfile.TryCreateEnabled(axis, profile, profile,
                                out AccessV2BandProfile band, out _)) continue;
                        var previous = new AccessV2BandState(
                            AccessV2Geometry.Subtract(anchor, travel), band, travel);
                        foreach (AccessV2Transition step in AccessV2Geometry.EnumerateStraight(previous))
                        {
                            AccessV2TransitionEvaluation evaluation = AccessPathSearch.EvaluateV2Transition(
                                snapshot, previous, step, AccessV2History.Empty, null);
                            int rise = step.Next.Band.Lane0.Center2 - 2 * start;
                            float work = evaluation.IsValid
                                ? (evaluation.DirectWorkCost + evaluation.ExteriorRayCost
                                    + evaluation.CleanupCost) / scale
                                : -1f;
                            WriteExample(anchor, heights, start, rise, work);
                        }
                    }
                }
            }
            void WriteExample(Tile2i anchor, float[] heights, int start, int rise, float work)
            {
                writer.Write(FormattableString.Invariant($"{anchor.X},{anchor.Y}"));
                for (int i = 0; i < Inputs; i++)
                    writer.Write("," + Residual(heights, i, start, rise)
                        .ToString("R", CultureInfo.InvariantCulture));
                writer.WriteLine("," + work.ToString("R", CultureInfo.InvariantCulture));
                written++;
                if (work >= 0f) valid++;
            }
            if (valid == 0) throw new InvalidDataException("No valid training transitions.");
            return $"examples={written} valid={valid} origins={origins.Length} scale={scale}";
        }
#endif
    }
}
