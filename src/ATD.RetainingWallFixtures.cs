// Copyright (c) 2026 Kayser. Licensed under the MIT License.
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using AutoTerrainDesignations.Access;
using Mafi;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Terrain.Physics;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Exercise the real sliced projector offline. Only the terrain buffers,
    // physics reporter and designation data are needed, no world or render loop.
    private static bool ValidateRetainingWalls(out string failure)
    {
        const int size = 32;
        const ushort mask = 1 << 10;
        static bool SameSurface(Dictionary<Tile2i, float> a, Dictionary<Tile2i, float> b)
            => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out float value) && p.Value == value);
        static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
        var terrain = Blank<TerrainManager>();
        terrain.TerrainWidth = terrain.TerrainHeight = size;
        terrain.m_data = new TerrainManager.TerrainData(size, size);
        var physics = Blank<TerrainPhysicsSimulator>();
        physics.m_disabledPhysicsReporter = new TileFlagReporter("fixture", terrain, mask, false);
        typeof(TerrainManager).GetField("m_physicsSimulator",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(terrain, physics);
        var origin = new Tile2i(12, 12);
        var max = new Tile2i(size - 1, size - 1);
        var heights = new Dictionary<Tile2i, float>();
        var columns = new Dictionary<Tile2i, AccessTerrainColumn>();
        var bank = new AccessTerrainColumn(new[] { new AccessTerrainLayer(10, 0, 0.5f, "bank") });
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var tile = new Tile2i(x, y);
            heights.Add(tile, 10);
            columns.Add(tile, bank);
            terrain.m_data.Heights[y * size + x] = new HeightTilesF(10);
        }

        // A flat Leveling profile on uniform terrain drives exactly one
        // operation. A wall two steps out must stop both lanes and corners.
        var proto = Blank<TerrainDesignationProto>();
        foreach (bool fill in new[] { false, true })
        foreach (bool vertical in new[] { false, true })
        foreach (int side in new[] { -1, 1 })
        {
            var layout = new Dictionary<Tile2i, TerrainDesignation>
            {
                [origin] = new TerrainDesignation(proto, BuildFlatLevelDesignationData(origin, fill ? 14 : 6))
            };
            var bounds = new DisturbanceCutBounds(terrain.TerrainSize);
            ProjectionHistory? history = null;
            Dictionary<Tile2i, float> Run()
            {
                var pass = new ProjectionPass(layout, history, bounds, refreshTerrain: true);
                var output = new ProjectedDesignationBuildResult();
                var job = BuildProjectedDesignationDisturbedTilesSliced(layout, terrain, heights, columns,
                    Tile2i.Zero, max, Tile2i.Zero, max, 0.5f, 0.5f, 0, output, null, worldHazards: true,
                    projectionPass: pass);
                while (job.MoveNext()) { }
                history = pass.Next;
                return fill ? output.Disturbance!.FillSurfaceFloors : output.Disturbance!.CutSupportCeilings;
            }
            int boundary = side > 0 ? 16 : 12;
            int wall = side > 0 ? 17 : 10;
            Tile2i At(int across, int along) => vertical ? new Tile2i(across, along) : new Tile2i(along, across);
            void Set(Tile2i t, ushort flags)
            {
                int index = t.Y * size + t.X;
                ushort previous = terrain.m_data.Flags[index];
                terrain.m_data.Flags[index] = flags;
                if (((previous ^ flags) & mask) != 0)
                    bounds.InvalidateVertex(new Tile2iAndIndex((ushort)t.X, (ushort)t.Y, index));
            }
            void Line(int across, ushort flags, int length = size)
            {
                for (int i = 0; i < length; i++) Set(At(across, i), flags);
            }
            bool Reaches(Tile2i t, int line) => ((vertical ? t.X : t.Y) - line) * side >= 0;
            var open = Run();
            Line(wall, mask);
            var held = Run();
            Set(At(wall, 13), 0);
            var gap = Run();
            // A second tier behind the opening stops just the exposed lane.
            // Change only physics flags, keeping the terrain and history intact.
            Line(wall + side, mask);
            var tiered = Run();
            Line(wall + side, 0);
            var reopened = Run();
            Set(At(wall, 13), mask);
            var resealed = Run();
            if (!tiered.ContainsKey(At(wall, 13)) || tiered.Keys.Any(t => Reaches(t, wall + side))
                || !SameSurface(gap, reopened) || !SameSurface(held, resealed))
            {
                failure = $"Stale or leaking tiered wall: fill={fill}, vertical={vertical}, side={side}, "
                    + $"tiered={tiered.Count}, reopened={reopened.Count}/{gap.Count}, resealed={resealed.Count}/{held.Count}.";
                return false;
            }
            Line(wall, 0);
            Line(wall, mask, length: 16);
            var end = Run();
            Line(wall, mask >> 1);
            var removed = Run();
            Line(wall, 0);
            Line(boundary, mask);
            var flush = Run();
            Line(boundary, 0);
            if (!open.ContainsKey(At(wall + side, 17)) || !held.ContainsKey(At(wall - side, 13))
                || held.Keys.Any(t => Reaches(t, wall)) || !gap.ContainsKey(At(wall + side, 13))
                || gap.ContainsKey(At(wall + side, 14)) || !end.ContainsKey(At(wall + side, 17))
                || end.ContainsKey(At(wall + side, 14)) || !SameSurface(removed, open)
                || flush.Keys.Any(t => Reaches(t, boundary)))
            {
                failure = $"Retaining wall leaked or sealed a gap: fill={fill}, vertical={vertical}, side={side}, "
                    + $"open={open.Count}, held={held.Count}, gap={gap.Count}, end={end.Count}, "
                    + $"removed={removed.Count}, flush={flush.Count}.";
                return false;
            }
        }
        failure = string.Empty;
        return true;
    }
}
