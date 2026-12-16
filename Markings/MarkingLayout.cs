using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Collections;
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

    /// <summary>A filler whose corners were all found: its sides, and the outline they make.</summary>
    public sealed class FillerShape
    {
        /// <summary>Index in the MarkingFiller buffer.</summary>
        public int Index;
        public LineLook Look;
        public readonly List<Bezier4x3> Curves = new List<Bezier4x3>();
        public readonly List<float2> Polygon = new List<float2>();
        /// <summary>The curve the pattern is measured from.</summary>
        public int BaseSide;
        /// <summary>The selection border around it, laid on the road: built by the renderer the first time it is drawn.</summary>
        public List<OutlinePiece> Outline;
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
        private static readonly List<int> s_WalkEnds = new List<int>();
        private static readonly Dictionary<int, Bezier4x3> s_FillerAxes = new Dictionary<int, Bezier4x3>();
        private static readonly List<ContourVertex> s_Contour = new List<ContourVertex>();

        /// <summary>Everything saved on a node laid out on its points; each list is filled again. A node may have fillers and no line.</summary>
        public static void Build(EntityManager em, Entity node, List<NodePoint> points, List<LinePart> parts, List<Anchor> anchors, List<FillerShape> shapes)
        {
            parts.Clear();
            anchors.Clear();
            shapes.Clear();
            DynamicBuffer<MarkingLine> lines = default;
            if (em.HasBuffer<MarkingLine>(node))
            {
                lines = em.GetBuffer<MarkingLine>(node, true);
                bool hasSegments = em.HasBuffer<MarkingSegment>(node);
                Build(lines, hasSegments, hasSegments ? em.GetBuffer<MarkingSegment>(node, true) : default, points, parts);
            }
            BuildAnchors(lines, points, parts, anchors);
            if (em.HasBuffer<MarkingFiller>(node) && em.HasBuffer<MarkingFillerVertex>(node)) BuildFillers(em.GetBuffer<MarkingFiller>(node, true), em.GetBuffer<MarkingFillerVertex>(node, true), lines, points, parts, anchors, shapes);
        }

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
                // A crosswalk's points lie across its road end: a shift slides its ends along it.
                pa[i] = MarkingStrokes.Shift(pa[i], line.m_ShiftA);
                pb[i] = MarkingStrokes.Shift(pb[i], line.m_ShiftB);
                crosswalk[i] = line.IsCrosswalk;
                if (crosswalk[i]) continue;
                axes[i] = MarkingStrokes.GetCurve(pa[i], pb[i], line.IsAcrossEnd);
            }

            // The ground of each crosswalk, by road end or ring row (EndId): lines starting or ending there are trimmed to it.
            s_Walks.Clear();
            s_WalkEnds.Clear();
            for (int j = 0; j < count; j++)
            {
                if (!ok[j] || !crosswalk[j]) continue;
                s_Walks.Add(MarkingStrokes.CrosswalkQuad(lines[j].Look, pa[j], pb[j]));
                s_WalkEnds.Add(MarkingPoints.EndId(lines[j].m_EdgeA, lines[j].m_IndexA));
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
                if (!line.IsAcrossEnd && s_Walks.Count > 0)
                {
                    GetCrosswalks(MarkingPoints.EndId(line.m_EdgeA, line.m_IndexA), s_QuadsA);
                    GetCrosswalks(MarkingPoints.EndId(line.m_EdgeB, line.m_IndexB), s_QuadsB);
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
                    int found = MarkingParts.Find(ranges, span);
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
                        Line = i, Range = span, Look = look, Axis = axes[i], Selectable = true, StopLine = line.IsAcrossEnd, Trim = drawn, A = pa[i], B = pb[i],
                    });
                }
            }
        }

        private static void GetCrosswalks(int end, List<Quad> quads)
        {
            quads.Clear();
            for (int j = 0; j < s_Walks.Count; j++)
            {
                if (s_WalkEnds[j] == end) quads.Add(s_Walks[j]);
            }
        }

        /// <summary>Edge points first (in points order), then the part ends: line ends join their edge point, interior ends become crossings.</summary>
        /// <param name="lines">Only read when there are parts.</param>
        public static void BuildAnchors(DynamicBuffer<MarkingLine> lines, List<NodePoint> points, List<LinePart> parts, List<Anchor> anchors)
        {
            foreach (NodePoint point in points) MarkingAnchors.AddPoint(anchors, point.Point.Position);
            foreach (LinePart part in parts)
            {
                if (!part.Selectable || part.Crosswalk) continue;
                MarkingLine line = lines[part.Line];
                // Line ends join their road point by identity (a shifted end is not at the point); interior ends and crossings by position.
                if (part.Range.x == 0f) MarkingAnchors.AddHit(anchors[MarkingPoints.IndexOf(points, line.m_EdgeA, line.m_IndexA)], part.Line, 0f);
                else MarkingAnchors.Add(anchors, MathUtils.Position(part.Axis, part.Range.x), part.Line, part.Range.x);
                if (part.Range.y == 1f) MarkingAnchors.AddHit(anchors[MarkingPoints.IndexOf(points, line.m_EdgeB, line.m_IndexB)], part.Line, 1f);
                else MarkingAnchors.Add(anchors, MathUtils.Position(part.Axis, part.Range.y), part.Line, part.Range.y);
            }
        }

        /// <summary>Changes whenever a line, a filler or a point of the intersection changes.</summary>
        public static int GetHash(EntityManager em, Entity node, List<NodePoint> points)
        {
            unchecked
            {
                NativeArray<MarkingLine> lines = Read<MarkingLine>(em, node);
                uint hash = (uint)lines.Length;
                foreach (MarkingLine line in lines)
                {
                    hash = hash * 31 + (uint)line.m_EdgeA.Index;
                    hash = hash * 31 + (uint)line.m_EdgeB.Index;
                    hash = hash * 31 + (uint)(line.m_IndexA | (line.m_IndexB << 8));
                    hash = hash * 31 + GetHash(line.Look);
                    hash = hash * 31 + math.hash(line.Offsets);
                }
                foreach (MarkingSegment segment in Read<MarkingSegment>(em, node))
                {
                    hash = hash * 31 + (uint)segment.m_EdgeA.Index;
                    hash = hash * 31 + (uint)segment.m_EdgeB.Index;
                    hash = hash * 31 + (uint)(segment.m_IndexA | (segment.m_IndexB << 8));
                    hash = hash * 31 + GetHash(segment.Range.Look);
                    hash = hash * 31 + math.hash(new float2(segment.m_From, segment.m_To));
                }
                foreach (MarkingFiller filler in Read<MarkingFiller>(em, node))
                {
                    hash = hash * 31 + GetHash(filler.Look);
                    hash = hash * 31 + (uint)filler.m_VertexCount;
                    hash = hash * 31 + (uint)filler.m_BaseSide;
                }
                foreach (MarkingFillerVertex v in Read<MarkingFillerVertex>(em, node))
                {
                    hash = hash * 31 + math.hash(new int4(v.m_EdgeA.Index, v.m_EdgeB.Index, v.m_EdgeC.Index, v.m_EdgeD.Index));
                    hash = hash * 31 + (uint)(v.m_IndexA | (v.m_IndexB << 8) | (v.m_IndexC << 16) | (v.m_IndexD << 24));
                    hash = hash * 31 + math.asuint(v.m_T);
                }
                foreach (NodePoint point in points) hash = hash * 31 + math.hash(point.Point.Position);
                return (int)hash;
            }
        }

        /// <summary>Every field of a look.</summary>
        public static uint GetHash(LineLook look)
        {
            unchecked
            {
                uint hash = (uint)((int)look.Style | (look.Hidden ? 1 << 8 : 0) | (look.Invert ? 1 << 9 : 0));
                hash = hash * 31 + (uint)(look.Color.r | (look.Color.g << 8) | (look.Color.b << 16) | (look.Color.a << 24));
                hash = hash * 31 + math.hash(new float4(look.Width, look.Dash, look.Gap, look.Angle));
                hash = hash * 31 + math.hash(new float3(look.Offset, look.LineWidth, look.OffsetAfter));
                return hash * 31 + math.hash(new float2(look.CutA, look.CutB));
            }
        }

        /// <summary>A buffer of the node, empty when it has none.</summary>
        private static NativeArray<T> Read<T>(EntityManager em, Entity node) where T : unmanaged, IBufferElementData
        {
            return em.HasBuffer<T>(node) ? em.GetBuffer<T>(node, true).AsNativeArray() : default;
        }

        /// <summary>The whole curve of each line, by its index.</summary>
        public static void GetAxes(List<LinePart> parts, Dictionary<int, Bezier4x3> axes)
        {
            axes.Clear();
            foreach (LinePart part in parts)
            {
                if (!part.Crosswalk) axes[part.Line] = part.Axis;
            }
        }

        public static ContourVertex GetVertex(List<NodePoint> points, List<Anchor> anchors, int anchor)
        {
            if (anchor < points.Count) return new ContourVertex { Anchor = anchors[anchor], Road = points[anchor].EndId, Point = points[anchor].Point };
            return new ContourVertex { Anchor = anchors[anchor], Road = -1 };
        }

        /// <summary>The fillers as shapes; one with a corner or a side that does not exist any more is left out (and stays saved).</summary>
        /// <param name="lines">Only read when there are parts.</param>
        public static void BuildFillers(DynamicBuffer<MarkingFiller> fillers, DynamicBuffer<MarkingFillerVertex> vertices, DynamicBuffer<MarkingLine> lines,
            List<NodePoint> points, List<LinePart> parts, List<Anchor> anchors, List<FillerShape> shapes)
        {
            GetAxes(parts, s_FillerAxes);
            int end = 0;
            for (int i = 0; i < fillers.Length; i++)
            {
                int start = end;
                end += fillers[i].m_VertexCount;
                if (end > vertices.Length) return;
                s_Contour.Clear();
                for (int k = start; k < end; k++)
                {
                    int anchor = FindAnchor(vertices[k], lines, points, parts, anchors);
                    if (anchor < 0) break;
                    s_Contour.Add(GetVertex(points, anchors, anchor));
                }
                if (s_Contour.Count < 3 || s_Contour.Count < end - start) continue;
                var shape = new FillerShape { Index = i, Look = fillers[i].Look };
                if (!MarkingContour.TryGetCurves(s_Contour, s_FillerAxes, true, shape.Curves, out shape.BaseSide)) continue;
                int chosen = fillers[i].m_BaseSide;
                if (chosen > 0 && chosen <= shape.Curves.Count) shape.BaseSide = chosen - 1;
                MarkingContour.GetPolygon(shape.Curves, shape.Polygon);
                shapes.Add(shape);
            }
        }

        private static int FindAnchor(MarkingFillerVertex vertex, DynamicBuffer<MarkingLine> lines, List<NodePoint> points, List<LinePart> parts, List<Anchor> anchors)
        {
            if (!vertex.IsCrossing) return MarkingPoints.IndexOf(points, vertex.m_EdgeA, vertex.m_IndexA);
            int first = -1, second = -1;
            foreach (LinePart part in parts)
            {
                // A crosswalk may join the same two points as a stop line.
                if (part.Crosswalk) continue;
                if (vertex.IsFirst(lines[part.Line])) first = part.Line;
                if (vertex.IsSecond(lines[part.Line])) second = part.Line;
            }
            return first < 0 || second < 0 ? -1 : MarkingAnchors.FindCrossing(anchors, points.Count, first, second, vertex.m_T);
        }

        /// <summary>The saved corners of a closed contour (indices into anchors); false when one cannot be named.</summary>
        /// <param name="lines">Only read for crossings.</param>
        public static bool CreateVertices(DynamicBuffer<MarkingLine> lines, List<NodePoint> points, List<Anchor> anchors, List<int> contour, List<MarkingFillerVertex> vertices)
        {
            vertices.Clear();
            for (int i = 0; i < contour.Count; i++)
            {
                if (contour[i] < points.Count)
                {
                    NodePoint point = points[contour[i]];
                    vertices.Add(new MarkingFillerVertex { m_EdgeA = point.Edge, m_IndexA = (byte)point.Index, m_T = -1f });
                    continue;
                }
                Anchor previous = anchors[contour[(i + contour.Count - 1) % contour.Count]], next = anchors[contour[(i + 1) % contour.Count]];
                if (!MarkingAnchors.TryGetCrossing(previous, anchors[contour[i]], next, out int first, out int second, out float t)) return false;
                MarkingLine a = lines[first], b = lines[second];
                vertices.Add(new MarkingFillerVertex
                {
                    m_EdgeA = a.m_EdgeA, m_IndexA = a.m_IndexA, m_EdgeB = a.m_EdgeB, m_IndexB = a.m_IndexB,
                    m_EdgeC = b.m_EdgeA, m_IndexC = b.m_IndexA, m_EdgeD = b.m_EdgeB, m_IndexD = b.m_IndexB, m_T = t,
                });
            }
            return true;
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
