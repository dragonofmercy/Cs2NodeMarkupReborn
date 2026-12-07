using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    /// <summary>
    /// The road surface of an intersection, known from points of the game's lanes crossing it (pure geometry, unit-checked by Tests/).
    /// An intersection is not flat: a line drawn straight between its two end points would dip under the asphalt, so its samples are
    /// lifted to the height of the lanes around them. Vehicles drive on those lanes, so they lie exactly on the visible asphalt.
    /// </summary>
    public sealed class MarkingSurface
    {
        private const float kStep = 0.5f;
        /// <summary>Reach of a lane point: small, so a bulging intersection is not flattened by distant points.</summary>
        private const float kRadius = 3f;
        private readonly List<float3> m_Points = new List<float3>();

        public void Clear() => m_Points.Clear();

        public void AddCurve(Bezier4x3 curve)
        {
            int steps = math.clamp((int)math.ceil(MathUtils.Length(curve) / kStep), 1, 128);
            for (int i = 0; i <= steps; i++) m_Points.Add(MathUtils.Position(curve, i / (float)steps));
        }

        /// <summary>
        /// The position at the weighted height of the lane points around it (weight falling smoothly to 0 at the reach, so the height
        /// has no steps); unchanged when no lane point is in reach.
        /// </summary>
        public float3 Snap(float3 position)
        {
            float total = 0f, height = 0f;
            foreach (float3 point in m_Points)
            {
                float d = math.distancesq(point.xz, position.xz) / (kRadius * kRadius);
                if (d >= 1f) continue;
                float weight = (1f - d) * (1f - d);
                total += weight;
                height += weight * point.y;
            }
            if (total > 1e-4f) position.y = height / total;
            return position;
        }
    }
}
