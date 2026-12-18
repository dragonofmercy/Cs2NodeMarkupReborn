using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    public enum LineStyle : byte
    {
        Solid,
        Dashed,
        // Double lines, up to SolidAndDashed: Width = each line, LineWidth = the space between them.
        DoubleSolid,
        DoubleDashed,
        SolidAndDashed,
        // Crosswalks, from Zebra to ChessBoard: only between two points of the same road end, Offset from the road end, Width = depth
        // (of each band for DoubleZebra). Dash/Gap = stripes, dashes or rungs, Dash = square side for ChessBoard;
        // LineWidth = the side lines (space between bands for DoubleZebra).
        Zebra,
        DoubleZebra,
        CrosswalkSolid,
        ParallelSolid,
        ParallelDashed,
        Ladder,
        ChessBoard,
        // A line style, after the crosswalks because the numbers are saved: Dash = tooth base, Width = tooth height.
        SharkTeeth,
        // Fillers, areas rather than lines, appended because the numbers are saved: Width = stripe, Gap = space, Angle, Offset = inset.
        FillerSolid,
        FillerStripe,
        FillerChevron,
        FillerGrid,
    }

    /// <summary>A marking point: a lane border where a road meets the intersection. Direction points into the intersection.</summary>
    public struct MarkingPoint
    {
        public float3 Position;
        public float3 Direction;
        /// <summary>On a roundabout's ring: Direction is the ring's tangent, either way round; a line leaves along it towards its other end.</summary>
        public bool Ring;
    }

    /// <summary>One drawable piece of a marking. Dash == 0 means solid.</summary>
    public struct Stroke
    {
        public Bezier4x3 Curve;
        public float Width;
        public float Dash;
        public float Gap;
        /// <summary>Each dash is a triangle: base on the left of the curve, point on its right.</summary>
        public bool Teeth;
    }

    /// <summary>Pure geometry (no game state): unit-checked by Tests/.</summary>
    public static class MarkingStrokes
    {
        /// <summary>Lane borders closer than this are one point (a shared line between two lanes).</summary>
        public const float kMergeDistance = 0.4f;
        /// <summary>Gap between the road end and a crosswalk.</summary>
        public const float kCrosswalkOffset = 0.3f;
        /// <summary>Space between the two lines of a double line, edge to edge.</summary>
        public const float kDoubleSpacing = 0.16f;

        /// <summary>Sorts lane border offsets and merges the ones that coincide.</summary>
        public static void MergeBorders(List<float> borders)
        {
            borders.Sort();
            for (int i = borders.Count - 1; i > 0; i--)
            {
                if (borders[i] - borders[i - 1] < kMergeDistance)
                {
                    borders[i - 1] = (borders[i] + borders[i - 1]) * 0.5f;
                    borders.RemoveAt(i);
                }
            }
        }

        public static Bezier4x3 Straight(float3 a, float3 b)
        {
            return new Bezier4x3(a, math.lerp(a, b, 1f / 3f), math.lerp(a, b, 2f / 3f), b);
        }

        /// <summary>Line between two points: straight on the same road end, otherwise leaving each road along its direction.</summary>
        public static Bezier4x3 GetCurve(MarkingPoint a, MarkingPoint b, bool sameEdge)
        {
            if (sameEdge) return Straight(a.Position, b.Position);
            float reach = math.distance(a.Position, b.Position) * 0.35f;
            // Tangents towards each other: between two points at the same distance from the centre, close to the ring's arc (0.35 x chord
            // against 4/3 tan(angle / 4) x radius: 1 % off at 45 degrees, 10 % short at 90).
            if (a.Ring && math.dot(b.Position - a.Position, a.Direction) < 0f) a.Direction = -a.Direction;
            if (b.Ring && math.dot(a.Position - b.Position, b.Direction) < 0f) b.Direction = -b.Direction;
            return new Bezier4x3(a.Position, a.Position + a.Direction * reach, b.Position + b.Direction * reach, b.Position);
        }

        // ponytail: shifts the control points along the end normals, exact for straight lines and close enough for the gentle curves
        // of an intersection; subdivide the curve first if tight double lines ever look uneven.
        public static Bezier4x3 Offset(Bezier4x3 curve, float distance)
        {
            float3 start = Normal(MathUtils.StartTangent(curve)) * distance;
            float3 end = Normal(MathUtils.EndTangent(curve)) * distance;
            return new Bezier4x3(curve.a + start, curve.b + start, curve.c + end, curve.d + end);
        }

        /// <summary>The point moved sideways by distance, to the right when looking at the intersection from the road.</summary>
        public static MarkingPoint Shift(MarkingPoint point, float distance)
        {
            point.Position += Normal(point.Direction) * distance;
            return point;
        }

        /// <summary>a is on the left of b when looking at the intersection from a's road.</summary>
        public static bool IsLeftOf(MarkingPoint a, MarkingPoint b) => math.dot(b.Position - a.Position, Normal(a.Direction)) > 0f;

        /// <summary>A line's offsets from its A/B ends to the panel's start/end: swapped when the start is B, then signed (start x, end y).</summary>
        public static float4 ToEndView(float4 offsets, bool startIsB, float2 sign)
        {
            if (startIsB) offsets = offsets.yxwz;
            offsets.xy *= sign;
            return offsets;
        }

        /// <summary>The inverse of <see cref="ToEndView"/>: signed first, then swapped back.</summary>
        public static float4 FromEndView(float4 view, bool startIsB, float2 sign)
        {
            view.xy *= sign;
            return startIsB ? view.yxwz : view;
        }

        /// <summary>
        /// A stop line starts at b: the end nearest to a side of the road (sideA, sideB: their distances to it), the left one when
        /// the line runs from side to side.
        /// </summary>
        public static bool StopLineStartsAtB(MarkingPoint a, MarkingPoint b, float sideA, float sideB)
        {
            return math.abs(sideA - sideB) > 0.1f ? sideB < sideA : IsLeftOf(b, a);
        }

        /// <summary>
        /// The Invert to draw the shark teeth of a stop line with: the points face the arriving cars whichever end was picked first,
        /// the saved Invert flips them.
        /// </summary>
        public static bool TeethInvert(bool invert, MarkingPoint a, MarkingPoint b) => IsLeftOf(a, b) ? invert : !invert;

        private static float3 Normal(float3 tangent)
        {
            float2 n = math.normalizesafe(tangent.xz);
            return new float3(n.y, 0f, -n.x);
        }

        public static bool IsCrosswalk(LineStyle style) => style >= LineStyle.Zebra && style <= LineStyle.ChessBoard;

        public static bool IsFiller(LineStyle style) => style >= LineStyle.FillerSolid;

        /// <summary>Two lines side by side, LineWidth apart.</summary>
        public static bool IsDouble(LineStyle style) => style >= LineStyle.DoubleSolid && style <= LineStyle.SolidAndDashed;

        /// <summary>The look in another style: shark teeth have their own sizes, and leaving them brings back the usual ones; each filler has its own too.</summary>
        public static LineLook WithStyle(LineLook look, LineStyle style, bool stopLine)
        {
            if (IsFiller(style) && style != look.Style)
            {
                LineLook filler = DefaultFiller(style);
                look.Style = style;
                look.Width = filler.Width;
                look.Gap = filler.Gap;
                look.Angle = filler.Angle;
                return look;
            }
            // A crosswalk's side lines are no spacing for a double line.
            if (IsDouble(style) && !IsDouble(look.Style)) look.LineWidth = kDoubleSpacing;
            bool from = look.Style == LineStyle.SharkTeeth, to = style == LineStyle.SharkTeeth;
            look.Style = style;
            if (from == to) return look;
            LineLook usual = DefaultLine(stopLine);
            look.Width = to ? 0.5f : usual.Width;
            look.Dash = to ? 0.5f : usual.Dash;
            look.Gap = to ? 0.3f : usual.Gap;
            return look;
        }

        /// <summary>The look of a new line when no default template says otherwise.</summary>
        public static LineLook DefaultLine(bool stopLine) => new LineLook
        {
            Style = LineStyle.Solid, Color = new UnityEngine.Color32(167, 165, 163, 255), Width = stopLine ? 0.4f : 0.2f, Dash = 1.5f, Gap = 1.5f, LineWidth = kDoubleSpacing,
        };

        /// <summary>The look of a new crosswalk when no default template says otherwise, as in the original.</summary>
        public static LineLook DefaultCrosswalk => new LineLook
        {
            Style = LineStyle.Zebra, Color = new UnityEngine.Color32(167, 165, 163, 255), Width = 2f, Dash = 0.4f, Gap = 0.6f, Offset = kCrosswalkOffset, LineWidth = 0.15f, OffsetAfter = kCrosswalkOffset,
        };

        /// <summary>The look of a new filler when no default template says otherwise.</summary>
        public static LineLook DefaultFiller(LineStyle style)
        {
            var look = new LineLook { Style = style, Color = new UnityEngine.Color32(167, 165, 163, 255), Width = 0.5f, Gap = 1f, Angle = 45f };
            if (style == LineStyle.FillerChevron) look.Angle = 90f;
            if (style == LineStyle.FillerGrid) { look.Width = 0.15f; look.Gap = 0.75f; }
            return look;
        }

        /// <summary>Rows of a ChessBoard crosswalk: its depth in whole squares.</summary>
        private static int ChessRows(LineLook look) => math.max(1, (int)math.round(look.Width / math.max(look.Dash, 0.1f)));

        /// <summary>How deep a crosswalk reaches into the intersection, from its offset.</summary>
        public static float CrosswalkDepth(LineLook look)
        {
            switch (look.Style)
            {
                case LineStyle.DoubleZebra: return look.Width * 2f + look.LineWidth;
                case LineStyle.ChessBoard: return ChessRows(look) * math.max(look.Dash, 0.1f);
                default: return look.Width;
            }
        }

        /// <summary>
        /// The ground a crosswalk keeps free of lines: across the road end from a to b, from Offset to Offset + depth + OffsetAfter
        /// along the road.
        /// </summary>
        public static Quad CrosswalkQuad(LineLook look, MarkingPoint a, MarkingPoint b)
        {
            float3 direction = math.normalizesafe(a.Direction + b.Direction);
            float3 near = direction * look.Offset, far = direction * (look.Offset + CrosswalkDepth(look) + look.OffsetAfter);
            return new Quad { A = (a.Position + near).xz, B = (b.Position + near).xz, C = (b.Position + far).xz, D = (a.Position + far).xz };
        }

        /// <summary>The middle line of a crosswalk, across the road end: what selects it and draws its selection.</summary>
        public static Bezier4x3 CrosswalkAxis(LineLook look, MarkingPoint a, MarkingPoint b)
        {
            float3 step = math.normalizesafe(a.Direction + b.Direction) * (look.Offset + CrosswalkDepth(look) * 0.5f);
            return Straight(a.Position + step, b.Position + step);
        }

        public static void GetStrokes(LineLook look, MarkingPoint a, MarkingPoint b, bool sameEdge, List<Stroke> strokes)
        {
            if (IsCrosswalk(look.Style))
            {
                if (sameEdge) { AddCrosswalk(look, a, b, strokes); return; }
                look.Style = LineStyle.Solid;
            }
            AddStyled(look.Style, look.Width, look.Dash, look.Gap, look.LineWidth, look.Invert, GetCurve(a, b, sameEdge), strokes);
        }

        /// <summary>Strokes of the part of a line between two curve parameters; a crosswalk style is drawn as Solid.</summary>
        public static void GetPartStrokes(LineLook look, Bezier4x3 axis, float2 range, List<Stroke> strokes)
        {
            if (look.Hidden) return;
            AddStyled(look.Style, look.Width, look.Dash, look.Gap, look.LineWidth, look.Invert, MathUtils.Cut(axis, range), strokes);
        }

        private static void AddStyled(LineStyle style, float width, float dash, float gap, float spacing, bool invert, Bezier4x3 curve, List<Stroke> strokes)
        {
            // Double lines: each centre half a line and half the spacing off the axis.
            float apart = (width + spacing) * 0.5f;
            switch (style)
            {
                case LineStyle.Dashed:
                    strokes.Add(new Stroke { Curve = curve, Width = width, Dash = dash, Gap = gap });
                    break;
                case LineStyle.DoubleSolid:
                    strokes.Add(new Stroke { Curve = Offset(curve, apart), Width = width });
                    strokes.Add(new Stroke { Curve = Offset(curve, -apart), Width = width });
                    break;
                case LineStyle.DoubleDashed:
                    strokes.Add(new Stroke { Curve = Offset(curve, apart), Width = width, Dash = dash, Gap = gap });
                    strokes.Add(new Stroke { Curve = Offset(curve, -apart), Width = width, Dash = dash, Gap = gap });
                    break;
                case LineStyle.SolidAndDashed:
                    float side = invert ? -apart : apart;
                    strokes.Add(new Stroke { Curve = Offset(curve, side), Width = width });
                    strokes.Add(new Stroke { Curve = Offset(curve, -side), Width = width, Dash = dash, Gap = gap });
                    break;
                case LineStyle.SharkTeeth:
                    // Run backwards when inverted: the points are always on the right of the stroke.
                    strokes.Add(new Stroke { Curve = Offset(invert ? MathUtils.Invert(curve) : curve, width * 0.5f), Width = width, Dash = dash, Gap = gap, Teeth = true });
                    break;
                default:
                    strokes.Add(new Stroke { Curve = curve, Width = width });
                    break;
            }
        }

        /// <summary>
        /// A crosswalk across the road end from a to b: its pieces lie between Offset and Offset + depth from the road end, along
        /// the road direction (the mean of the two point directions).
        /// </summary>
        private static void AddCrosswalk(LineLook look, MarkingPoint a, MarkingPoint b, List<Stroke> strokes)
        {
            float length = math.distance(a.Position, b.Position);
            if (length < 0.1f) return;
            var frame = new Frame { A = a.Position, Along = (b.Position - a.Position) / length, Length = length, Direction = math.normalizesafe(a.Direction + b.Direction) };
            // A band's width is measured square to it: shrink it so the band reaches its depth along a slanted road.
            frame.Sin = math.max(0.2f, math.abs(frame.Along.x * frame.Direction.z - frame.Along.z * frame.Direction.x));
            float from = look.Offset, depth = look.Width, line = math.min(look.LineWidth, depth * 0.5f);
            switch (look.Style)
            {
                case LineStyle.Zebra:
                    AddStripes(frame, from, depth, look.Dash, look.Gap, strokes);
                    break;
                case LineStyle.DoubleZebra:
                    AddStripes(frame, from, depth, look.Dash, look.Gap, strokes);
                    AddStripes(frame, from + depth + look.LineWidth, depth, look.Dash, look.Gap, strokes);
                    break;
                case LineStyle.CrosswalkSolid:
                    AddBand(frame, from, depth, 0f, 0f, strokes);
                    break;
                case LineStyle.ParallelSolid:
                    AddBand(frame, from, line, 0f, 0f, strokes);
                    AddBand(frame, from + depth - line, line, 0f, 0f, strokes);
                    break;
                case LineStyle.ParallelDashed:
                    AddBand(frame, from, line, look.Dash, look.Gap, strokes);
                    AddBand(frame, from + depth - line, line, look.Dash, look.Gap, strokes);
                    break;
                case LineStyle.Ladder:
                    AddBand(frame, from, line, 0f, 0f, strokes);
                    AddBand(frame, from + depth - line, line, 0f, 0f, strokes);
                    AddStripes(frame, from + line, depth - 2f * line, look.Dash, look.Gap, strokes);
                    break;
                case LineStyle.ChessBoard:
                    float side = math.max(look.Dash, 0.1f);
                    for (int row = 0; row < ChessRows(look); row++) AddSquares(frame, from + row * side, side, row, strokes);
                    break;
            }
        }

        private struct Frame
        {
            public float3 A, Along, Direction;
            public float Length, Sin;
        }

        /// <summary>A band across the whole road end, between from and from + depth along the road (dashed when dash > 0).</summary>
        private static void AddBand(Frame f, float from, float depth, float dash, float gap, List<Stroke> strokes)
        {
            if (depth < 0.01f) return;
            float3 step = f.Direction * (from + depth * 0.5f);
            strokes.Add(new Stroke { Curve = Straight(f.A + step, f.A + f.Along * f.Length + step), Width = depth * f.Sin, Dash = dash, Gap = gap });
        }

        /// <summary>Stripes along the road direction from `from` to `from + depth`, centred between the two points (whole stripes only).</summary>
        private static void AddStripes(Frame f, float from, float depth, float stripe, float space, List<Stroke> strokes)
        {
            float period = stripe + space;
            if (depth < 0.01f || stripe < 0.05f || period < 0.1f || f.Length < stripe) return;
            int count = (int)((f.Length + space) / period);
            float start = (f.Length - (count * period - space)) * 0.5f + stripe * 0.5f;
            for (int i = 0; i < count; i++) AddStripe(f, start + i * period, from, depth, stripe, strokes);
        }

        /// <summary>One ChessBoard row: whole squares centred between the two points, every other one painted, odd rows shifted by one.</summary>
        private static void AddSquares(Frame f, float from, float side, int row, List<Stroke> strokes)
        {
            int count = (int)(f.Length / side);
            float start = (f.Length - count * side) * 0.5f + side * 0.5f;
            for (int i = row & 1; i < count; i += 2) AddStripe(f, start + i * side, from, side, side, strokes);
        }

        private static void AddStripe(Frame f, float at, float from, float depth, float width, List<Stroke> strokes)
        {
            float3 foot = f.A + f.Along * at + f.Direction * from;
            strokes.Add(new Stroke { Curve = Straight(foot, foot + f.Direction * depth), Width = width });
        }
    }
}
