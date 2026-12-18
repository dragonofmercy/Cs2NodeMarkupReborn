using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace IMT.Markings
{
    public struct AnchorHit
    {
        public int Line;
        public float T;
    }

    public struct PathSpan
    {
        public int Line;
        public float2 Range;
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
            if (!TryGetHit(anchor, line, out _)) anchor.Hits.Add(new AnchorHit { Line = line, T = t });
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

        public static bool TryGetHit(Anchor anchor, int line, out float t)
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

        /// <summary>
        /// The shortest way along lines from one marker to another, as spans in order. Lines are switched only at the first
        /// pointCount anchors (road and ring points), never at a crossing. Empty when from == to or no way exists.
        /// </summary>
        public static bool TryGetPath(List<Anchor> anchors, int pointCount, int from, int to, Predicate<int> usable, List<PathSpan> path)
        {
            path.Clear();
            if (from == to) return false;
            int lineCount = 0;
            foreach (var a in anchors) foreach (var h in a.Hits) lineCount = math.max(lineCount, h.Line + 1);
            int n = anchors.Count;
            var onLine = new List<int>[lineCount];
            for (int i = 0; i < n; i++)
            {
                foreach (var h in anchors[i].Hits)
                {
                    if (!usable(h.Line)) continue;
                    (onLine[h.Line] ??= new List<int>()).Add(i);
                }
            }
            for (int l = 0; l < lineCount; l++)
            {
                if (onLine[l] == null) continue;
                int line = l;
                onLine[l].Sort((x, y) => { TryGetHit(anchors[x], line, out float tx); TryGetHit(anchors[y], line, out float ty); return tx.CompareTo(ty); });
            }

            // State = anchor * lineCount + line; O(states^2) scan, the anchors of one node are few.
            var cost = new float[n * lineCount];
            var previous = new int[n * lineCount];
            var done = new bool[n * lineCount];
            for (int s = 0; s < cost.Length; s++) { cost[s] = float.MaxValue; previous[s] = -1; }
            for (int l = 0; l < lineCount; l++)
            {
                if (onLine[l] != null && TryGetHit(anchors[from], l, out _)) cost[from * lineCount + l] = 0f;
            }

            int goal = -1;
            while (true)
            {
                int current = -1;
                for (int s = 0; s < cost.Length; s++)
                {
                    if (!done[s] && cost[s] < float.MaxValue && (current < 0 || cost[s] < cost[current])) current = s;
                }
                if (current < 0) return false;
                done[current] = true;
                int anchor = current / lineCount, line = current % lineCount;
                if (anchor == to) { goal = current; break; }

                var list = onLine[line];
                int at = list.IndexOf(anchor);
                for (int step = -1; step <= 1; step += 2)
                {
                    int neighbour = at + step;
                    if (neighbour < 0 || neighbour >= list.Count) continue;
                    Relax(current, list[neighbour] * lineCount + line, math.distance(anchors[anchor].Position.xz, anchors[list[neighbour]].Position.xz));
                }
                if (anchor >= pointCount) continue;
                foreach (var h in anchors[anchor].Hits)
                {
                    if (h.Line != line && onLine[h.Line] != null) Relax(current, anchor * lineCount + h.Line, 0f);
                }
            }

            for (int s = goal; previous[s] >= 0; s = previous[s])
            {
                int line = s % lineCount;
                if (line != previous[s] % lineCount) continue;
                TryGetHit(anchors[s / lineCount], line, out float ta);
                TryGetHit(anchors[previous[s] / lineCount], line, out float tb);
                var range = new float2(math.min(ta, tb), math.max(ta, tb));
                if (path.Count > 0 && path[path.Count - 1].Line == line)
                {
                    var last = path[path.Count - 1];
                    last.Range = new float2(math.min(last.Range.x, range.x), math.max(last.Range.y, range.y));
                    path[path.Count - 1] = last;
                }
                else path.Add(new PathSpan { Line = line, Range = range });
            }
            path.Reverse();
            path.RemoveAll(p => p.Range.y - p.Range.x < 1e-3f);
            return path.Count > 0;

            void Relax(int source, int target, float step)
            {
                if (done[target] || cost[source] + step >= cost[target]) return;
                cost[target] = cost[source] + step;
                previous[target] = source;
            }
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
