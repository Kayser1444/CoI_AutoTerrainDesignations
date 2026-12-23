// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Mafi;
using Mafi.Collections.ReadonlyCollections;
using Mafi.Core;
using Mafi.Core.GameLoop;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Unity;
using Mafi.Unity.Terrain.Designation;
using AutoTerrainDesignations.Access;
using UnityEngine;
using UnityEngine.Rendering;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        private static MiningHazardOverlayRuntime? s_miningHazardOverlay;
        private static MiningHazardOverlayRuntime? s_miningBaseline;
        private enum OverlayMode { Settings, Inspect, Baseline }
        private static OverlayMode s_overlayMode;
        private static bool s_refreshDisturbedTerrain = true;

        internal static string SetTerrainRefresh(string action)
        {
            switch (action.ToLowerInvariant())
            {
                case "on": s_refreshDisturbedTerrain = true; break;
                case "off":
                    s_refreshDisturbedTerrain = false;
                    s_miningHazardOverlay?.FreezeTerrainRefresh();
                    break;
                case "status": break;
                default: return "[ATD] Use on, off or status.";
            }
            return $"[ATD] Automatic terrain refresh {(s_refreshDisturbedTerrain ? "on" : "off")}.";
        }

        private static ITerrainDumpingManager? s_accessDumpingManager;

        internal static void InitializeMiningHazardOverlay(
            IGameLoopEvents gameLoopEvents,
            TerrainDesignationsRenderer? terrainDesignationsRenderer,
            ITerrainDumpingManager? dumpingManager)
        {
            StopMiningHazardOverlay();
            s_accessDumpingManager = dumpingManager;
            if (terrainDesignationsRenderer == null || s_desigManager == null || s_miningProto == null)
            {
                s_log.Warning("Mining hazard overlay requires the designation manager, renderer and Mining prototype.");
                return;
            }

            try
            {
                s_miningHazardOverlay = new MiningHazardOverlayRuntime(
                    gameLoopEvents,
                    s_desigManager, s_miningProto,
                    () => terrainDesignationsRenderer.IsActive, dumpingManager, combined: true);
                s_miningBaseline = new MiningHazardOverlayRuntime(
                    gameLoopEvents, s_desigManager, s_miningProto,
                    () => terrainDesignationsRenderer.IsActive, dumpingManager, combined: false);
                LogInfo("Mining hazard overlay renderer initialized with the Standard shader.");
            }
            catch (Exception exception)
            {
                StopMiningHazardOverlay();
                s_log.Warning(
                    "Mining hazard overlay renderer could not be initialized: "
                    + exception.Message);
            }
        }

        private static void StopMiningHazardOverlay()
        {
            s_accessDumpingManager = null;
            s_miningHazardOverlay?.Dispose();
            s_miningHazardOverlay = null;
            s_miningBaseline?.Dispose();
            s_miningBaseline = null;
            s_overlayMode = OverlayMode.Settings;
            s_refreshDisturbedTerrain = true;
            s_measureDisturbance = false;
        }

        private const int MarkerProjectionBudgetMs = 15;

        private static bool TryPrepareDisturbanceProjection(
            Dictionary<Tile2i, TerrainDesignation> designations,
            DumpingRulesSnapshot? rules,
            DisturbanceTiming? timing,
            out IEnumerator projectionRoutine,
            out ProjectedDesignationBuildResult projectionResult,
            out string failureReason,
            ProjectionPass? projectionPass = null, bool oreForecast = false)
        {
            projectionRoutine = new List<object>().GetEnumerator();
            projectionResult = new ProjectedDesignationBuildResult();
            failureReason = string.Empty;
            TerrainDesignationsManager? designationManager = s_desigManager;
            TerrainDesignationProto? miningProto = s_miningProto;
            if (designationManager == null || miningProto == null)
            {
                failureReason = "MiningDesignationsUnavailable";
                return false;
            }

            if (designations.Count == 0)
            {
                projectionResult.Disturbance =
                    new ProjectedDesignationDisturbance();
                return true;
            }

            TerrainManager terrain = designationManager.TerrainManager;
            var mapMax = new Tile2i(terrain.TerrainSize.X - 1, terrain.TerrainSize.Y - 1);
            Tile2i relevantMin = Tile2i.Zero, relevantMax = mapMax;
            if (rules == null && !oreForecast)
            {
                // Preserve the Mining-only comparison view. The combined view
                // bounds individual corners independently of distant edits.
                int margin = AutoTerrainDesignationsMod.AccessCandidateRayMaxDistance
                    + AutoTerrainDesignationsMod.AccessRayEndBuffer;
                relevantMin = new Tile2i(
                    Math.Max(0, designations.Keys.Min(o => o.X) - margin),
                    Math.Max(0, designations.Keys.Min(o => o.Y) - margin));
                relevantMax = new Tile2i(
                    Math.Min(mapMax.X, designations.Keys.Max(o => o.X + 4) + margin),
                    Math.Min(mapMax.Y, designations.Keys.Max(o => o.Y + 4) + margin));
            }

            float fallbackMiningSlope = float.MaxValue;
            if (s_protosDb != null)
            {
                foreach (TerrainMaterialProto material in s_protosDb.All<TerrainMaterialProto>())
                    fallbackMiningSlope = Math.Min(
                        fallbackMiningSlope,
                        GetCutMaterialSlope(material));
            }
            if (fallbackMiningSlope == float.MaxValue)
                fallbackMiningSlope = 0.5f;

            var sliceControl = new ExperimentalAccessSliceControl
            {
                // Preserve the Mining-only comparison cadence.
                SliceBudgetMilliseconds = oreForecast ? 2 : rules == null ? 30 : MarkerProjectionBudgetMs,
            };
#if ATD_DISTURBANCE_LAB
            if (rules != null && s_miningHazardOverlay != null)
                sliceControl.SliceBudgetMilliseconds = s_miningHazardOverlay.LabBudget;
#endif
            projectionRoutine = BuildProjectedDesignationDisturbedTilesSliced(
                designations,
                terrain,
                new Dictionary<Tile2i, float>(),
                new Dictionary<Tile2i, AccessTerrainColumn>(),
                relevantMin,
                relevantMax,
                Tile2i.Zero,
                mapMax,
                dumpingMaterialSlope: rules?.FallbackSlope ?? fallbackMiningSlope,
                fallbackMiningSlope: fallbackMiningSlope,
                vehicleDisturbanceRadius: 0,
                projectionResult,
                sliceControl, rules?.Slopes, worldHazards: oreForecast || rules != null, timing: timing,
                projectionPass: projectionPass, oreForecast: oreForecast);
            return true;
        }

        private sealed partial class MiningHazardOverlayRuntime : IDisposable
        {
            private const int ChunkSize = 64;
            private const float SurfaceOffsetTiles = 0.025f;
            private const int ChunkGroupingYieldInterval = 2048;
            private const int MarkerMeshBudgetMs = 3;
            private const int TerrainRefreshIntervalSeconds = 3;
            private const float FencePointRadiusWorld = 0.40f;
            private const float FencePointLiftTiles = 0.18f;
            private static readonly Vector3[] FencePointDirections =
                { Vector3.up, Vector3.right, Vector3.forward, Vector3.left, Vector3.back, Vector3.down };

            // A view owns every generated mesh from allocation onward. Its root
            // stays inactive during construction, including across render yields.
            private sealed class View : IDisposable
            {
                private readonly GameObject m_root;
                private readonly List<Mesh> m_meshes = new List<Mesh>();
                private readonly List<MeshRenderer> m_renderers = new();
                private readonly Dictionary<Vector2Int, FenceLodChunk> m_fenceChunks = new();
                private Material? m_material;
                private int m_owners = 1;

                // Unchanged geometry may belong to a staged and a published
                // display at the same time. Cancellation releases just its share.
                public View Retain()
                {
                    m_owners++;
                    return this;
                }

#if ATD_DISTURBANCE_LAB
                public bool IsShown => m_root.activeSelf;

                public string ForceFenceLod(int level)
                {
                    foreach (var chunk in m_fenceChunks.Values)
                        chunk.Group.ForceLOD(level);
                    return $"Fence LOD override {level} on {m_fenceChunks.Count} chunks";
                }

                public bool MatchesFence(LandFence perimeter, TerrainManager terrain, Material? timber, Material? signs, Material? stop)
                {
                    if (m_root.GetComponentsInChildren<Component>(true).Any(component =>
                        !(component is Transform || component is MeshFilter || component is MeshRenderer || component is LODGroup))) return false;
                    var nearRenderers = new HashSet<Renderer>();
                    var triangles = new long[3];
                    foreach (var chunk in m_fenceChunks.Values)
                    {
                        var lods = chunk.Group.GetLODs();
                        if (lods.Length != 3 || lods[0].screenRelativeTransitionHeight <= lods[1].screenRelativeTransitionHeight
                            || lods[1].screenRelativeTransitionHeight <= 0 || lods[2].screenRelativeTransitionHeight != 0) return false;
                        nearRenderers.UnionWith(lods[0].renderers);
                        for (int level = 0; level < 3; level++)
                        {
                            if (!new HashSet<Renderer>(lods[level].renderers).SetEquals(chunk.Levels[level])) return false;
                            foreach (var r in lods[level].renderers) triangles[level] += r.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0) / 3;
                        }
                    }
                    var boards = perimeter.Spans.SelectMany(s => new[] { (Post: s.A, Delta: s.B - s.A), (Post: s.B, Delta: s.B - s.A) })
                        .ToLookup(s => s.Post, s => s.Delta.normalized);
                    var ends = boards.Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
                    if (!ends.SetEquals(perimeter.Terminals)) return false;
                    var expectedTop = new Dictionary<Vector3, float>();
                    var expectedFront = new Dictionary<Vector3, (Vector3 Normal, bool Landslide)>();
                    foreach (var p in perimeter.Anchors)
                    {
                        float radius = PostHalfWidth * (ends.Contains(p) ? TerminalWidthScale : 1);
                        var normal = perimeter.Outward[p];
                        var tangent = Vector3.Cross(Vector3.up, normal);
                        if (boards[p].Count() <= 2)
                        {
                            var bisector = boards[p].Aggregate(Vector2.zero, (sum, axis) => sum + axis);
                            if (bisector.sqrMagnitude > 0.000001f &&
                                Vector3.Dot(new Vector3(bisector.y, 0, -bisector.x).normalized, normal) < 0.9999f) return false;
                        }
                        var ground = ToSurfacePoint(p, terrain);
                        float height = PostTop;
                        if (perimeter.Signs.TryGetValue(p, out var sign))
                        {
                            if (sign.Height - SignWidth / 2 < TapeTop + SignBoardGap - 0.001f) return false;
                            height = sign.Height + 0.14f;
                            var front = ground + Vector3.up * sign.Height + normal * radius + normal * PlateThickness;
                            var uv = new Vector2(sign.Landslide ? 128 : 76, 252) / 256f;
                            expectedFront.Add(front + SignWidth * (-tangent * (uv.x - 0.5f) + Vector3.up * (uv.y - 0.5f)), (normal, sign.Landslide));
                        }
                        if (ends.Contains(p)) height += TerminalExtraHeight;
                        expectedTop.Add(ground + Vector3.up * height + (-tangent - normal) * radius, height);
                    }
                    int tapePieces = 0;
                    foreach (var span in perimeter.Spans)
                        tapePieces += Mathf.CeilToInt(Vector2.Distance(span.A, span.B));
                    int tapeVertices = tapePieces * 16, postVertices = expectedTop.Count * 20;
                    int stopSigns = 0, landslideSigns = 0;
                    int boardsStarted = 0;
                    for (int i = 0; i < m_meshes.Count; i++)
                    {
                        if (!nearRenderers.Contains(m_renderers[i])) continue;
                        var mesh = m_meshes[i];
                        var material = m_renderers[i].sharedMaterial;
                        if (material == signs || material == stop)
                        {
                            if (signs!.mainTexture.width != 512 || signs.mainTexture.height != 256) return false;
                            if (material == stop && (!material.IsKeywordEnabled("_SPECULARHIGHLIGHTS_OFF")
                                || !material.IsKeywordEnabled("_GLOSSYREFLECTIONS_OFF") || material.GetFloat("_Glossiness") != 0)) return false;
                            var uv = mesh.uv;
                            var signVertices = mesh.vertices;
                            var normals = mesh.normals;
                            for (int j = 0; j < uv.Length;)
                            {
                                bool landslide = uv[j].x > 0.5f;
                                if (landslide != (material == signs)) return false;
                                int sides = landslide ? 3 : 8;
                                if (j + 6 * sides > uv.Length) return false;
                                if (!expectedFront.TryGetValue(signVertices[j], out var expected) || landslide != expected.Landslide
                                    || Vector3.Dot(normals[j], expected.Normal) < 0.999f
                                    || Vector3.Dot(normals[j + sides], expected.Normal) > -0.999f) return false;
                                expectedFront.Remove(signVertices[j]);
                                if (landslide) landslideSigns++;
                                else stopSigns++;
                                for (int k = 0; k < sides; k++)
                                    if (uv[j + sides + k] != PlainMetalUv) return false;
                                j += 6 * sides;
                            }
                            continue;
                        }
                        if (m_renderers[i].sharedMaterial != timber)
                        {
                            tapeVertices -= mesh.vertexCount;
                            var uv = mesh.uv;
                            if (uv.Length % 16 != 0) return false;
                            for (int j = 0; j < uv.Length; j += 16)
                            {
                                if (uv[j + 1].x == 0) boardsStarted++;
                                if (uv[j + 8] != uv[j + 3] || uv[j + 9] != uv[j + 2]
                                    || uv[j + 10] != uv[j + 7] || uv[j + 11] != uv[j + 6]
                                    || uv[j + 12] != uv[j + 1] || uv[j + 13] != uv[j]
                                    || uv[j + 14] != uv[j + 5] || uv[j + 15] != uv[j + 4]) return false;
                            }
                            continue;
                        }
                        if (!(timber!.mainTexture is Texture2D texture) || texture.width != 128
                            || texture.height != 128 || texture.mipmapCount != 8 || mesh.vertexCount % 20 != 0) return false;
                        postVertices -= mesh.vertexCount;
                        var vertices = mesh.vertices;
                        for (int j = 0; j < vertices.Length; j += 20)
                        {
                            if (!expectedTop.TryGetValue(vertices[j + 3], out float height)) return false;
                            expectedTop.Remove(vertices[j + 3]);
                            for (int side = j; side < j + 16; side += 4)
                            {
                                var rise = vertices[side + 3] - vertices[side];
                                if (rise.x != 0f || rise.z != 0f || Mathf.Abs(rise.y - (height + 0.14f)) > 0.001f) return false;
                            }
                        }
                    }
                    long original = perimeter.Anchors.Count * 10L + tapePieces * 8L + stopSigns * 28L + landslideSigns * 8L;
                    LogInfo($"Fence triangles original={original} near={triangles[0]} middle={triangles[1]} far={triangles[2]} chunks={m_fenceChunks.Count}");
                    return boardsStarted == perimeter.Spans.Count && tapeVertices >= 0 && postVertices == 0
                        && triangles[0] <= original && triangles[1] <= triangles[0] && triangles[2] <= triangles[1]
                        && expectedTop.Count == 0 && expectedFront.Count == 0
                        && stopSigns == (perimeter.Signs.Count + 1) / 2 && landslideSigns == perimeter.Signs.Count / 2
                        && m_renderers.All(r => r.sharedMaterial.renderQueue <= 2500);
                }

                public bool MatchesPreview(List<Vector2> expected, TerrainManager terrain)
                {
                    if (!m_root.activeSelf) return false;
                    if (expected.Count == 0) return m_meshes.Count == 0;
                    if (m_meshes.Count != 1) return false;
                    var vertices = m_meshes[0].vertices;
                    int stride = FencePointDirections.Length;
                    if (vertices.Length != stride * expected.Count) return false;
                    var tops = new HashSet<Vector3>();
                    for (int i = 0; i < vertices.Length; i += stride) tops.Add(vertices[i]);
                    return tops.SetEquals(expected.Select(tile =>
                        ToSurfacePoint(tile, terrain, FencePointLiftTiles) + Vector3.up * FencePointRadiusWorld));
                }
#endif

                public View(string name)
                {
                    m_root = new GameObject(name) { hideFlags = HideFlags.DontSave };
                    m_root.SetActive(false);
                }

                public Mesh AddMesh(string name, Material material)
                    => AddMesh(name, material, m_root.transform, out _);

                public Mesh AddFenceMesh(Vector2Int key, string name, Material material, int firstLevel, int lastLevel)
                {
                    if (!m_fenceChunks.TryGetValue(key, out var chunk))
                        m_fenceChunks.Add(key, chunk = new FenceLodChunk(m_root.transform, key));
                    var mesh = AddMesh(name, material, chunk.Group.transform, out var renderer);
                    for (int level = firstLevel; level <= lastLevel; level++) chunk.Levels[level].Add(renderer);
                    return mesh;
                }

                public IEnumerable<bool> FinishFenceLods()
                {
                    foreach (var chunk in m_fenceChunks.Values)
                    {
                        chunk.Finish();
                        yield return true;
                    }
                }

                private Mesh AddMesh(string name, Material material, Transform parent, out MeshRenderer renderer)
                {
                    var mesh = new Mesh();
                    m_meshes.Add(mesh);
                    mesh.name = name;
                    mesh.hideFlags = HideFlags.DontSave;
                    mesh.indexFormat = IndexFormat.UInt32;
                    var part = new GameObject(name) { hideFlags = HideFlags.DontSave };
                    part.transform.SetParent(parent, worldPositionStays: false);
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    renderer = part.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    m_renderers.Add(renderer);
                    m_material = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.allowOcclusionWhenDynamic = false;
                    return mesh;
                }

                public void SetVisible(bool visible, Material? material = null)
                {
                    if (visible && material != null && m_material != material)
                    {
                        foreach (var renderer in m_renderers)
                            renderer.sharedMaterial = material;
                        m_material = material;
                    }
                    if (m_root.activeSelf != visible)
                        m_root.SetActive(visible);
                }

                public void Dispose()
                {
                    if (--m_owners > 0)
                        return;
                    SetVisible(false);
                    foreach (Mesh mesh in m_meshes)
                        UnityEngine.Object.Destroy(mesh);
                    UnityEngine.Object.Destroy(m_root);
                }
            }

            // Both views consume this completed revision. Visibility changes
            // can replace the display while keeping the same coverage object.
            private sealed class DisturbanceCoverage
            {
                public long Revision { get; private set; }
                public readonly HashSet<Tile2i> CutTiles;
                public readonly HashSet<Tile2i>? FillTiles;
                public readonly int Overlap;
                public readonly HashSet<Tile2i>? Conflicts;
                public readonly ProjectionHistory? History;
                public readonly HashSet<Tile2i> SmallAreas;
                public readonly string MaterialPolicy;
                public VisibleHazards? Visible;
                public HashSet<Tile2i> StripeCuts => Visible?.Cuts ?? CutTiles;
                public HashSet<Tile2i>? StripeFills => Visible?.Fills ?? FillTiles;
                private HashSet<Tile2i> FenceCuts => Visible?.FenceCuts ?? CutTiles;
                private HashSet<Tile2i>? FenceFills => Visible?.FenceFills ?? FillTiles;

                public DisturbanceCoverage WithNewVisuals(long revision)
                {
                    var copy = (DisturbanceCoverage)MemberwiseClone();
                    copy.Revision = revision;
                    copy.Visible = null;
                    copy.LandPerimeter = null;
                    return copy;
                }

                public bool ReusePerimeter(DisturbanceCoverage previous)
                {
                    if (previous.LandPerimeter == null || !FenceCuts.SetEquals(previous.FenceCuts)
                        || !FenceFills!.SetEquals(previous.FenceFills!)) return false;
                    LandPerimeter = previous.LandPerimeter;
                    return true;
                }
                public LandFence? LandPerimeter { get; private set; }
                private readonly IEnumerable<Tile2i> m_designationOrigins;
                public IEnumerable<bool> PrepareFence(TerrainManager terrain, FencePerimeter.Workspace? workspace = null)
                {
                    if (LandPerimeter != null) yield break;
                    var rim = new FencePerimeter();
                    foreach (var progress in rim.Trace(FenceCuts, FenceFills, Conflicts, m_designationOrigins, workspace))
                        yield return progress;
                    LandPerimeter = new LandFence(rim, terrain);
                }

                public DisturbanceCoverage(long revision, HashSet<Tile2i> cuts, HashSet<Tile2i>? fills,
                    HashSet<Tile2i>? conflicts, ProjectionHistory? history, DumpingRulesSnapshot? rules,
                    IEnumerable<Tile2i> designationOrigins, HashSet<Tile2i> smallAreas)
                {
                    Revision = revision;
                    SmallAreas = smallAreas;
                    m_designationOrigins = designationOrigins;
                    CutTiles = cuts;
                    FillTiles = fills;
                    Conflicts = conflicts;
                    Overlap = fills?.Count(cuts.Contains) ?? 0;
                    History = history;
                    MaterialPolicy = rules == null ? "Mining baseline" :
                        $"fillSlope=0.9*gameApprox fallbackSlope={rules.FallbackSlope:R} {rules}";
                }
            }

            private sealed class Display : IDisposable
            {
                public readonly DisturbanceCoverage Coverage;
                public long Revision => Coverage.Revision;
                public readonly Dictionary<(DisturbancePattern Pattern, Vector2Int Chunk), HashSet<Tile2i>> Groups = new();
                public readonly Dictionary<(DisturbancePattern Pattern, Vector2Int Chunk), View> Views = new();
                public DisturbanceLayers BuiltLayers;
                private DisturbanceLayers? m_visibleLayers;

                public void Show(DisturbanceLayers requested, Dictionary<DisturbancePattern, Material> materials)
                {
                    // While an additional layer is staging, retain the previous
                    // complete selection. Never show checks without both layers.
                    requested &= BuiltLayers;
                    if (m_visibleLayers == requested)
                        return;
                    foreach (var pair in Views)
                    {
                        var pattern = VisiblePattern(pair.Key.Pattern, requested);
                        pair.Value.SetVisible(pattern.HasValue, pattern.HasValue ? materials[pattern.Value] : null);
                    }
                    m_visibleLayers = requested;
                }
                public View? Preview;
                public View? Fence;

                public Display(DisturbanceCoverage coverage) => Coverage = coverage;

                public void Dispose()
                {
                    foreach (var view in Views.Values)
                        view.Dispose();
                    Preview?.Dispose();
                    Fence?.Dispose();
                }
            }

            private readonly IGameLoopEvents m_gameLoopEvents;
            private readonly TerrainDesignationsManager m_manager;
            private readonly TerrainDesignationProto m_miningProto;
            private readonly Func<bool> m_isDesignationOverlayActive;
            private readonly Dictionary<DisturbancePattern, Material> m_materials;
            private readonly Material? m_fencePreviewMaterial;
            private readonly ITerrainDumpingManager? m_dumpingManager;
            private readonly bool m_combined;
            private readonly IEvent<ReadOnlyArraySlice<Tile2iAndIndex>>? m_heightChanges, m_materialChanges;
            private readonly DisturbanceCutBounds? m_bounds;
            private readonly uint m_retainingMask;
            // Only the main rebuild uses these buffers. Tower previews can run
            // between its slices and must keep their own scratch space.
            private readonly FencePerimeter.Workspace m_fenceWorkspace = new();
            private readonly DisturbanceColumns m_markerColumns = new();

            private bool Inspecting => m_combined && s_overlayMode == OverlayMode.Inspect;
            private bool PreviewVisible => MiningHazardFencePreviewEnabled
                && m_combined == (s_overlayMode != OverlayMode.Baseline);
            private bool FenceVisible => (HazardFenceEnabled || (s_enabledByTowers & TowerVisual.Fence) != 0)
                && m_combined && s_overlayMode != OverlayMode.Baseline;
            private readonly Dictionary<DisturbancePattern, Material> m_fenceMaterials = new();

            private DisturbanceLayers RequestedLayers
            {
                get
                {
                    if (s_overlayMode == OverlayMode.Baseline)
                        return m_combined ? DisturbanceLayers.None : DisturbanceLayers.Cut;
                    if (!m_combined)
                        return DisturbanceLayers.None;
                    if (Inspecting)
                        return DisturbanceLayers.Both;
                    var visible = WorldVisuals | s_enabledByTowers;
                    return ((visible & TowerVisual.Collapse) != 0 ? DisturbanceLayers.Cut : DisturbanceLayers.None)
                        | ((visible & TowerVisual.Spread) != 0 ? DisturbanceLayers.Fill : DisturbanceLayers.None);
                }
            }

            private DumpingRulesSnapshot? m_rules;
            private readonly object m_publicationGate = new object();
            private readonly HashSet<Tile2i> m_coverageChanges = new();
            private readonly Dictionary<Tile2i, bool> m_completionChanges = new();
            private HashSet<Tile2i> m_fulfilled = new();
            private IEnumerator? m_rebuildRoutine;
            private Display? m_published;
            private Display? m_staging;
            private Dictionary<Tile2i, TerrainDesignation>? m_capturedDesignations;
            private long m_revision;
            private long m_terrainRevision = -1;
            private bool m_onlyTerrainChanged;
            private long m_nextTerrainCheck;
            private int m_checkedTerrainVersion;
            private long m_checkedRevision = -1;
            private long m_capturedDesignationRevision = -1;
            private long m_captureStart, m_captureTicks;
            private int m_captureFrame;
            private DisturbanceTiming? m_timing;

