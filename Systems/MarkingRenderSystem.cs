using System;
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Rendering;
using Game.Tools;
using IMT.Markings;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Scripting;

namespace IMT.Systems
{
    /// <summary>How markings are drawn (Options > Intersection Marking Tool).</summary>
    public enum RenderMode
    {
        /// <summary>Lit meshes lying on the road: shaded with the scene, hidden by vehicles.</summary>
        Paint,
        /// <summary>The game's tool overlay: always visible, unlit, drawn over vehicles.</summary>
        Overlay = 2,
        /// <summary>Boxes drawn with the game's decal shader: projected on the road like vanilla markings (default).</summary>
        Decal = 1,
    }

    /// <summary>
    /// Draws every marking near the camera, plus the tool's points and preview (always through the overlay).
    /// Paint builds one small mesh per line, cached per intersection and rebuilt only when its lines or its roads change.
    /// </summary>
    public partial class MarkingRenderSystem : GameSystemBase
    {
        private const float kMaxDistance = 1500f;
        /// <summary>Height of the paint above the computed road surface: enough to stay out of the asphalt, too little to see.</summary>
        private const float kLift = 0.03f;
        /// <summary>
        /// A decal box reaches this far above and below the computed road surface; the paint is projected on the road inside it, so the
        /// computed height only has to be within this margin. The top stays under the kerbs and sidewalks (20 cm up on usual roads),
        /// which share the road decal layer.
        /// </summary>
        private const float kDecalTop = 0.1f;
        private const float kDecalBottom = 0.75f;
        /// <summary>How far a merged decal box may stray from its ribbon: well inside the margin the box keeps around the road.</summary>
        private const float kMaxSag = 0.03f;
        private const OverlayRenderSystem.StyleFlags kProjected = OverlayRenderSystem.StyleFlags.Projected;

        private static readonly Color s_Point = new Color(1f, 1f, 1f, 0.9f);
        private static readonly Color s_PointHover = new Color(1f, 0.85f, 0.2f, 1f);
        private static readonly Color s_PointFirst = new Color(0.3f, 1f, 0.4f, 1f);
        private static readonly Color s_NodeHover = new Color(0.3f, 0.62f, 1f, 0.9f);
        private static readonly int s_BaseColor = Shader.PropertyToID("_BaseColor");

        private sealed class NodeMeshes
        {
            public int Hash;
            public float3 Origin;
            public bool Seen;
            public readonly List<Mesh> Meshes = new List<Mesh>();
            public readonly List<Color> Colors = new List<Color>();
            /// <summary>Decal mode: parent of the projection boxes, one renderer per straight piece of each line.</summary>
            public GameObject Root;
        }

        private OverlayRenderSystem m_Overlay;
        private MarkingToolSystem m_Tool;
        private EntityQuery m_MarkedNodes;
        private readonly List<NodePoint> m_Points = new List<NodePoint>();
        private readonly List<Stroke> m_Strokes = new List<Stroke>();
        private readonly MarkingSurface m_Surface = new MarkingSurface();
        private readonly Dictionary<Entity, NodeMeshes> m_Cache = new Dictionary<Entity, NodeMeshes>();
        private readonly List<Entity> m_Unseen = new List<Entity>();
        private readonly List<float3> m_Vertices = new List<float3>();
        private readonly List<int> m_Triangles = new List<int>();
        private readonly List<Vector3> m_MeshVertices = new List<Vector3>();
        private readonly List<Vector3> m_MeshNormals = new List<Vector3>();
        private readonly Material[] m_Materials = new Material[2];
        private readonly bool[] m_MaterialFailed = new bool[2];
        private MaterialPropertyBlock m_Block;
        private Mesh m_Cube;
        private int m_ErrorCount;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Tool = World.GetOrCreateSystemManaged<MarkingToolSystem>();
            m_MarkedNodes = GetEntityQuery(ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<Node>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_Block = new MaterialPropertyBlock();
        }

        [Preserve]
        protected override void OnDestroy()
        {
            foreach (NodeMeshes meshes in m_Cache.Values) Release(meshes);
            m_Cache.Clear();
            foreach (Material material in m_Materials)
            {
                if (material != null) UnityEngine.Object.Destroy(material);
            }
            base.OnDestroy();
        }

