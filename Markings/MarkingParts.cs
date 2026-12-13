using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;
using UnityEngine;

namespace IMT.Markings
{
    public struct LineLook
    {
        public LineStyle Style;
        public Color32 Color;
        public float Width;
        public float Dash;
        public float Gap;
        public bool Hidden;
        // Crosswalks only (lines and their segments leave them at 0).
        public float Offset;
        public float LineWidth;
        /// <summary>Crosswalks: the space they keep between their far border and the lines leaving them.</summary>
        public float OffsetAfter;
        /// <summary>SolidAndDashed: the dashed line on the other side; SharkTeeth: the points.</summary>
        public bool Invert;
        /// <summary>Segments only (a line has its own): the length left undrawn from the A side end and from the B side end, in metres.</summary>
        public float CutA;
        public float CutB;
    }

    /// <summary>A look over [From, To] of a line axis (A to B direction).</summary>
    public struct LookRange
    {
        public float From;
        public float To;
        public LineLook Look;
    }

    /// <summary>The ground a crosswalk covers (xz corners in order around it).</summary>
    public struct Quad
    {
        public float2 A, B, C, D;

        public bool Contains(float2 p)
        {
            // Inside a convex quad: on the same side of all four edges.
            float s0 = Side(A, B, p), s1 = Side(B, C, p), s2 = Side(C, D, p), s3 = Side(D, A, p);
            return (s0 >= 0f && s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s0 <= 0f && s1 <= 0f && s2 <= 0f && s3 <= 0f);
        }

        private static float Side(float2 a, float2 b, float2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
    }

    /// <summary>Pure part layout of a line: where other lines cross it, and which look covers which span (unit-checked by Tests/).</summary>
    public static class MarkingParts
    {
        private const int kTrimSteps = 64;

        /// <summary>
        /// Where a line leaves the crosswalks it runs through from its start (fromEnd: from its end, walking back), as a curve
        /// parameter: 0 (1) when its start (end) runs through none. The line starts at the crosswalk's far border, as in the original.
        /// </summary>
        public static float Trim(Bezier4x3 axis, List<Quad> crosswalks, bool fromEnd)
        {
            float origin = fromEnd ? 1f : 0f, step = (fromEnd ? -1f : 1f) / kTrimSteps;
            if (crosswalks.Count == 0) return origin;
            // Walk to the first crosswalk, on this end's half only (the other half belongs to the other end), then through it.
            int i = 0;
            while (i <= kTrimSteps / 2 && !Inside(axis, origin + i * step, crosswalks)) i++;
            if (i > kTrimSteps / 2) return origin;
            while (i <= kTrimSteps && Inside(axis, origin + i * step, crosswalks)) i++;
            if (i > kTrimSteps) return 1f - origin;
            // Bisect the border between the last step inside and the first outside.
            float inside = origin + (i - 1) * step, outside = origin + i * step;
            for (int k = 0; k < 12; k++)
            {
                float middle = (inside + outside) * 0.5f;
                if (Inside(axis, middle, crosswalks)) inside = middle;
                else outside = middle;
            }
            return outside;
        }

        /// <summary>The drawn range of a line whose first start and last end metres are left out; x >= y when nothing is left.</summary>
        public static float2 Cut(Bezier4x3 axis, float start, float end) => Cut(axis, new float2(0f, 1f), start, end);

        /// <summary>The same for a range of the line: metres from the range's own ends.</summary>
        public static float2 Cut(Bezier4x3 axis, float2 range, float start, float end)
        {
            Bounds1 head = new Bounds1(range.x, range.y), tail = head;
            MathUtils.ClampLength(axis, ref head, start);
            MathUtils.ClampLengthInverse(axis, ref tail, end);
            return new float2(head.max, tail.min);
        }

        private static bool Inside(Bezier4x3 axis, float t, List<Quad> crosswalks)
        {
            float2 p = MathUtils.Position(axis, t).xz;
            foreach (Quad quad in crosswalks)
            {
                if (quad.Contains(p)) return true;
            }
            return false;
        }

        /// <summary>An intersection closer than this to an end of BOTH curves is a V contact and is ignored.</summary>
        public const float kEndDistance = 0.3f;

        private const int kSegments = 32;
        private const float kTolerance = 1e-4f; // a contact exactly on an end or vertex may land a hair outside [0,1]