#if DEBUG
            public void DiscardForBenchmark()
            {
                CancelRebuild();
                m_published?.Dispose();
                m_published = null;
                m_capturedDesignationRevision = -1;
                m_capturedDesignations = null;
                m_failedRevision = -1;
            }
#endif
            private long m_activeRevision = -1;
            private long m_failedRevision = -1;
            private bool m_visibilityKnown;
            private DisturbanceLayers m_lastLayers;
            private bool m_lastFencePreviewVisible;
            private bool m_lastFenceVisible;
            private bool m_disposed;

            public MiningHazardOverlayRuntime(
                IGameLoopEvents gameLoopEvents,
                TerrainDesignationsManager manager,
                TerrainDesignationProto miningProto,
                Func<bool> isDesignationOverlayActive,
                ITerrainDumpingManager? dumpingManager,
                bool combined)
            {
                m_gameLoopEvents = gameLoopEvents;
                m_manager = manager;
                m_miningProto = miningProto;
                m_isDesignationOverlayActive = isDesignationOverlayActive;

                m_dumpingManager = dumpingManager;
                m_combined = combined;
                (m_materials, m_fencePreviewMaterial) = CreateMaterials(combined);
                if (combined)
                {
                    m_manager.DesignationManagedTowersChanged.AddNonSaveable(this, OnTowerCoverageChanged);
                    m_manager.DesignationFulfilledChanged.AddNonSaveable(this, OnCompletionChanged);
                    // CoI's public per-tile events are obsolete and never fire.
                    // Fall back to fresh layout projections if either batch is unavailable.
                    IEvent<ReadOnlyArraySlice<Tile2iAndIndex>>? Batch(string name) =>
                        typeof(TerrainManager).GetProperty(name, System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                            ?.GetValue(manager.TerrainManager) as IEvent<ReadOnlyArraySlice<Tile2iAndIndex>>;
                    m_heightChanges = Batch("HeightChangedBatch");
                    m_materialChanges = Batch("MaterialsChangedBatch");
                    m_retainingMask = RetainingVertices(manager.TerrainManager)?.FlagMask ?? 0;
                    if (m_retainingMask != 0)
                        manager.TerrainManager.TileFlagsChanged.AddNonSaveable(this, OnTerrainFlagsChanged);
                    if (m_heightChanges != null && m_materialChanges != null)
                    {
                        m_bounds = new DisturbanceCutBounds(manager.TerrainManager.TerrainSize);
                        m_heightChanges.AddNonSaveable(this, m_bounds.Invalidate);
                        m_materialChanges.AddNonSaveable(this, m_bounds.Invalidate);
                    }
                }

                m_manager.DesignationAdded.AddNonSaveable(this, OnDesignationChanged);
                m_manager.DesignationRemoved.AddNonSaveable(this, OnDesignationChanged);
                m_manager.DesignationUpdated.AddNonSaveable(this, OnDesignationChanged);
                m_gameLoopEvents.SyncUpdateStart.AddNonSaveable(this, OnSyncUpdateStart);
                m_gameLoopEvents.RenderUpdate.AddNonSaveable(this, OnRenderUpdate);
            }

            private static (Dictionary<DisturbancePattern, Material>, Material?) CreateMaterials(bool combined)
            {
                // The game keeps Unity's Standard shader available, but strips
                // built-in shaders such as Unlit/Transparent from some players.
                Shader? shader = Shader.Find("Standard");
                if (shader == null)
                    throw new InvalidOperationException(
                        "Unity shader 'Standard' is unavailable.");
                var overlay = new Material(shader)
                {
                    name = "ATD Mining Hazard Overlay Material",
                    hideFlags = HideFlags.DontSave,
                    renderQueue = 3000,
                };
                overlay.SetFloat("_Mode", 3f);
                overlay.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                overlay.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                overlay.SetInt("_ZWrite", 0);
                overlay.DisableKeyword("_ALPHATEST_ON");
                overlay.EnableKeyword("_ALPHABLEND_ON");
                overlay.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                var materials = new Dictionary<DisturbancePattern, Material>
                {
                    [DisturbancePattern.Cut] = overlay,
                };
                overlay.mainTexture = CreateStripeTexture(DisturbancePattern.Cut);
                if (combined)
                {
                    foreach (var pattern in new[] { DisturbancePattern.Fill, DisturbancePattern.Shared, DisturbancePattern.Conflict })
                    {
                        materials.Add(pattern, new Material(overlay)
                        {
                            name = $"ATD {pattern} Material",
                            hideFlags = HideFlags.DontSave,
                            mainTexture = CreateStripeTexture(pattern),
                        });
                    }
                }

                var preview = new Material(shader)
                {
                    name = "ATD Mining Hazard Fence-Point Preview Material",
                    hideFlags = HideFlags.DontSave,
                    renderQueue = 3001,
                };
                preview.color =
                    new Color(1f, 0.24f, 0.015f, 1f);
                preview.EnableKeyword("_EMISSION");
                preview.SetColor(
                    "_EmissionColor", new Color(1f, 0.12f, 0.005f, 1f));
                preview.SetFloat("_Glossiness", 0.12f);
                return (materials, preview);
            }

            public string Inspect(string action)
            {
                switch (action.ToLowerInvariant())
                {
                    case "on": s_overlayMode = OverlayMode.Inspect; break;
                    case "baseline": s_overlayMode = OverlayMode.Baseline; break;
                    case "off": s_overlayMode = OverlayMode.Settings; break;
                    case "status": break;
                    default: return "[ATD] Use on, off, baseline or status.";
                }
                if (s_overlayMode == OverlayMode.Baseline)
                    return "[ATD] Mining-only baseline selected. Use off to restore world settings.";
                string state = RequestedLayers == DisturbanceLayers.None ? "disabled"
                    : m_isDesignationOverlayActive() ? "visible" : "hidden";
                return $"[ATD] mode={s_overlayMode} layers={RequestedLayers} stripes={state} " + InspectionStatus();
            }

            private string InspectionStatus()
            {
                long revision = Interlocked.Read(ref m_revision);
                string prefix = $"Terrain disturbance revision={revision}";
                if (m_failedRevision == revision)
                    return prefix + " failed. See the game log.";
                Display? display = m_published;
                if (display == null || display.Revision != revision)
                    return prefix + (!Inspecting && !FenceVisible && !PreviewVisible && (RequestedLayers == DisturbanceLayers.None || !m_isDesignationOverlayActive())
                        ? " deferred until visible." : " pending.");
                return prefix + $" cut={display.Coverage.CutTiles.Count} fill={display.Coverage.FillTiles!.Count}"
                    + $" fulfilled={display.Coverage.History?.Fulfilled?.Count ?? 0} smallPatchTiles={display.Coverage.SmallAreas.Count}"
                    + $" overlap={display.Coverage.Overlap} conflicts={display.Coverage.Conflicts!.Count} preview={PreviewVisible} fence={FenceVisible} {display.Coverage.MaterialPolicy}.";
            }

            private void OnCompletionChanged(TerrainDesignation designation)
            {
                var origin = designation.OriginTileCoord;
                if (m_capturedDesignations?.ContainsKey(origin) != true) return;
                if (m_fulfilled.Contains(origin) == designation.IsFulfilled) m_completionChanges.Remove(origin);
                else m_completionChanges[origin] = designation.IsFulfilled;
            }

            private void OnTowerCoverageChanged(TerrainDesignation designation)
            {
                if (s_hasVisualOverrides)
                {
                    lock (m_publicationGate) Interlocked.Increment(ref m_revision);
                    return;
                }
                if (designation.Prototype == s_dumpingProto || designation.Prototype == s_levelingProto)
                    lock (m_publicationGate)
                        m_coverageChanges.Add(designation.OriginTileCoord);
            }

            // A wall can be built or removed without changing any heights.
            // Ignore unrelated flags, including physics queue membership.
            private void OnTerrainFlagsChanged(Tile2iAndIndex tile, uint changed)
            {
                if ((changed & m_retainingMask) == 0) return;
                if (m_bounds != null) m_bounds.InvalidateVertex(tile);
                else
                    lock (m_publicationGate)
                        Interlocked.Increment(ref m_revision);
            }

            // These events run on the simulation thread. A replacement can remove
            // Mining and add another type (or vice versa). Consume all events from
            // the command together at the next visible synchronized capture.
            private void OnDesignationChanged(TerrainDesignation designation)
            {
                if (designation.Prototype != m_miningProto
                    && !(m_combined && (designation.Prototype == s_dumpingProto || designation.Prototype == s_levelingProto)))
                    return;
                lock (m_publicationGate)
                    Interlocked.Increment(ref m_revision);
            }

            private void OnSyncUpdateStart(GameTime _)
            {
                if (m_combined)
                {
                    CheckVisualSettings();
                    PrepareAlternate();
                }
                if (m_disposed || (!Inspecting && !FenceVisible && !PreviewVisible
                    && (RequestedLayers == DisturbanceLayers.None || !m_isDesignationOverlayActive())))
                    return;
                long revision = Interlocked.Read(ref m_revision);
                if (m_capturedDesignationRevision == revision)
                {
                    if (m_rules == null)
                        return;
                    if (!m_rules.CutsChanged)
                    {
                        long start = s_measureDisturbance ? Stopwatch.GetTimestamp() : 0;
                        m_rules = m_rules.Refresh(m_coverageChanges, m_manager, out bool changed);
                        m_coverageChanges.Clear();
                        bool terrainChanged = TerrainRefreshDue();
                        if (!changed && !terrainChanged)
                            return;
                        m_captureStart = start;
                        m_capturedDesignationRevision = Interlocked.Increment(ref m_revision);
                        if (terrainChanged)
                        {
                            if (m_completionChanges.Count != 0)
                            {
                                // Keep snapshots immutable across sliced projections.
                                var updated = new HashSet<Tile2i>(m_fulfilled);
                                foreach (var pair in m_completionChanges)
                                {
                                    if (pair.Value) updated.Add(pair.Key);
                                    else updated.Remove(pair.Key);
                                }
                                m_fulfilled = updated;
                                m_completionChanges.Clear();
                            }
                            m_terrainRevision = m_capturedDesignationRevision;
                            m_onlyTerrainChanged = !changed;
                        }
                        if (start != 0)
                        {
                            m_captureTicks = Stopwatch.GetTimestamp() - start;
                            m_captureFrame = Time.frameCount;
                        }
                        return;
                    }
                    revision = Interlocked.Increment(ref m_revision);
                }

                // SyncUpdateStart runs on the main thread with simulation stopped.
                // Never enumerate the live dictionary in RenderUpdate. Copy Data
                // as well: the simulation can replace it during sliced projection.
                m_captureStart = s_measureDisturbance ? Stopwatch.GetTimestamp() : 0;
                var captured = new Dictionary<Tile2i, TerrainDesignation>();
                m_visuals = m_combined && s_hasVisualOverrides ? new Dictionary<Tile2i, TowerVisual>() : null;
                m_fulfilled = new HashSet<Tile2i>();
                m_completionChanges.Clear();
                m_coverageChanges.Clear();
                var rules = m_combined ? new DumpingRulesSnapshot(m_dumpingManager) : null;
#if ATD_DISTURBANCE_LAB
                foreach (TerrainDesignation designation in BenchmarkInputs())
#else
                foreach (TerrainDesignation designation in m_manager.Designations)
#endif
                {
                    if (rules != null)
                    {
                        if (!rules.Include(designation))
                            continue;
                    }
                    else if (designation.Prototype != m_miningProto)
                        continue;
                    captured.Add(designation.Data.OriginTile,
                        new TerrainDesignation(designation.Prototype, designation.Data));
                    m_visuals?.Add(designation.Data.OriginTile, ResolveVisuals(designation));
                    if (m_combined && designation.IsFulfilled) m_fulfilled.Add(designation.Data.OriginTile);
                }
#if ATD_DISTURBANCE_LAB
                ApplyLabMaterial(rules);
#endif
                m_rules = rules;
                m_capturedDesignations = captured;
                m_capturedDesignationRevision = revision;
                if (m_captureStart != 0)
                {
                    m_captureTicks = Stopwatch.GetTimestamp() - m_captureStart;
                    m_captureFrame = Time.frameCount;
                }
            }

            public void FreezeTerrainRefresh()
            {
                var published = m_published;
                if (!m_onlyTerrainChanged || published == null || published.Revision == m_terrainRevision) return;
                // This revision was never published. Keep the displayed baseline
                // only if a designation or rules edit has not superseded the job.
                if (Interlocked.CompareExchange(ref m_revision, published.Revision, m_terrainRevision) != m_terrainRevision) return;
                CancelRebuild();
                m_capturedDesignationRevision = published.Revision;
                m_terrainRevision = -1;
                m_checkedRevision = -1;
            }

            private bool TerrainRefreshDue()
            {
                var history = m_published?.Coverage.History;
                if (!s_refreshDisturbedTerrain || history == null
                    || m_rebuildRoutine != null || m_published!.Revision != m_capturedDesignationRevision)
                    return false;
                bool completionChanged = m_completionChanges.Count != 0 || !ReferenceEquals(history.Fulfilled, m_fulfilled);
                int version = m_bounds?.Version ?? 0;
                if (!completionChanged && (version == history.TerrainVersion || (m_published.Revision == m_checkedRevision
                    && version == m_checkedTerrainVersion))) return false;
                long now = Stopwatch.GetTimestamp();
                if (now < m_nextTerrainCheck) return false;
                m_nextTerrainCheck = now + TerrainRefreshIntervalSeconds * Stopwatch.Frequency;
                m_checkedRevision = m_published.Revision;
                m_checkedTerrainVersion = version;
                if (completionChanged) return true;
                foreach (var trace in history.Traces.Values)
                    if (trace.NearChange(m_bounds!, history.TerrainVersion)) return true;
                return false;
            }

            private void OnRenderUpdate(GameTime _)
            {
                if (m_disposed)
                    return;
                AdvanceAlternate(finish: false);

                var layers = m_isDesignationOverlayActive() ? RequestedLayers : DisturbanceLayers.None;
                bool fencePreviewVisible = PreviewVisible;
                bool fenceVisible = FenceVisible;
                bool changed = !m_visibilityKnown || layers != m_lastLayers || fencePreviewVisible != m_lastFencePreviewVisible
                    || fenceVisible != m_lastFenceVisible;
                if (changed)
                {
                    if (m_combined || fencePreviewVisible || layers != DisturbanceLayers.None)
                        LogInfo($"Terrain disturbance visibility: layers={layers} baseline={!m_combined} preview={fencePreviewVisible} fence={fenceVisible}.");
                    m_visibilityKnown = true;
                    m_lastLayers = layers;
                    m_lastFencePreviewVisible = fencePreviewVisible;
                    m_lastFenceVisible = fenceVisible;
                    m_failedRevision = -1;
                }

                long showStart = s_measureDisturbance && changed ? Stopwatch.GetTimestamp() : 0;
                m_published?.Show(layers, m_materials);
                m_published?.Preview?.SetVisible(fencePreviewVisible);
                m_published?.Fence?.SetVisible(fenceVisible);
                long revision = Interlocked.Read(ref m_revision);
                if (!Inspecting && layers == DisturbanceLayers.None && !fencePreviewVisible && !fenceVisible)
                {
                    CancelRebuild();
                    return;
                }

                // There is one cooperative iterator and just the latest capture.
                // Disposing at a slice boundary also unwinds nested iterators.
                if (m_rebuildRoutine != null && m_activeRevision != revision)
                {
                    string job = m_combined ? "Terrain disturbance projection" : "Mining hazard rebuild";
                    LogDebug($"{job} superseded: revision={m_activeRevision} "
                        + $"latest={revision} phase={(m_staging == null ? "projection" : "geometry")}.");
                    CancelRebuild();
                }

                if (m_rebuildRoutine == null)
                {
                    // A view can open after sync. Never start from a stale capture.
                    if (m_capturedDesignations == null || m_capturedDesignationRevision != revision
                        || m_failedRevision == revision)
                        return;
                    if (m_published?.Revision == revision
                        && (m_published.BuiltLayers & layers) == layers
                        && (!fencePreviewVisible || m_published.Preview != null)
                        && (!fenceVisible || m_published.Fence != null))
                    {
                        if (showStart != 0)
                            LogInfo(FormattableString.Invariant($"Terrain reuse baseline={!m_combined} layers={layers} revision={revision} show={DisturbanceTiming.Ms(Stopwatch.GetTimestamp() - showStart):F3}"));
                        return;
                    }

                    m_activeRevision = revision;
                    if (s_measureDisturbance)
                    {
                        bool captured = m_captureStart != 0 && m_published?.Revision != revision;
                        if (!captured)
                            m_captureTicks = 0;
                        m_timing = new DisturbanceTiming(captured ? m_captureStart : Stopwatch.GetTimestamp(),
                            m_captureTicks, m_captureFrame);
                    }
                    m_captureStart = 0;
                    m_rebuildRoutine = RebuildRoutine(revision, m_capturedDesignations, m_rules);
                }

                try
                {
                    m_timing?.BeginRender();
                    while (m_rebuildRoutine.MoveNext())
                    {
                        if (m_activeRevision == m_visualOnlyRevision && m_published?.Revision != m_activeRevision
                            && m_activeRevision == Interlocked.Read(ref m_revision))
                            continue;
                        m_timing?.EndRender();
                        return;
                    }
                }
                catch (Exception exception)
                {
                    m_failedRevision = m_activeRevision;
                    string job = m_combined ? "Terrain disturbance projection" : "Mining hazard overlay rebuild";
                    s_log.Warning($"{job} failed for revision {m_activeRevision}. "
                        + $"Keeping the last complete visualization. {exception}");
                }
                CancelRebuild();
            }

            private void CancelRebuild()
            {
                (m_rebuildRoutine as IDisposable)?.Dispose();
                m_rebuildRoutine = null;
                m_staging?.Dispose();
                m_staging = null;
                m_activeRevision = -1;
                m_timing = null;
            }

            private IEnumerator RebuildRoutine(
                long revision, Dictionary<Tile2i, TerrainDesignation> designations, DumpingRulesSnapshot? rules)
            {
                var rebuildTimer = Stopwatch.StartNew();
                Display? current = m_published;
                bool reuse = current?.Revision == revision;
                bool visualOnly = !reuse && current != null && revision == m_visualOnlyRevision;
                double setupMilliseconds = 0d;
                double projectionMilliseconds = 0d;
                int projectionSlices = 0;
                int safetyOnlyCutTileCount = 0;
                HashSet<Tile2i> tiles;
                HashSet<Tile2i>? fillTiles = null;
                HashSet<Tile2i>? conflicts = null;
                var smallAreas = new HashSet<Tile2i>();
                var history = current?.Coverage.History;
                if (m_bounds == null && !ReferenceEquals(history?.Layout, designations)) history = null;
                ProjectionPass? projectionPass = m_combined && !reuse && !visualOnly
                    ? new ProjectionPass(designations, history, m_bounds, revision == m_terrainRevision, m_fulfilled, m_markerColumns) : null;
                if (reuse || visualOnly)
                {
                    tiles = current!.Coverage.CutTiles;
                    fillTiles = current.Coverage.FillTiles;
                    conflicts = current.Coverage.Conflicts;
                }
                else
                {
                    if (!TryPrepareDisturbanceProjection(designations, rules, m_timing,
                        out IEnumerator projectionRoutine, out var projectionResult,
                        out string failureReason, projectionPass))
                        throw new InvalidOperationException(failureReason);

                    setupMilliseconds = rebuildTimer.Elapsed.TotalMilliseconds;
                    using (projectionRoutine as IDisposable)
                    {
                        var timer = m_timing?.Projection ?? new Stopwatch();
                        while (true)
                        {
                            timer.Start();
                            bool more = projectionRoutine.MoveNext();
                            timer.Stop();
                            projectionSlices++;
                            if (!more)
                                break;
                            yield return null;
                        }
                        projectionMilliseconds = timer.Elapsed.TotalMilliseconds;
                    }

                    if (!string.IsNullOrEmpty(projectionResult.FailureReason))
                        throw new InvalidOperationException(projectionResult.FailureReason);
                    var projection = projectionResult.Disturbance
                        ?? throw new InvalidOperationException("Missing disturbance projection.");
                    safetyOnlyCutTileCount = projection.CutSafetyTiles.Count(
                        tile => !projection.CutSupportCeilings.ContainsKey(tile));
                    // Exclude the safety-only tails used by access planning.
                    tiles = new HashSet<Tile2i>((projectionPass?.RulesOnly == true
                        ? projectionPass.Next.Cuts : projection.CutSupportCeilings).Keys);
                    if (m_combined)
                    {
                        if (!projectionPass!.RulesOnly)
                            projectionPass.Next.Cuts = projection.CutSupportCeilings;
                        fillTiles = new HashSet<Tile2i>(projection.FillSurfaceFloors.Keys);
                        conflicts = OpposingWorkTiles(projectionPass.Next.Cuts, projection.FillSurfaceFloors);
                        var changed = projectionPass.IsUpdate ? projectionPass.ChangedTiles : null;
                        var previousSmall = current?.Coverage.SmallAreas;
                        var slice = Stopwatch.StartNew();
                        bool PreviouslyCovered(Tile2i tile) => previousSmall!.Contains(tile)
                            || current!.Coverage.CutTiles.Contains(tile) || current.Coverage.FillTiles!.Contains(tile);
                        var topologyEdits = changed?.Where(t => PreviouslyCovered(t) != (tiles.Contains(t) || fillTiles.Contains(t)));
                        foreach (var _ in FindSmallHazardAreas(tiles, fillTiles, smallAreas, previousSmall, topologyEdits))
                        {
                            if (slice.ElapsedMilliseconds < MarkerMeshBudgetMs) continue;
                            yield return null;
                            slice.Restart();
                        }
                        tiles.ExceptWith(smallAreas);
                        fillTiles.ExceptWith(smallAreas);
                        conflicts.ExceptWith(smallAreas);
                        if (changed != null)
                        {
                            // Joining or splitting a patch changes nearby markings
                            // even when that tile's projected height stayed equal.
                            foreach (var tile in previousSmall!) if (!smallAreas.Contains(tile)) changed.Add(tile);
                            foreach (var tile in smallAreas) if (!previousSmall.Contains(tile)) changed.Add(tile);
                        }
                    }
                }

                if (revision != Interlocked.Read(ref m_revision))
                    yield break;

                var coverage = reuse ? current!.Coverage :
                    visualOnly ? current!.Coverage.WithNewVisuals(revision) :
                    new DisturbanceCoverage(revision, tiles, fillTiles, conflicts, projectionPass?.Next, rules, designations.Keys, smallAreas);
                if (!reuse && m_visuals != null)
                {
                    coverage.Visible = new VisibleHazards();
                    var slice = Stopwatch.StartNew();
                    foreach (var _ in coverage.Visible.Collect(m_visuals, coverage))
                    {
                        if (slice.ElapsedMilliseconds < MarkerMeshBudgetMs) continue;
                        yield return null;
                        slice.Restart();
                    }
                }
                var next = new Display(coverage);
                m_staging = next;
                if (visualOnly && coverage.ReusePerimeter(current!.Coverage))
                {
                    next.Fence = current.Fence?.Retain();
                    next.Preview = current.Preview?.Retain();
                }
                else if (visualOnly && m_alternate != null && coverage.History == m_alternate.Coverage.History)
                {
                    AdvanceAlternate(finish: true);
                    if (m_alternate?.Fence != null && coverage.ReusePerimeter(m_alternate.Coverage))
                        next.Fence = m_alternate.Fence.Retain();
                }
                int chunks = 0, meshSlices = 0, posts = 0;
                var meshTimer = new Stopwatch();
                var fenceTimer = new Stopwatch();
                long meshSliceStart = 0;
                meshTimer.Start();
                foreach (bool chunkBuilt in StageChunks(next, current,
                    projectionPass?.IsUpdate == true ? projectionPass.ChangedTiles : null))
                {
                    if (chunkBuilt)
                        chunks++;
                    // Grouping and small stripe meshes share a time budget.
                    // Preserve the original cadence for the comparison view.
                    if (m_combined && meshTimer.ElapsedMilliseconds - meshSliceStart < MarkerMeshBudgetMs)
                        continue;
                    meshTimer.Stop();
                    meshSliceStart = meshTimer.ElapsedMilliseconds;
                    meshSlices++;
                    yield return null;
                    meshTimer.Start();
                }
                meshTimer.Stop();
                meshSlices++;

                // Visibility may have changed during mesh preparation.
                if ((m_lastFenceVisible || m_lastFencePreviewVisible) && coverage.LandPerimeter == null)
                {
                    fenceTimer.Start();
                    long sliceStart = 0;
                    foreach (var _ in coverage.PrepareFence(m_manager.TerrainManager, m_fenceWorkspace))
                    {
                        if (fenceTimer.ElapsedMilliseconds - sliceStart < MarkerMeshBudgetMs) continue;
                        fenceTimer.Stop();
                        sliceStart = fenceTimer.ElapsedMilliseconds;
                        yield return null;
                        fenceTimer.Start();
                    }
                    fenceTimer.Stop();
                }
                if (m_lastFencePreviewVisible && next.Preview == null && (!reuse || current!.Preview == null))
                {
                    fenceTimer.Start();
                    next.Preview = new View("ATD Mining Hazard Fence-Point Preview");
                    var perimeter = coverage.LandPerimeter!;
                    List<Vector2> anchors = perimeter.Anchors;
                    posts = anchors.Count;
                    if (posts > 0)
                    {
                        Mesh mesh = next.Preview.AddMesh("Hazard preview posts", m_fencePreviewMaterial!);
                        BuildFencePointMesh(mesh, anchors, m_manager.TerrainManager);
                    }
                    fenceTimer.Stop();
                }
                if (m_lastFenceVisible && next.Fence == null && (!reuse || current!.Fence == null))
                {
                    fenceTimer.Start();
                    var perimeter = coverage.LandPerimeter!;
                    posts = perimeter.Anchors.Count;
                    next.Fence = new View("ATD Terrain Hazard Fence");
                    long sliceStart = fenceTimer.ElapsedMilliseconds;
                    if (sliceStart >= MarkerMeshBudgetMs)
                    {
                        fenceTimer.Stop();
                        yield return null;
                        fenceTimer.Start();
                    }
                    foreach (var _ in BuildFence(next.Fence, perimeter))
                    {
                        if (fenceTimer.ElapsedMilliseconds - sliceStart < MarkerMeshBudgetMs) continue;
                        fenceTimer.Stop();
                        yield return null;
                        sliceStart = fenceTimer.ElapsedMilliseconds;
                        fenceTimer.Start();
                    }
                    fenceTimer.Stop();
                }

                long publishStart = m_timing == null ? 0 : Stopwatch.GetTimestamp();
                if (!TryPublish(next))
                    yield break;
                if (m_timing != null)
                {
                    string summary = m_timing.Summary(m_captureTicks, projectionSlices,
                        meshTimer.Elapsed.TotalMilliseconds, meshSlices, fenceTimer.Elapsed.TotalMilliseconds,
                        Stopwatch.GetTimestamp() - publishStart);
                    LogInfo($"Terrain bench baseline={!m_combined} layers={m_lastLayers} revision={revision} reuse={reuse} count={designations.Count} cuts={tiles.Count} fills={fillTiles?.Count ?? 0} shared={next.Coverage.Overlap} warnings={conflicts?.Count ?? 0} chunks={chunks} posts={posts} {summary}");
                }
#if ATD_DISTURBANCE_LAB
                ReportBenchmark(next);
#endif
                if (reuse || visualOnly)
                {
                    LogDebug($"Terrain disturbance reused revision={revision} newChunks={chunks}.");
                    yield break;
                }

                if (m_combined)
                {
                    LogInfo(InspectionStatus() + $" projectionMs={projectionMilliseconds:0.##} slices={projectionSlices}"
                        + $" local={projectionPass!.IsUpdate} fillUpdate={projectionPass.RulesOnly}"
                        + $" traced={projectionPass.Retraced}/{(projectionPass.RulesOnly ? projectionPass.Next.FillOrigins.Count : projectionPass.Next.Traces.Count)}"
                        + $" newChunks={chunks} meshMs={meshTimer.Elapsed.TotalMilliseconds:0.##} wallMs={rebuildTimer.ElapsedMilliseconds}"
                        + $" managedMiB={GC.GetTotalMemory(false) >> 20} heapMiB={UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() >> 20}"
                        + $" gcCount={GC.CollectionCount(0)} gcMode={UnityEngine.Scripting.GarbageCollector.GCMode}.");
                    yield break;
                }

                string reason = current == null ? "initial" : "designation-change";
                LogInfo(
                    "Mining hazard overlay rebuild completed: "
                    + $"trigger={reason} "
                    + $"miningDesignations={designations.Count} "
                    + $"hazardTiles={tiles.Count} "
                    + $"safetyOnlyCutTiles={safetyOnlyCutTileCount} "
                    + $"fencePreviewPosts={posts} "
                    + $"renderChunks={chunks} "
                    + $"setupMs={setupMilliseconds:0.##} "
                    + $"projectionMs={projectionMilliseconds:0.##} "
                    + $"projectionSlices={projectionSlices} "
                    + $"projectionSliceBudgetMs=30 "
                    + $"meshMs={meshTimer.Elapsed.TotalMilliseconds:0.##} "
                    + $"meshSlices={meshSlices} "
                    + $"fenceMs={fenceTimer.Elapsed.TotalMilliseconds:0.##} "
                    + $"wallMs={rebuildTimer.ElapsedMilliseconds} revision={revision}.");
            }

            private bool TryPublish(Display next)
            {
                // Both roots activate in this render callback, with no yield.
                // Keep the previous pair intact until both activations succeed.
                next.Show(m_lastLayers, m_materials);
                next.Preview?.SetVisible(m_lastFencePreviewVisible);
                next.Fence?.SetVisible(m_lastFenceVisible);
                Display? previous = m_published;
                // Serialize only the authority check and ownership transfer with
                // the simulation event. Never hold this gate across Unity calls.
                lock (m_publicationGate)
                {
                    if (m_disposed || next.Revision != m_revision || m_coverageChanges.Count != 0)
                        return false;
                    if (previous != null && previous.Revision == next.Revision)
                    {
                        // A newly requested view complements the cached one.
                        if (next.Preview == null)
                        {
                            next.Preview = previous.Preview;
                            previous.Preview = null;
                        }
                        if (next.Fence == null)
                        {
                            next.Fence = previous.Fence;
                            previous.Fence = null;
                        }
                    }
                    m_published = next;
                    m_staging = null;
                    if (next.Revision == m_terrainRevision)
                        m_nextTerrainCheck = Stopwatch.GetTimestamp() + TerrainRefreshIntervalSeconds * Stopwatch.Frequency;
                }
                if (m_fenceTarget != null && previous?.Fence != null && next.Coverage.History == previous.Coverage.History
                    && previous.Fence != next.Fence)
                {
                    ClearAlternate();
                    previous.Fence.SetVisible(false);
                    m_alternate = new Display(previous.Coverage) { Fence = previous.Fence.Retain() };
                }
                previous?.Dispose();
                return true;
            }

            private IEnumerable<bool> StageChunks(Display next, Display? previous, HashSet<Tile2i>? changed)
            {
                static Vector2Int Chunk(Tile2i tile) => new Vector2Int(tile.X / ChunkSize, tile.Y / ChunkSize);
                static DisturbancePattern? Pattern(Display display, Tile2i tile)
                {
                    bool cut = display.Coverage.StripeCuts.Contains(tile);
                    if (display.Coverage.StripeFills!.Contains(tile))
                        return !cut ? DisturbancePattern.Fill : display.Coverage.Conflicts!.Contains(tile)
                            ? DisturbancePattern.Conflict : DisturbancePattern.Shared;
                    return cut ? DisturbancePattern.Cut : (DisturbancePattern?)null;
                }

                // Retain untouched chunks. Never mutate a published set while
                // staging a replacement that might be cancelled.
                HashSet<Tile2i> Writable((DisturbancePattern, Vector2Int) key)
                {
                    if (!next.Groups.TryGetValue(key, out var group))
                        next.Groups.Add(key, group = new HashSet<Tile2i>());
                    else if (previous != null && previous.Groups.TryGetValue(key, out var prior)
                        && ReferenceEquals(group, prior))
                        next.Groups[key] = group = new HashSet<Tile2i>(prior);
                    return group;
                }

                bool same = previous != null && previous.Revision == next.Revision;
                bool local = previous != null && !same && previous.Groups.Count > 0
                    && changed != null && previous.Coverage.Visible == null && next.Coverage.Visible == null;
                int visited = 0;
                if (previous != null && (local || (same && previous.Groups.Count > 0)))
                {
                    foreach (var pair in previous.Groups)
                        next.Groups.Add(pair.Key, pair.Value);
                    if (same)
                        next.BuiltLayers = previous.BuiltLayers;
                    else
                    {
                        foreach (var tile in changed!)
                        {
                            var old = Pattern(previous, tile);
                            var updated = Pattern(next, tile);
                            if (old != updated)
                            {
                                if (old.HasValue)
                                {
                                    var key = (old.Value, Chunk(tile));
                                    var group = Writable(key);
                                    group.Remove(tile);
                                    if (group.Count == 0) next.Groups.Remove(key);
                                }
                                if (updated.HasValue)
                                    Writable((updated.Value, Chunk(tile))).Add(tile);
                            }
                            if (++visited % ChunkGroupingYieldInterval == 0)
                                yield return false;
                        }
                    }
                }
                else if (m_lastLayers != DisturbanceLayers.None)
                {
                    foreach (var (tile, pattern) in DisturbanceMarkings(next.Coverage.StripeCuts, next.Coverage.StripeFills, next.Coverage.Conflicts))
                    {
                        Writable((pattern, Chunk(tile))).Add(tile);
                        if (++visited % ChunkGroupingYieldInterval == 0)
                            yield return false;
                    }
                }

                foreach (var pair in next.Groups)
                {
                    // Even identical markings need new vertices on a moved surface.
                    var chunk = pair.Key.Chunk;
                    if (!same && m_bounds != null && previous?.Coverage.History is ProjectionHistory oldHistory
                        && next.Coverage.History?.TerrainVersion != oldHistory.TerrainVersion
                        && m_bounds.ChangedRectangle(chunk.x * ChunkSize - 1, chunk.y * ChunkSize - 1,
                            (chunk.x + 1) * ChunkSize + 2, (chunk.y + 1) * ChunkSize + 2, oldHistory.TerrainVersion))
                        continue;
                    if (previous != null && previous.Views.TryGetValue(pair.Key, out var priorView)
                        && (ReferenceEquals(previous.Groups[pair.Key], pair.Value)
                            || previous.Groups[pair.Key].SetEquals(pair.Value)))
                        next.Views.Add(pair.Key, priorView.Retain());
                }

                // A toggle during a render yield may request an additional group.
                while ((next.BuiltLayers & m_lastLayers) != m_lastLayers)
                {
                    var requested = m_lastLayers;
                    foreach (var pair in next.Groups)
                    {
                        var (pattern, chunk) = pair.Key;
                        if (next.Views.ContainsKey(pair.Key) || !VisiblePattern(pattern, requested).HasValue)
                            continue;
                        var view = new View($"ATD Terrain Disturbance {pattern}");
                        next.Views.Add(pair.Key, view);
                        var mesh = view.AddMesh($"Hazard chunk {chunk.x},{chunk.y} {pattern}", m_materials[pattern]);
                        BuildChunkMesh(mesh, pair.Value, m_manager.TerrainManager);
                        yield return true;
                    }
                    next.BuiltLayers |= requested;
                }
            }

            private static void BuildFencePointMesh(
                Mesh mesh,
                List<Vector2> anchors,
                TerrainManager terrain)
            {
                var vertices = new List<Vector3>(anchors.Count * FencePointDirections.Length);
                var normals = new List<Vector3>(vertices.Capacity);
                var triangles = new List<int>(anchors.Count * 24);
                foreach (var anchor in anchors)
                {
                    var center = ToSurfacePoint(anchor, terrain, FencePointLiftTiles);
                    int first = vertices.Count;
                    foreach (var direction in FencePointDirections)
                    {
                        vertices.Add(center + direction * FencePointRadiusWorld);
                        normals.Add(direction);
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        int side = first + 1 + i;
                        int next = first + 1 + (i + 1) % 4;
                        triangles.Add(first);
                        triangles.Add(next);
                        triangles.Add(side);
                        triangles.Add(first + 5);
                        triangles.Add(side);
                        triangles.Add(next);
                    }
                }
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetTriangles(triangles, 0, calculateBounds: true);
            }

            private static void BuildChunkMesh(
                Mesh mesh,
                HashSet<Tile2i> tiles,
                TerrainManager terrain)
            {
                var vertices = new List<Vector3>(tiles.Count * 4);
                var uvs = new List<Vector2>(tiles.Count * 4);
                var triangles = new List<int>(tiles.Count * 6);
                foreach (Tile2i tile in tiles)
                {
                    Tile2i east = tile + new RelTile2i(1, 0);
                    Tile2i south = tile + new RelTile2i(0, 1);
                    Tile2i southEast = tile + new RelTile2i(1, 1);

                    int first = vertices.Count;
                    vertices.Add(ToSurfacePoint(tile, terrain));
                    vertices.Add(ToSurfacePoint(east, terrain));
                    vertices.Add(ToSurfacePoint(southEast, terrain));
                    vertices.Add(ToSurfacePoint(south, terrain));
                    uvs.Add(new Vector2(tile.X, tile.Y));
                    uvs.Add(new Vector2(tile.X + 1, tile.Y));
                    uvs.Add(new Vector2(tile.X + 1, tile.Y + 1));
                    uvs.Add(new Vector2(tile.X, tile.Y + 1));
                    triangles.Add(first);
                    triangles.Add(first + 2);
                    triangles.Add(first + 1);
                    triangles.Add(first);
                    triangles.Add(first + 3);
                    triangles.Add(first + 2);
                }

                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(triangles, 0, calculateBounds: true);
            }

            private static Vector3 ToSurfacePoint(
                Vector2 post, TerrainManager terrain, float lift = 0f)
            {
                int x = Mathf.FloorToInt(post.x), y = Mathf.FloorToInt(post.y);
                var origin = new Tile2i(x, y);
                var a = ToSurfacePoint(origin, terrain, lift);
                float u = post.x - x, v = post.y - y;
                if (u == 0 && v == 0) return a;
                // Use the same southwest/northeast diagonal as the striped terrain mesh.
                var opposite = ToSurfacePoint(new Tile2i(x + 1, y + 1), terrain, lift);
                return u >= v
                    ? a * (1 - u) + ToSurfacePoint(origin.IncrementX, terrain, lift) * (u - v) + opposite * v
                    : a * (1 - v) + ToSurfacePoint(origin.IncrementY, terrain, lift) * (v - u) + opposite * u;
            }

            private static Vector3 ToSurfacePoint(
                Tile2i corner,
                TerrainManager terrain,
                float additionalHeightTiles = 0f)
            {
                Tile2i sample = new Tile2i(
                    Math.Max(0, Math.Min(terrain.TerrainSize.X - 1, corner.X)),
                    Math.Max(0, Math.Min(terrain.TerrainSize.Y - 1, corner.Y)));
                float height = terrain.GetHeight(sample).Value.ToFloat()
                    + SurfaceOffsetTiles
                    + additionalHeightTiles;
                return corner.CornerTile2f
                    .ExtendHeight(new HeightTilesF(height.ToFix32()))
                    .ToVector3();
            }

            private static Texture2D CreateStripeTexture(DisturbancePattern pattern)
            {
                const int size = DisturbanceTextureSize;
                var texture = new Texture2D(
                    size, size, TextureFormat.RGBA32,
                    mipChain: false, linear: true)
                {
                    name = $"ATD {pattern} Markings",
                    hideFlags = HideFlags.DontSave,
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 1,
                };
                var pixels = new Color[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    pixels[y * size + x] = DisturbancePixel(pattern, x, y);
                }
                texture.SetPixels(pixels);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                return texture;
            }

            public void Dispose()
            {
                if (m_disposed)
                    return;
                m_disposed = true;
                SetFenceTarget(null);
                if (m_retainingMask != 0)
                    m_manager.TerrainManager.TileFlagsChanged.RemoveNonSaveable(this, OnTerrainFlagsChanged);
                if (m_combined)
                {
                    m_manager.DesignationManagedTowersChanged.RemoveNonSaveable(this, OnTowerCoverageChanged);
                    m_manager.DesignationFulfilledChanged.RemoveNonSaveable(this, OnCompletionChanged);
                }
                CancelRebuild();
                if (m_bounds != null)
                {
                    m_heightChanges!.RemoveNonSaveable(this, m_bounds.Invalidate);
                    m_materialChanges!.RemoveNonSaveable(this, m_bounds.Invalidate);
                }
                m_manager.DesignationAdded.RemoveNonSaveable(this, OnDesignationChanged);
                m_manager.DesignationRemoved.RemoveNonSaveable(this, OnDesignationChanged);
                m_manager.DesignationUpdated.RemoveNonSaveable(this, OnDesignationChanged);
                m_gameLoopEvents.SyncUpdateStart.RemoveNonSaveable(this, OnSyncUpdateStart);
                m_gameLoopEvents.RenderUpdate.RemoveNonSaveable(this, OnRenderUpdate);
                m_capturedDesignations = null;
                m_published?.Dispose();
                m_published = null;
                if (m_fencePreviewMaterial != null)
                    UnityEngine.Object.Destroy(m_fencePreviewMaterial);
                if (m_timberMaterial != null)
                {
                    UnityEngine.Object.Destroy(m_timberMaterial.mainTexture);
                    UnityEngine.Object.Destroy(m_timberMaterial);
                }
                if (m_stopSignMaterial != null)
                    UnityEngine.Object.Destroy(m_stopSignMaterial);
                if (m_signMaterial != null)
                {
                    UnityEngine.Object.Destroy(m_signMaterial.mainTexture);
                    UnityEngine.Object.Destroy(m_signMaterial);
                }
                foreach (var material in m_fenceMaterials.Values)
                {
                    UnityEngine.Object.Destroy(material.mainTexture);
                    UnityEngine.Object.Destroy(material);
                }
                foreach (var material in m_materials.Values)
                {
                    Texture texture = material.mainTexture;
                    UnityEngine.Object.Destroy(material);
                    UnityEngine.Object.Destroy(texture);
                }
            }
        }
    }
}
