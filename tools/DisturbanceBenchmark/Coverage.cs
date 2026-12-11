// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Core.Console;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

[GlobalDependency(RegistrationMode.AsSelf, false, false)]
public sealed class CoverageLab
{
    [ConsoleCommand(true, true, "Compare overlay surfaces on detached test inputs in a paused world.", "atd_coverage_case")]
    private string Run(string name) => AutoDepthDesignation.CompareCoverage(name);
}

public static partial class AutoDepthDesignation
{
    internal static string CompareCoverage(string name) =>
        s_miningHazardOverlay?.CompareCoverage(name) ?? "No world loaded.";

    private sealed partial class MiningHazardOverlayRuntime
    {
        public string CompareCoverage(string name)
        {
            var terrain = m_manager.TerrainManager;
            var rules = new DumpingRulesSnapshot(m_dumpingManager);
            var inputs = new Dictionary<Tile2i, TerrainDesignation>();
            var generated = new HashSet<Tile2i>(s_generatedDesignationOriginsByTowerEntityId.Values.SelectMany(v => v));
            int owned = 0, unowned = 0;
            if (name.StartsWith("live", StringComparison.Ordinal))
                foreach (var d in m_manager.Designations)
                    if (rules.Include(d))
                    {
                        // This console check runs synchronously. Keep the engine's
                        // completion bitmap for the live reference comparison.
                        inputs.Add(d.OriginTileCoord, d);
                        if (d.Prototype == s_miningProto)
                        {
                            if (generated.Contains(d.OriginTileCoord)) owned++;
                            else unowned++;
                        }
                    }
            void Add(Tile2i p, TerrainDesignationProto proto, int target)
            {
                var cell = new TerrainDesignation(proto, BuildFlatLevelDesignationData(p, target));
                if (!rules.Include(cell)) throw new InvalidOperationException("Unexpected exclusion");
                inputs.Add(p, cell);
            }
            var a = new Tile2i(348, 244);
            switch (name)
            {
                case "live": break;
                case "zero": case "livezero": Add(a, s_levelingProto!, 14); break;
                case "shore": case "liveshore": Add(a, s_dumpingProto!, 18); break;
                case "high": Add(a, s_dumpingProto!, 48); break;
                case "deep": Add(a, m_miningProto, -28); break;
                case "pair":
                    Add(a, m_miningProto, -28);
                    Add(new Tile2i(364, 244), m_miningProto, -22);
                    Add(new Tile2i(412, 276), m_miningProto, -12);
                    break;
                case "mixed":
                    Add(a, s_dumpingProto!, 18);
                    Add(new Tile2i(356, 244), m_miningProto, 10);
                    break;
                case "level":
                    var level = new TerrainDesignation(s_levelingProto!, new DesignationData(a,
                        new HeightTilesI(10), new HeightTilesI(18), new HeightTilesI(18), new HeightTilesI(10)));
                    rules.Include(level);
                    inputs.Add(a, level);
                    break;
                default:
                    var size = terrain.TerrainSize;
                    Tile2i p = name.TrimStart('-') switch
                    {
                        "west" => new Tile2i(4, 128),
                        "east" => new Tile2i(size.X - 8, 128),
                        "north" => new Tile2i(128, 4),
                        "south" => new Tile2i(128, size.Y - 8),
                        _ => throw new ArgumentException(name)
                    };
                    bool cut = name.StartsWith("-", StringComparison.Ordinal);
                    Add(p, cut ? m_miningProto : s_dumpingProto!,
                        (int)terrain.GetHeight(p).Value.ToFloat() + (cut ? -24 : 24));
                    break;
            }
            // The reference shares captured permissions. Check the actual
            // captured gradient independently before comparing ray traversal.
            float fallback = s_protosDb!.All<TerrainMaterialProto>()
                .Min(m => m.GetApproxSlopeSteepness().ToFloat()) * 0.9f;
            if (rules.FallbackSlope != fallback)
                return $"Coverage {name} unexpected fallback slope {rules.FallbackSlope}";
            if (rules.Slopes.TryGetValue(a, out float captured) && name != "live")
            {
                float global = m_dumpingManager?.ProductsAllowedToDump.OfType<LooseProductProto>()
                    .Where(p => p.TerrainMaterial.HasValue)
                    .Select(p => p.TerrainMaterial.Value.GetApproxSlopeSteepness().ToFloat() * 0.9f)
                    .DefaultIfEmpty(fallback).Min() ?? fallback;
                if (captured != global)
                    return $"Coverage {name} expected global slope {global}, got {captured}";
            }
            string prefix = $"Coverage {name} owned={owned} other={unowned} {rules}";
            var reference = new CoverageReference(terrain);
            foreach (var cell in inputs.Values)
                reference.Trace(cell, inputs, rules);
            int distance = AutoTerrainDesignationsMod.AccessCandidateRayMaxDistance;
            int buffer = AutoTerrainDesignationsMod.AccessRayEndBuffer;
            try
            {
                foreach (bool longer in new[] { false, true })
                {
                    AutoTerrainDesignationsMod.SetAccessCandidateRayMaxDistance(longer ? 128 : 4);
                    AutoTerrainDesignationsMod.SetAccessRayEndBuffer(longer ? 16 : 0);
                    if (!TryPrepareDisturbanceProjection(inputs, rules, null, out var job, out var output, out string error))
                        return prefix + " " + error;
                    while (job.MoveNext()) { }
                    if (!string.IsNullOrEmpty(output.FailureReason)) return prefix + " " + output.FailureReason;
                    string? difference = reference.Difference(output.Disturbance!);
                    if (difference != null)
                        return $"{prefix} long={longer} mismatch={difference}";
                }
                return $"{prefix} matched=both {reference}";
            }
            finally
            {
                AutoTerrainDesignationsMod.SetAccessCandidateRayMaxDistance(distance);
                AutoTerrainDesignationsMod.SetAccessRayEndBuffer(buffer);
            }
        }
    }

