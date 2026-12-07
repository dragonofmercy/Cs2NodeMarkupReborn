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
        public bool Crosswalk;
        public MarkingPoint A;
        public MarkingPoint B;
    }

    /// <summary>Lays the lines of a node out in parts (spans between crossings) with their saved looks.</summary>
    public static class MarkingLayout
    {
        public static void Build(DynamicBuffer<MarkingLine> lines, bool hasSegments, DynamicBuffer<MarkingSegment> segments, List<NodePoint> points, List<LinePart> parts)
        {
            int count = lines.Length;
            var pa = new MarkingPoint[count];
            var pb = new MarkingPoint[count];
            var ok = new bool[count];
            var crosswalk = new bool[count];
            var axes = new Bezier4x3[count];
            for (int i = 0; i < count; i++)
            {
                MarkingLine line = lines[i];
                ok[i] = MarkingPoints.TryFind(points, line.m_EdgeA, line.m_IndexA, out pa[i])
                    && MarkingPoints.TryFind(points, line.m_EdgeB, line.m_IndexB, out pb[i]);
                if (!ok[i]) continue;
                crosswalk[i] = line.m_Style == LineStyle.Zebra && line.m_EdgeA == line.m_EdgeB;
                if (!crosswalk[i]) axes[i] = MarkingStrokes.GetCurve(pa[i], pb[i], false);
            }

            var crossings = new List<float>();
            var spans = new List<float2>();
            for (int i = 0; i < count; i++)
            {
                if (!ok[i]) continue;
                MarkingLine line = lines[i];
                if (crosswalk[i])
                {
                    parts.Add(new LinePart
                    {
                        Line = i, Range = new float2(0f, 1f), Look = line.Look, Crosswalk = true, A = pa[i], B = pb[i],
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

                foreach (float2 span in spans)
                {
                    LineLook look = line.Look;
                    if (hasSegments)
                    {
                        float mid = (span.x + span.y) * 0.5f;
                        for (int s = 0; s < segments.Length; s++)
                        {
                            MarkingSegment seg = segments[s];
                            if (seg.IsOn(line) && seg.m_From <= mid && mid <= seg.m_To)
                            {
                                look = seg.Range.Look;
                                break;
                            }
                        }
                    }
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
            if (part.Crosswalk) MarkingStrokes.GetStrokes(look.Style, look.Width, look.Dash, look.Gap, part.A, part.B, true, strokes);
            else MarkingStrokes.GetPartStrokes(look, part.Axis, part.Range, strokes);
        }
    }
}
