using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using IMT.Markings;
using Unity.Mathematics;

internal static class Program
{
    private static int s_Failed;

    private static void Check(bool condition, string what)
    {
        if (condition) return;
        s_Failed++;
        Console.WriteLine("FAIL: " + what);
    }

    private static bool Near(float a, float b) => math.abs(a - b) < 0.001f;

    /// <summary>The outline 0.5 m around straight sides: its length, and every piece at that distance, outside, along its own side.</summary>
    private static void CheckOutline(float3[] corners, string what, float length)
    {
        var sides = new List<Bezier4x3>();
        for (int i = 0; i < corners.Length; i++)
        {
            sides.Add(MarkingStrokes.Straight(corners[i], corners[(i + 1) % corners.Length]));
        }
        var polygon = new List<float2>();
        MarkingContour.GetPolygon(sides, polygon);
        var pieces = new List<OutlinePiece>();
        MarkingContour.GetOutline(sides, 0.5f, pieces);
        float total = 0f;
        bool placed = true;
        foreach (OutlinePiece piece in pieces)
        {
            total += math.distance(piece.Line.a, piece.Line.b);
            foreach (float3 end in new[] { piece.Line.a, piece.Line.b })
            {
                float nearest = float.MaxValue;
                foreach (Bezier4x3 side in sides) nearest = math.min(nearest, MathUtils.Distance(new Line2.Segment(side.a.xz, side.d.xz), end.xz, out _));
                float own = MathUtils.Distance(new Line2.Segment(sides[piece.Side].a.xz, sides[piece.Side].d.xz), end.xz, out _);
                placed &= math.abs(nearest - 0.5f) < 0.025f && math.abs(own - 0.5f) < 0.025f && !MarkingContour.Contains(polygon, end.xz);
            }
        }
        Check(placed, "outline beside the sides: " + what);
        Check(math.abs(total - length) < 0.15f, "outline length " + total + " for " + length + ": " + what);
    }

    private static float Area(List<float3> vertices, List<int> triangles)
    {
        float area = 0f;
        for (int i = 0; i < triangles.Count; i += 3)
        {
            area += math.length(math.cross(vertices[triangles[i + 1]] - vertices[triangles[i]], vertices[triangles[i + 2]] - vertices[triangles[i]])) * 0.5f;
        }
        return area;
    }

    /// <summary>MarkingParts.AddCrossings before its culling: every piece of one curve against every piece of the other.</summary>
    private static void BruteCrossings(Colossal.Mathematics.Bezier4x3 axis, Colossal.Mathematics.Bezier4x3 other, List<float> crossings)
    {
        const int segments = 32;
        var found = new List<float>();
        for (int i = 0; i < segments; i++)
        {
            float2 p = Colossal.Mathematics.MathUtils.Position(axis, i / (float)segments).xz, r = Colossal.Mathematics.MathUtils.Position(axis, (i + 1) / (float)segments).xz - p;
            for (int j = 0; j < segments; j++)
            {
                float2 q = Colossal.Mathematics.MathUtils.Position(other, j / (float)segments).xz, s = Colossal.Mathematics.MathUtils.Position(other, (j + 1) / (float)segments).xz - q;
                float denominator = r.x * s.y - r.y * s.x;
                if (denominator == 0f) continue;
                float2 d = q - p;
                float t = (d.x * s.y - d.y * s.x) / denominator, u = (d.x * r.y - d.y * r.x) / denominator;
                float tt = 0.01f / math.length(r), tu = 0.01f / math.length(s);
                if (t < -tt || t > 1f + tt || u < -tu || u > 1f + tu) continue;
                t = math.clamp(t, 0f, 1f);
                float2 hit = p + r * t;
                bool nearAxisEnd = math.distance(hit, axis.a.xz) < MarkingParts.kEndDistance || math.distance(hit, axis.d.xz) < MarkingParts.kEndDistance;
                bool nearOtherEnd = math.distance(hit, other.a.xz) < MarkingParts.kEndDistance || math.distance(hit, other.d.xz) < MarkingParts.kEndDistance;
                if (!(nearAxisEnd && nearOtherEnd)) found.Add((i + t) / segments);
            }
        }
        found.Sort();
        crossings.Clear();
        float last = float.NegativeInfinity;
        foreach (float t in found)
        {
            if (t - last < 1e-3f) continue;
            crossings.Add(t);
            last = t;
        }
    }

    /// <summary>Whether a box paints a point of the ground.</summary>
    private static bool Paints(PaintBox box, float3 p)
    {
        float3 right = math.cross(box.Up, box.Forward), d = p - (box.From + box.To) * 0.5f;
        float u = math.dot(d, right) / box.Width + 0.5f, v = math.abs(math.dot(d, box.Forward)) / math.distance(box.From, box.To);
        return u >= 0f && u <= 1f && v <= (box.Tooth ? (1f - u) * 0.5f : 0.5f);
    }

    /// <summary>
    /// Two straight lines of half widths 0.1 and <paramref name="half"/> ending at the origin, <paramref name="angle"/> degrees apart: the
    /// paint is their rectangles with the corner between the outer edges filled, and nothing else.
    /// </summary>
    private static void CheckCorner(float angle, float half, bool swap, bool backwards)
    {
        float3 Away(float degrees) => new float3(math.cos(math.radians(degrees)), 0f, math.sin(math.radians(degrees)));
        var boxes = new List<PaintBox>();
        var ends = new List<PaintEnd>();
        float3[] away = { Away(20f), Away(20f + angle) };
        float[] halves = { swap ? half : 0.1f, swap ? 0.1f : half };
        for (int i = 0; i < 2; i++)
        {
            bool atTo = backwards == (i == 0);
            boxes.Add(new PaintBox { From = atTo ? away[i] * 3f : float3.zero, To = atTo ? float3.zero : away[i] * 3f, Up = new float3(0f, 1f, 0f), Width = halves[i] * 2f });
            ends.Add(MarkingBoxes.GetEnd(boxes, i, atTo, i));
        }
        MarkingBoxes.JoinEnds(boxes, ends);
        int missing = 0, extra = 0;
        for (int i = 0; i < 160 * 160; i++)
        {
            var p = new float3(i % 160 - 79.5f, 0f, i / 160 - 79.5f) * 0.01f;
            // Past the outer edge of either line, or in one of them, or in the corner between the ends.
            float2 x = new float2(math.dot(p, away[0]), math.dot(p, away[1]));
            float2 outer = new float2(away[0].z * p.x - away[0].x * p.z, away[1].x * p.z - away[1].z * p.x);
            bool inA = x.x >= 0f && math.abs(outer.x) <= halves[0], inB = x.y >= 0f && math.abs(outer.y) <= halves[1];
            bool wanted = inA || inB || (outer.x <= halves[0] && outer.y <= halves[1] && math.all(x <= 0f));
            // Not judged within 3 mm of a border.
            if (math.any(math.abs(math.abs(outer) - new float2(halves[0], halves[1])) < 0.003f) || math.any(math.abs(x) < 0.003f)) continue;
            bool painted = boxes.Exists(box => Paints(box, p));
            if (wanted && !painted) missing++;
            if (painted && !wanted) extra++;
        }
        Check(missing == 0 && extra == 0, "corner of " + angle + " degrees, half " + half + ", swap " + swap + ": missing " + missing + ", extra " + extra);
    }

    private static void CheckBend()
    {
        var vertices = new List<float3>();
        var triangles = new List<int>();
        var boxes = new List<PaintBox>();
        var bend = new Colossal.Mathematics.Bezier4x3(new float3(0f, 0f, 0f), new float3(0f, 0f, 2.76f), new float3(2.24f, 0f, 5f), new float3(5f, 0f, 5f));
        MarkingMesh.AddStroke(new Stroke { Curve = bend, Width = 0.4f }, float3.zero, vertices, triangles);
        MarkingBoxes.Add(vertices, triangles, default, false, boxes);
        bool closed = boxes.Count > 2;
        for (int i = 0; i + 1 < boxes.Count; i++)
        {
            // The bend turns right: the left corners of its boxes meet.
            float3 before = boxes[i].To - math.cross(boxes[i].Up, boxes[i].Forward) * 0.2f, after = boxes[i + 1].From - math.cross(boxes[i + 1].Up, boxes[i + 1].Forward) * 0.2f;
            closed &= math.dot(boxes[i].Forward, boxes[i + 1].Forward) < 0.9999f && math.distance(before, after) < 0.001f;
        }
        Check(closed, "no notch between the " + boxes.Count + " boxes of a bend");
    }

    /// <summary>Ends that stay square: another colour, a third line through, two lines leaving almost together.</summary>
    private static void CheckSquareEnds()
    {
        for (int kind = 0; kind < 3; kind++)
        {
            var boxes = new List<PaintBox>();
            var ends = new List<PaintEnd>();
            float3[] away = { new float3(3f, 0f, 0f), kind == 2 ? new float3(3f, 0f, 0.5f) : new float3(1f, 0f, 3f), new float3(-3f, 0f, 1f) };
            for (int i = 0; i < (kind == 1 ? 3 : 2); i++)
            {
                boxes.Add(new PaintBox { To = away[i], Up = new float3(0f, 1f, 0f), Width = 0.2f, Color = new UnityEngine.Color32((byte)(kind == 0 ? i : 0), 0, 0, 255) });
                ends.Add(MarkingBoxes.GetEnd(boxes, i, false, i));
            }
            int count = boxes.Count;
            MarkingBoxes.JoinEnds(boxes, ends);
            Check(boxes.Count == count && boxes.TrueForAll(box => math.all(box.From == float3.zero)), "ends left alone, case " + kind);
        }
    }