    // Independent traversal for the lab. Read the entire map once. A row or
    // column whose highest point is below even the shallowest cut cannot
    // contain work. No designation rectangle or production block bounds.
    private sealed class CoverageReference
    {
        private readonly TerrainManager m_terrain;
        private readonly float[] m_ground, m_rows, m_columns;
        private readonly Dictionary<Tile2i, AccessTerrainColumn> m_layers = new();
        private readonly Dictionary<Tile2i, float> m_cuts = new(), m_fills = new();
        private readonly HashSet<string> m_materials = new();
        private readonly float m_minSlope;
        private int m_cutReach, m_fillReach;

        public CoverageReference(TerrainManager terrain)
        {
            m_terrain = terrain;
            m_minSlope = s_protosDb!.All<TerrainMaterialProto>().Min(GetCutMaterialSlope);
            m_rows = Enumerable.Repeat(float.MinValue, terrain.TerrainSize.Y).ToArray();
            m_columns = Enumerable.Repeat(float.MinValue, terrain.TerrainSize.X).ToArray();
            var data = terrain.HeightsData;
            m_ground = new float[m_rows.Length * m_columns.Length];
            for (int y = 0, i = 0; y < m_rows.Length; y++)
            for (int x = 0; x < m_columns.Length; x++, i++)
            {
                float h = m_ground[i] = data[i].Value.ToFloat();
                m_rows[y] = Math.Max(m_rows[y], h);
                m_columns[x] = Math.Max(m_columns[x], h);
            }
        }

        private float Ground(Tile2i p) => m_ground[p.Y * m_columns.Length + p.X];

        private float Rise(Tile2i p, float h, float distance)
        {
            if (h > Ground(p) + 0.0001f) return h + distance * m_minSlope;
            if (!m_layers.TryGetValue(p, out var layers))
                m_layers[p] = layers = CaptureAccessTerrainColumn(m_terrain, p);
            if (layers.TryGetNormalSlopeAt(h, out _, out string id)) m_materials.Add(id);
            return layers.AdvanceCutMarker(h, distance, m_minSlope);
        }

