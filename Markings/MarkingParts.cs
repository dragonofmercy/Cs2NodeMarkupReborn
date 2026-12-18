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
        // Crosswalks and fillers only (lines and their segments leave them at 0). Fillers: Offset = inset from the border.
        public float Offset;
        /// <summary>Crosswalks: their side lines (DoubleZebra: the space between bands). Double lines: the space between the two lines.</summary>
        public float LineWidth;
        /// <summary>Crosswalks: the space they keep between their far border and the lines leaving them.</summary>
        public float OffsetAfter;
        /// <summary>SolidAndDashed: the dashed line on the other side; SharkTeeth: the points; FillerStripe: leaning the other way; FillerChevron: turned around.</summary>
        public bool Invert;
        /// <summary>Segments only (a line has its own): the length left undrawn from the A side end and from the B side end, in metres.</summary>
        public float CutA;
        public float CutB;
        /// <summary>Fillers only, in degrees: the stripes from the base side, or between the arms of a chevron.</summary>
        public float Angle;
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
        /// <summary>
        /// In metres: a contact exactly on an end or vertex may land a hair outside a piece (a road point lies on its stop line only
        /// up to float rounding, about 5e-4 m far from the map centre). Must stay within kBoundsMargin.
        /// </summary>
        private const float kTolerance = 0.01f;

        /// <summary>Segments are tested by runs of this many: a run whose bounds miss the other's is skipped whole.</summary>
        private const int kRun = 8;
        /// <summary>Bounds are grown by this much: a crossing exactly on a segment end must not be culled.</summary>
        private const float kBoundsMargin = 0.01f;

        // Reused scratch buffers; main thread only.
        private static readonly List<float> s_Found = new List<float>();
        private static readonly float2[] s_PolyA = new float2[kSegments + 1];
        private static readonly float2[] s_PolyB = new float2[kSegments + 1];
        private static readonly float4[] s_RunsA = new float4[kSegments / kRun];
        private static readonly float4[] s_RunsB = new float4[kSegments / kRun];

        /// <summary>
        /// Where axis crosses other, as t along axis. Both are cut in kSegments straight pieces; the curves are first checked by the
        /// hull of their control points, then the pieces by runs, so that lines far apart cost almost nothing (as in NodeMarkup).
        /// </summary>
        public static void AddCrossings(Bezier4x3 axis, Bezier4x3 other, List<float> crossings)
        {
            // A Bezier curve stays inside the hull of its control points.
            if (!Overlap(Hull(axis), Hull(other))) return;
            List<float> found = s_Found;
            found.Clear();
            Sample(axis, s_PolyA, s_RunsA);
            Sample(other, s_PolyB, s_RunsB);
            float2 axisStart = axis.a.xz, axisEnd = axis.d.xz, otherStart = other.a.xz, otherEnd = other.d.xz;
            for (int runA = 0; runA < s_RunsA.Length; runA++)
            {
                for (int runB = 0; runB < s_RunsB.Length; runB++)
                {
                    if (!Overlap(s_RunsA[runA], s_RunsB[runB])) continue;
                    for (int i = runA * kRun; i < (runA + 1) * kRun; i++)
                    {
                        float2 p = s_PolyA[i], r = s_PolyA[i + 1] - p;
                        float toleranceT = kTolerance / math.length(r);
                        for (int j = runB * kRun; j < (runB + 1) * kRun; j++)
                        {
                            float2 q = s_PolyB[j], s = s_PolyB[j + 1] - q;
                            float denominator = r.x * s.y - r.y * s.x;
                            if (denominator == 0f) continue;
                            float2 d = q - p;
                            float t = (d.x * s.y - d.y * s.x) / denominator;
                            float u = (d.x * r.y - d.y * r.x) / denominator;
                            float toleranceU = kTolerance / math.length(s);
                            if (t < -toleranceT || t > 1f + toleranceT || u < -toleranceU || u > 1f + toleranceU) continue;
                            t = math.clamp(t, 0f, 1f);
                            float2 hit = p + r * t;
                            bool nearAxisEnd = math.distance(hit, axisStart) < kEndDistance || math.distance(hit, axisEnd) < kEndDistance;
                            bool nearOtherEnd = math.distance(hit, otherStart) < kEndDistance || math.distance(hit, otherEnd) < kEndDistance;
                            if (!(nearAxisEnd && nearOtherEnd)) found.Add((i + t) / kSegments);
                        }
                    }
                }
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

        /// <summary>The curve as kSegments + 1 points, and the bounds (min xy, max zw) of each run of kRun pieces.</summary>
        private static void Sample(Bezier4x3 curve, float2[] poly, float4[] runs)
        {
            poly[0] = curve.a.xz;
            for (int i = 1; i <= kSegments; i++) poly[i] = MathUtils.Position(curve, i / (float)kSegments).xz;
            for (int run = 0; run < runs.Length; run++)
            {
                float2 min = poly[run * kRun], max = min;
                for (int i = run * kRun + 1; i <= (run + 1) * kRun; i++)
                {
                    min = math.min(min, poly[i]);
                    max = math.max(max, poly[i]);
                }
                runs[run] = new float4(min - kBoundsMargin, max + kBoundsMargin);
            }
        }

        private static float4 Hull(Bezier4x3 curve)
        {
            float2 min = math.min(math.min(curve.a.xz, curve.b.xz), math.min(curve.c.xz, curve.d.xz));
            float2 max = math.max(math.max(curve.a.xz, curve.b.xz), math.max(curve.c.xz, curve.d.xz));
            return new float4(min - kBoundsMargin, max + kBoundsMargin);
        }

        private static bool Overlap(float4 a, float4 b) => math.all(a.xy <= b.zw & b.xy <= a.zw);

        public static void GetParts(List<float> crossings, List<float2> parts)
        {
            crossings.Sort();
            float start = 0f;
            // A contact at an end (a line leaving a point under a stop line) makes no part; the stop line is still cut by it.
            float last = 0f;
            foreach (float c in crossings)
            {
                if (c - last < 1e-3f || c > 1f - 1e-3f) continue;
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

        /// <summary>The saved look covering the middle of a span, -1 if none.</summary>
        public static int Find(List<LookRange> ranges, float2 span) => Find(ranges, math.csum(span) * 0.5f);

        /// <summary>
        /// The span at index (its middle is on a saved look) with its neighbours on the same look: what was one segment before new
        /// crossings split it.
        /// </summary>
        public static float2 Reach(List<float2> spans, List<LookRange> ranges, int index)
        {
            int found = Find(ranges, spans[index]), first = index, last = index;
            while (first > 0 && Find(ranges, spans[first - 1]) == found) first--;
            while (last < spans.Count - 1 && Find(ranges, spans[last + 1]) == found) last++;
            return new float2(spans[first].x, spans[last].y);
        }
    }
}
