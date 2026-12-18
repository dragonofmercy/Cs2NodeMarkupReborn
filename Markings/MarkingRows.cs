using System.Collections.Generic;
using Unity.Mathematics;

namespace IMT.Markings
{
    /// <summary>Ring rows of a roundabout matched across a renumbering (pure: compiled into Tests).</summary>
    public static class MarkingRows
    {
        /// <summary>
        /// For each old row (its angle around the node, radians), the new row nearest in angle; null when every row keeps its number.
        /// A row whose road went away lands on its nearest neighbour rather than keeping a number now on the other side of the ring.
        /// </summary>
        public static int[] Match(List<float> old, List<float> now)
        {
            if (now.Count == 0) return null;
            int[] map = null;
            for (int r = 0; r < old.Count; r++)
            {
                int best = 0;
                float bestAngle = float.MaxValue;
                for (int i = 0; i < now.Count; i++)
                {
                    float angle = math.abs(math.atan2(math.sin(now[i] - old[r]), math.cos(now[i] - old[r])));
                    if (angle < bestAngle)
                    {
                        bestAngle = angle;
                        best = i;
                    }
                }
                if (best == r) continue;
                if (map == null)
                {
                    map = new int[old.Count];
                    for (int i = 0; i < map.Length; i++) map[i] = i;
                }
                map[r] = best;
            }
            return map;
        }
    }
}
