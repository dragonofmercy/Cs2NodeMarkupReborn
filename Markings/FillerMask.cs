using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    /// <summary>
    /// The paint of a filler as one signed distance (outline, inset, crosswalks, pattern), rasterized tile by tile (pure geometry,
    /// unit-checked by Tests/). Everything is kept relative to the middle of the base side: world positions are too large for floats.
    /// </summary>
    public sealed class FillerMask
    {
        private const float kHalfDiagonal = 0.70711f;

        private struct Edge
        {
            public float2 Start, Along;
            public float EndY, InverseLengthSquared, Slope;
        }

        /// <summary>The line along one side of a crosswalk: dot(p, Normal) - Distance is positive outside.</summary>
        private struct Side
        {
            public float2 Normal;
            public float Distance;
        }

        private readonly LineStyle m_Style;
        private readonly float m_Inset, m_HalfWidth, m_Period;
        private readonly float2 m_Origin;
        // What the bands are measured along: the two normals of the stripes, or for chevrons the axis and across it.
        private readonly float2 m_First, m_Second;
        private readonly Edge[] m_Edges;
        private readonly Side[] m_HoleSides; // four per crosswalk
        // Chevrons along curved rails: the arc between them, around m_Centre, starting at angle m_Start from m_Middle (0 when straight).
        private readonly float2 m_Centre, m_Middle;
        private readonly float m_Radius, m_Start, m_Along, m_Across, m_Flatten;

        /// <summary>railBefore ends where the base side starts and railAfter starts where it ends: the sides chevrons run between.</summary>
        public FillerMask(LineLook look, List<float2> polygon, Bezier4x3 baseSide, List<Quad> holes, Bezier4x3? railBefore = null, Bezier4x3? railAfter = null)
        {
            m_Style = look.Style;
            m_Inset = look.Offset;
            m_HalfWidth = look.Width * 0.5f;
            m_Period = look.Width + math.max(look.Gap, 0.1f);
            m_Origin = baseSide.a.xz + (baseSide.d.xz - baseSide.a.xz) * 0.5f;

            m_Edges = new Edge[polygon.Count];
            for (int i = 0; i < m_Edges.Length; i++)
            {
                float2 start = polygon[i] - m_Origin, end = polygon[(i + 1) % polygon.Count] - m_Origin, along = end - start;
                float lengthSquared = math.lengthsq(along);
                m_Edges[i] = new Edge
                {
                    Start = start, Along = along, EndY = end.y,
                    InverseLengthSquared = lengthSquared > 0f ? 1f / lengthSquared : 0f,
                    Slope = along.y != 0f ? along.x / along.y : 0f,
                };
            }

            var sides = new List<Side>(holes.Count * 4);
            foreach (Quad hole in holes) AddHole(hole, sides);
            m_HoleSides = sides.ToArray();

            // Bands are the same on both sides of the origin, so the way the base side runs does not matter.
            float2 side = math.normalizesafe(baseSide.d.xz - baseSide.a.xz, new float2(1f, 0f));
            if (m_Style == LineStyle.FillerChevron)
            {
                float2 axis = math.normalizesafe(Centroid(), MathUtils.Left(side));
                math.sincos(math.radians(math.clamp(look.Angle, 30f, 150f) * 0.5f), out float sin, out float cos);
                m_First = axis * (look.Invert ? -sin : sin);
                m_Second = MathUtils.Left(axis) * cos;
                if (railBefore is Bezier4x3 before && railAfter is Bezier4x3 after)
                {
                    // shortcut: one circle through the middles of the base, of the rails and of their far ends; S-shaped rails get a straight or single arc.
                    float2 middle = (MathUtils.Position(before, 0.5f).xz + MathUtils.Position(after, 0.5f).xz) * 0.5f - m_Origin;
                    float2 end = (before.a.xz + after.d.xz) * 0.5f - m_Origin;
                    float twice = 2f * (middle.x * end.y - middle.y * end.x);
                    float2 centre = new float2(end.y * math.lengthsq(middle) - middle.y * math.lengthsq(end), middle.x * math.lengthsq(end) - end.x * math.lengthsq(middle)) / twice;
                    float radius = math.length(centre), nearest = float.MaxValue;
                    foreach (Edge edge in m_Edges) nearest = math.min(nearest, math.distancesq(edge.Start, centre));
                    nearest = math.sqrt(nearest);
                    // Nearly straight rails keep the straight axis; so does an area reaching close to the centre, where the angle turns too fast.
                    if (math.abs(twice) > 1e-4f && radius < 10f * math.length(end) && nearest > 0.25f * radius)
                    {
                        m_Centre = centre;
                        m_Radius = radius;
                        m_Middle = math.normalize(middle - centre);
                        m_Start = Angle(-centre);
                        float turn = Angle(end - centre) > m_Start ? radius : -radius;
                        m_Along = (look.Invert ? -sin : sin) * turn;
                        m_Across = cos;
                        // The angle changes radius / distance times as fast as the position on the arc; polygon sides cut a little inside it.
                        m_Flatten = math.min(0.95f * nearest / radius, 1f);
                    }
                }
            }
            else
            {
                // Inverted stripes lean the other way.
                math.sincos(math.radians(m_Style == LineStyle.FillerStripe && look.Invert ? -look.Angle : look.Angle), out float sin, out float cos);
                m_Second = side * cos + MathUtils.Left(side) * sin;
                m_First = MathUtils.Left(m_Second);
            }
        }

        private void AddHole(Quad hole, List<Side> sides)
        {
            float2 a = hole.A - m_Origin, b = hole.B - m_Origin, c = hole.C - m_Origin, d = hole.D - m_Origin;
            float area = math.dot(c - a, -MathUtils.Left(d - b)) * 0.5f;
            if (math.abs(area) < 1e-3f) return;
            float outwards = area > 0f ? -1f : 1f;
            AddSide(a, b, outwards, sides);
            AddSide(b, c, outwards, sides);
            AddSide(c, d, outwards, sides);
            AddSide(d, a, outwards, sides);
        }

        private static void AddSide(float2 a, float2 b, float outwards, List<Side> sides)
        {
            float2 normal = math.normalizesafe(MathUtils.Left(b - a)) * outwards;
            sides.Add(new Side { Normal = normal, Distance = math.dot(a, normal) });
        }

        /// <summary>The centre of the area, or of the corners when the outline crosses itself so that its halves cancel out.</summary>
        private float2 Centroid()
        {
            float twice = 0f;
            float2 moment = float2.zero, sum = float2.zero, low = float.MaxValue, high = float.MinValue;
            foreach (Edge edge in m_Edges)
            {
                float2 a = edge.Start, b = a + edge.Along;
                float cross = a.x * b.y - a.y * b.x;
                twice += cross;
                moment += (a + b) * cross;
                sum += a;
                low = math.min(low, a);
                high = math.max(high, a);
            }
            if (math.abs(twice) > 1e-3f)
            {
                // Halves that nearly cancel out throw the centre far away from the outline.
                float2 centre = moment / (3f * twice);
                if (math.all(centre >= low & centre <= high)) return centre;
            }
            return sum / math.max(m_Edges.Length, 1);
        }

        /// <summary>How far p is inside the paint, in metres; negative outside.</summary>
        public float Distance(float2 p)
        {
            p -= m_Origin;
            return math.min(Pattern(p), Ground(p));
        }

        /// <summary>The pattern alone, as if the area had no end.</summary>
        private float Pattern(float2 p)
        {
            switch (m_Style)
            {
                case LineStyle.FillerStripe: return Band(math.dot(p, m_First));
                case LineStyle.FillerGrid: return math.max(Band(math.dot(p, m_First)), Band(math.dot(p, m_Second)));
                case LineStyle.FillerChevron:
                    if (m_Radius > 0f)
                    {
                        float2 v = p - m_Centre;
                        return Band((Angle(v) - m_Start) * m_Along + math.abs(math.length(v) - m_Radius) * m_Across) * m_Flatten;
                    }
                    return Band(math.dot(p, m_First) + math.abs(math.dot(p, m_Second)));
                default: return float.PositiveInfinity;
            }
        }

        /// <summary>The angle of v from the middle of the arc: it jumps only on the far side of the centre, away from the area.</summary>
        private float Angle(float2 v) => math.atan2(m_Middle.x * v.y - m_Middle.y * v.x, math.dot(m_Middle, v));

        private float Band(float at) => m_HalfWidth - math.abs(at - m_Period * math.round(at / m_Period));

        /// <summary>The ground to paint: inside the outline and its inset, outside the crosswalks.</summary>
        private float Ground(float2 p)
        {
            float nearest = float.PositiveInfinity;
            bool inside = false;
            for (int i = 0; i < m_Edges.Length; i++)
            {
                Edge edge = m_Edges[i];
                float x = p.x - edge.Start.x, y = p.y - edge.Start.y;
                // Even-odd, as MarkingContour.Contains. Against the corners themselves, not y and Along.y: rounded differences can
                // let a point slip between two sides.
                if (p.y < edge.Start.y != p.y < edge.EndY && x < y * edge.Slope) inside = !inside;
                float t = math.saturate((x * edge.Along.x + y * edge.Along.y) * edge.InverseLengthSquared);
                x -= edge.Along.x * t;
                y -= edge.Along.y * t;
                nearest = math.min(nearest, x * x + y * y);
            }
            float distance = math.sqrt(nearest);
            distance = (inside ? distance : -distance) - m_Inset;
            for (int i = 0; i < m_HoleSides.Length; i += 4)
            {
                float outside = float.NegativeInfinity;
                for (int j = i; j < i + 4; j++) outside = math.max(outside, math.dot(p, m_HoleSides[j].Normal) - m_HoleSides[j].Distance);
                distance = math.min(distance, outside);
            }
            return distance;
        }

        /// <summary>
        /// Fills alpha (row by row, x then z) with the paint of the square tile from min to min + size; false when it has none.
        /// pixels is a power of two.
        /// </summary>
        public bool Rasterize(float2 min, float size, int pixels, byte[] alpha)
        {
            float2 corner = min - m_Origin;
            float texel = size / pixels;
            bool painted = false;
            Fill(0, 0, pixels, false);
            return painted;

            // A distance changes at most as fast as the position: a square further than its reach from any border is uniform, and one
            // that far inside the ground has only its pattern left to look at (covered).
            void Fill(int x, int z, int count, bool covered)
            {
                float2 centre = corner + (new float2(x, z) + count * 0.5f) * texel;
                float reach = (count * kHalfDiagonal + 0.5f) * texel, distance = Pattern(centre);
                if (!covered && distance >= -reach)
                {
                    float ground = Ground(centre);
                    covered = ground > reach;
                    distance = math.min(distance, ground);
                }
                if (count > 1 && math.abs(distance) <= reach)
                {
                    int half = count / 2;
                    Fill(x, z, half, covered);
                    Fill(x + half, z, half, covered);
                    Fill(x, z + half, half, covered);
                    Fill(x + half, z + half, half, covered);
                    return;
                }
                byte value = (byte)(math.saturate(distance / texel + 0.5f) * 255f + 0.5f);
                painted |= value > 0;
                for (int row = z; row < z + count; row++)
                {
                    for (int i = row * pixels + x, end = i + count; i < end; i++) alpha[i] = value;
                }
            }
        }
    }
}
