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

        MarkingStrokes.GetStrokes(LineStyle.Dashed, 0.15f, 1.5f, 1.5f, a, b, false, strokes);
        Check(strokes.Count == 1 && Near(strokes[0].Dash, 1.5f) && Near(strokes[0].Curve.b.x, 0f) && Near(strokes[0].Curve.d.z, 20f), "facing points give one straight dashed stroke");

        strokes.Clear();
        MarkingStrokes.GetStrokes(LineStyle.DoubleSolid, 0.15f, 0f, 0f, a, b, false, strokes);
        Check(strokes.Count == 2 && Near(math.abs(strokes[0].Curve.a.x - strokes[1].Curve.a.x), 0.3f) && Near(strokes[0].Curve.a.x, -strokes[1].Curve.a.x), "double line is two strokes one width either side");

        strokes.Clear();
        MarkingStrokes.GetStrokes(LineStyle.SolidAndDashed, 0.15f, 1.5f, 1.5f, a, b, false, strokes);
        Check(strokes.Count == 2 && strokes[0].Dash == 0f && strokes[1].Dash > 0f, "solid and dashed");

        // Crosswalk across a 10 m road end: stripes 0.4 + 0.6, 2 m deep, pointing into the intersection.
        var c = new MarkingPoint { Position = new float3(0f, 0f, 0f), Direction = new float3(0f, 0f, 1f) };
        var d = new MarkingPoint { Position = new float3(10f, 0f, 0f), Direction = new float3(0f, 0f, 1f) };
        strokes.Clear();
        MarkingStrokes.GetStrokes(LineStyle.Zebra, 2f, 0.4f, 0.6f, c, d, true, strokes);
        Check(strokes.Count == 10, "zebra stripe count, got " + strokes.Count);
        if (strokes.Count == 10)
        {
            Stroke first = strokes[0], last = strokes[9];
            Check(Near(first.Width, 0.4f) && Near(first.Curve.a.z, MarkingStrokes.kCrosswalkOffset) && Near(first.Curve.d.z - first.Curve.a.z, 2f), "zebra stripe size and offset");
            Check(Near(first.Curve.a.x - 0.2f, 10f - (last.Curve.a.x + 0.2f)) && first.Curve.a.x > 0.2f, "zebra is centred inside the road end");
        }

        // A crosswalk between two different roads makes no sense: it falls back to a solid line.
        strokes.Clear();
        MarkingStrokes.GetStrokes(LineStyle.Zebra, 2f, 0.4f, 0.6f, a, b, false, strokes);
        Check(strokes.Count == 1 && strokes[0].Dash == 0f, "zebra across roads falls back to solid");

        // Ribbons: area = painted length x width, counted twice because both windings are emitted.
        var vertices = new List<float3>();
        var triangles = new List<int>();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(a.Position, b.Position), Width = 0.2f }, float3.zero, 0f, vertices, triangles);
        Check(Near(Area(vertices, triangles), 2f * 20f * 0.2f), "solid ribbon area, got " + Area(vertices, triangles));

        // 20 m with 1.5 + 1.5: 7 whole dashes, centred (0.25 m free at both ends).
        vertices.Clear();
        triangles.Clear();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(a.Position, b.Position), Width = 0.15f, Dash = 1.5f, Gap = 1.5f }, float3.zero, 0f, vertices, triangles);
        Check(Near(Area(vertices, triangles), 2f * 7f * 1.5f * 0.15f), "dashed ribbon area, got " + Area(vertices, triangles));
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (float3 v in vertices) { minZ = math.min(minZ, v.z); maxZ = math.max(maxZ, v.z); }
        Check(Near(minZ, 0.25f) && Near(maxZ, 19.75f), "dashes are centred, got " + minZ + " .. " + maxZ);

        // A raised intersection: a line drawn at height 0 is laid on the surface (1 m up), and stays as is outside it.
        var surface = new MarkingSurface();
        surface.AddStrip(MarkingStrokes.Straight(new float3(-5f, 1f, 0f), new float3(-5f, 1f, 20f)), MarkingStrokes.Straight(new float3(5f, 1f, 0f), new float3(5f, 1f, 20f)));
        vertices.Clear();
        triangles.Clear();
        MarkingMesh.AddStroke(new Stroke { Curve = MarkingStrokes.Straight(new float3(0f, 0f, 2f), new float3(0f, 0f, 18f)), Width = 0.2f }, float3.zero, 0.03f, vertices, triangles, surface);
        bool onSurface = vertices.Count > 0;
        foreach (float3 v in vertices) onSurface &= Near(v.y, 1.03f);
        Check(onSurface, "line is laid on the intersection surface");
        Check(Near(surface.Snap(new float3(8f, 0f, 5f)).y, 0f), "outside the surface the height is kept");

        Console.WriteLine(s_Failed == 0 ? "OK" : s_Failed + " check(s) failed");
        return s_Failed;
    }
}
