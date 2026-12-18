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
        /// <summary>Unit vector along the road end, from its left side to its right side.</summary>
        public float3 Across;
        /// <summary>Saved drag offset along Across, already applied to Point.Position.</summary>
        public float Offset;
        /// <summary>Saved move along the point's line: back into the road (negative: out into the intersection), already applied.</summary>
        public float Back;
        /// <summary>Offsets that keep the point between the road end's sides.</summary>
        public float2 Limits;
        /// <summary>The point borders a driving lane (not only a parking lane or the kerb).</summary>
        public bool Driving;

        /// <summary>Distance to the nearest side of the road, on its sidewalk.</summary>
        public float SideDistance => math.min(Offset - Limits.x, Limits.y - Offset);

        public bool SameEnd(NodePoint other) => MarkingPoints.SameEnd(Edge, Index, other.Edge, other.Index);
        public int EndId => MarkingPoints.EndId(Edge, Index);
    }

    /// <summary>Reads the marking points of an intersection from the game's road geometry.</summary>
    public static class MarkingPoints
    {
        private static readonly List<float> s_Borders = new List<float>();

        /// <summary>
        /// Appends the points where <paramref name="edge"/> meets <paramref name="node"/>: one per border of a driving or parking lane,
        /// ordered from the edge's left side to its right side, so the kerb has a point past a parking lane. The appended points from
        /// <paramref name="driving"/>.x to .y border driving lanes. Appends nothing when the edge does not end at the node.
        /// <paramref name="endHalf"/> is the road's end half, its sides running from the node into the road.
        /// </summary>
        public static void GetPoints(EntityManager em, Entity node, Entity edge, List<MarkingPoint> points, out float3 left, out float3 right, out int2 driving, out Segment endHalf)
        {
            left = right = default;
            endHalf = default;
            driving = new int2(0, -1);
            if (!em.HasComponent<Edge>(edge) || !em.HasComponent<EdgeGeometry>(edge) || !em.HasComponent<Composition>(edge)) return;
            Edge ends = em.GetComponentData<Edge>(edge);
            bool isStart = ends.m_Start == node;
            if (!isStart && ends.m_End != node) return;

            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (!em.HasComponent<NetCompositionData>(composition) || !em.HasBuffer<NetCompositionLane>(composition)) return;
            float width = math.max(1f, em.GetComponentData<NetCompositionData>(composition).m_Width);

            s_Borders.Clear();
            var road = new float2(float.MaxValue, float.MinValue);
            DynamicBuffer<NetCompositionLane> lanes = em.GetBuffer<NetCompositionLane>(composition, true);
            for (int i = 0; i < lanes.Length; i++)
            {
                NetCompositionLane lane = lanes[i];
                // Master lanes only group their slave lanes: counting both would double every border.
                if ((lane.m_Flags & (LaneFlags.Road | LaneFlags.Parking)) == 0 || (lane.m_Flags & LaneFlags.Master) != 0 || !em.HasComponent<NetLaneData>(lane.m_Lane)) continue;
                float half = em.GetComponentData<NetLaneData>(lane.m_Lane).m_Width * 0.5f;
                s_Borders.Add(lane.m_Position.x - half);
                s_Borders.Add(lane.m_Position.x + half);
                if ((lane.m_Flags & LaneFlags.Road) != 0) road = new float2(math.min(road.x, lane.m_Position.x - half), math.max(road.y, lane.m_Position.x + half));
            }
            MarkingStrokes.MergeBorders(s_Borders);
            for (int i = 0; i < s_Borders.Count; i++)
            {
                if (s_Borders[i] < road.x - MarkingStrokes.kMergeDistance || s_Borders[i] > road.y + MarkingStrokes.kMergeDistance) continue;
                if (driving.y < driving.x) driving.x = i;
                driving.y = i;
            }

            EdgeGeometry geometry = em.GetComponentData<EdgeGeometry>(edge);
            float3 direction;
            if (isStart)
            {
                left = geometry.m_Start.m_Left.a;
                right = geometry.m_Start.m_Right.a;
                endHalf = geometry.m_Start;
                direction = -math.normalizesafe(MathUtils.StartTangent(geometry.m_Start.m_Left) + MathUtils.StartTangent(geometry.m_Start.m_Right));
            }
            else
            {
                left = geometry.m_End.m_Left.d;
                right = geometry.m_End.m_Right.d;
                endHalf.m_Left = MathUtils.Invert(geometry.m_End.m_Left);
                endHalf.m_Right = MathUtils.Invert(geometry.m_End.m_Right);
                direction = math.normalizesafe(MathUtils.EndTangent(geometry.m_End.m_Left) + MathUtils.EndTangent(geometry.m_End.m_Right));
            }
            float3 across = Flat(right - left);
            foreach (float border in s_Borders)
            {
                // Same mapping as the game's LaneSystem: lane offset across the composition width.
                points.Add(new MarkingPoint { Position = SnapToGameLine(em, edge, math.lerp(left, right, border / width + 0.5f), direction, across), Direction = direction });
            }
        }

        /// <summary>
        /// The game shifts some of its lines off the lane border (a prefab offset, e.g. road side lines). When one of the road's own lines
        /// ends next to the point, the point moves sideways into line with it so our line continues it exactly. Only sideways: a
        /// game line can stop short of the road end (before a crosswalk), and the point must stay on the road end with the others.
        /// </summary>
        private static float3 SnapToGameLine(EntityManager em, Entity edge, float3 position, float3 direction, float3 across)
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
                    result = position + across * math.dot(point - position, across);
                }
            }
            return result;
        }

        private const float kSnapDistance = 0.5f;

        /// <summary>
        /// All points of an intersection, grouped by edge in the order of the node's connected edges. With a surface, it is filled
        /// with the node's road surface and the points are lifted onto it: the road end curves do not follow the asphalt of a
        /// sloped intersection, and the tool's markers would sink under it (decals lift their own ribbons).
        /// </summary>
        public static void GetNodePoints(EntityManager em, Entity node, List<NodePoint> result, MarkingSurface lift = null)
        {
            if (!em.HasBuffer<ConnectedEdge>(node)) return;
            if (lift != null) GetSurface(em, node, lift);
            bool hasOffsets = em.HasBuffer<MarkingPointOffset>(node);
            DynamicBuffer<MarkingPointOffset> offsets = hasOffsets ? em.GetBuffer<MarkingPointOffset>(node, true) : default;
            DynamicBuffer<ConnectedEdge> edges = em.GetBuffer<ConnectedEdge>(node, true);
            int first = result.Count;
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                s_Points.Clear();
                GetPoints(em, node, edge, s_Points, out float3 left, out float3 right, out int2 driving, out Segment road);
                float3 across = Flat(right - left);
                float length = math.dot(right - left, across);
                for (int j = 0; j < s_Points.Count; j++)
                {
                    MarkingPoint point = s_Points[j];
                    float side = math.dot(point.Position - left, across);
                    float2 limits = new float2(-side, length - side);
                    float offset = 0f, back = 0f;
                    for (int k = 0; hasOffsets && k < offsets.Length; k++)
                    {
                        MarkingPointOffset saved = offsets[k];
                        if (saved.m_Edge != edge || saved.m_Index != j) continue;
                        offset = math.clamp(saved.m_Offset, limits.x, limits.y);
                        back = math.clamp(saved.m_Back, -kMaxBack, kMaxBack);
                    }
                    point.Position += across * offset;
                    if (back != 0f && length > 0f) point.Position = FollowLine(road, (side + offset) / length, point.Position, back, ref point.Direction);
                    if (lift != null) point.Position = lift.Snap(point.Position);
                    result.Add(new NodePoint { Edge = edge, Index = j, Point = point, Across = across, Offset = offset, Back = back, Limits = limits, Driving = j >= driving.x && j <= driving.y });
                }
            }
            int roads = result.Count;
            if (!GetRingPoints(em, node, result, lift)) GetThroughPoints(em, node, result, first, roads, lift);
        }

        private static readonly List<MarkingPoint> s_Points = new List<MarkingPoint>();

        /// <summary>How far a point can be moved along its line, back into its road or out into the intersection.</summary>
        public const float kMaxBack = 10f;

        /// <summary>
        /// A point moved <paramref name="back"/> metres along its lane line: into the road along the lane border at
        /// <paramref name="t"/> across <paramref name="road"/>, which curves with the road, or (negative) straight out into the
        /// intersection, where the line has no curve to follow. <paramref name="direction"/> turns with the border.
        /// </summary>
        private static float3 FollowLine(Segment road, float t, float3 position, float back, ref float3 direction)
        {
            if (back < 0f) return position - Flat(direction) * back;
            // The same lerp as the game's lane curves (LaneSystem.CreateEdgeLane).
            Bezier4x3 border = MathUtils.Lerp(road.m_Left, road.m_Right, t);
            var range = new Bounds1(0f, 1f);
            MathUtils.ClampLength(border.xz, ref range, back);
            direction = -math.normalizesafe(MathUtils.Tangent(border, range.max));
            // The point may sit off the border (snapped onto a game line, lifted): it keeps that gap.
            return MathUtils.Position(border, range.max) + position - border.a;
        }

        /// <summary>A direction made horizontal and unit.</summary>
        public static float3 Flat(float3 direction) => math.normalizesafe(new float3(direction.x, 0f, direction.z));

        /// <summary>
        /// Fills <paramref name="surface"/> with the road surface of the intersection: the strips each road end adds to the node, cut and
        /// lowered to the road surface (its curves run at the top of the composition: kerbs and sidewalks),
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
                float lower = em.HasComponent<NetCompositionData>(nodeComposition) ? em.GetComponentData<NetCompositionData>(nodeComposition).m_SurfaceHeight.min : 0f;
                surface.AddStrip(g.m_Left.m_Left, g.m_Left.m_Right, lower);
                if (g.m_MiddleRadius > 0f)
                {
                    // Roundabout: the right half is split on a curve running to the middle (as in the game's RaycastJobs).
                    Bezier4x3 middle = MathUtils.Lerp(g.m_Right.m_Left, g.m_Right.m_Right, 0.5f);
                    middle.d = g.m_Middle.d;
                    surface.AddStrip(g.m_Right.m_Left, middle, lower);
                    surface.AddStrip(middle, g.m_Right.m_Right, lower);
                }
                else
                {
                    // Crossing: each half runs from the road's border to the corner, then on to the middle curve, which closes the centre.
                    surface.AddStrip(g.m_Left.m_Right, g.m_Middle, lower);
                    surface.AddStrip(g.m_Middle, g.m_Right.m_Left, lower);
                    surface.AddStrip(g.m_Right.m_Left, g.m_Right.m_Right, lower);
                }
                // The road's own end half too: marking points sit on the game's lines, which can stop a little before the node.
                if (em.HasComponent<EdgeGeometry>(edge) && em.HasComponent<NetCompositionData>(composition.m_Edge))
                {
                    Segment end = isStart ? em.GetComponentData<EdgeGeometry>(edge).m_Start : em.GetComponentData<EdgeGeometry>(edge).m_End;
                    surface.AddStrip(end.m_Left, end.m_Right, em.GetComponentData<NetCompositionData>(composition.m_Edge).m_SurfaceHeight.min);
                }
            }
        }

        // Ring point index (saved as a byte): kRingIndex + row x kRingSlots + slot, above any road end's points.
        private const int kRingIndex = 96, kRingSlots = 8, kRingRows = (256 - kRingIndex) / kRingSlots;

        /// <summary>The ring row of a point index, -1 for a road end point.</summary>
        public static int RingRow(int index) => index >= kRingIndex ? (index - kRingIndex) / kRingSlots : -1;

        /// <summary>A point across the ring of a roundabout, not of a road end.</summary>
        public static bool IsRing(int index) => index >= kRingIndex;

        /// <summary>Two points on one road end, or on one row of a ring: a line between them runs straight across.</summary>
        public static bool SameEnd(Entity edgeA, int indexA, Entity edgeB, int indexB) => edgeA == edgeB && RingRow(indexA) == RingRow(indexB);

        /// <summary>Id of the road end or ring row a point lies on, unique in the node (MarkingContour's Road).</summary>
        public static int EndId(Entity edge, int index) => RingRow(index) < 0 ? edge.Index : int.MaxValue - RingRow(index);

        private static readonly List<float> s_Angles = new List<float>();
        private static readonly List<float> s_Radii = new List<float>();
        private static readonly List<float> s_Rows = new List<float>();

        /// <summary>
        /// Appends the rows of points across the ring of a roundabout node, saved with the node as their edge (index: kRingIndex +
        /// row x kRingSlots + slot): one per lane border, from the island out.
        /// A row on each road's axis, then the gap to the next road split in equal arcs of at most 90 degrees (at least one middle row).
        /// Lane borders come from the game's own ring lanes: centres at middle radius + (i + 0.5) x pitch (LaneSystem.CreateRoundaboutCarLanes).
        /// </summary>
        /// Returns whether the node is a roundabout, even when it has no ring lanes to put points on.
        private static bool GetRingPoints(EntityManager em, Entity node, List<NodePoint> result, MarkingSurface lift)
        {
            if (!em.HasComponent<Node>(node) || !em.HasBuffer<ConnectedEdge>(node)) return false;
            float3 center = em.GetComponentData<Node>(node).m_Position;
            float inner = 0f;
            DynamicBuffer<ConnectedEdge> edges = em.GetBuffer<ConnectedEdge>(node, true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!em.HasComponent<Edge>(edge)) continue;
                bool isStart = em.GetComponentData<Edge>(edge).m_Start == node;
                if (isStart ? em.HasComponent<StartNodeGeometry>(edge) : em.HasComponent<EndNodeGeometry>(edge))
                    inner = math.max(inner, isStart ? em.GetComponentData<StartNodeGeometry>(edge).m_Geometry.m_MiddleRadius : em.GetComponentData<EndNodeGeometry>(edge).m_Geometry.m_MiddleRadius);
            }
            if (inner <= 0f) return false;
            GetRingRows(em, node, s_Rows);
            if (s_Rows.Count == 0 || !em.HasBuffer<Game.Net.SubLane>(node)) return true;

            s_Radii.Clear();
            DynamicBuffer<Game.Net.SubLane> lanes = em.GetBuffer<Game.Net.SubLane>(node, true);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (em.HasComponent<MasterLane>(lane) || !em.HasComponent<Game.Net.CarLane>(lane) || !em.HasComponent<Curve>(lane)) continue;
                if ((em.GetComponentData<Game.Net.CarLane>(lane).m_Flags & CarLaneFlags.Roundabout) == 0) continue;
                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                float a = math.distance(curve.a.xz, center.xz), d = math.distance(curve.d.xz, center.xz);
                // Ring lanes only: entries, exits and lane changes run between two radii.
                if (math.abs(a - d) > 0.1f) continue;
                bool known = false;
                foreach (float r in s_Radii) known |= math.abs(r - a) < 0.3f;
                if (!known) s_Radii.Add(a);
            }
            if (s_Radii.Count == 0) return true;
            s_Radii.Sort();
            float pitch = 2f * (s_Radii[0] - inner);
            if (pitch <= 0f) return true;

            for (int row = 0; row < s_Rows.Count; row++)
            {
                float angle = s_Rows[row];
                float3 radial = new float3(math.cos(angle), 0f, math.sin(angle));
                var point = new MarkingPoint { Direction = new float3(-radial.z, 0f, radial.x), Ring = true };
                // Slot 0 was the island kerb, 1 m inside the middle radius: left out, too close to the first lane border.
                for (int slot = 1; slot <= s_Radii.Count + 1 && slot < kRingSlots; slot++)
                {
                    point.Position = center + radial * (inner + (slot - 1) * pitch);
                    if (lift != null) point.Position = lift.Snap(point.Position);
                    // shortcut: ring points are not dragged (no limits), add radial limits if offsets are wanted there.
                    result.Add(new NodePoint { Edge = node, Index = kRingIndex + row * kRingSlots + slot, Point = point, Across = radial });
                }
            }
            return true;
        }

        // Two road ends this close to in line (cos 30 degrees) carry one road through the crossing.
        private const float kThroughCos = 0.866f;
        // A through row closer than this to a road end is left out.
        private const float kRowGap = 1f;

        private static readonly List<int2> s_Ends = new List<int2>();
        private static readonly List<Bezier4x3> s_Curves = new List<Bezier4x3>();

        /// <summary>
        /// Appends rows of points across each road running straight through a crossing (two road ends near in line, with as many
        /// points) with no other road on one of its sides (a T, not an X: there the rows would crowd the centre) and a side road with a
        /// median (its wide mouth leaves the through road without a line to stop at), saved like ring rows
        /// with the node as their edge, slots from 0: one row in the middle, each point on the line a marking would draw between the
        /// matching points of the two ends.
        /// <paramref name="first"/> to <paramref name="last"/> are the road end points in <paramref name="result"/>, grouped by edge.
        /// </summary>
        private static void GetThroughPoints(EntityManager em, Entity node, List<NodePoint> result, int first, int last, MarkingSurface lift)
        {
            s_Ends.Clear();
            for (int i = first; i < last; i++)
            {
                if (i == first || result[i].Edge != result[i - 1].Edge) s_Ends.Add(new int2(i, 1));
                else s_Ends[s_Ends.Count - 1] += new int2(0, 1);
            }
            int row = 0;
            for (int a = 0; a < s_Ends.Count; a++)
            {
                for (int b = a + 1; b < s_Ends.Count; b++)
                {
                    int2 endA = s_Ends[a], endB = s_Ends[b];
                    int count = endA.y;
                    // shortcut: a road with more than kRingSlots lane borders gets no through row, widen the slots if one needs it.
                    if (count != endB.y || count > kRingSlots) continue;
                    NodePoint pa = result[endA.x], pb = result[endB.x];
                    if (math.dot(Flat(pa.Point.Direction), Flat(pb.Point.Direction)) > -kThroughCos) continue;
                    float2 axis = math.normalizesafe(pb.Point.Position.xz - pa.Point.Position.xz);
                    bool left = false, right = false, median = false;
                    for (int c = 0; c < s_Ends.Count; c++)
                    {
                        if (c == a || c == b) continue;
                        float2 to = result[s_Ends[c].x].Point.Position.xz - pa.Point.Position.xz;
                        if (axis.x * to.y - axis.y * to.x > 0f) left = true;
                        else right = true;
                        median |= HasMedian(em, result[s_Ends[c].x].Edge);
                    }
                    if (left && right || !median) continue;
                    // Both ends count their points from their edge's left: the other way round when the edges run head to head.
                    bool reversed = math.dot(pa.Across, pb.Across) < 0f;
                    s_Curves.Clear();
                    for (int k = 0; k < count; k++)
                        s_Curves.Add(MarkingStrokes.GetCurve(result[endA.x + k].Point, result[endB.x + (reversed ? count - 1 - k : k)].Point, false));
                    AddThroughRow(node, result, lift, ref row);
                }
            }
        }

        private static readonly List<float2> s_Lanes = new List<float2>();

        /// <summary>A road whose driving lanes leave a gap between them: a median, an island or a tram strip in the middle.</summary>
        private static bool HasMedian(EntityManager em, Entity edge)
        {
            if (!em.HasComponent<Composition>(edge)) return false;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (!em.HasBuffer<NetCompositionLane>(composition)) return false;
            s_Lanes.Clear();
            foreach (NetCompositionLane lane in em.GetBuffer<NetCompositionLane>(composition, true))
            {
                if ((lane.m_Flags & LaneFlags.Road) == 0 || (lane.m_Flags & LaneFlags.Master) != 0 || !em.HasComponent<NetLaneData>(lane.m_Lane)) continue;
                float half = em.GetComponentData<NetLaneData>(lane.m_Lane).m_Width * 0.5f;
                s_Lanes.Add(new float2(lane.m_Position.x - half, lane.m_Position.x + half));
            }
            s_Lanes.Sort((x, y) => x.x.CompareTo(y.x));
            float reach = float.MinValue;
            for (int i = 0; i < s_Lanes.Count; i++)
            {
                if (i > 0 && s_Lanes[i].x - reach > kMedianGap) return true;
                reach = math.max(reach, s_Lanes[i].y);
            }
            return false;
        }

        // Lanes further apart than this have a median between them; lane borders merge within MarkingStrokes.kMergeDistance.
        private const float kMedianGap = 0.5f;

        /// <summary>One row across the middle of s_Curves, left out when the road ends are too close for it.</summary>
        private static void AddThroughRow(Entity node, List<NodePoint> result, MarkingSurface lift, ref int row)
        {
            if (row >= kRingRows || math.distance(s_Curves[0].a.xz, s_Curves[0].d.xz) < 2f * kRowGap) return;
            int start = result.Count;
            for (int k = 0; k < s_Curves.Count; k++)
            {
                Bezier4x3 curve = s_Curves[k];
                float3 position = MathUtils.Position(curve, 0.5f);
                var point = new MarkingPoint { Position = lift != null ? lift.Snap(position) : position, Direction = Flat(MathUtils.Tangent(curve, 0.5f)), Ring = true };
                result.Add(new NodePoint { Edge = node, Index = kRingIndex + row * kRingSlots + k, Point = point });
            }
            float3 across = Flat(result[result.Count - 1].Point.Position - result[start].Point.Position);
            for (int i = start; i < result.Count; i++)
            {
                NodePoint point = result[i];
                point.Across = across;
                result[i] = point;
            }
            row++;
        }

        private static readonly List<NodePoint> s_RowPoints = new List<NodePoint>();

        /// <summary>
        /// The angle around the node of each row of points saved with the node itself (across a roundabout's ring, or across a road
        /// running through), by row number: from the node's position to the row's first point. Rows are numbered in an order that
        /// shifts when the roads change (EdgeRemapSystem moves the saved rows back by these angles).
        /// </summary>
        public static void GetRowAngles(EntityManager em, Entity node, List<float> rows)
        {
            rows.Clear();
            if (!em.HasComponent<Node>(node)) return;
            float3 center = em.GetComponentData<Node>(node).m_Position;
            s_RowPoints.Clear();
            GetNodePoints(em, node, s_RowPoints);
            foreach (NodePoint point in s_RowPoints)
            {
                if (point.Edge == node && RingRow(point.Index) == rows.Count) rows.Add(math.atan2(point.Point.Position.z - center.z, point.Point.Position.x - center.x));
            }
        }

        /// <summary>
        /// The angle around the node of each ring row, by row number: a row on each road's axis, then the gap to the next road split
        /// in equal arcs of at most 90 degrees. Rows count from the road at the lowest angle, so they all shift when a road crosses
        /// -180 degrees (EdgeRemapSystem moves the saved rows back).
        /// </summary>
        private static void GetRingRows(EntityManager em, Entity node, List<float> rows)
        {
            rows.Clear();
            if (!em.HasComponent<Node>(node) || !em.HasBuffer<ConnectedEdge>(node)) return;
            float3 center = em.GetComponentData<Node>(node).m_Position;
            s_Angles.Clear();
            DynamicBuffer<ConnectedEdge> edges = em.GetBuffer<ConnectedEdge>(node, true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!em.HasComponent<Edge>(edge) || !em.HasComponent<EdgeGeometry>(edge)) continue;
                bool isStart = em.GetComponentData<Edge>(edge).m_Start == node;
                Segment end = isStart ? em.GetComponentData<EdgeGeometry>(edge).m_Start : em.GetComponentData<EdgeGeometry>(edge).m_End;
                float3 mid = isStart ? (end.m_Left.a + end.m_Right.a) * 0.5f : (end.m_Left.d + end.m_Right.d) * 0.5f;
                s_Angles.Add(math.atan2(mid.z - center.z, mid.x - center.x));
            }
            s_Angles.Sort();
            for (int i = 0; i < s_Angles.Count; i++)
            {
                float from = s_Angles[i];
                float gap = s_Angles.Count == 1 ? 2f * math.PI : (s_Angles[(i + 1) % s_Angles.Count] - from + 2f * math.PI) % (2f * math.PI);
                int arcs = math.max(2, (int)math.ceil(gap / (0.5f * math.PI) - 0.003f));
                for (int k = 0; k < arcs && rows.Count < kRingRows; k++) rows.Add(from + gap * k / arcs);
            }
        }

        /// <summary>A ring point index moved to another row, same slot; any other index unchanged.</summary>
        public static int WithRingRow(int index, int row) => IsRing(index) ? kRingIndex + row * kRingSlots + (index - kRingIndex) % kRingSlots : index;

        public static bool TryFind(List<NodePoint> points, Entity edge, int index, out MarkingPoint point)
        {
            int found = IndexOf(points, edge, index);
            point = found >= 0 ? points[found].Point : default;
            return found >= 0;
        }

        public static int IndexOf(List<NodePoint> points, Entity edge, int index)
        {
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].Edge == edge && points[i].Index == index) return i;
            }
            return -1;
        }

        /// <summary>The node a road hit belongs to: the node itself, or the closer end of the edge.</summary>
        public static Entity GetNode(EntityManager em, Entity hit, float3 position)
        {
            Entity node = hit;
            if (!em.HasComponent<Node>(hit))
            {
                if (!em.HasComponent<Edge>(hit)) return Entity.Null;
                Edge ends = em.GetComponentData<Edge>(hit);
                if (!em.HasComponent<Node>(ends.m_Start) || !em.HasComponent<Node>(ends.m_End)) return Entity.Null;
                node = NearerStart(em, hit, position) ? ends.m_Start : ends.m_End;
            }
            return IsIntersection(em, node) ? node : Entity.Null;
        }

        /// <summary>
        /// A node worth marking: three roads or more, a roundabout, or two roads of different types (lanes added or dropped). A node
        /// joining two roads of one type, or ending one, is not, unless it already holds markings, which stay editable.
        /// </summary>
        public static bool IsIntersection(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<ConnectedEdge>(node)) return false;
            if (em.HasBuffer<MarkingLine>(node) || em.HasBuffer<MarkingFiller>(node)) return true;
            int roads = 0;
            Entity type = Entity.Null;
            foreach (ConnectedEdge connected in em.GetBuffer<ConnectedEdge>(node, true))
            {
                if (!em.HasComponent<Edge>(connected.m_Edge)) continue;
                Edge ends = em.GetComponentData<Edge>(connected.m_Edge);
                // ConnectedEdge also lists roads that only pass by the node.
                bool isStart = ends.m_Start == node;
                if (!isStart && ends.m_End != node) continue;
                if (++roads >= 3) return true;
                Entity prefab = em.HasComponent<PrefabRef>(connected.m_Edge) ? em.GetComponentData<PrefabRef>(connected.m_Edge).m_Prefab : Entity.Null;
                if (roads == 2 && prefab != type) return true;
                type = prefab;
                if (isStart ? em.HasComponent<StartNodeGeometry>(connected.m_Edge) && em.GetComponentData<StartNodeGeometry>(connected.m_Edge).m_Geometry.m_MiddleRadius > 0f
                            : em.HasComponent<EndNodeGeometry>(connected.m_Edge) && em.GetComponentData<EndNodeGeometry>(connected.m_Edge).m_Geometry.m_MiddleRadius > 0f) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a position on an edge lies nearer its start than its end, by the edge's own ends: a big roundabout's centre lies far
        /// from where its roads meet it.
        /// </summary>
        public static bool NearerStart(EntityManager em, Entity edge, float3 position)
        {
            float3 start, end;
            if (em.HasComponent<EdgeGeometry>(edge))
            {
                EdgeGeometry geometry = em.GetComponentData<EdgeGeometry>(edge);
                start = (geometry.m_Start.m_Left.a + geometry.m_Start.m_Right.a) * 0.5f;
                end = (geometry.m_End.m_Left.d + geometry.m_End.m_Right.d) * 0.5f;
            }
            else
            {
                Edge ends = em.GetComponentData<Edge>(edge);
                start = em.GetComponentData<Node>(ends.m_Start).m_Position;
                end = em.GetComponentData<Node>(ends.m_End).m_Position;
            }
            return math.distancesq(start, position) <= math.distancesq(end, position);
        }
    }
}
