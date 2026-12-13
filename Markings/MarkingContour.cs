using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    /// <summary>A corner of a filler: a point of a road end (Road = its id) or a crossing of lines (Road = -1, Point.Position = the anchor's).</summary>
    public struct ContourVertex
    {
        public Anchor Anchor;
        public int Road;
        public MarkingPoint Point;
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
                    curves.Add(StartsAt(u.Anchor, line, range.x) ? curve : MathUtils.Invert(curve));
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

        private static bool StartsAt(Anchor anchor, int line, float t)
        {
            foreach (var hit in anchor.Hits)
            {
                if (hit.Line == line) return hit.T == t;
            }
            return false;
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
        public static float Area(List<float2> polygon)
        {
            float twice = 0f;
            for (int i = 1; i < polygon.Count - 1; i++)
            {
                // Measured from the first point: world positions are too large for a product.
                float2 a = polygon[i] - polygon[0], b = polygon[i + 1] - polygon[0];
                twice += a.x * b.y - a.y * b.x;
            }
            return math.abs(twice) * 0.5f;
        }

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
