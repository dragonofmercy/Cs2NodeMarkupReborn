using System;
using System.Collections.Generic;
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

    private static float Area(List<float3> vertices, List<int> triangles)
    {
        float area = 0f;
        for (int i = 0; i < triangles.Count; i += 3)
        {
            area += math.length(math.cross(vertices[triangles[i + 1]] - vertices[triangles[i]], vertices[triangles[i + 2]] - vertices[triangles[i]])) * 0.5f;
        }
        return area;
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
        MarkingStrokes.GetStrokes(new LineLook { Style = LineStyle.DoubleSolid, Width = 0.15f }, a, b, false, strokes);
        Check(strokes.Count == 2 && Near(math.abs(strokes[0].Curve.a.x - strokes[1].Curve.a.x), 0.3f) && Near(strokes[0].Curve.a.x, -strokes[1].Curve.a.x), "double line is two strokes one width either side");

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

        var parts = new List<float2>();
        MarkingParts.GetParts(new List<float> { 0.7f, 0.3f, 0.3001f }, parts);
        Check(parts.Count == 3 && Near(parts[0].y, 0.3f) && Near(parts[1].x, 0.3f) && Near(parts[1].y, 0.7f) && Near(parts[2].x, 0.7f) && Near(parts[2].y, 1f) && Near(parts[0].x, 0f), "parts");
        parts.Clear();
        MarkingParts.GetParts(new List<float>(), parts);
        Check(parts.Count == 1 && Near(parts[0].x, 0f) && Near(parts[0].y, 1f), "no crossing gives one part");

        var lookA = new LineLook { Width = 1f };
        var lookB = new LineLook { Width = 2f };
        var lookC = new LineLook { Width = 3f };
        var ranges = new List<LookRange> { new LookRange { From = 0f, To = 1f, Look = lookA } };
        MarkingParts.Set(ranges, 0.3f, 0.7f, lookB);
        Check(ranges.Count == 3 && Near(ranges[MarkingParts.Find(ranges, 0.5f)].Look.Width, 2f) && Near(ranges[MarkingParts.Find(ranges, 0.1f)].Look.Width, 1f) && Near(ranges[MarkingParts.Find(ranges, 0.9f)].Look.Width, 1f), "set splits a wider range");
        MarkingParts.Set(ranges, 0.3f, 0.7f, lookC);
        Check(ranges.Count == 3 && Near(ranges[MarkingParts.Find(ranges, 0.5f)].Look.Width, 3f), "set replaces an exact range");
        MarkingParts.Clear(ranges, 0.3f, 0.7f);
        Check(ranges.Count == 2 && MarkingParts.Find(ranges, 0.5f) == -1 && MarkingParts.Find(ranges, 0.1f) >= 0 && MarkingParts.Find(ranges, 0.9f) >= 0, "clear trims");

        var partStrokes = new List<Stroke>();
        var partLook = new LineLook { Style = LineStyle.DoubleSolid, Width = 0.15f };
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

        // Shift: to the right when looking at the intersection from the road, so facing roads shift opposite ways.
        MarkingPoint shiftedA = MarkingStrokes.Shift(a, 0.15f), shiftedB = MarkingStrokes.Shift(b, 0.15f);
        Check(Near(shiftedA.Position.x, 0.15f) && Near(shiftedA.Position.z, 0f) && Near(shiftedA.Direction.z, 1f), "shift goes right of the road");
        Check(Near(shiftedB.Position.x, -0.15f) && Near(MarkingStrokes.Shift(a, -0.15f).Position.x, -0.15f), "shift follows the point's own direction and sign");

        // Left and right are seen from the road, whichever way it faces.
        var aRight = new MarkingPoint { Position = new float3(3f, 0f, 0f), Direction = a.Direction };
        var bRight = new MarkingPoint { Position = new float3(-3f, 0f, 20f), Direction = b.Direction };
        Check(MarkingStrokes.IsLeftOf(a, aRight) && !MarkingStrokes.IsLeftOf(aRight, a) && MarkingStrokes.IsLeftOf(b, bRight) && !MarkingStrokes.IsLeftOf(bRight, b), "left of a road end, seen from the road");

        // A stop line starts at the end nearest to a side of the road, whichever was picked first; at the left one when it spans the road.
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

        // Painting the middle of a trimmed range leaves the trims on its outer ends only.
        MarkingParts.Set(cutRanges, 0.4f, 0.5f, new LineLook());
        LookRange cutLeft = cutRanges[MarkingParts.Find(cutRanges, 0.3f)], cutRight = cutRanges[MarkingParts.Find(cutRanges, 0.6f)];
        Check(cutRanges.Count == 3 && cutLeft.Look.CutA == 1f && cutLeft.Look.CutB == 0f && cutRight.Look.CutA == 0f && cutRight.Look.CutB == 2f, "split range keeps its trims outside");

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

        Console.WriteLine(s_Failed == 0 ? "OK" : s_Failed + " check(s) failed");
        return s_Failed;
    }
}
