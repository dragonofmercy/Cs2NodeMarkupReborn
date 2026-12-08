using System;
using System.Collections.Generic;
using Colossal.Mathematics;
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
        /// <summary>The game's tool overlay: always visible, unlit, drawn over vehicles.</summary>
        Overlay = 2,
        /// <summary>Boxes drawn with the game's decal shader: projected on the road like vanilla markings (default). 0 was Paint, now Decal.</summary>
        Decal = 1,
    }

    /// <summary>
    /// Draws every marking near the camera, plus the tool's points and preview (always through the overlay).
    /// Decal boxes are cached per intersection and rebuilt only when its lines or its roads change.
    /// </summary>
    public partial class MarkingRenderSystem : GameSystemBase
    {
        private const float kMaxDistance = 1500f;
        /// <summary>
        /// A decal box reaches this far above and below the computed road surface; the paint is projected on the road inside it, so the
        /// computed height only has to be within this margin. The top stays under the kerbs and sidewalks (20 cm up on usual roads),
        /// which share the road decal layer.
        /// </summary>
        private const float kDecalTop = 0.1f;
        private const float kDecalBottom = 0.75f;
        /// <summary>How far a merged decal box may stray from its ribbon: well inside the margin the box keeps around the road.</summary>
        private const float kMaxSag = 0.03f;
        /// <summary>
        /// How far the markings outside the selection are blended towards the asphalt, so the selected parts show their real look
        /// (the decal shader ignores alpha).
        /// </summary>
        private const float kDimmed = 0.6f;
        /// <summary>Opacity of hidden parts while editing (overlay, which honours alpha).</summary>
        private const float kHiddenOpacity = 0.15f;
        private static readonly Color s_Asphalt = new Color(0.2f, 0.2f, 0.2f, 1f);
        private const OverlayRenderSystem.StyleFlags kProjected = OverlayRenderSystem.StyleFlags.Projected;

        private static readonly Color s_Point = new Color(1f, 1f, 1f, 0.9f);
        private static readonly Color s_PointHover = new Color(1f, 0.85f, 0.2f, 1f);
        private static readonly Color s_PointFirst = new Color(0.3f, 1f, 0.4f, 1f);
        private static readonly Color s_NodeHover = new Color(0.3f, 0.62f, 1f, 0.9f);
        private static readonly int s_BaseColor = Shader.PropertyToID("_BaseColor");

        private sealed class NodeDecals
        {
            public int Hash;
            public bool Seen;
            /// <summary>Parent of the projection boxes, one renderer per straight piece of each line.</summary>
            public GameObject Root;
            public readonly List<DecalBox> Boxes = new List<DecalBox>();
            /// <summary>Focus the boxes are coloured for (see <see cref="GetFocus"/>); NaN forces a refresh.</summary>
            public float3 Focus = float.NaN;
        }

        private struct DecalBox
        {
            public MeshRenderer Renderer;
            public Color Color;
            public int Line;
            public float Middle;
        }

        private OverlayRenderSystem m_Overlay;
        private MarkingToolSystem m_Tool;
        private EntityQuery m_MarkedNodes;
        private readonly List<NodePoint> m_Points = new List<NodePoint>();
        private readonly List<Stroke> m_Strokes = new List<Stroke>();
        private readonly List<LinePart> m_Parts = new List<LinePart>();
        private readonly MarkingSurface m_Surface = new MarkingSurface();
        private readonly Dictionary<Entity, NodeDecals> m_Cache = new Dictionary<Entity, NodeDecals>();
        private readonly List<Entity> m_Unseen = new List<Entity>();
        private readonly List<float3> m_Vertices = new List<float3>();
        private readonly List<int> m_Triangles = new List<int>();
        private readonly List<float4> m_Crosses = new List<float4>(); // xyz centre, w angle
        private Material m_Material;
        private bool m_MaterialFailed;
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
            foreach (NodeDecals meshes in m_Cache.Values) Release(meshes);
            m_Cache.Clear();
            if (m_Material != null) UnityEngine.Object.Destroy(m_Material);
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

        /// <summary>The decal material, or null when its shader is missing (the overlay is used instead).</summary>
        private Material GetMaterial()
        {
            if (m_Material != null || m_MaterialFailed) return m_Material;
            const string shaderName = "BH/Decals/DefaultDecalShader";
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                m_MaterialFailed = true;
                Mod.log.Warn($"Shader '{shaderName}' not found: markings fall back to the overlay.");
                return null;
            }
            // Road decal setup, known to project on roads only. The projection box is the mesh bounds (our unit cube).
            var material = new Material(shader) { name = "IMT Decal", hideFlags = HideFlags.HideAndDontSave, enableInstancing = false };
            material.SetFloat("colossal_DecalLayerMask", math.asfloat((uint)DecalLayers.Roads));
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
            var properties = new List<string>();
            for (int i = 0; i < shader.GetPropertyCount(); i++) properties.Add(shader.GetPropertyName(i) + ":" + shader.GetPropertyType(i));
            Mod.log.Info($"Marking material created with shader '{shaderName}'. Properties: {string.Join(", ", properties)}. Keywords: {string.Join(", ", material.shaderKeywords)}");
            return m_Material = material;
        }

        private void DrawMarkings(OverlayRenderSystem.Buffer buffer)
        {
            Camera camera = Camera.main;
            if (camera == null) return;
            float3 cameraPosition = camera.transform.position;
            Material material = Mod.Setting != null && Mod.Setting.RenderMode != RenderMode.Overlay ? GetMaterial() : null;

            foreach (NodeDecals meshes in m_Cache.Values) meshes.Seen = false;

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
                    bool hasSegments = EntityManager.HasBuffer<MarkingSegment>(node);
                    DynamicBuffer<MarkingSegment> segments = hasSegments ? EntityManager.GetBuffer<MarkingSegment>(node, true) : default;
                    if (material == null)
                    {
                        m_Parts.Clear();
                        MarkingLayout.Build(lines, hasSegments, segments, m_Points, m_Parts);
                        DrawOverlay(buffer, GetFocus(node));
                    }
                    else DrawDecals(node, nodePosition, lines, hasSegments, segments, material);
                }
            }

            m_Unseen.Clear();
            foreach (KeyValuePair<Entity, NodeDecals> pair in m_Cache)
            {
                if (!pair.Value.Seen) m_Unseen.Add(pair.Key);
            }
            foreach (Entity node in m_Unseen)
            {
                Release(m_Cache[node]);
                m_Cache.Remove(node);
            }
        }

        private void DrawOverlay(OverlayRenderSystem.Buffer buffer, float3 focus)
        {
            foreach (LinePart part in m_Parts)
            {
                m_Strokes.Clear();
                MarkingLayout.GetStrokes(part, m_Strokes);
                Color color = part.Look.Color;
                if (!InFocus(focus, part.Line, (part.Range.x + part.Range.y) * 0.5f)) color = Dim(color);
                DrawStrokes(buffer, color);
            }
        }

        /// <summary>(line, from, to) of the tool's selection when it is on this intersection, else line -1: the rest is dimmed.</summary>
        private float3 GetFocus(Entity node)
        {
            if (!m_Tool.IsActive || !m_Tool.EditMode || node != m_Tool.SelectedNode || !m_Tool.HasSelection) return new float3(-1f, 0f, 0f);
            return new float3(m_Tool.SelectedLine, m_Tool.SelectionRange);
        }

        private static Color Dim(Color color) => new Color(Mathf.Lerp(color.r, s_Asphalt.r, kDimmed), Mathf.Lerp(color.g, s_Asphalt.g, kDimmed), Mathf.Lerp(color.b, s_Asphalt.b, kDimmed), color.a);

        private static bool InFocus(float3 focus, int line, float middle) => focus.x < 0f || (line == (int)focus.x && focus.y <= middle && middle <= focus.z);

        /// <summary>Recolours the cached boxes of an intersection when the focus changes.</summary>
        private void ApplyFocus(NodeDecals decals, float3 focus)
        {
            if (math.all(focus == decals.Focus)) return;
            decals.Focus = focus;
            foreach (DecalBox box in decals.Boxes)
            {
                Color color = InFocus(focus, box.Line, box.Middle) ? box.Color : Dim(box.Color);
                m_Block.SetColor(s_BaseColor, color);
                box.Renderer.SetPropertyBlock(m_Block);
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

        private void DrawDecals(Entity node, float3 origin, DynamicBuffer<MarkingLine> lines, bool hasSegments, DynamicBuffer<MarkingSegment> segments, Material material)
        {
            if (!m_Cache.TryGetValue(node, out NodeDecals decals)) m_Cache[node] = decals = new NodeDecals { Hash = int.MinValue };
            decals.Seen = true;
            int hash = GetHash(lines, hasSegments, segments);
            if (hash != decals.Hash) Rebuild(decals, hash, node, origin, lines, hasSegments, segments, material);
            ApplyFocus(decals, GetFocus(node));
        }

        private void Rebuild(NodeDecals decals, int hash, Entity node, float3 origin, DynamicBuffer<MarkingLine> lines, bool hasSegments, DynamicBuffer<MarkingSegment> segments, Material material)
        {
            decals.Hash = hash;
            Release(decals);
            MarkingPoints.GetSurface(EntityManager, node, m_Surface);
            m_Parts.Clear();
            MarkingLayout.Build(lines, hasSegments, segments, m_Points, m_Parts);
            foreach (LinePart part in m_Parts)
            {
                m_Strokes.Clear();
                MarkingLayout.GetStrokes(part, m_Strokes);
                if (BuildRibbons(origin)) AddBoxes(decals, origin, part, material);
            }
        }

        /// <summary>One renderer per projection box of the line just built, set up as road decals.</summary>
        private void AddBoxes(NodeDecals decals, float3 origin, LinePart part, Material material)
        {
            if (decals.Root == null) decals.Root = new GameObject("IMT markings") { hideFlags = HideFlags.HideAndDontSave };
            Color color = part.Look.Color;
            color.a = 1f;
            m_Block.SetColor(s_BaseColor, color);
            foreach (Matrix4x4 box in GetBoxes(origin))
            {
                var go = new GameObject("IMT decal") { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(decals.Root.transform, false);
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
                decals.Boxes.Add(new DecalBox { Renderer = renderer, Color = color, Line = part.Line, Middle = (part.Range.x + part.Range.y) * 0.5f });
            }
        }

        /// <summary>Changes whenever a line or a point of the intersection changes.</summary>
        private int GetHash(DynamicBuffer<MarkingLine> lines, bool hasSegments, DynamicBuffer<MarkingSegment> segments)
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
                for (int i = 0; hasSegments && i < segments.Length; i++)
                {
                    MarkingSegment s = segments[i];
                    Color32 c = s.m_Color;
                    hash = hash * 31 + (uint)s.m_EdgeA.Index;
                    hash = hash * 31 + (uint)s.m_EdgeB.Index;
                    hash = hash * 31 + (uint)(s.m_IndexA | (s.m_IndexB << 8) | ((int)s.m_Style << 16) | (s.m_Hidden ? 1 << 24 : 0));
                    hash = hash * 31 + (uint)(c.r | (c.g << 8) | (c.b << 16));
                    hash = hash * 31 + math.hash(new float3(s.m_Width, s.m_Dash, s.m_Gap));
                    hash = hash * 31 + math.hash(new float2(s.m_From, s.m_To));
                }
                foreach (NodePoint point in m_Points) hash = hash * 31 + math.hash(point.Point.Position);
                return (int)hash;
            }
        }

        /// <summary>Ribbons of the current strokes (relative to the origin, laid on the surface); false when there is nothing to draw.</summary>
        private bool BuildRibbons(float3 origin)
        {
            m_Vertices.Clear();
            m_Triangles.Clear();
            foreach (Stroke stroke in m_Strokes) MarkingMesh.AddStroke(stroke, origin, m_Vertices, m_Triangles, m_Surface);
            return m_Triangles.Count > 0;
        }

        private static void Release(NodeDecals decals)
        {
            if (decals.Root != null) UnityEngine.Object.Destroy(decals.Root);
            decals.Root = null;
            decals.Boxes.Clear();
            decals.Focus = float.NaN;
        }

        /// <summary>
        /// Projection boxes covering the ribbons just built by <see cref="BuildRibbons"/>. Each ribbon quad is 12 indices starting at its first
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
                    boxes.Add(Matrix4x4.TRS(origin + (from + to) * 0.5f + new float3(0f, (kDecalTop - kDecalBottom) * 0.5f, 0f), Quaternion.LookRotation(to - from, Vector3.up), scale));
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

        /// <summary>Unit cube centred on the origin, faces wound outwards (one winding only).</summary>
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
            if (m_Tool.EditMode)
            {
                // Hidden parts as a ghost of their look so they can be found again, then the hovered part; the selection shows by dimming the rest.
                List<LinePart> parts = m_Tool.Parts;
                foreach (LinePart part in parts)
                {
                    if (!part.Selectable || !part.Look.Hidden) continue;
                    LinePart ghost = part;
                    ghost.Look.Hidden = false;
                    m_Strokes.Clear();
                    MarkingLayout.GetStrokes(ghost, m_Strokes);
                    Color color = ghost.Look.Color;
                    color.a = kHiddenOpacity;
                    DrawStrokes(buffer, color);
                }
                if (m_Tool.HoveredPart >= 0 && m_Tool.HoveredPart < parts.Count) DrawPartOutline(buffer, parts[m_Tool.HoveredPart].Axis, parts[m_Tool.HoveredPart].Range, parts[m_Tool.HoveredPart].Look, s_PointHover);

                // The pending marker and both ends of the selection are crosses; the other edge markers as the drawing points, crossings smaller.
                List<Anchor> anchors = m_Tool.Anchors;
                m_Crosses.Clear();
                if (m_Tool.FirstAnchor >= 0 && m_Tool.FirstAnchor < anchors.Count) m_Crosses.Add(new float4(anchors[m_Tool.FirstAnchor].Position, 0f));
                if (m_Tool.HasSelection)
                {
                    Bezier4x3 axis = parts[m_Tool.SelectedParts[0]].Axis;
                    float2 range = m_Tool.SelectionRange;
                    m_Crosses.Add(new float4(MathUtils.Position(axis, range.x), GetAngle(axis, range.x)));
                    m_Crosses.Add(new float4(MathUtils.Position(axis, range.y), GetAngle(axis, range.y)));
                }
                for (int i = 0; i < anchors.Count; i++)
                {
                    if (IsCrossed(anchors[i].Position)) continue;
                    Color color = i == m_Tool.HoveredAnchor ? s_PointHover : s_Point;
                    buffer.DrawCircle(color, new Color(color.r, color.g, color.b, 0.25f), 0.12f, kProjected, new float2(0f, 1f), anchors[i].Position, i < points.Count ? 0.9f : 0.6f);
                }
                foreach (float4 cross in m_Crosses) DrawCross(buffer, cross.xyz, cross.w);
                return;
            }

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

        private bool IsCrossed(float3 position)
        {
            foreach (float4 cross in m_Crosses)
            {
                if (math.distance(cross.xz, position.xz) < MarkingAnchors.kMergeDistance) return true;
            }
            return false;
        }

        /// <summary>Direction of the line at t, in radians on the ground plane: the cross is turned to sit square on it.</summary>
        private static float GetAngle(Bezier4x3 axis, float t)
        {
            float2 tangent = MathUtils.Tangent(axis, t).xz;
            return math.atan2(tangent.y, tangent.x);
        }

        private static void DrawCross(OverlayRenderSystem.Buffer buffer, float3 center, float angle)
        {
            const float arm = 0.7f;
            for (int k = 0; k < 2; k++)
            {
                float a = angle + math.PI * (k + 0.5f) * 0.5f;
                var offset = new float3(math.cos(a), 0f, math.sin(a)) * arm;
                buffer.DrawCurve(s_PointFirst, s_PointFirst, 0f, kProjected, NetUtils.StraightCurve(center - offset, center + offset), 0.2f);
            }
        }

        private static void DrawPartOutline(OverlayRenderSystem.Buffer buffer, Bezier4x3 axis, float2 range, LineLook look, Color color)
        {
            LineStyle style = look.Style;
            bool wide = style == LineStyle.DoubleSolid || style == LineStyle.DoubleDashed || style == LineStyle.SolidAndDashed;
            buffer.DrawCurve(color, color, 0f, kProjected, MathUtils.Cut(axis, range), look.Width * (wide ? 3f : 1f) + 0.2f);
        }

        [Preserve]
        public MarkingRenderSystem()
        {
        }
    }
}
