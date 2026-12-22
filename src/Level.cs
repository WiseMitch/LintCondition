using System.Numerics;
namespace LintCondition;

public struct Box
{
    public Vector3 Min, Max;
    public Box(Vector3 min, Vector3 max) { Min = min; Max = max; }
    public bool Overlaps(in Box o) =>
        Min.X < o.Max.X && Max.X > o.Min.X && Min.Y < o.Max.Y && Max.Y > o.Min.Y && Min.Z < o.Max.Z && Max.Z > o.Min.Z;
}

public enum Surface { Hard, Soft, Piano }
public class Solid { public Box B; public Surface S; }

public enum Shape { Box, Cylinder, Sphere, Torus }

/// <summary>A coloured building block. The simulation only describes them; the renderer bakes them into meshes.</summary>
public struct Prim
{
    public Shape Kind; public Vector3 C, S; public uint Color; public bool Glow, Glass; public Vector3 Rot; public float Taper;
    public Prim(Shape k, Vector3 c, Vector3 s, uint color, bool glow = false, bool glass = false, Vector3 rot = default, float taper = 1)
    { Kind = k; C = c; S = s; Color = color; Glow = glow; Glass = glass; Rot = rot; Taper = taper; }
}

public struct Lamp { public Vector3 Pos; public Vector3 Color; public float Radius; }

/// <summary>One randomly furnished shop floor: collision, scenery, loot spots and the vacuum's nav grid.</summary>
public class Level
{
    public const float Cell = 10f, Margin = 1.5f, WallH = 15f;
    public readonly float W, D;
    public readonly int Nx, Nz;
    public readonly List<Solid> Solids = new();
    public readonly List<Prim> Prims = new();
    public readonly List<Lamp> Lamps = new();
    public readonly List<Vector3> Spots = new();
    public readonly List<(float x0, float z0, float x1, float z1)> Rugs = new();
    public Vector3 Vent, Dock;
    readonly Random rng;
    readonly List<Solid>[,] buckets;
    const float Bk = 4f;
    public readonly bool[,] Blocked; public readonly int Gw, Gd;
    public const float NavRadius = 1.2f;

    static readonly uint[] Woods = { 0x7A4A2BFF, 0x8E5A34FF, 0x643A24FF, 0x9A6B40FF };
    static readonly uint[] Cloths = { 0x9C3F4AFF, 0x3F6E72FF, 0x6B4C86FF, 0xB07A35FF, 0x4F7047FF };

    public Level(int seed, int night)
    {
        rng = new Random(seed);
        Nx = Math.Min(6, 3 + (night + 1) / 2); Nz = Math.Min(4, 3 + night / 4);
        W = Nx * Cell + Margin * 2; D = Nz * Cell + Margin * 2;
        BuildShell();
        BuildFurniture();
        buckets = new List<Solid>[(int)(W / Bk) + 3, (int)(D / Bk) + 3];
        for (int i = 0; i < buckets.GetLength(0); i++) for (int j = 0; j < buckets.GetLength(1); j++) buckets[i, j] = new();
        foreach (var s in Solids)
        {
            BRange(s.B, out int a, out int b, out int c, out int d);
            for (int i = a; i <= b; i++) for (int j = c; j <= d; j++) buckets[i, j].Add(s);
        }
        Gw = (int)W; Gd = (int)D; Blocked = new bool[Gw, Gd];
        for (int x = 0; x < Gw; x++) for (int z = 0; z < Gd; z++)
        {
            var p = new Vector3(x + .5f, 0, z + .5f);
            var b = new Box(p + new Vector3(-NavRadius, .12f, -NavRadius), p + new Vector3(NavRadius, 1f, NavRadius));
            Blocked[x, z] = Any(b) || Vector2.Distance(new(p.X, p.Z), new(Vent.X, Vent.Z)) < 2.9f;
        }
        Dock = NearestFree(new Vector3(W - 2.2f, 0, Vent.Z > D / 2 ? 2.2f : D - 2.2f));
    }

