// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Mining;
using AutoTerrainDesignations.Planning;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Terrain;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // This is access work, after the ore plan has been committed. Never give
    // traces extra material credit or change a selected square's depth.
    private static IEnumerator PlanSharedMineAccess(IAreaManagingTower tower, TerrainManager terrain,
        List<List<Tile2i>> clusters, Dict<Tile2i, int> depths, Dict<Tile2i, int> corners,
        List<Tile2i>? placed, ExperimentalAccessSliceControl? control)
    {
        var dm = s_desigManager!;
        var policy = CaptureMiningPolicy(tower);
        int width = policy.CorridorClearance;
        if (width <= 0 || s_miningProto == null) yield break;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        bool YieldDue() => timer.ElapsedMilliseconds >= GetManagedAccesswaySliceBudgetMilliseconds();
        var surfaceOrders = dm.m_surfaceDesignationsManager.Value;
        var surfaces = new Dictionary<Tile2i, int>();
        var levels = new HashSet<int>();
        var patches = new Dictionary<Tile2i, int>();
        var budgets = new Dictionary<int, int>();
        var floor = new HashSet<Tile2i>();
        for (int id = 0; id < clusters.Count; id++)
        {
            var cells = clusters[id];
            bool small = cells.Count <= 2;
            foreach (var p in cells)
            {
                if (YieldDue())
                {
                    yield return null;
                    if (control?.CancellationRequested == true) yield break;
                    timer.Restart();
                }
                var current = dm.GetDesignationAt(p);
                if (!current.HasValue || current.Value.Prototype != s_miningProto
                    || s_farmlandIntent.ContainsKey(p)) continue;
                var profile = ProfileFromDesignation(current.Value);
                int h = profile.Nw2 / 2;
                if (!profile.HasIntegerCorners || profile.Nw2 != profile.Ne2
                    || profile.Nw2 != profile.Se2 || profile.Nw2 != profile.Sw2) continue;
                surfaces[p] = h;
                if (!small) floor.Add(p);
            }
            if (!small || !cells.All(surfaces.ContainsKey)) continue;
            int level = surfaces[cells[0]];
            if (cells.Any(p => surfaces[p] != level || IsClusterOriginReadyAndPathable(tower, p))) continue;
            int rise = cells.Min(p => GetSurfaceHeight(terrain, p.AddXy(2))) - level;
            if (rise <= 0) continue;
            // A standalone approach needs a row per level and a companion
            // beside a lone wide launch. Cap the estimate at two rows.
            budgets[id] = width * Math.Min(2, rise) + Math.Max(0, width - cells.Count);
            foreach (var p in cells) patches[p] = id;
            levels.Add(level);
        }
        if (budgets.Count < 2 || floor.Count == 0) yield break;

        var columns = new Dictionary<Tile2i, CapturedTerrainColumn>();
        var facts = new MiningRequest(Array.Empty<Tile2i>(), Array.Empty<string>(), policy,
            new Tile2i(terrain.TerrainSize.X, terrain.TerrainSize.Y), columns, s_buildingOccupiedTiles);
        foreach (int h in levels.OrderBy(v => v))
        {
            var targets = patches.Where(kv => surfaces[kv.Key] == h).ToDictionary(kv => kv.Key, kv => kv.Value);
            var costs = targets.Values.Distinct().ToDictionary(id => id, id => budgets[id]);
            if (costs.Count < 2) continue;
            var seeds = new HashSet<Tile2i>(floor.Where(p => surfaces[p] == h));
            foreach (var branch in SharedMineCorridors.Plan(width, seeds, targets, costs, p => CanCut(p, h), YieldDue))
            {
                if (branch == null)
                {
                    yield return null;
                    if (control?.CancellationRequested == true) yield break;
                    timer.Restart();
                    continue;
                }
                if (control?.CancellationRequested == true) yield break;
                // Recheck the live floor and every proposed cut together
                // before changing the world. The search can span frames.
                columns.Clear();
                if (branch.Anchors.Any(a => !StillFlat(a, h))) continue;
                if (branch.Cuts.Any(p => !CanCut(p, h))) continue;
                var made = new List<Tile2i>();
                foreach (var p in branch.Cuts.OrderBy(p => p.Y).ThenBy(p => p.X))
                {
                    if (dm.GetDesignationAt(p).HasValue
                        || !dm.AddOrReplaceDesignation(s_miningProto, BuildFlatLevelDesignationData(p, h))) break;
                    RegisterGeneratedDesignationOrigin(tower, p);
                    s_designationOriginsInArea.Add(p);
                    made.Add(p);
                }
                if (made.Count != branch.Cuts.Count)
                {
                    RollBackExperimentalDesignations(made, tower, s_miningProto, null);
                    continue;
                }
                foreach (var p in made)
                {
                    depths[p] = h;
                    corners[p] = corners[p.AddX(4)] = corners[p.AddY(4)] = corners[p.AddXy(4)] = h;
                }
                placed?.AddRange(made);
                RegisterGeneratedAccesswayOrigins(tower, made);
                LogExperimentalAccessDebug($"[ATD Shared Access] height={h} patches={branch.Served.Count} "
                    + $"added={made.Count} budget={branch.Budget} origins=[{string.Join(",", made)}]");
            }
        }

        bool StillFlat(Tile2i anchor, int h)
        {
            for (int y = 0; y < width; y++)
            for (int x = 0; x < width; x++)
            {
                var p = anchor + new RelTile2i(x * 4, y * 4);
                if (!surfaces.ContainsKey(p)) continue;
                var d = dm.GetDesignationAt(p);
                if (!d.HasValue || d.Value.Prototype != s_miningProto) return false;
                var profile = ProfileFromDesignation(d.Value);
                if (profile.Nw2 != h * 2 || profile.Ne2 != h * 2 || profile.Sw2 != h * 2 || profile.Se2 != h * 2)
                    return false;
            }
            return true;
        }

        void Capture(Tile2i t)
        {
            if (!columns.ContainsKey(t)) columns[t] = CapturePlanningTerrainColumn(terrain, t);
        }

        bool CanCut(Tile2i p, int h)
        {
            if (!IsDesignatableTileFullyInsideArea(tower.Area, p) || dm.GetDesignationAt(p).HasValue
                || surfaceOrders.GetDesignationAt(p).HasValue
                || s_farmlandIntent.ContainsKey(p) || (policy.MinElevation.HasValue && h < policy.MinElevation.Value))
                return false;
            // Reject incompatible corners, even where an external order was
            // excluded from the list of sources. Never modify that order.
            for (int dy = -4; dy <= 4; dy += 4)
            for (int dx = -4; dx <= 4; dx += 4)
            {
                var q = p + new RelTile2i(dx, dy);
                if (!facts.IsValid(q)) continue;
                var neighbor = dm.GetDesignationAt(q);
                if (!neighbor.HasValue) continue;
                if (!surfaces.ContainsKey(q) && !depths.ContainsKey(q)) return false;
                var profile = ProfileFromDesignation(neighbor.Value);
                for (int y = Math.Max(0, -dy); y <= Math.Min(4, 4 - dy); y += 4)
                for (int x = Math.Max(0, -dx); x <= Math.Min(4, 4 - dx); x += 4)
                    if (profile.GetHeight2NumeratorAt(x, y) != 32 * h) return false;
            }
            // Flat mining only. Reject fills and deep shortcuts through banks.
            for (int y = 0; y <= 4; y++)
            for (int x = 0; x <= 4; x++)
            {
                var t = p + new RelTile2i(x, y);
                if (!facts.IsValid(t) || facts.BuildingAt(t)) return false;
                Capture(t);
                var column = columns[t];
                if (column.SurfaceHeight < h || column.SurfaceHeight > h + 2
                    || (column.TryGetBedrockTop(out float top) && top > h)) return false;
            }
            // Test every exterior face, conservatively including faces which
            // another new square would hide, with the mining safety policy.
            var cell = new MiningPlan(new Dict<Tile2i, int>(), new Dict<Tile2i, int>(), "SharedAccess");
            cell.Depths[p] = h;
            cell.Corners[p] = cell.Corners[p.AddX(4)] = cell.Corners[p.AddY(4)] = cell.Corners[p.AddXy(4)] = h;
            foreach (var t in MiningSafety.DirectFacts(facts, cell)) Capture(t);
            if (MiningSafety.IsDirectlyProtected(facts, p)) return false;
            var rejected = new List<Tile2i>();
            foreach (var t in MiningSafety.TraceExterior(facts, cell, rejected)) Capture(t);
            return rejected.Count == 0;
        }
    }
}
