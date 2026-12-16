using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    /// <summary>A corner of a filler: a point of a road end (Road = its id) or a crossing of lines (Road = -1, no Point).</summary>
    public struct ContourVertex
    {
        public Anchor Anchor;
        public int Road;
        public MarkingPoint Point;
    }

    /// <summary>A straight piece of the line drawn around a filler, and the side it runs along.</summary>
    public struct OutlinePiece
    {
        public Line3.Segment Line;
        public int Side;
    }

    /// <summary>Pure outline of a filler: from its vertices to curves, then to a polygon (unit-checked by Tests/).</summary>
    public static class MarkingContour
    {
        private const int kCurveSteps = 16;
        /// <summary>A smaller area cannot be closed, in square metres.</summary>
        private const float kMinArea = 0.5f;

        // Reused by GetCandidates, which runs every frame; main thread only.
        private static readonly List<ContourVertex> s_Vertices = new List<ContourVertex>();
        private static readonly List<Bezier4x3> s_Curves = new List<Bezier4x3>();
        private static readonly List<float2> s_Polygon = new List<float2>();

        /// <summary>
        /// One curve per side, each running from its first vertex. False when two vertices are not joined by anything any more (the
        /// curves are then incomplete). baseSide is the side the pattern is measured from: the first one on a road end, else the first.
        /// </summary>
        public static bool TryGetCurves(List<ContourVertex> vertices, Dictionary<int, Bezier4x3> axes, bool closed, List<Bezier4x3> curves, out int baseSide)
        {
            curves.Clear();
            baseSide = 0;
            int count = vertices.Count, sides = closed ? count : count - 1;
            bool found = false;
            for (int i = 0; i < sides; i++)
            {
                ContourVertex u = vertices[i], v = vertices[(i + 1) % count];
                if (OnRoadEnd(u, v))
                {
                    if (!found) baseSide = i;
                    found = true;
                    curves.Add(MarkingStrokes.Straight(u.Point.Position, v.Point.Position));
                }
                else if (MarkingAnchors.TryGetRange(u.Anchor, v.Anchor, out int line, out float2 range) && axes.TryGetValue(line, out Bezier4x3 axis))
                {
                    Bezier4x3 curve = MathUtils.Cut(axis, range);
                    curves.Add(MarkingAnchors.TryGetHit(u.Anchor, line, out float at) && at == range.x ? curve : MathUtils.Invert(curve));
                }
                else if (u.Road >= 0 && v.Road >= 0) curves.Add(MarkingStrokes.GetCurve(u.Point, v.Point, false));
                else return false;
            }

            // Lines can be shifted beside their point: a side on a road end joins the ends of its neighbours instead.
            for (int i = 0; i < sides; i++)
            {
                if (!OnRoadEnd(vertices[i], vertices[(i + 1) % count])) continue;
                int previous = (i + count - 1) % count, next = (i + 1) % count;
                float3 start = curves[i].a, end = curves[i].d;
                if (previous < sides && !OnRoadEnd(vertices[previous], vertices[i])) start = curves[previous].d;
                if (next < sides && !OnRoadEnd(vertices[next], vertices[(next + 1) % count])) end = curves[next].a;
                curves[i] = MarkingStrokes.Straight(start, end);
            }
            return true;
        }

        /// <summary>
        /// What can be picked after the started contour (indices into vertices, which holds every marker of the intersection): the
        /// unused vertices its last one can be joined to, and its first one when that closes an area.
        /// </summary>
        public static void GetCandidates(List<ContourVertex> vertices, List<int> contour, Dictionary<int, Bezier4x3> axes, List<int> candidates)
        {
            candidates.Clear();
            for (int i = 0; i < vertices.Count; i++)
            {
                if (contour.Contains(i)) continue;
                if (contour.Count > 0)
                {
                    s_Vertices.Clear();
                    s_Vertices.Add(vertices[contour[contour.Count - 1]]);
                    s_Vertices.Add(vertices[i]);
                    if (!TryGetCurves(s_Vertices, axes, false, s_Curves, out _)) continue;
                }
                candidates.Add(i);
            }
            if (contour.Count < 3) return;
            s_Vertices.Clear();
            foreach (int i in contour) s_Vertices.Add(vertices[i]);
            if (!TryGetCurves(s_Vertices, axes, true, s_Curves, out _)) return;
            GetPolygon(s_Curves, s_Polygon);
            if (Area(s_Polygon) >= kMinArea) candidates.Add(contour[0]);
        }

        private static bool OnRoadEnd(ContourVertex u, ContourVertex v) => u.Road >= 0 && u.Road == v.Road;

        // Reused by FindArea, which runs every frame; main thread only.
        private static readonly List<int2> s_Edges = new List<int2>();
        private static readonly HashSet<long> s_EdgeKeys = new HashSet<long>();
        private static readonly Dictionary<int, List<float2>> s_OnLine = new Dictionary<int, List<float2>>();
        private static readonly List<int> s_Ring = new List<int>();
        private static readonly List<float> s_Angles = new List<float>();
        private static readonly List<List<int>> s_Outgoing = new List<List<int>>();
        private static readonly List<int> s_Face = new List<int>();
        private static readonly List<Bezier4x3> s_FaceCurves = new List<Bezier4x3>();
        private static readonly List<Bezier4x3> s_Pair = new List<Bezier4x3>();
        private static readonly List<ContourVertex> s_PairVertices = new List<ContourVertex>();
        private static bool[] s_Used = new bool[64];

        /// <summary>
        /// The smallest area around p closed by the pieces of lines between markers, the road ends and the kerbs between neighbouring
        /// roads (indices into vertices, which holds every marker of the intersection, in order), with its curves. False when p is in none.
        /// </summary>
        public static bool FindArea(List<ContourVertex> vertices, Dictionary<int, Bezier4x3> axes, float2 p, List<int> area, List<Bezier4x3> curves)
        {
            area.Clear();
            curves.Clear();
            s_Edges.Clear();
            s_EdgeKeys.Clear();

            // Pieces of lines: neighbouring markers along each line.
            foreach (List<float2> list in s_OnLine.Values) list.Clear();
            for (int i = 0; i < vertices.Count; i++)
            {
                foreach (AnchorHit hit in vertices[i].Anchor.Hits)
                {
                    if (!s_OnLine.TryGetValue(hit.Line, out List<float2> list)) s_OnLine[hit.Line] = list = new List<float2>();
                    list.Add(new float2(hit.T, i));
                }
            }
            foreach (List<float2> list in s_OnLine.Values)
            {
                list.Sort((a, b) => a.x.CompareTo(b.x));
                for (int i = 1; i < list.Count; i++)
                {
                    int a = (int)list[i - 1].y, b = (int)list[i].y;
                    // A line along a road end (stop line) would double the ring below, which links its points one by one.
                    if (!OnRoadEnd(vertices[a], vertices[b]) || vertices[a].Point.Ring) AddEdge(a, b);
                }
            }

            // Road ends and kerbs: the ring of road points around the intersection.
            s_Ring.Clear();
            float2 centre = 0f;
            int roads = 0, firstRoad = -1;
            for (int i = 0; i < vertices.Count; i++)
            {
                // Ring points have no kerb between them: they are linked by line pieces only.
                if (vertices[i].Road < 0 || vertices[i].Point.Ring) continue;
                s_Ring.Add(i);
                centre += vertices[i].Anchor.Position.xz;
                if (firstRoad != vertices[i].Road) roads++;
                if (firstRoad < 0) firstRoad = vertices[i].Road;
            }
            if (roads > 1)
            {
                centre /= s_Ring.Count;
                s_Ring.Sort((a, b) => Angle(vertices[a].Anchor.Position.xz - centre).CompareTo(Angle(vertices[b].Anchor.Position.xz - centre)));
                for (int i = 0; i < s_Ring.Count; i++) AddEdge(s_Ring[i], s_Ring[(i + 1) % s_Ring.Count]);
            }

            // Half-edges 2e (x to y) and 2e + 1 (y to x), around each vertex by the angle they leave it at. Measured a step along the
            // curve: every curve from a road point leaves along its direction, the tangents alone tie.
            s_Angles.Clear();
            while (s_Outgoing.Count < vertices.Count) s_Outgoing.Add(new List<int>());
            for (int i = 0; i < vertices.Count; i++) s_Outgoing[i].Clear();
            for (int e = 0; e < s_Edges.Count; e++)
            {
                int2 edge = s_Edges[e];
                s_PairVertices.Clear();
                s_PairVertices.Add(vertices[edge.x]);
                s_PairVertices.Add(vertices[edge.y]);
                bool joined = TryGetCurves(s_PairVertices, axes, false, s_Pair, out _);
                Bezier4x3 curve = joined ? s_Pair[0] : MarkingStrokes.Straight(vertices[edge.x].Anchor.Position, vertices[edge.y].Anchor.Position);
                s_Angles.Add(Angle((MathUtils.Position(curve, 1f / kCurveSteps) - curve.a).xz));
                s_Angles.Add(Angle((MathUtils.Position(curve, 1f - 1f / kCurveSteps) - curve.d).xz));
                if (!joined) continue;
                s_Outgoing[edge.x].Add(2 * e);
                s_Outgoing[edge.y].Add(2 * e + 1);
            }
            for (int i = 0; i < vertices.Count; i++) s_Outgoing[i].Sort((a, b) => s_Angles[a].CompareTo(s_Angles[b]));

            // Each face: from a half-edge, turn at each vertex onto the half-edge next round from the way back.
            float best = float.MaxValue;
            if (s_Used.Length < s_Edges.Count * 2) s_Used = new bool[s_Edges.Count * 4];
            bool[] used = s_Used;
            Array.Clear(used, 0, s_Edges.Count * 2);
            for (int start = 0; start < s_Edges.Count * 2; start++)
            {
                if (used[start] || !s_Outgoing[Tail(start)].Contains(start)) continue;
                s_Face.Clear();
                bool simple = true;
                for (int h = start; !used[h]; )
                {
                    used[h] = true;
                    if (s_Face.Contains(Tail(h))) simple = false;
                    s_Face.Add(Tail(h));
                    List<int> around = s_Outgoing[Head(h)];
                    int back = around.IndexOf(h ^ 1);
                    h = around[(back + around.Count - 1) % around.Count];
                }
                if (!simple || s_Face.Count < 3) continue;
                s_PairVertices.Clear();
                foreach (int i in s_Face) s_PairVertices.Add(vertices[i]);
                if (!TryGetCurves(s_PairVertices, axes, true, s_FaceCurves, out _)) continue;
                GetPolygon(s_FaceCurves, s_Polygon);
                // Inner faces turn from x towards z; the outer one, the other way round, is negative and never taken.
                float size = SignedArea(s_Polygon);
                if (size < kMinArea || size >= best || !Contains(s_Polygon, p)) continue;
                best = size;
                area.Clear();
                area.AddRange(s_Face);
                curves.Clear();
                curves.AddRange(s_FaceCurves);
            }
            return area.Count > 0;

            void AddEdge(int a, int b)
            {
                if (a == b || !s_EdgeKeys.Add((long)math.min(a, b) << 32 | (uint)math.max(a, b))) return;
                s_Edges.Add(new int2(a, b));
            }
            int Tail(int h) => (h & 1) == 0 ? s_Edges[h >> 1].x : s_Edges[h >> 1].y;
            int Head(int h) => (h & 1) == 0 ? s_Edges[h >> 1].y : s_Edges[h >> 1].x;
        }

        private static float Angle(float2 v) => math.atan2(v.y, v.x);

        /// <summary>The shortest side: the base of a pattern laid on an area found by FindArea (chevrons then run along the long sides).</summary>
        public static int ShortestSide(List<Bezier4x3> curves)
        {
            int shortest = 0;
            for (int i = 1; i < curves.Count; i++)
            {
                if (MathUtils.Length(curves[i]) < MathUtils.Length(curves[shortest])) shortest = i;
            }
            return shortest;
        }

        /// <summary>
        /// The closed outline of the curves: the start of each, samples along those that are not straight, and the end of those the
        /// next one does not start from (lines shifted beside a shared point).
        /// </summary>
        public static void GetPolygon(List<Bezier4x3> curves, List<float2> polygon)
        {
            polygon.Clear();
            for (int i = 0; i < curves.Count; i++)
            {
                Bezier4x3 curve = curves[i];
                polygon.Add(curve.a.xz);
                var chord = new Line2.Segment(curve.a.xz, curve.d.xz);
                bool straight = MathUtils.Distance(chord, curve.b.xz, out _) < 0.01f && MathUtils.Distance(chord, curve.c.xz, out _) < 0.01f;
                for (int k = 1; !straight && k < kCurveSteps; k++) polygon.Add(MathUtils.Position(curve, k / (float)kCurveSteps).xz);
                if (math.distance(curve.d.xz, curves[(i + 1) % curves.Count].a.xz) > 0.01f) polygon.Add(curve.d.xz);
            }
        }

        /// <summary>The area inside the outline, whatever its winding.</summary>
        public static float Area(List<float2> polygon) => math.abs(SignedArea(polygon));

        /// <summary>Positive when the outline turns from x towards z.</summary>
        private static float SignedArea(List<float2> polygon)
        {
            float twice = 0f;
            for (int i = 1; i < polygon.Count - 1; i++)
            {
                // Measured from the first point: world positions are too large for a product.
                float2 a = polygon[i] - polygon[0], b = polygon[i + 1] - polygon[0];
                twice += a.x * b.y - a.y * b.x;
            }
            return twice * 0.5f;
        }

        /// <summary>
        /// The line running around the area at a distance from its sides, round at the corners. It is cut where it would come closer
        /// to another side (corners turned inwards). Heights are those of the curves.
        /// </summary>
        public static void GetOutline(List<Bezier4x3> curves, float distance, List<OutlinePiece> pieces)
        {
            pieces.Clear();
            s_Loop.Clear();
            s_LoopPoints.Clear();
            s_LoopSides.Clear();
            for (int i = 0; i < curves.Count; i++)
            {
                // Short steps even on straight sides: the road under them is not flat.
                int steps = math.clamp((int)math.ceil(MathUtils.Length(curves[i])), 1, 64);
                for (int k = 0; k <= steps; k++) AddLoopPoint(MathUtils.Position(curves[i], k / (float)steps), i);
            }
            int count = s_Loop.Count;
            if (count > 1 && math.distance(s_Loop[0], s_Loop[count - 1]) < 0.01f) count--;
            if (count < 3) return;
            if (count < s_Loop.Count) s_Loop.RemoveAt(count);

            float sign = SignedArea(s_Loop) < 0f ? -1f : 1f;
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                float2 before = Outwards(s_Loop[(i + count - 1) % count], s_Loop[i], sign), normal = Outwards(s_Loop[i], s_Loop[next], sign);
                float turn = math.atan2(before.x * normal.y - before.y * normal.x, math.dot(before, normal));
                // In a tip that closes to nothing the turn can come out either way.
                if (turn * sign > kOutlineTurn || math.abs(turn) > 3f)
                {
                    turn = math.abs(turn) * sign;
                    int arcs = (int)math.ceil(math.abs(turn) / 0.4f);
                    for (int k = 0; k < arcs; k++)
                    {
                        AddPiece(Around(i, before, turn * k / arcs, distance), Around(i, before, turn * (k + 1) / arcs, distance), s_LoopSides[(i + count - 1) % count], distance, pieces);
                    }
                }
                AddPiece(Around(i, normal, 0f, distance), Around(next, normal, 0f, distance), s_LoopSides[i], distance, pieces);
            }
        }

        /// <summary>A smaller turn, in radians, is a step along a curve and needs no round corner.</summary>
        private const float kOutlineTurn = 0.2f;

        private static void AddLoopPoint(float3 point, int side)
        {
            int last = s_Loop.Count - 1;
            if (last >= 0 && math.distance(s_Loop[last], point.xz) < 0.01f)
            {
                // The piece that leaves this point runs along the new side.
                s_LoopSides[last] = side;
                return;
            }
            s_Loop.Add(point.xz);
            s_LoopPoints.Add(point);
            s_LoopSides.Add(side);
        }

        private static float2 Outwards(float2 from, float2 to, float sign) => MathUtils.Right(math.normalizesafe(to - from)) * sign;

        private static float3 Around(int point, float2 normal, float angle, float distance)
        {
            float2 turned = MathUtils.RotateLeft(normal, angle) * distance;
            return s_LoopPoints[point] + new float3(turned.x, 0f, turned.y);
        }

        private static void AddPiece(float3 a, float3 b, int side, float distance, List<OutlinePiece> pieces)
        {
            bool clearA = IsClear(a.xz, distance), clearB = IsClear(b.xz, distance);
            if (!clearA && !clearB) return;
            if (clearA != clearB)
            {
                float3 kept = clearA ? a : b, cut = clearA ? b : a;
                for (int i = 0; i < 8; i++)
                {
                    float3 middle = (kept + cut) * 0.5f;
                    if (IsClear(middle.xz, distance)) kept = middle;
                    else cut = middle;
                }
                if (clearA) b = kept;
                else a = kept;
            }
            pieces.Add(new OutlinePiece { Line = new Line3.Segment(a, b), Side = side });
        }

        private static bool IsClear(float2 p, float distance)
        {
            for (int i = 0, j = s_Loop.Count - 1; i < s_Loop.Count; j = i++)
            {
                if (MathUtils.Distance(new Line2.Segment(s_Loop[j], s_Loop[i]), p, out _) < distance - 0.02f) return false;
            }
            return true;
        }

        // Main thread only. The area as points, with their heights and the side that leaves each.
        private static readonly List<float2> s_Loop = new List<float2>();
        private static readonly List<float3> s_LoopPoints = new List<float3>();
        private static readonly List<int> s_LoopSides = new List<int>();

        /// <summary>Even-odd: a part the outline goes around twice is outside.</summary>
        public static bool Contains(List<float2> polygon, float2 p)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                float2 a = polygon[i], b = polygon[j];
                if (a.y > p.y != b.y > p.y && p.x < a.x + (p.y - a.y) * (b.x - a.x) / (b.y - a.y)) inside = !inside;
            }
            return inside;
        }

        /// <summary>Which of <paramref name="count"/> stacked areas a click takes: the topmost (last) one hit, or the next one hit below the selected one, back to the top after the last. -1 = none.</summary>
        public static int Pick(int count, int selected, Predicate<int> hit)
        {
            int from = selected >= 0 && selected < count && hit(selected) ? selected : count;
            for (int i = from - 1; i >= 0; i--)
            {
                if (hit(i)) return i;
            }
            for (int i = count - 1; i >= from; i--)
            {
                if (hit(i)) return i;
            }
            return -1;
        }
    }
}