    private static int Main()
    {
        // Two 3 m lanes share their middle border: 4 raw borders become 3 points.
        var borders = new List<float> { 0f, 3f, -3f, 0.1f };
        MarkingStrokes.MergeBorders(borders);
        Check(borders.Count == 3 && Near(borders[0], -3f) && Near(borders[1], 0.05f) && Near(borders[2], 3f), "borders merge and sort");

        // Two roads facing each other across a 20 m intersection.
        var a = new MarkingPoint { Position = new float3(0f, 0f, 0f), Direction = new float3(0f, 0f, 1f) };
        var b = new MarkingPoint { Position = new float3(0f, 0f, 20f), Direction = new float3(0f, 0f, -1f) };
        var strokes = new List<Stroke>();

        MarkingStrokes.GetStrokes(new LineLook { Style = LineStyle.Dashed, Width = 0.15f, Dash = 1.5f, Gap = 1.5f }, a, b, false, strokes);
        Check(strokes.Count == 1 && Near(strokes[0].Dash, 1.5f) && Near(strokes[0].Curve.b.x, 0f) && Near(strokes[0].Curve.d.z, 20f), "facing points give one straight dashed stroke");

        strokes.Clear();
        MarkingStrokes.GetStrokes(new LineLook { Style = LineStyle.DoubleSolid, Width = 0.15f, LineWidth = 0.18f }, a, b, false, strokes);
        Check(strokes.Count == 2 && Near(math.abs(strokes[0].Curve.a.x - strokes[1].Curve.a.x), 0.33f) && Near(strokes[0].Curve.a.x, -strokes[1].Curve.a.x), "double line is two strokes, spacing apart edge to edge");

        strokes.Clear();
        MarkingStrokes.GetStrokes(new LineLook { Style = LineStyle.SolidAndDashed, Width = 0.15f, Dash = 1.5f, Gap = 1.5f }, a, b, false, strokes);
        Check(strokes.Count == 2 && strokes[0].Dash == 0f && strokes[1].Dash > 0f, "solid and dashed");
        float solidSide = strokes[0].Curve.a.x;
        strokes.Clear();
        MarkingStrokes.GetStrokes(new LineLook { Style = LineStyle.SolidAndDashed, Width = 0.15f, Dash = 1.5f, Gap = 1.5f, Invert = true }, a, b, false, strokes);
        Check(strokes.Count == 2 && strokes[0].Dash == 0f && Near(strokes[0].Curve.a.x, -solidSide) && solidSide != 0f, "inverted solid and dashed swaps the sides");

        // Crosswalk across a 10 m road end: stripes 0.4 + 0.6, 2 m deep, pointing into the intersection.
        var c = new MarkingPoint { Position = new float3(0f, 0f, 0f), Direction = new float3(0f, 0f, 1f) };
        var d = new MarkingPoint { Position = new float3(10f, 0f, 0f), Direction = new float3(0f, 0f, 1f) };
        strokes.Clear();
        MarkingStrokes.GetStrokes(MarkingStrokes.DefaultCrosswalk, c, d, true, strokes);
        Check(strokes.Count == 10, "zebra stripe count, got " + strokes.Count);
        if (strokes.Count == 10)
        {
            Stroke first = strokes[0], last = strokes[9];
            Check(Near(first.Width, 0.4f) && Near(first.Curve.a.z, MarkingStrokes.kCrosswalkOffset) && Near(first.Curve.d.z - first.Curve.a.z, 2f), "zebra stripe size and offset");
            Check(Near(first.Curve.a.x - 0.2f, 10f - (last.Curve.a.x + 0.2f)) && first.Curve.a.x > 0.2f, "zebra is centred inside the road end");
        }

        // A crosswalk between two different roads makes no sense: it falls back to a solid line.
        strokes.Clear();
        MarkingStrokes.GetStrokes(MarkingStrokes.DefaultCrosswalk, a, b, false, strokes);
        Check(strokes.Count == 1 && strokes[0].Dash == 0f, "zebra across roads falls back to solid");

        // The other crosswalk styles on the same 10 m road end (default look: 2 m deep, 0.3 m off the road, 0.15 m side lines).
        LineLook cross = MarkingStrokes.DefaultCrosswalk;
        cross.Style = LineStyle.DoubleZebra;
        strokes.Clear();
        MarkingStrokes.GetStrokes(cross, c, d, true, strokes);
        Check(strokes.Count == 20 && Near(strokes[10].Curve.a.z, 0.3f + 2f + 0.15f) && Near(MarkingStrokes.CrosswalkDepth(cross), 4.15f), "double zebra: two bands of 10, the second past the first and the space");

        cross.Style = LineStyle.CrosswalkSolid;
        strokes.Clear();
        MarkingStrokes.GetStrokes(cross, c, d, true, strokes);
        Check(strokes.Count == 1 && Near(strokes[0].Width, 2f) && Near(strokes[0].Curve.a.z, 1.3f) && Near(strokes[0].Curve.d.x, 10f), "solid crosswalk: one band across, centred on its depth");

        cross.Style = LineStyle.ParallelDashed;
        strokes.Clear();
        MarkingStrokes.GetStrokes(cross, c, d, true, strokes);
        Check(strokes.Count == 2 && Near(strokes[0].Width, 0.15f) && strokes[0].Dash > 0f && Near(strokes[0].Curve.a.z, 0.375f) && Near(strokes[1].Curve.a.z, 2.225f), "parallel dashed lines at both edges");

        cross.Style = LineStyle.Ladder;
        strokes.Clear();
        MarkingStrokes.GetStrokes(cross, c, d, true, strokes);
        Check(strokes.Count == 12 && Near(strokes[2].Curve.a.z, 0.45f) && Near(strokes[2].Curve.d.z - strokes[2].Curve.a.z, 1.7f), "ladder: two rails and 10 rungs between them");

        cross.Style = LineStyle.ChessBoard;
        cross.Dash = 1f;
        strokes.Clear();
        MarkingStrokes.GetStrokes(cross, c, d, true, strokes);
        Check(strokes.Count == 10 && Near(strokes[0].Curve.a.x, 0.5f) && Near(strokes[5].Curve.a.x, 1.5f) && Near(strokes[5].Curve.a.z, 1.3f), "chessboard: 2 rows of 5 squares, the second shifted");

        // Lift: a flat curve over a ramp rising 1 m per 10 m along x ends up on the ramp all along.
        var ramp = new MarkingSurface();
        ramp.AddStrip(MarkingStrokes.Straight(new float3(0f, 0f, -5f), new float3(20f, 2f, -5f)), MarkingStrokes.Straight(new float3(0f, 0f, 5f), new float3(20f, 2f, 5f)));
        var lifted = ramp.Lift(MarkingStrokes.Straight(new float3(2f, 0f, 0f), new float3(18f, 0f, 0f)));
        Check(Near(lifted.a.y, 0.2f) && Near(lifted.d.y, 1.8f) && Near(Colossal.Mathematics.MathUtils.Position(lifted, 0.5f).y, 1f), "lift onto a ramp");

        // Trim: a line leaving the 10 m road end at x = 5 runs through its crosswalk (z 0.3 to 2.3) and starts 0.3 m past it.
        var walks = new List<Quad> { MarkingStrokes.CrosswalkQuad(MarkingStrokes.DefaultCrosswalk, c, d) };
        var leaving = MarkingStrokes.Straight(new float3(5f, 0f, 0f), new float3(5f, 0f, 20f));
        float trimmed = MarkingParts.Trim(leaving, walks, false);
        Check(math.abs(trimmed * 20f - 2.6f) < 0.01f, "line starts past the crosswalk and its 0.3 m spacing, got " + trimmed * 20f);
        Check(MarkingParts.Trim(leaving, walks, true) == 1f, "the far end has no crosswalk");
        var beside = MarkingStrokes.Straight(new float3(12f, 0f, 0f), new float3(12f, 0f, 20f));
        Check(MarkingParts.Trim(beside, walks, false) == 0f, "a line beside the crosswalk is not cut");

        // Selection axis: across the road end, in the middle of the crosswalk's depth.
        var crossAxis = MarkingStrokes.CrosswalkAxis(MarkingStrokes.DefaultCrosswalk, c, d);
        Check(Near(crossAxis.a.z, 1.3f) && Near(crossAxis.d.x, 10f), "crosswalk axis");

        // Ribbons: area = painted length x width, counted twice because both windings are emitted.
        var vertices = new List<float3>();
        var triangles = new List<int>();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(a.Position, b.Position), Width = 0.2f }, float3.zero, vertices, triangles);
        Check(Near(Area(vertices, triangles), 2f * 20f * 0.2f), "solid ribbon area, got " + Area(vertices, triangles));

        // 20 m with 1.5 + 1.5: 7 whole dashes, centred (0.25 m free at both ends).
        vertices.Clear();
        triangles.Clear();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(a.Position, b.Position), Width = 0.15f, Dash = 1.5f, Gap = 1.5f }, float3.zero, vertices, triangles);
        Check(Near(Area(vertices, triangles), 2f * 7f * 1.5f * 0.15f), "dashed ribbon area, got " + Area(vertices, triangles));
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (float3 v in vertices) { minZ = math.min(minZ, v.z); maxZ = math.max(maxZ, v.z); }
        Check(Near(minZ, 0.25f) && Near(maxZ, 19.75f), "dashes are centred, got " + minZ + " .. " + maxZ);

        // A raised intersection: a line drawn at height 0 is laid on the surface (1 m up), and stays as is outside it.
        var surface = new MarkingSurface();
        surface.AddStrip(MarkingStrokes.Straight(new float3(-5f, 1f, 0f), new float3(-5f, 1f, 20f)), MarkingStrokes.Straight(new float3(5f, 1f, 0f), new float3(5f, 1f, 20f)));
        vertices.Clear();
        triangles.Clear();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(new float3(0f, 0f, 2f), new float3(0f, 0f, 18f)), Width = 0.2f }, float3.zero, vertices, triangles, surface);
        bool onSurface = vertices.Count > 0;
        foreach (float3 v in vertices) onSurface &= Near(v.y, 1f);
        Check(onSurface, "line is laid on the intersection surface");
        Check(Near(surface.Snap(new float3(8f, 0f, 5f)).y, 0f), "outside the surface the height is kept");

        // Across a slope (0.1), a wide ribbon tilts with it: both edges on the surface, not level with the axis.
        var slope = new MarkingSurface();
        slope.AddStrip(MarkingStrokes.Straight(new float3(-5f, 0f, 0f), new float3(-5f, 0f, 20f)), MarkingStrokes.Straight(new float3(5f, 1f, 0f), new float3(5f, 1f, 20f)));
        vertices.Clear();
        triangles.Clear();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(new float3(0f, 0f, 2f), new float3(0f, 0f, 18f)), Width = 2f }, float3.zero, vertices, triangles, slope);
        bool tilted = vertices.Count > 0;
        foreach (float3 v in vertices) tilted &= Near(v.y, 0.5f + 0.1f * v.x);
        Check(tilted, "wide ribbon edges follow the cross slope");

        // Corners between lines, whatever their angle, widths and directions.
        foreach (float angle in new[] { 35f, 60f, 75f, 90f, 120f, 150f, 175f })
        {
            foreach (bool flip in new[] { false, true }) CheckCorner(angle, 0.1f, false, flip);
        }
        foreach (float angle in new[] { 60f, 90f, 100f })
        {
            foreach (bool flip in new[] { false, true }) CheckCorner(angle, 0.2f, flip, false);
        }

        CheckBend();
        CheckSquareEnds();

        // Part layout: crossings between lines.
        var axis = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(10f, 0f, 0f));
        var hits = new List<float>();
        MarkingParts.AddCrossings(axis, MarkingStrokes.Straight(new float3(5f, 0f, -5f), new float3(5f, 0f, 5f)), hits);
        Check(hits.Count == 1 && Near(hits[0], 0.5f), "crossing in the middle");
        hits.Clear();
        MarkingParts.AddCrossings(axis, MarkingStrokes.Straight(new float3(5f, 0f, 0f), new float3(5f, 0f, 5f)), hits);
        Check(hits.Count == 1 && Near(hits[0], 0.5f), "T splits");
        hits.Clear();
        MarkingParts.AddCrossings(axis, MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 0f, 5f)), hits);
        Check(hits.Count == 0, "V does not split");
        hits.Clear();
        MarkingParts.AddCrossings(axis, new Colossal.Mathematics.Bezier4x3(new float3(2f, 0f, -3f), new float3(2f, 0f, 6f), new float3(8f, 0f, 6f), new float3(8f, 0f, -3f)), hits);
        hits.Sort();
        Check(hits.Count == 2 && math.abs(hits[0] - 0.2267f) < 0.01f && math.abs(hits[1] - 0.7733f) < 0.01f, "curved double crossing");

        hits.Clear();
        MarkingParts.AddCrossings(axis, MarkingStrokes.Straight(new float3(5f, 0f, 0f), new float3(7f, 0f, 4f)), hits);
        Check(hits.Count == 1 && Near(hits[0], 0.5f), "angled T splits");
        hits.Clear();
        var diagonal = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(8f, 0f, 8f));
        MarkingParts.AddCrossings(diagonal, MarkingStrokes.Straight(new float3(1f, 0f, 7f), new float3(7f, 0f, 1f)), hits);
        Check(hits.Count == 1 && Near(hits[0], 0.5f), "angled crossing on a polyline vertex");

        // The culled search finds what testing every piece against every piece finds.
        var random = new Unity.Mathematics.Random(7);
        int mismatches = 0;
        var reference = new List<float>();
        for (int n = 0; n < 2000; n++)
        {
            float3 P() => new float3(random.NextFloat(-15f, 15f), 0f, random.NextFloat(-15f, 15f));
            var first = new Colossal.Mathematics.Bezier4x3(P(), P(), P(), P());
            var second = n % 2 == 0 ? new Colossal.Mathematics.Bezier4x3(P(), P(), P(), P()) : MarkingStrokes.Straight(P(), P());
            hits.Clear();
            MarkingParts.AddCrossings(first, second, hits);
            BruteCrossings(first, second, reference);
            if (hits.Count != reference.Count) mismatches++;
            else for (int k = 0; k < hits.Count; k++) if (math.abs(hits[k] - reference[k]) > 1e-5f) { mismatches++; break; }
        }
        Check(mismatches == 0, $"culled crossings match the brute force ({mismatches} of 2000 differ)");

        var parts = new List<float2>();
        MarkingParts.GetParts(new List<float> { 0.7f, 0.3f, 0.3001f }, parts);
        Check(parts.Count == 3 && Near(parts[0].y, 0.3f) && Near(parts[1].x, 0.3f) && Near(parts[1].y, 0.7f) && Near(parts[2].x, 0.7f) && Near(parts[2].y, 1f) && Near(parts[0].x, 0f), "parts");
        parts.Clear();
        MarkingParts.GetParts(new List<float>(), parts);
        Check(parts.Count == 1 && Near(parts[0].x, 0f) && Near(parts[0].y, 1f), "no crossing gives one part");

        // The stem of a T leaving a point under a stop line touches it at its very end: one part, no empty one.
        hits.Clear();
        MarkingParts.AddCrossings(MarkingStrokes.Straight(new float3(5f, 0f, 0f), new float3(5f, 0f, 10f)), axis, hits);
        parts.Clear();
        MarkingParts.GetParts(hits, parts);
        Check(parts.Count == 1 && Near(parts[0].x, 0f) && Near(parts[0].y, 1f), "T stem is one part, got " + parts.Count);
        hits.Clear();
        MarkingParts.AddCrossings(MarkingStrokes.Straight(new float3(5f, 0f, 10f), new float3(5f, 0f, 0f)), axis, hits);
        parts.Clear();
        MarkingParts.GetParts(hits, parts);
        Check(parts.Count == 1, "T stem ending on the stop line is one part, got " + parts.Count);

        // Far from the map centre a road point lies on its stop line only up to float rounding: the stop line is still cut.
        float3 farStart = new float3(3000.123f, 0f, -2987.456f);
        float3 farEnd = farStart + new float3(14f, 0f, 3f);
        float3 onStop = math.lerp(farStart, farEnd, 0.37f);
        hits.Clear();
        MarkingParts.AddCrossings(MarkingStrokes.Straight(farStart, farEnd), MarkingStrokes.Straight(onStop, onStop + new float3(-3f, 0f, 15f)), hits);
        Check(hits.Count == 1 && math.abs(hits[0] - 0.37f) < 0.01f, "stop line cut 3 km away, got " + hits.Count);

        var partStrokes = new List<Stroke>();
        var partLook = new LineLook { Style = LineStyle.DoubleSolid, Width = 0.15f, LineWidth = 0.15f };
        MarkingStrokes.GetPartStrokes(partLook, MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 0f, 20f)), new float2(0.25f, 0.75f), partStrokes);
        Check(partStrokes.Count == 2 && Near(partStrokes[0].Curve.a.z, 5f) && Near(partStrokes[0].Curve.d.z, 15f) && Near(partStrokes[1].Curve.a.z, 5f) && Near(partStrokes[1].Curve.d.z, 15f)
            && Near(math.abs(partStrokes[0].Curve.a.x), 0.15f) && Near(partStrokes[0].Curve.a.x, -partStrokes[1].Curve.a.x), "part strokes");
        partStrokes.Clear();
        partLook.Hidden = true;
        MarkingStrokes.GetPartStrokes(partLook, MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 0f, 20f)), new float2(0.25f, 0.75f), partStrokes);
        Check(partStrokes.Count == 0, "hidden part");

        // Markers: two edge points, line 0 from p0 to p1 crossed by line 1 at t 0.5 (line 1 at t 0.25 there).
        var anchors = new List<Anchor>();
        MarkingAnchors.AddPoint(anchors, new float3(0f, 0f, 0f));
        MarkingAnchors.AddPoint(anchors, new float3(0f, 0f, 20f));
        MarkingAnchors.Add(anchors, new float3(0f, 0f, 0f), 2, 0f);
        MarkingAnchors.Add(anchors, new float3(0f, 0f, 0f), 0, 0f);
        MarkingAnchors.Add(anchors, new float3(0f, 0f, 20f), 0, 1f);
        MarkingAnchors.Add(anchors, new float3(0f, 0f, 10f), 0, 0.5f);
        MarkingAnchors.Add(anchors, new float3(0.05f, 0f, 10f), 1, 0.25f);
        MarkingAnchors.Add(anchors, new float3(0f, 0f, 10f), 0, 0.5f);
        Check(anchors.Count == 3, "markers: end hits join their edge point, crossing hits merge within 0.1 m");
        Check(anchors[2].Hits.Count == 2, "markers: one hit per line on a crossing");
        Check(MarkingAnchors.TryGetRange(anchors[2], anchors[0], out int rangeLine, out float2 range) && rangeLine == 0 && Near(range.x, 0f) && Near(range.y, 0.5f), "markers: range between crossing and edge point, ordered");
        Check(!MarkingAnchors.TryGetRange(anchors[2], anchors[2], out _, out _), "markers: same marker twice selects nothing");
        // V: line 2 also starts at p0 (added first, so it is p0's first hit); p0 + crossing must still find line 0.
        var lone = new List<Anchor>();
        MarkingAnchors.AddPoint(lone, new float3(50f, 0f, 0f));
        Check(MarkingAnchors.TryGetRange(anchors[0], anchors[2], out rangeLine, out _) && rangeLine == 0, "markers: common line found past other lines of the point");
        Check(!MarkingAnchors.TryGetRange(anchors[0], lone[0], out _, out _), "markers: no common line selects nothing");
        Check(MarkingAnchors.Find(anchors, new float2(0.5f, 10f), 1.5f) == 2 && MarkingAnchors.Find(anchors, new float2(30f, 30f), 1.5f) == -1, "markers: find nearest within radius");

        // Path: line 0 P0-P1 (crossed at (0,0,10)), line 1 P1-P2, line 2 P3-P4 through the crossing; points are anchors 0-4.
        var pathAnchors = new List<Anchor>();
        foreach (var p in new[] { new float3(0f, 0f, 0f), new float3(0f, 0f, 20f), new float3(20f, 0f, 20f), new float3(-10f, 0f, 10f), new float3(10f, 0f, 10f) }) MarkingAnchors.AddPoint(pathAnchors, p);
        MarkingAnchors.Add(pathAnchors, pathAnchors[0].Position, 0, 0f);
        MarkingAnchors.Add(pathAnchors, pathAnchors[1].Position, 0, 1f);
        MarkingAnchors.Add(pathAnchors, pathAnchors[1].Position, 1, 0f);
        MarkingAnchors.Add(pathAnchors, pathAnchors[2].Position, 1, 1f);
        MarkingAnchors.Add(pathAnchors, pathAnchors[3].Position, 2, 0f);
        MarkingAnchors.Add(pathAnchors, pathAnchors[4].Position, 2, 1f);
        MarkingAnchors.Add(pathAnchors, new float3(0f, 0f, 10f), 0, 0.5f);
        MarkingAnchors.Add(pathAnchors, new float3(0f, 0f, 10f), 2, 0.5f);
        var path = new List<PathSpan>();
        bool PathIs(params float[] expected)
        {
            if (path.Count * 3 != expected.Length) return false;
            for (int i = 0; i < path.Count; i++)
            {
                if (path[i].Line != (int)expected[i * 3] || !Near(path[i].Range.x, expected[i * 3 + 1]) || !Near(path[i].Range.y, expected[i * 3 + 2])) return false;
            }
            return true;
        }
        Check(MarkingAnchors.TryGetPath(pathAnchors, 5, 0, 2, l => true, path) && PathIs(0, 0, 1, 1, 0, 1), "path: two lines end to end through a shared point");
        Check(MarkingAnchors.TryGetPath(pathAnchors, 5, 5, 2, l => true, path) && PathIs(0, 0.5f, 1, 1, 0, 1), "path: from a crossing, mid-line");
        Check(!MarkingAnchors.TryGetPath(pathAnchors, 5, 0, 4, l => true, path) && path.Count == 0, "path: no turn at a crossing");
        Check(MarkingAnchors.TryGetPath(pathAnchors, 5, 0, 5, l => true, path) && PathIs(0, 0, 0.5f), "path: same line, one span");
        Check(!MarkingAnchors.TryGetPath(pathAnchors, 5, 0, 2, l => l != 1, path), "path: unusable line skipped");
        MarkingAnchors.Add(pathAnchors, pathAnchors[0].Position, 3, 0f);
        MarkingAnchors.Add(pathAnchors, pathAnchors[2].Position, 3, 1f);
        Check(MarkingAnchors.TryGetPath(pathAnchors, 5, 0, 2, l => true, path) && PathIs(3, 0, 1), "path: shortest of two");
        Check(!MarkingAnchors.TryGetPath(pathAnchors, 5, 0, 0, l => true, path), "path: same anchor twice");

        // Shift: to the right when looking at the intersection from the road, so facing roads shift opposite ways.
        MarkingPoint shiftedA = MarkingStrokes.Shift(a, 0.15f), shiftedB = MarkingStrokes.Shift(b, 0.15f);
        Check(Near(shiftedA.Position.x, 0.15f) && Near(shiftedA.Position.z, 0f) && Near(shiftedA.Direction.z, 1f), "shift goes right of the road");
        Check(Near(shiftedB.Position.x, -0.15f) && Near(MarkingStrokes.Shift(a, -0.15f).Position.x, -0.15f), "shift follows the point's own direction and sign");

        // Left and right are seen from the road, whichever way it faces.
        var aRight = new MarkingPoint { Position = new float3(3f, 0f, 0f), Direction = a.Direction };
        var bRight = new MarkingPoint { Position = new float3(-3f, 0f, 20f), Direction = b.Direction };
        Check(MarkingStrokes.IsLeftOf(a, aRight) && !MarkingStrokes.IsLeftOf(aRight, a) && MarkingStrokes.IsLeftOf(b, bRight) && !MarkingStrokes.IsLeftOf(bRight, b), "left of a road end, seen from the road");

        // A stop line starts at the end nearest to a side of the road, whichever was picked first; at the left one when it spans the road.
        // Start/end view of the offsets: the ends of a stop line take opposite signs, and writing what was read changes nothing.
        var abOffsets = new float4(0.1f, 0.2f, 1f, 2f);
        float4 view = MarkingStrokes.ToEndView(abOffsets, true, new float2(-1f, 1f));
        Check(Near(view.x, -0.2f) && Near(view.y, 0.1f) && Near(view.z, 2f) && Near(view.w, 1f), "offsets view: start is B, inward signs");
        Check(math.all(MarkingStrokes.FromEndView(view, true, new float2(-1f, 1f)) == abOffsets), "offsets view: round trip");
        Check(MarkingStrokes.StopLineStartsAtB(a, aRight, 6f, 2f) && !MarkingStrokes.StopLineStartsAtB(aRight, a, 2f, 6f), "stop line starts on the sidewalk side");
        Check(!MarkingStrokes.StopLineStartsAtB(a, aRight, 2f, 2f) && MarkingStrokes.StopLineStartsAtB(aRight, a, 2f, 2f), "stop line across the whole road starts on the left");

        // Two lines leaving one point on either side of it do not cross where they start.
        var leftTarget = new MarkingPoint { Position = new float3(-3f, 0f, 20f), Direction = b.Direction };
        var rightTarget = new MarkingPoint { Position = new float3(3f, 0f, 20f), Direction = b.Direction };
        var shiftCrossings = new List<float>();
        MarkingParts.AddCrossings(MarkingStrokes.GetCurve(MarkingStrokes.Shift(a, -0.15f), leftTarget, false), MarkingStrokes.GetCurve(MarkingStrokes.Shift(a, 0.15f), rightTarget, false), shiftCrossings);
        Check(shiftCrossings.Count == 0, "lines shifted apart do not cross");

        // Cut: metres left out at each end of a 20 m line; nothing is left when the cuts meet or outgrow the line.
        var twenty = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 0f, 20f));
        float2 whole = MarkingParts.Cut(twenty, 0f, 0f), cut = MarkingParts.Cut(twenty, 5f, 2f), over = MarkingParts.Cut(twenty, 50f, 0f), crossed = MarkingParts.Cut(twenty, 12f, 12f);
        Check(whole.x == 0f && whole.y == 1f && Near(cut.x, 0.25f) && Near(cut.y, 0.9f), "cut: metres left out at each end");
        Check(over.x >= over.y && crossed.x >= crossed.y, "cut: nothing left of a line cut whole");

        // The same inside a segment: metres from its own ends.
        float2 inner = MarkingParts.Cut(twenty, new float2(0.5f, 1f), 2f, 1f), all = MarkingParts.Cut(twenty, new float2(0.25f, 0.5f), 50f, 0f);
        Check(Near(inner.x, 0.6f) && Near(inner.y, 0.95f), "segment cut: metres from the segment's ends");
        Check(all.x >= all.y, "segment cut: nothing left of a segment cut whole");

        // A trimmed segment split by a new crossing is still trimmed from its original ends.
        var cutSpans = new List<float2> { new float2(0f, 0.2f), new float2(0.2f, 0.4f), new float2(0.4f, 0.7f), new float2(0.7f, 1f) };
        var cutRanges = new List<LookRange> { new LookRange { From = 0.2f, To = 0.7f, Look = new LineLook { CutA = 1f, CutB = 2f } } };
        float2 reach1 = MarkingParts.Reach(cutSpans, cutRanges, 1), reach2 = MarkingParts.Reach(cutSpans, cutRanges, 2);
        Check(Near(reach1.x, 0.2f) && Near(reach1.y, 0.7f) && Near(reach2.x, 0.2f) && Near(reach2.y, 0.7f), "parts sharing a saved look reach over all of them");

        // A shifted end belongs to its road point whatever the distance, once per line.
        var ends = new List<Anchor>();
        MarkingAnchors.AddPoint(ends, new float3(0f, 0f, 0f));
        MarkingAnchors.AddPoint(ends, new float3(0f, 0f, 20f));
        MarkingAnchors.AddHit(ends[0], 4, 0f);
        MarkingAnchors.AddHit(ends[0], 4, 0f);
        MarkingAnchors.AddHit(ends[1], 4, 1f);
        Check(ends[0].Hits.Count == 1 && MarkingAnchors.TryGetRange(ends[0], ends[1], out int shiftLine, out float2 shiftRange) && shiftLine == 4 && Near(shiftRange.x, 0f) && Near(shiftRange.y, 1f), "markers: shifted ends keep their road points");

        // Shark teeth: bases on the line, points on its right (its left when inverted); the stroke always has the points on its right.
        Check((int)LineStyle.Zebra == 5 && (int)LineStyle.ChessBoard == 11 && (int)LineStyle.SharkTeeth == 12, "saved style numbers do not move");
        Check(!MarkingStrokes.IsCrosswalk(LineStyle.SharkTeeth) && MarkingStrokes.IsCrosswalk(LineStyle.ChessBoard), "shark teeth are a line style");
        var teeth = new LineLook { Style = LineStyle.SharkTeeth, Width = 0.6f, Dash = 0.5f, Gap = 0.5f };
        strokes.Clear();
        MarkingStrokes.GetStrokes(teeth, a, b, false, strokes);
        Check(strokes.Count == 1 && strokes[0].Teeth && Near(strokes[0].Curve.a.x, 0.3f) && Near(strokes[0].Curve.a.z, 0f), "shark teeth on the right of the line");
        var teethVertices = new List<float3>();
        var teethTriangles = new List<int>();
        MarkingMesh.AddStroke(strokes[0], float3.zero, teethVertices, teethTriangles);
        Check(teethVertices.Count == 20 * 4 && Near(teethVertices[0].x, 0f) && Near(teethVertices[1].x, 0.6f), "20 teeth on 20 m, left side on the line");
        teeth.Invert = true;
        strokes.Clear();
        MarkingStrokes.GetStrokes(teeth, a, b, false, strokes);
        Check(strokes.Count == 1 && Near(strokes[0].Curve.a.x, -0.3f) && Near(strokes[0].Curve.a.z, 20f), "inverted shark teeth run backwards, on the other side");

        // Changing style: shark teeth take their own sizes, leaving them restores the usual ones, any other change keeps the sizes.
        var custom = new LineLook { Style = LineStyle.Solid, Width = 0.3f, Dash = 2f, Gap = 3f };
        LineLook toothed = MarkingStrokes.WithStyle(custom, LineStyle.SharkTeeth, false), kept = MarkingStrokes.WithStyle(custom, LineStyle.Dashed, false);
        Check(toothed.Style == LineStyle.SharkTeeth && Near(toothed.Width, 0.5f) && Near(toothed.Dash, 0.5f) && Near(toothed.Gap, 0.3f), "to shark teeth: their own sizes");
        Check(kept.Style == LineStyle.Dashed && Near(kept.Width, 0.3f) && Near(kept.Dash, 2f) && Near(kept.Gap, 3f), "between other styles: sizes kept");
        LineLook line = MarkingStrokes.WithStyle(toothed, LineStyle.Solid, false), stop = MarkingStrokes.WithStyle(toothed, LineStyle.Solid, true);
        Check(Near(line.Width, 0.2f) && Near(stop.Width, 0.4f) && Near(line.Dash, 1.5f) && Near(line.Gap, 1.5f), "from shark teeth: usual sizes");
        Check(MarkingStrokes.DefaultLine(false).Style == LineStyle.Solid && MarkingStrokes.DefaultLine(true).Style == LineStyle.Solid, "new lines are solid");
        toothed.Width = 1f;
        Check(Near(MarkingStrokes.WithStyle(toothed, LineStyle.SharkTeeth, false).Width, 1f), "shark teeth picked again: sizes kept");

        // One quad per tooth whatever the curve and the tooth size, and none on a line shorter than a tooth.
        var bend = new Colossal.Mathematics.Bezier4x3(new float3(0f, 0f, 0f), new float3(0f, 0f, 5f), new float3(5f, 0f, 10f), new float3(10f, 0f, 10f));
        teethVertices.Clear();
        teethTriangles.Clear();
        MarkingMesh.AddStroke(new Stroke { Curve = bend, Width = 1f, Dash = 2f, Gap = 1f, Teeth = true }, float3.zero, teethVertices, teethTriangles);
        Check(teethVertices.Count > 0 && teethTriangles.Count == teethVertices.Count / 4 * 12, "one quad per tooth on a curve");
        teethVertices.Clear();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 0f, 0.3f)), Width = 0.6f, Dash = 0.5f, Gap = 0.5f, Teeth = true }, float3.zero, teethVertices, teethTriangles);
        Check(teethVertices.Count == 0, "no tooth on a line shorter than one");

        // Stop line: the points face the arriving cars (-z here), whichever end was picked first; Invert flips them.
        foreach (bool flip in new[] { false, true })
        {
            MarkingPoint first = flip ? d : c, second = flip ? c : d;
            foreach (bool invert in new[] { false, true })
            {
                strokes.Clear();
                teeth.Invert = MarkingStrokes.TeethInvert(invert, first, second);
                MarkingStrokes.GetStrokes(teeth, first, second, true, strokes);
                Check(Near(strokes[0].Curve.a.z, invert ? 0.3f : -0.3f), "stop line teeth face the arriving cars, flip " + flip + ", invert " + invert);
            }
        }

        // Fillers. A 10 m square between a road end at z 0 (x 0 to 10) and one at z 10, its sides on two lines along z.
        Check((int)LineStyle.SharkTeeth == 12 && (int)LineStyle.FillerSolid == 13 && (int)LineStyle.FillerGrid == 16, "filler style numbers");
        Check(MarkingStrokes.IsFiller(LineStyle.FillerSolid) && !MarkingStrokes.IsFiller(LineStyle.SharkTeeth) && !MarkingStrokes.IsCrosswalk(LineStyle.FillerGrid), "filler family");
        LineLook gridLook = MarkingStrokes.WithStyle(new LineLook { Style = LineStyle.FillerStripe, Width = 2f, Offset = 0.3f }, LineStyle.FillerGrid, false);
        Check(Near(gridLook.Width, 0.15f) && Near(gridLook.Gap, 0.75f) && Near(gridLook.Angle, 45f) && Near(gridLook.Offset, 0.3f), "a new filler style takes its own sizes, keeps the inset");

        ContourVertex Vertex(float x, float z, int road, params AnchorHit[] hits)
        {
            var anchor = new Anchor { Position = new float3(x, 0f, z) };
            anchor.Hits.AddRange(hits);
            return new ContourVertex { Anchor = anchor, Road = road, Point = new MarkingPoint { Position = anchor.Position, Direction = new float3(0f, 0f, z < 5f ? 1f : -1f) } };
        }
        var axes = new Dictionary<int, Colossal.Mathematics.Bezier4x3>
        {
            // Line 1 starts 0.5 m beside its point (side offset) and runs from z 10 to z 0.
            [0] = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 0f, 10f)),
            [1] = MarkingStrokes.Straight(new float3(10f, 0f, 10f), new float3(9.5f, 0f, 0f)),
        };
        var square = new List<ContourVertex>
        {
            Vertex(0f, 0f, 1, new AnchorHit { Line = 0, T = 0f }), Vertex(0f, 10f, 2, new AnchorHit { Line = 0, T = 1f }),
            Vertex(10f, 10f, 2, new AnchorHit { Line = 1, T = 0f }), Vertex(10f, 0f, 1, new AnchorHit { Line = 1, T = 1f }),
        };
        var curves = new List<Colossal.Mathematics.Bezier4x3>();
        Check(MarkingContour.TryGetCurves(square, axes, true, curves, out int baseSide) && curves.Count == 4 && baseSide == 1, "four sides, the base is the first one on a road end");
        Check(Near(curves[3].a.x, 9.5f) && Near(curves[3].d.x, 0f), "a side on a road end joins the ends of its neighbours");
        var polygon = new List<Unity.Mathematics.float2>();
        MarkingContour.GetPolygon(curves, polygon);
        Check(math.abs(MarkingContour.Area(polygon) - 97.5f) < 0.01f, "area of the square");
        Check(MarkingContour.Contains(polygon, new float2(5f, 5f)) && !MarkingContour.Contains(polygon, new float2(-1f, 5f)), "inside and outside");
        CheckOutline(new[] { new float3(0f, 0f, 0f), new float3(0f, 0f, 10f), new float3(10f, 0f, 10f), new float3(10f, 0f, 0f) }, "square", 40f + math.PI);
        CheckOutline(new[] { new float3(10f, 0f, 0f), new float3(10f, 0f, 10f), new float3(0f, 0f, 10f), new float3(0f, 0f, 0f) }, "square the other way", 40f + math.PI);
        CheckOutline(new[] { new float3(0f, 0f, 0f), new float3(0f, 0f, 10f), new float3(10f, 0f, 10f), new float3(10f, 0f, 5f), new float3(5f, 0f, 5f), new float3(5f, 0f, 0f) }, "corner turned inwards", 40f - 1f + math.PI * 1.25f);
        CheckOutline(new[] { new float3(0f, 0f, 0f), new float3(20f, 0f, 0.5f), new float3(0f, 0f, 1f) }, "sharp tip", 41.01f + math.PI);
        Check(MarkingContour.Pick(3, -1, i => i < 2) == 1 && MarkingContour.Pick(3, 2, i => i < 2) == 1, "the topmost area under the pointer");
        Check(MarkingContour.Pick(3, 2, i => i != 1) == 0 && MarkingContour.Pick(3, 0, i => i != 1) == 2, "a click again goes one area down, then back to the top");
        Check(MarkingContour.Pick(3, 1, i => i == 1) == 1 && MarkingContour.Pick(3, 1, i => false) == -1, "an area alone stays picked, none outside");
        Check(MarkingContour.TryGetCurves(square.GetRange(0, 2), axes, false, curves, out _) && curves.Count == 1 && Near(curves[0].d.z, 10f), "an open contour has no closing side");
        Check(MarkingContour.TryGetCurves(new List<ContourVertex> { square[1], square[0] }, axes, false, curves, out _) && Near(curves[0].a.z, 10f) && Near(curves[0].d.z, 0f), "a side runs from its first vertex, whatever the line direction");
        Check(MarkingContour.TryGetCurves(new List<ContourVertex> { square[0], square[2] }, axes, false, curves, out _) && Near(curves[0].b.x, 0f) && curves[0].b.z > 1f, "no line between two roads: the curve it would have");
        Check(!MarkingContour.TryGetCurves(new List<ContourVertex> { square[0], Vertex(4f, 4f, -1, new AnchorHit { Line = 7, T = 0.5f }) }, axes, false, curves, out _), "a crossing with no line in common is no side");

        // The area under the pointer: the square split in two by line 5 from the middle of one road end to the middle of the other.
        var split = new List<ContourVertex>(square) { Vertex(5f, 0f, 1, new AnchorHit { Line = 5, T = 0f }), Vertex(5f, 10f, 2, new AnchorHit { Line = 5, T = 1f }) };
        var splitAxes = new Dictionary<int, Colossal.Mathematics.Bezier4x3>(axes) { [5] = MarkingStrokes.Straight(new float3(5f, 0f, 0f), new float3(5f, 0f, 10f)) };
        var found = new List<int>();
        var foundCurves = new List<Colossal.Mathematics.Bezier4x3>();
        string AreaAt(float x)
        {
            if (!MarkingContour.FindArea(split, splitAxes, new float2(x, 5f), found, foundCurves)) return "none";
            var sorted = new List<int>(found);
            sorted.Sort();
            return string.Join(",", sorted);
        }
        foreach ((float x, string expected, string name) in new[] { (2f, "0,1,4,5", "the left half"), (8f, "2,3,4,5", "the right half"), (-3f, "none", "outside the intersection, none") })
        {
            string area = AreaAt(x);
            Check(area == expected, name + " under the pointer: " + area);
        }
        MarkingContour.FindArea(split, splitAxes, new float2(2f, 5f), found, foundCurves);
        Check(math.abs(MathUtils.Length(foundCurves[MarkingContour.ShortestSide(foundCurves)]) - 5f) < 0.01f, "the base is a short side, on a road end");

        // Stop line and fan, each also mirrored in x (the faces then run the other way round the vertices).
        string FindAt(List<ContourVertex> vertices, Dictionary<int, Colossal.Mathematics.Bezier4x3> lineAxes, float x, float z)
        {
            if (!MarkingContour.FindArea(vertices, lineAxes, new float2(x, z), found, foundCurves)) return "none";
            var sorted = new List<int>(found);
            sorted.Sort();
            return string.Join(",", sorted);
        }
        foreach (float m in new[] { 1f, -1f })
        {
            // The square, with a stop line 6 across road end 1 over a point (index 4) no line leaves.
            var stopLine = new List<ContourVertex>
            {
                Vertex(0f, 0f, 1, new AnchorHit { Line = 0, T = 0f }, new AnchorHit { Line = 6, T = 0f }), Vertex(0f, 10f, 2, new AnchorHit { Line = 0, T = 1f }),
                Vertex(10f * m, 10f, 2, new AnchorHit { Line = 1, T = 0f }), Vertex(10f * m, 0f, 1, new AnchorHit { Line = 1, T = 1f }, new AnchorHit { Line = 6, T = 1f }),
                Vertex(5f * m, 0f, 1),
            };
            var stopAxes = new Dictionary<int, Colossal.Mathematics.Bezier4x3>
            {
                [0] = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 0f, 10f)),
                [1] = MarkingStrokes.Straight(new float3(10f * m, 0f, 10f), new float3(10f * m, 0f, 0f)),
                [6] = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(10f * m, 0f, 0f)),
            };
            string stopArea = FindAt(stopLine, stopAxes, 5f * m, 5f);
            Check(stopArea == "0,1,2,3,4", "a stop line over a point closes the square, mirror " + m + ": " + stopArea);

            // Two lines from one point of road 1 to two points of road 2: three faces, the middle one between the lines.
            var fan = new List<ContourVertex>
            {
                Vertex(0f, 0f, 1), Vertex(5f * m, 0f, 1, new AnchorHit { Line = 0, T = 0f }, new AnchorHit { Line = 1, T = 0f }), Vertex(10f * m, 0f, 1),
                Vertex(0f, 10f, 2), Vertex(3f * m, 10f, 2, new AnchorHit { Line = 0, T = 1f }), Vertex(7f * m, 10f, 2, new AnchorHit { Line = 1, T = 1f }), Vertex(10f * m, 10f, 2),
            };
            var fanAxes = new Dictionary<int, Colossal.Mathematics.Bezier4x3>
            {
                [0] = MarkingStrokes.GetCurve(fan[1].Point, fan[4].Point, false),
                [1] = MarkingStrokes.GetCurve(fan[1].Point, fan[5].Point, false),
            };
            foreach ((float x, string expected, string name) in new[] { (5f, "1,4,5", "between the lines"), (1f, "0,1,3,4", "beside line 0"), (9f, "1,2,5,6", "beside line 1"), (-3f, "none", "outside") })
            {
                string fanArea = FindAt(fan, fanAxes, x * m, 5f);
                Check(fanArea == expected, "fan, " + name + ", mirror " + m + ": " + fanArea);
            }
        }

        // A started contour offers the vertices joined to its last one, and its first one once that closes an area.
        var markers = new List<ContourVertex>(square) { Vertex(0f, 5f, -1, new AnchorHit { Line = 0, T = 0.5f }), Vertex(4f, 4f, -1, new AnchorHit { Line = 7, T = 0.5f }) };
        string Next(params int[] picked)
        {
            var candidates = new List<int>();
            MarkingContour.GetCandidates(markers, new List<int>(picked), axes, candidates);
            return string.Join(",", candidates);
        }
        Check(Next() == "0,1,2,3,4,5", "any marker starts a contour: " + Next());
        Check(Next(4) == "0,1", "a crossing only leads along its lines: " + Next(4));
        Check(Next(0, 1) == "2,3,4", "two corners cannot close: " + Next(0, 1));
        Check(Next(0, 1, 2) == "3,0", "three corners close: " + Next(0, 1, 2));
        Check(Next(0, 4, 1) == "2,3", "corners on one line enclose nothing: " + Next(0, 4, 1));
        Check(Next(4, 1, 2) == "0,3", "no closing without a side back to the first corner: " + Next(4, 1, 2));

        // A crossing is found again by its two lines; lines 0 and 1 cross twice here, and a third one goes through the second crossing.
        var twin = new List<Anchor>
        {
            Vertex(0f, 0f, 1, new AnchorHit { Line = 0, T = 0f }, new AnchorHit { Line = 1, T = 0f }).Anchor,
            Vertex(0f, 3f, -1, new AnchorHit { Line = 0, T = 0.3f }, new AnchorHit { Line = 1, T = 0.4f }).Anchor,
            Vertex(0f, 7f, -1, new AnchorHit { Line = 0, T = 0.7f }, new AnchorHit { Line = 1, T = 0.6f }, new AnchorHit { Line = 2, T = 0.5f }).Anchor,
            Vertex(5f, 7f, -1, new AnchorHit { Line = 2, T = 0.9f }).Anchor,
        };
        Check(MarkingAnchors.FindCrossing(twin, 1, 0, 1, 0.35f) == 1 && MarkingAnchors.FindCrossing(twin, 1, 0, 1, 0.6f) == 2, "two lines crossing twice: the nearest on the first line");
        Check(MarkingAnchors.FindCrossing(twin, 1, 0, 1, 0f) == 1 && MarkingAnchors.FindCrossing(twin, 1, 0, 3, 0.3f) == -1, "never a road point, none when the lines do not cross");
        Check(MarkingAnchors.TryGetCrossing(twin[3], twin[2], twin[1], out int lineA, out int lineB, out float crossingT) && lineA == 2 && lineB == 0 && Near(crossingT, 0.5f), "a crossing is named by the lines of its two sides");
        Check(MarkingAnchors.TryGetCrossing(twin[0], twin[1], twin[2], out lineA, out lineB, out crossingT) && lineA == 0 && lineB == 1 && Near(crossingT, 0.3f), "straight on: the second line is another one through it");
        Check(MarkingAnchors.TryGetCrossing(markers[0].Anchor, markers[4].Anchor, markers[1].Anchor, out lineA, out lineB, out _) && lineA == 0 && lineB == 0, "a marker on one line only is named by it twice");
        Check(MarkingAnchors.Find(twin, new float2(0f, 3f), 5f, new List<int> { 0, 2 }) == 0, "markers: only those asked for are picked");

        // Two lines ending at the road point (0, 10), shifted 0.5 m to either side of it: each side stays on its own line.
        var shifted = new List<Colossal.Mathematics.Bezier4x3>
        {
            MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(-0.5f, 0f, 10f)), MarkingStrokes.Straight(new float3(0.5f, 0f, 10f), new float3(10f, 0f, 0f)),
            MarkingStrokes.Straight(new float3(10f, 0f, 0f), new float3(0f, 0f, 0f)),
        };
        MarkingContour.GetPolygon(shifted, polygon);
        Check(polygon.Count == 4 && Near(polygon[1].x, -0.5f) && Near(polygon[2].x, 0.5f), "sides that do not meet keep both ends");
        MarkingContour.GetPolygon(shifted.GetRange(0, 2), polygon);
        Check(polygon.Count == 4 && Near(polygon[3].x, 10f), "the last side keeps its end when the first one starts elsewhere");

        // Masks on a plain 10 m square, base side on z 0.
        var plain = new List<float2> { new float2(0f, 0f), new float2(10f, 0f), new float2(10f, 10f), new float2(0f, 10f) };
        var reversed = new List<float2>(plain);
        reversed.Reverse();
        var baseCurve = MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(10f, 0f, 0f));
        var baseBack = MarkingStrokes.Straight(new float3(10f, 0f, 0f), new float3(0f, 0f, 0f));
        var noHoles = new List<Quad>();
        LineLook fill = MarkingStrokes.DefaultFiller(LineStyle.FillerSolid);
        fill.Offset = 1f;
        var solid = new FillerMask(fill, plain, baseCurve, noHoles);
        Check(Near(solid.Distance(new float2(5f, 5f)), 4f) && Near(solid.Distance(new float2(0.5f, 5f)), -0.5f) && Near(solid.Distance(new float2(-1f, 5f)), -2f), "solid: distance to the inset border");
        fill.Offset = 6f;
        var tile = new byte[32 * 32];
        Check(!new FillerMask(fill, plain, baseCurve, noHoles).Rasterize(new float2(3f, 3f), 4f, 32, tile), "inset larger than the area: nothing");
        fill.Offset = 0f;
        var hole = new List<Quad> { new Quad { A = new float2(0f, 0f), B = new float2(10f, 0f), C = new float2(10f, 2f), D = new float2(0f, 2f) } };
        var holed = new FillerMask(fill, plain, baseCurve, hole);
        Check(holed.Distance(new float2(5f, 1f)) < 0f && holed.Distance(new float2(5f, 3f)) > 0f, "a crosswalk is cut out");

        foreach (LineStyle style in new[] { LineStyle.FillerSolid, LineStyle.FillerStripe, LineStyle.FillerChevron, LineStyle.FillerGrid })
        {
            LineLook look = MarkingStrokes.DefaultFiller(style);
            var forward = new FillerMask(look, plain, baseCurve, noHoles);
            var backward = new FillerMask(look, reversed, baseBack, noHoles);
            bool same = true, smooth = true;
            int painted = 0;
            for (int i = 0; i < 400; i++)
            {
                var p = new float2((i % 20) * 0.5f + 0.13f, (i / 20) * 0.5f + 0.21f);
                float at = forward.Distance(p);
                same &= math.abs(at - backward.Distance(p)) < 0.01f;
                smooth &= math.abs(at - forward.Distance(p + new float2(0.07f, 0.04f))) <= 0.081f;
                if (at > 0f) painted++;
            }
            Check(same, style + ": same paint whichever way the contour is clicked");
            Check(smooth, style + ": a distance never changes faster than the position");
            Check(style == LineStyle.FillerSolid ? painted == 400 : painted > 60 && painted < 250, style + ": painted share " + painted);

            // Every texel agrees with the distance at its centre.
            bool exact = true;
            bool any = forward.Rasterize(new float2(8f, 3f), 4f, 32, tile);
            for (int i = 0; i < tile.Length; i++)
            {
                float at = forward.Distance(new float2(8f + ((i % 32) + 0.5f) * 0.125f, 3f + ((i / 32) + 0.5f) * 0.125f));
                exact &= math.abs(tile[i] / 255f - math.saturate(at / 0.125f + 0.5f)) < 0.01f;
            }
            Check(any && exact, style + ": raster matches the distance");
        }

        // Chevrons point away from the base side along the middle (5, z), towards it when inverted: the arms trail behind the point.
        LineLook chevronLook = MarkingStrokes.DefaultFiller(LineStyle.FillerChevron);
        for (int i = 0; i < 2; i++)
        {
            chevronLook.Invert = i == 1;
            var chevron = new FillerMask(chevronLook, plain, baseCurve, noHoles);
            float back = chevronLook.Invert ? 1f : -1f;
            Check(Near(chevron.Distance(new float2(5f, 5f)), chevron.Distance(new float2(6f, 5f + back))) && Near(chevron.Distance(new float2(5f, 5f)), chevron.Distance(new float2(4f, 5f + back))), "chevron arms at 45 degrees from the axis, invert " + chevronLook.Invert);
        }
        // Chevrons follow curved rails: a quarter ring from radius 10 to 20, base side on z 0, its points on the circle of radius 15.
        const float kappa = 0.5523f;
        var ring = new List<Colossal.Mathematics.Bezier4x3>
        {
            MarkingStrokes.Straight(new float3(10f, 0f, 0f), new float3(20f, 0f, 0f)),
            new Colossal.Mathematics.Bezier4x3(new float3(20f, 0f, 0f), new float3(20f, 0f, 20f * kappa), new float3(20f * kappa, 0f, 20f), new float3(0f, 0f, 20f)),
            MarkingStrokes.Straight(new float3(0f, 0f, 20f), new float3(0f, 0f, 10f)),
            new Colossal.Mathematics.Bezier4x3(new float3(0f, 0f, 10f), new float3(10f * kappa, 0f, 10f), new float3(10f, 0f, 10f * kappa), new float3(10f, 0f, 0f)),
        };
        var ringPolygon = new List<float2>();
        MarkingContour.GetPolygon(ring, ringPolygon);
        var curved = new FillerMask(chevronLook, ringPolygon, ring[0], noHoles, ring[3], ring[1]);
        bool symmetric = true, curvedSmooth = true;
        for (int i = 0; i < 9; i++)
        {
            math.sincos(math.radians(10f + i * 8.75f), out float sin, out float cos);
            var dir = new float2(cos, sin);
            symmetric &= math.abs(curved.Distance(dir * 13f) - curved.Distance(dir * 17f)) < 0.05f;
            for (int j = 0; j < 40; j++)
            {
                var p = dir * (10.2f + j * 0.24f);
                curvedSmooth &= math.abs(curved.Distance(p) - curved.Distance(p + new float2(0.07f, 0.04f))) <= 0.081f;
            }
        }
        Check(symmetric, "chevrons on curved rails are symmetric about the middle arc");
        Check(curvedSmooth, "curved chevrons: a distance never changes faster than the position");
        curved.Rasterize(new float2(8f, 8f), 4f, 32, tile);
        bool curvedExact = true;
        for (int i = 0; i < tile.Length; i++)
        {
            float at = curved.Distance(new float2(8f + ((i % 32) + 0.5f) * 0.125f, 8f + ((i / 32) + 0.5f) * 0.125f));
            curvedExact &= math.abs(tile[i] / 255f - math.saturate(at / 0.125f + 0.5f)) < 0.01f;
        }
        Check(curvedExact, "curved chevrons: raster matches the distance");

        LineLook across = MarkingStrokes.DefaultFiller(LineStyle.FillerStripe);
        across.Angle = 0f;
        var stripes = new FillerMask(across, plain, baseCurve, noHoles);
        Check(Near(stripes.Distance(new float2(3f, 5f)), stripes.Distance(new float2(7f, 5f))) && stripes.Distance(new float2(5f, 3f)) * stripes.Distance(new float2(5f, 3.75f)) < 0f, "stripes at 0 degrees run along the base side");

        // Inverted stripes lean the other way, the same as the opposite angle.
        LineLook leaning = MarkingStrokes.DefaultFiller(LineStyle.FillerStripe), opposite = leaning;
        leaning.Invert = true;
        opposite.Angle = -45f;
        var mirrored = new float2(3.3f, 4.1f);
        Check(Near(new FillerMask(leaning, plain, baseCurve, noHoles).Distance(mirrored), new FillerMask(opposite, plain, baseCurve, noHoles).Distance(mirrored)), "inverted stripes lean the other way");

        // Concave (an L) and self-crossing (a bow tie) outlines.
        var corner = new List<float2> { new float2(0f, 0f), new float2(10f, 0f), new float2(10f, 2f), new float2(2f, 2f), new float2(2f, 10f), new float2(0f, 10f) };
        var bow = new List<float2> { new float2(0f, 0f), new float2(10f, 10f), new float2(10f, 0f), new float2(0f, 10f) };
        fill.Offset = 0f;
        Check(new FillerMask(fill, corner, baseCurve, noHoles).Distance(new float2(5f, 5f)) < 0f && new FillerMask(fill, corner, baseCurve, noHoles).Distance(new float2(1f, 8f)) > 0f, "concave outline");
        Check(new FillerMask(fill, bow, baseCurve, noHoles).Distance(new float2(1f, 5f)) > 0f && new FillerMask(fill, bow, baseCurve, noHoles).Distance(new float2(5f, 1f)) < 0f, "self-crossing outline");

        // The raster also agrees with the distance along slanted borders and a crosswalk that cut through its squares.
        var slanted = new FillerMask(MarkingStrokes.DefaultFiller(LineStyle.FillerChevron), bow, baseCurve, hole);
        slanted.Rasterize(new float2(0.3f, 0.7f), 4f, 32, tile);
        bool slantedExact = true;
        for (int i = 0; i < tile.Length; i++)
        {
            float at = slanted.Distance(new float2(0.3f + ((i % 32) + 0.5f) * 0.125f, 0.7f + ((i / 32) + 0.5f) * 0.125f));
            slantedExact &= math.abs(tile[i] / 255f - math.saturate(at / 0.125f + 0.5f)) < 0.01f;
        }
        Check(slantedExact, "raster matches the distance along slanted borders");

        // A row of texels a rounding below the corner (-10, -12): the two sides meeting there must agree on which one it crosses.
        var rounded = new List<float2> { new float2(-10f, -12f), new float2(2f, -11f), new float2(3f, -6.5f), new float2(1f, -1f), new float2(-9f, -2f), new float2(-11f, -6f) };
        var fine = new byte[128 * 128];
        var fineMin = new float2(-4f, -4f) * 3.2f;
        new FillerMask(fill, rounded, MarkingStrokes.Straight(new float3(-10f, 0f, -12f), new float3(2f, 0f, -11f)), noHoles).Rasterize(fineMin, 3.2f, 128, fine);
        int wrong = 0;
        for (int i = 0; i < fine.Length; i++)
        {
            if (fine[i] > 127 != MarkingContour.Contains(rounded, fineMin + (new float2(i % 128, i / 128) + 0.5f) * 0.025f)) wrong++;
        }
        Check(wrong < 10, "no square painted beside a corner, wrong texels " + wrong);

        // No NaN: an outline whose halves cancel out, a base side of no length, a flat crosswalk, sides that fold back on themselves.
        var flatHole = new List<Quad> { new Quad { A = new float2(0f, 5f), B = new float2(10f, 5f), C = new float2(10f, 5f), D = new float2(0f, 5f) } };
        var point = MarkingStrokes.Straight(new float3(5f, 0f, 5f), new float3(5f, 0f, 5f));
        var fold = new List<float2> { new float2(0f, 0f), new float2(0f, 0f), new float2(10f, 0f) };
        foreach (LineStyle style in new[] { LineStyle.FillerSolid, LineStyle.FillerStripe, LineStyle.FillerChevron, LineStyle.FillerGrid })
        {
            LineLook look = MarkingStrokes.DefaultFiller(style);
            Check(new FillerMask(look, bow, point, flatHole).Distance(new float2(1f, 5f)) > -10f && new FillerMask(look, fold, point, flatHole).Distance(new float2(1f, 5f)) < 0f, style + ": degenerate outlines give a number");
        }

        // The same paint 7 km away from the centre of the map (chosen on a grid floats hold exactly).
        var far = new float2(7000f, -6500f);
        var farHole = new List<Quad> { new Quad { A = hole[0].A + far, B = hole[0].B + far, C = hole[0].C + far, D = hole[0].D + far } };
        var farMask = new FillerMask(MarkingStrokes.DefaultFiller(LineStyle.FillerGrid), plain.ConvertAll(p => p + far), MarkingStrokes.Straight(new float3(far.x, 0f, far.y), new float3(far.x + 10f, 0f, far.y)), farHole);
        var farTile = new byte[tile.Length];
        farMask.Rasterize(far + new float2(8f, 1f), 4f, 32, farTile);
        new FillerMask(MarkingStrokes.DefaultFiller(LineStyle.FillerGrid), plain, baseCurve, hole).Rasterize(new float2(8f, 1f), 4f, 32, tile);
        bool sameFar = true;
        for (int i = 0; i < tile.Length; i++) sameFar &= math.abs(tile[i] - farTile[i]) <= 1;
        Check(sameFar, "same paint far from the centre of the map");

        // The plane a filler tile lies on: the slope of the road, over its highest bump, without the samples off the road.
        var sloped = new MarkingSurface();
        sloped.AddStrip(MarkingStrokes.Straight(new float3(0f, 0f, 0f), new float3(0f, 1f, 10f)), MarkingStrokes.Straight(new float3(10f, 0.5f, 0f), new float3(10f, 1.5f, 10f)));
        Check(sloped.TryFit(new float2(4f, 4f), 3.2f, out float planeHeight, out float2 planeSlope) && math.abs(planeHeight - 0.84f) < 0.005f && math.abs(planeSlope.x - 0.05f) < 0.001f && math.abs(planeSlope.y - 0.1f) < 0.001f, "plane of a sloped road");
        Check(sloped.TryFit(new float2(8.5f, 4f), 3.2f, out planeHeight, out planeSlope) && math.abs(planeHeight - 1.065f) < 0.02f && math.abs(planeSlope.y - 0.1f) < 0.001f, "plane of a tile half off the road");
        Check(!sloped.TryFit(new float2(20f, 4f), 3.2f, out _, out _), "no plane off the road");
        sloped.AddStrip(MarkingStrokes.Straight(new float3(5f, 1f, 5f), new float3(5f, 1f, 6f)), MarkingStrokes.Straight(new float3(6f, 1f, 5f), new float3(6f, 1f, 6f)));
        bool above = sloped.TryFit(new float2(4f, 4f), 3.2f, out planeHeight, out planeSlope);
        for (int i = 0; i < 25; i++)
        {
            var at = new float2(4f + i % 5 * 0.8f, 4f + i / 5 * 0.8f);
            above &= sloped.Snap(new float3(at.x, 0f, at.y)).y <= planeHeight + math.dot(at - 5.6f, planeSlope) + 0.001f;
        }
        Check(above, "the plane lies over the bumps");

        // Ring points: tangents either way round, the line still follows the ring's arc (radius 10, 45 degrees apart).
        var ringA = new MarkingPoint { Position = new float3(10f, 0f, 0f), Direction = new float3(0f, 0f, -1f), Ring = true };
        var ringB = new MarkingPoint { Position = new float3(10f * math.cos(math.PI / 4f), 0f, 10f * math.sin(math.PI / 4f)), Direction = new float3(-math.sin(math.PI / 4f), 0f, math.cos(math.PI / 4f)), Ring = true };
        Bezier4x3 arc = MarkingStrokes.GetCurve(ringA, ringB, false);
        bool onRing = true;
        for (int i = 1; i < 8; i++) onRing &= math.abs(math.length(MathUtils.Position(arc, i / 8f).xz) - 10f) < 0.05f;
        Check(onRing, "a line between two ring points follows the ring");

        // Ring rows: 4 roads at -90, 0, 90, 180 degrees give 8 rows from -90; the road at 0 goes, 6 rows remain.
        float D(float degrees) => math.radians(degrees);
        var rowsBefore = new List<float> { D(-90), D(-45), D(0), D(45), D(90), D(135), D(180), D(-135) };
        Check(MarkingRows.Match(rowsBefore, new List<float>(rowsBefore)) == null, "rows: unchanged rows keep their numbers");
        int[] rowMap = MarkingRows.Match(rowsBefore, new List<float> { D(-90), D(0), D(90), D(135), D(180), D(-135) });
        Check(rowMap != null && rowMap[5] == 3 && rowMap[6] == 4 && rowMap[7] == 5 && rowMap[0] == 0, "rows: rows past a removed road shift down");
        Check(rowMap != null && (rowMap[3] == 1 || rowMap[3] == 2), "rows: a row left without its road goes to a neighbour, not across the ring");
        // A road crossing -180 degrees: the same angles, numbered from another road.
        int[] wrapMap = MarkingRows.Match(rowsBefore, new List<float> { D(-135), D(-90), D(-45), D(0), D(45), D(90), D(135), D(179.9f) });
        Check(wrapMap != null && wrapMap[0] == 1 && wrapMap[7] == 0 && wrapMap[6] == 7, "rows: renumbered from the road past -180 degrees");

        Console.WriteLine(s_Failed == 0 ? "OK" : s_Failed + " check(s) failed");
        return s_Failed;
    }
}
