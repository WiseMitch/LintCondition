using System.Numerics;
using Raylib_cs;
namespace LintCondition;

/// <summary>Turns primitives into one baked mesh. Vertex alpha 0 marks a glowing surface for the shader.</summary>
public class MeshBuilder
{
    readonly List<Vector3> v = new(), n = new(); readonly List<Color> c = new();
    static Color Col(uint k, bool glow) => new((byte)(k >> 24), (byte)(k >> 16), (byte)(k >> 8), glow ? (byte)0 : (byte)255);

    void Tri(Vector3 a, Vector3 b, Vector3 d, Vector3 na, Vector3 nb, Vector3 nd, Color k, in Matrix4x4 m)
    {
        if (Vector3.Dot(Vector3.Cross(b - a, d - a), na + nb + nd) < 0) { (b, d) = (d, b); (nb, nd) = (nd, nb); }
        foreach (var (p, q) in new[] { (a, na), (b, nb), (d, nd) })
        { v.Add(Vector3.Transform(p, m)); n.Add(Vector3.Normalize(Vector3.TransformNormal(q, m))); c.Add(k); }
    }
    void Quad(Vector3 a, Vector3 b, Vector3 d, Vector3 e, Vector3 na, Vector3 nb, Vector3 nd, Vector3 ne, Color k, in Matrix4x4 m)
    { Tri(a, b, d, na, nb, nd, k, m); Tri(a, d, e, na, nd, ne, k, m); }

    static Matrix4x4 Rot(Vector3 deg) => Matrix4x4.CreateRotationX(deg.X * MathF.PI / 180) * Matrix4x4.CreateRotationY(deg.Y * MathF.PI / 180) * Matrix4x4.CreateRotationZ(deg.Z * MathF.PI / 180);

    public MeshBuilder Add(IEnumerable<Prim> ps) { foreach (var p in ps) Add(p); return this; }
    public MeshBuilder Add(Prim p)
    {
        var k = Col(p.Color, p.Glow); var m = Rot(p.Rot) * Matrix4x4.CreateTranslation(p.C);
        switch (p.Kind)
        {
            case Shape.Box: Box(p.S / 2, k, m); break;
            case Shape.Cylinder: Cyl(p.S.X / 2, p.S.X / 2 * p.Taper, p.S.Y, k, m); break;
            case Shape.Sphere: Sphere(p.S / 2, k, m); break;
            default: Torus(p.S.X / 2, p.S.Y / 2, k, m); break;
        }
        return this;
    }

