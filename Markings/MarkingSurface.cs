using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    /// <summary>
    /// The road surface of an intersection as triangles (pure geometry, unit-checked by Tests/). An intersection is not flat:
    /// a line drawn straight between its two end points would dip under the asphalt, so its samples are lifted onto this surface.
    /// </summary>
    public sealed class MarkingSurface
    {
        private const int kSteps = 8;
        private const int kStripCorners = kSteps * 6;
        private readonly List<float3> m_Corners = new List<float3>();

        /// <summary>The ground each strip covers (x, z: min, then max): most positions are on few of them.</summary>
        private readonly List<float4> m_Bounds = new List<float4>();

        public void Clear()
        {
            m_Corners.Clear();
            m_Bounds.Clear();
        }

        /// <summary>
        /// Adds the strip between two curves running side by side (the game's node geometry is made of such strips), moved up by
        /// <paramref name="height"/>.
        /// </summary>
        public void AddStrip(Bezier4x3 left, Bezier4x3 right, float height = 0f)
        {
            var up = new float3(0f, height, 0f);
            left += up;
            right += up;
            float3 l0 = left.a, r0 = right.a;
            float2 min = math.min(l0.xz, r0.xz), max = math.max(l0.xz, r0.xz);
            for (int i = 1; i <= kSteps; i++)
            {
                float t = i / (float)kSteps;
                float3 l1 = MathUtils.Position(left, t), r1 = MathUtils.Position(right, t);
                m_Corners.Add(l0); m_Corners.Add(r0); m_Corners.Add(l1);
                m_Corners.Add(r0); m_Corners.Add(r1); m_Corners.Add(l1);
                min = math.min(min, math.min(l1.xz, r1.xz));
                max = math.max(max, math.max(l1.xz, r1.xz));
                l0 = l1;
                r0 = r1;
            }
            // Wider than the tolerance of TryHeight.
            m_Bounds.Add(new float4(min - 0.1f, max + 0.1f));
        }

        /// <summary>The position moved to the surface height (the highest where strips overlap); unchanged outside the surface.</summary>
        public float3 Snap(float3 position)
        {
            bool found = false;
            float best = 0f;
            for (int strip = 0; strip < m_Bounds.Count; strip++)
            {
                if (math.any(position.xz < m_Bounds[strip].xy) || math.any(position.xz > m_Bounds[strip].zw)) continue;
                for (int i = strip * kStripCorners; i < (strip + 1) * kStripCorners; i += 3)
                {
                    if (TryHeight(m_Corners[i], m_Corners[i + 1], m_Corners[i + 2], position.xz, out float height) && (!found || height > best))
                    {
                        best = height;
                        found = true;
                    }
                }
            }
            if (found) position.y = best;
            return position;
        }

        /// <summary>
        /// The plane closest to the surface over a square tile, raised to touch its highest bump: the height at the middle of the tile
        /// and the slope along x and z. False when the tile is off the surface.
        /// </summary>
        public bool TryFit(float2 min, float size, out float height, out float2 slope)
        {
            height = 0f;
            slope = default;
            s_Fit.Clear();
            float3 mean = default;
            for (int i = 0; i < 25; i++)
            {
                // Snap leaves the height of a position off the surface as it is.
                float3 sample = Snap(new float3(min.x + i % 5 * size * 0.25f, float.NaN, min.y + i / 5 * size * 0.25f));
                if (math.isnan(sample.y)) continue;
                s_Fit.Add(sample);
                mean += sample;
            }
            if (s_Fit.Count == 0) return false;
            mean /= s_Fit.Count;

            // Least squares; the small start value keeps the slope at 0 in a direction the samples do not cover.
            float xx = 0.01f, zz = 0.01f, xz = 0f, xy = 0f, zy = 0f;
            foreach (float3 sample in s_Fit)
            {
                float3 d = sample - mean;
                xx += d.x * d.x;
                zz += d.z * d.z;
                xz += d.x * d.z;
                xy += d.x * d.y;
                zy += d.z * d.y;
            }
            slope = new float2(xy * zz - zy * xz, zy * xx - xy * xz) / (xx * zz - xz * xz);
            float bump = 0f;
            foreach (float3 sample in s_Fit) bump = math.max(bump, sample.y - mean.y - math.dot(sample.xz - mean.xz, slope));
            height = mean.y + bump + math.dot(min + size * 0.5f - mean.xz, slope);
            return true;
        }

        private static readonly List<float3> s_Fit = new List<float3>(); // main thread only

        /// <summary>
        /// The curve with its heights refitted so it meets the surface at its ends and at a third and two thirds of the way
        /// (xz unchanged): close enough for overlays drawn at their own height.
        /// </summary>
        public Bezier4x3 Lift(Bezier4x3 curve)
        {
            float h0 = Snap(curve.a).y, h3 = Snap(curve.d).y;
            float h1 = Snap(MathUtils.Position(curve, 1f / 3f)).y, h2 = Snap(MathUtils.Position(curve, 2f / 3f)).y;
            // Bernstein weights at 1/3 and 2/3, times 27: (8, 12, 6, 1) and (1, 6, 12, 8).
            float r1 = 27f * h1 - 8f * h0 - h3, r2 = 27f * h2 - h0 - 8f * h3;
            curve.a.y = h0;
            curve.b.y = (2f * r1 - r2) / 18f;
            curve.c.y = (2f * r2 - r1) / 18f;
            curve.d.y = h3;
            return curve;
        }

        private static bool TryHeight(float3 a, float3 b, float3 c, float2 p, out float height)
        {
            height = 0f;
            float2 ab = b.xz - a.xz, ac = c.xz - a.xz, ap = p - a.xz;
            float det = ab.x * ac.y - ac.x * ab.y;
            if (math.abs(det) < 1e-6f) return false;
            float u = (ap.x * ac.y - ac.x * ap.y) / det;
            float v = (ab.x * ap.y - ap.x * ab.y) / det;
            if (u < -0.001f || v < -0.001f || u + v > 1.001f) return false;
            height = a.y + u * (b.y - a.y) + v * (c.y - a.y);
            return true;
        }
    }
}
