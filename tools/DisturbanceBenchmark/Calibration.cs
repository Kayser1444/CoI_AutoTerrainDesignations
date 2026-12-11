// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Core.Console;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;

namespace AutoTerrainDesignations;

// Explicit test build only. This command deposits real material. Never save.
[GlobalDependency(RegistrationMode.AsSelf, false, false)]
public sealed class CalibrationLab
{
    [ConsoleCommand(true, true, "Unsaved Golden Peak test only. Run one batch per fresh load.", "atd_fill_calibration")]
    private string Run(int batch, string confirmation) =>
        AutoDepthDesignation.CalibrateFill(batch, confirmation);
}

public static partial class AutoDepthDesignation
{
    internal static string CalibrateFill(int batch, string confirmation) =>
        s_miningHazardOverlay?.CalibrateFill(batch, confirmation) ?? "No world loaded.";

    private sealed partial class MiningHazardOverlayRuntime
    {
        private bool m_calibrated;

        public string CalibrateFill(int batch, string confirmation)
        {
            var t = m_manager.TerrainManager;
            var shore = new Tile2i(348, 244);
            float Height(Tile2i p) => t.GetHeight(p).Value.ToFloat();
            bool tall = batch >= 10 && batch < 20;
            if (m_calibrated || confirmation != "discard" || batch < 0 || (!tall && batch >= 8) ||
                t.TerrainSize.X != 3840 || t.TerrainSize.Y != 2560 || Height(shore) != 14 ||
                m_manager.GetDesignationAt(shore).HasValue)
                return "Calibration refused";
            m_calibrated = true;
            var names = new[] { "Landfill", "Dirt", "RockDisrupted", "Slag", "SandDisrupted" };
            var materials = names.Select(name => s_protosDb!.All<TerrainMaterialProto>()
                .Single(x => x.Id.ToString() == name + "_Terrain")).ToArray();
            void Settle()
            {
                t.StabilizeTerrainPhysics();
                if (t.IsProcessingPhysics) throw new InvalidOperationException("Unsettled terrain");
            }
            Settle();
            var sites = new List<Tile2i> { shore };
            if (tall)
            {
                // Largest level square ending at each sample. Use the same
                // natural pad on every reload and leave its physics intact.
                var heights = t.HeightsData;
                int width = t.TerrainSize.X;
                var run = new int[width];
                int best = 0;
                Tile2i center = default;
                for (int y = 1; y < t.TerrainSize.Y; y++)
                {
                    int diagonal = 0;
                    for (int x = 1; x < width; x++)
                    {
                        int up = run[x], i = y * width + x;
                        var h = heights[i];
                        run[x] = h == heights[i-1] && h == heights[i-width] && h == heights[i-width-1]
                            ? 1 + Math.Min(diagonal, Math.Min(up, run[x-1])) : 0;
                        diagonal = up;
                        if (run[x] <= best || h.Value.ToFloat() < 2 || h.Value.ToFloat() > 25 ||
                            h.Value.ToFloat() != (int)h.Value.ToFloat()) continue;
                        var candidate = new Tile2i((x - run[x]/2 - 2) & ~3, (y - run[x]/2 - 2) & ~3);
                        if (Math.Max(Math.Abs(candidate.X-shore.X),Math.Abs(candidate.Y-shore.Y)) < 300 ||
                            m_manager.GetDesignationAt(candidate).HasValue) continue;
                        best = run[x];
                        center = candidate;
                    }
                }
                LogInfo($"Tall pad {center} span={best}");
                if (best < 148) throw new InvalidOperationException("Insufficient plateau");
                sites.Add(center);
            }
            // Leave enough space for each pile and require an undisturbed plateau.
            for (int y = 48; !tall && y < 2512 && sites.Count < 5; y += 12)
            for (int x = 48; x < 3792 && sites.Count < 5; x += 12)
            {
                var a = new Tile2i(x, y);
                if (Height(a) < 2 || Height(a) > 25 || Height(a) != (int)Height(a) ||
                    sites.Any(p => Math.Max(Math.Abs(p.X-x),Math.Abs(p.Y-y)) < 192)) continue;
                bool flat = true;
                for (int j = -20; j <= 24 && flat; j++)
                for (int i = -20; i <= 24; i++)
                {
                    var q = new Tile2i(x+i,y+j);
                    if (Height(q) != Height(a) || ((i%4 == 0 && j%4 == 0) && m_manager.GetDesignationAt(q).HasValue))
                    { flat = false; break; }
                }
                if (flat) sites.Add(a);
            }
            LogInfo($"CalSites {batch} {string.Join(" ", sites)}");
            for (int site = 0; site < sites.Count; site++)
            {
                var a = sites[site];
                if (tall && site == 0 && batch % 5 != 0) continue;
                var mat = materials[tall ? (batch+4)%5 : (batch + Math.Max(0,site-1)) % 4];
                int ground = (int)Height(a);
                var loose = mat.DisruptedMaterialProto.ValueOr(mat);
                float low = loose.MinCollapseHeightDiff.Value.ToFloat();
                float high = loose.MaxCollapseHeightDiff.Value.ToFloat();
                float own = GetDumpMaterialSlope(mat);
                bool Source(Tile2i p) => p.X >= a.X && p.X <= a.X+4 && p.Y >= a.Y && p.Y <= a.Y+4;
                int Distance(Tile2i p) => Math.Max(Math.Abs(p.X-a.X-2), Math.Abs(p.Y-a.Y-2));
                int radius = site == 0 ? 190 : tall ? 68 : 44;
                var before = new Dictionary<Tile2i,float>();
                var ocean = new HashSet<Tile2i>();
                for (int y = a.Y+2-radius; y <= a.Y+2+radius; y++)
                for (int x = a.X+2-radius; x <= a.X+2+radius; x++)
                {
                    var p = new Tile2i(x,y);
                    if (Source(p)) continue;
                    before.Add(p,Height(p));
                    if (t.IsOcean(p)) ocean.Add(p);
                }

                // Freeze every prediction against the original surface, before deposition.
                int[] rises = tall && site == 1 ? new[] {2,4,6,8,12,16,24,32}
                    : site == 0 && batch < 4 ? new[] {4,6,8} : new[] {2,4,6,8};
                if (tall && site == 1 && before.Values.Any(v => v != ground))
                    throw new InvalidOperationException("Uneven pad");
                var forecasts = new Dictionary<int,List<(string,HashSet<Tile2i>,int)>>();
                foreach (int rise in rises)
                {
                    var d = new TerrainDesignation(s_dumpingProto!,BuildFlatLevelDesignationData(a,ground+rise));
                    var rules = new DumpingRulesSnapshot(m_dumpingManager);
                    if (!rules.Include(d)) throw new InvalidOperationException("Excluded source");
                    var input = new Dictionary<Tile2i,TerrainDesignation>{{a,d}};
                    var choices = new Dictionary<string,float> { ["global"]=rules.Slopes[a], ["own"]=own };
                    if (tall)
                    {
                        choices.Remove("global");
                        float midpoint = (low + high) / 2f;
                        choices.Add("raw", midpoint);
                        for (int k = 75; k <= 125; k += 5)
                            choices.Add("m"+k, midpoint * (2f/3f) * k / 100f);
                    }
                    else
                        for (int k = 10; k <= 32; k++)
                            choices.Add("x"+k, own*k/10f);
                    var list = forecasts[rise] = new List<(string,HashSet<Tile2i>,int)>();
                    foreach (var choice in choices)
                    {
                        rules.Slopes[a] = choice.Value;
                        if (!TryPrepareDisturbanceProjection(input,rules,null,out var job,out var output,out var err))
                            throw new InvalidOperationException(err);
                        while (job.MoveNext()) { }
                        if (!string.IsNullOrEmpty(output.FailureReason)) throw new InvalidOperationException(output.FailureReason);
                        var keys = output.Disturbance!.FillSurfaceFloors.Keys;
                        var outside = new HashSet<Tile2i>(keys.Where(p => !Source(p)));
                        if ((!tall || site == 0) && outside.Any(p => Distance(p) >= radius))
                            throw new InvalidOperationException("Forecast outside window");
                        list.Add((choice.Key,outside,keys.Count));
                    }
                }
                float total = 0;
                foreach (int rise in rises)
                {
                    int pass = 0;
                    for (; pass < 40000; pass++)
                    {
                        bool any = false;
                        for (int i = 0; i < 25; i++)
                        {
                            int index = (tall ? batch >= 15 : batch >= 4) ? 24-i : i;
                            var p = t.ExtendTileIndex(a.X+index%5,a.Y+index/5);
                            var unused = t.DumpMaterialUpToHeight(p,new TerrainMaterialThicknessSlim(mat,ThicknessTilesF.One),
                                new HeightTilesF(ground+rise));
                            float placed = 1f-unused.Value.ToFloat();
                            total += placed;
                            any |= placed > 0;
                        }
                        if (!any) break;
                        Settle();
                    }
                    if (pass == 40000) throw new InvalidOperationException("No convergence");
                    var actual = before.Keys.Where(p => Height(p)>before[p]).ToArray();
                    int far = actual.Select(Distance).DefaultIfEmpty().Max();
                    if (far >= radius || (!tall && site > 0 && far > 22)) throw new InvalidOperationException("Pile beyond control area");
                    var results = new List<string>();
                    foreach (var (key,mask,raw) in forecasts[rise])
                    {
                        var misses = actual.Where(p => !mask.Contains(p)).ToArray();
                        float maxMiss = misses.Select(p => Height(p)-before[p]).DefaultIfEmpty().Max();
                        results.Add(FormattableString.Invariant($"{key}:{raw}:{mask.Count}:{misses.Length}:{maxMiss:F4}:{mask.Count(ocean.Contains)}"));
                    }
                    if (tall && site == 1)
                    {
                        // Regress mean height on distance on the four cardinal
                        // transects, trimming the flat top and outer toe.
                        var points = new List<(double d, double h)>();
                        for (int d = 1; d <= radius-2; d++)
                        {
                            int r = d+2, x = a.X+2, y = a.Y+2;
                            double h = (Height(new Tile2i(x+r,y))+Height(new Tile2i(x-r,y))+
                                Height(new Tile2i(x,y+r))+Height(new Tile2i(x,y-r)))/4d-ground;
                            if (h >= rise*0.2 && h <= rise*0.8) points.Add((d,h));
                        }
                        double slope = 0;
                        if (points.Count >= 3)
                        {
                            double mean = points.Average(p => p.d);
                            slope = -points.Sum(p => (p.d-mean)*p.h)/points.Sum(p => (p.d-mean)*(p.d-mean));
                        }
                        results.Add(FormattableString.Invariant($"profile:{points.Count}:{slope:F6}"));
                    }
                    string tag = tall ? "TallRow" : "CalRow";
                    LogInfo(FormattableString.Invariant($"{tag} {batch} {site} {a.X} {a.Y} {ground} {mat.Id} {low} {high} {own} {rise} {pass} {total:F3} {actual.Length} {far} {actual.Count(ocean.Contains)} {string.Join(" ",results)}"));
                }
            }
            return $"Calibration done {batch} sites={sites.Count}";
        }
    }
}