        public void Trace(TerrainDesignation cell, Dictionary<Tile2i, TerrainDesignation> inputs,
            DumpingRulesSnapshot rules)
        {
            if (cell.IsFulfilled) return;
            var d = cell.Data;
            var o = d.OriginTile;
            Tile2i At(int x, int y) => o + new RelTile2i(x, y);
            bool west = !inputs.ContainsKey(At(-4, 0)), east = !inputs.ContainsKey(At(4, 0));
            bool north = !inputs.ContainsKey(At(0, -4)), south = !inputs.ContainsKey(At(0, 4));
            int nw = d.OriginTargetHeight.Value, ne = d.PlusXTargetHeight.Value;
            int sw = d.PlusYTargetHeight.Value, se = d.PlusXyTargetHeight.Value;
            void Side(int sx, int sy, int start, int end)
            {
                for (int lane = 0; lane < 4; lane++)
                    Ray(At(sx == 0 ? lane : sx > 0 ? 4 : 0, sy == 0 ? lane : sy > 0 ? 4 : 0),
                        sx, sy, (start * (4 - lane) + end * lane) / 4f);
            }
            if (west) Side(-1, 0, nw, sw);
            if (east) Side(1, 0, ne, se);
            if (north) Side(0, -1, nw, ne);
            if (south) Side(0, 1, sw, se);
            if (west && north) Ray(o, -1, -1, nw);
            if (east && north) Ray(At(4, 0), 1, -1, ne);
            if (east && south) Ray(At(4, 4), 1, 1, se);
            if (west && south) Ray(At(0, 4), -1, 1, sw);

            void Ray(Tile2i p, int sx, int sy, float target)
            {
                if (!m_terrain.IsValidCoord(p)) return;
                float delta = target - Ground(p);
                bool fill = delta > 0;
                if (Math.Abs(delta) <= 0.0001f || (fill ? cell.Prototype == s_miningProto : cell.Prototype == s_dumpingProto))
                    return;
                float slope = fill ? rules.Slopes[o] : 0f;
                var work = fill ? m_fills : m_cuts;
                bool Record(Tile2i tile, float h, int distance)
                {
                    float prior = Ground(tile);
                    if (work.TryGetValue(tile, out float other))
                        prior = fill ? Math.Max(prior, other) : Math.Min(prior, other);
                    if (fill ? h <= prior : h >= prior) return false;
                    work[tile] = h;
                    if (fill) m_fillReach = Math.Max(m_fillReach, distance);
                    else m_cutReach = Math.Max(m_cutReach, distance);
                    return true;
                }
                var first = p + new RelTile2i(Math.Min(0, sx), Math.Min(0, sy));
                if (sx == 0 || sy == 0)
                {
                    float h = target;
                    var q = first;
                    for (int step = 1; m_terrain.IsValidCoord(q); step++, q += new RelTile2i(sx, sy))
                    {
                        h = fill ? target - step * slope : Rise(q, h, 1f);
                        if (!Record(q, h, step) && (fill || h >= 1 || Ground(q) <= h)) break;
                    }
                    return;
                }

                int Extent(float[] peaks, int start, int sign)
                {
                    int steps = sign < 0 ? start + 1 : peaks.Length - start;
                    if (!fill)
                        while (steps > 0 && peaks[start + (steps - 1) * sign] < target + (steps - 2) * m_minSlope)
                            steps--;
                    return steps;
                }
                int width = Extent(m_columns, first.X, sx), height = Extent(m_rows, first.Y, sy);
                // Propagate only along a continuous prefix of the corner path.
                var previous = new float[width + 1];
                var current = new float[width + 1];
                for (int y = 1; y <= height; y++)
                {
                    bool any = false;
                    for (int x = 1; x <= width; x++)
                    {
                        var q = first + new RelTile2i((x - 1) * sx, (y - 1) * sy);
                        float from = x == 1 && y == 1 ? target : y == 1 ? current[x - 1] : previous[Math.Max(1, x - 1)];
                        if (float.IsNaN(from)) { current[x] = float.NaN; continue; }
                        float distance = Math.Max(x, y) + 0.41421356f * Math.Min(x, y);
                        float h = !fill
                            ? Rise(q, from, x == 1 ^ y == 1 ? 1f : 1.41421356f)
                            : target - distance * slope;
                        bool active = Record(q, h, Math.Max(x, y));
                        bool continues = fill ? active : Ground(q) > h;
                        current[x] = continues ? h : float.NaN;
                        any |= continues;
                    }
                    if (!any) break;
                    (previous, current) = (current, previous);
                }
            }
        }

        public string? Difference(ProjectedDesignationDisturbance actual)
        {
            string? Compare(string kind, Dictionary<Tile2i, float> expected, Dictionary<Tile2i, float> observed)
            {
                foreach (var p in expected)
                    if (!observed.TryGetValue(p.Key, out float h) || Math.Abs(p.Value - h) > 0.0001f)
                        return $"{kind}@{p.Key} expected={p.Value} actual={(observed.ContainsKey(p.Key) ? h.ToString() : "missing")}";
                foreach (var p in observed)
                    if (!expected.ContainsKey(p.Key)) return $"extra {kind}@{p.Key}";
                return null;
            }
            return Compare("cut", m_cuts, actual.CutSupportCeilings)
                ?? Compare("fill", m_fills, actual.FillSurfaceFloors);
        }

        public override string ToString() =>
            $"cuts={m_cuts.Count} fills={m_fills.Count} conflicts={OpposingWorkTiles(m_cuts, m_fills).Count}"
            + $" reach={m_cutReach}/{m_fillReach} materials={m_materials.Count} oceanFill={m_fills.Keys.Count(p => m_terrain.IsOcean(p))}";
    }
}