    float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
    T Pick<T>(T[] a) => a[rng.Next(a.Length)];
    static uint Shade(uint c, float k)
    {
        uint F(int s) => (uint)Math.Clamp(((c >> s) & 255) * k, 0, 255) << s;
        return F(24) | F(16) | F(8) | (c & 255);
    }

    void Block(Vector3 min, Vector3 max, uint col, Surface s = Surface.Hard, bool visible = true, bool glass = false)
    {
        Solids.Add(new Solid { B = new Box(min, max), S = s });
        if (visible) Prims.Add(new Prim(Shape.Box, (min + max) / 2, max - min, col, false, glass));
    }
    void Vis(Shape k, Vector3 c, Vector3 s, uint col, bool glow = false, float taper = 1, Vector3 rot = default) =>
        Prims.Add(new Prim(k, c, s, col, glow, false, rot, taper));

    void BuildShell()
    {
        // Floorboards run along X in staggered lengths.
        for (float z = 0; z < D; z += 1.5f)
        {
            float x = -R(0, 6);
            while (x < W)
            {
                float len = R(6, 11), a = Math.Max(0, x), b = Math.Min(W, x + len), z1 = Math.Min(D, z + 1.47f);
                if (b > a + .1f) Vis(Shape.Box, new((a + b) / 2, -.15f, (z + z1) / 2), new(b - a - .04f, .3f, z1 - z), Shade(0x6E4B35FF, R(.82f, 1.12f)));
                x += len;
            }
        }
        Block(new(-5, -2, -5), new(W + 5, 0, D + 5), 0, visible: false);
        Block(new(-1, 0, -1), new(0, 40, D + 1), 0, visible: false);
        Block(new(W, 0, -1), new(W + 1, 40, D + 1), 0, visible: false);
        Block(new(-1, 0, -1), new(W + 1, 40, 0), 0, visible: false);
        Block(new(-1, 0, D), new(W + 1, 40, D + 1), 0, visible: false);

        const uint paper = 0x3E5A5EFF, stripe = 0x476669FF, panel = 0x4B3328FF, trim = 0xA07B4AFF;
        void Wall(bool alongX, float at, float outward, float len)
        {
            void V(float along, float y, float off, float sa, float sy, float th, uint c, bool glow = false)
            {
                float o = at - outward * off;
                Vis(Shape.Box, alongX ? new(along, y, o) : new(o, y, along), alongX ? new(sa, sy, th) : new(th, sy, sa), c, glow);
            }
            V(len / 2, WallH / 2, -.3f, len, WallH, .6f, paper);
            for (float a = 1; a < len; a += 2) V(a, 9, 0, .9f, 12, .04f, stripe);
            V(len / 2, 1.6f, 0, len, 3.2f, .1f, panel);
            for (float a = 1.5f; a < len; a += 3) V(a, 1.7f, .04f, 2.2f, 2, .06f, Shade(panel, 1.25f));
            V(len / 2, 3.3f, .04f, len, .22f, .2f, trim);
            V(len / 2, .2f, .04f, len, .4f, .2f, Shade(panel, .7f));
            for (float a = 6.5f; a < len - 3; a += 10)
            {
                if (rng.Next(3) > 0)
                {   // moonlit window
                    V(a, 9.3f, .02f, 4.6f, 6.4f, .16f, 0xC9B08AFF);
                    for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j++)
                        V(a + i * 1.05f, 9.3f + j * 2, .08f, 1.95f, 1.8f, .1f, 0x5F86B8FF, true);
                }
                else
                {   // small abstract painting: stacked colour bands
                    V(a, 8.5f, .04f, 3.4f, 2.8f, .2f, 0xB98B3EFF);
                    uint c = Pick(Cloths);
                    for (int i = 0; i < 3; i++) V(a, 7.7f + i * .8f, .12f, 2.9f, .78f, .1f, Shade(c, .7f + i * .4f));
                }
            }
        }
        Wall(true, 0, -1, W); Wall(true, D, 1, W); Wall(false, 0, -1, D); Wall(false, W, 1, D);

