using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace IMT.Markings
{
    public struct NodePoint
    {
        public Entity Edge;
        public int Index;
        public MarkingPoint Point;
    }

    /// <summary>Reads the marking points of an intersection from the game's road geometry.</summary>
    public static class MarkingPoints
    {
        private static readonly List<float> s_Borders = new List<float>();

        /// <summary>
        /// Appends the points where <paramref name="edge"/> meets <paramref name="node"/>: one per border of a driving lane,
        /// ordered from the edge's left side to its right side. Appends nothing when the edge does not end at the node.
        /// </summary>
        public static void GetPoints(EntityManager em, Entity node, Entity edge, List<MarkingPoint> points)
        {
            if (!em.HasComponent<Edge>(edge) || !em.HasComponent<EdgeGeometry>(edge) || !em.HasComponent<Composition>(edge)) return;
            Edge ends = em.GetComponentData<Edge>(edge);
            bool isStart = ends.m_Start == node;
            if (!isStart && ends.m_End != node) return;

            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (!em.HasComponent<NetCompositionData>(composition) || !em.HasBuffer<NetCompositionLane>(composition)) return;
            float width = math.max(1f, em.GetComponentData<NetCompositionData>(composition).m_Width);

            s_Borders.Clear();
            DynamicBuffer<NetCompositionLane> lanes = em.GetBuffer<NetCompositionLane>(composition, true);
            for (int i = 0; i < lanes.Length; i++)
            {
                NetCompositionLane lane = lanes[i];
                // Master lanes only group their slave lanes: counting both would double every border.
                if ((lane.m_Flags & LaneFlags.Road) == 0 || (lane.m_Flags & LaneFlags.Master) != 0 || !em.HasComponent<NetLaneData>(lane.m_Lane)) continue;
                float half = em.GetComponentData<NetLaneData>(lane.m_Lane).m_Width * 0.5f;
                s_Borders.Add(lane.m_Position.x - half);
                s_Borders.Add(lane.m_Position.x + half);
            }
            MarkingStrokes.MergeBorders(s_Borders);

            EdgeGeometry geometry = em.GetComponentData<EdgeGeometry>(edge);
            float3 left, right, direction;
            if (isStart)
            {
                left = geometry.m_Start.m_Left.a;
                right = geometry.m_Start.m_Right.a;
                direction = -math.normalizesafe(MathUtils.StartTangent(geometry.m_Start.m_Left) + MathUtils.StartTangent(geometry.m_Start.m_Right));
            }
            else
            {
                left = geometry.m_End.m_Left.d;
                right = geometry.m_End.m_Right.d;
                direction = math.normalizesafe(MathUtils.EndTangent(geometry.m_End.m_Left) + MathUtils.EndTangent(geometry.m_End.m_Right));
            }
            foreach (float border in s_Borders)
            {
                // Same mapping as the game's LaneSystem: lane offset across the composition width.
                points.Add(new MarkingPoint { Position = SnapToGameLine(em, edge, math.lerp(left, right, border / width + 0.5f), direction), Direction = direction });
            }
        }

        /// <summary>
        /// The game shifts some of its lines off the lane border (a prefab offset, e.g. road side lines). When one of the road's own lines
        /// ends next to the point, the point moves onto it so our line continues it exactly.
        /// </summary>
        private static float3 SnapToGameLine(EntityManager em, Entity edge, float3 position, float3 direction)
        {
            if (!em.HasBuffer<Game.Net.SubLane>(edge)) return position;
            DynamicBuffer<Game.Net.SubLane> lanes = em.GetBuffer<Game.Net.SubLane>(edge, true);
            float3 result = position;
            float best = kSnapDistance * kSnapDistance;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (!em.HasComponent<Game.Net.SecondaryLane>(lane) || !em.HasComponent<Curve>(lane)) continue;
                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                for (int end = 0; end < 2; end++)
                {
                    float3 point = end == 0 ? curve.a : curve.d;
                    float distance = math.distancesq(point.xz, position.xz);
                    if (distance >= best) continue;
                    // Lines along the road only: stop lines run across it.
                    float3 tangent = end == 0 ? MathUtils.StartTangent(curve) : MathUtils.EndTangent(curve);
                    if (math.abs(math.dot(math.normalizesafe(tangent.xz), math.normalizesafe(direction.xz))) < 0.7f) continue;
                    best = distance;
                    result = point;
                }
            }
            return result;
        }

        private const float kSnapDistance = 0.5f;

        /// <summary>All points of an intersection, grouped by edge in the order of the node's connected edges.</summary>
        public static void GetNodePoints(EntityManager em, Entity node, List<NodePoint> result)
        {
            if (!em.HasBuffer<ConnectedEdge>(node)) return;
            DynamicBuffer<ConnectedEdge> edges = em.GetBuffer<ConnectedEdge>(node, true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                s_Points.Clear();
                GetPoints(em, node, edge, s_Points);
                for (int j = 0; j < s_Points.Count; j++) result.Add(new NodePoint { Edge = edge, Index = j, Point = s_Points[j] });
            }
        }

        private static readonly List<MarkingPoint> s_Points = new List<MarkingPoint>();

        /// <summary>
        /// Fills <paramref name="surface"/> with the road surface of the intersection: the strips each road end adds to the node, cut and
        /// lowered to the road surface the same way the game's own raycast does (its curves run at the top of the composition),
        /// plus the end half of each road.
        /// </summary>
        public static void GetSurface(EntityManager em, Entity node, MarkingSurface surface)
        {
            surface.Clear();
            if (!em.HasBuffer<ConnectedEdge>(node)) return;
            DynamicBuffer<ConnectedEdge> edges = em.GetBuffer<ConnectedEdge>(node, true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!em.HasComponent<Edge>(edge) || !em.HasComponent<Composition>(edge)) continue;
                bool isStart = em.GetComponentData<Edge>(edge).m_Start == node;
                if (isStart ? !em.HasComponent<StartNodeGeometry>(edge) : !em.HasComponent<EndNodeGeometry>(edge)) continue;
                EdgeNodeGeometry g = isStart ? em.GetComponentData<StartNodeGeometry>(edge).m_Geometry : em.GetComponentData<EndNodeGeometry>(edge).m_Geometry;
                Composition composition = em.GetComponentData<Composition>(edge);
                Entity nodeComposition = isStart ? composition.m_StartNode : composition.m_EndNode;
                float lower = em.HasComponent<NetCompositionData>(nodeComposition) ? em.GetComponentData<NetCompositionData>(nodeComposition).m_SurfaceHeight.max : 0f;
                var up = new float3(0f, lower, 0f);
                surface.AddStrip(g.m_Left.m_Left + up, g.m_Left.m_Right + up);
                if (g.m_MiddleRadius > 0f)
                {
                    // Roundabout: the right half is split on a curve running to the middle (as in the game's RaycastJobs).
                    Bezier4x3 middle = MathUtils.Lerp(g.m_Right.m_Left, g.m_Right.m_Right, 0.5f);
                    middle.d = g.m_Middle.d;
                    surface.AddStrip(g.m_Right.m_Left + up, middle + up);
                    surface.AddStrip(middle + up, g.m_Right.m_Right + up);
                }
                else
                {
                    // Crossing: each half runs from the road's border to the corner, then on to the middle curve, which closes the centre.
                    surface.AddStrip(g.m_Left.m_Right + up, g.m_Middle + up);
                    surface.AddStrip(g.m_Middle + up, g.m_Right.m_Left + up);
                }
                surface.AddStrip(g.m_Right.m_Left + up, g.m_Right.m_Right + up);
                // The road's own end half too: marking points sit on the game's lines, which can stop a little before the node.
                if (em.HasComponent<EdgeGeometry>(edge) && em.HasComponent<NetCompositionData>(composition.m_Edge))
                {
                    Segment end = isStart ? em.GetComponentData<EdgeGeometry>(edge).m_Start : em.GetComponentData<EdgeGeometry>(edge).m_End;
                    var edgeUp = new float3(0f, em.GetComponentData<NetCompositionData>(composition.m_Edge).m_SurfaceHeight.max, 0f);
                    surface.AddStrip(end.m_Left + edgeUp, end.m_Right + edgeUp);
                }
            }
        }

        public static bool TryFind(List<NodePoint> points, Entity edge, int index, out MarkingPoint point)
        {
            foreach (NodePoint p in points)
            {
                if (p.Edge == edge && p.Index == index) { point = p.Point; return true; }
            }
            point = default;
            return false;
        }

        /// <summary>The node a road hit belongs to: the node itself, or the closer end of the edge.</summary>
        public static Entity GetNode(EntityManager em, Entity hit, float3 position)
        {
            if (em.HasComponent<Node>(hit)) return hit;
            if (!em.HasComponent<Edge>(hit)) return Entity.Null;
            Edge ends = em.GetComponentData<Edge>(hit);
            if (!em.HasComponent<Node>(ends.m_Start) || !em.HasComponent<Node>(ends.m_End)) return Entity.Null;
            float start = math.distancesq(em.GetComponentData<Node>(ends.m_Start).m_Position, position);
            float end = math.distancesq(em.GetComponentData<Node>(ends.m_End).m_Position, position);
            return start <= end ? ends.m_Start : ends.m_End;
        }
    }
}
