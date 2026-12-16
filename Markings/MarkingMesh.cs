using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace IMT.Markings
{
    /// <summary>Turns strokes into ribbons of triangles (pure geometry, unit-checked by Tests/).</summary>
    public static class MarkingMesh
    {
        private const float kSampleLength = 0.5f;
        private const int kMaxSamples = 64;

        private static readonly List<float3> s_Samples = new List<float3>();
        private static readonly List<float> s_Distances = new List<float>();
        private static MarkingSurface s_Surface;

        /// <summary>
        /// Appends the ribbon(s) of a stroke: one for a solid stroke, one per dash otherwise. Dashes are whole and centred on the curve,
        /// like NodeMarkup; a tooth is always one quad. Vertices are relative to <paramref name="origin"/> and laid on <paramref name="surface"/> when given.
        /// Every quad is emitted with both windings, so the ribbon is visible whatever the curve direction.
        /// </summary>
        public static void AddStroke(Stroke stroke, float3 origin, List<float3> vertices, List<int> triangles, MarkingSurface surface = null)
        {
            s_Surface = surface;
            float length = Sample(stroke.Curve, surface);
            if (length < 0.01f || stroke.Width <= 0f) return;

            float period = stroke.Dash + stroke.Gap;
            int count = stroke.Dash > 0f && period > 0.1f ? (int)((length + stroke.Gap) / period) : 0;
            if (count < 1)
            {
                // Solid, or a curve too short for one whole dash.
                if (stroke.Dash <= 0f) AddRibbon(0f, length, stroke.Width, origin, vertices, triangles);
                return;
            }
            float start = (length - (count * period - stroke.Gap)) * 0.5f;
            for (int i = 0; i < count; i++)
            {
                AddRibbon(start + i * period, start + i * period + stroke.Dash, stroke.Width, origin, vertices, triangles, stroke.Teeth);
            }
        }

        /// <summary>Samples the curve into a polyline with cumulative lengths; returns the total length.</summary>
        private static float Sample(Bezier4x3 curve, MarkingSurface surface)
        {
            int segments = math.clamp((int)math.ceil(MathUtils.Length(curve) / kSampleLength), 1, kMaxSamples);
            s_Samples.Clear();
            s_Distances.Clear();
            float length = 0f;
            for (int i = 0; i <= segments; i++)
            {
                float3 position = MathUtils.Position(curve, i / (float)segments);
                if (surface != null) position = surface.Snap(position);
                if (i > 0) length += math.distance(position, s_Samples[i - 1]);
                s_Samples.Add(position);
                s_Distances.Add(length);
            }
            return length;
        }

        private static void AddRibbon(float from, float to, float width, float3 origin, List<float3> vertices, List<int> triangles, bool oneQuad = false)
        {
            int first = vertices.Count;
            AddPair(from, width, origin, vertices);
            for (int i = 1; !oneQuad && i < s_Distances.Count - 1; i++)
            {
                if (s_Distances[i] > from + 0.01f && s_Distances[i] < to - 0.01f) AddPair(s_Distances[i], width, origin, vertices);
            }
            AddPair(to, width, origin, vertices);
            for (int i = first; i + 3 < vertices.Count; i += 2)
            {
                triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1);
                triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i + 3);
                triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
                triangles.Add(i + 1); triangles.Add(i + 3); triangles.Add(i + 2);
            }
        }

        /// <summary>Adds the left and right vertex of the ribbon at a distance along the sampled curve.</summary>
        private static void AddPair(float distance, float width, float3 origin, List<float3> vertices)
        {
            int segment = 0;
            while (segment < s_Distances.Count - 2 && s_Distances[segment + 1] < distance) segment++;
            float3 a = s_Samples[segment], b = s_Samples[segment + 1];
            float span = s_Distances[segment + 1] - s_Distances[segment];
            float3 position = math.lerp(a, b, span > 0.0001f ? math.saturate((distance - s_Distances[segment]) / span) : 0f);
            float2 forward = math.normalizesafe((b - a).xz, new float2(0f, 1f));
            float3 side = new float3(forward.y, 0f, -forward.x) * (width * 0.5f);
            if (s_Surface != null)
            {
                // Tilted with the road across: edges on the surface, the middle raised to the higher of axis and edges (crown or gutter).
                float3 left = s_Surface.Snap(position - side), right = s_Surface.Snap(position + side);
                side = (right - left) * 0.5f;
                position.y = math.max(position.y, (left.y + right.y) * 0.5f);
            }
            position -= origin;
            vertices.Add(position - side);
            vertices.Add(position + side);
        }
    }
}