        int vz = rng.Next(1, Nz);
        Vent = new(1.9f, 0, Margin + vz * Cell);
        Vis(Shape.Box, Vent + new Vector3(0, .03f, 0), new(3, .1f, 3), 0x2B2F33FF);
        for (int i = -3; i <= 3; i++) Vis(Shape.Box, Vent + new Vector3(i * .4f, .1f, 0), new(.12f, .1f, 2.6f), 0x8FF0C0FF, true);
        Lamps.Add(new Lamp { Pos = Vent + new Vector3(0, 1.4f, 0), Color = new(.25f, .9f, .6f), Radius = 8 });
    }

    void BuildFurniture()
    {
        int divider = Nx >= 5 ? rng.Next(2, Nx - 1) : -1;
        if (divider > 0)
        {
            float x = Margin + divider * Cell, z = 0;
            for (int k = 1; k <= Nz; k++)
            {
                float end = k == Nz ? D : Margin + k * Cell - 2.7f;
                Block(new(x - .25f, 0, z), new(x + .25f, 12, end), 0x3E5A5EFF);
                Vis(Shape.Box, new(x, .2f, (z + end) / 2), new(.7f, .4f, end - z), 0x35241CFF);
                Vis(Shape.Box, new(x, 12.1f, (z + end) / 2), new(.8f, .3f, end - z), 0xA07B4AFF);
                z = Margin + k * Cell + 2.7f;
            }
        }
        // Every kind of furniture shows up before repeats are allowed.
        var bag = new List<int>(); int lampsLeft = 8;
        for (int i = 0; i < Nx; i++) for (int j = 0; j < Nz; j++)
        {
            if (bag.Count == 0) { bag.AddRange(new[] { 0, 0, 1, 1, 2, 3, 4, 5, 6 }); }
            int bi = rng.Next(bag.Count), kind = bag[bi]; bag.RemoveAt(bi);
            var c = new Vector3(Margin + (i + .5f) * Cell + R(-.3f, .3f), 0, Margin + (j + .5f) * Cell + R(-.3f, .3f));
            bool turn = rng.Next(2) == 0;
            bool lamp = lampsLeft > 0 && (i + j) % 2 == 0;
            switch (kind)
            {
                case 0: Table(c, turn, lamp); break;
                case 1: Bookcase(c, turn); break;
                case 2: Clock(c); break;
                case 3: Armchair(c, turn, lamp); break;
                case 4: Crates(c); break;
                case 5: Cabinet(c, turn); break;
                default: Piano(c, turn, lamp); break;
            }
            if (lamp) lampsLeft--;
            if (rng.Next(3) == 0)
            {
                float rx = Margin + i * Cell + 5 + R(-1, 1), rz = Margin + j * Cell;
                if (rz < 3) rz = 3; uint col = Pick(Cloths);
                float hx = R(2.5f, 3.6f), hz = R(1.6f, 2.2f);
                Rugs.Add((rx - hx, rz - hz, rx + hx, rz + hz));
                Vis(Shape.Box, new(rx, .02f, rz), new(hx * 2, .08f, hz * 2), Shade(col, .75f));
                Vis(Shape.Box, new(rx, .05f, rz), new(hx * 2 - .5f, .08f, hz * 2 - .5f), 0xD8B878FF);
                Vis(Shape.Box, new(rx, .08f, rz), new(hx * 2 - .8f, .08f, hz * 2 - .8f), col);
            }
        }
    }

    // Local (x,z) offsets are swapped when a piece is turned a quarter turn.
    static Vector3 L(Vector3 c, bool t, float x, float y, float z) => c + (t ? new Vector3(z, y, x) : new Vector3(x, y, z));
    void LB(Vector3 c, bool t, float x0, float y0, float z0, float x1, float y1, float z1, uint col, Surface s = Surface.Hard, bool glass = false) =>
        Block(L(c, t, x0, y0, z0), L(c, t, x1, y1, z1), col, s, true, glass);
    void Spot(Vector3 c, bool t, float x, float y, float z) => Spots.Add(L(c, t, x, y + .05f, z));

    void TableLamp(Vector3 p)
    {
        Block(p + new Vector3(-.3f, 0, -.3f), p + new Vector3(.3f, 1.3f, .3f), 0, visible: false);
        Vis(Shape.Cylinder, p + new Vector3(0, .1f, 0), new(.9f, .2f, .9f), 0xB98B3EFF);
        Vis(Shape.Cylinder, p + new Vector3(0, .8f, 0), new(.2f, 1.4f, .2f), 0xB98B3EFF);
        Vis(Shape.Cylinder, p + new Vector3(0, 1.9f, 0), new(1.8f, 1.1f, 1.8f), 0xFFC97AFF, true, .55f);
        Lamps.Add(new Lamp { Pos = p + new Vector3(0, 2.2f, 0), Color = new(1.25f, .78f, .38f), Radius = 15 });
    }

    void Table(Vector3 c, bool t, bool lamp)
    {
        uint w = Pick(Woods); float h = R(4.6f, 6.2f), a = 2.7f, b = R(1.8f, 2.4f);
        LB(c, t, -a, h - .45f, -b, a, h, b, w);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2)
            LB(c, t, i < 0 ? -a : a - .55f, 0, j < 0 ? -b : b - .55f, i < 0 ? -a + .55f : a, h - .45f, j < 0 ? -b + .55f : b, Shade(w, .8f));
        // cloth runner, purely visual
        Prims.Add(new Prim(Shape.Box, L(c, t, 0, h + .01f, 0), t ? new(b * 2 + .06f, .06f, 1.8f) : new(1.8f, .06f, b * 2 + .06f), Pick(Cloths)));
        if (lamp) TableLamp(L(c, t, 0, h, 0));
        Spot(c, t, -1.8f, h, -.8f); Spot(c, t, 1.8f, h, .8f); if (!lamp) Spot(c, t, 0, h, 0);
        if (rng.Next(2) == 0) { float s = 1.5f; LB(c, t, -s / 2, 0, -s / 2, s / 2, s, s / 2, 0xA9844FFF); Spot(c, t, 0, s, 0); }
    }

    void Bookcase(Vector3 c, bool t)
    {
        uint w = Pick(Woods); const float a = 2.7f, z0 = -1.1f, z1 = 1.1f, bay = 3f;
        LB(c, t, -a, 0, z0, a, 9.6f, z0 + .2f, Shade(w, .65f));
        LB(c, t, -a, 0, z0 + .2f, -a + .35f, 9.6f, z1, w); LB(c, t, a - .35f, 0, z0 + .2f, a, 9.6f, z1, w);
        for (int s = 0; s < 4; s++)
        {
            float y = .3f + s * bay;
            LB(c, t, -a + .35f, y - .3f, z0 + .2f, a - .35f, y, z1, Shade(w, 1.1f));
            if (s == 3) break;
            // books fill one side, loot sits on the other
            int side = rng.Next(2) == 0 ? -1 : 1; float x = (a - .4f) * side, room = R(1.7f, 2.7f), h = 0, start = x;
            while (room > 0)
            {
                float th = R(.22f, .45f), bh = R(1.6f, 2.4f); h = Math.Max(h, bh);
                float nx = x - side * th;
                Vis(Shape.Box, L(c, t, (x + nx) / 2, y + bh / 2, z0 + 1f), t ? new(1.4f, bh, th - .03f) : new(th - .03f, bh, 1.4f), Shade(Pick(Cloths), R(.7f, 1.2f)));
                x = nx; room -= th;
            }
            Solids.Add(new Solid { B = new Box(L(c, t, Math.Min(start, x), y, z0 + .2f), L(c, t, Math.Max(start, x), y + h, z0 + 1.7f)) });
            Spot(c, t, -side * 1.4f, y, .2f);
        }
        Spot(c, t, R(-1.5f, 1.5f), 9.6f, 0);
    }

    void Clock(Vector3 c)
    {
        uint w = Pick(Woods);
        LB(c, false, -1.3f, 0, -1, 1.3f, 1.6f, 1, w);
        LB(c, false, -1.3f, 1.6f, -1, 1.3f, 7, .8f, Shade(w, .85f)); // sides stay flush so they can be climbed
        LB(c, false, -1.3f, 7, -1, 1.3f, 9.6f, 1, w);
        Vis(Shape.Cylinder, c + new Vector3(0, 8.3f, 1.02f), new(2, .1f, 2), 0xF5E6C0FF, true, 1, new(90, 0, 0));
        Vis(Shape.Box, c + new Vector3(0, 8.65f, 1.1f), new(.1f, .75f, .05f), 0x20180FFF);
        Vis(Shape.Box, c + new Vector3(.25f, 8.3f, 1.1f), new(.55f, .1f, .05f), 0x20180FFF);
        Vis(Shape.Box, c + new Vector3(0, 4.3f, .8f), new(1.3f, 4, .06f), 0x20180FFF);
        Vis(Shape.Cylinder, c + new Vector3(0, 3.1f, .86f), new(.8f, .08f, .8f), 0xE0B050FF, false, 1, new(90, 0, 0));
        Vis(Shape.Box, c + new Vector3(0, 4.6f, .86f), new(.08f, 2.6f, .05f), 0xE0B050FF);
        Block(c + new Vector3(1.3f, 0, -1), c + new Vector3(2.7f, 3, 1), 0xA9844FFF);
        Block(c + new Vector3(-2.7f, 0, -.8f), c + new Vector3(-1.3f, 1.6f, .8f), 0x8A6A3FFF);
        Spot(c, false, 2, 3, 0); Spot(c, false, -2, 1.6f, 0); Spot(c, false, 0, 9.6f, 0);
    }

    void Armchair(Vector3 c, bool t, bool lamp)
    {
        uint f = Pick(Cloths);
        LB(c, t, -2.4f, .5f, -2.2f, 2.4f, 2.6f, 2.2f, f, Surface.Soft);
        LB(c, t, -2.4f, 2.6f, -2.2f, 2.4f, 7, -1.1f, Shade(f, 1.1f), Surface.Soft);
        LB(c, t, -2.4f, 2.6f, -1.1f, -1.6f, 4.2f, 2.2f, Shade(f, 1.15f), Surface.Soft);
        LB(c, t, 1.6f, 2.6f, -1.1f, 2.4f, 4.2f, 2.2f, Shade(f, 1.15f), Surface.Soft);
        LB(c, t, -1.55f, 2.6f, -1.05f, 1.55f, 3.1f, 2.1f, Shade(f, 1.3f), Surface.Soft);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) LB(c, t, i * 2 - .25f, 0, j * 1.8f - .25f, i * 2 + .25f, .5f, j * 1.8f + .25f, 0x3A261AFF);
        Spot(c, t, .3f, 3.1f, .6f); Spot(c, t, -.8f, 7, -1.65f);
        if (lamp) Lamps.Add(new Lamp { Pos = L(c, t, 0, 8.5f, 0), Color = new(.8f, .5f, .3f), Radius = 13 });
    }

    void Crates(Vector3 c)
    {
        void Crate(float x, float y, float z, float s)
        {
            uint col = Shade(0xB08A55FF, R(.8f, 1.05f));
            Block(c + new Vector3(x - s / 2, y, z - s / 2), c + new Vector3(x + s / 2, y + s, z + s / 2), col);
            for (int k = 0; k < 2; k++)
            {
                float yy = y + (k == 0 ? .2f : s - .2f);
                Vis(Shape.Box, c + new Vector3(x, yy, z), new(s + .1f, .34f, s + .1f), Shade(col, .72f));
            }
        }
        Crate(-1.3f, 0, -1.2f, 2.6f); Crate(1.35f, 0, -1.1f, 2.4f); Crate(-1.2f, 0, 1.4f, 2f);
        Crate(-1.1f, 2.6f, -1.2f, 2.2f);
        Spot(c, false, 1.4f, 2.4f, -1.1f); Spot(c, false, -1.2f, 2, 1.5f); Spot(c, false, -1.1f, 4.8f, -1.2f);
    }

    void Cabinet(Vector3 c, bool t)
    {
        uint w = Pick(Woods);
        LB(c, t, -2.7f, 0, -1.3f, 2.7f, 3, 1.3f, w);
        Prims.Add(new Prim(Shape.Box, L(c, t, 0, 3.02f, 0), t ? new(2.3f, .06f, 5.1f) : new(5.1f, .06f, 2.3f), 0x7B2F45FF));
        // glass case, open along the front
        LB(c, t, -2.7f, 3, -1.3f, 2.7f, 5.4f, -1.2f, 0x9FD0E0FF, glass: true);
        LB(c, t, -2.7f, 3, -1.2f, -2.6f, 5.4f, 1.3f, 0x9FD0E0FF, glass: true);
        LB(c, t, 2.6f, 3, -1.2f, 2.7f, 5.4f, 1.3f, 0x9FD0E0FF, glass: true);
        LB(c, t, -2.7f, 5.4f, -1.3f, 2.7f, 5.6f, 1.3f, 0xB98B3EFF);
        Lamps.Add(new Lamp { Pos = L(c, t, 0, 4.9f, 0), Color = new(.7f, .7f, .55f), Radius = 7 });
        Spot(c, t, -1.7f, 3, -.2f); Spot(c, t, 0, 3, -.2f); Spot(c, t, 1.7f, 3, -.2f);
    }

    void Piano(Vector3 c, bool t, bool lamp)
    {
        const uint w = 0x2E2230FF;
        LB(c, t, -2.7f, 0, -1.6f, 2.7f, 6.4f, 0, w);
        LB(c, t, -2.7f, 2.6f, 0, 2.7f, 3.2f, 1.6f, w, Surface.Piano);
        LB(c, t, -2.7f, 0, 1.1f, -2.2f, 2.6f, 1.6f, w); LB(c, t, 2.2f, 0, 1.1f, 2.7f, 2.6f, 1.6f, w);
        for (int i = 0; i < 14; i++)
        {
            float x = -2.45f + i * .377f;
            Prims.Add(new Prim(Shape.Box, L(c, t, x, 3.22f, .85f), t ? new(1.3f, .1f, .35f) : new(.35f, .1f, 1.3f), 0xEFE8D8FF));
            if (i % 7 is not (2 or 6)) Prims.Add(new Prim(Shape.Box, L(c, t, x + .19f, 3.3f, .55f), t ? new(.7f, .12f, .18f) : new(.18f, .12f, .7f), 0x18141AFF));
        }
        if (lamp) TableLamp(L(c, t, 1.9f, 6.4f, -.8f));
        Spot(c, t, -1.6f, 6.4f, -.8f); Spot(c, t, .3f, 6.4f, -.8f); Spot(c, t, 1.2f, 3.2f, .8f);
    }

    // ---- queries -------------------------------------------------------------------------
    void BRange(in Box b, out int x0, out int x1, out int z0, out int z1)
    {
        int I(float v, int n) => Math.Clamp((int)MathF.Floor(v / Bk) + 1, 0, n - 1);
        x0 = I(b.Min.X, buckets.GetLength(0)); x1 = I(b.Max.X, buckets.GetLength(0));
        z0 = I(b.Min.Z, buckets.GetLength(1)); z1 = I(b.Max.Z, buckets.GetLength(1));
    }

    public Solid? Hit(in Box b)
    {
        BRange(b, out int x0, out int x1, out int z0, out int z1);
        Solid? best = null;
        for (int i = x0; i <= x1; i++) for (int j = z0; j <= z1; j++)
            foreach (var s in buckets[i, j]) if (b.Overlaps(s.B) && (best == null || s.B.Max.Y > best.B.Max.Y)) best = s;
        return best;
    }
    public bool Any(in Box b) => Hit(b) != null;

    /// <summary>Distance to the first solid along the ray, or max.</summary>
    public float Ray(Vector3 o, Vector3 dir, float max)
    {
        float best = max;
        foreach (var s in Solids)
        {
            float t0 = 0, t1 = best; bool ok = true;
            for (int a = 0; a < 3 && ok; a++)
            {
                float d = dir[a], lo = s.B.Min[a] - o[a], hi = s.B.Max[a] - o[a];
                if (MathF.Abs(d) < 1e-6f) { ok = lo <= 0 && hi >= 0; continue; }
                float u = lo / d, v = hi / d; if (u > v) (u, v) = (v, u);
                t0 = MathF.Max(t0, u); t1 = MathF.Min(t1, v); ok = t0 <= t1;
            }
            if (ok && t0 < best) best = t0;
        }
        return best;
    }
    public bool Sees(Vector3 a, Vector3 b) { var d = b - a; float l = d.Length(); return l < .01f || Ray(a, d / l, l) >= l - .02f; }
    public bool OnRug(Vector3 p) { foreach (var r in Rugs) if (p.X > r.x0 && p.X < r.x1 && p.Z > r.z0 && p.Z < r.z1) return p.Y < .3f; return false; }

    // ---- navigation ----------------------------------------------------------------------
    public bool Free(int x, int z) => x >= 0 && z >= 0 && x < Gw && z < Gd && !Blocked[x, z];
    public Vector3 NearestFree(Vector3 p)
    {
        float best = 1e9f; Vector3 r = p;
        for (int x = 0; x < Gw; x++) for (int z = 0; z < Gd; z++) if (!Blocked[x, z])
        {
            float d = (x + .5f - p.X) * (x + .5f - p.X) + (z + .5f - p.Z) * (z + .5f - p.Z);
            if (d < best) { best = d; r = new(x + .5f, 0, z + .5f); }
        }
        return r;
    }

    public List<Vector3> Path(Vector3 from, Vector3 to)
    {
        var s = NearestFree(from); var g = NearestFree(to);
        int si = (int)s.X + (int)s.Z * Gw, gi = (int)g.X + (int)g.Z * Gw, n = Gw * Gd;
        var cost = new float[n]; Array.Fill(cost, 1e9f); var prev = new int[n]; Array.Fill(prev, -1);
        var q = new PriorityQueue<int, float>(); cost[si] = 0; q.Enqueue(si, 0);
        while (q.TryDequeue(out int c, out _) && c != gi)
        {
            int cx = c % Gw, cz = c / Gw;
            for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++)
            {
                if ((dx | dz) == 0 || !Free(cx + dx, cz + dz) || !Free(cx + dx, cz) || !Free(cx, cz + dz)) continue;
                int m = cx + dx + (cz + dz) * Gw; float nc = cost[c] + (dx != 0 && dz != 0 ? 1.414f : 1);
                if (nc >= cost[m]) continue;
                cost[m] = nc; prev[m] = c; q.Enqueue(m, nc + Vector2.Distance(new(cx + dx, cz + dz), new(gi % Gw, gi / Gw)));
            }
        }
        var path = new List<Vector3>(); if (gi != si && prev[gi] < 0) return path;
        for (int c = gi; c >= 0; c = prev[c]) path.Add(new(c % Gw + .5f, 0, c / Gw + .5f));
        path.Reverse(); return path;
    }
}
