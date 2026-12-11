// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Mafi;
using Mafi.Core.Terrain;
using UnityEngine;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private sealed partial class MiningHazardOverlayRuntime
    {
        // Unity world units (two per horizontal terrain tile).
        private const float PostTop = 1.55f, TapeTop = 1.34f, TapeWidth = 0.20f;

        private const float PostHalfWidth = 0.09f;
        private const float TerminalWidthScale = 1.4f, TerminalExtraHeight = 0.2f;
        private const float SignSpacingTiles = 16f, SignWidth = 0.90f;
        private const float SignBoardGap = 0.16f, PlateThickness = 0.035f;
        private static readonly Vector2 PlainMetalUv = new(0.99f, 0.99f);

        private sealed class LandFence
        {
            public readonly List<Vector2> Anchors = new();
            public readonly HashSet<Vector2> Terminals = new();
            public readonly List<(Vector2 A, Vector2 B, DisturbancePattern Pattern)> Spans = new();
            public readonly Dictionary<Vector2, Vector3> Outward = new();
            public readonly Dictionary<Vector2, (bool Landslide, float Height)> Signs = new();

            public LandFence(FencePerimeter perimeter, TerrainManager terrain)
            {
                var paired = new HashSet<Vector2>();
                var ranges = new List<(int First, int Count)>();
                foreach (var loop in perimeter.Loops)
                {
                    int first = Spans.Count;
                    for (int i = 0; i < loop.Posts.Count; i++)
                    {
                        var a = loop.Posts[i];
                        var b = loop.Posts[(i + 1) % loop.Posts.Count];
                        if (!(loop.SpanPatterns[i] is DisturbancePattern pattern) || !IsDrySpan(a, b, terrain)) continue;
                        Spans.Add((a, b, pattern));
                        var normal = BoardNormal(a, b);
                        RecordEndpoint(a, normal);
                        RecordEndpoint(b, normal);
                    }
                    int count = Spans.Count - first;
                    if (count == 0) continue;
                    ranges.Add((first, count));
                    for (int i = first; i < Spans.Count; i++)
                    {
                        var incoming = Spans[i == first ? Spans.Count - 1 : i - 1];
                        var outgoing = Spans[i];
                        if (incoming.B != outgoing.A || !paired.Add(outgoing.A)) continue;
                        // The hazard is on the left of both directed boards. Bisect
                        // their right normals, giving short and long boards equal weight.
                        var bisector = BoardNormal(incoming.A, incoming.B) + BoardNormal(outgoing.A, outgoing.B);
                        if (bisector.sqrMagnitude > 0.000001f) Outward[outgoing.A] = bisector.normalized;
                    }
                }
                foreach (var range in ranges) PlaceSigns(range.First, range.Count, terrain);
                foreach (var span in Spans)
                {
                    ClearBoard(span.A, span.B);
                    ClearBoard(span.B, span.A);
                }

                void RecordEndpoint(Vector2 p, Vector3 normal)
                {
                    if (!Outward.ContainsKey(p))
                    {
                        Outward.Add(p, normal);
                        Anchors.Add(p);
                        Terminals.Add(p);
                    }
                    else if (Terminals.Remove(p))
                    {
                        // Clipping can leave two incident ends from different loops.
                        var bisector = Outward[p] + normal;
                        if (bisector.sqrMagnitude > 0.000001f) Outward[p] = bisector.normalized;
                    }
                }

                void ClearBoard(Vector2 post, Vector2 other)
                {
                    if (!Signs.TryGetValue(post, out var sign)) return;
                    float length = Vector2.Distance(post, other);
                    var ground = ToSurfacePoint(post, terrain);
                    float t = 1f / Mathf.CeilToInt(length);
                    var next = TapePoint(post, other, ground, ToSurfacePoint(other, terrain), t, terrain);
                    // Bound the rise of the adjacent board under the whole plate,
                    // including the offset of its face from the post axis.
                    float reach = SignWidth / 2 + PostHalfWidth * TerminalWidthScale + PlateThickness;
                    float rise = Mathf.Max(0, next.y - (ground.y + TapeTop)) * Mathf.Min(1, reach / (2 * length * t));
                    Signs[post] = (sign.Landslide, Mathf.Max(sign.Height, TapeTop + SignBoardGap + SignWidth / 2 + rise));
                }
            }

            private static Vector3 BoardNormal(Vector2 a, Vector2 b) =>
                new Vector3(b.y - a.y, 0, a.x - b.x).normalized;

            private void PlaceSigns(int first, int count, TerrainManager terrain)
            {
                int Index(int i) => first + i % count;
                int start = 0;
                while (start < count && Spans[Index(start + count - 1)].B == Spans[Index(start)].A) start++;
                bool closed = start == count;
                if (closed) start = 0;
                for (int run = start; run < start + count;)
                {
                    int end = run;
                    float length = 0;
                    do
                    {
                        var span = Spans[Index(end++)];
                        length += Vector2.Distance(span.A, span.B);
                    } while (end < start + count && Spans[Index(end - 1)].B == Spans[Index(end)].A);

                    // Balance the end gaps. An even count continues the alternating
                    // sequence around a closed rim when there is room for a pair.
                    int signs = Mathf.Max(1, Mathf.RoundToInt(length / SignSpacingTiles));
                    if (closed && signs > 1) signs = 2 * Mathf.Max(1, Mathf.RoundToInt(length / (2 * SignSpacingTiles)));
                    var candidates = new List<(Vector2 Post, float Distance)>();
                    float distance = 0;
                    for (int i = run; i < end && length >= 2; i++)
                    {
                        var span = Spans[Index(i)];
                        Consider(span.A, distance);
                        distance += Vector2.Distance(span.A, span.B);
                        if (i == end - 1) Consider(span.B, distance);
                    }
                    int nearest = 0;
                    for (int slot = 0; slot < signs && nearest < candidates.Count; slot++)
                    {
                        float target = length * (slot + 0.5f) / signs;
                        while (nearest + 1 < candidates.Count && Mathf.Abs(candidates[nearest + 1].Distance - target)
                            < Mathf.Abs(candidates[nearest].Distance - target)) nearest++;
                        var post = candidates[nearest++].Post;
                        if (!Signs.ContainsKey(post)) Signs.Add(post, (Signs.Count % 2 != 0, 0f));
                    }
                    run = end;

                    void Consider(Vector2 post, float d)
                    {
                        if (Signs.ContainsKey(post)) return;
                        var n = Outward[post];
                        var normal = new Vector2(n.x, n.z);
                        var half = new Vector2(-n.z, n.x) * (SignWidth / 4);
                        var center = post + normal * ((PostRadius(Terminals.Contains(post)) + PlateThickness / 2) / 2);
                        if (IsDrySpan(center - half, center + half, terrain, PlateThickness / 4)) candidates.Add((post, d));
                    }
                }
            }

            private static bool IsDrySpan(Vector2 a, Vector2 b, TerrainManager terrain,
                float margin = PostHalfWidth * TerminalWidthScale * 1.414214f / 2f)
            {
                // Include the stake footprint. The expanded unit square and segment
                // overlap if their projections overlap on x, y and the segment normal.
                var delta = b - a;
                float radius = (0.5f + margin) * (Mathf.Abs(delta.x) + Mathf.Abs(delta.y));
                for (int y = Mathf.FloorToInt(Mathf.Min(a.y, b.y) - margin); y <= Mathf.FloorToInt(Mathf.Max(a.y, b.y) + margin); y++)
                for (int x = Mathf.FloorToInt(Mathf.Min(a.x, b.x) - margin); x <= Mathf.FloorToInt(Mathf.Max(a.x, b.x) + margin); x++)
                {
                    if (Mathf.Abs(delta.x * (y + 0.5f - a.y) - delta.y * (x + 0.5f - a.x)) > radius) continue;
                    if (x < 0 || y < 0 || x + 1 >= terrain.TerrainSize.X || y + 1 >= terrain.TerrainSize.Y) return false;
                    var corner = new Tile2i(x, y);
                    if (Blocked(corner) || Blocked(corner.IncrementX) || Blocked(corner.IncrementY)
                        || Blocked(corner.IncrementX.IncrementY)) return false;
                }
                return true;

                bool Blocked(Tile2i corner) => terrain.IsOceanOrOnMapBoundary(terrain.GetTileIndex(corner));
            }
        }

        private Material? m_timberMaterial;
        private Material? m_signMaterial;
        private Material? m_stopSignMaterial;

        private static float PostRadius(bool terminal) => PostHalfWidth * (terminal ? TerminalWidthScale : 1f);

        private static Texture2D LoadPaintTexture(string resource, int width, int height, TextureWrapMode wrap)
        {
            using var source = typeof(AutoDepthDesignation).Assembly.GetManifestResourceStream("AutoTerrainDesignations." + resource)
                ?? throw new InvalidDataException($"Missing fence texture {resource}");
            using var reader = new BinaryReader(new GZipStream(source, CompressionMode.Decompress));
            var pixels = reader.ReadBytes(width * height * 3);
            if (pixels.Length != width * height * 3) throw new InvalidDataException($"Incomplete fence texture {resource}");
            var texture = new Texture2D(width, height, TextureFormat.RGB24, mipChain: true)
            {
                name = "ATD " + resource, hideFlags = HideFlags.DontSave,
                wrapMode = wrap, filterMode = FilterMode.Trilinear
            };
            texture.SetPixelData(pixels, 0);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return texture;
        }

        private Material SignMaterial(bool landslide)
        {
            if (m_signMaterial == null)
            {
                m_signMaterial = new Material(m_materials[DisturbancePattern.Cut].shader)
                {
                    name = "ATD Fence Signs", mainTexture = LoadPaintTexture("WarningSigns", 512, 256, TextureWrapMode.Clamp),
                    hideFlags = HideFlags.DontSave
                };
                m_signMaterial.SetFloat("_Glossiness", 0.1f);
            }
            if (landslide) return m_signMaterial;
            if (m_stopSignMaterial == null)
            {
                m_stopSignMaterial = new Material(m_signMaterial) { name = "ATD Matte Stop Sign", hideFlags = HideFlags.DontSave };
                m_stopSignMaterial.SetFloat("_Glossiness", 0f);
                m_stopSignMaterial.SetFloat("_SpecularHighlights", 0f);
                m_stopSignMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                m_stopSignMaterial.SetFloat("_GlossyReflections", 0f);
                m_stopSignMaterial.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            }
            return m_stopSignMaterial;
        }

        private Material TimberMaterial()
        {
            if (m_timberMaterial != null) return m_timberMaterial;
            using var reader = new BinaryReader(typeof(AutoDepthDesignation).Assembly
                .GetManifestResourceStream("AutoTerrainDesignations.RoughTimber128")
                ?? throw new InvalidDataException("Missing fence timber texture"));
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGB24, mipChain: true)
            {
                name = "KPIE Rough Timber", hideFlags = HideFlags.DontSave, filterMode = FilterMode.Trilinear
            };
            texture.SetPixelData(reader.ReadBytes(size * size * 3), 0);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            m_timberMaterial = new Material(m_materials[DisturbancePattern.Cut].shader)
            {
                name = "ATD Rough Timber Posts", mainTexture = texture, hideFlags = HideFlags.DontSave
            };
            m_timberMaterial.SetFloat("_Glossiness", 0.04f);
            return m_timberMaterial;
        }

        private Material FenceMaterial(DisturbancePattern pattern)
        {
            if (m_fenceMaterials.TryGetValue(pattern, out var material)) return material;
            // Four stripe periods share one seamless tile of dust and paint wear.
            material = new Material(m_materials[pattern].shader)
            {
                name = $"ATD {pattern} Warning Tape", hideFlags = HideFlags.DontSave,
                mainTexture = LoadPaintTexture($"Board.{pattern}", 512, 128, TextureWrapMode.Repeat),
                mainTextureScale = new Vector2(0.25f, 1)
            };
            material.SetFloat("_Glossiness", 0.06f);
            m_fenceMaterials.Add(pattern, material);
            return material;
        }

        private sealed class FenceLodChunk
        {
            public readonly LODGroup Group;
            public readonly List<Renderer>[] Levels = { new(), new(), new() };

            public FenceLodChunk(Transform parent, Vector2Int key)
            {
                var part = new GameObject($"Fence LOD {key}") { hideFlags = HideFlags.DontSave };
                part.transform.SetParent(parent, false);
                Group = part.AddComponent<LODGroup>();
            }

            public void Finish()
            {
                // Vertices are in world units under identity transforms. Use the
                // actual fence extent, including height, for a common reference.
                var bounds = Levels[0][0].GetComponent<MeshFilter>().sharedMesh.bounds;
                foreach (var renderer in Levels[0]) bounds.Encapsulate(renderer.GetComponent<MeshFilter>().sharedMesh.bounds);
                float radius = bounds.extents.magnitude;
                Group.SetLODs(new[] {
                    new LOD(1f / (30f + radius), Levels[0].ToArray()),
                    new LOD(1f / (85f + radius), Levels[1].ToArray()),
                    new LOD(0f, Levels[2].ToArray())
                });
                Group.localReferencePoint = bounds.center;
                Group.size = 2f; // Screen size of a representative stake.
            }
        }

        private IEnumerable<bool> BuildFence(View view, LandFence perimeter)
        {
            var terrain = m_manager.TerrainManager;
            Vector2Int Chunk(Vector2 p) => new((int)p.x / ChunkSize, (int)p.y / ChunkSize);
            var geometry = new FenceGeometry();
            var reduced = new FenceGeometry();
            var feet = new Dictionary<Vector2, Vector3>(perimeter.Anchors.Count);
            foreach (var group in perimeter.Anchors.GroupBy(Chunk))
            {
                foreach (var post in group)
                {
                    var ground = ToSurfacePoint(post, terrain);
                    feet.Add(post, ground);
                    bool terminal = perimeter.Terminals.Contains(post);
                    bool signed = perimeter.Signs.TryGetValue(post, out var sign);
                    float height = (signed ? sign.Height + 0.14f : PostTop) + (terminal ? TerminalExtraHeight : 0);
                    geometry.AddPost(ground, perimeter.Outward[post], PostRadius(terminal), height);
                    if (terminal || signed) reduced.AddPost(ground, perimeter.Outward[post], PostRadius(terminal), height);
                }
                geometry.Write(view.AddFenceMesh(group.Key, "Timber posts", TimberMaterial(), 0, 1));
                if (!reduced.Empty) reduced.Write(view.AddFenceMesh(group.Key, "Distant terminal and sign posts", TimberMaterial(), 2, 2));
                yield return true;
            }
            var samples = new List<Vector3>();
            var phases = new List<float>();
            foreach (var group in perimeter.Spans.GroupBy(s => (Chunk: Chunk((s.A + s.B) * 0.5f), s.Pattern)))
            {
                foreach (var (a, b, _) in group)
                {
                    int steps = Mathf.CeilToInt(Vector2.Distance(a, b));
                    var previous = feet[a] + Vector3.up * TapeTop;
                    samples.Clear(); phases.Clear();
                    samples.Add(previous); phases.Add(0f);
                    for (int i = 1; i <= steps; i++)
                    {
                        float t = (float)i / steps;
                        var next = TapePoint(a, b, feet[a], feet[b], t, terrain);
                        samples.Add(next);
                        phases.Add(phases[i - 1] + Vector3.Distance(previous, next) / 0.95f);
                        previous = next;
                    }
                    geometry.AddBoard(samples, phases, detailed: true);
                    reduced.AddBoard(samples, phases, detailed: false);
                }
                var material = FenceMaterial(group.Key.Pattern);
                geometry.Write(view.AddFenceMesh(group.Key.Chunk, $"Board {group.Key.Pattern}", material, 0, 0));
                reduced.Write(view.AddFenceMesh(group.Key.Chunk, $"Distant board {group.Key.Pattern}", material, 1, 2));
                yield return true;
            }
            foreach (var group in perimeter.Signs.GroupBy(s => (Chunk: Chunk(s.Key), s.Value.Landslide)))
            {
                foreach (var sign in group)
                {
                    var outward = perimeter.Outward[sign.Key];
                    var back = feet[sign.Key] + Vector3.up * sign.Value.Height
                        + outward * PostRadius(perimeter.Terminals.Contains(sign.Key));
                    geometry.AddSign(back, outward, sign.Value.Landslide, rim: true);
                    reduced.AddSign(back, outward, sign.Value.Landslide, rim: false);
                }
                var material = SignMaterial(group.Key.Landslide);
                geometry.Write(view.AddFenceMesh(group.Key.Chunk, "Sign plates", material, 0, 0));
                reduced.Write(view.AddFenceMesh(group.Key.Chunk, "Distant signs", material, 1, 2));
                yield return true;
            }
            foreach (var progress in view.FinishFenceLods()) yield return progress;
        }

        private static Vector3 TapePoint(Vector2 a, Vector2 b, Vector3 start, Vector3 end, float t, TerrainManager terrain)
        {
            var p = Vector3.Lerp(start, end, t) + Vector3.up * TapeTop;
            if (t > 0 && t < 1)
            {
                float ground = ToSurfacePoint(Vector2.Lerp(a, b, t), terrain).y;
                p.y = Mathf.Max(p.y - 0.12f * 4 * t * (1 - t), ground + TapeWidth + 0.05f);
            }
            return p;
        }

        private sealed class FenceGeometry
        {
            private readonly List<Vector3> m_vertices = new();
            private readonly List<Vector2> m_uv = new();
            private readonly List<int> m_triangles = new();
            public bool Empty => m_vertices.Count == 0;
            private static readonly Vector3[] PostCorners = {
                new(-1, 0, -1), new(-1, 0, 1),
                new(1, 0, 1), new(1, 0, -1)
            };

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u, float endU, float topV, float bottomV = 0)
            {
                int i = m_vertices.Count;
                m_vertices.Add(a); m_vertices.Add(b); m_vertices.Add(c); m_vertices.Add(d);
                m_uv.Add(new Vector2(u, bottomV)); m_uv.Add(new Vector2(endU, bottomV));
                m_uv.Add(new Vector2(endU, topV)); m_uv.Add(new Vector2(u, topV));
                m_triangles.Add(i); m_triangles.Add(i + 1); m_triangles.Add(i + 2);
                m_triangles.Add(i); m_triangles.Add(i + 2); m_triangles.Add(i + 3);
            }

            public void AddPost(Vector3 ground, Vector3 outward, float radius, float height)
            {
                var basePoint = ground - Vector3.up * 0.14f;
                var right = Vector3.Cross(Vector3.up, outward);
                Vector3 Corner(int i) => (right * PostCorners[i].x + outward * PostCorners[i].z) * radius;
                float faceWidth = 2 * radius / (height + 0.14f);
                var top = ground + Vector3.up * height;
                for (int i = 0; i < 4; i++)
                {
                    var a = Corner(i); var b = Corner((i + 1) % 4);
                    Quad(basePoint + a, basePoint + b, top + b, top + a, i * faceWidth, (i + 1) * faceWidth, 1f);
                }
                Quad(top + Corner(0), top + Corner(1), top + Corner(2), top + Corner(3), 0, 0.2f, 0.2f);
            }

            public void AddBoard(List<Vector3> samples, List<float> phases, bool detailed)
            {
                // Keep terrain crests. Across shallow sags a chord can sit at
                // most 1 cm (near) or 14 cm (distant) above the sampled board.
                for (int start = 0; start < samples.Count - 1;)
                {
                    int end = samples.Count - 1;
                    for (; end > start + 1; end--)
                    {
                        bool fits = true;
                        for (int i = start + 1; i < end; i++)
                        {
                            float h = Mathf.Lerp(samples[start].y, samples[end].y, (float)(i - start) / (end - start));
                            float difference = h - samples[i].y;
                            if (difference < -0.0001f || difference > (detailed ? 0.01f : 0.14f)) { fits = false; break; }
                        }
                        if (fits) break;
                    }
                    AddTape(samples[start], samples[end], phases[start], phases[end], detailed);
                    start = end;
                }
            }

            private void AddTape(Vector3 a, Vector3 b, float u, float endU, bool detailed)
            {
                var offset = Vector3.Cross(Vector3.up, b - a).normalized * 0.025f;
                var down = Vector3.down * TapeWidth;
                Quad(b + offset + down, a + offset + down, a + offset, b + offset, endU, u, 0.25f);
                Quad(a - offset + down, b - offset + down, b - offset, a - offset, u, endU, 0.30f, 0.05f);
                Quad(b + offset, a + offset, a - offset, b - offset, endU, u, 0.30f, 0.25f);
                if (detailed) Quad(a + offset + down, b + offset + down, b - offset + down, a - offset + down, u, endU, 0.05f);
            }

            public void AddSign(Vector3 back, Vector3 outward, bool landslide, bool rim)
            {
                var horizontal = Vector3.Cross(outward, Vector3.up);
                var thickness = outward * PlateThickness;
                var outline = landslide ? Triangle : Octagon;
                int first = m_vertices.Count;
                AddFace(back + thickness, horizontal, true);
                AddFace(back, -horizontal, false);
                if (!rim) return;
                for (int i = 0; i < outline.Length; i++)
                {
                    var a = m_vertices[first + i];
                    var b = m_vertices[first + (i + 1) % outline.Length];
                    Quad(b, a, a - thickness, b - thickness, PlainMetalUv.x, PlainMetalUv.x, PlainMetalUv.y, PlainMetalUv.y);
                }

                void AddFace(Vector3 origin, Vector3 across, bool printed)
                {
                    int start = m_vertices.Count;
                    foreach (var pixel in outline)
                    {
                        var uv = pixel / 256f;
                        m_vertices.Add(origin + SignWidth * (across * (uv.x - 0.5f) + Vector3.up * (uv.y - 0.5f)));
                        m_uv.Add(printed ? new Vector2((uv.x + (landslide ? 1 : 0)) * 0.5f, uv.y) : PlainMetalUv);
                    }
                    for (int i = 1; i < outline.Length - 1; i++)
                    {
                        m_triangles.Add(start); m_triangles.Add(start + i); m_triangles.Add(start + i + 1);
                    }
                }
            }

            // Clockwise in the upright sign atlas, with Unity's bottom-left UV origin.
            private static readonly Vector2[] Octagon = {
                new(76, 252), new(180, 252), new(252, 180), new(252, 76),
                new(180, 4), new(76, 4), new(4, 76), new(4, 180)
            };
            private static readonly Vector2[] Triangle = { new(128, 252), new(252, 8), new(4, 8) };

            public void Write(Mesh mesh)
            {
                mesh.SetVertices(m_vertices);
                mesh.SetUVs(0, m_uv);
                mesh.SetTriangles(m_triangles, 0);
                mesh.RecalculateNormals();
                m_vertices.Clear(); m_uv.Clear(); m_triangles.Clear();
            }
        }
    }
}
