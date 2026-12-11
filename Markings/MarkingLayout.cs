using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Entities;
using Unity.Mathematics;

namespace IMT.Markings
{
    public struct LinePart
    {
        public int Line;
        public float2 Range;
        public LineLook Look;
        public Bezier4x3 Axis;
        public bool Selectable;
        /// <summary>A whole crosswalk: Axis is its middle line, it has no crossings and no segments.</summary>
        public bool Crosswalk;
        public MarkingPoint A;
        public MarkingPoint B;
    }

    /// <summary>Lays the lines of a node out in parts (spans between crossings) with their saved looks.</summary>
    public static class MarkingLayout
    {
        // Reused across calls (Build runs every frame); single-threaded main thread use only.
        private static MarkingPoint[] s_Pa = new MarkingPoint[0];
        private static MarkingPoint[] s_Pb = new MarkingPoint[0];
        private static bool[] s_Ok = new bool[0];
        private static bool[] s_Crosswalk = new bool[0];
        private static Bezier4x3[] s_Axes = new Bezier4x3[0];
        private static readonly List<float> s_Crossings = new List<float>();
        private static readonly List<float2> s_Spans = new List<float2>();
        private static readonly List<LookRange> s_Ranges = new List<LookRange>();

        public static void Build(DynamicBuffer<MarkingLine> lines, bool hasSegments, DynamicBuffer<MarkingSegment> segments, List<NodePoint> points, List<LinePart> parts)
        {
            int count = lines.Length;
            if (s_Axes.Length < count)
            {
                s_Pa = new MarkingPoint[count];
                s_Pb = new MarkingPoint[count];
                s_Ok = new bool[count];
                s_Crosswalk = new bool[count];
                s_Axes = new Bezier4x3[count];
            }
            MarkingPoint[] pa = s_Pa, pb = s_Pb;
            bool[] ok = s_Ok, crosswalk = s_Crosswalk;
            Bezier4x3[] axes = s_Axes;
            for (int i = 0; i < count; i++)
            {
                MarkingLine line = lines[i];
                ok[i] = MarkingPoints.TryFind(points, line.m_EdgeA, line.m_IndexA, out pa[i])
                    && MarkingPoints.TryFind(points, line.m_EdgeB, line.m_IndexB, out pb[i]);
                if (!ok[i]) continue;
                crosswalk[i] = MarkingStrokes.IsCrosswalk(line.m_Style) && line.m_EdgeA == line.m_EdgeB;
                if (!crosswalk[i]) axes[i] = MarkingStrokes.GetCurve(pa[i], pb[i], line.m_EdgeA == line.m_EdgeB);
            }

            List<float> crossings = s_Crossings;
            List<float2> spans = s_Spans;
            List<LookRange> ranges = s_Ranges;
            for (int i = 0; i < count; i++)
            {
                if (!ok[i]) continue;
                MarkingLine line = lines[i];
                if (crosswalk[i])
                {
                    parts.Add(new LinePart
                    {
                        Line = i, Range = new float2(0f, 1f), Look = line.Look, Axis = MarkingStrokes.CrosswalkAxis(line.Look, pa[i], pb[i]),
                        Selectable = true, Crosswalk = true, A = pa[i], B = pb[i],
                    });
                    continue;
                }

                crossings.Clear();
                spans.Clear();
                for (int j = 0; j < count; j++)
                {
                    if (j != i && ok[j] && !crosswalk[j]) MarkingParts.AddCrossings(axes[i], axes[j], crossings);
                }
                MarkingParts.GetParts(crossings, spans);
                ranges.Clear();
                for (int s = 0; hasSegments && s < segments.Length; s++)
                {
                    if (segments[s].IsOn(line)) ranges.Add(segments[s].Range);
                }

                foreach (float2 span in spans)
                {
                    LineLook look = line.Look;
                    int found = MarkingParts.Find(ranges, (span.x + span.y) * 0.5f);
                    if (found >= 0) look = ranges[found].Look;
                    // A crosswalk look between two roads is drawn solid (crosswalks are the same-edge case above).
                    if (MarkingStrokes.IsCrosswalk(look.Style)) look.Style = LineStyle.Solid;
                    parts.Add(new LinePart
                    {
                        Line = i, Range = span, Look = look, Axis = axes[i], Selectable = true, A = pa[i], B = pb[i],
                    });
                }
            }
        }

        public static void GetStrokes(LinePart part, List<Stroke> strokes)
        {
            LineLook look = part.Look;
            if (part.Crosswalk) MarkingStrokes.GetStrokes(look, part.A, part.B, true, strokes);
            else MarkingStrokes.GetPartStrokes(look, part.Axis, part.Range, strokes);
        }
    }
}
