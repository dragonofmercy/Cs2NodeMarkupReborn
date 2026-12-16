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
    /// <summary>
    /// Draws every marking near the camera, plus the tool's points and preview (always through the overlay).
    /// Decal boxes are cached per intersection and rebuilt only when its lines, its fillers or its roads change.
    /// </summary>
    public partial class MarkingRenderSystem : GameSystemBase
    {
        private const float kMaxDistance = 1500f;
        /// <summary>
        /// A decal box reaches this far above and below the computed road surface. The shader fades the paint out over the top and the
        /// bottom quarters of the box: with a bottom of three tops, the paint is whole from the computed height down to two tops under it.
        /// The top stays under the kerbs and sidewalks (20 cm up on usual roads), which share the road decal layer.
        /// </summary>
        private const float kDecalTop = 0.15f;
        private const float kDecalBottom = 3f * kDecalTop;
        /// <summary>How far a merged decal box may stray from its ribbon: well inside the margin the box keeps around the road.</summary>
        private const float kMaxSag = 0.03f;
        /// <summary>A filler is painted by square boxes of this size, in metres, each with its own mask.</summary>
        private const float kTileSize = 3.2f;
        private const int kTilePixels = 128;
        /// <summary>Opacity of hidden parts while editing (overlay, which honours alpha).</summary>
        private const float kHiddenOpacity = 0.15f;
        /// <summary>The border of the selection: its width, and how far its middle runs from the paint.</summary>
        private const float kOutlineWidth = 0.25f;
        private const float kOutlineDistance = 0.475f;
        private const OverlayRenderSystem.StyleFlags kProjected = OverlayRenderSystem.StyleFlags.Projected;
        // Projected overlays are draped over the ground and miss bridge decks: the tool draws at the height of the intersection
        // surface instead, like the game's own node circles (points are lifted onto it, curves through MarkingSurface.Lift).
        private const OverlayRenderSystem.StyleFlags kAbsolute = 0;

        private static readonly Color s_Point = new Color(1f, 1f, 1f, 0.9f);
        private static readonly Color s_PointHover = new Color(1f, 0.85f, 0.2f, 1f);
        private static readonly Color s_PointFirst = new Color(0.3f, 1f, 0.4f, 1f);
        private static readonly Color s_PointStart = new Color(1f, 0.5f, 0.15f, 1f);
        /// <summary>Selection highlight: a light blue border around a darkened band, as in NodeMarkup.</summary>
        private static readonly Color s_SelectionBorder = new Color(0.6f, 0.85f, 1f, 1f);
        private static readonly Color s_DrivingRail = new Color(s_SelectionBorder.r, s_SelectionBorder.g, s_SelectionBorder.b, 0.6f);
        private static readonly Color s_SelectionFill = new Color(0f, 0f, 0f, 0f); // outline only: a fill would tint the selected line
        /// <summary>Crosswalk point colours, by the point's place on its road end, as in NodeMarkup.</summary>
        private static readonly Color[] s_CrosswalkColors =
        {
            new Color(0.95f, 0.25f, 0.25f), new Color(0.4f, 0.85f, 0.3f), new Color(0.25f, 0.55f, 1f), new Color(1f, 0.55f, 0.2f),
            new Color(0.65f, 0.35f, 0.85f), new Color(1f, 0.8f, 0.2f), new Color(0.6f, 0.9f, 0.2f), new Color(0.35f, 0.8f, 0.95f),
        };
        private static readonly Color s_NodeHover = new Color(0.3f, 0.62f, 1f, 0.9f);
        private static readonly int s_BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int s_BaseColorMap = Shader.PropertyToID("_BaseColorMap");
        private static readonly int s_MainTex = Shader.PropertyToID("_MainTex");

        private sealed class NodeDecals
        {
            public int Hash;
            public bool Seen;
            /// <summary>Parent of the projection boxes, one renderer per straight piece of each line.</summary>
            public GameObject Root;
            /// <summary>The filler masks, which nothing else destroys.</summary>
            public readonly List<Texture2D> Textures = new List<Texture2D>();
        }

        private OverlayRenderSystem m_Overlay;
        private MarkingToolSystem m_Tool;
        private EntityQuery m_MarkedNodes;
        private readonly List<NodePoint> m_Points = new List<NodePoint>();
        private readonly List<Stroke> m_Strokes = new List<Stroke>();
        private readonly List<LinePart> m_Parts = new List<LinePart>();
        private readonly List<Anchor> m_Anchors = new List<Anchor>();
        private readonly List<FillerShape> m_Shapes = new List<FillerShape>();
        private readonly List<Bezier4x3> m_Sides = new List<Bezier4x3>();
        /// <summary>Outlines of the selected and hovered fillers, by their lifted sides: GetOutline is quadratic in the length of the area, too slow for every frame.</summary>
        private readonly (List<Bezier4x3> Sides, List<OutlinePiece> Pieces)[] m_Outlines =
        {
            (new List<Bezier4x3>(), new List<OutlinePiece>()), (new List<Bezier4x3>(), new List<OutlinePiece>()),
        };
        private int m_NextOutline;
        private readonly List<Quad> m_Holes = new List<Quad>();
        private readonly byte[] m_Alpha = new byte[kTilePixels * kTilePixels];
        private readonly Color32[] m_Pixels = new Color32[kTilePixels * kTilePixels];
        private readonly MarkingSurface m_Surface = new MarkingSurface();
        private readonly Dictionary<Entity, NodeDecals> m_Cache = new Dictionary<Entity, NodeDecals>();
        private readonly List<Entity> m_Unseen = new List<Entity>();
        private readonly List<float3> m_Vertices = new List<float3>();
        private readonly List<int> m_Triangles = new List<int>();
        private Material m_Material;
        private bool m_MaterialFailed;
        private MaterialPropertyBlock m_Block;
        private Mesh m_Cube;
        private Texture2D m_Tooth;
        private int m_ErrorCount;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Tool = World.GetOrCreateSystemManaged<MarkingToolSystem>();
            m_MarkedNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>() },
                Any = new[] { ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingFiller>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_Block = new MaterialPropertyBlock();
        }

        [Preserve]
        protected override void OnDestroy()
        {
            foreach (NodeDecals meshes in m_Cache.Values) Release(meshes);
            m_Cache.Clear();
            if (m_Material != null) UnityEngine.Object.Destroy(m_Material);
            if (m_Tooth != null) UnityEngine.Object.Destroy(m_Tooth);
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
            Material material = GetMaterial(); // null when the decal shader is missing: overlay fallback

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
                    if (material == null)
                    {
                        MarkingLayout.Build(EntityManager, node, m_Points, m_Parts, m_Anchors, m_Shapes);
                        DrawOverlay(buffer);
                    }
                    else DrawDecals(node, nodePosition, material);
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

        private void DrawOverlay(OverlayRenderSystem.Buffer buffer)
        {
            // The overlay has no areas: the outline only.
            foreach (FillerShape shape in m_Shapes)
            {
                foreach (Bezier4x3 side in shape.Curves) buffer.DrawCurve(shape.Look.Color, shape.Look.Color, 0f, kProjected, side, 0.15f);
            }
            foreach (LinePart part in m_Parts)
            {
                m_Strokes.Clear();
                MarkingLayout.GetStrokes(part, m_Strokes);
                DrawStrokes(buffer, part.Look.Color);
            }
        }

        /// <summary>Draws m_Strokes: projected, or at their height lifted onto <paramref name="lift"/> when given.</summary>
        private void DrawStrokes(OverlayRenderSystem.Buffer buffer, Color color, MarkingSurface lift = null)
        {
            OverlayRenderSystem.StyleFlags flags = lift != null ? kAbsolute : kProjected;
            foreach (Stroke stroke in m_Strokes)
            {
                if (stroke.Teeth)
                {
                    DrawTeeth(buffer, color, flags, stroke, lift);
                    continue;
                }
                Bezier4x3 curve = lift != null ? lift.Lift(stroke.Curve) : stroke.Curve;
                if (stroke.Dash > 0f) buffer.DrawDashedCurve(color, color, 0f, flags, curve, stroke.Width, stroke.Dash, stroke.Gap);
                else buffer.DrawCurve(color, color, 0f, flags, curve, stroke.Width);
            }
        }

        /// <summary>The outline of each tooth: the overlay has no triangles.</summary>
        private void DrawTeeth(OverlayRenderSystem.Buffer buffer, Color color, OverlayRenderSystem.StyleFlags flags, Stroke stroke, MarkingSurface lift)
        {
            m_Vertices.Clear();
            m_Triangles.Clear();
            MarkingMesh.AddStroke(stroke, float3.zero, m_Vertices, m_Triangles, lift);
            for (int i = 0; i < m_Vertices.Count; i += 4)
            {
                float3 from = m_Vertices[i], to = m_Vertices[i + 2], point = (m_Vertices[i + 1] + m_Vertices[i + 3]) * 0.5f;
                buffer.DrawLine(color, color, 0f, flags, new Line3.Segment(from, to), 0.06f, new float2(1f, 1f));
                buffer.DrawLine(color, color, 0f, flags, new Line3.Segment(to, point), 0.06f, new float2(1f, 1f));
                buffer.DrawLine(color, color, 0f, flags, new Line3.Segment(point, from), 0.06f, new float2(1f, 1f));
            }
        }

        private void DrawDecals(Entity node, float3 origin, Material material)
        {
            if (!m_Cache.TryGetValue(node, out NodeDecals decals)) m_Cache[node] = decals = new NodeDecals { Hash = int.MinValue };
            decals.Seen = true;
            int hash = GetHash(node);
            if (hash == decals.Hash) return;
            decals.Hash = hash;
            Release(decals);
            MarkingPoints.GetSurface(EntityManager, node, m_Surface);
            MarkingLayout.Build(EntityManager, node, m_Points, m_Parts, m_Anchors, m_Shapes);
            foreach (LinePart part in m_Parts)
            {
                m_Strokes.Clear();
                MarkingLayout.GetStrokes(part, m_Strokes);
                if (BuildRibbons(origin)) AddBoxes(decals, origin, part.Look.Color, part.Look.Style == LineStyle.SharkTeeth, material);
            }
            if (m_Shapes.Count == 0) return;
            m_Holes.Clear();
            foreach (LinePart part in m_Parts)
            {
                if (!part.Crosswalk) continue;
                // The ground of the crosswalk, and what lies behind it up to the road and beyond.
                Quad hole = MarkingStrokes.CrosswalkQuad(part.Look, part.A, part.B);
                hole.A = part.A.Position.xz + hole.A - hole.D;
                hole.B = part.B.Position.xz + hole.B - hole.C;
                m_Holes.Add(hole);
            }
            // Asked to draw under the lines (0), the newest on top as it is the one picked first.
            for (int i = 0; i < m_Shapes.Count; i++) AddTiles(decals, m_Shapes[i], material, i - m_Shapes.Count);
        }

        /// <summary>The boxes of a filler: square tiles over its bounds, each along the slope of the road, those without paint left out.</summary>
        private void AddTiles(NodeDecals decals, FillerShape shape, Material material, int order)
        {
            var mask = new FillerMask(shape.Look, shape.Polygon, shape.Curves[shape.BaseSide], m_Holes);
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (float2 corner in shape.Polygon)
            {
                min = math.min(min, corner);
                max = math.max(max, corner);
            }
            float height = 0f;
            // On the surface: the curves run at kerb level, and tiles off the road take this height.
            foreach (Bezier4x3 side in shape.Curves) height += (m_Surface.Snap(side.a).y + m_Surface.Snap(side.d).y) * 0.5f / shape.Curves.Count;
            int2 count = (int2)math.ceil((max - min) / kTileSize);
            for (int i = 0; i < count.x * count.y; i++)
            {
                float2 corner = min + new float2(i % count.x, i / count.x) * kTileSize;
                if (!mask.Rasterize(corner, kTileSize, kTilePixels, m_Alpha)) continue;
                if (!m_Surface.TryFit(corner, kTileSize, out float y, out float2 slope)) y = height;
                var up = new Vector3(-slope.x, 1f, -slope.y).normalized;
                var centre = new Vector3(corner.x + kTileSize * 0.5f, y, corner.y + kTileSize * 0.5f) + up * ((kDecalTop - kDecalBottom) * 0.5f);
                // Longer along the slope, to cover the same ground.
                var scale = new Vector3(kTileSize * math.sqrt(1f + slope.x * slope.x), kDecalTop + kDecalBottom, kTileSize * math.sqrt(1f + slope.y * slope.y));
                SetBlock(shape.Look.Color, GetMask(decals));
                AddBox(decals, Matrix4x4.TRS(centre, Quaternion.LookRotation(new Vector3(0f, slope.y, 1f), up), scale), material, order);
            }
        }

        /// <summary>The tile just rasterized as a texture: white, its paint in the alpha channel. In its box, u goes along x and v along z.</summary>
        private Texture2D GetMask(NodeDecals decals)
        {
            bool full = true;
            for (int i = 0; i < m_Alpha.Length; i++)
            {
                full &= m_Alpha[i] == 255;
                m_Pixels[i] = new Color32(255, 255, 255, m_Alpha[i]);
            }
            if (full) return Texture2D.whiteTexture;
            Texture2D texture = CreateMask("IMT filler", kTilePixels, m_Pixels);
            decals.Textures.Add(texture);
            texture.Compress(false);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D CreateMask(string name, int size, Color32[] pixels)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 8,
            };
            texture.SetPixels32(pixels);
            texture.Apply(); // with the mipmaps
            return texture;
        }

        /// <summary>One renderer per projection box of the line just built, set up as road decals.</summary>
        private void AddBoxes(NodeDecals decals, float3 origin, Color color, bool teeth, Material material)
        {
            SetBlock(color, teeth ? GetTooth() : Texture2D.whiteTexture);
            foreach (Matrix4x4 box in GetBoxes(origin)) AddBox(decals, box, material, 0);
        }

        /// <summary>The paint of the next boxes.</summary>
        private void SetBlock(Color color, Texture2D texture)
        {
            color.a = 1f;
            m_Block.SetColor(s_BaseColor, color);
            m_Block.SetTexture(s_BaseColorMap, texture);
            m_Block.SetTexture(s_MainTex, texture);
        }

        private void AddBox(NodeDecals decals, Matrix4x4 box, Material material, int order)
        {
            if (decals.Root == null) decals.Root = new GameObject("IMT markings") { hideFlags = HideFlags.HideAndDontSave };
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
            renderer.sortingOrder = order;
        }

        /// <summary>Changes whenever a line, a filler or a point of the intersection changes.</summary>
        private int GetHash(Entity node)
        {
            unchecked
            {
                NativeArray<MarkingLine> lines = Read<MarkingLine>(node);
                uint hash = (uint)lines.Length;
                foreach (MarkingLine line in lines)
                {
                    hash = hash * 31 + (uint)line.m_EdgeA.Index;
                    hash = hash * 31 + (uint)line.m_EdgeB.Index;
                    hash = hash * 31 + (uint)(line.m_IndexA | (line.m_IndexB << 8));
                    hash = hash * 31 + GetHash(line.Look);
                    hash = hash * 31 + math.hash(line.Offsets);
                }
                foreach (MarkingSegment segment in Read<MarkingSegment>(node))
                {
                    hash = hash * 31 + (uint)segment.m_EdgeA.Index;
                    hash = hash * 31 + (uint)segment.m_EdgeB.Index;
                    hash = hash * 31 + (uint)(segment.m_IndexA | (segment.m_IndexB << 8));
                    hash = hash * 31 + GetHash(segment.Range.Look);
                    hash = hash * 31 + math.hash(new float2(segment.m_From, segment.m_To));
                }
                foreach (MarkingFiller filler in Read<MarkingFiller>(node))
                {
                    hash = hash * 31 + GetHash(filler.Look);
                    hash = hash * 31 + (uint)filler.m_VertexCount;
                    hash = hash * 31 + (uint)filler.m_BaseSide;
                }
                foreach (MarkingFillerVertex v in Read<MarkingFillerVertex>(node))
                {
                    hash = hash * 31 + math.hash(new int4(v.m_EdgeA.Index, v.m_EdgeB.Index, v.m_EdgeC.Index, v.m_EdgeD.Index));
                    hash = hash * 31 + (uint)(v.m_IndexA | (v.m_IndexB << 8) | (v.m_IndexC << 16) | (v.m_IndexD << 24));
                    hash = hash * 31 + math.asuint(v.m_T);
                }
                foreach (NodePoint point in m_Points) hash = hash * 31 + math.hash(point.Point.Position);
                return (int)hash;
            }
        }

        /// <summary>Every field of a look but the opacity: decals are drawn opaque.</summary>
        private static uint GetHash(LineLook look)
        {
            unchecked
            {
                uint hash = (uint)((int)look.Style | (look.Hidden ? 1 << 8 : 0) | (look.Invert ? 1 << 9 : 0));
                hash = hash * 31 + (uint)(look.Color.r | (look.Color.g << 8) | (look.Color.b << 16));
                hash = hash * 31 + math.hash(new float4(look.Width, look.Dash, look.Gap, look.Angle));
                hash = hash * 31 + math.hash(new float3(look.Offset, look.LineWidth, look.OffsetAfter));
                return hash * 31 + math.hash(new float2(look.CutA, look.CutB));
            }
        }

        /// <summary>A buffer of the node, empty when it has none.</summary>
        private NativeArray<T> Read<T>(Entity node) where T : unmanaged, IBufferElementData
        {
            return EntityManager.HasBuffer<T>(node) ? EntityManager.GetBuffer<T>(node, true).AsNativeArray() : default;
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
            foreach (Texture2D texture in decals.Textures) UnityEngine.Object.Destroy(texture);
            decals.Textures.Clear();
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

        /// <summary>
        /// A white triangle in the alpha channel: base on the whole u = 0 edge, point at (1, 0.5). In a decal box, u goes to the right of
        /// the stroke and v along it.
        /// </summary>
        private Texture2D GetTooth()
        {
            if (m_Tooth != null) return m_Tooth;
            const int size = 256;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Texels from the centre of this one to the nearest slanted side, positive inside.
                    float inside = ((size - x - 0.5f) * 0.5f - math.abs(y + 0.5f - size * 0.5f)) / math.sqrt(1.25f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)math.round(math.saturate(inside + 0.5f) * 255f));
                }
            }
            m_Tooth = CreateMask("IMT tooth", size, pixels);
            return m_Tooth;
        }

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
                DrawNodeCircle(buffer, m_Tool.HoveredNode);
            }

            List<NodePoint> points = m_Tool.Points;
            MarkingSurface surface = m_Tool.Surface;
            if (!m_Tool.CrosswalkMode)
            {
                // First, under everything else: a thin rail across the driving lanes of each road end, so a point past a parking lane reads as the kerb.
                for (int i = 1; i < points.Count; i++)
                {
                    if (points[i].Edge != points[i - 1].Edge || !points[i].Driving || !points[i - 1].Driving || OnStopLine(points[i - 1], points[i])) continue;
                    buffer.DrawCurve(s_DrivingRail, s_DrivingRail, 0f, kAbsolute, surface.Lift(MarkingStrokes.Straight(points[i - 1].Point.Position, points[i].Point.Position)), 0.08f);
                }
            }
            // Before the first corner any marker can be clicked, and the selection is still there: drawn as usual.
            if (m_Tool.Contour.Count > 0)
            {
                DrawContour(buffer);
                return;
            }
            // The free area a click would fill (ContourCurves holds it while no corner is picked).
            for (int i = 0; i < m_Tool.ContourCurves.Count; i++) buffer.DrawCurve(s_PointHover, s_PointHover, 0f, kAbsolute, surface.Lift(m_Tool.ContourCurves[i]), 0.2f);
            for (int i = 0; i < m_Tool.FillerShapes.Count; i++)
            {
                FillerShape shape = m_Tool.FillerShapes[i];
                if (i != m_Tool.HoveredFiller && shape.Index != m_Tool.SelectedFiller) continue;
                // A selected one keeps its colours under the pointer: the yellow would hide which sides are orange.
                bool selected = shape.Index == m_Tool.SelectedFiller;
                // Around the area, as the border of a selected line, at the height of the road.
                m_Sides.Clear();
                foreach (Bezier4x3 side in shape.Curves) m_Sides.Add(surface.Lift(side));
                foreach (OutlinePiece piece in GetOutline(surface))
                {
                    Color drawn = !selected ? s_PointHover : IsPatternSide(shape, piece.Side) ? s_PointStart : s_SelectionBorder;
                    buffer.DrawLine(drawn, drawn, 0f, kAbsolute, piece.Line, kOutlineWidth, new float2(1f, 1f));
                }
            }
            if (!m_Tool.CrosswalkMode)
            {
                // Hidden parts as a ghost of their look so they can be found again, then the hovered part and the selection.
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
                    DrawStrokes(buffer, color, surface);
                }
                if (m_Tool.HasSelection)
                {
                    LineLook look = m_Tool.SelectedLook;
                    Bezier4x3 band = MathUtils.Cut(parts[m_Tool.SelectedParts[0]].Axis, m_Tool.SelectionRange);
                    buffer.DrawCurve(s_SelectionBorder, s_SelectionFill, kOutlineWidth, kAbsolute, surface.Lift(band), DrawnWidth(look) + 2f * kOutlineDistance + kOutlineWidth, new float2(1f, 1f));
                }
                if (m_Tool.HoveredPart >= 0 && m_Tool.HoveredPart < parts.Count) DrawPartOutline(buffer, surface, parts[m_Tool.HoveredPart].Axis, parts[m_Tool.HoveredPart].Range, parts[m_Tool.HoveredPart].Look, s_PointHover);

                // Edge markers as the drawing points, crossings smaller; the rounded ends of the selection band circle its two markers.
                List<Anchor> anchors = m_Tool.Anchors;
                m_Tool.GetStart(out int start, out _, out _);
                for (int i = 0; i < anchors.Count; i++)
                {
                    Color color = i == start ? s_PointStart : i == m_Tool.FirstAnchor ? s_PointFirst : i == m_Tool.HoveredAnchor ? s_PointHover : s_Point;
                    DrawMarker(buffer, color, i);
                }
                DrawNewLine(buffer, points, surface);
                return;
            }

            // Crosswalk points: one pill per point across the road end, coloured by its place on that end, filled when hovered or picked.
            for (int i = 0; i < points.Count; i++)
            {
                MarkingPoint point = points[i].Point;
                Color color = s_CrosswalkColors[points[i].Index % s_CrosswalkColors.Length];
                Color fill = i == m_Tool.FirstPoint || i == m_Tool.HoveredPoint ? color : new Color(color.r, color.g, color.b, 0.15f);
                buffer.DrawLine(color, fill, 0.15f, kAbsolute, MarkingToolSystem.CrosswalkPill(point), 0.6f, new float2(1f, 1f));
            }

            // Preview of the crosswalk the next click would toggle.
            int first = m_Tool.FirstPoint, hovered = m_Tool.HoveredPoint;
            if (first >= 0 && hovered >= 0 && first != hovered && first < points.Count && points[first].SameEnd(points[hovered]))
            {
                m_Strokes.Clear();
                MarkingStrokes.GetStrokes(m_Tool.NewCrosswalk, points[first].Point, points[hovered].Point, true, m_Strokes);
                Color color = m_Tool.NewCrosswalk.Color;
                color.a *= 0.6f;
                DrawStrokes(buffer, color, surface);
            }
        }

        /// <summary>The outline of m_Sides, snapped onto the surface: from the cache while the sides stay the same.</summary>
        private List<OutlinePiece> GetOutline(MarkingSurface surface)
        {
            foreach ((List<Bezier4x3> sides, List<OutlinePiece> cached) in m_Outlines)
            {
                if (SameCurves(sides, m_Sides)) return cached;
            }
            (List<Bezier4x3> Sides, List<OutlinePiece> Pieces) entry = m_Outlines[m_NextOutline];
            m_NextOutline = 1 - m_NextOutline;
            entry.Sides.Clear();
            entry.Sides.AddRange(m_Sides);
            MarkingContour.GetOutline(m_Sides, kOutlineDistance, entry.Pieces);
            for (int i = 0; i < entry.Pieces.Count; i++)
            {
                OutlinePiece piece = entry.Pieces[i];
                piece.Line = new Line3.Segment(surface.Snap(piece.Line.a), surface.Snap(piece.Line.b));
                entry.Pieces[i] = piece;
            }
            return entry.Pieces;
        }

        private static bool SameCurves(List<Bezier4x3> a, List<Bezier4x3> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                Bezier4x3 x = a[i], y = b[i];
                if (!math.all(x.a == y.a & x.b == y.b & x.c == y.c & x.d == y.d)) return false;
            }
            return true;
        }

        /// <summary>A stop line of the selected node runs over the road end between these two neighbouring points: the rail would cover its paint.</summary>
        private bool OnStopLine(NodePoint a, NodePoint b)
        {
            Entity node = m_Tool.SelectedNode;
            if (node == Entity.Null || !EntityManager.HasBuffer<MarkingLine>(node)) return false;
            foreach (MarkingLine line in EntityManager.GetBuffer<MarkingLine>(node, true))
            {
                if (line.m_EdgeA != a.Edge || line.m_EdgeB != a.Edge || line.IsCrosswalk) continue;
                int from = math.min((int)line.m_IndexA, line.m_IndexB), to = math.max((int)line.m_IndexA, line.m_IndexB);
                if (from <= math.min(a.Index, b.Index) && math.max(a.Index, b.Index) <= to) return true;
            }
            return false;
        }

        /// <summary>The sides a pattern is laid on. Chevrons run between two rails, as in NodeMarkup: the sides next to the base. The other patterns have the base itself.</summary>
        private static bool IsPatternSide(FillerShape shape, int side)
        {
            int count = shape.Curves.Count;
            if (shape.Look.Style == LineStyle.FillerSolid) return false;
            if (shape.Look.Style != LineStyle.FillerChevron) return side == shape.BaseSide;
            return side == (shape.BaseSide + 1) % count || side == (shape.BaseSide + count - 1) % count;
        }

        /// <summary>The circle of the intersection under the pointer, tilted along the road: a flat or projected one sinks into slopes and bridges.</summary>
        private void DrawNodeCircle(OverlayRenderSystem.Buffer buffer, Entity node)
        {
            const float radius = 5.75f;
            // Handles of a quarter circle as a Bezier curve.
            const float handle = radius * 0.5523f;
            float3 centre = EntityManager.GetComponentData<Node>(node).m_Position;
            MarkingPoints.GetSurface(EntityManager, node, m_Surface);
            if (m_Surface.TryFit(centre.xz - radius, radius * 2f, out float height, out float2 slope)) centre.y = height;
            var from = new float2(1f, 0f);
            for (int i = 0; i < 4; i++)
            {
                float2 to = MathUtils.Left(from);
                var arc = new Bezier4x3(OnPlane(from * radius), OnPlane(from * radius + to * handle), OnPlane(to * radius + from * handle), OnPlane(to * radius));
                buffer.DrawCurve(s_NodeHover, s_NodeHover, 0f, kAbsolute, arc, 0.5f);
                from = to;
            }

            float3 OnPlane(float2 offset) => centre + new float3(offset.x, math.dot(offset, slope), offset.y);
        }

        private void DrawMarker(OverlayRenderSystem.Buffer buffer, Color color, int anchor)
        {
            buffer.DrawCircle(color, new Color(color.r, color.g, color.b, 0.25f), 0.12f, kAbsolute, new float2(0f, 1f), m_Tool.Anchors[anchor].Position, anchor < m_Tool.Points.Count ? 0.9f : 0.6f);
        }

        /// <summary>The filler being drawn: its sides so far, the one the next click would add, and the markers that can be clicked.</summary>
        private void DrawContour(OverlayRenderSystem.Buffer buffer)
        {
            for (int i = 0; i < m_Tool.ContourCurves.Count; i++)
            {
                Color color = i < m_Tool.Contour.Count - 1 ? s_PointFirst : s_PointHover;
                buffer.DrawCurve(color, color, 0f, kAbsolute, m_Tool.Surface.Lift(m_Tool.ContourCurves[i]), 0.2f);
            }
            for (int i = 0; i < m_Tool.Anchors.Count; i++)
            {
                bool picked = m_Tool.Contour.Contains(i);
                if (picked || m_Tool.Candidates.Contains(i)) DrawMarker(buffer, i == m_Tool.HoveredAnchor ? s_PointHover : picked ? s_PointFirst : s_Point, i);
            }
        }

        /// <summary>From a road point picked first, the line a second one would draw: to the hovered road point, else to the pointer.</summary>
        private void DrawNewLine(OverlayRenderSystem.Buffer buffer, List<NodePoint> points, MarkingSurface surface)
        {
            int first = m_Tool.FirstAnchor, hovered = m_Tool.HoveredAnchor;
            if (first < 0 || first >= points.Count || hovered == first) return;
            MarkingPoint a = points[first].Point;
            Bezier4x3 curve;
            if (hovered >= 0 && hovered < points.Count) curve = MarkingStrokes.GetCurve(a, points[hovered].Point, points[hovered].SameEnd(points[first]));
            else if (hovered < 0 && m_Tool.Cursor is float3 cursor)
            {
                // The pointer as a point facing back to the start: the curve leaves the road as a line would.
                var end = new MarkingPoint { Position = cursor, Direction = math.normalizesafe(a.Position - cursor) };
                curve = MarkingStrokes.GetCurve(a, end, false);
            }
            else return;
            buffer.DrawCurve(s_PointFirst, s_PointFirst, 0f, kAbsolute, surface.Lift(curve), 0.2f);
        }

        private static void DrawPartOutline(OverlayRenderSystem.Buffer buffer, MarkingSurface surface, Bezier4x3 axis, float2 range, LineLook look, Color color)
        {
            buffer.DrawCurve(color, color, 0f, kAbsolute, surface.Lift(MathUtils.Cut(axis, range)), DrawnWidth(look) + 0.2f);
        }

        /// <summary>How wide a part looks around its axis: three widths for double lines, two for shark teeth (all on one side), the depth of a crosswalk.</summary>
        private static float DrawnWidth(LineLook look)
        {
            if (MarkingStrokes.IsCrosswalk(look.Style)) return MarkingStrokes.CrosswalkDepth(look);
            bool wide = look.Style == LineStyle.DoubleSolid || look.Style == LineStyle.DoubleDashed || look.Style == LineStyle.SolidAndDashed;
            return look.Width * (wide ? 3f : look.Style == LineStyle.SharkTeeth ? 2f : 1f);
        }

        [Preserve]
        public MarkingRenderSystem()
        {
        }
    }
}
