// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using Chunk = Mafi.Unity.Terrain.Designation.TerrainDesignationsRenderer.TerrainDesignationsChunk;
using Instance = Mafi.Unity.Terrain.Designation.TerrainDesignationsRenderer.TerrainDesignationsChunk.TerrainDesignationInstanceData;
using Object = UnityEngine.Object;

namespace AutoTerrainDesignations;

internal static class SlopeChevrons
{
    internal static bool Enabled = true;
    private static readonly Dictionary<Chunk, Mesh?> s_meshes = new();
    private static readonly List<Vector3> s_vertices = new();
    private static readonly List<Color32> s_colors = new();
    private static readonly List<int> s_indices = new();
    private static Material? s_material;
    private static bool s_failed;

    internal static void Apply(Harmony harmony)
    {
        // Read the synchronized render snapshot before vanilla consumes its dirty flags.
        harmony.Patch(AccessTools.Method(typeof(Chunk), nameof(Chunk.RenderDesignations)),
            prefix: new HarmonyMethod(typeof(SlopeChevrons), nameof(Draw)));
        harmony.Patch(AccessTools.Method(typeof(Chunk), nameof(Chunk.Dispose)),
            postfix: new HarmonyMethod(typeof(SlopeChevrons), nameof(Release)));
    }

    private static void Draw(Chunk __instance)
    {
        if (!Enabled || s_failed)
        {
            if (s_meshes.Count != 0) ClearMeshes();
            return;
        }
        if (__instance.m_waitForNextSync) return;
        try
        {
            if (!s_meshes.TryGetValue(__instance, out var mesh) ||
                __instance.m_renderingDataNeedsCopyToBuffer || __instance.m_previewsChanged)
                s_meshes[__instance] = mesh = Rebuild(__instance, mesh);
            if (mesh == null) return;

            if (s_material == null)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (shader == null) throw new InvalidOperationException("Missing vertex color shader.");
                s_material = new Material(shader) { name = "ATD uphill arrows", renderQueue = (int)RenderQueue.Overlay };
                s_material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                s_material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                s_material.SetInt("_Cull", (int)CullMode.Off);
                s_material.SetInt("_ZWrite", 0);
                // Planned cuts must remain readable below the current ground surface.
                s_material.SetInt("_ZTest", (int)CompareFunction.Always);
            }
            Graphics.DrawMesh(mesh, Matrix4x4.identity, s_material, Layer.Custom14TerrainOverlays.ToId(),
                null, 0, null, ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
        }
        catch (Exception ex)
        {
            s_failed = true;
            AutoDepthDesignation.s_log.Warning("Uphill arrows disabled for this session. " + ex);
        }
    }

    private static void Collect(Instance[] placed, int count, Dict<int, Instance> previews)
    {
        s_vertices.Clear();
        s_colors.Clear();
        s_indices.Clear();
        for (int i = 0; i < count; i++)
        {
            var cell = placed[i];
            // A flat or rotated preview must also replace the old direction.
            if (previews.Count != 0)
            {
                var tile = new Tile2i((int)cell.Position.x / 2, (int)cell.Position.y / 2);
                if (previews.ContainsKey(DesignationData.GetWithinChunkRelIndex(tile))) continue;
            }
            Append(cell);
        }
        foreach (var preview in previews.Values) Append(preview);
    }

    private static Mesh? Rebuild(Chunk chunk, Mesh? mesh)
    {
        Collect(chunk.m_renderingData, chunk.m_designationsToRenderCount, chunk.m_previews);
        if (s_vertices.Count == 0)
        {
            if (mesh != null) Object.Destroy(mesh);
            return null;
        }
        if (mesh == null)
        {
            mesh = new Mesh { name = "ATD slope chevrons" };
            mesh.MarkDynamic();
        }
        mesh.Clear();
        mesh.SetVertices(s_vertices);
        mesh.SetColors(s_colors);
        mesh.SetTriangles(s_indices, 0);
        return mesh;
    }

    private static void Append(Instance cell)
    {
        if ((cell.PackedData & 0x10u) != 0) return; // Forestry
        // Corner order is origin, +X, +XY, +Y. Compare opposite edge means
        // so single-corner ramps also point uphill along the diagonal.
        Vector4 h = cell.HeightAtCorners;
        Vector2 up = new(h.y + h.z - h.x - h.w, h.w + h.z - h.x - h.y);
        bool saddle = up.sqrMagnitude == 0f;
        if (saddle)
        {
            if (h.x == h.y) return; // Flat
            // Both ends of the high diagonal rise away from the center.
            up = new Vector2(1f, h.x > h.y ? 1f : -1f);
        }
        up.Normalize();
        Vector2 across = new(-up.y, up.x);

        // One 4x4 designation spans eight Unity units. Leave the height label
        // and the edge warning strokes clear on both ends of the slope.
        Chevron(3.54f);
        if (saddle)
        {
            up = -up;
            across = -across;
        }
        Chevron(saddle ? 3.54f : -2.44f);

        void Chevron(float tip)
        {
            int first = s_vertices.Count;
            Strip(tip, new Color32(255, 249, 218, 112));
            Strip(tip - 0.26f, new Color32(255, 249, 218, 112));
            Connect(first);
            Strip(tip - 0.26f, new Color32(32, 24, 12, 86));
            Strip(tip - 0.37f, new Color32(32, 24, 12, 86));
            Connect(first + 6);
        }

        void Strip(float tip, Color32 color)
        {
            Vertex(up * (tip - 0.78f) - across * 1.48f, color);
            Vertex(up * tip, color);
            Vertex(up * (tip - 0.78f) + across * 1.48f, color);
        }

        void Vertex(Vector2 offset, Color32 color)
        {
            float x = offset.x + 4f, y = offset.y + 4f;
            float z = Mathf.Lerp(Mathf.Lerp(h.x, h.y, x / 8f), Mathf.Lerp(h.w, h.z, x / 8f), y / 8f);
            s_vertices.Add(new Vector3(cell.Position.x + x, z + 0.04f, cell.Position.y + y));
            s_colors.Add(color);
        }
    }

    private static void Connect(int first)
    {
        for (int i = first; i < first + 2; i++)
        {
            s_indices.Add(i);
            s_indices.Add(i + 1);
            s_indices.Add(i + 3);
            s_indices.Add(i + 3);
            s_indices.Add(i + 1);
            s_indices.Add(i + 4);
        }
    }

    private static void Release(Chunk __instance)
    {
        if (s_meshes.TryGetValue(__instance, out var mesh) && mesh != null) Object.Destroy(mesh);
        s_meshes.Remove(__instance);
    }

    private static void ClearMeshes()
    {
        foreach (var mesh in s_meshes.Values)
            if (mesh != null) Object.Destroy(mesh);
        s_meshes.Clear();
    }

    internal static void Reset()
    {
        ClearMeshes();
        if (s_material != null) Object.Destroy(s_material);
        s_material = null;
        s_failed = false;
    }
}