        [Preserve]
        protected override void OnUpdate()
        {
            bool toolActive = m_Tool.IsActive;
            if (!toolActive && m_MarkedNodes.IsEmptyIgnoreFilter && m_Cache.Count == 0) return;
            try
            {
                OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle dependencies);
                dependencies.Complete();
                DrawMarkings(buffer);
                if (toolActive) DrawTool(buffer);
            }
            catch (Exception e)
            {
                if (m_ErrorCount++ < 10) Mod.log.Error(e, "Marking rendering failed");
            }
        }

        /// <summary>The material of a mesh mode, or null when its shader is missing (the overlay is used instead).</summary>
        private Material GetMaterial(RenderMode mode)
        {
            if (mode == RenderMode.Overlay) return null;
            int index = (int)mode;
            if (m_Materials[index] != null || m_MaterialFailed[index]) return m_Materials[index];
            string shaderName = mode == RenderMode.Paint ? "HDRP/Lit" : "BH/Decals/DefaultDecalShader";
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                m_MaterialFailed[index] = true;
                Mod.log.Warn($"Shader '{shaderName}' not found: markings fall back to the overlay in {mode} mode.");
                return null;
            }
            var material = new Material(shader) { name = "IMT " + mode, hideFlags = HideFlags.HideAndDontSave };
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.15f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            // The game's own road markings are decals projected on every surface whose layer they target (terrain, roads, buildings).
            // Declaring our paint as a vehicle surface keeps them off it.
            material.SetFloat("colossal_DecalLayerMask", math.asfloat((uint)(mode == RenderMode.Paint ? DecalLayers.Vehicles : DecalLayers.Roads)));
            if (mode == RenderMode.Decal)
            {
                // Same setup as the Curbside mod's road decals, known to project on roads only.
                // The projection box is the mesh bounds (our unit cube).
                material.enableInstancing = false;
                material.SetVector("colossal_MeshSize", new Vector4(1f, 1f, 1f, 0f));
                material.SetVector("colossal_TextureArea", new Vector4(0f, 0f, 1f, 1f));
                material.SetFloat("colossal_LodDistanceFactor", 1f);
                foreach (string texture in new[] { "_BaseColorMap", "_MainTex" })
                {
                    if (material.HasProperty(texture)) material.SetTexture(texture, Texture2D.whiteTexture);
                }
                // The shipped shader only keeps the variant with every feature on: the colour masks restrict it to albedo.
                foreach (string keyword in new[] { "_MATERIAL_AFFECTS_ALBEDO", "_MATERIAL_AFFECTS_NORMAL", "_MATERIAL_AFFECTS_MASKMAP" }) material.EnableKeyword(keyword);
                material.DisableKeyword("ENABLE_VT");
                material.SetFloat("_AffectAlbedo", 1f);
                foreach (string property in new[] { "_AffectNormal", "_AffectMetal", "_AffectAO", "_AffectSmoothness", "_NormalOpacity", "_MetallicOpacity", "_DecalColorMask1", "_DecalColorMask2", "_DecalColorMask3" }) material.SetFloat(property, 0f);
                material.SetFloat("_DecalColorMask0", 15f);
                material.SetFloat("_DecalStencilRef", 16f);
                material.SetFloat("_DecalStencilWriteMask", 16f);
                material.SetShaderPassEnabled("DBufferProjector", false);
                material.SetShaderPassEnabled("DBufferMesh", true);
                material.SetShaderPassEnabled("DecalProjectorForwardEmissive", false);
            }
            var properties = new List<string>();
            for (int i = 0; i < shader.GetPropertyCount(); i++) properties.Add(shader.GetPropertyName(i) + ":" + shader.GetPropertyType(i));
            Mod.log.Info($"Marking material created with shader '{shaderName}'. Properties: {string.Join(", ", properties)}. Keywords: {string.Join(", ", material.shaderKeywords)}");
            return m_Materials[index] = material;
        }

        private void DrawMarkings(OverlayRenderSystem.Buffer buffer)
        {
            Camera camera = Camera.main;
            if (camera == null) return;
            float3 cameraPosition = camera.transform.position;
            Material material = GetMaterial(Mod.Setting != null ? Mod.Setting.RenderMode : RenderMode.Overlay);

            foreach (NodeMeshes meshes in m_Cache.Values) meshes.Seen = false;

            using (NativeArray<Entity> nodes = m_MarkedNodes.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity node in nodes)
                {
                    float3 nodePosition = EntityManager.GetComponentData<Node>(node).m_Position;
                    if (math.distance(nodePosition, cameraPosition) > kMaxDistance) continue;
                    // ponytail: the points of every intersection in range are re-read each frame (cheap: a few component lookups per road);
                    // drive this from the node's Updated tag if a heavily marked city ever shows up in the profiler.
                    m_Points.Clear();
                    MarkingPoints.GetNodePoints(EntityManager, node, m_Points);
                    DynamicBuffer<MarkingLine> lines = EntityManager.GetBuffer<MarkingLine>(node, true);
                    if (material == null) DrawOverlay(buffer, lines);
                    else DrawMeshes(node, nodePosition, lines, material);
                }
            }

            m_Unseen.Clear();
            foreach (KeyValuePair<Entity, NodeMeshes> pair in m_Cache)
            {
                if (!pair.Value.Seen) m_Unseen.Add(pair.Key);
            }
            foreach (Entity node in m_Unseen)
            {
                Release(m_Cache[node]);
                m_Cache.Remove(node);
            }
        }

        /// <summary>Strokes of a line, or false when one of its points no longer exists (road rebuilt with fewer lanes, or removed).</summary>
        private bool GetStrokes(MarkingLine line)
        {
            m_Strokes.Clear();
            if (!MarkingPoints.TryFind(m_Points, line.m_EdgeA, line.m_IndexA, out MarkingPoint a) || !MarkingPoints.TryFind(m_Points, line.m_EdgeB, line.m_IndexB, out MarkingPoint b)) return false;
            MarkingStrokes.GetStrokes(line.m_Style, line.m_Width, line.m_Dash, line.m_Gap, a, b, line.m_EdgeA == line.m_EdgeB, m_Strokes);
            return true;
        }

        private void DrawOverlay(OverlayRenderSystem.Buffer buffer, DynamicBuffer<MarkingLine> lines)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                if (GetStrokes(lines[i])) DrawStrokes(buffer, lines[i].m_Color);
            }
        }

        private void DrawStrokes(OverlayRenderSystem.Buffer buffer, Color color)
        {
            foreach (Stroke stroke in m_Strokes)
            {
                if (stroke.Dash > 0f) buffer.DrawDashedCurve(color, color, 0f, kProjected, stroke.Curve, stroke.Width, stroke.Dash, stroke.Gap);
                else buffer.DrawCurve(color, color, 0f, kProjected, stroke.Curve, stroke.Width);
            }
        }

        private void DrawMeshes(Entity node, float3 origin, DynamicBuffer<MarkingLine> lines, Material material)
        {
            if (!m_Cache.TryGetValue(node, out NodeMeshes meshes)) m_Cache[node] = meshes = new NodeMeshes { Hash = int.MinValue };
            meshes.Seen = true;
            bool decals = material == m_Materials[(int)RenderMode.Decal];
            // The mode is part of the hash: switching it in the options rebuilds (or removes) the decal objects.
            int hash = GetHash(lines) ^ (decals ? 0x5bd1e995 : 0);
            if (hash != meshes.Hash)
            {
                meshes.Hash = hash;
                meshes.Origin = origin;
                Release(meshes);
                MarkingPoints.GetSurface(EntityManager, node, m_Surface);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!GetStrokes(lines[i])) continue;
                    Mesh mesh = BuildMesh(origin);
                    if (mesh == null) continue;
                    meshes.Meshes.Add(mesh);
                    meshes.Colors.Add(lines[i].m_Color);
                    if (decals) AddBoxes(meshes, origin, lines[i].m_Color, material);
                }
            }

            // Decals are real renderers (below): the decal pass needs their per-object matrices, which a drawn mesh does not get.
            if (decals) return;
            Matrix4x4 matrix = Matrix4x4.Translate(meshes.Origin);
            for (int i = 0; i < meshes.Meshes.Count; i++)
            {
                Color color = meshes.Colors[i];
                color.a = 1f;
                m_Block.SetColor(s_BaseColor, color);
                Graphics.DrawMesh(meshes.Meshes[i], matrix, material, 0, null, 0, m_Block, ShadowCastingMode.Off, true);
            }
        }

        /// <summary>One renderer per projection box of the line just built, set up like the Curbside mod's road decals.</summary>
        private void AddBoxes(NodeMeshes meshes, float3 origin, Color color, Material material)
        {
            if (meshes.Root == null) meshes.Root = new GameObject("IMT markings") { hideFlags = HideFlags.HideAndDontSave };
            color.a = 1f;
            m_Block.SetColor(s_BaseColor, color);
            foreach (Matrix4x4 box in GetBoxes(origin))
            {
                var go = new GameObject("IMT decal") { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(meshes.Root.transform, false);
                go.transform.SetPositionAndRotation(box.GetColumn(3), box.rotation);
                go.transform.localScale = box.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = GetCube();
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.SetPropertyBlock(m_Block);
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                // The rendering layer of the box is what keeps the decal on roads and off vehicles.
                renderer.renderingLayerMask = (uint)DecalLayers.Roads;
            }
        }

        /// <summary>Changes whenever a line or a point of the intersection changes.</summary>
        private int GetHash(DynamicBuffer<MarkingLine> lines)
        {
            unchecked
            {
                uint hash = (uint)lines.Length;
                for (int i = 0; i < lines.Length; i++)
                {
                    MarkingLine line = lines[i];
                    Color32 c = line.m_Color;
                    hash = hash * 31 + (uint)line.m_EdgeA.Index;
                    hash = hash * 31 + (uint)line.m_EdgeB.Index;
                    hash = hash * 31 + (uint)(line.m_IndexA | (line.m_IndexB << 8) | ((int)line.m_Style << 16));
                    hash = hash * 31 + (uint)(c.r | (c.g << 8) | (c.b << 16));
                    hash = hash * 31 + math.hash(new float3(line.m_Width, line.m_Dash, line.m_Gap));
                }
                foreach (NodePoint point in m_Points) hash = hash * 31 + math.hash(point.Point.Position);
                return (int)hash;
            }
        }

        /// <summary>One mesh from the current strokes, relative to the origin; null when there is nothing to draw.</summary>
        private Mesh BuildMesh(float3 origin)
        {
            m_Vertices.Clear();
            m_Triangles.Clear();
            foreach (Stroke stroke in m_Strokes) MarkingMesh.AddStroke(stroke, origin, kLift, m_Vertices, m_Triangles, m_Surface);
            if (m_Triangles.Count == 0) return null;
            m_MeshVertices.Clear();
            m_MeshNormals.Clear();
            foreach (float3 vertex in m_Vertices)
            {
                m_MeshVertices.Add(vertex);
                m_MeshNormals.Add(Vector3.up);
            }
            var mesh = new Mesh { name = "IMT marking", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(m_MeshVertices);
            mesh.SetNormals(m_MeshNormals);
            mesh.SetTriangles(m_Triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void Release(NodeMeshes meshes)
        {
            foreach (Mesh mesh in meshes.Meshes) UnityEngine.Object.Destroy(mesh);
            meshes.Meshes.Clear();
            meshes.Colors.Clear();
            if (meshes.Root != null) UnityEngine.Object.Destroy(meshes.Root);
            meshes.Root = null;
        }

        /// <summary>
        /// Projection boxes covering the ribbons just built by <see cref="BuildMesh"/>. Each ribbon quad is 12 indices starting at its first
        /// vertex; consecutive quads are merged into one box while it stays on the ribbon (a long box over a domed intersection
        /// would sink its middle under the asphalt).
        /// </summary>
        private List<Matrix4x4> GetBoxes(float3 origin)
        {
            var boxes = new List<Matrix4x4>();
            int start = -1, end = -1;
            for (int k = 0; k <= m_Triangles.Count; k += 12)
            {
                int quad = k < m_Triangles.Count ? m_Triangles[k] : -1;
                if (start >= 0 && quad == end && IsStraight(start, quad + 2))
                {
                    end = quad + 2;
                    continue;
                }
                if (start >= 0)
                {
                    float3 from = (m_Vertices[start] + m_Vertices[start + 1]) * 0.5f, to = (m_Vertices[end] + m_Vertices[end + 1]) * 0.5f;
                    var scale = new Vector3(math.distance(m_Vertices[start], m_Vertices[start + 1]), kDecalTop + kDecalBottom, math.distance(from, to));
                    boxes.Add(Matrix4x4.TRS(origin + (from + to) * 0.5f + new float3(0f, (kDecalTop - kDecalBottom) * 0.5f - kLift, 0f), Quaternion.LookRotation(to - from, Vector3.up), scale));
                }
                start = quad;
                end = quad + 2;
            }
            return boxes;
        }

        /// <summary>True when every ribbon centre point between the two vertex pairs is within <see cref="kMaxSag"/> of the line joining them.</summary>
        private bool IsStraight(int from, int to)
        {
            float3 a = Centre(from), direction = math.normalizesafe(Centre(to) - a);
            for (int i = from + 2; i < to; i += 2)
            {
                if (math.length(math.cross(Centre(i) - a, direction)) > kMaxSag) return false;
            }
            return true;
        }

        private float3 Centre(int pair) => (m_Vertices[pair] + m_Vertices[pair + 1]) * 0.5f;

        /// <summary>Unit cube centred on the origin, faces wound outwards like the Curbside mod's decal volume (one winding only).</summary>
        private Mesh GetCube()
        {
            if (m_Cube != null) return m_Cube;
            var vertices = new List<Vector3>();
            for (int i = 0; i < 8; i++) vertices.Add(new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f));
            int[] faces = { 0, 1, 3, 2, 4, 6, 7, 5, 0, 4, 5, 1, 2, 3, 7, 6, 0, 2, 6, 4, 1, 5, 7, 3 };
            var triangles = new List<int>();
            for (int f = 0; f < faces.Length; f += 4)
            {
                int a = faces[f], b = faces[f + 1], c = faces[f + 2], d = faces[f + 3];
                triangles.AddRange(new[] { a, c, b, a, d, c });
            }
            m_Cube = new Mesh { name = "IMT decal box", hideFlags = HideFlags.HideAndDontSave };
            m_Cube.SetVertices(vertices);
            m_Cube.SetTriangles(triangles, 0);
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            for (int i = 0; i < 8; i++)
            {
                normals.Add(Vector3.up);
                tangents.Add(new Vector4(1f, 0f, 0f, 1f));
            }
            m_Cube.SetNormals(normals);
            m_Cube.SetTangents(tangents);
            m_Cube.RecalculateBounds();
            return m_Cube;
        }

        private void DrawTool(OverlayRenderSystem.Buffer buffer)
        {
            if (m_Tool.HoveredNode != Entity.Null && EntityManager.HasComponent<Node>(m_Tool.HoveredNode))
            {
                buffer.DrawCircle(s_NodeHover, default, 0.5f, kProjected, new float2(0f, 1f), EntityManager.GetComponentData<Node>(m_Tool.HoveredNode).m_Position, 12f);
            }

            List<NodePoint> points = m_Tool.Points;
            for (int i = 0; i < points.Count; i++)
            {
                Color color = i == m_Tool.FirstPoint ? s_PointFirst : i == m_Tool.HoveredPoint ? s_PointHover : s_Point;
                buffer.DrawCircle(color, new Color(color.r, color.g, color.b, 0.25f), 0.12f, kProjected, new float2(0f, 1f), points[i].Point.Position, 0.9f);
            }

            // Preview of the line the next click would create.
            int first = m_Tool.FirstPoint, hovered = m_Tool.HoveredPoint;
            if (first >= 0 && hovered >= 0 && first != hovered && first < points.Count)
            {
                m_Strokes.Clear();
                MarkingStrokes.GetStrokes(m_Tool.Style, m_Tool.Width, m_Tool.Dash, m_Tool.Gap, points[first].Point, points[hovered].Point, points[first].Edge == points[hovered].Edge, m_Strokes);
                Color color = m_Tool.Color;
                color.a *= 0.6f;
                DrawStrokes(buffer, color);
            }
        }

        [Preserve]
        public MarkingRenderSystem()
        {
        }
    }
}
