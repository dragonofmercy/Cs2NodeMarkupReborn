using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    public enum LineStyle : byte
    {
        Solid,
        Dashed,
        DoubleSolid,
        DoubleDashed,
        SolidAndDashed,
        // Crosswalk: only between two points of the same road end. m_Width = depth, m_Dash = stripe, m_Gap = space.
        Zebra,
    }

    /// <summary>A marking point: a lane border where a road meets the intersection. Direction points into the intersection.</summary>
    public struct MarkingPoint
    {
        public float3 Position;
        public float3 Direction;
    }

    /// <summary>One drawable piece of a marking. Dash == 0 means solid.</summary>
    public struct Stroke
    {
        public Bezier4x3 Curve;
        public float Width;
        public float Dash;
        public float Gap;
    }

    /// <summary>Pure geometry (no game state): unit-checked by Tests/.</summary>
    public static class MarkingStrokes
    {
        /// <summary>Lane borders closer than this are one point (a shared line between two lanes).</summary>
        public const float kMergeDistance = 0.4f;
        /// <summary>Gap between the road end and a crosswalk.</summary>
        public const float kCrosswalkOffset = 0.3f;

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

        private static float3 Normal(float3 tangent)
        {
            float2 n = math.normalizesafe(tangent.xz);
            return new float3(n.y, 0f, -n.x);
        }

        public static void GetStrokes(LineStyle style, float width, float dash, float gap, MarkingPoint a, MarkingPoint b, bool sameEdge, List<Stroke> strokes)
        {
            if (style == LineStyle.Zebra)
            {
                if (sameEdge) { AddZebra(width, dash, gap, a, b, strokes); return; }
                style = LineStyle.Solid;
            }
            AddStyled(style, width, dash, gap, GetCurve(a, b, sameEdge), strokes);
        }

        /// <summary>Strokes of the part of a line between two curve parameters; Zebra is drawn as Solid.</summary>
        public static void GetPartStrokes(LineLook look, Bezier4x3 axis, float2 range, List<Stroke> strokes)
        {
            if (look.Hidden) return;
            AddStyled(look.Style, look.Width, look.Dash, look.Gap, MathUtils.Cut(axis, range), strokes);
        }

        private static void AddStyled(LineStyle style, float width, float dash, float gap, Bezier4x3 curve, List<Stroke> strokes)
        {
            switch (style)
            {
                case LineStyle.Dashed:
                    strokes.Add(new Stroke { Curve = curve, Width = width, Dash = dash, Gap = gap });
                    break;
                case LineStyle.DoubleSolid:
                    strokes.Add(new Stroke { Curve = Offset(curve, width), Width = width });
                    strokes.Add(new Stroke { Curve = Offset(curve, -width), Width = width });
                    break;
                case LineStyle.DoubleDashed:
                    strokes.Add(new Stroke { Curve = Offset(curve, width), Width = width, Dash = dash, Gap = gap });
                    strokes.Add(new Stroke { Curve = Offset(curve, -width), Width = width, Dash = dash, Gap = gap });
                    break;
                case LineStyle.SolidAndDashed:
                    strokes.Add(new Stroke { Curve = Offset(curve, width), Width = width });
                    strokes.Add(new Stroke { Curve = Offset(curve, -width), Width = width, Dash = dash, Gap = gap });
                    break;
                default:
                    strokes.Add(new Stroke { Curve = curve, Width = width });
                    break;
            }
        }

        /// <summary>Stripes along the road direction, centred between the two points (whole stripes only).</summary>
        private static void AddZebra(float depth, float stripe, float space, MarkingPoint a, MarkingPoint b, List<Stroke> strokes)
        {
            float length = math.distance(a.Position, b.Position);
            float period = stripe + space;
            if (stripe < 0.05f || period < 0.1f || length < stripe) return;
            int count = (int)((length + space) / period);
            float3 along = (b.Position - a.Position) / length;
            float3 direction = math.normalizesafe(a.Direction + b.Direction);
            float start = (length - (count * period - space)) * 0.5f + stripe * 0.5f;
            for (int i = 0; i < count; i++)
            {
                float3 foot = a.Position + along * (start + i * period) + direction * kCrosswalkOffset;
                strokes.Add(new Stroke { Curve = Straight(foot, foot + direction * depth), Width = stripe });
            }
        }
    }
}
