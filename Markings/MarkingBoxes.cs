using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace IMT.Markings
{
    /// <summary>One projection box of paint: a rectangle on the road from From to To, or a tooth (base on the left edge, point on the right).</summary>
    public struct PaintBox
    {
        public float3 From, To, Up;
        public float Width;
        public bool Tooth;
        public Color32 Color;

        public float3 Forward => math.normalizesafe(To - From);
    }

    /// <summary>An end of a solid stroke, where it may meet another one.</summary>
    public struct PaintEnd
    {
        /// <summary>Index of the end's box; the end is its To side, or its From side.</summary>
        public int Box;
        public bool AtTo;
        public int Line;
        public float3 Position;
        /// <summary>Along the stroke, out of it.</summary>
        public float3 Direction;
    }

    /// <summary>
    /// Turns ribbons into projection boxes and closes the corners between them: two rectangles meeting at an angle leave a notch on the
    /// outer side (pure geometry, unit-checked by Tests/).
    /// </summary>
    public static class MarkingBoxes
    {
        /// <summary>How far a merged box may stray from its ribbon: well inside the margin the box keeps around the road.</summary>
        private const float kMaxSag = 0.03f;
        /// <summary>Stroke ends closer than this meet.</summary>
        private const float kMeet = 0.05f;
        /// <summary>Corners sharper than this (sine of half their angle, 29 degrees) keep their square ends: the point would be too long.</summary>
        private const float kSharpest = 0.25f;
        /// <summary>How far the paint of a corner runs into the strokes, so no seam shows.</summary>
        private const float kOverlap = 0.02f;

        /// <summary>
        /// Appends the boxes covering the ribbons of a stroke (MarkingMesh). Each ribbon quad is 12 indices starting at its first
        /// vertex; consecutive quads are merged into one box while it stays on the ribbon (a long box over a domed intersection
        /// would sink its middle under the asphalt).
        /// </summary>
        public static void Add(List<float3> vertices, List<int> triangles, Color32 color, bool teeth, List<PaintBox> boxes)
        {
            int start = -1, end = -1;
            bool joined = false;
            for (int k = 0; k <= triangles.Count; k += 12)
            {
                int quad = k < triangles.Count ? triangles[k] : -1;
                if (start >= 0 && quad == end && IsStraight(vertices, start, quad + 2))
                {
                    end = quad + 2;
                    continue;
                }
                if (start >= 0)
                {
                    float3 from = Across(vertices, start, 1), to = Across(vertices, end, 1);
                    // Tilted as the ribbon is across (on a slope), as filler tiles are: paint is whole only near the box's middle height.
                    float3 up = math.normalizesafe(math.cross(to - from, vertices[start + 1] - vertices[start] + vertices[end + 1] - vertices[end]), new float3(0f, 1f, 0f));
                    if (up.y < 0f) up = -up;
                    boxes.Add(new PaintBox { From = from, To = to, Up = up, Width = math.distance(vertices[start], vertices[start + 1]), Tooth = teeth, Color = color });
                    if (joined) Join(boxes, GetEnd(boxes, boxes.Count - 2, true, 0), GetEnd(boxes, boxes.Count - 1, false, 0), false);
                }
                joined = start >= 0 && quad == end;
                start = quad;
                end = quad + 2;
            }
        }

        public static PaintEnd GetEnd(List<PaintBox> boxes, int box, bool atTo, int line)
        {
            PaintBox b = boxes[box];
            return new PaintEnd { Box = box, AtTo = atTo, Line = line, Position = atTo ? b.To : b.From, Direction = atTo ? b.Forward : -b.Forward };
        }

        /// <summary>
        /// Closes the corners where ends meet: between two parts of one line, and between two lines of the same colour when nothing else
        /// goes through. Where a line ends on another one that goes on, the other's paint already covers the corner.
        /// </summary>
        public static void JoinEnds(List<PaintBox> boxes, List<PaintEnd> ends)
        {
            for (int i = 0; i < ends.Count; i++)
            {
                int other = -1, count = 0;
                for (int j = 0; j < ends.Count; j++)
                {
                    if (j == i || math.distance(ends[i].Position, ends[j].Position) > kMeet) continue;
                    count++;
                    other = j;
                    if (j > i && ends[i].Line == ends[j].Line) Join(boxes, ends[i], ends[j], false);
                }
                if (count != 1 || other < i || ends[i].Line == ends[other].Line) continue;
                if (math.all(ToInt(boxes[ends[i].Box].Color) == ToInt(boxes[ends[other].Box].Color))) Join(boxes, ends[i], ends[other], true);
            }
        }

        private static int4 ToInt(Color32 c) => new int4(c.r, c.g, c.b, c.a);

        /// <summary>
        /// Up to a right-angle turn, both boxes run on to the point where their outer edges cross: each one's extra paint is under the
        /// other. Past it they would stick out, so a tooth with its point there fills the corner (when <paramref name="sharp"/>).
        /// </summary>
        private static void Join(List<PaintBox> boxes, PaintEnd a, PaintEnd b, bool sharp)
        {
            PaintBox boxA = boxes[a.Box], boxB = boxes[b.Box];
            float halfA = boxA.Width * 0.5f, halfB = boxB.Width * 0.5f;
            // The angle between the two strokes: 180 degrees (cos -1) when one goes straight on into the other.
            float cos = math.dot(a.Direction, b.Direction), sin = math.length(math.cross(a.Direction, b.Direction));
            if (sin < 1e-4f) return;
            float reachA = math.clamp((halfB + halfA * cos) / sin, 0f, halfA + halfB), reachB = math.clamp((halfA + halfB * cos) / sin, 0f, halfA + halfB);
            if (cos <= 0f)
            {
                if (a.AtTo) boxA.To += a.Direction * reachA; else boxA.From += a.Direction * reachA;
                boxes[a.Box] = boxA;
                boxB = boxes[b.Box]; // the same box when a line is a single one
                if (b.AtTo) boxB.To += b.Direction * reachB; else boxB.From += b.Direction * reachB;
                boxes[b.Box] = boxB;
                return;
            }
            float3 outwards = math.normalizesafe(a.Direction + b.Direction);
            float halfCos = math.dot(outwards, a.Direction), halfSin = math.sqrt(math.max(0f, 1f - halfCos * halfCos));
            if (!sharp || halfSin < kSharpest) return;
            reachA = (halfB + halfA * cos) / sin;
            reachB = (halfA + halfB * cos) / sin;
            float3 middle = (a.Position + b.Position) * 0.5f, up = math.normalizesafe(boxA.Up + boxB.Up);
            float3 point = middle + a.Direction * reachA + math.normalizesafe(outwards - a.Direction * halfCos) * halfA;
            // The sides of the tooth run along the two outer edges, back past the ends and the middle of both strokes.
            float depth = math.max(math.dot(point - middle, outwards), math.max(reachA, reachB) * halfCos) + kOverlap;
            float3 centre = point - outwards * (depth * 0.5f), along = math.cross(outwards, up) * (depth * halfSin / halfCos);
            boxes.Add(new PaintBox { From = centre - along, To = centre + along, Up = up, Width = depth, Tooth = true, Color = boxA.Color });
        }

        /// <summary>
        /// True when every ribbon point (both edges and the centre) between the two vertex pairs is within <see cref="kMaxSag"/> of the
        /// line joining them: the edges catch a ribbon twisting with the road's cross slope along a straight axis.
        /// </summary>
        private static bool IsStraight(List<float3> vertices, int from, int to)
        {
            for (int s = 0; s < 3; s++)
            {
                float3 a = Across(vertices, from, s), direction = math.normalizesafe(Across(vertices, to, s) - a);
                for (int i = from + 2; i < to; i += 2)
                {
                    if (math.length(math.cross(Across(vertices, i, s) - a, direction)) > kMaxSag) return false;
                }
            }
            return true;
        }

        /// <summary>A point across a vertex pair: 0 its left vertex, 1 the centre, 2 the right one.</summary>
        private static float3 Across(List<float3> vertices, int pair, int s) => math.lerp(vertices[pair], vertices[pair + 1], s * 0.5f);
    }
}