    void Box(Vector3 h, Color k, in Matrix4x4 m)
    {
        float min = MathF.Min(h.X, MathF.Min(h.Y, h.Z)), b = MathF.Min(.07f, min * .35f);
        if (b < .02f) b = 0;
        Vector3 P(int sx, int sy, int sz, int axis) => new(sx * (axis == 0 ? h.X : h.X - b), sy * (axis == 1 ? h.Y : h.Y - b), sz * (axis == 2 ? h.Z : h.Z - b));
        var ax = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        for (int a = 0; a < 3; a++) for (int s = -1; s <= 1; s += 2)
        {
            Vector3 Q(int u, int w) => a == 0 ? P(s, u, w, 0) : a == 1 ? P(u, s, w, 1) : P(u, w, s, 2);
            var nn = ax[a] * s; Quad(Q(-1, -1), Q(1, -1), Q(1, 1), Q(-1, 1), nn, nn, nn, nn, k, m);
        }
        if (b == 0) return;
        for (int s = -1; s <= 1; s += 2) for (int t = -1; t <= 1; t += 2)
        {
            Vector3 nz = new(s, t, 0), nx = new(0, s, t), ny = new(s, 0, t);
            Quad(P(s, t, -1, 0), P(s, t, 1, 0), P(s, t, 1, 1), P(s, t, -1, 1), nz, nz, nz, nz, k, m);
            Quad(P(-1, s, t, 1), P(1, s, t, 1), P(1, s, t, 2), P(-1, s, t, 2), nx, nx, nx, nx, k, m);
            Quad(P(s, -1, t, 0), P(s, 1, t, 0), P(s, 1, t, 2), P(s, -1, t, 2), ny, ny, ny, ny, k, m);
            for (int u = -1; u <= 1; u += 2) { var q = new Vector3(s, t, u); Tri(P(s, t, u, 0), P(s, t, u, 1), P(s, t, u, 2), q, q, q, k, m); }
        }
    }
    void Cyl(float r0, float r1, float h, Color k, in Matrix4x4 m)
    {
        const int N = 20; float slope = (r0 - r1) / h;
        for (int i = 0; i < N; i++)
        {
            float a = i * MathF.Tau / N, b = (i + 1) * MathF.Tau / N;
            Vector3 A = new(MathF.Cos(a), 0, MathF.Sin(a)), B = new(MathF.Cos(b), 0, MathF.Sin(b)), up = Vector3.UnitY * h / 2;
            var na = A + Vector3.UnitY * slope; var nb = B + Vector3.UnitY * slope;
            Quad(A * r0 - up, B * r0 - up, B * r1 + up, A * r1 + up, na, nb, nb, na, k, m);
            var u = Vector3.UnitY; Tri(up, A * r1 + up, B * r1 + up, u, u, u, k, m); Tri(-up, A * r0 - up, B * r0 - up, -u, -u, -u, k, m);
        }
    }
    void Sphere(Vector3 r, Color k, in Matrix4x4 m)
    {
        const int N = 18, M = 12;
        Vector3 D(int i, int j) { float a = i * MathF.Tau / N, b = j * MathF.PI / M; return new(MathF.Sin(b) * MathF.Cos(a), MathF.Cos(b), MathF.Sin(b) * MathF.Sin(a)); }
        for (int i = 0; i < N; i++) for (int j = 0; j < M; j++)
        { Vector3 a = D(i, j), b = D(i + 1, j), d = D(i + 1, j + 1), e = D(i, j + 1); Quad(a * r, b * r, d * r, e * r, a / r, b / r, d / r, e / r, k, m); }
    }
    void Torus(float R, float r, Color k, in Matrix4x4 m)
    {
        const int N = 22, M = 8;
        (Vector3, Vector3) D(int i, int j)
        {
            float a = i * MathF.Tau / N, b = j * MathF.Tau / M; var o = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            var q = o * MathF.Cos(b) + Vector3.UnitY * MathF.Sin(b); return (o * R + q * r, q);
        }
        for (int i = 0; i < N; i++) for (int j = 0; j < M; j++)
        { var a = D(i, j); var b = D(i + 1, j); var d = D(i + 1, j + 1); var e = D(i, j + 1); Quad(a.Item1, b.Item1, d.Item1, e.Item1, a.Item2, b.Item2, d.Item2, e.Item2, k, m); }
    }

    /// <summary>A ball covered in soft tufts.</summary>
    public MeshBuilder Fluff(float r, int tufts, uint root, uint tip, int seed)
    {
        var rng = new Random(seed); var id = Matrix4x4.Identity; Sphere(new(r * .93f), Col(root, false), id);
        for (int i = 0; i < tufts; i++)
        {
            float y = 1 - 2 * (i + .5f) / tufts, q = MathF.Sqrt(1 - y * y), a = i * 2.39996f;
            var d = new Vector3(MathF.Cos(a) * q, y, MathF.Sin(a) * q);
            var j = new Vector3(rng.NextSingle() - .5f, rng.NextSingle() - .35f, rng.NextSingle() - .5f);
            var top = d * r * (1.14f + rng.NextSingle() * .16f) + j * r * .35f;
            var s = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) > .9f ? Vector3.UnitX : Vector3.UnitY)); var t = Vector3.Cross(d, s);
            float w = r * .22f; var kc = Col(i % 3 == 0 ? tip : root, false);
            for (int e = 0; e < 4; e++)
            {
                float a0 = e * MathF.PI / 2, a1 = a0 + MathF.PI / 2; Vector3 o0 = s * MathF.Cos(a0) + t * MathF.Sin(a0), o1 = s * MathF.Cos(a1) + t * MathF.Sin(a1);
                // Normals stay close to the ball's own so the coat shades softly.
                Tri(d * r * .88f + o0 * w, d * r * .88f + o1 * w, top, d + o0 * .35f, d + o1 * .35f, d, kc, id);
            }
        }
        return this;
    }

    public unsafe Mesh Build()
    {
        var mesh = new Mesh(v.Count, v.Count / 3);
        mesh.AllocVertices(); mesh.AllocNormals(); mesh.AllocColors();
        v.ToArray().CopyTo(new Span<Vector3>(mesh.Vertices, v.Count));
        n.ToArray().CopyTo(new Span<Vector3>(mesh.Normals, n.Count));
        c.ToArray().CopyTo(new Span<Color>(mesh.Colors, c.Count));
        Raylib.UploadMesh(ref mesh, false); return mesh;
    }
}
