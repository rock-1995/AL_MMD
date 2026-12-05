using ALMMD;
using System.Numerics;

int checks = 0;
void Check(bool result, string label) { if (!result) throw new Exception(label); checks++; }
var footprint = new StageFootprint();
footprint.Include(new(30, 500, 40), Vector3.Zero);
Check(footprint.HalfSize == 55, "Horizontal distance plus 0.5 m, ignoring jump height");
footprint.Include(new(30, -500, 40), new(30, 0, 40));
Check(footprint.HalfSize == 105, "All dancers include formation offset relative to the selected centre");
foreach (var shape in new[] { StageShape.Square, StageShape.Round })
{
    var boundary = StageGeometry.Boundary(shape, 55);
    for (int i = 0; i < boundary.Length; i++)
    {
        var a = boundary[i]; var b = boundary[(i + 1) % boundary.Length];
        float distance = Math.Abs(a.X * b.Y - a.Y * b.X) / Vector2.Distance(a, b);
        Check(Math.Abs(distance - 55) < .001f, "Every outside edge preserves the full 50 cm foot margin");
    }
    foreach (var material in new[] { StageMaterial.Wood, StageMaterial.Stone })
    {
        var top = StageGeometry.Top(material, shape); float area = 0;
        for (int i = 0; i < top.Length; i += 3)
        {
            var a = top[i].Position; var b = top[i + 1].Position; var c = top[i + 2].Position;
            Check(a.Y == 0 && b.Y == 0 && c.Y == 0, "Flat top");
            var cross = Vector3.Cross(b - a, c - a);
            Check(cross.Y >= -1e-6f, "Upward top faces"); area += cross.Y / 2;
        }
        float expected = shape == StageShape.Square ? 4 : StageGeometry.RoundSegments * MathF.Tan(MathF.PI / StageGeometry.RoundSegments);
        Check(Math.Abs(area - expected) < .0001f, "Native top mesh covers the whole footprint without holes/overlap");
    }
    foreach (float radius in new[] { 5f, 15f, 50f, 125f })
    {
        var posts = StageGeometry.Supports(shape, radius);
        Check(posts.Length >= 4, "Small and large stages have native supporting posts");
        foreach (var p in posts) Check(shape == StageShape.Square ? Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) < radius : p.Length() < radius, "Posts are inside the deck");
    }
}
Check(StageGeometry.Post.Min(v => v.Position.Y) == -1 && StageGeometry.Post.Max(v => v.Position.Y) == 0, "Native post crop preserves only underfloor section");
Console.WriteLine($"PASS {checks} stage geometry and multi-performer extent checks");
