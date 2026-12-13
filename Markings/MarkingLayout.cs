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
        /// <summary>A line between two points of one road end.</summary>
        public bool StopLine;
        /// <summary>Drawn part of the line's axis: lines stop at the crosswalks they start or end in, at their own cuts and at those of their segments (the whole axis still selects).</summary>
        public float2 Trim;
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
        private static readonly List<Quad> s_QuadsA = new List<Quad>();
        private static readonly List<Quad> s_QuadsB = new List<Quad>();
        private static readonly List<Quad> s_Walks = new List<Quad>();
        private static readonly List<Entity> s_WalkEdges = new List<Entity>();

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
                if (crosswalk[i]) continue;
                pa[i] = MarkingStrokes.Shift(pa[i], line.m_ShiftA);
                pb[i] = MarkingStrokes.Shift(pb[i], line.m_ShiftB);
                axes[i] = MarkingStrokes.GetCurve(pa[i], pb[i], line.m_EdgeA == line.m_EdgeB);
            }

            // The ground of each crosswalk, by road end: lines starting or ending there are trimmed to it.
            s_Walks.Clear();
            s_WalkEdges.Clear();
            for (int j = 0; j < count; j++)
            {
                if (!ok[j] || !crosswalk[j]) continue;
                s_Walks.Add(MarkingStrokes.CrosswalkQuad(lines[j].Look, pa[j], pb[j]));
                s_WalkEdges.Add(lines[j].m_EdgeA);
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
                        Selectable = true, Crosswalk = true, Trim = new float2(0f, 1f), A = pa[i], B = pb[i],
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
                float2 trim = MarkingParts.Cut(axes[i], line.m_CutA, line.m_CutB);
                // Stop lines run along their road end: no crosswalk cuts them.
                if (line.m_EdgeA != line.m_EdgeB && s_Walks.Count > 0)
                {
                    GetCrosswalks(line.m_EdgeA, s_QuadsA);
                    GetCrosswalks(line.m_EdgeB, s_QuadsB);
                    trim = new float2(math.max(trim.x, MarkingParts.Trim(axes[i], s_QuadsA, false)), math.min(trim.y, MarkingParts.Trim(axes[i], s_QuadsB, true)));
                }
                ranges.Clear();
                for (int s = 0; hasSegments && s < segments.Length; s++)
                {
                    if (segments[s].IsOn(line)) ranges.Add(segments[s].Range);
                }

                for (int s = 0; s < spans.Count; s++)
                {
                    float2 span = spans[s], drawn = trim;
                    LineLook look = line.Look;
                    int found = MarkingParts.Find(ranges, (span.x + span.y) * 0.5f);
                    if (found >= 0) look = ranges[found].Look;
                    // A line in one piece again (its crossings are gone) has its own cuts only, those the panel edits.
                    if (spans.Count == 1) look.CutA = look.CutB = 0f;
                    if (look.CutA > 0f || look.CutB > 0f)
                    {
                        float2 reach = MarkingParts.Reach(spans, ranges, s), cut = MarkingParts.Cut(axes[i], reach, look.CutA, look.CutB);
                        drawn = new float2(math.max(trim.x, cut.x), math.min(trim.y, cut.y));
                        // Only the pieces at the ends of the reach show a cut, and save it when edited.
                        if (span.x > reach.x) look.CutA = 0f;
                        if (span.y < reach.y) look.CutB = 0f;
                    }
                    // A crosswalk look between two roads is drawn solid (crosswalks are the same-edge case above).
                    if (MarkingStrokes.IsCrosswalk(look.Style)) look.Style = LineStyle.Solid;
                    parts.Add(new LinePart
                    {
                        Line = i, Range = span, Look = look, Axis = axes[i], Selectable = true, StopLine = line.m_EdgeA == line.m_EdgeB, Trim = drawn, A = pa[i], B = pb[i],
                    });
                }
            }
        }

        private static void GetCrosswalks(Entity edge, List<Quad> quads)
        {
            quads.Clear();
            for (int j = 0; j < s_Walks.Count; j++)
            {
                if (s_WalkEdges[j] == edge) quads.Add(s_Walks[j]);
            }
        }

        public static void GetStrokes(LinePart part, List<Stroke> strokes)
        {
            LineLook look = part.Look;
            if (part.StopLine && look.Style == LineStyle.SharkTeeth) look.Invert = MarkingStrokes.TeethInvert(look.Invert, part.A, part.B);
            if (part.Crosswalk) MarkingStrokes.GetStrokes(look, part.A, part.B, true, strokes);
            else
            {
                float2 range = new float2(math.max(part.Range.x, part.Trim.x), math.min(part.Range.y, part.Trim.y));
                if (range.y - range.x > 1e-4f) MarkingStrokes.GetPartStrokes(look, part.Axis, range, strokes);
            }
        }
    }
}
