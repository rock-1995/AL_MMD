using System.Numerics;

namespace ALMMD;

internal enum StageMaterial { None, Wood, Stone }
internal enum StageShape { Square, Round }

// Positions are in AL world units, relative to the selected dance centre.
internal sealed class StageFootprint
{
    public float MaximumFootDistance { get; private set; }
    public float HalfSize => MaximumFootDistance + .5f * DanceFormation.WorldUnitsPerMetre;
    public void Include(Vector3 foot, Vector3 formationOffset)
    {
        var p = foot + formationOffset;
        MaximumFootDistance = Math.Max(MaximumFootDistance, MathF.Sqrt(p.X * p.X + p.Z * p.Z));
    }
}

internal static class StageGeometry
{
    internal readonly record struct Vertex(Vector3 Position, Vector2 UV);
    private static readonly Vertex[][] native = ReadNative();
    internal static IReadOnlyList<Vertex> Post => native[2];
    internal const int RoundSegments = 64;

    private static Vertex[][] ReadNative()
    {
        using var stream = typeof(StageGeometry).Assembly.GetManifestResourceStream("ALMMD.StageSurfaces.bin");
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != 0x54534c41 || reader.ReadInt32() != 1) throw new InvalidDataException("Stage surface resource");
        var result = new Vertex[3][];
        for (int k = 0; k < result.Length; k++)
        {
            result[k] = new Vertex[reader.ReadInt32()];
            for (int i = 0; i < result[k].Length; i++) result[k][i] = new(
                new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), new(reader.ReadSingle(), reader.ReadSingle()));
        }
        return result;
    }

    public static Vertex[] Top(StageMaterial material, StageShape shape)
    {
        var source = native[material == StageMaterial.Wood ? 0 : 1];
        if (shape == StageShape.Square) return source;
        var result = new List<Vertex>();
        for (int i = 0; i < source.Length; i += 3)
        {
            var polygon = new List<Vertex> { source[i], source[i + 1], source[i + 2] };
            for (int side = 0; side < RoundSegments && polygon.Count > 0; side++)
            {
                float angle = 2 * MathF.PI * side / RoundSegments;
                var normal = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
                var clipped = new List<Vertex>();
                for (int j = 0; j < polygon.Count; j++)
                {
                    var a = polygon[j]; var b = polygon[(j + 1) % polygon.Count];
                    float da = Vector3.Dot(a.Position, normal) - 1, db = Vector3.Dot(b.Position, normal) - 1;
                    if (da <= 0) clipped.Add(a);
                    if ((da < 0 && db > 0) || (da > 0 && db < 0))
                    {
                        float t = da / (da - db);
                        clipped.Add(new(Vector3.Lerp(a.Position, b.Position, t), Vector2.Lerp(a.UV, b.UV, t)));
                    }
                }
                polygon = clipped;
            }
            for (int j = 1; j + 1 < polygon.Count; j++) { result.Add(polygon[0]); result.Add(polygon[j]); result.Add(polygon[j + 1]); }
        }
        return result.ToArray();
    }

    // The round polygon contains the requested circle, preserving the full 50 cm margin.
    public static Vector2[] Boundary(StageShape shape, float radius)
    {
        if (shape == StageShape.Square) return new[] { new Vector2(-radius, -radius), new Vector2(radius, -radius), new Vector2(radius, radius), new Vector2(-radius, radius) };
        float outer = radius / MathF.Cos(MathF.PI / RoundSegments);
        return Enumerable.Range(0, RoundSegments).Select(i => {
            float angle = (i * 2 + 1) * MathF.PI / RoundSegments;
            return new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * outer;
        }).ToArray();
    }

    public static Vector2[] Supports(StageShape shape, float radius)
    {
        float inner = Math.Max(0, radius - 1.5f);
        var result = new List<Vector2>();
        int spans = Math.Max(1, (int)Math.Ceiling(2 * inner / 25f));
        if (shape == StageShape.Square)
        {
            for (int x = 0; x <= spans; x++) for (int z = 0; z <= spans; z++)
                result.Add(new(-inner + 2 * inner * x / spans, -inner + 2 * inner * z / spans));
        }
        else
        {
            int count = Math.Max(4, (int)Math.Ceiling(2 * Math.PI * inner / 25f));
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2 * MathF.PI / count;
                result.Add(new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * inner);
            }
            for (int x = 1; x < spans; x++) for (int z = 1; z < spans; z++)
            {
                var p = new Vector2(-inner + 2 * inner * x / spans, -inner + 2 * inner * z / spans);
                if (p.Length() < inner - 5) result.Add(p);
            }
        }
        return result.ToArray();
    }
}
