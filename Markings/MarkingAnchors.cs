using System.Collections.Generic;
using Unity.Mathematics;

namespace IMT.Markings
{
    public struct AnchorHit
    {
        public int Line;
        public float T;
    }

    // A selectable marker: a road-edge point (no hits) or a line end / crossing (one hit per line through it).
    public sealed class Anchor
    {
        public float3 Position;
        public readonly List<AnchorHit> Hits = new List<AnchorHit>();
    }

    public static class MarkingAnchors
    {
        public const float kMergeDistance = 0.1f;

        public static void Add(List<Anchor> anchors, float3 position, int line, float t)
        {
            Anchor anchor = null;
            foreach (var a in anchors)
            {
                if (math.distance(a.Position.xz, position.xz) < kMergeDistance) { anchor = a; break; }
            }
            if (anchor == null)
            {
                anchor = new Anchor { Position = position };
                anchors.Add(anchor);
            }
            AddHit(anchor, line, t);
        }

        public static void AddHit(Anchor anchor, int line, float t)
        {
            foreach (var hit in anchor.Hits)
            {
                if (hit.Line == line) return;
            }
            anchor.Hits.Add(new AnchorHit { Line = line, T = t });
        }

        public static void AddPoint(List<Anchor> anchors, float3 position)
        {
            anchors.Add(new Anchor { Position = position });
        }

        public static bool TryGetRange(Anchor a, Anchor b, out int line, out float2 range)
        {
            line = -1;
            range = default;
            if (a == b) return false;
            foreach (var ha in a.Hits)
            {
                foreach (var hb in b.Hits)
                {
                    if (hb.Line != ha.Line) continue;
                    line = ha.Line;
                    range = new float2(math.min(ha.T, hb.T), math.max(ha.T, hb.T));
                    return range.y - range.x >= 1e-3f;
                }
            }
            return false;
        }

        private static bool TryGetHit(Anchor anchor, int line, out float t)
        {
            t = 0f;
            foreach (var hit in anchor.Hits)
            {
                if (hit.Line != line) continue;
                t = hit.T;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The two lines that name a crossing between its neighbours on an outline: those of its two sides, or any other line
        /// through it when the outline goes straight on (the same one twice when there is none). t is its place on lineA.
        /// </summary>
        public static bool TryGetCrossing(Anchor previous, Anchor crossing, Anchor next, out int lineA, out int lineB, out float t)
        {
            lineB = -1;
            t = 0f;
            if (!TryGetRange(previous, crossing, out lineA, out _) || !TryGetRange(crossing, next, out lineB, out _)) return false;
            for (int i = 0; lineB == lineA && i < crossing.Hits.Count; i++) lineB = crossing.Hits[i].Line;
            return TryGetHit(crossing, lineA, out t);
        }

        /// <summary>The anchor from index first on that both lines go through, the nearest to t on lineA; -1 if none.</summary>
        public static int FindCrossing(List<Anchor> anchors, int first, int lineA, int lineB, float t)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = first; i < anchors.Count; i++)
            {
                if (!TryGetHit(anchors[i], lineA, out float at) || !TryGetHit(anchors[i], lineB, out _) || math.abs(at - t) >= bestDistance) continue;
                bestDistance = math.abs(at - t);
                best = i;
            }
            return best;
        }

        /// <param name="among">The only indices to look at, all when null.</param>
        public static int Find(List<Anchor> anchors, float2 position, float radius, List<int> among = null)
        {
            int best = -1;
            float bestDistance = radius;
            for (int i = 0; i < anchors.Count; i++)
            {
                if (among != null && !among.Contains(i)) continue;
                float d = math.distance(anchors[i].Position.xz, position);
                if (d <= bestDistance) { bestDistance = d; best = i; }
            }
            return best;
        }
    }
}