        // Reused scratch buffers; main thread only.
        private static readonly List<float> s_Found = new List<float>();
        private static readonly float2[] s_Polyline = new float2[kSegments + 1];

        public static void AddCrossings(Bezier4x3 axis, Bezier4x3 other, List<float> crossings)
        {
            List<float> found = s_Found;
            found.Clear();
            float2[] poly = s_Polyline;
            poly[0] = other.a.xz;
            for (int j = 1; j <= kSegments; j++) poly[j] = MathUtils.Position(other, j / (float)kSegments).xz;
            float3 axisStart = axis.a, axisEnd = axis.d, otherStart = other.a, otherEnd = other.d;
            float2 p = axis.a.xz;
            for (int i = 0; i < kSegments; i++)
            {
                float2 p1 = MathUtils.Position(axis, (i + 1) / (float)kSegments).xz;
                float2 q = poly[0];
                for (int j = 0; j < kSegments; j++)
                {
                    float2 q1 = poly[j + 1];
                    float2 r = p1 - p, s = q1 - q;
                    float denominator = r.x * s.y - r.y * s.x;
                    if (denominator != 0f)
                    {
                        float2 d = q - p;
                        float t = (d.x * s.y - d.y * s.x) / denominator;
                        float u = (d.x * r.y - d.y * r.x) / denominator;
                        if (t >= -kTolerance && t <= 1f + kTolerance && u >= -kTolerance && u <= 1f + kTolerance)
                        {
                            t = math.clamp(t, 0f, 1f);
                            float2 hit = p + r * t;
                            bool nearAxisEnd = math.distance(hit, axisStart.xz) < kEndDistance || math.distance(hit, axisEnd.xz) < kEndDistance;
                            bool nearOtherEnd = math.distance(hit, otherStart.xz) < kEndDistance || math.distance(hit, otherEnd.xz) < kEndDistance;
                            if (!(nearAxisEnd && nearOtherEnd)) found.Add((i + t) / kSegments);
                        }
                    }
                    q = q1;
                }
                p = p1;
            }

            found.Sort();
            float last = float.NegativeInfinity;
            foreach (float t in found)
            {
                if (t - last < 1e-3f) continue;
                crossings.Add(t);
                last = t;
            }
        }

        public static void GetParts(List<float> crossings, List<float2> parts)
        {
            crossings.Sort();
            float start = 0f;
            float last = float.NegativeInfinity;
            foreach (float c in crossings)
            {
                if (c - last < 1e-3f) continue;
                parts.Add(new float2(start, c));
                start = c;
                last = c;
            }
            parts.Add(new float2(start, 1f));
        }

        public static int Find(List<LookRange> ranges, float t)
        {
            for (int i = 0; i < ranges.Count; i++)
            {
                if (ranges[i].From <= t && t <= ranges[i].To) return i;
            }
            return -1;
        }

        /// <summary>
        /// The span at index (its middle is on a saved look) with its neighbours on the same look: what was one segment before new
        /// crossings split it.
        /// </summary>
        public static float2 Reach(List<float2> spans, List<LookRange> ranges, int index)
        {
            int found = Find(ranges, math.csum(spans[index]) * 0.5f), first = index, last = index;
            while (first > 0 && Find(ranges, math.csum(spans[first - 1]) * 0.5f) == found) first--;
            while (last < spans.Count - 1 && Find(ranges, math.csum(spans[last + 1]) * 0.5f) == found) last++;
            return new float2(spans[first].x, spans[last].y);
        }

        public static void Set(List<LookRange> ranges, float from, float to, LineLook look)
        {
            Clear(ranges, from, to);
            ranges.Add(new LookRange { From = from, To = to, Look = look });
        }

        public static void Clear(List<LookRange> ranges, float from, float to)
        {
            for (int i = ranges.Count - 1; i >= 0; i--)
            {
                LookRange range = ranges[i];
                if (range.From >= to || range.To <= from) continue;
                ranges.RemoveAt(i);
                // What is left keeps its cut at its outer end only.
                LineLook left = range.Look, right = range.Look;
                left.CutB = right.CutA = 0f;
                if (range.From < from) ranges.Add(new LookRange { From = range.From, To = from, Look = left });
                if (range.To > to) ranges.Add(new LookRange { From = to, To = range.To, Look = right });
            }
        }
    }
}
