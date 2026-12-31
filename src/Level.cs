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
public class Solid { public Box B; public Surface S; public bool Glass; internal int Mark; }

public enum Shape { Box, Cylinder, Sphere, Torus }

/// <summary>A coloured building block. The simulation only describes them; the renderer bakes them into meshes.</summary>
public struct Prim
{
    public Shape Kind; public Vector3 C, S; public uint Color; public bool Glow, Glass; public Vector3 Rot; public float Taper;
    public Prim(Shape k, Vector3 c, Vector3 s, uint color, bool glow = false, bool glass = false, Vector3 rot = default, float taper = 1)
    { Kind = k; C = c; S = s; Color = color; Glow = glow; Glass = glass; Rot = rot; Taper = taper; }
}

public struct Lamp { public Vector3 Pos; public Vector3 Color; public float Radius; }

public enum Piece
{
    Table, Bookcase, Clock, Armchair, Sofa, Crates, Cabinet, Piano, Fireplace, Bed, Wardrobe, Chair, Plant, FloorLamp, Billiard, Dining, LowTable, Nightstand,
    // kitchen and bathroom
    Range, Counter, Worktop, Sink, Fridge, Dresser, Bathtub, Toilet, Basin,
    // the museum vault
    Lockers, Safe, Bullion,
    // Santa's workshop
    Workbench, ToyShelf, Presents, Tree, Sack, RockingHorse,
    // museum exhibits
    Plinth, Statue, Armour, Sarcophagus, Skeleton, Bench,
    // cellars and attics
    WineRack, Trunk,
}
/// <summary>The buildings there are to rob.</summary>
public enum Site : byte { House, Museum, Workshop }

/// <summary>What goes in the middle of a room.</summary>
public enum Centre { None, Lounge, Dining, Desk, Billiard, Display, Crates, Table, Plinths, Statue, Dinosaur, Sarcophagus, Benches, Bullion, Tree, Presents }

/// <summary>How a room is decorated and furnished: a feature piece on its best wall, pieces along the walls, a centre grouping and corner pieces.</summary>
/// <param name="Tiles">A tiled floor (kitchen and bathroom) instead of floorboards; Floor is the darker tile.</param>
/// <param name="Musts">Pieces every such room has, put along the walls first.</param>
public record Theme(string Name, uint Paper, uint Stripe, uint Panel, uint Trim, uint Floor, Piece? Feature, Piece[] Wall, Centre Centre, Piece[] Corner, bool Tiles = false, Piece[]? Musts = null);

public class Room
{
    public string Name = ""; public Theme T = null!; public int Col, Row; public bool Front;
    /// <summary>Which storey it's on (an index into Level.Storeys) and the height of its floor.</summary>
    public int Floor; public float Y;
    /// <summary>On the lowest or the highest storey: nothing below or above to share the height with.</summary>
    public bool Bottom = true, Top = true;
    /// <summary>A flight of stairs stands in it (going up from here, or arriving from below).</summary>
    public bool Stair;
    /// <summary>Inner wall faces.</summary>
    public float X0, Z0, X1, Z1;
    public int[] Xi = Array.Empty<int>(), Zi = Array.Empty<int>();
    public bool Contains(Vector3 p, float slack = 0) => p.X > X0 - slack && p.X < X1 + slack && p.Z > Z0 - slack && p.Z < Z1 + slack
        && (Bottom || p.Y > Y - 1.5f) && (Top || p.Y < Y + Level.StoreyH - 1.5f);
    public Vector3 Centre => new((X0 + X1) / 2, Y, (Z0 + Z1) / 2);
}

/// <summary>The storeys a building can have. The main floor (with the ways in and the vent) is always there.</summary>
public enum Tier : byte { Basement, Main, Upstairs, Attic }

/// <summary>A straight flight of stairs between one storey (Lower) and the next (Upper), standing in the middle of a room.
/// It runs along X (or Z) between Lo and Hi, centred across on C, and climbs towards Hi (Dir +1) or Lo (Dir -1).</summary>
public sealed class Flight
{
    public int Lower, Upper; public bool AlongX; public float Lo, Hi, C, Y0, Y1; public int Dir;
    public const int Steps = 42; public const float Half = 2f, Tread = .38f;
    public float Len => Hi - Lo;
    /// <summary>The bottom and top ends of the flight, along its axis.</summary>
    public float Bot => Dir > 0 ? Lo : Hi; public float End => Dir > 0 ? Hi : Lo;
    public Vector3 P(float a, float y, float across = 0) => AlongX ? new(a, y, C + across) : new(C + across, y, a);
    public float Along(Vector3 p) => AlongX ? p.X : p.Z;
    public float Across(Vector3 p) => AlongX ? p.Z : p.X;
    /// <summary>Height of the walking line at a point along it (flat beyond either end).</summary>
    public float YAt(float a) => Y0 + Math.Clamp((a - Bot) * Dir / Len, 0, 1) * (Y1 - Y0);
    /// <summary>Where to stand at the foot, and on the landing at the top.</summary>
    public Vector3 Foot => P(Bot - Dir * 2.2f, Y0); public Vector3 Exit => P(End + Dir * 2.2f, Y1);
    /// <summary>Somewhere part-way up (not at the foot or on the landing).</summary>
    public bool On(Vector3 p) => Along(p) > Lo - .3f && Along(p) < Hi + .3f && MathF.Abs(Across(p) - C) < Half + .4f && p.Y > Y0 + .1f && p.Y < Y1 - .1f;
    /// <summary>How far up it a point is, 0 at the bottom and 1 at the top.</summary>
    public float T(Vector3 p) => Math.Clamp((Along(p) - Bot) * Dir / Len, 0, 1);
    /// <summary>Walking points from one spot along it to another, every so often, on the walking line.</summary>
    public IEnumerable<Vector3> Walk(float from, float to)
    {
        int n = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(to - from) / 1.6f));
        for (int i = 1; i <= n; i++) { float a = from + (to - from) * i / n; yield return P(a, YAt(a)); }
    }
    /// <summary>Nav cells at the foot and the top, per walking grid (vacuum, person, cat); -1 if there's no way on.</summary>
    internal readonly int[] FootCell = { -1, -1, -1 }, ExitCell = { -1, -1, -1 };
}

/// <summary>A window or picture on one face of a wall: the stretch it covers and the height its bottom edge sits at. Nothing taller
/// than that may stand in front of it. Pictures are only hung once the furniture is in (Draw), unless a room's feature piece
/// claimed the spot (Off).</summary>
public class View { public bool AlongX, Window, Off; public float Face, Inward, A0, A1, Y0; public Action? Draw; public int Floor; public float Base; }

/// <summary>A gap cut through a wall. AlongX walls run along X and sit at z = At; the others sit at x = At.</summary>
public record struct Hole(bool AlongX, float At, float A0, float A1, float Y0, float Y1);

/// <summary>One randomly furnished house: a front garden, a row or two of rooms joined by doorways, collision, scenery, loot spots and the vacuum's nav grid.</summary>
public class Level
{
    public const float Cell = 10f, Margin = 1.5f, WallH = 15f, Tw = .25f, Garden = 16f, Yard = 14f;
    /// <summary>The house covers x from 0 to W and z from 0 to HouseD. The grounds wrap all the way round it: the front
    /// garden runs out to z = D, and a yard Yard wide runs down both sides and across the back.</summary>
    public float W, D, HouseD;
    public float MinX => -Yard; public float MinZ => -Yard; public float MaxX => W + Yard;
    public int Nx, Nz;
    public readonly List<Solid> Solids = new();
    public readonly List<Prim> Prims = new();
    public readonly List<Lamp> Lamps = new();
    public readonly List<Vector3> Spots = new();
    /// <summary>Rugs and mats, with the height of the floor they lie on.</summary>
    public readonly List<(float x0, float z0, float x1, float z1, float y)> Rugs = new();
    /// <summary>Every room on every storey.</summary>
    public readonly List<Room> Rooms = new();
    /// <summary>The storeys, lowest first. Each is StoreyH tall: WallH of room and a floor slab over it.</summary>
    public readonly List<Storey> Storeys = new();
    public const float StoreyH = 16;
    /// <summary>The flights of stairs, one between each storey and the next.</summary>
    public readonly List<Flight> Flights = new();
    public Storey Main = null!;
    public sealed class Storey
    {
        public Tier Kind; public float Y; public int Index; public bool Top, Bottom;
        public readonly List<Room> Rooms = new();
        internal List<Hole> Holes = new(), DecoHoles = new(), Doorways = new(), Opens = new();
        internal List<Rect> Keep = new();
        /// <summary>The stairwell cut through this storey's floor, over the flight up from the storey below.</summary>
        public (float x0, float z0, float x1, float z1)? Well;
        public string Name => Kind switch { Tier.Basement => "Basement", Tier.Upstairs => "Upstairs", Tier.Attic => "Attic", _ => "Ground floor" };
    }
    /// <summary>The storey a height belongs to: the highest one whose floor is no more than a step or so below it.</summary>
    public int StoreyAt(float y) { for (int i = Storeys.Count - 1; i > 0; i--) if (Storeys[i].Y <= y + 1) return i; return 0; }
    public float BaseAt(float y) => Storeys[StoreyAt(y)].Y;
    /// <summary>Height above the floor of the storey it's on.</summary>
    public float Above(Vector3 p) => p.Y - BaseAt(p.Y);
    public Flight? FlightAt(Vector3 p) { foreach (var f in Flights) if (f.On(p)) return f; return null; }
    /// <summary>Ways in from the garden, for the HUD.</summary>
    public readonly List<(Vector3 Pos, string Name)> Entries = new();
    public Vector3 Vent, Dock, Start;
    /// <summary>The trash can out front (centre of its base), and where a caught bunny is tipped out next to it.</summary>
    public Vector3 Bin, BinSpawn;
    /// <summary>Points from the wall the vent sits against into its room.</summary>
    public Vector3 VentNormal = Vector3.UnitX;
    public Room VentRoom = null!, EntryRoom = null!;
    public float DoorX, WindowX;
    /// <summary>The ways in round the side and back: an open side window (on the wall at x = SideAt, facing out along SideOut)
    /// and a cat flap in the back door, or a loading-bay shutter left ajar at the museum.</summary>
    public float SideZ, SideAt, SideOut, BackX;
    /// <summary>Floor kept clear inside a window you climb in through (and round the stairs): the storey being built's.</summary>
    List<Rect> entryKeep = new();
    readonly Random rng;
    readonly List<Solid>[,] buckets;
    const float Bk = 4f; int stamp;
    /// <summary>The vacuum's walking grid on the ground floor (each storey has its own, in vacNav).</summary>
    public readonly bool[,] Blocked; public readonly int Gw, Gd;
    public const float NavRadius = 1.2f;
    /// <summary>A second walking grid for the maid or guard: anything up to head height blocks them, so unlike the
    /// vacuum they walk round tables instead of under them.</summary>
    public readonly bool[,] TallBlocked;
    public const float TallRadius = 1.1f, TallHeight = 7.6f;
    /// <summary>The cat's walking grid covers the whole grounds, garden and house alike (cell (0,0) is at MinX, MinZ). It
    /// only cares about what's between ankle and shoulder height, so the cat strolls under tables, steps over sills and
    /// slips through the cat flap or under the loading-bay shutter.</summary>
    public readonly bool[,] CatBlocked; public readonly int Cw, Cd;
    public const float CatRadius = .8f, CatLow = .45f, CatHigh = 1.4f;
    readonly NavGrid vacNav, tallNav, catNav;

    int cols, rows;
    float[] cellX = Array.Empty<float>(), cellZ = Array.Empty<float>(), colX0 = Array.Empty<float>(), colX1 = Array.Empty<float>(), rowZ0 = Array.Empty<float>(), rowZ1 = Array.Empty<float>();
    /// <summary>The walls' openings on the storey being built.</summary>
    List<Hole> holes = new(), decoHoles = new(), doorways = new(), opens = new();
    /// <summary>The storey being built.</summary>
    Storey cur = null!;
    void Use(Storey s) { cur = s; holes = s.Holes; decoHoles = s.DecoHoles; doorways = s.Doorways; opens = s.Opens; entryKeep = s.Keep; }
    public readonly List<View> Views = new();
    /// <summary>Everything that stands against a wall: its footprint, how tall it is and the floor it stands on, for the self-test.</summary>
    public readonly List<(float X0, float Z0, float X1, float Z1, float Top, float Base)> Standing = new();
    /// <summary>How far out from the wall counts as standing in front of a window or picture. Wall pieces all reach into it;
    /// centre groupings keep 3.4 clear of the walls, so they never do.</summary>
    public const float ViewDepth = 3.3f;

    static readonly uint[] Woods = { 0x7A4A2BFF, 0x8E5A34FF, 0x643A24FF, 0x9A6B40FF };
    static readonly uint[] Cloths = { 0x9C3F4AFF, 0x3F6E72FF, 0x6B4C86FF, 0xB07A35FF, 0x4F7047FF };
    const Piece Tb = Piece.Table, Bc = Piece.Bookcase, Ck = Piece.Clock, Ac = Piece.Armchair, Sf = Piece.Sofa, Cr = Piece.Crates, Cb = Piece.Cabinet,
        Pn = Piece.Piano, Fp = Piece.Fireplace, Bd = Piece.Bed, Wd = Piece.Wardrobe, Ch = Piece.Chair, Pl = Piece.Plant, Fl = Piece.FloorLamp;
    static readonly Theme[] Themes =
    {
        new("Parlour", 0x3E5A5EFF, 0x476669FF, 0x4B3328FF, 0xA07B4AFF, 0x6E4B35FF, Fp, new[] { Bc, Cb, Ck, Ac, Cb }, Centre.Lounge, new[] { Pl, Fl }),
        new("Library", 0x34503AFF, 0x3C5C43FF, 0x3F2A20FF, 0xB08A4AFF, 0x5E4030FF, Fp, new[] { Bc, Bc, Bc, Bc, Ck }, Centre.Desk, new[] { Fl, Pl }),
        new("Music Room", 0x553A5CFF, 0x61456AFF, 0x3A2630FF, 0xC09A5AFF, 0x704A38FF, Pn, new[] { Pn, Cb, Ac, Ck, Bc }, Centre.Lounge, new[] { Pl, Fl }),
        new("Dining Room", 0x6A3536FF, 0x763F40FF, 0x45291FFF, 0xB8904EFF, 0x6A4430FF, Fp, new[] { Cb, Cb, Ck, Bc }, Centre.Dining, new[] { Pl, Fl }),
        new("Gallery", 0x384366FF, 0x414D73FF, 0x3A2E2AFF, 0xC8A860FF, 0x76533CFF, null, new[] { Cb, Cb, Cb, Ck }, Centre.Display, new[] { Pl }),
        new("Store Room", 0x5E5440FF, 0x695E48FF, 0x3E3226FF, 0x8E7448FF, 0x5A4636FF, null, new[] { Cr, Cr, Bc, Wd }, Centre.Crates, new[] { Ch, Cr }),
        new("Study", 0x4A3F2EFF, 0x55493AFF, 0x3A2A1EFF, 0xB0884AFF, 0x5E4232FF, Fp, new[] { Bc, Bc, Cb, Ck, Ac }, Centre.Desk, new[] { Fl, Pl }),
        new("Bedroom", 0x5E4A5EFF, 0x6A556AFF, 0x45303AFF, 0xC0A070FF, 0x7A5640FF, Bd, new[] { Wd, Cb, Ac, Tb }, Centre.None, new[] { Fl, Pl }),
        new("Conservatory", 0x3F5E52FF, 0x4A6B5EFF, 0x3A3A2AFF, 0xC8C0A0FF, 0x80664AFF, null, new[] { Pl, Pl, Ac, Cb, Pl }, Centre.Table, new[] { Pl }),
        new("Nursery", 0x5A6A7AFF, 0x667888FF, 0x4A4050FF, 0xE0C890FF, 0x7E5A42FF, Bd, new[] { Cr, Wd, Ac, Bc }, Centre.None, new[] { Pl, Fl }),
        new("Drawing Room", 0x6A5A3AFF, 0x766646FF, 0x4A3424FF, 0xC8A060FF, 0x6E4A34FF, Fp, new[] { Pn, Cb, Bc, Sf, Ck }, Centre.Lounge, new[] { Pl, Fl }),
        new("Billiard Room", 0x2E4A3AFF, 0x365444FF, 0x3A2418FF, 0xA88848FF, 0x5A3A2AFF, null, new[] { Bc, Ck, Ac, Cb }, Centre.Billiard, new[] { Fl }),
    };
    /// <summary>Every house has one of each, behind proper walls and doors: a kitchen at the back (with the back door and its
    /// cat flap) and a bathroom off a bedroom, never on the street front.</summary>
    static readonly Theme KitchenTheme = new("Kitchen", 0xC8B98AFF, 0xD2C496FF, 0x6E5A3EFF, 0xE8E0C8FF, 0x2E3A3AFF, Piece.Range,
        new[] { Piece.Counter, Piece.Worktop, Piece.Dresser, Piece.Worktop, Piece.Counter, Ck }, Centre.Table, new[] { Pl }, Tiles: true, Musts: new[] { Piece.Sink, Piece.Fridge, Piece.Dresser });
    static readonly Theme BathTheme = new("Bathroom", 0x7FA8A8FF, 0x8AB4B4FF, 0xE8E4DCFF, 0xF0ECE4FF, 0x3E5A66FF, Piece.Bathtub,
        new[] { Wd, Pl, Piece.Nightstand, Piece.Basin }, Centre.None, new[] { Pl }, Tiles: true, Musts: new[] { Piece.Toilet, Piece.Basin });
    /// <summary>Pieces a room only ever has one of.</summary>
    static bool Single(Piece p) => p is Piece.Range or Piece.Sink or Piece.Fridge or Piece.Bathtub or Piece.Toilet or Piece.Dresser or Piece.Basin;
    public Room? Kitchen, Bathroom;
    /// <summary>The museum's strongroom, at the back, behind a heavy door left ajar. Its walls are bare steel (no windows,
    /// no paintings), and everything inside is gold, gems or bonds.</summary>
    static readonly Theme VaultTheme = new("Vault", 0x5A6068FF, 0x5A6068FF, 0x3A3E44FF, 0xA0A8B0FF, 0x4A4E56FF, null,
        new[] { Piece.Lockers, Piece.Lockers, Piece.Safe, Piece.Lockers }, Centre.Bullion, new[] { Piece.Safe });
    public Room? Vault;
    /// <summary>The vault doorway, and which end the door hangs from (+1: the A1 end).</summary>
    Hole? vaultDoor; int vaultHinge;
    /// <summary>The middle of the vault doorway, on the floor (zero if there's no vault).</summary>
    public Vector3 VaultDoorAt => vaultDoor is Hole h ? new((h.A0 + h.A1) / 2, Vault?.Y ?? 0, h.At) : default;
    const Piece Pi = Piece.Plinth, St = Piece.Statue, Ar = Piece.Armour, Be = Piece.Bench;
    /// <summary>Galleries for museum nights. Paper is the wall paint, Floor the darker of the two marble tiles.</summary>
    static readonly Theme[] MuseumThemes =
    {
        new("Entrance Hall", 0x6A2E34FF, 0x6A2E34FF, 0x3A2A28FF, 0xC8A860FF, 0x6E6660FF, St, new[] { Pi, Be, Pi, St }, Centre.Statue, new[] { Pl }),
        new("Egyptian Gallery", 0x8A6A3AFF, 0x8A6A3AFF, 0x4A3420FF, 0xD8B860FF, 0x7A6648FF, null, new[] { St, Cb, Pi }, Centre.Sarcophagus, new[] { Pi }),
        new("Portrait Gallery", 0x2E4A5EFF, 0x2E4A5EFF, 0x2A2A34FF, 0xC8A860FF, 0x5A5660FF, null, new[] { Be, Pi }, Centre.Benches, new[] { Pl }),
        new("Sculpture Hall", 0x5A5A62FF, 0x5A5A62FF, 0x34343AFF, 0xD0D0D8FF, 0x6A6A70FF, St, new[] { St, Pi, St }, Centre.Statue, new[] { Pi }),
        new("Gem Room", 0x3A2A4EFF, 0x3A2A4EFF, 0x24202EFF, 0xC8A8E0FF, 0x4A4458FF, null, new[] { Cb, Cb, Cb }, Centre.Display, new[] { Pi }),
        new("Armoury", 0x4A3A34FF, 0x4A3A34FF, 0x2E2622FF, 0xA0A8B0FF, 0x5E5650FF, null, new[] { Ar, Ar, Cb, Ar }, Centre.Plinths, new[] { Ar }),
        new("Natural History", 0x3E5A48FF, 0x3E5A48FF, 0x2E3A30FF, 0xC8B890FF, 0x6A6658FF, null, new[] { Cb, Bc, Pi }, Centre.Dinosaur, new[] { Pl }),
        new("Antiquities", 0x7A4A36FF, 0x7A4A36FF, 0x40281EFF, 0xD8B070FF, 0x6E5E50FF, null, new[] { Pi, Cb, St }, Centre.Plinths, new[] { Pi }),
        new("Map Room", 0x4E5A3AFF, 0x4E5A3AFF, 0x34301EFF, 0xC8A860FF, 0x665A48FF, null, new[] { Bc, Cb, Ck }, Centre.Desk, new[] { Pl }),
        new("Clock Gallery", 0x34424EFF, 0x34424EFF, 0x26262EFF, 0xC8A860FF, 0x5A5A5EFF, null, new[] { Ck, Ck, Cb, Ck }, Centre.Plinths, new[] { Pi }),
        new("Ceramics Gallery", 0x5E6A7AFF, 0x5E6A7AFF, 0x34384AFF, 0xE0D0B0FF, 0x6A6A72FF, null, new[] { Pi, Cb, Pi }, Centre.Plinths, new[] { Pi }),
    };

    const Piece Wb = Piece.Workbench, Ts = Piece.ToyShelf, Pr = Piece.Presents, Sk = Piece.Sack, Rh = Piece.RockingHorse;
    /// <summary>Rooms of Santa's workshop: workbenches and toy shelves, presents being wrapped, the mail room, the big tree.</summary>
    static readonly Theme[] WorkshopThemes =
    {
        new("Toy Workshop", 0x7A2A2AFF, 0x86332FFF, 0x4A3020FF, 0xE8D8B0FF, 0x8A5A34FF, Wb, new[] { Wb, Ts, Wb, Cb }, Centre.Table, new[] { Pr, Rh }),
        new("Wrapping Room", 0x2E5A3AFF, 0x366644FF, 0x3A2A1EFF, 0xE0C070FF, 0x7A5034FF, null, new[] { Wb, Pr, Ts }, Centre.Presents, new[] { Pr, Sk }),
        new("Present Store", 0x5A3A2AFF, 0x664432FF, 0x3A281CFF, 0xD8B070FF, 0x6A4630FF, null, new[] { Ts, Ts, Pr, Cr }, Centre.Presents, new[] { Pr, Cr }),
        new("Mail Room", 0x3E4A6AFF, 0x485576FF, 0x3A2E2AFF, 0xD8C890FF, 0x6E4A34FF, null, new[] { Bc, Cb, Wb, Bc }, Centre.Desk, new[] { Sk, Sk }),
        new("Santa's Study", 0x6A2A30FF, 0x76343AFF, 0x3A2418FF, 0xC8A050FF, 0x5E3E2CFF, Fp, new[] { Bc, Ck, Ac, Bc }, Centre.Lounge, new[] { Sk, Fl }),
        new("Tree Room", 0x2A4A3AFF, 0x325444FF, 0x3A2A1EFF, 0xE0C070FF, 0x704A34FF, Fp, new[] { Ac, Sf, Ts, Cb }, Centre.Tree, new[] { Pr, Fl }),
        new("Toy Testing", 0x5A4A7AFF, 0x665688FF, 0x3A3040FF, 0xE0D0A0FF, 0x7E5A42FF, Wb, new[] { Ts, Rh, Wb }, Centre.Table, new[] { Rh, Pr }),
        new("Elf Bunkroom", 0x4A6A5AFF, 0x56766AFF, 0x3A3A2EFF, 0xE8D8B0FF, 0x7A5640FF, Bd, new[] { Wd, Tb, Ts }, Centre.None, new[] { Sk, Pl }),
        new("Cocoa Kitchen", 0xC8A070FF, 0xD2AC7CFF, 0x6E4A34FF, 0xF0E4C8FF, 0x6A2A2AFF, Piece.Range, new[] { Piece.Counter, Piece.Worktop, Piece.Dresser, Piece.Counter },
            Centre.Table, new[] { Sk }, Tiles: true, Musts: new[] { Piece.Sink }),
    };

    // ---- the other storeys -------------------------------------------------------------------
    const Piece Wr = Piece.WineRack, Tk = Piece.Trunk;
    /// <summary>Below stairs: limewashed stone, flagged floors and no windows.</summary>
    static readonly Theme[] CellarThemes =
    {
        new("Cellar", 0x5A5650FF, 0x625E58FF, 0x3E3A36FF, 0x8A8478FF, 0x4A4640FF, null, new[] { Cr, Cr, Wd, Bc }, Centre.Crates, new[] { Cr, Tk }),
        new("Wine Cellar", 0x4E4640FF, 0x564E48FF, 0x3A302AFF, 0x8A7458FF, 0x4A4038FF, Wr, new[] { Wr, Wr, Cb, Wr }, Centre.Table, new[] { Cr }),
        new("Laundry", 0x5E6A6AFF, 0x667272FF, 0x3E4646FF, 0xC8C8C0FF, 0x4A5050FF, null, new[] { Cb, Wd, Cr, Cb }, Centre.Table, new[] { Pl }),
        new("Boiler Room", 0x4E4A46FF, 0x56524EFF, 0x34302CFF, 0x8A6A4AFF, 0x3E3A36FF, null, new[] { Cr, Cb, Bc }, Centre.Crates, new[] { Cr }),
        new("Games Room", 0x3A4A3EFF, 0x425446FF, 0x34281EFF, 0xA88848FF, 0x4A4038FF, null, new[] { Bc, Cb, Ac, Ck }, Centre.Billiard, new[] { Fl }),
        new("Hobby Room", 0x54504AFF, 0x5C5852FF, 0x3A342EFF, 0xA08A60FF, 0x48443EFF, null, new[] { Tb, Cb, Cr, Bc }, Centre.Desk, new[] { Fl, Cr }),
    };
    static readonly Theme[] MuseumCellarThemes =
    {
        new("Archives", 0x4A4A44FF, 0x4A4A44FF, 0x2E2E2AFF, 0xA09A80FF, 0x4A4842FF, null, new[] { Bc, Bc, Cb, Bc }, Centre.Desk, new[] { Cr }),
        new("Basement Store", 0x54524CFF, 0x54524CFF, 0x34322EFF, 0x8A8478FF, 0x46443EFF, null, new[] { Cr, Cr, Cb, Cr }, Centre.Crates, new[] { Cr, Pi }),
        new("Conservation Lab", 0x5A6064FF, 0x5A6064FF, 0x383C40FF, 0xC8C8C0FF, 0x4E5256FF, null, new[] { Tb, Cb, Bc }, Centre.Table, new[] { Pi }),
        new("Packing Room", 0x5E5444FF, 0x5E5444FF, 0x3A3226FF, 0x9A8458FF, 0x4E463AFF, null, new[] { Cr, Cr, Tb }, Centre.Crates, new[] { Cr }),
        new("Plaster Casts", 0x6A6A66FF, 0x6A6A66FF, 0x3E3E3AFF, 0xD0D0C8FF, 0x56564FFF, null, new[] { St, Pi, St }, Centre.Plinths, new[] { Pi }),
    };
    static readonly Theme[] WorkshopCellarThemes =
    {
        new("Coal Cellar", 0x4A4642FF, 0x524E4AFF, 0x302C28FF, 0x6A5A4AFF, 0x3A3632FF, null, new[] { Cr, Cr, Wd }, Centre.Crates, new[] { Sk, Cr }),
        new("Toy Store", 0x5A4E44FF, 0x62564CFF, 0x3A3028FF, 0xD8B070FF, 0x4A4038FF, null, new[] { Ts, Ts, Cr, Ts }, Centre.Presents, new[] { Pr, Cr }),
        new("Ribbon Store", 0x5A4A50FF, 0x625258FF, 0x3A2E32FF, 0xE0C070FF, 0x4A3E40FF, null, new[] { Ts, Cb, Pr }, Centre.Presents, new[] { Pr, Sk }),
        new("Feed Store", 0x56503EFF, 0x5E5846FF, 0x3A3426FF, 0x9A8458FF, 0x48422EFF, null, new[] { Cr, Cr, Cb }, Centre.Crates, new[] { Sk }),
        new("Cookie Pantry", 0x5E5446FF, 0x665C4EFF, 0x3E3428FF, 0xE8D8B0FF, 0x4E443AFF, null, new[] { Cb, Bc, Cr }, Centre.Table, new[] { Sk }),
    };
    /// <summary>Up the stairs: bedrooms and quieter rooms.</summary>
    static readonly Theme[] UpstairsThemes =
    {
        new("Master Bedroom", 0x5A4058FF, 0x664A64FF, 0x45303AFF, 0xC8A870FF, 0x7A5640FF, Bd, new[] { Wd, Cb, Ac, Tb }, Centre.None, new[] { Fl, Pl }),
        new("Guest Bedroom", 0x4A5A6AFF, 0x546676FF, 0x3A3A48FF, 0xC0A070FF, 0x765440FF, Bd, new[] { Wd, Cb, Ac }, Centre.None, new[] { Fl, Pl }),
        new("Dressing Room", 0x6A4A4AFF, 0x765454FF, 0x45302EFF, 0xC8A070FF, 0x704A38FF, null, new[] { Wd, Wd, Cb, Wd }, Centre.None, new[] { Pl, Fl }),
        new("Landing", 0x5A5A48FF, 0x666652FF, 0x3E3A2EFF, 0xB09A6AFF, 0x6E4E38FF, null, new[] { Bc, Ck, Cb, Ac }, Centre.Table, new[] { Pl }),
        new("Sewing Room", 0x6A5A6AFF, 0x766676FF, 0x463A46FF, 0xD0B890FF, 0x7A5A42FF, null, new[] { Cb, Bc, Wd }, Centre.Table, new[] { Ch, Pl }),
        new("Children's Room", 0x5A7A6AFF, 0x668676FF, 0x4A4A40FF, 0xE0C890FF, 0x7E5A42FF, Bd, new[] { Cr, Wd, Bc, Ac }, Centre.None, new[] { Pl }),
    };
    static readonly Theme[] WorkshopUpstairsThemes =
    {
        new("Santa's Bedroom", 0x6A2A30FF, 0x76343AFF, 0x45282AFF, 0xE0C070FF, 0x6E4A34FF, Bd, new[] { Wd, Cb, Ac, Bc }, Centre.None, new[] { Fl, Sk }),
        new("Elf Dormitory", 0x4A6A5AFF, 0x56766AFF, 0x3A3A2EFF, 0xE8D8B0FF, 0x7A5640FF, Bd, new[] { Wd, Tb, Ts }, Centre.None, new[] { Sk, Pl }),
        new("Naughty List Office", 0x3E4A6AFF, 0x485576FF, 0x3A2E2AFF, 0xD8C890FF, 0x6E4A34FF, null, new[] { Bc, Bc, Cb, Ck }, Centre.Desk, new[] { Sk }),
        new("Stocking Room", 0x7A3A3AFF, 0x864444FF, 0x4A3020FF, 0xE8D8B0FF, 0x8A5A34FF, Wb, new[] { Wb, Ts, Cb }, Centre.Table, new[] { Pr, Sk }),
        new("Tack Room", 0x5A4A36FF, 0x665440FF, 0x3A2E20FF, 0xC8A060FF, 0x6A4A30FF, null, new[] { Cb, Cr, Wd }, Centre.Crates, new[] { Sk }),
    };
    /// <summary>Under the roof: bare boards, rafters, trunks and everything nobody wanted downstairs.</summary>
    static readonly Theme[] AtticThemes =
    {
        new("Attic", 0x6A5A46FF, 0x74644EFF, 0x4A3C2CFF, 0x8E7454FF, 0x6A5038FF, null, new[] { Cr, Tk, Wd, Cr }, Centre.Crates, new[] { Cr, Tk }),
        new("Box Room", 0x645E50FF, 0x6E6858FF, 0x463E30FF, 0x8A7A5AFF, 0x625040FF, null, new[] { Cr, Cr, Tk, Bc }, Centre.Crates, new[] { Tk }),
        new("Lumber Room", 0x5E5648FF, 0x686050FF, 0x423A2CFF, 0x8A7454FF, 0x5E4A36FF, null, new[] { Wd, Cb, Tk, Ck }, Centre.Table, new[] { Ch, Cr }),
        new("Old Nursery", 0x6A6E70FF, 0x74787AFF, 0x4A4648FF, 0xC8B890FF, 0x6A5040FF, null, new[] { Tk, Wd, Cr }, Centre.None, new[] { Rh, Tk }),
        new("Trunk Room", 0x625646FF, 0x6C604EFF, 0x44382AFF, 0x9A8058FF, 0x604A36FF, null, new[] { Tk, Tk, Wd, Tk }, Centre.None, new[] { Tk, Cr }),
    };
    static readonly Theme[] WorkshopAtticThemes =
    {
        new("Toy Loft", 0x6A4E3AFF, 0x745844FF, 0x4A3828FF, 0xE0C070FF, 0x6A4A34FF, null, new[] { Ts, Tk, Ts, Cr }, Centre.Presents, new[] { Rh, Pr }),
        new("Sleigh Loft", 0x5E5446FF, 0x685E50FF, 0x423A2CFF, 0xC8A060FF, 0x5E4A36FF, null, new[] { Cr, Tk, Wd }, Centre.Crates, new[] { Sk, Cr }),
        new("Bauble Attic", 0x5A4A5EFF, 0x645468FF, 0x3E3242FF, 0xE0C890FF, 0x5E4838FF, null, new[] { Tk, Ts, Cb }, Centre.None, new[] { Pr, Tk }),
        new("Paper Loft", 0x6A5A3EFF, 0x746448FF, 0x4A3E2AFF, 0xE8D8B0FF, 0x624C34FF, null, new[] { Ts, Pr, Tk }, Centre.Presents, new[] { Pr, Sk }),
    };
    Theme[] ThemesFor(Tier t) => (t, Site) switch
    {
        (Tier.Basement, Site.Museum) => MuseumCellarThemes,
        (Tier.Basement, Site.Workshop) => WorkshopCellarThemes,
        (Tier.Basement, _) => CellarThemes,
        (Tier.Upstairs, Site.Museum) => MuseumThemes[1..],
        (Tier.Upstairs, Site.Workshop) => WorkshopUpstairsThemes,
        (Tier.Upstairs, _) => UpstairsThemes,
        (Tier.Attic, Site.Workshop) => WorkshopAtticThemes,
        (Tier.Attic, _) => AtticThemes,
        (_, Site.Museum) => MuseumThemes,
        (_, Site.Workshop) => WorkshopThemes,
        _ => Themes,
    };

    /// <summary>Which building tonight's heist is in (the museum and the workshop are picked after the night).</summary>
    public readonly Site Site;
    public bool Museum => Site == Site.Museum;
    /// <summary>Santa's workshop: the house's layout, dressed for the North Pole, with its own rooms and toys.</summary>
    public bool Workshop => Site == Site.Workshop;
    /// <summary>The way-in hint for the start-of-night message.</summary>
    public string BreakInHint => Site switch
    {
        Site.Museum => "climb the staff door to the mail slot, use the stone urn to reach the open window, or go round the side and back for the side window and the loading bay",
        Site.Workshop => "climb the front door to the letter slot, use the stack of presents to reach the open window, or go round the side and back for the side window and the elf flap",
        _ => "climb the front door to the letterbox, use the water butt to reach the open window, or go round the side and back for the side window and the cat flap",
    };

    public Level(int seed, int night, bool museum = false) : this(seed, night, museum ? Site.Museum : Site.House) { }
    public Level(int seed, int night, Site site)
    {
        rng = new Random(seed); Site = site;
        Layout(night);
        // Each other storey is built at floor level, as if it were the only one, then lifted (or sunk) into place: the
        // ground floor goes last, so nothing of theirs is in the way while it's furnished.
        foreach (var s in Storeys.Where(s => s != Main))
        {
            Use(s); var m = Mark();
            BuildHouse();
            BuildFurniture();
            foreach (var v in Views.Skip(m.V)) if (!v.Off) v.Draw?.Invoke();
            Shift(s, m);
        }
        Use(Main); var mm = Mark();
        BuildHouse();
        if (Museum) BuildMuseumFront(); else BuildFront();
        BuildGrounds();
        foreach (var s in Storeys.Where(s => s.Y > 0)) UpperFacade(s);
        BuildFurniture();
        PlaceBin();
        foreach (var v in Views.Skip(mm.V)) if (!v.Off) v.Draw?.Invoke(); // pictures go up where nothing ended up in front of them
        buckets = new List<Solid>[(int)((MaxX - MinX) / Bk) + 3, (int)((D - MinZ) / Bk) + 3];
        for (int i = 0; i < buckets.GetLength(0); i++) for (int j = 0; j < buckets.GetLength(1); j++) buckets[i, j] = new();
        foreach (var s in Solids)
        {
            BRange(s.B, out int a, out int b, out int c, out int d);
            for (int i = a; i <= b; i++) for (int j = c; j <= d; j++) buckets[i, j].Add(s);
        }
        Gw = (int)W; Gd = (int)D; Cw = (int)(MaxX - MinX); Cd = (int)(D - MinZ);
        vacNav = new NavGrid(Gw, Gd, 0, 0, Storeys.Count, 0); tallNav = new NavGrid(Gw, Gd, 0, 0, Storeys.Count, 1); catNav = new NavGrid(Cw, Cd, MinX, MinZ, Storeys.Count, 2);
        foreach (var s in Storeys)
        {
            int f = s.Index; float y = s.Y; bool main = s == Main; var well = s.Well ?? (1e9f, 1e9f, -1e9f, -1e9f);
            // No floor here on this storey: outside the walls (off the ground floor), or over the stairwell.
            bool Off(Vector3 p, float pad) => (!main && (p.X < 0 || p.Z < 0 || p.X > W || p.Z > HouseD))
                || (p.X > well.x0 - pad && p.X < well.x1 + pad && p.Z > well.z0 - pad && p.Z < well.z1 + pad);
            var vb = vacNav.B[f];
            for (int x = 0; x < Gw; x++) for (int z = 0; z < Gd; z++)
            {
                var p = new Vector3(x + .5f, y, z + .5f);
                var b = new Box(p + new Vector3(-NavRadius, .12f, -NavRadius), p + new Vector3(NavRadius, Vacuum.Top + .04f, NavRadius)); // it slips under anything standing higher than its lid
                // The vacuum stays indoors.
                vb[x, z] = p.Z > HouseD || Off(p, NavRadius) || Any(b) || (main && Vector2.Distance(new(p.X, p.Z), new(Vent.X, Vent.Z)) < 2.9f);
            }
            FillPockets(vb, 60);
            var tb = tallNav.B[f];
            for (int x = 0; x < Gw; x++) for (int z = 0; z < Gd; z++)
            {
                var p = new Vector3(x + .5f, y, z + .5f);
                tb[x, z] = vb[x, z] || Any(new Box(p + new Vector3(-TallRadius, .12f, -TallRadius), p + new Vector3(TallRadius, TallHeight, TallRadius)));
            }
            var cb = catNav.B[f];
            for (int x = 0; x < Cw; x++) for (int z = 0; z < Cd; z++)
            {
                var p = new Vector3(MinX + x + .5f, y, MinZ + z + .5f);
                cb[x, z] = Off(p, CatRadius) || Any(new Box(p + new Vector3(-CatRadius, CatLow, -CatRadius), p + new Vector3(CatRadius, CatHigh, CatRadius)));
            }
        }
        Blocked = vacNav.B[Main.Index]; TallBlocked = tallNav.B[Main.Index]; CatBlocked = catNav.B[Main.Index];
        // Where each walking grid gets on and off each flight: the nearest open floor at its foot and on the landing at
        // its top (on the right side of the flight, not round the side of the stairwell).
        foreach (var fl in Flights)
            foreach (var g in new[] { vacNav, tallNav, catNav })
            {
                fl.FootCell[g.Kind] = g.Near(fl.Lower, fl.Foot, 3.5f, c => (fl.Along(c) - fl.Bot) * fl.Dir < -.4f);
                fl.ExitCell[g.Kind] = g.Near(fl.Upper, fl.Exit, 3.5f, c => (fl.Along(c) - fl.End) * fl.Dir > .4f);
            }
        var home = Main.Rooms.Count > 1 ? Main.Rooms.Where(r => r != VentRoom).ElementAt(rng.Next(Main.Rooms.Count - 1)) : VentRoom;
        var corners = new[] { new Vector3(home.X0 + 2.2f, 0, home.Z0 + 2.2f), new Vector3(home.X1 - 2.2f, 0, home.Z0 + 2.2f), new Vector3(home.X0 + 2.2f, 0, home.Z1 - 2.2f), new Vector3(home.X1 - 2.2f, 0, home.Z1 - 2.2f) };
        Dock = NearestFree(corners.OrderByDescending(c => Vector3.Distance(c, Vent)).First());
    }

    /// <summary>How long each list was before a storey was built, so what it added can be lifted into place.</summary>
    record struct Marks(int P, int S, int Sp, int L, int R, int V, int St);
    Marks Mark() => new(Prims.Count, Solids.Count, Spots.Count, Lamps.Count, Rugs.Count, Views.Count, Standing.Count);
    void Shift(Storey s, Marks m)
    {
        float dy = s.Y; var d = new Vector3(0, dy, 0);
        foreach (var r in s.Rooms) r.Y = dy;
        for (int i = m.V; i < Views.Count; i++) Views[i].Base = dy;
        for (int i = m.St; i < Standing.Count; i++) { var t = Standing[i]; t.Base = dy; Standing[i] = t; }
        if (dy == 0) return;
        for (int i = m.P; i < Prims.Count; i++) { var p = Prims[i]; p.C += d; Prims[i] = p; }
        for (int i = m.S; i < Solids.Count; i++) Solids[i].B = new Box(Solids[i].B.Min + d, Solids[i].B.Max + d);
        for (int i = m.Sp; i < Spots.Count; i++) Spots[i] += d;
        for (int i = m.L; i < Lamps.Count; i++) { var l = Lamps[i]; l.Pos += d; Lamps[i] = l; }
        for (int i = m.R; i < Rugs.Count; i++) { var r = Rugs[i]; r.y += dy; Rugs[i] = r; }
    }

    /// <summary>A walking grid: one layer of 1x1 cells per storey, true where something's in the way.</summary>
    sealed class NavGrid
    {
        public readonly int W, D, Kind; public readonly float X0, Z0; public readonly bool[][,] B;
        public NavGrid(int w, int d, float x0, float z0, int floors, int kind)
        { W = w; D = d; X0 = x0; Z0 = z0; Kind = kind; B = new bool[floors][,]; for (int i = 0; i < floors; i++) B[i] = new bool[w, d]; }
        public bool Free(int f, int x, int z) => x >= 0 && z >= 0 && x < W && z < D && !B[f][x, z];
        public int Ix(int f, int x, int z) => (f * D + z) * W + x;
        public Vector3 At(int i, Level l) { int f = i / (W * D), r = i % (W * D); return new(X0 + r % W + .5f, l.Storeys[f].Y, Z0 + r / W + .5f); }
        public int X(float x) => (int)MathF.Floor(x - X0); public int Z(float z) => (int)MathF.Floor(z - Z0);
        /// <summary>The free cell nearest a point on a storey, searched in rings outwards (within max, if given; -1 if none).</summary>
        public int Near(int f, Vector3 p, float max = 1e9f, Func<Vector3, bool>? ok = null)
        {
            int cx = X(p.X), cz = Z(p.Z), lim = (int)MathF.Min(max + 1, W + D + Math.Abs(cx) + Math.Abs(cz));
            for (int r = 0; r <= lim; r++)
            {
                float best = 1e9f; int res = -1;
                for (int x = cx - r; x <= cx + r; x++) for (int z = cz - r; z <= cz + r; z++)
                {
                    if (Math.Max(Math.Abs(x - cx), Math.Abs(z - cz)) != r || !Free(f, x, z)) continue;
                    var c = new Vector3(X0 + x + .5f, p.Y, Z0 + z + .5f); float dd = Vector2.DistanceSquared(new(c.X, c.Z), new(p.X, p.Z));
                    if (dd < best && dd <= max * max && (ok == null || ok(c))) { best = dd; res = Ix(f, x, z); }
                }
                if (res >= 0) return res;
            }
            return -1;
        }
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
        Solids.Add(new Solid { B = new Box(min, max), S = s, Glass = glass });
        if (visible) Prims.Add(new Prim(Shape.Box, (min + max) / 2, max - min, col, false, glass));
    }
    void Vis(Shape k, Vector3 c, Vector3 s, uint col, bool glow = false, float taper = 1, Vector3 rot = default) =>
        Prims.Add(new Prim(k, c, s, col, glow, false, rot, taper));

    // ---- layout --------------------------------------------------------------------------
    float ColStart(int c) => c == 0 ? 0 : colX0[c] - Margin;
    float ColEnd(int c) => c == cols - 1 ? W : colX1[c] + Margin;
    float RowStart(int r) => r == 0 ? 0 : rowZ0[r] - Margin;
    float RowEnd(int r) => r == rows - 1 ? HouseD : rowZ1[r] + Margin;

    /// <summary>Splits the house into a grid of rooms. Cells are 10 units with furniture in the middle; walls between rooms sit in a 3 unit gap.</summary>
    void Layout(int night)
    {
        // About three times the floor space of a one-shop night: 36-54 cells on night 1, up to 108 later. A house also has a
        // kitchen and a bathroom, so it gets one more column of rooms (and room for up to 132 cells).
        cols = night switch { 1 => 3, 2 or 3 or 4 => 4, _ => 5 } + (Site == Site.House ? 1 : 0);
        int cap = Site == Site.House ? 132 : 108;
        rows = night <= 2 ? 2 : 3;
        int wide = night switch { 1 => 2, 2 => 4, 3 or 4 or 5 or 6 => 3, _ => 2 }, deep = night >= 7 ? 2 : night >= 5 ? 3 : 99;
        var cw = new int[cols]; var rd = new int[rows];
        for (int c = 0; c < cols; c++) cw[c] = 2 + (rng.Next(wide) == 0 ? 1 : 0);
        for (int r = 0; r < rows; r++) rd[r] = rows == 2 ? 3 : 2 + (rng.Next(deep) == 0 ? 1 : 0);
        while (cw.Sum() * rd.Sum() > cap)
        {
            int c = Array.FindIndex(cw, v => v > 2); if (c >= 0) { cw[c]--; continue; }
            int r = Array.FindIndex(rd, v => v > 2); if (r < 0) break; rd[r]--;
        }

        // One to three storeys: the ground floor (with the ways in and the vent), and maybe a basement, an upstairs or an
        // attic. Every storey has the same plan, so the walls stack, and each is smaller the more there are: the whole
        // building ends up only a little bigger than a single storey would have been.
        int n = 1 + rng.Next(3);
        var kinds = n switch
        {
            1 => new[] { Tier.Main },
            2 => Pick(new[] { new[] { Tier.Basement, Tier.Main }, new[] { Tier.Main, Tier.Upstairs }, new[] { Tier.Main, Tier.Attic } }),
            _ => Pick(new[] { new[] { Tier.Basement, Tier.Main, Tier.Upstairs }, new[] { Tier.Main, Tier.Upstairs, Tier.Attic }, new[] { Tier.Basement, Tier.Main, Tier.Attic } }),
        };
        float fy = kinds[0] == Tier.Basement ? -StoreyH : 0;
        foreach (var k in kinds) { Storeys.Add(new Storey { Kind = k, Y = fy, Index = Storeys.Count }); fy += StoreyH; }
        Storeys[0].Bottom = true; Storeys[^1].Top = true; Main = Storeys.First(s => s.Kind == Tier.Main);
        if (n > 1)
        {
            int target = (int)(cw.Sum() * rd.Sum() * (n == 2 ? .6f : .42f)), minCols = Site == Site.House || n == 3 ? 3 : 2;
            // Fewer rooms a floor first (so there are about as many rooms in all as one storey would have had), and only
            // then smaller ones.
            while (cw.Sum() * rd.Sum() > target)
            {
                if (cols > minCols && (cw.Sum() - cw[^1]) * rd.Sum() >= target * .85f) { cols--; cw = cw[..cols]; continue; }
                if (rows > 2 && cw.Sum() * (rd.Sum() - rd[^1]) >= target * .85f) { rows--; rd = rd[..rows]; continue; }
                int c = Array.IndexOf(cw, cw.Max()); if (cw[c] > 2) { cw[c]--; continue; }
                int r = Array.IndexOf(rd, rd.Max()); if (rd[r] > 2) { rd[r]--; continue; }
                if (cols > minCols) { cols--; cw = cw[..cols]; continue; }
                if (rows > 2) { rows--; rd = rd[..rows]; continue; }
                break;
            }
        }
        Nx = cw.Sum(); Nz = rd.Sum();

        cellX = new float[Nx]; var colOf = new int[Nx]; colX0 = new float[cols]; colX1 = new float[cols];
        float x = Margin; int i = 0;
        for (int c = 0; c < cols; c++)
        {
            if (c > 0) x += Margin * 2;
            colX0[c] = x; for (int k = 0; k < cw[c]; k++, i++) { cellX[i] = x; colOf[i] = c; x += Cell; }
            colX1[c] = x;
        }
        W = x + Margin;
        cellZ = new float[Nz]; var rowOf = new int[Nz]; rowZ0 = new float[rows]; rowZ1 = new float[rows];
        float z = Margin; int j = 0;
        for (int r = 0; r < rows; r++)
        {
            if (r > 0) z += Margin * 2;
            rowZ0[r] = z; for (int k = 0; k < rd[r]; k++, j++) { cellZ[j] = z; rowOf[j] = r; z += Cell; }
            rowZ1[r] = z;
        }
        HouseD = z + Margin; D = HouseD + 1 + Garden;

        // A museum always opens onto its entrance hall, behind the staff door.
        int hallCol = rng.Next(cols);
        foreach (var s in Storeys)
        {
            var themes = ThemesFor(s.Kind).OrderBy(_ => rng.Next()).ToList();
            if (s == Main && Museum) { var hall = MuseumThemes[0]; themes.Remove(hall); themes.Insert((rows - 1) * cols + hallCol < themes.Count ? (rows - 1) * cols + hallCol : 0, hall); }
            // Santa's workshop always has its tree.
            if (s == Main && Workshop) { var tree = WorkshopThemes.First(t => t.Centre == Centre.Tree); themes.Remove(tree); themes.Insert(rng.Next(Math.Min(rows * cols, themes.Count)), tree); }
            // Past one of each, rooms repeat; a workshop has only the one tree and one kitchen.
            var again = themes.Where(q => q.Centre != Centre.Tree && !q.Tiles).ToList();
            for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++)
            {
                int k = s.Rooms.Count; var t = k < themes.Count ? themes[k] : again[(k - themes.Count) % again.Count];
                var room = new Room
                {
                    T = t, Col = c, Row = r, Front = r == rows - 1, Floor = s.Index, Bottom = s.Bottom, Top = s.Top,
                    X0 = c == 0 ? 0 : ColStart(c) + Tw, X1 = c == cols - 1 ? W : ColEnd(c) - Tw,
                    Z0 = r == 0 ? 0 : RowStart(r) + Tw, Z1 = r == rows - 1 ? HouseD : RowEnd(r) - Tw,
                    Xi = Enumerable.Range(0, Nx).Where(q => colOf[q] == c).ToArray(), Zi = Enumerable.Range(0, Nz).Where(q => rowOf[q] == r).ToArray(),
                };
                s.Rooms.Add(room); Rooms.Add(room);
            }
        }

        // A house's kitchen goes at the back of the ground floor, and its bathroom (upstairs, if there is one) in another
        // back (or middle) room, never on the street front, next to a bedroom where it can be. Its door opens into that bedroom.
        Room At(Storey s, int c, int r) => s.Rooms[r * cols + c];
        IEnumerable<Room> Next(Room a) => Storeys[a.Floor].Rooms.Where(b => Math.Abs(b.Col - a.Col) + Math.Abs(b.Row - a.Row) == 1);
        Room? bathDoor = null, vaultFront = null;
        if (Museum)
        {   // the vault: a back gallery (in the basement, if there is one), opening only into the gallery in front of it
            var vs = Storeys.FirstOrDefault(s => s.Kind == Tier.Basement) ?? Main;
            var back = vs.Rooms.Where(r => r.Row == 0).ToList();
            Vault = back[rng.Next(back.Count)]; vaultFront = At(vs, Vault.Col, 1);
            Vault.T = VaultTheme;
        }
        if (Site == Site.House)
        {
            var back = Main.Rooms.Where(r => r.Row == 0).ToList();
            Kitchen = back[rng.Next(back.Count)];
            var bs = Storeys.FirstOrDefault(s => s.Kind == Tier.Upstairs) ?? Main;
            var baths = bs.Rooms.Where(r => r != Kitchen && !r.Front).ToList();
            var apart = baths.Where(r => !Next(r).Contains(Kitchen)).ToList(); if (apart.Count > 0) baths = apart; // not beside the kitchen if there's a choice
            Bathroom = baths[rng.Next(baths.Count)];
            var doors = Next(Bathroom).Where(r => r != Kitchen).ToList(); if (doors.Count == 0) doors = Next(Bathroom).ToList();
            bathDoor = doors.FirstOrDefault(r => r.T.Feature == Piece.Bed) ?? doors[rng.Next(doors.Count)];
            if (bathDoor.T.Feature != Piece.Bed)
            {   // make that room a bedroom: swap themes with a bedroom elsewhere on that floor, or turn it into one
                var bed = bs.Rooms.FirstOrDefault(r => r.T.Feature == Piece.Bed && r != Kitchen && r != Bathroom && r != bathDoor);
                if (bed != null) (bed.T, bathDoor.T) = (bathDoor.T, bed.T); else bathDoor.T = Themes.First(t => t.Name == "Bedroom");
            }
            Kitchen.T = KitchenTheme; Bathroom.T = BathTheme;
        }
        // Names: the first of a kind keeps its name; another on the ground floor is the "Small" one (the "East" gallery),
        // and on another storey it's named for its floor.
        var names = new HashSet<string>();
        foreach (var r in Rooms.OrderBy(r => r.Floor == Main.Index ? 0 : 1).ThenBy(r => r.Row * cols + r.Col))
        {
            var s = Storeys[r.Floor];
            string pre = s == Main ? (Museum ? "East " : "Small ") : s.Kind switch { Tier.Basement => "Basement ", Tier.Attic => "Attic ", _ => Museum ? "Upper " : "Upstairs " };
            string name = r == Vault ? "Vault" : r.T.Name;
            if (!names.Add(name)) { name = pre + r.T.Name; for (int k = 2; !names.Add(name); k++) name = $"{pre}{r.T.Name} {k}"; }
            r.Name = name;
        }
        // Open plan: every shared wall is knocked through, made a wide archway, or (sometimes) keeps a doorway lined up with an
        // aisle. Not the kitchen or bathroom: the kitchen has a door into each room beside it, and the bathroom has just the one.
        void Join(Room a, Room b, bool alongX, float at, float s, float e, float door)
        {
            if (a == Vault || b == Vault) { if (a == vaultFront || b == vaultFront) VaultDoorway(at, door); return; }
            if (a == Bathroom || b == Bathroom) { if (a == bathDoor || b == bathDoor) Doorway(alongX, at, door - 2.4f, door + 2.4f, 9); return; }
            if (a == Kitchen || b == Kitchen) { Doorway(alongX, at, door - 2.4f, door + 2.4f, 9); return; }
            Opening(alongX, at, s, e, door);
        }
        foreach (var s in Storeys)
        {
            Use(s);
            for (int c = 1; c < cols; c++) for (int r = 0; r < rows; r++) Join(At(s, c - 1, r), At(s, c, r), false, ColStart(c), RowStart(r), RowEnd(r), rowZ0[r] + rng.Next(1, rd[r]) * Cell);
            for (int r = 1; r < rows; r++) for (int c = 0; c < cols; c++) Join(At(s, c, r - 1), At(s, c, r), true, RowStart(r), ColStart(c), ColEnd(c), colX0[c] + rng.Next(1, cw[c]) * Cell);
        }
        Use(Main);
        var Rooms0 = Main.Rooms;

        // Two ways in from the garden: a letterbox in the front door and an open window in another front room.
        var front = Rooms0.Where(r => r.Front).OrderBy(r => Museum && r.Col == hallCol ? -1 : rng.Next()).ToList();
        EntryRoom = front[0]; DoorX = colX0[EntryRoom.Col] + rng.Next(1, cw[EntryRoom.Col]) * Cell;
        var wr = front[1]; WindowX = colX0[wr.Col] + rng.Next(1, cw[wr.Col]) * Cell;
        float fz = HouseD + .5f;
        holes.Add(new(true, fz, DoorX - 1.3f, DoorX + 1.3f, 4f, 5.3f)); decoHoles.Add(new(true, fz, DoorX - 2.9f, DoorX + 2.9f, 0, 12.3f));
        holes.Add(new(true, fz, WindowX - 2f, WindowX + 2f, 6.5f, 8.8f)); decoHoles.Add(new(true, fz, WindowX - 2.4f, WindowX + 2.4f, 5.8f, 12.3f));
        Entries.Add((new(DoorX, 4.6f, HouseD + 1.2f), Site switch { Site.Museum => "MAIL SLOT", Site.Workshop => "LETTER SLOT", _ => "LETTERBOX" })); Entries.Add((new(WindowX, 7.6f, HouseD + 1.2f), "OPEN WINDOW"));

        // Round the side, another open window, in an aisle between two cells of an end room.
        bool left = rng.Next(2) == 0; var ends = Rooms0.Where(r => r.Col == (left ? 0 : cols - 1) && r != Vault).ToList(); var sr = ends[rng.Next(ends.Count)];
        SideZ = rowZ0[sr.Row] + rng.Next(1, rd[sr.Row]) * Cell; SideAt = left ? -.5f : W + .5f; SideOut = left ? -1 : 1;
        holes.Add(new(false, SideAt, SideZ - 2f, SideZ + 2f, 6.5f, 8.8f)); decoHoles.Add(new(false, SideAt, SideZ - 2.4f, SideZ + 2.4f, 5.8f, 12.3f));
        Entries.Add((new(SideAt + SideOut * .7f, 7.6f, SideZ), "SIDE WINDOW"));
        float sx = left ? 0 : W; entryKeep.Add(new(MathF.Min(sx, sx - SideOut * 4.5f), SideZ - 3.4f, MathF.Max(sx, sx - SideOut * 4.5f), SideZ + 3.4f, 0));
        // Round the back: a back door with a cat flap propped open, or a loading-bay shutter that doesn't quite shut.
        // The low sill keeps the vacuums in.
        var backs = Rooms0.Where(r => r.Row == 0).ToList(); if (Vault != null) backs.Remove(Vault); var bk = Kitchen ?? backs[rng.Next(backs.Count)]; // a house's back door is the kitchen door; never into the vault
        BackX = colX0[bk.Col] + rng.Next(1, cw[bk.Col]) * Cell;
        if (Museum) { holes.Add(new(true, -.5f, BackX - 3.4f, BackX + 3.4f, .35f, 1.5f)); decoHoles.Add(new(true, -.5f, BackX - 4.4f, BackX + 4.4f, 0, 11.4f)); }
        else { holes.Add(new(true, -.5f, BackX - .9f, BackX + .9f, .35f, 1.85f)); decoHoles.Add(new(true, -.5f, BackX - 2.9f, BackX + 2.9f, 0, 12.3f)); }
        Entries.Add((new(BackX, 1.2f, -1.4f), Site switch { Site.Museum => "LOADING BAY", Site.Workshop => "ELF FLAP", _ => "CAT FLAP" }));

        // The vent goes against a side wall, in an aisle, away from doorways and (if there is a choice) not in the first room.
        // Candidates are aisles against a side wall, or against the back wall, clear of doorways.
        var cands = new List<(Room room, Vector3 pos, Vector3 n)>();
        foreach (var room in Rooms0)
        {
            if (Rooms0.Count > 2 && (room == EntryRoom || room == Bathroom || room == Vault)) continue; // and not tucked away behind the bathroom's one door
            for (int side = -1; side <= 1; side += 2)
            {
                float at = side < 0 ? (room.Col == 0 ? -.5f : ColStart(room.Col)) : (room.Col == cols - 1 ? W + .5f : ColEnd(room.Col));
                for (int k = 1; k < rd[room.Row]; k++)
                {
                    float vz = rowZ0[room.Row] + k * Cell;
                    if (!HolesOn(false, at, false).Any(h => h.A0 < vz + 3.5f && h.A1 > vz - 3.5f))
                        cands.Add((room, new(side < 0 ? room.X0 + 1.9f : room.X1 - 1.9f, 0, vz), new(-side, 0, 0)));
                }
            }
            if (room.Row == 0) for (int k = 1; k < cw[room.Col]; k++)
            {
                float vx = colX0[room.Col] + k * Cell;
                if (!HolesOn(true, -.5f, true).Any(h => h.A0 < vx + 3.5f && h.A1 > vx - 3.5f)) cands.Add((room, new(vx, 0, room.Z0 + 1.9f), Vector3.UnitZ));
            }
        }
        // In a big house, keep the vent towards the middle so no trip is too long.
        var mid = new Vector3(W / 2, 0, HouseD / 2);
        var near = cands.OrderBy(q => Vector3.Distance(q.pos, mid)).Take(Math.Max(1, cands.Count / 3)).ToList();
        var v = near[rng.Next(near.Count)]; VentRoom = v.room; VentNormal = v.n; Vent = v.pos;

        // Stairs: a straight flight in a room up to the room right above it, from each storey to the next. Not in the
        // kitchen, bathroom or vault, nor a room with stairs already, and (where there's a choice) not in the rooms with a
        // way in, the vent or the bathroom door. Down the middle of the room or along one side, whichever way keeps both
        // ends and both sides clear of doorways on both floors (and of the vent).
        for (int si = 0; si + 1 < Storeys.Count; si++)
        {
            Storey lo = Storeys[si], hi = Storeys[si + 1];
            bool Bad(Room r) => r == Vault || r == vaultFront || r == Kitchen || r == Bathroom || r.Stair;
            bool Busy(Room r) => r == EntryRoom || r == VentRoom || r == bathDoor || r == wr || r == sr;
            float len = Flight.Steps * Flight.Tread;
            var opts = new List<(Room a, Room b, bool ax, float lo0, float c, int dir, float score)>();
            for (int k = 0; k < lo.Rooms.Count; k++)
            {
                Room a = lo.Rooms[k], b = hi.Rooms[k];
                if (Bad(a) || Bad(b)) continue;
                foreach (bool ax0 in new[] { true, false })
                {
                    float r0 = ax0 ? a.X0 : a.Z0, r1 = ax0 ? a.X1 : a.Z1, q0 = ax0 ? a.Z0 : a.X0, q1 = ax0 ? a.Z1 : a.X1;
                    if (r1 - r0 < len + 5) continue;
                    float am0 = (r0 + r1) / 2;
                    foreach (float c0 in new[] { (q0 + q1) / 2, q0 + Flight.Half + .5f, q1 - Flight.Half - .5f })
                        for (int dir = -1; dir <= 1; dir += 2)
                        {
                            // How much is in the way round the flight, its foot and its landing.
                            float s0 = am0 - len / 2 - 4.5f, s1 = am0 + len / 2 + 4.5f, h = Flight.Half + 2.8f;
                            var zone = ax0 ? new Rect(s0, c0 - h, s1, c0 + h, 0) : new Rect(c0 - h, s0, c0 + h, s1, 0);
                            float bad = 0;
                            foreach (var st in new[] { lo, hi })
                                foreach (var hh in st.Holes)
                                {
                                    bool hit = hh.AlongX ? hh.A1 > zone.X0 && hh.A0 < zone.X1 && hh.At > zone.Z0 - .3f && hh.At < zone.Z1 + .3f
                                                         : hh.A1 > zone.Z0 && hh.A0 < zone.Z1 && hh.At > zone.X0 - .3f && hh.At < zone.X1 + .3f;
                                    if (hit) bad += 10;
                                }
                            if (lo == Main || hi == Main)
                                if (Vent.X > zone.X0 - 2 && Vent.X < zone.X1 + 2 && Vent.Z > zone.Z0 - 2 && Vent.Z < zone.Z1 + 2) bad += 10;
                            if (Busy(a) || Busy(b)) bad += 3;
                            opts.Add((a, b, ax0, am0 - len / 2, c0, dir, bad + (float)rng.NextDouble()));
                        }
                }
            }
            if (opts.Count == 0)
            {   // nowhere long enough: down the middle of the longest room it may go in
                var a = lo.Rooms.Where(r => !Bad(r) && !Bad(hi.Rooms[lo.Rooms.IndexOf(r)])).OrderByDescending(r => MathF.Max(r.X1 - r.X0, r.Z1 - r.Z0)).First();
                bool ax1 = a.X1 - a.X0 >= a.Z1 - a.Z0;
                opts.Add((a, hi.Rooms[lo.Rooms.IndexOf(a)], ax1, (ax1 ? (a.X0 + a.X1) : (a.Z0 + a.Z1)) / 2 - len / 2, ax1 ? (a.Z0 + a.Z1) / 2 : (a.X0 + a.X1) / 2, 1, 0));
            }
            var pick = opts.OrderBy(o => o.score).First();
            var (ra, rb) = (pick.a, pick.b); bool ax = pick.ax; float c = pick.c;
            var fl = new Flight { Lower = si, Upper = si + 1, AlongX = ax, Lo = pick.lo0, Hi = pick.lo0 + len, C = c, Dir = pick.dir, Y0 = lo.Y, Y1 = hi.Y };
            Flights.Add(fl); ra.Stair = rb.Stair = true;
            Rect Span(float a0, float a1, float h)
            {
                float s0 = MathF.Min(a0, a1), s1 = MathF.Max(a0, a1);
                return ax ? new(s0, c - h, s1, c + h, 0) : new(c - h, s0, c + h, s1, 0);
            }
            var well = Span(fl.Lo, fl.Hi, Flight.Half + .1f); hi.Well = (well.X0, well.Z0, well.X1, well.Z1);
            // Furniture keeps clear of the flight and its foot below, and of the stairwell and the landing at the top above.
            lo.Keep.Add(Span(fl.Bot - fl.Dir * 3.9f, fl.End + fl.Dir * .6f, Flight.Half + 1.7f));
            hi.Keep.Add(Span(fl.Bot - fl.Dir * 1.4f, fl.End + fl.Dir * 3.9f, Flight.Half + 2.1f));
            // And the whole width of the room stays clear from the foot (and the top) to the end wall, so there's always a
            // way round to the stairs rather than a pocket walled in by furniture.
            Rect Band(Room r, float a0, float a1)
            {
                float s0 = MathF.Max(MathF.Min(a0, a1), ax ? r.X0 : r.Z0), s1 = MathF.Min(MathF.Max(a0, a1), ax ? r.X1 : r.Z1);
                return ax ? new(s0, r.Z0, s1, r.Z1, 0) : new(r.X0, s0, r.X1, s1, 0);
            }
            lo.Keep.Add(Band(ra, fl.Bot - fl.Dir * 9, fl.Bot));
            hi.Keep.Add(Band(rb, fl.End, fl.End + fl.Dir * 9));
        }
    }

    /// <summary>The wall from s to e (wall centre to wall centre) between two rooms.</summary>
    void Opening(bool alongX, float at, float s, float e, float door)
    {
        int roll = rng.Next(100);
        // Museum galleries are joined by tall, grand archways (and the odd colonnade where a wall is left out).
        if (Museum) { if (roll < 25) { var o = new Hole(alongX, at, s, e, 0, 40); holes.Add(o); opens.Add(o); } else Doorway(alongX, at, s + 5f, e - 5f, 12f); return; }
        if (roll < 50) { var h = new Hole(alongX, at, s, e, 0, 40); holes.Add(h); opens.Add(h); }
        else if (roll < 85) Doorway(alongX, at, s + 2.2f, e - 2.2f, 10.5f);
        else Doorway(alongX, at, door - 2.4f, door + 2.4f, 9);
    }
    /// <summary>The vault door: a heavy steel door standing open a crack, swung out into the gallery in front.</summary>
    void VaultDoorway(float at, float mid)
    {
        Doorway(true, at, mid - VaultW / 2, mid + VaultW / 2, VaultH); vaultDoor = doorways[^1]; vaultHinge = rng.Next(2) == 0 ? 1 : -1;
        // Keep the gallery clear where the door stands, and wide open on the side you go round it.
        float hingeSide = 1.5f, freeSide = 5f;
        entryKeep.Add(new(mid - VaultW / 2 - (vaultHinge > 0 ? freeSide : hingeSide), at, mid + VaultW / 2 + (vaultHinge > 0 ? hingeSide : freeSide), at + 8.5f, 0));
    }
    /// <summary>Vault door width (and doorway), height, thickness, and how far it stands open in degrees: enough for the
    /// guard and the vacuums to squeeze round it, which a bunny can too.</summary>
    const float VaultW = 9, VaultH = 9.2f, VaultT = 1.2f, VaultOpen = 30;

    void VaultDoor(Hole h)
    {
        int s = vaultHinge; float a = VaultOpen * MathF.PI / 180, ca = MathF.Cos(a), sa = MathF.Sin(a);
        // The door swings out of the vault into the gallery (+z), hinged at one end of the doorway. Local x runs from the
        // hinge (-VaultW/2) to the free edge, local z through its thickness.
        float yaw = s > 0 ? MathF.PI + a : -a, yawDeg = yaw * 180 / MathF.PI, cy = MathF.Cos(yaw), sy = MathF.Sin(yaw);
        var hinge = new Vector2(s > 0 ? h.A1 : h.A0, h.At + Tw + .45f + VaultT / 2);
        var ctr = hinge + new Vector2(-s * ca, sa) * (VaultW / 2);
        float f = s < 0 ? 1 : -1; // the local z side that faces the gallery
        Vector3 D(float lx, float ly, float lz) => new(ctr.X + lx * cy + lz * sy, ly, ctr.Y - lx * sy + lz * cy);
        var r0 = new Vector3(0, yawDeg, 0); var rz = new Vector3(90, yawDeg, 0); var rx = new Vector3(90, yawDeg + 90, 0);
        const uint steel = 0x8A9098FF, plate = 0x9CA4ACFF, inner = 0x4A4E56FF, chrome = 0xD0D4D8FF;
        float H = VaultH - .1f;
        Vis(Shape.Box, D(0, H / 2, 0), new(VaultW - .1f, H, VaultT), steel, rot: r0);
        Vis(Shape.Box, D(0, H / 2, f * (VaultT / 2 + .05f)), new(VaultW - 1, H - 1, .1f), plate, rot: r0);
        Vis(Shape.Box, D(0, H / 2, -f * (VaultT / 2 + .05f)), new(VaultW - 1, H - 1, .1f), inner, rot: r0);
        // the big spoked wheel, the combination dial over it, and the locking bolts along the free edge
        float wz = f * (VaultT / 2 + .45f);
        Vis(Shape.Torus, D(.6f, 4.8f, wz), new(3.2f, .32f, 3.2f), chrome, rot: rz);
        Vis(Shape.Cylinder, D(.6f, 4.8f, f * (VaultT / 2 + .25f)), new(.7f, .6f, .7f), chrome, rot: rz);
        Vis(Shape.Box, D(.6f, 4.8f, wz), new(3f, .18f, .18f), chrome, rot: r0);
        Vis(Shape.Box, D(.6f, 4.8f, wz), new(.18f, 3f, .18f), chrome, rot: r0);
        Vis(Shape.Cylinder, D(.6f, 7.6f, f * (VaultT / 2 + .12f)), new(1.1f, .16f, 1.1f), 0xC9A24AFF, rot: rz);
        for (int k = 0; k < 4; k++) Vis(Shape.Cylinder, D(VaultW / 2 + .3f, 1.6f + k * 2.1f, 0), new(.55f, .7f, .55f), chrome, rot: rx);
        for (int k = 0; k < 2; k++) Vis(Shape.Cylinder, new(hinge.X, 2.2f + k * 4.6f, hinge.Y), new(.9f, 1.8f, .9f), inner);
        // Collision: a staircase of boxes along the slab (boxes can't turn), invisible.
        const int N = 9;
        for (int k = 0; k < N; k++)
        {
            float l0 = -VaultW / 2 + k * VaultW / N, l1 = l0 + VaultW / N;
            var ps = new[] { D(l0, 0, -VaultT / 2), D(l0, 0, VaultT / 2), D(l1, 0, -VaultT / 2), D(l1, 0, VaultT / 2) };
            Block(new(ps.Min(p => p.X), 0, ps.Min(p => p.Z)), new(ps.Max(p => p.X), H, ps.Max(p => p.Z)), 0, visible: false);
        }
        // a red security lamp over the doorway, on the gallery side
        Vis(Shape.Sphere, new((h.A0 + h.A1) / 2, VaultH + 2, h.At + Tw + .5f), new(.7f, .7f, .7f), 0xFF4A3AFF, true);
        Lamps.Add(new Lamp { Pos = new((h.A0 + h.A1) / 2, VaultH + 1.5f, h.At + 2f), Color = new(.9f, .2f, .15f), Radius = 9 });
    }

    void Doorway(bool alongX, float at, float a0, float a1, float top)
    {
        var h = new Hole(alongX, at, a0, a1, 0, top); holes.Add(h); doorways.Add(h);
        // Wall decoration stops exactly at the frame's outer edge, so there's no slit where trim ends show.
        decoHoles.Add(new(alongX, at, a0 - .3f, a1 + .3f, 0, top + .3f));
    }
    /// <summary>The doorways, and the knocked-through walls, between this room and the rooms beside it.</summary>
    public (int doors, int open) Joins(Room r)
    {
        bool On(Hole h) => h.AlongX
            ? h.At > 0 && h.At < HouseD && (MathF.Abs(h.At - r.Z0) < 2.5f || MathF.Abs(h.At - r.Z1) < 2.5f) && h.A0 < r.X1 && h.A1 > r.X0
            : h.At > 0 && h.At < W && (MathF.Abs(h.At - r.X0) < 2.5f || MathF.Abs(h.At - r.X1) < 2.5f) && h.A0 < r.Z1 && h.A1 > r.Z0;
        var s = Storeys[r.Floor];
        return (s.Doorways.Count(On), s.Opens.Count(On));
    }
    bool IsOpen(bool alongX, float at, float mid) => opens.Any(h => h.AlongX == alongX && MathF.Abs(h.At - at) < .01f && h.A0 < mid && h.A1 > mid);

    List<Hole> HolesOn(bool alongX, float at, bool deco)
    {
        var l = holes.Where(h => h.AlongX == alongX && MathF.Abs(h.At - at) < .01f).ToList();
        if (deco) l.AddRange(decoHoles.Where(h => h.AlongX == alongX && MathF.Abs(h.At - at) < .01f));
        return l;
    }

    /// <summary>A wall rectangle minus any holes, as smaller rectangles.</summary>
    static List<(float a0, float a1, float y0, float y1)> Cut(float a0, float a1, float y0, float y1, IReadOnlyList<Hole>? hs)
    {
        var res = new List<(float, float, float, float)>();
        var hl = hs?.Where(h => h.A1 > a0 && h.A0 < a1 && h.Y1 > y0 && h.Y0 < y1).ToList() ?? new();
        if (hl.Count == 0) { res.Add((a0, a1, y0, y1)); return res; }
        var xs = new List<float> { a0, a1 };
        foreach (var h in hl) { xs.Add(Math.Clamp(h.A0, a0, a1)); xs.Add(Math.Clamp(h.A1, a0, a1)); }
        xs = xs.Distinct().OrderBy(q => q).ToList();
        for (int i = 0; i + 1 < xs.Count; i++)
        {
            float s0 = xs[i], s1 = xs[i + 1], mid = (s0 + s1) / 2; if (s1 - s0 < .01f) continue;
            float y = y0;
            foreach (var h in hl.Where(h => h.A0 < mid && h.A1 > mid).OrderBy(h => h.Y0))
            {
                if (h.Y0 > y) res.Add((s0, s1, y, h.Y0));
                y = MathF.Max(y, h.Y1);
            }
            if (y < y1) res.Add((s0, s1, y, y1));
        }
        return res;
    }

    /// <summary>A flat piece laid on a wall face. Off is the distance of its centre in front of the face.</summary>
    void Slab(bool alongX, float face, float inward, float a0, float a1, float y0, float y1, float off, float th, uint col, IReadOnlyList<Hole>? hs = null, bool glow = false)
    {
        float o = face + inward * off;
        foreach (var (s0, s1, t0, t1) in Cut(a0, a1, y0, y1, hs))
        {
            var c = alongX ? new Vector3((s0 + s1) / 2, (t0 + t1) / 2, o) : new Vector3(o, (t0 + t1) / 2, (s0 + s1) / 2);
            var sz = alongX ? new Vector3(s1 - s0, t1 - t0, th) : new Vector3(th, t1 - t0, s1 - s0);
            Prims.Add(new Prim(Shape.Box, c, sz, col, glow));
        }
    }

    void SolidWall(bool alongX, float at, float half, float a0, float a1)
    {
        // Up to the floor slab above, or (on the top storey) well out of reach of a climbing bunny.
        foreach (var (s0, s1, t0, t1) in Cut(a0, a1, 0, cur.Top ? 40 : StoreyH, HolesOn(alongX, at, false)))
            Block(alongX ? new(s0, t0, at - half) : new(at - half, t0, s0), alongX ? new(s1, t1, at + half) : new(at + half, t1, s1), 0, visible: false);
    }

    /// <summary>Lines the inside edges of a hole so you can't see into the wall.</summary>
    /// <remarks>The lining stands a little proud of the cut edges (into the opening) and a little short of the wall faces,
    /// so it never shares a plane with the wallpaper, door leaves or frames; shared planes flicker (z-fighting).</remarks>
    void Reveal(Hole h, float thick, uint col)
    {
        const float In = .03f; float depth = thick + .1f; // pokes just past both wall faces, hiding every cut edge
        void Bx(float a0, float a1, float y0, float y1) =>
            Vis(Shape.Box, h.AlongX ? new((a0 + a1) / 2, (y0 + y1) / 2, h.At) : new(h.At, (y0 + y1) / 2, (a0 + a1) / 2), h.AlongX ? new(a1 - a0, y1 - y0, depth) : new(depth, y1 - y0, a1 - a0), col);
        Bx(h.A0 - .08f, h.A0 + In, h.Y0, h.Y1); Bx(h.A1 - In, h.A1 + .08f, h.Y0, h.Y1); Bx(h.A0 - .08f, h.A1 + .08f, h.Y1 - In, h.Y1 + .08f);
        if (h.Y0 > 0) Bx(h.A0 - .08f, h.A1 + .08f, h.Y0 - .08f, h.Y0 + In);
    }

    // ---- house ---------------------------------------------------------------------------
    /// <summary>A rectangle minus the stairwell (if any, and if it overlaps), as up to four rectangles.</summary>
    static IEnumerable<(float x0, float z0, float x1, float z1)> Minus(float x0, float z0, float x1, float z1, (float x0, float z0, float x1, float z1)? hole)
    {
        if (hole is not { } h || h.x0 >= x1 || h.x1 <= x0 || h.z0 >= z1 || h.z1 <= z0) { yield return (x0, z0, x1, z1); yield break; }
        if (h.x0 > x0) yield return (x0, z0, h.x0, z1);
        if (h.x1 < x1) yield return (h.x1, z0, x1, z1);
        float cx0 = MathF.Max(x0, h.x0), cx1 = MathF.Min(x1, h.x1);
        if (h.z0 > z0) yield return (cx0, z0, cx1, h.z0);
        if (h.z1 < z1) yield return (cx0, h.z1, cx1, z1);
    }

    void BuildHouse()
    {
        bool cellar = cur.Kind == Tier.Basement, marble = Museum && cur.Kind is Tier.Main or Tier.Upstairs, basement = Storeys[0].Kind == Tier.Basement;
        var well = cur.Well;
        // A piece of floor, cut round the stairwell if there is one; gx and gz are the joints left between pieces.
        void Floor(float x0, float z0, float x1, float z1, float gx, float gz, uint col)
        {
            foreach (var (a0, b0, a1, b1) in Minus(x0, z0, x1, z1, well))
                if (a1 - a0 > gx + .05f && b1 - b0 > gz + .05f) Vis(Shape.Box, new((a0 + a1) / 2, -.15f, (b0 + b1) / 2), new(a1 - a0 - gx, .3f, b1 - b0 - gz), col);
        }
        // Floorboards run along X in staggered lengths, stained per room. Museum galleries get chequered marble instead, and
        // cellars stone flags.
        foreach (var room in cur.Rooms)
        {
            float rx0 = ColStart(room.Col), rx1 = ColEnd(room.Col), rz0 = RowStart(room.Row), rz1 = RowEnd(room.Row);
            if (marble || room.T.Tiles || cellar)
            {
                // Big chequered marble in the museum; a kitchen's quarry tiles, or a bathroom's smaller ones, in a house.
                float T = cellar ? 3f : Museum ? 2.5f : room == Bathroom ? 1.6f : 2.2f; uint light = Museum ? 0x6E6A62FF : room == Bathroom ? 0xE4E2DAFF : 0xD8CDB4FF;
                for (float x = rx0; x < rx1 - .01f; x += T) for (float z = rz0; z < rz1 - .01f; z += T)
                {
                    float x1 = MathF.Min(rx1, x + T), z1 = MathF.Min(rz1, z + T); bool dark = ((int)MathF.Round(x / T) + (int)MathF.Round(z / T)) % 2 == 0;
                    Floor(x, z, x1, z1, .05f, .05f, cellar ? Shade(room.T.Floor, R(.8f, 1.25f)) : Shade(dark ? (Museum ? Shade(room.T.Floor, .55f) : room.T.Floor) : light, R(.95f, 1.04f)));
                }
                continue;
            }
            for (float z = rz0; z < rz1; z += 1.5f)
            {
                float x = rx0 - R(0, 6);
                while (x < rx1)
                {
                    float len = R(6, 11), a = Math.Max(rx0, x), b = Math.Min(rx1, x + len), z1 = Math.Min(rz1, z + 1.47f);
                    if (b > a + .1f && z1 > z + .05f) Floor(a, z, b, z1, .04f, 0, Shade(room.T.Floor, R(.82f, 1.12f)));
                    x += len;
                }
            }
        }
        if (cur == Main)
        {
            // Ground (stopping at the walls if there's a basement under the house), the edge of the grounds, then the
            // house's four outside walls (with their ways in cut through).
            if (!basement) Block(new(MinX - 5, -2, MinZ - 5), new(MaxX + 5, 0, D + 5), 0, visible: false);
            else
            {
                Block(new(MinX - 5, -2, MinZ - 5), new(MaxX + 5, 0, -1), 0, visible: false);
                Block(new(MinX - 5, -2, HouseD + 1), new(MaxX + 5, 0, D + 5), 0, visible: false);
                Block(new(MinX - 5, -2, -1), new(-1, 0, HouseD + 1), 0, visible: false);
                Block(new(W + 1, -2, -1), new(MaxX + 5, 0, HouseD + 1), 0, visible: false);
            }
            Block(new(MinX - 1, 0, MinZ - 1), new(MinX, 40, D + 1), 0, visible: false);
            Block(new(MaxX, 0, MinZ - 1), new(MaxX + 1, 40, D + 1), 0, visible: false);
            Block(new(MinX - 1, 0, MinZ - 1), new(MaxX + 1, 40, MinZ), 0, visible: false);
            Block(new(MinX - 1, 0, D), new(MaxX + 1, 40, D + 1), 0, visible: false);
        }
        // Every storey but a ground floor on the ground stands on a slab (with the stairwell cut out of it)...
        if (cur != Main || basement)
            foreach (var (a0, b0, a1, b1) in Minus(-1, -1, W + 1, HouseD + 1, well)) Block(new(a0, -1, b0), new(a1, 0, b1), 0, visible: false);
        // ...and every storey with another above it has a ceiling: plaster, or bare stone in a cellar.
        if (!cur.Top)
        {
            var up = Storeys[cur.Index + 1].Well;
            foreach (var room in cur.Rooms)
                foreach (var (a0, b0, a1, b1) in Minus(ColStart(room.Col), RowStart(room.Row), ColEnd(room.Col), RowEnd(room.Row), up))
                    Vis(Shape.Box, new((a0 + a1) / 2, WallH + .36f, (b0 + b1) / 2), new(a1 - a0, .68f, b1 - b0), cellar ? Shade(room.T.Paper, .8f) : Museum ? 0xD8D0C0FFu : 0xC8BEA8FFu);
        }
        // Under the roof, collar beams cross each attic room overhead.
        if (cur.Kind == Tier.Attic)
            foreach (var room in cur.Rooms)
            {
                bool longX = room.X1 - room.X0 >= room.Z1 - room.Z0; float a0 = longX ? room.X0 : room.Z0, a1 = longX ? room.X1 : room.Z1;
                for (float a = a0 + 2.5f; a < a1 - 2; a += 5)
                    Vis(Shape.Box, longX ? new(a, 13.9f, (room.Z0 + room.Z1) / 2) : new((room.X0 + room.X1) / 2, 13.9f, a), longX ? new(.5f, .6f, room.Z1 - room.Z0 - .1f) : new(room.X1 - room.X0 - .1f, .6f, .5f), 0x4A3828FF);
            }
        SolidWall(true, HouseD + .5f, .5f, -1, W + 1);
        SolidWall(true, -.5f, .5f, -1, W + 1);
        SolidWall(false, -.5f, .5f, -1, HouseD + 1);
        SolidWall(false, W + .5f, .5f, -1, HouseD + 1);
        for (int c = 1; c < cols; c++) for (int r = 0; r < rows; r++)
        {
            SolidWall(false, ColStart(c), Tw, RowStart(r), RowEnd(r));
            if (cur.Top && !IsOpen(false, ColStart(c), (RowStart(r) + RowEnd(r)) / 2)) Vis(Shape.Box, new(ColStart(c), WallH + .1f, (RowStart(r) + RowEnd(r)) / 2), new(.7f, .2f, RowEnd(r) - RowStart(r)), 0x4A3428FF);
        }
        for (int r = 1; r < rows; r++) for (int c = 0; c < cols; c++)
        {
            SolidWall(true, RowStart(r), Tw, ColStart(c), ColEnd(c));
            if (cur.Top && !IsOpen(true, RowStart(r), (ColStart(c) + ColEnd(c)) / 2)) Vis(Shape.Box, new((ColStart(c) + ColEnd(c)) / 2, WallH + .1f, RowStart(r)), new(ColEnd(c) - ColStart(c), .2f, .7f), 0x4A3428FF);
        }
        // Where a wall was knocked through: timber posts where it met other walls, a beam overhead, and a strip where the floors meet.
        var posts = new HashSet<(int, int)>();
        foreach (var h in opens)
        {
            Vector3 P(float a) => h.AlongX ? new(a, 0, h.At) : new(h.At, 0, a);
            foreach (var end in new[] { P(h.A0), P(h.A1) })
                if (posts.Add(((int)MathF.Round(end.X * 10), (int)MathF.Round(end.Z * 10))))
                {
                    if (Museum)
                    {   // a marble column on a square base
                        Block(end + new Vector3(-.45f, 0, -.45f), end + new Vector3(.45f, WallH, .45f), 0, visible: false);
                        Vis(Shape.Box, end + new Vector3(0, .4f, 0), new(1.3f, .8f, 1.3f), 0xB8B0A4FF);
                        Vis(Shape.Cylinder, end + new Vector3(0, WallH / 2, 0), new(1f, WallH - 1.6f, 1f), 0xE4DED2FF);
                        Vis(Shape.Box, end + new Vector3(0, WallH - .4f, 0), new(1.3f, .8f, 1.3f), 0xB8B0A4FF);
                        continue;
                    }
                    Block(end + new Vector3(-.45f, 0, -.45f), end + new Vector3(.45f, WallH, .45f), 0x6A4A32FF);
                    Vis(Shape.Box, end + new Vector3(0, .25f, 0), new(1.1f, .5f, 1.1f), 0x4A3428FF);
                    Vis(Shape.Box, end + new Vector3(0, 3.3f, 0), new(1.05f, .27f, 1.05f), 0xA07B4AFF); // a touch taller than the wall trim, so their tops don't share a plane
                }
            var mid = P((h.A0 + h.A1) / 2); float len = h.A1 - h.A0;
            Vis(Shape.Box, mid + new Vector3(0, WallH - .3f, 0), h.AlongX ? new(len, .6f, .6f) : new(.6f, .6f, len), Museum ? 0xB8B0A4FF : 0x6A4A32FF);
            if (!Museum) Vis(Shape.Box, mid + new Vector3(0, -.14f, 0), h.AlongX ? new(len, .3f, .5f) : new(.5f, .3f, len), 0x4A3428FF);
        }

        foreach (var room in cur.Rooms)
        {
            int c = room.Col, r = room.Row;
            var xc = room.Xi.Select(i => cellX[i] + Cell / 2).ToList(); var zc = room.Zi.Select(j => cellZ[j] + Cell / 2).ToList();
            Face(false, room.X0, 1, c == 0 ? -.5f : ColStart(c), room.Z0, room.Z1, room.T, zc, c == 0);
            Face(false, room.X1, -1, c == cols - 1 ? W + .5f : ColEnd(c), room.Z0, room.Z1, room.T, zc, c == cols - 1);
            Face(true, room.Z0, 1, r == 0 ? -.5f : RowStart(r), room.X0, room.X1, room.T, xc, r == 0);
            Face(true, room.Z1, -1, r == rows - 1 ? HouseD + .5f : RowEnd(r), room.X0, room.X1, room.T, xc, r == rows - 1);
        }
        foreach (var h in doorways)
        {
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                // The frame laps a little into the opening so its edge never lines up with the cut wallpaper (which flickers).
                bool vault = h == vaultDoor; float face = h.At + sgn * Tw; uint frame = vault ? 0x6A7078FF : Museum ? 0xD8D0C0FF : 0xA07B4AFF;
                Slab(h.AlongX, face, sgn, h.A0 - .3f, h.A0 + .06f, 0, h.Y1 + .3f, .08f, .22f, frame);
                Slab(h.AlongX, face, sgn, h.A1 - .06f, h.A1 + .3f, 0, h.Y1 + .3f, .08f, .22f, frame);
                Slab(h.AlongX, face, sgn, h.A0 - .3f, h.A1 + .3f, h.Y1 - .06f, h.Y1 + .3f, .08f, .22f, frame);
                if (vault)
                {   // a thick steel surround
                    Slab(h.AlongX, face, sgn, h.A0 - 1.3f, h.A0 - .3f, 0, h.Y1 + 1.3f, .12f, .4f, 0x50565EFF);
                    Slab(h.AlongX, face, sgn, h.A1 + .3f, h.A1 + 1.3f, 0, h.Y1 + 1.3f, .12f, .4f, 0x50565EFF);
                    Slab(h.AlongX, face, sgn, h.A0 - .3f, h.A1 + .3f, h.Y1 + .3f, h.Y1 + 1.3f, .12f, .4f, 0x50565EFF);
                }
                else if (Museum)
                {   // pilasters either side and a keystone over the arch
                    Slab(h.AlongX, face, sgn, h.A0 - 1.1f, h.A0 - .3f, 0, h.Y1 + .3f, .1f, .3f, 0xC8C0B0FF);
                    Slab(h.AlongX, face, sgn, h.A1 + .3f, h.A1 + 1.1f, 0, h.Y1 + .3f, .1f, .3f, 0xC8C0B0FF);
                    float m = (h.A0 + h.A1) / 2;
                    Slab(h.AlongX, face, sgn, m - .6f, m + .6f, h.Y1 - .2f, h.Y1 + 1.1f, .14f, .36f, 0xE4DED2FF);
                }
            }
            Reveal(h, Tw * 2, h == vaultDoor ? 0x50565EFF : Museum ? 0xC8C0B0FF : 0x8A6A3FFF);
        }
        if (vaultDoor is Hole vd && Vault?.Floor == cur.Index) VaultDoor(vd);
        foreach (var f in Flights) { if (f.Lower == cur.Index) Stairs(f); if (f.Upper == cur.Index) Banisters(f); }

        if (cur != Main) return;
        Vis(Shape.Box, Vent + new Vector3(0, .03f, 0), new(3, .1f, 3), 0x2B2F33FF);
        for (int i = -3; i <= 3; i++) Vis(Shape.Box, Vent + new Vector3(i * .4f, .1f, 0), new(.12f, .1f, 2.6f), 0x8FF0C0FF, true);
        Lamps.Add(new Lamp { Pos = Vent + new Vector3(0, 1.4f, 0), Color = new(.25f, .9f, .6f), Radius = 8 });
    }

    // ---- stairs ------------------------------------------------------------------------------
    /// <summary>A flight, on the storey it climbs from: solid steps (shallow enough to walk up) with a runner up the middle,
    /// strings along both sides and a handrail on posts.</summary>
    void Stairs(Flight f)
    {
        uint wood = Museum ? 0xB8B0A4FFu : Workshop ? 0x7A4A2EFFu : 0x6A4A32FFu, run = Museum ? 0x7A2A2AFFu : Workshop ? 0x2E6A3AFFu : Pick(Cloths), rail = Museum ? 0xB98B3EFFu : 0x4A3428FFu;
        float rise = StoreyH / Flight.Steps;
        for (int k = 0; k < Flight.Steps; k++)
        {
            float a0 = f.Bot + f.Dir * k * Flight.Tread, a1 = a0 + f.Dir * Flight.Tread, top = (k + 1) * rise;
            var p = f.P(MathF.Min(a0, a1), 0, -Flight.Half); var q = f.P(MathF.Max(a0, a1), top, Flight.Half);
            Block(p, q, Shade(wood, k % 2 == 0 ? 1 : .92f));
            Vis(Shape.Box, f.P((a0 + a1) / 2, top + .025f), f.AlongX ? new(Flight.Tread, .05f, 2.6f) : new(2.6f, .05f, Flight.Tread), run);
            if (k % 6 == 3) for (int s = -1; s <= 1; s += 2)
                Vis(Shape.Box, f.P((a0 + a1) / 2, top + 1.6f, s * (Flight.Half - .18f)), new(.16f, 3.2f, .16f), rail);
        }
        float L = f.Len, H = StoreyH, slope = MathF.Sqrt(L * L + H * H), deg = MathF.Atan2(H, L) * 180 / MathF.PI, am = (f.Lo + f.Hi) / 2;
        var rot = f.AlongX ? new Vector3(0, 0, f.Dir * deg) : new Vector3(-f.Dir * deg, 0, 0);
        Vector3 Long(float len, float h, float w) => f.AlongX ? new(len, h, w) : new(w, h, len);
        for (int s = -1; s <= 1; s += 2)
        {
            Vis(Shape.Box, f.P(am, H / 2 + .2f, s * (Flight.Half + .17f)), Long(slope + .8f, 1.2f, .3f), rail, rot: rot);   // string
            Vis(Shape.Box, f.P(am, H / 2 + 3.3f, s * (Flight.Half - .18f)), Long(slope, .26f, .3f), rail, rot: rot);      // handrail
        }
    }
    /// <summary>Round the stairwell on the storey above: a solid balustrade along both sides and across the bottom end,
    /// open at the top of the flight.</summary>
    void Banisters(Flight f)
    {
        uint wood = Museum ? 0xD8D0C0FFu : 0x6A4A32FFu, dark = Museum ? 0xB8B0A4FFu : 0x4A3428FFu;
        const float h = 3.6f; float o = Flight.Half + .1f, e = f.Bot - f.Dir * .3f;
        void Solid(float a0, float a1, float c0, float c1) { var p = f.P(MathF.Min(a0, a1), 0, c0); var q = f.P(MathF.Max(a0, a1), h, c1); Block(Vector3.Min(p, q), Vector3.Max(p, q), 0, visible: false); }
        void Bx(float a0, float a1, float y0, float y1, float c0, float c1, uint col)
        { var p = f.P(MathF.Min(a0, a1), y0, c0); var q = f.P(MathF.Max(a0, a1), y1, c1); Vis(Shape.Box, (p + q) / 2, Vector3.Abs(q - p), col); }
        for (int s = -1; s <= 1; s += 2)
        {
            float c0 = s < 0 ? -o - .3f : o, c1 = s < 0 ? -o : o + .3f, cm = (c0 + c1) / 2;
            Solid(e, f.End, c0, c1);
            Bx(e, f.End, h - .25f, h, cm - .16f, cm + .16f, wood);           // top rail
            Bx(e, f.End, 0, .25f, cm - .13f, cm + .13f, dark);               // bottom rail
            for (float a = MathF.Min(e, f.End) + .8f; a < MathF.Max(e, f.End) - .5f; a += .8f) Bx(a - .07f, a + .07f, .2f, h - .1f, cm - .07f, cm + .07f, dark);
            foreach (float a in new[] { e, f.End }) Bx(a - .27f, a + .27f, 0, h + .3f, cm - .27f, cm + .27f, wood); // newel posts
        }
        // across the bottom end of the well
        Solid(e - f.Dir * .3f, e, -o - .3f, o + .3f);
        float em = e - f.Dir * .15f;
        Bx(em - .16f, em + .16f, h - .25f, h, -o, o, wood); Bx(em - .13f, em + .13f, 0, .25f, -o, o, dark);
        for (float c = -o + .6f; c < o - .3f; c += .8f) Bx(em - .07f, em + .07f, .2f, h - .1f, c - .07f, c + .07f, dark);
    }

    /// <summary>Cellars have no windows (they're underground) and no pictures; attics have windows but nothing on the walls.</summary>
    bool Windows => cur.Kind != Tier.Basement;
    bool Pictures => cur.Kind is Tier.Main or Tier.Upstairs;
    /// <summary>Wallpaper, panelling and either moonlit windows (outer walls) or paintings on one face of one room.</summary>
    void Face(bool alongX, float face, float inward, float at, float a0, float a1, Theme th, IEnumerable<float> centres, bool outer)
    {
        var real = HolesOn(alongX, at, false); var deco = HolesOn(alongX, at, true);
        void V(float b0, float b1, float y0, float y1, float off, float thk, uint c, bool glow = false) => Slab(alongX, face, inward, b0, b1, y0, y1, off, thk, c, deco, glow);
        Slab(alongX, face, inward, a0, a1, 0, WallH, -.12f, .24f, th.Paper, real);
        if (Museum) { MuseumFace(alongX, face, inward, a0, a1, th, centres, outer, deco, V); return; }
        for (float a = a0 + 1; a < a1 - .45f; a += 2) V(a - .45f, a + .45f, 3.3f, WallH, 0, .04f, th.Stripe);
        V(a0, a1, 0, 3.2f, 0, .1f, th.Panel);
        for (float a = a0 + 1.5f; a < a1 - 1.1f; a += 3) V(a - 1.1f, a + 1.1f, .7f, 2.7f, .04f, .06f, Shade(th.Panel, 1.25f));
        V(a0, a1, 3.19f, 3.41f, .04f, .2f, th.Trim);
        V(a0, a1, 0, .4f, .04f, .2f, Shade(th.Panel, .7f));
        foreach (float a in centres)
        {
            if (deco.Any(h => h.A1 > a - 2.5f && h.A0 < a + 2.5f && h.Y1 > 5.5f)) continue;
            if (outer && Windows && rng.Next(3) > 0)
            {   // moonlit window
                Views.Add(new View { AlongX = alongX, Face = face, Inward = inward, A0 = a - 2.3f, A1 = a + 2.3f, Y0 = 6.1f, Window = true, Floor = cur.Index });
                V(a - 2.3f, a + 2.3f, 6.1f, 12.5f, .02f, .16f, 0xC9B08AFF);
                for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j++)
                    V(a + i * 1.05f - .975f, a + i * 1.05f + .975f, 9.3f + j * 2 - .9f, 9.3f + j * 2 + .9f, .08f, .1f, 0x5F86B8FF, true);
            }
            else if (Pictures && (outer || rng.Next(2) == 0))
            {   // small abstract painting: stacked colour bands (hung after the furniture, if there's room)
                float pa = a; uint c = Pick(Cloths);
                Views.Add(new View { AlongX = alongX, Face = face, Inward = inward, A0 = a - 1.76f, A1 = a + 1.76f, Y0 = 7.1f, Floor = cur.Index, Draw = () =>
                {
                    V(pa - 1.76f, pa + 1.76f, 7.1f, 9.9f, .04f, .2f, 0xB98B3EFF); // edges clear of the wallpaper stripes
                    for (int i = 0; i < 3; i++) V(pa - 1.45f, pa + 1.45f, 7.7f + i * .8f - .39f, 7.7f + i * .8f + .39f, .12f, .1f, Shade(c, .7f + i * .4f));
                } });
            }
        }
    }

    delegate void FaceSlab(float b0, float b1, float y0, float y1, float off, float thk, uint c, bool glow = false);

    /// <summary>Gallery walls: plain paint above a dado, a picture rail, and big gilt-framed paintings with picture lights.</summary>
    void MuseumFace(bool alongX, float face, float inward, float a0, float a1, Theme th, IEnumerable<float> centres, bool outer, List<Hole> deco, FaceSlab V)
    {
        V(a0, a1, 0, 3.6f, 0, .1f, th.Panel);
        V(a0, a1, 3.55f, 3.8f, .04f, .2f, th.Trim);
        V(a0, a1, 0, .5f, .04f, .2f, Shade(th.Panel, .6f));
        V(a0, a1, 13.2f, 13.45f, .04f, .16f, th.Trim);
        V(a0, a1, 14.3f, WallH - .03f, .02f, .3f, 0xD8D0C0FF); // cornice, just under the wall top
        if (th == VaultTheme)
        {   // bare riveted steel plates: no windows, no paintings
            for (float a = a0 + 3.3f; a < a1 - 1; a += 3.3f)
            {
                if (deco.Any(h => h.A1 > a - .4f && h.A0 < a + .4f)) continue;
                V(a - .12f, a + .12f, 3.8f, 13.2f, .05f, .08f, Shade(th.Paper, .75f));
                for (float y = 4.6f; y < 13; y += 1.6f) Vis(Shape.Sphere, alongX ? new(a, y, face + inward * .12f) : new(face + inward * .12f, y, a), new(.22f, .22f, .22f), Shade(th.Trim, .9f));
            }
            return;
        }
        Vector3 At(float a, float y, float off) => alongX ? new(a, y, face + inward * off) : new(face + inward * off, y, a);
        Vector3 Flat(float w, float h, float d) => alongX ? new(w, h, d) : new(d, h, w);
        foreach (float a in centres)
        {
            if (deco.Any(h => h.A1 > a - 3.4f && h.A0 < a + 3.4f && h.Y1 > 5.5f)) continue;
            if (outer && Windows && rng.Next(3) == 0)
            {   // tall moonlit window
                Views.Add(new View { AlongX = alongX, Face = face, Inward = inward, A0 = a - 2.4f, A1 = a + 2.4f, Y0 = 5.4f, Window = true, Floor = cur.Index });
                V(a - 2.4f, a + 2.4f, 5.4f, 12.8f, .02f, .16f, 0xD8D0C0FF);
                for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j++)
                    V(a + i * 1.05f - .975f, a + i * 1.05f + .975f, 9.1f + j * 2.3f - 1.05f, 9.1f + j * 2.3f + 1.05f, .08f, .1f, 0x5F86B8FF, true);
                continue;
            }
            if (!Pictures) continue;
            bool portrait = rng.Next(2) == 0; float hw = portrait ? 1.9f : 3f, y0 = 5.6f, y1 = portrait ? 11.2f : 10.2f;
            // Hung after the exhibits are placed, if nothing tall ended up in front of it.
            Views.Add(new View { AlongX = alongX, Face = face, Inward = inward, A0 = a - hw - .35f, A1 = a + hw + .35f, Y0 = y0 - .35f, Floor = cur.Index, Draw = () => Painting(a, portrait, hw, y0, y1) });
        }
        void Painting(float a, bool portrait, float hw, float y0, float y1)
        {
            V(a - hw - .35f, a + hw + .35f, y0 - .35f, y1 + .35f, .04f, .22f, 0xC8A040FF);   // gilt frame
            V(a - hw - .12f, a + hw + .12f, y0 - .12f, y1 + .12f, .1f, .14f, 0x8A6A2AFF);
            if (portrait)
            {
                V(a - hw, a + hw, y0, y1, .14f, .1f, Shade(Pick(Cloths), .45f));
                Vis(Shape.Sphere, At(a, y0 + 1.5f, .2f), Flat(2.6f, 2.2f, .1f), Shade(Pick(Cloths), .9f));   // shoulders
                Vis(Shape.Sphere, At(a, y0 + 3.3f, .22f), Flat(1.3f, 1.65f, .1f), 0xE8C8A8FF);               // face
                Vis(Shape.Sphere, At(a, y0 + 3.9f, .21f), Flat(1.5f, 1f, .1f), Pick(new uint[] { 0x3A2418FF, 0x8A5A2AFF, 0xD8C890FF, 0x1A1A1AFF })); // hair
            }
            else
            {   // landscape: sky, hills, a field, and a sun or moon
                V(a - hw, a + hw, y0 + 2.4f, y1, .14f, .1f, Pick(new uint[] { 0x6A9AC8FF, 0xE0A070FF, 0x2A3A6AFF }));
                V(a - hw, a + hw, y0 + 1.2f, y0 + 2.4f, .15f, .1f, Shade(0x4A7A4AFF, R(.8f, 1.2f)));
                V(a - hw, a + hw, y0, y0 + 1.2f, .15f, .1f, Pick(new uint[] { 0xC8A850FF, 0x5A8A4AFF, 0x6A5A3AFF }));
                Vis(Shape.Sphere, At(a + R(-hw + .8f, hw - .8f), y0 + 3.6f, .21f), Flat(.9f, .9f, .08f), 0xF8E8B0FF, true);
            }
            // brass picture light
            Vis(Shape.Box, At(a, y1 + .75f, .5f), Flat(hw * 1.1f, .22f, .3f), 0xB98B3EFF);
            Vis(Shape.Box, At(a, y1 + .6f, .55f), Flat(hw * 1.05f, .08f, .22f), 0xFFE0A0FF, true);
        }
    }

    // ---- front of the house and garden -----------------------------------------------------
    void BuildFront()
    {
        float F = HouseD + 1, I = HouseD, fz = HouseD + .5f, dx = DoorX, wx = WindowX;
        var real = HolesOn(true, fz, false); var all = HolesOn(true, fz, true);
        // The workshop is the same house dressed for the North Pole: red-painted boards, snow on the eaves, white trim.
        bool ws = Workshop;
        uint brick = ws ? WsRed : 0x6E3A2EFFu, mortar = ws ? 0x6E1E1CFFu : 0x4A2A24FFu, cream = ws ? 0xF4F0E8FFu : 0xD8D0C0FFu, door = ws ? 0x2E5A3AFFu : 0x2F4A3AFFu, eaves = ws ? Snow : 0x2E2630FFu;
        const uint stone = 0x8A8478FF, brass = 0xE2B34CFF;
        var et = EntryRoom.T;

        // Brick facade (painted boards at the workshop).
        Slab(true, F, 1, -1, W + 1, 0, 15.4f, -.12f, .24f, brick, real);
        for (float y = 2.2f; y < 15; y += 1.1f) Slab(true, F, 1, -1.02f, W + 1.02f, y - .05f, y + .05f, .01f, .04f, mortar, all);
        Slab(true, F, 1, -1.02f, W + 1.02f, 0, 1.1f, .06f, .16f, stone, all);
        Slab(true, F, 1, -1.5f, W + 1.5f, 14.8f, 15.8f, .25f, .5f, eaves);
        Vis(Shape.Box, new(W / 2, 15.5f, fz), new(W + 2.3f, .3f, 1.3f), eaves);
        if (ws) FairyLights(true, F + .45f, -1, W + 1, 14.45f);
        for (int i = 0; i < Nx; i++)
        {
            float a = cellX[i] + Cell / 2; if (all.Any(h => h.A1 > a - 2.6f && h.A0 < a + 2.6f && h.Y1 > 5.5f)) continue;
            Slab(true, F, 1, a - 2.3f, a + 2.3f, 6.1f, 12.5f, .04f, .16f, cream);
            for (int p = -1; p <= 1; p += 2) for (int q = -1; q <= 1; q++)
                Slab(true, F, 1, a + p * 1.05f - .975f, a + p * 1.05f + .975f, 9.3f + q * 2 - .9f, 9.3f + q * 2 + .9f, .1f, .1f, 0x3E5578FF);
            Slab(true, F, 1, a - 2.6f, a + 2.6f, 5.85f, 6.15f, .2f, .5f, stone);
        }

        // Front door, outside and in, with a letterbox big enough for a dust bunny.
        void LetterboxTrim(float face, float inward)
        {
            Slab(true, face, inward, dx - 1.5f, dx + 1.5f, 5.25f, 5.5f, .14f, .08f, brass); Slab(true, face, inward, dx - 1.5f, dx + 1.5f, 3.8f, 4.05f, .14f, .08f, brass);
            Slab(true, face, inward, dx - 1.5f, dx - 1.25f, 4.05f, 5.25f, .14f, .08f, brass); Slab(true, face, inward, dx + 1.25f, dx + 1.5f, 4.05f, 5.25f, .14f, .08f, brass);
        }
        void DoorLeaf(float face, float inward, float bottom, uint col, uint frame)
        {
            Slab(true, face, inward, dx - 2.5f, dx + 2.5f, bottom, 10, .04f, .16f, col, real);
            foreach (var (a0, a1, y0, y1) in new[] { (dx - 1.9f, dx - .25f, 6f, 9.2f), (dx + .25f, dx + 1.9f, 6f, 9.2f), (dx - 1.9f, dx - .25f, bottom + .6f, 3.4f), (dx + .25f, dx + 1.9f, bottom + .6f, 3.4f) })
                Slab(true, face, inward, a0, a1, y0, y1, .13f, .06f, Shade(col, 1.2f));
            LetterboxTrim(face, inward);
            Slab(true, face, inward, dx - 2.9f, dx - 2.5f, 0, 10.4f, .06f, .24f, frame); Slab(true, face, inward, dx + 2.5f, dx + 2.9f, 0, 10.4f, .06f, .24f, frame);
            Slab(true, face, inward, dx - 2.9f, dx + 2.9f, 10, 10.4f, .06f, .24f, frame);
            Vis(Shape.Sphere, new(dx + 2.1f, 4.65f, face + inward * .3f), new(.35f, .35f, .35f), brass);
        }
        DoorLeaf(F, 1, .35f, door, cream);
        DoorLeaf(I, -1, 0, 0x5A3A28FF, et.Trim);
        Slab(true, F, 1, dx - 2.5f, dx + 2.5f, 10.4f, 11.9f, .03f, .1f, 0xFFC97AFF, null, true);
        Slab(true, F, 1, dx - 2.9f, dx + 2.9f, 11.9f, 12.3f, .06f, .24f, cream);
        Reveal(real.First(h => h.Y0 < 5), 1, 0x9A7A3AFF);
        Block(new(dx - 2.8f, 0, F), new(dx + 2.8f, .35f, F + 1.4f), stone);
        if (ws)
        {   // a wreath on the door, above the letter slot
            Vis(Shape.Torus, new(dx, 7.7f, F + .45f), new(2.6f, .6f, 2.6f), 0x2E6A3AFF, rot: new(90, 0, 0));
            for (int k = 0; k < 6; k++) { float a = k * 1.05f; Vis(Shape.Sphere, new(dx + MathF.Sin(a) * 1.05f, 7.7f + MathF.Cos(a) * 1.05f, F + .75f), new(.26f, .26f, .26f), 0xD8303AFF); }
            Vis(Shape.Sphere, new(dx - .3f, 6.6f, F + .75f), new(.6f, .4f, .25f), 0xC82A34FF); Vis(Shape.Sphere, new(dx + .3f, 6.6f, F + .75f), new(.6f, .4f, .25f), 0xC82A34FF);
        }
        // porch lamp
        Vis(Shape.Box, new(dx + 3.5f, 9.75f, F + .8f), new(.8f, .2f, .8f), 0x2A2A2AFF);
        Vis(Shape.Box, new(dx + 3.5f, 9.95f, F + .4f), new(.15f, .15f, .8f), 0x2A2A2AFF);
        Vis(Shape.Box, new(dx + 3.5f, 9.15f, F + .8f), new(.55f, 1f, .55f), 0xFFD08AFF, true);
        Lamps.Add(new Lamp { Pos = new(dx + 3.5f, 8.6f, F + 1.6f), Color = new(1.2f, .8f, .45f), Radius = 14 });

        // The open window: raised sash, sills inside and out, a water butt to climb.
        void Window(float face, float inward, uint frame)
        {
            Slab(true, face, inward, wx - 2.4f, wx - 1.95f, 6.2f, 12.2f, .04f, .2f, frame); Slab(true, face, inward, wx + 1.95f, wx + 2.4f, 6.2f, 12.2f, .04f, .2f, frame);
            Slab(true, face, inward, wx - 2.4f, wx + 2.4f, 11.8f, 12.2f, .04f, .2f, frame);
            Slab(true, face, inward, wx - 2f, wx + 2f, 8.75f, 9.15f, .04f, .14f, frame);
            Slab(true, face, inward, wx - .05f, wx + .05f, 9.15f, 11.8f, .04f, .1f, frame);
            for (int p = -1; p <= 1; p += 2) Slab(true, face, inward, wx + p - .95f, wx + p + .95f, 9.15f, 11.8f, 0, .06f, 0x5F86B8FF, null, true);
        }
        Window(F, 1, cream); Window(I, -1, et.Trim);
        Reveal(real.First(h => h.Y0 > 5), 1, cream);
        Vis(Shape.Box, new(wx, 6.325f, F + .35f), new(5.2f, .35f, .7f), stone); // just for show: a solid ledge would stop a climb dead underneath it
        Block(new(wx - 2.6f, 6.15f, I - .7f), new(wx + 2.6f, 6.5f, I), 0x8E5A34FF);
        Block(new(wx - 1.2f, 0, F + .1f), new(wx + 1.2f, 3.6f, F + 2.5f), 0, visible: false);
        if (ws) PresentStack(new(wx, 0, F + 1.3f));   // presents waiting to go, stacked under the window
        else
        {
            Vis(Shape.Cylinder, new(wx, 1.8f, F + 1.3f), new(2.4f, 3.6f, 2.4f), 0x3B5A40FF, taper: .92f);
            Vis(Shape.Cylinder, new(wx, 3.65f, F + 1.3f), new(2.4f, .14f, 2.4f), 0x2E4632FF);
            for (int k = 0; k < 2; k++) Vis(Shape.Torus, new(wx, .8f + k * 2, F + 1.3f), new(2.42f, .12f, 2.42f), 0x2A2A2AFF);
        }

        // Garden: lawn (snow at the workshop), path, mat, pots, milk, hedges, fence, gnome.
        for (float x = -1; x < W + 1; x += 2.5f) for (float z = F; z < D; z += 2.5f)
        {
            float x1 = Math.Min(W + 1, x + 2.5f), z1 = Math.Min(D, z + 2.5f);
            Vis(Shape.Box, new((x + x1) / 2, -.15f, (z + z1) / 2), new(x1 - x, .3f, z1 - z), ws ? Shade(Snow, R(.93f, 1.01f)) : Shade(0x2F4A2CFF, R(.92f, 1.06f)));
        }
        for (float z = F + 1.6f; z < D - .6f; z += 1.6f) Vis(Shape.Box, new(dx + R(-.15f, .15f), -.08f, z + .7f), new(3.4f, .3f, 1.4f), Shade(stone, R(.85f, 1.1f)));
        Rugs.Add((dx - 1.6f, F + 1.7f, dx + 1.6f, F + 2.9f, 0));
        Vis(Shape.Box, new(dx, .1f, F + 2.3f), new(3.2f, .06f, 1.2f), 0x7A5A34FF); Vis(Shape.Box, new(dx, .12f, F + 2.3f), new(2.8f, .06f, .8f), 0x9A7444FF);
        for (int s = -1; s <= 1; s += 2)
        {
            var p = new Vector3(dx + s * 4.3f, 0, F + 1.4f);
            Block(p - new Vector3(.8f, 0, .8f), p + new Vector3(.8f, 1.5f, .8f), 0, visible: false);
            Vis(Shape.Cylinder, p + new Vector3(0, .75f, 0), new(1.5f, 1.5f, 1.5f), ws ? 0xA8282EFF : 0xB0603AFF, taper: 1.15f);
            if (ws)
            {   // a little potted pine with a star on top
                for (int k = 0; k < 3; k++) Vis(Shape.Cylinder, p + new Vector3(0, 2.1f + k * .7f, 0), new(1.7f - k * .45f, 1.1f, 1.7f - k * .45f), Shade(0x2A5A36FF, 1 + k * .08f), taper: .15f);
                Vis(Shape.Sphere, p + new Vector3(0, 3.95f, 0), new(.36f, .36f, .36f), 0xFFE070FF, true);
                continue;
            }
            Vis(Shape.Sphere, p + new Vector3(0, 1.9f, 0), new(1.5f, 1.2f, 1.5f), 0x3F6A35FF);
            for (int k = 0; k < 4; k++) { float a = k * 1.7f + s; Vis(Shape.Sphere, p + new Vector3(MathF.Sin(a) * .5f, 2.35f, MathF.Cos(a) * .5f), new(.3f, .3f, .3f), Pick(new uint[] { 0xE0607AFF, 0xF2D25AFF, 0xC08AE0FF })); }
        }
        if (ws)
        {   // milk and cookies left on the step
            Vis(Shape.Cylinder, new(dx + 2.1f, .4f, F + .6f), new(1.3f, .08f, 1.3f), 0xF4F0E8FF);
            Vis(Shape.Cylinder, new(dx + 1.75f, .84f, F + .55f), new(.4f, .8f, .4f), 0xF6F6F0FF, taper: .9f);
            for (int k = 0; k < 3; k++) Vis(Shape.Cylinder, new(dx + 2.3f + (k % 2) * .2f, .48f + k * .075f, F + .6f + (k - 1) * .12f), new(.45f, .07f, .45f), 0xB07A40FF);
        }
        else for (int k = 0; k < 2; k++) Vis(Shape.Cylinder, new(dx + 1.9f + k * .45f, .9f, F + .6f), new(.38f, 1.1f, .38f), 0xF2F2EAFF, taper: .7f);
        for (int s = 0; s < 2; s++)
        {
            // Hedges run the length of the grounds, down both sides from the front fence to the back hedge.
            float x0 = s == 0 ? MinX : MaxX - 1.4f;
            Block(new(x0, 0, MinZ + 1.4f), new(x0 + 1.4f, 3, D), 0x2B4A2AFF);
            for (float z = MinZ + 2.2f; z < D; z += 1.5f) Vis(Shape.Sphere, new(x0 + .7f, 3, z), new(1.6f, 1.1f, 1.7f), ws ? Shade(Snow, R(.95f, 1.02f)) : Shade(0x2B4A2AFF, R(.9f, 1.2f))); // snowed on at the workshop
        }
        // A picket fence along the front: candy-striped posts at the workshop.
        int post = 0;
        for (float x = MinX + 1.6f; x < MaxX - 1.4f; x += 1.6f, post++) Vis(Shape.Box, new(x, 1.4f, D - .3f), new(.25f, 2.8f, .25f), ws ? (post % 2 == 0 ? 0xD8303AFF : 0xF4F0E8FF) : cream);
        for (int k = 0; k < 2; k++) Vis(Shape.Box, new(W / 2, 1 + k * 1.2f, D - .3f), new(MaxX - MinX - 2.8f, .2f, .12f), cream);
        for (int tries = 0; tries < 10; tries++)
        {
            var g = new Vector3(R(MinX + 3, MaxX - 3), 0, R(F + 5, D - 3));
            if (MathF.Abs(g.X - dx) < 3.5f || MathF.Abs(g.X - wx) < 3) continue;
            Block(g - new Vector3(.45f, 0, .45f), g + new Vector3(.45f, 2.4f, .45f), 0, visible: false);
            if (ws)
            {   // a snowman instead of a gnome
                Vis(Shape.Sphere, g + new Vector3(0, .55f, 0), new(1.2f, 1.1f, 1.2f), 0xF6F8FAFF);
                Vis(Shape.Sphere, g + new Vector3(0, 1.4f, 0), new(.85f, .8f, .85f), 0xF6F8FAFF);
                Vis(Shape.Sphere, g + new Vector3(0, 2f, 0), new(.6f, .6f, .6f), 0xF6F8FAFF);
                Vis(Shape.Cylinder, g + new Vector3(0, 2.05f, .38f), new(.14f, .4f, .14f), 0xF08A30FF, taper: .1f, rot: new(90, 0, 0));
                Vis(Shape.Cylinder, g + new Vector3(0, 2.4f, 0), new(.75f, .06f, .75f), 0x1E1E22FF);
                Vis(Shape.Cylinder, g + new Vector3(0, 2.62f, 0), new(.45f, .45f, .45f), 0x1E1E22FF);
                Vis(Shape.Torus, g + new Vector3(0, 1.72f, 0), new(.75f, .16f, .75f), 0xD8303AFF);
                break;
            }
            Vis(Shape.Cylinder, g + new Vector3(0, .5f, 0), new(.9f, 1, .9f), 0x3A5A9AFF, taper: .8f);
            Vis(Shape.Sphere, g + new Vector3(0, 1.25f, 0), new(.6f, .6f, .6f), 0xF0C8A8FF);
            Vis(Shape.Sphere, g + new Vector3(0, 1.05f, .18f), new(.5f, .55f, .35f), 0xF4F0E8FF);
            Vis(Shape.Cylinder, g + new Vector3(0, 1.95f, 0), new(.7f, 1.1f, .7f), 0xC83A3AFF, taper: .02f);
            break;
        }
        Start = new(dx + R(-1, 1), .1f, D - 6);
    }

    // ---- the outside of the storeys above the ground floor ----------------------------------
    /// <summary>All four outside walls of an upstairs or attic storey, in the same brick (stone, boards) as the ground floor,
    /// with a window at every cell. The ground floor's cornice stays on as a band between the storeys; the top storey gets
    /// the cornice and the wall tops.</summary>
    void UpperFacade(Storey s)
    {
        bool m = Museum, ws = Workshop; float b = s.Y;
        uint wallC = m ? 0xB8AE9CFFu : ws ? WsRed : 0x6E3A2EFFu, lineC = m ? 0x948A7AFFu : ws ? 0x6E1E1CFFu : 0x4A2A24FFu, pale = 0xD8D0C0FFu,
             top = m ? pale : ws ? Snow : 0x2E2630FF, stone = m ? 0xB8AE9CFF : 0x8A8478FF, cream = ws ? 0xF4F0E8FFu : pale;
        float corn = m ? .8f : .5f, cornIn = m ? .4f : .25f, cornY0 = m ? 14.6f : 14.8f, cornY1 = m ? 15.9f : 15.8f, capY = m ? 15.6f : 15.5f, capH = m ? .6f : .3f;
        var xs = cellX.Select(x => x + Cell / 2).ToList(); var zs = cellZ.Select(z => z + Cell / 2).ToList();
        var walls = new (bool alongX, float face, float o, float a0, float a1, List<float> centres, float c0, float c1)[]
        {
            (true, HouseD + 1, 1, -1, W + 1, xs, -1 - corn, W + 1 + corn),
            (true, -1, -1, -1, W + 1, xs, -1 - corn, W + 1 + corn),
            (false, -1, -1, -.76f, HouseD + .76f, zs, -1, HouseD + 1),
            (false, W + 1, 1, -.76f, HouseD + .76f, zs, -1, HouseD + 1),
        };
        foreach (var (ax, face, o, w0, w1, centres, c0, c1) in walls)
        {
            void S(float b0, float b1, float y0, float y1, float off, float th, uint c, bool glow = false) => Slab(ax, face, o, b0, b1, b + y0, b + y1, off, th, c, null, glow);
            Slab(ax, face, o, w0, w1, b - .59f, b + 15.4f, -.12f, .24f, wallC);
            float a0 = ax ? w0 - .02f : w0, a1 = ax ? w1 + .02f : w1;
            if (m) { for (float y = 1.8f; y < 14; y += 1.6f) S(a0, a1, y - .04f, y + .04f, .01f, .04f, lineC); S(a0, a1, 13.4f, 14.6f, .1f, .3f, pale); }
            else for (float y = 1.1f; y < 15; y += 1.1f) S(a0, a1, y - .05f, y + .05f, .01f, .04f, lineC);
            if (s.Top)
            {
                Slab(ax, face, o, c0, c1, b + cornY0, b + cornY1, cornIn, corn, top);
                if (ws) FairyLights(ax, face + o * .45f, c0 + .4f, c1 - .4f, b + 14.45f);
            }
            foreach (float a in centres)
            {
                if (m)
                {
                    S(a - 2.1f, a + 2.1f, 5.4f, 12.2f, .04f, .16f, pale);
                    for (int p = -1; p <= 1; p += 2) for (int q = -1; q <= 1; q++)
                        S(a + p * .95f - .85f, a + p * .95f + .85f, 8.8f + q * 2.1f - .95f, 8.8f + q * 2.1f + .95f, .1f, .1f, 0x3E5578FF);
                    S(a - 2.4f, a + 2.4f, 5.1f, 5.4f, .2f, .5f, stone);
                    S(a - 2.4f, a + 2.4f, 12.2f, 12.6f, .2f, .5f, stone);
                }
                else
                {
                    S(a - 2.3f, a + 2.3f, 6.1f, 12.5f, .04f, .16f, cream);
                    for (int p = -1; p <= 1; p += 2) for (int q = -1; q <= 1; q++)
                        S(a + p * 1.05f - .975f, a + p * 1.05f + .975f, 9.3f + q * 2 - .9f, 9.3f + q * 2 + .9f, .1f, .1f, 0x3E5578FF);
                    S(a - 2.6f, a + 2.6f, 5.85f, 6.15f, .2f, .5f, stone);
                }
            }
        }
        if (!s.Top) return;
        foreach (float z in new[] { -.5f, HouseD + .5f }) Vis(Shape.Box, new(W / 2, b + capY, z), new(W + 2.3f, capH, 1.3f), top);
        foreach (float x in new[] { -.5f, W + .5f }) Vis(Shape.Box, new(x, b + capY, HouseD / 2), new(1.3f, capH, HouseD - .3f), top);
    }

    // ---- the trash can: where caught bunnies end up -------------------------------------------
    /// <summary>Every level gets a dustbin in front of the building, clear of the door, the window and anything else, with
    /// room in front of it to tip a bunny out. Placed without the random generator, so layouts stay as they were.</summary>
    void PlaceBin()
    {
        const float r = 1.05f, h = 3f;
        float F = HouseD + 1;
        bool Clear(Box b) => Solids.All(s => !s.B.Overlaps(b));
        var spots = new List<(float x, float z)>();
        foreach (float dz in new[] { 1.6f, 5.5f, 9f })
            for (float x = 2.5f; x <= W - 2.5f; x += .5f) spots.Add((x, F + dz));
        float Away(float x) => Math.Min(MathF.Abs(x - DoorX), MathF.Abs(x - WindowX));
        var pick = spots.Where(p => Away(p.x) > 6.5f && Entries.All(e => Vector2.Distance(new(e.Pos.X, e.Pos.Z), new(p.x, p.z)) > 5))
            .OrderBy(p => p.z).ThenByDescending(p => Math.Min(Away(p.x), 14))
            .FirstOrDefault(p => Clear(new Box(new(p.x - r - .4f, .05f, p.z - r - .3f), new(p.x + r + .4f, h + .6f, p.z + r + 3.2f))));
        if (pick == default) pick = (Start.X + 5, Start.Z - 2); // a garden too cluttered for that: by the gate instead
        var c = new Vector3(pick.x, 0, pick.z); Bin = c; BinSpawn = c + new Vector3(0, .1f, r + 1.4f);
        uint body = Museum ? 0x5A6068FFu : 0x7E8A8EFFu, rim = Shade(body, .75f);
        Block(c - new Vector3(r, 0, r), c + new Vector3(r, h, r), 0, visible: false);
        Vis(Shape.Cylinder, c + new Vector3(0, h / 2, 0), new(2 * r, h, 2 * r), body, taper: 1.12f);            // galvanised can, wider at the top
        for (int k = 0; k < 3; k++) Vis(Shape.Torus, c + new Vector3(0, .5f + k * 1f, 0), new(2 * r + .06f + k * .08f, .1f, 2 * r + .06f + k * .08f), rim); // ribs
        Vis(Shape.Cylinder, c + new Vector3(0, h + .08f, 0), new(2 * r + .45f, .16f, 2 * r + .45f), rim);      // lid
        Vis(Shape.Sphere, c + new Vector3(0, h + .16f, 0), new(2 * r + .3f, .5f, 2 * r + .3f), body);          // domed top
        Vis(Shape.Box, c + new Vector3(0, h + .5f, 0), new(.7f, .14f, .18f), rim);                              // handle
        Block(c + new Vector3(-r - .25f, h, -r - .25f), c + new Vector3(r + .25f, h + .3f, r + .25f), 0, visible: false); // the lid sticks out a little: stand on it
        // A little spill of fluff and paper by the can, so it reads as where the dust goes.
        Vis(Shape.Sphere, c + new Vector3(r + .5f, .12f, .6f), new(.5f, .25f, .4f), 0xBDB6C8FF);
        Vis(Shape.Box, c + new Vector3(-r - .4f, .04f, .9f), new(.6f, .04f, .45f), 0xE8E2D2FF, rot: new(0, .5f, 0));
    }

    // ---- front of the museum and its plaza --------------------------------------------------
    // Same ways in as the house (a slot in the staff door, an open window with something to climb), dressed as a museum.
    void BuildMuseumFront()
    {
        float F = HouseD + 1, I = HouseD, fz = HouseD + .5f, dx = DoorX, wx = WindowX;
        var real = HolesOn(true, fz, false); var all = HolesOn(true, fz, true);
        const uint stone = 0xB8AE9CFF, joint = 0x948A7AFF, pale = 0xD8D0C0FF, dark = 0x7A7266FF, bronze = 0x4A3A22FF, brass = 0xE2B34CFF;
        var et = EntryRoom.T;

        // Dressed stone facade, a deep cornice and pilasters between the windows.
        Slab(true, F, 1, -1, W + 1, 0, 15.4f, -.12f, .24f, stone, real);
        for (float y = 1.8f; y < 14; y += 1.6f) Slab(true, F, 1, -1.02f, W + 1.02f, y - .04f, y + .04f, .01f, .04f, joint, all);
        Slab(true, F, 1, -1.02f, W + 1.02f, 0, 1.4f, .1f, .24f, dark, all);
        Slab(true, F, 1, -1.02f, W + 1.02f, 13.4f, 14.6f, .1f, .3f, pale, all);                     // frieze
        Slab(true, F, 1, -1.8f, W + 1.8f, 14.6f, 15.9f, .4f, .8f, pale);                  // cornice
        Vis(Shape.Box, new(W / 2, 15.6f, fz), new(W + 2.3f, .6f, 1.3f), pale);
        for (int i = 0; i <= Nx; i++)
        {
            float a = i == Nx ? cellX[Nx - 1] + Cell : cellX[i];
            if (all.Any(h => h.A1 > a - 1.2f && h.A0 < a + 1.2f)) continue;
            Slab(true, F, 1, a - .7f, a + .7f, 1.45f, 13.35f, .2f, .4f, pale); // shaft tucked inside its base and capital
            Slab(true, F, 1, a - .9f, a + .9f, 12.8f, 13.4f, .3f, .5f, stone);
            Slab(true, F, 1, a - .9f, a + .9f, 1.4f, 2f, .3f, .5f, stone);
        }
        for (int i = 0; i < Nx; i++)
        {
            float a = cellX[i] + Cell / 2; if (all.Any(h => h.A1 > a - 3.4f && h.A0 < a + 3.4f && h.Y1 > 5.5f)) continue;
            Slab(true, F, 1, a - 2.1f, a + 2.1f, 5.4f, 12.2f, .04f, .16f, pale);
            for (int p = -1; p <= 1; p += 2) for (int q = -1; q <= 1; q++)
                Slab(true, F, 1, a + p * .95f - .85f, a + p * .95f + .85f, 8.8f + q * 2.1f - .95f, 8.8f + q * 2.1f + .95f, .1f, .1f, 0x3E5578FF);
            Slab(true, F, 1, a - 2.4f, a + 2.4f, 5.1f, 5.4f, .2f, .5f, stone);
            Slab(true, F, 1, a - 2.4f, a + 2.4f, 12.2f, 12.6f, .2f, .5f, stone);
        }
        // A stepped pediment over the entrance, with a brass name plaque.
        for (int k = 0; k < 4; k++) Vis(Shape.Box, new(dx, Storeys[^1].Y + 16.2f + k * .7f, fz + .1f), new(16 - k * 4, .7f, 1.5f), k % 2 == 0 ? pale : stone); // on the top storey's cornice
        Slab(true, F, 1, dx - 3.6f, dx + 3.6f, 13.6f, 14.4f, .45f, .1f, brass);
        Slab(true, F, 1, dx - 3.3f, dx + 3.3f, 13.75f, 14.25f, .5f, .06f, 0x3A2A1AFF);
        // Exhibition banners hanging either side of the door.
        uint[] bannerCols = { 0x9C2F3AFF, 0x2F4E8AFF, 0x3F6E52FF };
        for (int s = -1; s <= 1; s += 2)
        {
            float bx = dx + s * 6.2f; if (all.Any(h => h.A1 > bx - 1.4f && h.A0 < bx + 1.4f && h.Y0 > 4)) continue;
            uint bc = Pick(bannerCols);
            Slab(true, F, 1, bx - 1.1f, bx + 1.1f, 5.5f, 12.6f, .45f, .08f, bc);
            Slab(true, F, 1, bx - .7f, bx + .7f, 9.2f, 11.6f, .5f, .04f, brass);
            Slab(true, F, 1, bx - 1.3f, bx + 1.3f, 12.6f, 12.8f, .45f, .14f, 0x2A2A2AFF);
        }

        // Bronze staff door with a mail slot, both faces.
        void SlotTrim(float face, float inward)
        {
            Slab(true, face, inward, dx - 1.5f, dx + 1.5f, 5.25f, 5.5f, .14f, .08f, brass); Slab(true, face, inward, dx - 1.5f, dx + 1.5f, 3.8f, 4.05f, .14f, .08f, brass);
            Slab(true, face, inward, dx - 1.5f, dx - 1.25f, 4.05f, 5.25f, .14f, .08f, brass); Slab(true, face, inward, dx + 1.25f, dx + 1.5f, 4.05f, 5.25f, .14f, .08f, brass);
        }
        void Leaf(float face, float inward, float bottom, uint col, uint frame)
        {
            Slab(true, face, inward, dx - 2.5f, dx + 2.5f, bottom, 10, .04f, .16f, col, real);
            for (int k = 0; k < 4; k++) Slab(true, face, inward, dx - 2.3f, dx + 2.3f, bottom + .9f + k * 2.3f, bottom + 1.05f + k * 2.3f, .12f, .05f, Shade(col, 1.4f), real);
            Slab(true, face, inward, dx - .06f, dx + .06f, bottom, 10, .16f, .08f, Shade(col, .6f));
            SlotTrim(face, inward);
            Slab(true, face, inward, dx - 2.9f, dx - 2.5f, 0, 10.4f, .06f, .24f, frame); Slab(true, face, inward, dx + 2.5f, dx + 2.9f, 0, 10.4f, .06f, .24f, frame);
            Slab(true, face, inward, dx - 2.9f, dx + 2.9f, 10, 10.4f, .06f, .24f, frame);
            for (int s = -1; s <= 1; s += 2) Vis(Shape.Box, new(dx + s * .5f, 6.8f, face + inward * .3f), new(.14f, 1.6f, .2f), brass);
        }
        Leaf(F, 1, .35f, bronze, pale);
        Leaf(I, -1, 0, 0x3A3A40FF, et.Trim);
        Slab(true, F, 1, dx - 2.5f, dx + 2.5f, 10.4f, 11.9f, .03f, .1f, 0xFFD8A0FF, null, true);
        Slab(true, F, 1, dx - 2.9f, dx + 2.9f, 11.9f, 12.3f, .06f, .24f, pale);
        Reveal(real.First(h => h.Y0 < 5), 1, 0x9A7A3AFF);
        // Broad entrance steps.
        Block(new(dx - 5.5f, 0, F), new(dx + 5.5f, .35f, F + 2.2f), stone);
        Block(new(dx - 4.5f, .35f, F), new(dx + 4.5f, .7f, F + 1.1f), pale);

        // Open window: sash, sills inside and out, and a stone urn below it to climb.
        void Window(float face, float inward, uint frame)
        {
            Slab(true, face, inward, wx - 2.4f, wx - 1.95f, 6.2f, 12.2f, .04f, .2f, frame); Slab(true, face, inward, wx + 1.95f, wx + 2.4f, 6.2f, 12.2f, .04f, .2f, frame);
            Slab(true, face, inward, wx - 2.4f, wx + 2.4f, 11.8f, 12.2f, .04f, .2f, frame);
            Slab(true, face, inward, wx - 2f, wx + 2f, 8.75f, 9.15f, .04f, .14f, frame);
            Slab(true, face, inward, wx - .05f, wx + .05f, 9.15f, 11.8f, .04f, .1f, frame);
            for (int p = -1; p <= 1; p += 2) Slab(true, face, inward, wx + p - .95f, wx + p + .95f, 9.15f, 11.8f, 0, .06f, 0x5F86B8FF, null, true);
        }
        Window(F, 1, pale); Window(I, -1, et.Trim);
        Reveal(real.First(h => h.Y0 > 5), 1, pale);
        Vis(Shape.Box, new(wx, 6.325f, F + .35f), new(5.2f, .35f, .7f), stone); // just for show: a solid ledge would stop a climb dead underneath it
        Block(new(wx - 2.6f, 6.15f, I - .7f), new(wx + 2.6f, 6.5f, I), 0x8A8478FF);
        Block(new(wx - 1.2f, 0, F + .1f), new(wx + 1.2f, 3.6f, F + 2.5f), 0, visible: false);
        Vis(Shape.Box, new(wx, .4f, F + 1.3f), new(2.2f, .8f, 2.2f), dark);
        Vis(Shape.Cylinder, new(wx, 2.1f, F + 1.3f), new(2.4f, 2.6f, 2.4f), stone, taper: 1.3f);
        Vis(Shape.Torus, new(wx, 3.45f, F + 1.3f), new(2.5f, .2f, 2.5f), pale);
        Vis(Shape.Cylinder, new(wx, 3.5f, F + 1.3f), new(2.2f, .1f, 2.2f), 0x3A2A1EFF);

        // The plaza: paving, a wide path, lamp posts, a stone balustrade each side and iron railings at the front.
        for (float x = -1; x < W + 1; x += 3f) for (float z = F; z < D; z += 3f)
        {
            float x1 = Math.Min(W + 1, x + 3f), z1 = Math.Min(D, z + 3f);
            Vis(Shape.Box, new((x + x1) / 2, -.15f, (z + z1) / 2), new(x1 - x - .06f, .3f, z1 - z - .06f), Shade(0x46423EFF, R(.88f, 1.08f)));
        }
        Vis(Shape.Box, new(dx, -.06f, (F + D) / 2), new(6.5f, .3f, D - F), 0x5E5A54FF);
        Rugs.Add((dx - 1.6f, F + 2.3f, dx + 1.6f, F + 3.5f, 0));
        Vis(Shape.Box, new(dx, .14f, F + 2.9f), new(3.2f, .06f, 1.2f), 0x7A2A2AFF); Vis(Shape.Box, new(dx, .16f, F + 2.9f), new(2.8f, .06f, .8f), 0x9A3A3AFF);
        for (int s = -1; s <= 1; s += 2)
        {
            var lp = new Vector3(dx + s * 5.2f, 0, F + 4.5f);
            Block(lp - new Vector3(.35f, 0, .35f), lp + new Vector3(.35f, 7.4f, .35f), 0, visible: false);
            Vis(Shape.Box, lp + new Vector3(0, .5f, 0), new(1f, 1f, 1f), 0x2A2A2AFF);
            Vis(Shape.Cylinder, lp + new Vector3(0, 4, 0), new(.3f, 7, .3f), 0x2A2A2AFF);
            Vis(Shape.Box, lp + new Vector3(0, 7.8f, 0), new(.9f, 1.1f, .9f), 0xFFD08AFF, true);
            Vis(Shape.Box, lp + new Vector3(0, 8.45f, 0), new(1.2f, .2f, 1.2f), 0x2A2A2AFF);
            Lamps.Add(new Lamp { Pos = lp + new Vector3(0, 7.6f, 0), Color = new(1.1f, .85f, .55f), Radius = 13 });
        }
        for (int s = 0; s < 2; s++)
        {
            // A balustrade runs the length of the grounds, down both sides from the railings to the back.
            float x0 = s == 0 ? MinX : MaxX - 1.4f, z0 = MinZ + 1.4f;
            Block(new(x0, 0, z0), new(x0 + 1.4f, 3, D), 0, visible: false);
            Vis(Shape.Box, new(x0 + .7f, .3f, (z0 + D) / 2), new(1.4f, .6f, D - z0), dark);
            Vis(Shape.Box, new(x0 + .7f, 2.8f, (z0 + D) / 2), new(1.5f, .4f, D - z0), pale);
            for (float z = z0 + .6f; z < D - .3f; z += .9f) Vis(Shape.Cylinder, new(x0 + .7f, 1.6f, z), new(.55f, 2f, .55f), stone, taper: .7f);
        }
        for (float x = MinX + 1.6f; x < MaxX - 1.4f; x += .8f) { Vis(Shape.Box, new(x, 1.5f, D - .3f), new(.12f, 3f, .12f), 0x1E1E22FF); Vis(Shape.Box, new(x, 3.1f, D - .3f), new(.22f, .3f, .22f), 0x8A7A3AFF); }
        for (int k = 0; k < 2; k++) Vis(Shape.Box, new(W / 2, .4f + k * 2.2f, D - .3f), new(MaxX - MinX - 2.8f, .14f, .1f), 0x1E1E22FF);
        Start = new(dx + R(-1, 1), .1f, D - 6);
    }

    // ---- round the side and back -----------------------------------------------------------
    /// <summary>The house's other three outside walls, the yard that wraps round them, and the two ways in round there:
    /// an open side window with something to climb, and a cat flap in the back door (a loading-bay shutter at the museum).</summary>
    void BuildGrounds()
    {
        bool m = Museum, ws = Workshop;
        uint wallC = m ? 0xB8AE9CFFu : ws ? WsRed : 0x6E3A2EFFu, lineC = m ? 0x948A7AFFu : ws ? 0x6E1E1CFFu : 0x4A2A24FFu, baseC = m ? 0x7A7266FFu : 0x8A8478FFu, pale = 0xD8D0C0FFu,
             top = m ? pale : ws ? Snow : 0x2E2630FF, stone = m ? 0xB8AE9CFF : 0x8A8478FF;
        float corn = m ? .8f : .5f, cornIn = m ? .4f : .25f, cornY0 = m ? 14.6f : 14.8f, cornY1 = m ? 15.9f : 15.8f, capY = m ? 15.6f : 15.5f, capH = m ? .6f : .3f;

        // Facades: (wall, outer face, which way is out, span along it, window centres). The side walls stop where the front
        // and back facades begin, so no two faces share a plane at the corners.
        var walls = new (bool alongX, float at, float face, float o, float a0, float a1, IEnumerable<float> centres, float c0, float c1)[]
        {
            (true, -.5f, -1, -1, -1, W + 1, cellX.Select(x => x + Cell / 2), -1 - corn, W + 1 + corn),
            (false, -.5f, -1, -1, -.76f, HouseD + .76f, cellZ.Select(z => z + Cell / 2), -1, HouseD + 1),
            (false, W + .5f, W + 1, 1, -.76f, HouseD + .76f, cellZ.Select(z => z + Cell / 2), -1, HouseD + 1),
        };
        foreach (var (ax, at, face, o, w0, w1, centres, c0, c1) in walls)
        {
            var real = HolesOn(ax, at, false); var all = HolesOn(ax, at, true);
            void S(float b0, float b1, float y0, float y1, float off, float th, uint c, bool glow = false) => Slab(ax, face, o, b0, b1, y0, y1, off, th, c, all, glow);
            Slab(ax, face, o, w0, w1, 0, 15.4f, -.12f, .24f, wallC, real);
            // Bands on the back wall run a hair past its ends, so their ends never sit flush with the brickwork's.
            float a0 = ax ? w0 - .02f : w0, a1 = ax ? w1 + .02f : w1;
            if (m)
            {
                for (float y = 1.8f; y < 14; y += 1.6f) S(a0, a1, y - .04f, y + .04f, .01f, .04f, lineC);
                S(a0, a1, 0, 1.4f, .1f, .24f, baseC);
                S(a0, a1, 13.4f, 14.6f, .1f, .3f, pale);
            }
            else
            {
                for (float y = 2.2f; y < 15; y += 1.1f) S(a0, a1, y - .05f, y + .05f, .01f, .04f, lineC);
                S(a0, a1, 0, 1.1f, .06f, .16f, baseC);
            }
            Slab(ax, face, o, c0, c1, cornY0, cornY1, cornIn, corn, top);
            if (ws) FairyLights(ax, face + o * .45f, c0 + .4f, c1 - .4f, 14.45f);
            foreach (float a in centres)
            {
                if (all.Any(h => h.A1 > a - 3f && h.A0 < a + 3f && h.Y1 > 5.5f)) continue;
                if (m)
                {
                    S(a - 2.1f, a + 2.1f, 5.4f, 12.2f, .04f, .16f, pale);
                    for (int p = -1; p <= 1; p += 2) for (int q = -1; q <= 1; q++)
                        S(a + p * .95f - .85f, a + p * .95f + .85f, 8.8f + q * 2.1f - .95f, 8.8f + q * 2.1f + .95f, .1f, .1f, 0x3E5578FF);
                    S(a - 2.4f, a + 2.4f, 5.1f, 5.4f, .2f, .5f, stone);
                    S(a - 2.4f, a + 2.4f, 12.2f, 12.6f, .2f, .5f, stone);
                }
                else
                {
                    S(a - 2.3f, a + 2.3f, 6.1f, 12.5f, .04f, .16f, pale);
                    for (int p = -1; p <= 1; p += 2) for (int q = -1; q <= 1; q++)
                        S(a + p * 1.05f - .975f, a + p * 1.05f + .975f, 9.3f + q * 2 - .9f, 9.3f + q * 2 + .9f, .1f, .1f, 0x3E5578FF);
                    S(a - 2.6f, a + 2.6f, 5.85f, 6.15f, .2f, .5f, stone);
                }
            }
        }
        // Wall tops: the front one already spans the corners, so the back one does too and the sides fit between.
        Vis(Shape.Box, new(W / 2, capY, -.5f), new(W + 2.3f, capH, 1.3f), top);
        foreach (float x in new[] { -.5f, W + .5f }) Vis(Shape.Box, new(x, capY, HouseD / 2), new(1.3f, capH, HouseD - .3f), top);

        // ---- the open side window ----
        var sideRoom = RoomAt(new(SideAt - SideOut * 2, 0, SideZ))!;
        float sOut = SideAt + SideOut * .5f, sIn = SideAt - SideOut * .5f, sz = SideZ;
        void Sash(float face, float inward, uint frame)
        {
            void S(float b0, float b1, float y0, float y1, float off, float th, bool glow = false) => Slab(false, face, inward, b0, b1, y0, y1, off, th, glow ? 0x5F86B8FF : frame, null, glow);
            S(sz - 2.4f, sz - 1.95f, 6.2f, 12.2f, .04f, .2f); S(sz + 1.95f, sz + 2.4f, 6.2f, 12.2f, .04f, .2f);
            S(sz - 2.4f, sz + 2.4f, 11.8f, 12.2f, .04f, .2f);
            S(sz - 2f, sz + 2f, 8.75f, 9.15f, .04f, .14f);
            S(sz - .05f, sz + .05f, 9.15f, 11.8f, .04f, .1f);
            for (int p = -1; p <= 1; p += 2) S(sz + p - .95f, sz + p + .95f, 9.15f, 11.8f, 0, .06f, true);
        }
        Sash(sOut, SideOut, pale); Sash(sIn, -SideOut, sideRoom.T.Trim);
        Reveal(HolesOn(false, SideAt, false).First(h => h.Y0 > 5), 1, pale);
        Vector3 Out(float d, float y, float a) => new(sOut + SideOut * d, y, a);   // d metres out from the side wall
        Vector3 Lo(Vector3 a, Vector3 b) => Vector3.Min(a, b); Vector3 Hi(Vector3 a, Vector3 b) => Vector3.Max(a, b);
        Vis(Shape.Box, Out(.35f, 6.325f, sz), new(.7f, .35f, 5.2f), stone); // just for show, like the front sills
        var inA = new Vector3(sIn, 6.15f, sz - 2.6f); var inB = new Vector3(sIn - SideOut * .7f, 6.5f, sz + 2.6f);
        Block(Lo(inA, inB), Hi(inA, inB), m ? 0x8A8478FF : 0x8E5A34FF);
        if (m)
        {   // a couple of packing crates left out by the delivery door
            Block(Lo(Out(.1f, 0, sz - 1.3f), Out(2.7f, 2.4f, sz + 1.3f)), Hi(Out(.1f, 0, sz - 1.3f), Out(2.7f, 2.4f, sz + 1.3f)), 0x9A7A4AFF);
            Block(Lo(Out(.45f, 2.4f, sz - .9f), Out(2.25f, 3.6f, sz + .9f)), Hi(Out(.45f, 2.4f, sz - .9f), Out(2.25f, 3.6f, sz + .9f)), 0x8A6A3AFF);
            for (int k = -1; k <= 1; k += 2) Vis(Shape.Box, Out(1.4f, 1.2f, sz + k * 1.31f), new(2.2f, .3f, .04f), 0x6A4A2AFF);
        }
        else if (ws)
        {   // more presents, stacked under the side window
            Block(Lo(Out(.2f, 0, sz - 1.1f), Out(2.4f, 3.6f, sz + 1.1f)), Hi(Out(.2f, 0, sz - 1.1f), Out(2.4f, 3.6f, sz + 1.1f)), 0, visible: false);
            PresentStack(Out(1.3f, 0, sz));
        }
        else
        {   // a wheelie bin
            Block(Lo(Out(.2f, 0, sz - 1.1f), Out(2.4f, 3.6f, sz + 1.1f)), Hi(Out(.2f, 0, sz - 1.1f), Out(2.4f, 3.6f, sz + 1.1f)), 0, visible: false);
            Vis(Shape.Box, Out(1.3f, 1.7f, sz), new(2f, 3.3f, 2f), 0x2E4A3AFF, taper: .9f);
            Vis(Shape.Box, Out(1.25f, 3.45f, sz), new(2.3f, .3f, 2.3f), 0x243C2EFF);
            for (int k = -1; k <= 1; k += 2) Vis(Shape.Cylinder, Out(.5f, .4f, sz + k * .95f), new(.8f, .25f, .8f), 0x1A1A1AFF, rot: new(0, 0, 90));
        }

        // ---- round the back ----
        var backRoom = RoomAt(new(BackX, 0, 2))!; float bx = BackX, BO = -1, BI = 0;
        var bReal = HolesOn(true, -.5f, false); var flap = bReal.First(h => h.Y1 < 3);
        if (m)
        {   // a roller shutter that stops just short of the sill
            const uint grey = 0x6A6E72FF, yellow = 0xD8B030FF;
            foreach (var (face, inward) in new[] { (BO, -1f), (BI, 1f) })
            {
                Slab(true, face, inward, bx - 3.4f, bx + 3.4f, 1.5f, 10.4f, .04f, .12f, grey);
                for (float y = 2f; y < 10.3f; y += .6f) Slab(true, face, inward, bx - 3.4f, bx + 3.4f, y - .05f, y + .05f, .12f, .05f, Shade(grey, .75f));
                Slab(true, face, inward, bx - 3.4f, bx + 3.4f, 1.5f, 1.75f, .14f, .1f, 0x3A3A3AFF);
                for (int s = -1; s <= 1; s += 2) Slab(true, face, inward, s < 0 ? bx - 4.4f : bx + 3.4f, s < 0 ? bx - 3.4f : bx + 4.4f, 0, 11.3f, .06f, .3f, yellow);
                Slab(true, face, inward, bx - 4.5f, bx + 4.5f, 10.4f, 11.4f, .2f, .6f, 0x4A4E52FF);
            }
            Reveal(flap, 1, 0x4A4E52FF);
            Block(new(bx - 5.5f, 0, -3.4f), new(bx + 5.5f, .35f, -1), 0x7A7266FF);
            for (int s = -1; s <= 1; s += 2) Vis(Shape.Box, new(bx + s * 5f, .02f, -8f), new(.3f, .1f, 9f), 0xD8B030FF);
        }
        else
        {   // a back door with a cat flap propped open
            const uint brass = 0xE2B34CFF;
            foreach (var (face, inward, bottom, col, frame) in new[] { (BO, -1f, .35f, 0x6A3A2AFFu, pale), (BI, 1f, 0f, 0x5A3A28FFu, backRoom.T.Trim) })
            {
                Slab(true, face, inward, bx - 2.5f, bx + 2.5f, bottom, 10, .04f, .16f, col, bReal);
                foreach (var (p0, p1, y0, y1) in new[] { (bx - 1.9f, bx - .25f, 6f, 9.2f), (bx + .25f, bx + 1.9f, 6f, 9.2f), (bx - 1.9f, bx + 1.9f, 2.6f, 5.2f) })
                    Slab(true, face, inward, p0, p1, y0, y1, .13f, .06f, Shade(col, 1.2f));
                Slab(true, face, inward, bx - 1.2f, bx + 1.2f, 1.85f, 2.15f, .14f, .08f, 0x3A3A3AFF);
                Slab(true, face, inward, bx - 1.2f, bx - .9f, .35f, 1.85f, .14f, .08f, 0x3A3A3AFF); Slab(true, face, inward, bx + .9f, bx + 1.2f, .35f, 1.85f, .14f, .08f, 0x3A3A3AFF);
                Slab(true, face, inward, bx - 2.9f, bx - 2.5f, 0, 10.4f, .06f, .24f, frame); Slab(true, face, inward, bx + 2.5f, bx + 2.9f, 0, 10.4f, .06f, .24f, frame);
                Slab(true, face, inward, bx - 2.9f, bx + 2.9f, 10, 10.4f, .06f, .24f, frame);
                Vis(Shape.Sphere, new(bx + 2.1f, 4.65f, face + inward * .3f), new(.35f, .35f, .35f), brass);
            }
            Slab(true, BO, -1, bx - 2.9f, bx + 2.9f, 10.4f, 12.3f, .06f, .24f, pale);
            Reveal(flap, 1, 0x3A3A3AFF);
            // the flap itself, hooked up and swung outwards
            Vis(Shape.Box, new(bx, 1.62f, -1.68f), new(1.7f, 1.4f, .08f), 0x8A6A4AFF, rot: new(70, 0, 0));
            Block(new(bx - 2.8f, 0, -2.4f), new(bx + 2.8f, .35f, -1), stone);
            // a patio of flags outside it
            for (float x = bx - 6; x < bx + 6 - .01f; x += 2) for (float z = -4.4f; z < -1.01f; z += 1.7f)
                Vis(Shape.Box, new(x + 1, -.1f, z + .85f), new(1.94f, .3f, 1.64f), Shade(0x7A7468FF, R(.85f, 1.1f)));
        }
        // a lamp over the back way in
        Vis(Shape.Box, new(bx + (m ? 5.4f : 3.5f), 9.75f, -1.8f), new(.8f, .2f, .8f), 0x2A2A2AFF);
        Vis(Shape.Box, new(bx + (m ? 5.4f : 3.5f), 9.15f, -1.8f), new(.55f, 1f, .55f), 0xFFD08AFF, true);
        Lamps.Add(new Lamp { Pos = new(bx + (m ? 5.4f : 3.5f), 8.6f, -2.6f), Color = new(1.2f, .8f, .45f), Radius = 14 });

        // ---- the yard ----
        void Ground(float x0, float z0, float x1, float z1)
        {
            float t = m ? 3 : 2.5f;
            for (float x = x0; x < x1 - .01f; x += t) for (float z = z0; z < z1 - .01f; z += t)
            {
                float xe = MathF.Min(x1, x + t), ze = MathF.Min(z1, z + t);
                if (m) Vis(Shape.Box, new((x + xe) / 2, -.15f, (z + ze) / 2), new(xe - x - .06f, .3f, ze - z - .06f), Shade(0x46423EFF, R(.88f, 1.08f)));
                else Vis(Shape.Box, new((x + xe) / 2, -.15f, (z + ze) / 2), new(xe - x, .3f, ze - z), ws ? Shade(Snow, R(.93f, 1.01f)) : Shade(0x2F4A2CFF, R(.92f, 1.06f)));
            }
        }
        Ground(MinX, MinZ, -1, HouseD + 1); Ground(W + 1, MinZ, MaxX, HouseD + 1); Ground(-1, MinZ, W + 1, -1);
        // the side strips of the front garden, out past the old corners
        Ground(MinX, HouseD + 1, -1, D); Ground(W + 1, HouseD + 1, MaxX, D);
        // The back boundary.
        if (m)
        {
            Block(new(MinX, 0, MinZ), new(MaxX, 3, MinZ + 1.4f), 0, visible: false);
            Vis(Shape.Box, new(W / 2, .3f, MinZ + .7f), new(MaxX - MinX, .6f, 1.4f), 0x7A7266FF);
            Vis(Shape.Box, new(W / 2, 2.8f, MinZ + .7f), new(MaxX - MinX, .4f, 1.5f), pale);
            for (float x = MinX + .6f; x < MaxX - .3f; x += .9f) Vis(Shape.Cylinder, new(x, 1.6f, MinZ + .7f), new(.55f, 2f, .55f), stone, taper: .7f);
        }
        else
        {
            Block(new(MinX, 0, MinZ), new(MaxX, 3, MinZ + 1.4f), 0x2B4A2AFF);
            for (float x = MinX + .8f; x < MaxX; x += 1.5f) Vis(Shape.Sphere, new(x, 3, MinZ + .7f), new(1.7f, 1.1f, 1.6f), ws ? Shade(Snow, R(.95f, 1.02f)) : Shade(0x2B4A2AFF, R(.9f, 1.2f)));
        }
        // A path all the way round the house, 5.5 out from the walls.
        float px0 = -5.5f, px1 = W + 5.5f, pz0 = -5.5f, pz1 = HouseD + 4f;
        bool OnPatio(float x, float z) => MathF.Abs(x - bx) < 6.8f && z > -4.6f;
        if (m)
        {
            Vis(Shape.Box, new(px0, -.06f, (pz0 + pz1) / 2), new(3.2f, .3f, pz1 - pz0 + 3.2f), 0x5E5A54FF);
            Vis(Shape.Box, new(px1, -.06f, (pz0 + pz1) / 2), new(3.2f, .3f, pz1 - pz0 + 3.2f), 0x5E5A54FF);
            Vis(Shape.Box, new(W / 2, -.06f, pz0), new(px1 - px0 - 3.2f, .3f, 3.2f), 0x5E5A54FF);
        }
        else
        {
            void Stone(float x, float z) { if (!OnPatio(x, z)) Vis(Shape.Box, new(x + R(-.15f, .15f), -.08f, z), new(1.5f, .3f, 1.3f), Shade(stone, R(.85f, 1.1f))); }
            for (float z = pz0; z <= pz1; z += 1.9f) { Stone(px0, z); Stone(px1, z); }
            for (float x = px0 + 1.9f; x < px1 - 1.8f; x += 1.9f) Stone(x, pz0);
        }
        // Lamp posts at the museum's corners; trees and a shed in the house's back garden.
        if (m)
        {
            foreach (var lp in new[] { new Vector3(px0 - 2.6f, 0, pz0 - 2.6f), new Vector3(px1 + 2.6f, 0, pz0 - 2.6f), new Vector3(px0 - 2.6f, 0, HouseD - 4), new Vector3(px1 + 2.6f, 0, HouseD - 4) })
            {
                Block(lp - new Vector3(.35f, 0, .35f), lp + new Vector3(.35f, 7.4f, .35f), 0, visible: false);
                Vis(Shape.Box, lp + new Vector3(0, .5f, 0), new(1f, 1f, 1f), 0x2A2A2AFF);
                Vis(Shape.Cylinder, lp + new Vector3(0, 4, 0), new(.3f, 7, .3f), 0x2A2A2AFF);
                Vis(Shape.Box, lp + new Vector3(0, 7.8f, 0), new(.9f, 1.1f, .9f), 0xFFD08AFF, true);
                Vis(Shape.Box, lp + new Vector3(0, 8.45f, 0), new(1.2f, .2f, 1.2f), 0x2A2A2AFF);
                Lamps.Add(new Lamp { Pos = lp + new Vector3(0, 7.6f, 0), Color = new(1.1f, .85f, .55f), Radius = 13 });
            }
            for (int k = 0; k < 6; k++)
            {   // square stone planters with clipped box shrubs
                var c = new Vector3(rng.Next(2) == 0 ? R(MinX + 3, px0 - 3) : R(px1 + 3, MaxX - 3), 0, R(MinZ + 3, HouseD - 2));
                if (Entries.Any(e => Vector2.Distance(new(e.Pos.X, e.Pos.Z), new(c.X, c.Z)) < 6)) continue;
                Block(c - new Vector3(1, 0, 1), c + new Vector3(1, 1.6f, 1), stone);
                Vis(Shape.Sphere, c + new Vector3(0, 2.4f, 0), new(1.9f, 1.8f, 1.9f), Shade(0x2E4A2EFF, R(.9f, 1.15f)));
            }
        }
        else
        {
            // a garden shed in a back corner
            bool sl = rng.Next(2) == 0; float shx = sl ? MinX + 4.6f : MaxX - 4.6f, shz = MinZ + 4.4f;
            Block(new(shx - 2.6f, 0, shz - 2.4f), new(shx + 2.6f, 5.2f, shz + 2.4f), ws ? 0x8E2A26FF : 0x6A4A2EFF);
            for (float x = shx - 2.3f; x < shx + 2.4f; x += .6f) Vis(Shape.Box, new(x, 2.6f, shz + 2.42f), new(.06f, 5.1f, .04f), 0x553A22FF);
            Block(new(shx - 3f, 5.2f, shz - 2.8f), new(shx + 3f, 5.6f, shz + 3f), ws ? Snow : 0x3A3A3AFF);
            Vis(Shape.Box, new(shx, 2.1f, shz + 2.5f), new(1.8f, 4.2f, .1f), 0x4A3420FF);
            Vis(Shape.Box, new(shx + (sl ? 2.66f : -2.66f), 3.2f, shz), new(.1f, 1.4f, 1.8f), 0x5F86B8FF, true);
            // trees, kept out of the paths and away from the ways in
            int trees = 0;
            for (int tries = 0; tries < 40 && trees < 5; tries++)
            {
                float side = rng.Next(3); Vector3 c;
                if (side == 0) c = new(R(MinX + 2.6f, px0 - 2.6f), 0, R(MinZ + 3, HouseD - 2));
                else if (side == 1) c = new(R(px1 + 2.6f, MaxX - 2.6f), 0, R(MinZ + 3, HouseD - 2));
                else c = new(R(px0 + 3, px1 - 3), 0, R(MinZ + 2.6f, pz0 - 2.6f));
                if (Entries.Any(e => Vector2.Distance(new(e.Pos.X, e.Pos.Z), new(c.X, c.Z)) < 7) || Vector2.Distance(new(c.X, c.Z), new(shx, shz)) < 7) continue;
                if (Solids.Any(s => s.B.Max.Y > .5f && s.B.Min.X < c.X + 2 && s.B.Max.X > c.X - 2 && s.B.Min.Z < c.Z + 2 && s.B.Max.Z > c.Z - 2 && s.B.Max.Y < 20)) continue;
                trees++;
                Block(c - new Vector3(.55f, 0, .55f), c + new Vector3(.55f, 7, .55f), 0, visible: false);
                if (ws)
                {   // a snowy pine: dark tiers with snow on each
                    Vis(Shape.Cylinder, c + new Vector3(0, 2.4f, 0), new(1f, 4.8f, 1f), 0x4A3424FF);
                    float ph = R(12, 15);
                    for (int k = 0; k < 4; k++)
                    {
                        float y = 4.2f + k * (ph - 5) / 4, d = 6.4f - k * 1.3f; // the lowest boughs clear a bunny (and the cat)
                        Vis(Shape.Cylinder, c + new Vector3(0, y + 1.5f, 0), new(d, 3.4f, d), Shade(0x23482EFF, R(.9f, 1.1f)), taper: .12f);
                        Vis(Shape.Cylinder, c + new Vector3(0, y + 2.4f, 0), new(d * .55f, 1.2f, d * .55f), Snow, taper: .2f);
                    }
                    continue;
                }
                Vis(Shape.Cylinder, c + new Vector3(0, 3.5f, 0), new(1.1f, 7, 1.1f), 0x4A3424FF, taper: .7f);
                float hgt = R(8.5f, 10.5f);
                for (int k = 0; k < 5; k++) { float ang = k * 1.26f + R(0, .5f); Vis(Shape.Sphere, c + new Vector3(MathF.Sin(ang) * 1.6f, hgt + R(-.6f, .8f), MathF.Cos(ang) * 1.6f), new Vector3(3.6f, 3f, 3.6f) * R(.85f, 1.15f), Shade(0x2E5232FF, R(.8f, 1.2f))); }
                Vis(Shape.Sphere, c + new Vector3(0, hgt + 1.4f, 0), new(3.4f, 2.8f, 3.4f), Shade(0x34603AFF, R(.9f, 1.1f)));
            }
        }
    }

    // ---- furniture -----------------------------------------------------------------------
    // Rooms are furnished like real ones: a feature piece (fireplace, piano or bed) centred on the best wall,
    // more pieces lined up along the walls facing into the room, a grouping in the middle, and odds and ends in corners.
    // A piece's front is its local +z. o turns it so the front faces: 0 +z, 1 +x, 2 -z, 3 -x.

    internal readonly record struct Rect(float X0, float Z0, float X1, float Z1, int G)
    {
        public bool Hits(Rect o, float pad) => X0 < o.X1 + pad && X1 > o.X0 - pad && Z0 < o.Z1 + pad && Z1 > o.Z0 - pad;
    }

    /// <summary>Local footprint (x0, z0, x1, z1); z0 is the back, which goes against a wall.</summary>
    static (float x0, float z0, float x1, float z1) Foot(Piece p, float len = 0) => p switch
    {
        Piece.Table => (-2.7f, -2.4f, 2.7f, 2.4f),
        Piece.Bookcase => (-2.7f, -1.1f, 2.7f, 1.1f),
        Piece.Clock => (-2.7f, -1f, 2.7f, 1f),
        Piece.Armchair => (-2.4f, -2.2f, 2.4f, 2.2f),
        Piece.Sofa => (-3.8f, -2.2f, 3.8f, 2.2f),
        Piece.Crates => (-2.65f, -2.5f, 2.65f, 2.45f),
        Piece.Cabinet => (-2.7f, -1.3f, 2.7f, 1.3f),
        Piece.Piano => (-2.7f, -1.6f, 2.7f, 1.6f),
        Piece.Fireplace => (-3.5f, -1.3f, 3.5f, 1.6f),
        Piece.Bed => (-2.6f, -3.8f, 2.6f, 3.6f),
        Piece.Wardrobe => (-2.7f, -1.3f, 2.7f, 1.35f),
        Piece.Billiard => (-4.8f, -2.8f, 4.8f, 2.8f),
        Piece.Dining => (-len / 2, -2.2f, len / 2, 2.2f),
        Piece.LowTable => (-2f, -1.3f, 2f, 1.3f),
        Piece.FloorLamp => (-.6f, -.6f, .6f, .6f),
        Piece.Plinth => (-1.25f, -1.25f, 1.25f, 1.25f),
        Piece.Statue => (-1.8f, -1.8f, 1.8f, 1.8f),
        Piece.Armour => (-1.1f, -1.1f, 1.1f, 1.1f),
        Piece.Sarcophagus => (-3.8f, -1.8f, 3.8f, 1.8f),
        Piece.Skeleton => (-6.6f, -3f, 6.6f, 3f),
        Piece.Bench => (-2.5f, -.9f, 2.5f, .9f),
        Piece.Chair => (-ChairW / 2, -ChairW / 2, ChairW / 2, ChairW / 2),
        Piece.Range => (-3.5f, -1.5f, 3.5f, 1.6f),
        Piece.Counter or Piece.Worktop or Piece.Sink => (-2.7f, -1.5f, 2.7f, 1.5f),
        Piece.Fridge => (-1.8f, -1.7f, 1.8f, 1.7f),
        Piece.Dresser => (-2.7f, -1.4f, 2.7f, 1.5f),
        Piece.Bathtub => (-3.9f, -1.9f, 3.9f, 1.9f),
        Piece.Toilet => (-1.3f, -1.65f, 1.3f, 1.7f),
        Piece.Basin => (-1.5f, -1.3f, 1.5f, 1.3f),
        Piece.Lockers => (-2.7f, -1.2f, 2.7f, 1.7f),
        Piece.Safe => (-1.6f, -1.6f, 1.6f, 1.6f),
        Piece.Bullion => (-2.8f, -1.8f, 2.8f, 1.8f),
        Piece.Workbench => (-2.7f, -1.6f, 2.7f, 1.6f),
        Piece.ToyShelf => (-2.7f, -1.1f, 2.7f, 1.1f),
        Piece.Presents => (-1.45f, -1.45f, 1.45f, 1.45f),
        Piece.Tree => (-3.1f, -3.1f, 3.1f, 3.1f),
        Piece.Sack => (-1f, -1f, 1f, 1f),
        Piece.RockingHorse => (-1.45f, -.85f, 1.45f, .85f),
        Piece.WineRack => (-2.7f, -1.1f, 2.7f, 1.1f),
        Piece.Trunk => (-2.2f, -1.3f, 2.2f, 1.3f),
        _ => (-.9f, -.9f, .9f, .9f), // chair, plant, nightstand
    };
    static Rect FootRect(Piece p, Vector3 c, int o, int g, float len = 0)
    {
        var (x0, z0, x1, z1) = Foot(p, len); var a = L(c, o, x0, 0, z0); var b = L(c, o, x1, 0, z1);
        return new(MathF.Min(a.X, b.X), MathF.Min(a.Z, b.Z), MathF.Max(a.X, b.X), MathF.Max(a.Z, b.Z), g);
    }

    void BuildFurniture() { foreach (var room in cur.Rooms) Furnish(room); }

    void Furnish(Room room)
    {
        var th = room.T; var placed = new List<Rect>(); var keep = new List<Rect>(); int lamps = 3, group = 0;
        // Keep the vent and the letterbox landing clear.
        if (room == VentRoom) keep.Add(new(Vent.X - 4.4f, Vent.Z - 4.4f, Vent.X + 4.4f, Vent.Z + 4.4f, 0));
        if (room == EntryRoom) keep.Add(new(DoorX - 3.2f, HouseD - 4.5f, DoorX + 3.2f, HouseD, 0));
        if (cur == Main && room.Contains(new(WindowX, 0, HouseD - 1), .1f)) keep.Add(new(WindowX - 3.4f, HouseD - 4.5f, WindowX + 3.4f, HouseD, 0));
        keep.AddRange(entryKeep);
        // Wall pieces (group 0) can sit close together; a centre grouping keeps a vacuum-wide aisle from everything else.
        // (3.4 leaves at least one row of nav cells, so no pocket of floor gets sealed off.)
        static float Pad(int a, int b) => a == b ? (a == 0 ? .3f : .2f) : (a > 0 || b > 0 ? 3.4f : .2f);
        // The space in front of each window and picture on this room's walls.
        var fronts = Views.Where(v => v.Floor == cur.Index && room.Contains(v.AlongX ? new(v.A0 / 2 + v.A1 / 2, 0, v.Face + v.Inward) : new(v.Face + v.Inward, 0, v.A0 / 2 + v.A1 / 2)))
            .Select(v => (v, r: v.AlongX ? new Rect(v.A0, MathF.Min(v.Face, v.Face + v.Inward * ViewDepth), v.A1, MathF.Max(v.Face, v.Face + v.Inward * ViewDepth), 0)
                                         : new Rect(MathF.Min(v.Face, v.Face + v.Inward * ViewDepth), v.A0, MathF.Max(v.Face, v.Face + v.Inward * ViewDepth), v.A1, 0))).ToList();
        // claim: the feature piece may stand in front of a picture (which then isn't hung), never a window.
        bool Put(Piece p, Vector3 c, int o, int g, float len = 0, bool claim = false)
        {
            var r = FootRect(p, c, o, g, len); float m = g > 0 ? 3.4f : .1f;
            if (r.X0 < room.X0 + m || r.X1 > room.X1 - m || r.Z0 < room.Z0 + m || r.Z1 > room.Z1 - m) return false;
            if (keep.Any(k => k.Hits(r, 0)) || placed.Any(q => q.Hits(r, Pad(q.G, g)))) return false;
            bool lamp = lamps > 0 && (p == Piece.FloorLamp || (p is Piece.Table or Piece.Nightstand or Piece.Dining or Piece.Piano or Piece.Plinth && rng.Next(3) > 0));
            // Build it, then measure it: anything taller than the bottom of a window or picture it stands in front of comes
            // straight back out again (lamp and loot spots included).
            int np = Prims.Count, ns = Solids.Count, nsp = Spots.Count, nl = Lamps.Count, nr = Rugs.Count;
            Make(p, c, o, lamp, len);
            float top = 0; for (int i = np; i < Prims.Count; i++) top = MathF.Max(top, Prims[i].C.Y + Prims[i].S.Y / 2);
            var under = fronts.Where(f => f.r.Hits(r, 0) && top > f.v.Y0 + .1f).ToList();
            if (under.Any(f => f.v.Window || !claim))
            {
                Prims.RemoveRange(np, Prims.Count - np); Solids.RemoveRange(ns, Solids.Count - ns); Spots.RemoveRange(nsp, Spots.Count - nsp);
                Lamps.RemoveRange(nl, Lamps.Count - nl); Rugs.RemoveRange(nr, Rugs.Count - nr);
                return false;
            }
            foreach (var f in under) f.v.Off = true;
            placed.Add(r); if (lamp) lamps--;
            Standing.Add((r.X0, r.Z0, r.X1, r.Z1, top, 0));
            return true;
        }

        int col = room.Col, row = room.Row;
        var sides = new (bool alongX, float at, float face, float inward, float a0, float a1, int o)[]
        {
            (false, col == 0 ? -.5f : ColStart(col), room.X0, 1, room.Z0, room.Z1, 1),
            (false, col == cols - 1 ? W + .5f : ColEnd(col), room.X1, -1, room.Z0, room.Z1, 3),
            (true, row == 0 ? -.5f : RowStart(row), room.Z0, 1, room.X0, room.X1, 0),
            (true, row == rows - 1 ? HouseD + .5f : RowEnd(row), room.Z1, -1, room.X0, room.X1, 2),
        };
        // Keep a clear landing inside every doorway, arch and knocked-through wall.
        foreach (var sd in sides) foreach (var h in HolesOn(sd.alongX, sd.at, false).Where(q => q.Y0 < 3))
        {
            float h0 = MathF.Max(h.A0 - 1.2f, sd.a0), h1 = MathF.Min(h.A1 + 1.2f, sd.a1), d0 = sd.face, d1 = sd.face + sd.inward * 3.2f;
            if (h1 <= h0) continue;
            keep.Add(sd.alongX ? new(h0, MathF.Min(d0, d1), h1, MathF.Max(d0, d1), 0) : new(MathF.Min(d0, d1), h0, MathF.Max(d0, d1), h1, 0));
        }
        Vector3 OnWall(int s, Piece p, float a)
        {
            var sd = sides[s]; float d = -Foot(p).z0 + .15f;
            return sd.alongX ? new(a, 0, sd.face + sd.inward * d) : new(sd.face + sd.inward * d, 0, a);
        }
        // Stretches of solid wall, clear of doorways, arches, knocked-through walls and windows. Pieces run right into
        // the corners, the way real rooms are furnished, which also stops little sealed pockets forming there.
        List<(float a, float b)> Usable(int s)
        {
            var sd = sides[s]; var free = new List<(float a, float b)> { (sd.a0 + .15f, sd.a1 - .15f) };
            foreach (var h in HolesOn(sd.alongX, sd.at, true))
            {
                float h0 = h.A0 - 1.2f, h1 = h.A1 + 1.2f; var next = new List<(float a, float b)>();
                foreach (var (a, b) in free) { if (h1 <= a || h0 >= b) next.Add((a, b)); else { if (h0 > a) next.Add((a, h0)); if (h1 < b) next.Add((h1, b)); } }
                free = next;
            }
            return free.Where(q => q.b - q.a > 1.8f).ToList();
        }
        bool WallAt(int s, float a) => !HolesOn(sides[s].alongX, sides[s].at, true).Any(h => h.A0 - 1f < a && h.A1 + 1f > a && h.Y0 < 3);

        // 1. Feature piece, centred on the longest clear wall.
        if (th.Feature is Piece f)
        {
            float w = Foot(f).x1 * 2;
            // Longest stretch first, centred if possible, else slid along until it's clear of the windows.
            var spans = Enumerable.Range(0, 4).SelectMany(s => Usable(s).Select(q => (s, q))).Where(t => t.q.b - t.q.a >= w).OrderByDescending(t => t.q.b - t.q.a);
            bool done = false;
            foreach (var best in spans)
            {
                float centre = (best.q.a + best.q.b) / 2, slack = (best.q.b - best.q.a - w) / 2;
                for (float off = 0; off <= slack && !done; off = off <= 0 ? -off + 1 : -off)
                {
                    float a = centre + off; if (!Put(f, OnWall(best.s, f, a), sides[best.s].o, 0, 0, claim: true)) continue;
                    done = true;
                    if (f == Piece.Bed)
                        for (int k = -1; k <= 1; k += 2) if (a + k * 3.9f - .9f > best.q.a && a + k * 3.9f + .9f < best.q.b) Put(Piece.Nightstand, OnWall(best.s, Piece.Nightstand, a + k * 3.9f), sides[best.s].o, 0);
                }
                if (done) break;
            }
        }
        // 1b. What every kitchen or bathroom has (a sink, a fridge, a toilet...), each on the first stretch of wall it fits.
        var had = new HashSet<Piece>(); if (th.Feature is Piece ft) had.Add(ft);
        foreach (var p in th.Musts ?? Array.Empty<Piece>())
        {
            float w = Foot(p).x1 * 2; bool ok = false;
            foreach (int s in Enumerable.Range(0, 4).OrderBy(_ => rng.Next()))
            {
                foreach (var (a0, a1) in Usable(s).OrderBy(_ => rng.Next()))
                {
                    for (float a = a0 + w / 2; a <= a1 - w / 2 && !ok; a += 1) ok = Put(p, OnWall(s, p, a), sides[s].o, 0);
                    if (ok) break;
                }
                if (ok) break;
            }
            if (ok) had.Add(p);
        }
        // 2. Pieces along the walls, with the odd gap.
        for (int s = 0; s < 4; s++) foreach (var (a0, a1) in Usable(s))
        {
            float cur = a0 + R(0, 1);
            for (int guard = 0; guard < 16 && cur < a1 - 1.8f; guard++)
            {
                if (rng.Next(5) == 0) { cur += R(1.5f, 3.5f); continue; }
                var p = Pick(th.Wall); float w = Foot(p).x1 * 2;
                if ((Single(p) || th.Tiles && p is not (Piece.Counter or Piece.Worktop)) && had.Contains(p)) { cur += 1; continue; } // a kitchen or bathroom has one of each (counters aside)
                if (cur + w > a1) { cur += 1; continue; }
                if (Put(p, OnWall(s, p, cur + w / 2), sides[s].o, 0)) { cur += w + R(.6f, 2.2f); had.Add(p); } else cur += 1;
            }
        }
        // 3. A grouping in the middle (two in a long room).
        float zx0 = room.X0 + 6.2f, zx1 = room.X1 - 6.2f, zz0 = room.Z0 + 6.2f, zz1 = room.Z1 - 6.2f;
        var mid = new Vector3((zx0 + zx1) / 2, 0, (zz0 + zz1) / 2);
        if (th.Centre == Centre.None)
        {   // just a rug, kept clear of the furniture so its edges don't run into anything
            float hx = R(3, 4), hz = R(2.4f, 3);
            var rr = new Rect(mid.X - hx, mid.Z - hz, mid.X + hx, mid.Z + hz, 0);
            if (!placed.Any(q => q.Hits(rr, .1f)) && !keep.Any(k => k.Hits(rr, 0))) Rug(mid, hx, hz);
        }
        else if (zx1 > zx0 && zz1 > zz0)
        {
            bool longX = zx1 - zx0 >= zz1 - zz0; float len = longX ? zx1 - zx0 : zz1 - zz0; var ax = longX ? Vector3.UnitX : Vector3.UnitZ;
            int n = len >= 16 && th.Centre is not (Centre.Dining or Centre.Billiard or Centre.Dinosaur or Centre.Sarcophagus or Centre.Statue or Centre.Bullion or Centre.Tree) ? 2 : 1;
            for (int k = 0; k < n; k++) Group(th.Centre, n == 1 ? mid : mid + ax * (k == 0 ? -1 : 1) * len / 4, longX, n == 1 ? len : len / 2, ++group);
        }
        // Museum galleries keep a dim night light burning in a hanging lantern (not over the stairs).
        if (Museum && !room.Stair)
        {
            var lc = room.Centre + new Vector3(0, 0, 0);
            Vis(Shape.Cylinder, lc + new Vector3(0, 14, 0), new(.08f, 2, .08f), 0x2A2A2AFF);
            Vis(Shape.Cylinder, lc + new Vector3(0, 12.6f, 0), new(1.6f, 1, 1.6f), 0xB98B3EFF, taper: .6f);
            Vis(Shape.Sphere, lc + new Vector3(0, 12f, 0), new(1.2f, .9f, 1.2f), 0xFFE6B0FF, true);
            Lamps.Add(new Lamp { Pos = lc + new Vector3(0, 11.5f, 0), Color = new(.42f, .42f, .4f), Radius = 20 });
        }
        // 4. Corners.
        foreach (var (sx, sz) in new[] { (0, 2), (1, 2), (0, 3), (1, 3) })
        {
            if (rng.Next(10) < 4) continue;
            float x = sx == 0 ? room.X0 + 1.5f : room.X1 - 1.5f, z = sz == 2 ? room.Z0 + 1.5f : room.Z1 - 1.5f;
            if (WallAt(sx, z) && WallAt(sz, x)) Put(Pick(th.Corner), new(x, 0, z), 0, -1);
        }

        void Group(Centre kind, Vector3 c, bool longX, float len, int g)
        {
            int along = longX ? 0 : 1; // lays a piece's width along the long axis
            Vector3 side = longX ? Vector3.UnitZ : Vector3.UnitX, ax = longX ? Vector3.UnitX : Vector3.UnitZ;
            static int Facing(Vector3 d) => MathF.Abs(d.X) > MathF.Abs(d.Z) ? (d.X > 0 ? 1 : 3) : (d.Z > 0 ? 0 : 2);
            void GroupRug(float along2, float across) => Rug(c, longX ? along2 : across, longX ? across : along2);
            switch (kind)
            {
                case Centre.Lounge:
                    if (!Put(Piece.LowTable, c, along, g)) return;
                    GroupRug(4.6f, 4.6f);
                    // Seats either side of the coffee table, or at its ends if the room is too narrow.
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                        if (!Put(sgn < 0 && rng.Next(2) == 0 ? Piece.Sofa : Piece.Armchair, c + side * (sgn * 4f), Facing(-side * sgn), g))
                            Put(Piece.Armchair, c + ax * (sgn * 4.4f), Facing(-ax * sgn), g);
                    break;
                case Centre.Dining:
                {
                    float l = Math.Clamp(len - 2, 5.4f, 10.8f);
                    if (!Put(Piece.Dining, c, along, g, l)) return;
                    GroupRug(l / 2 + 2.6f, 4.8f);
                    int seats = (int)(l / 2.7f);
                    for (int k = 0; k < seats; k++)
                    {
                        float t = -l / 2 + (k + .5f) * l / seats;
                        for (int sgn = -1; sgn <= 1; sgn += 2) Put(Piece.Chair, c + ax * t + side * (sgn * 3.5f), Facing(-side * sgn), g);
                    }
                    for (int sgn = -1; sgn <= 1; sgn += 2) Put(Piece.Chair, c + ax * (sgn * (l / 2 + 1.3f)), Facing(-ax * sgn), g);
                    break;
                }
                case Centre.Desk:
                    if (!Put(Piece.Table, c, along, g)) return;
                    GroupRug(3.6f, 4.4f);
                    Put(Piece.Chair, c + side * 3.7f, Facing(-side), g);
                    break;
                case Centre.Billiard:
                    Put(Piece.Billiard, c, along, g); break;
                case Centre.Display:
                    Put(Piece.Cabinet, c + side * 1.45f, Facing(side), g); Put(Piece.Cabinet, c - side * 1.45f, Facing(-side), g); break;
                case Centre.Crates:
                    Put(Piece.Crates, c, 0, g); if (len >= 13) Put(Piece.Crates, c + ax * 6.2f, 0, g); break;
                case Centre.Table:
                    if (!Put(Piece.Table, c, along, g)) return;
                    GroupRug(4.4f, 4.4f);
                    for (int sgn = -1; sgn <= 1; sgn += 2) { Put(Piece.Chair, c + side * (sgn * 3.7f), Facing(-side * sgn), g); Put(Piece.Chair, c + ax * (sgn * 4f), Facing(-ax * sgn), g); }
                    break;
                // ---- museum ----
                case Centre.Dinosaur:
                    if (Put(Piece.Skeleton, c, rng.Next(2) == 0 ? along : along + 2, g)) break;
                    goto case Centre.Plinths;
                case Centre.Sarcophagus:
                    if (!Put(Piece.Sarcophagus, c, along, g)) goto case Centre.Plinths;
                    for (int sgn = -1; sgn <= 1; sgn += 2) Put(Piece.Plinth, c + ax * (sgn * 6.2f), Facing(-ax * sgn), g);
                    break;
                case Centre.Statue:
                    if (!Put(Piece.Statue, c, Facing(side), g)) goto case Centre.Plinths;
                    for (int sgn = -1; sgn <= 1; sgn += 2) Put(Piece.Bench, c + side * (sgn * 5f), Facing(-side * sgn), g);
                    break;
                case Centre.Bullion:
                    // a cart stacked with gold bars, a safe at each end
                    if (!Put(Piece.Bullion, c, along, g)) return;
                    for (int sgn = -1; sgn <= 1; sgn += 2) Put(Piece.Safe, c + ax * (sgn * 5.6f), Facing(ax * sgn), g);
                    break;
                case Centre.Tree:
                    if (!Put(Piece.Tree, c, 0, g)) goto case Centre.Presents;
                    break;
                case Centre.Presents:
                    // a wrapping table with piles of presents at either end
                    if (Put(Piece.Table, c, along, g)) { GroupRug(4.4f, 4.4f); Put(Piece.Chair, c + side * 3.7f, Facing(-side), g); }
                    for (int sgn = -1; sgn <= 1; sgn += 2) Put(Piece.Presents, c + ax * (sgn * 4.9f), along, g);
                    break;
                case Centre.Benches:
                    for (int sgn = -1; sgn <= 1; sgn += 2) Put(Piece.Bench, c + side * (sgn * 1.2f), Facing(side * sgn), g);
                    break;
                case Centre.Plinths:
                {
                    // A little grid of exhibits, as many as fit.
                    float sp = 4.6f; int na = Math.Clamp((int)((len - 1) / sp) + 1, 1, 3);
                    for (int i = 0; i < na; i++) for (int sgn = -1; sgn <= 1; sgn += 2)
                        Put(Piece.Plinth, c + ax * ((i - (na - 1) / 2f) * sp) + side * (sgn * 2.3f), Facing(side * sgn), g);
                    break;
                }
            }
        }
    }

    void Make(Piece p, Vector3 c, int o, bool lamp, float len)
    {
        switch (p)
        {
            case Piece.Table: Table(c, o, lamp); break;
            case Piece.Bookcase: Bookcase(c, o); break;
            case Piece.Clock: Clock(c, o); break;
            case Piece.Armchair: Armchair(c, o); break;
            case Piece.Sofa: Armchair(c, o, 3.8f); break;
            case Piece.Crates: Crates(c); break;
            case Piece.Cabinet: Cabinet(c, o); break;
            case Piece.Piano: Piano(c, o, lamp); break;
            case Piece.Fireplace: Fireplace(c, o); break;
            case Piece.Bed: Bed(c, o); break;
            case Piece.Wardrobe: Wardrobe(c, o); break;
            case Piece.Chair: Chair(c, o); break;
            case Piece.Plant: Plant(c); break;
            case Piece.FloorLamp: FloorLamp(c, lamp); break;
            case Piece.Billiard: Billiard(c, o); break;
            case Piece.Dining: DiningTable(c, o, len, lamp); break;
            case Piece.LowTable: LowTable(c, o); break;
            case Piece.Nightstand: Nightstand(c, o, lamp); break;
            case Piece.Plinth: Plinth(c, o, lamp); break;
            case Piece.Statue: Statue(c, o); break;
            case Piece.Armour: Armour(c, o); break;
            case Piece.Sarcophagus: Sarcophagus(c, o); break;
            case Piece.Skeleton: Skeleton(c, o); break;
            case Piece.Bench: Bench(c, o); break;
            case Piece.Range: Range(c, o); break;
            case Piece.Counter: Counter(c, o, false); break;
            case Piece.Worktop: Counter(c, o, false, false); break;
            case Piece.Sink: Counter(c, o, true); break;
            case Piece.Fridge: Fridge(c, o); break;
            case Piece.Dresser: Dresser(c, o); break;
            case Piece.Bathtub: Bathtub(c, o); break;
            case Piece.Toilet: Toilet(c, o); break;
            case Piece.Basin: Basin(c, o); break;
            case Piece.Lockers: Lockers(c, o); break;
            case Piece.Safe: Safe(c, o); break;
            case Piece.Bullion: Bullion(c, o); break;
            case Piece.Workbench: Workbench(c, o); break;
            case Piece.ToyShelf: ToyShelf(c, o); break;
            case Piece.Presents: Presents(c, o); break;
            case Piece.Tree: Tree(c, o); break;
            case Piece.Sack: Sack(c, o); break;
            case Piece.RockingHorse: RockingHorse(c, o); break;
            case Piece.WineRack: WineRack(c, o); break;
            case Piece.Trunk: Trunk(c, o); break;
        }
    }

    /// <summary>A wine rack: shelves of bottles lying necks out, with room on top.</summary>
    void WineRack(Vector3 c, int o)
    {
        uint w = Pick(Woods); const float a = 2.7f, z0 = -1.1f, z1 = 1.1f, H = 7.2f;
        LB(c, o, -a, 0, z0, a, H, z0 + .2f, Shade(w, .6f));
        LB(c, o, -a, 0, z0 + .2f, -a + .3f, H, z1, w); LB(c, o, a - .3f, 0, z0 + .2f, a, H, z1, w);
        LB(c, o, -a + .3f, H - .3f, z0 + .2f, a - .3f, H, z1, Shade(w, 1.1f));
        var lie = o % 2 == 0 ? new Vector3(90, 0, 0) : new Vector3(0, 0, 90);
        uint[] glass = { 0x2E4A2AFF, 0x4A1E24FF, 0x3A3420FF, 0x5A2A3AFF };
        for (int s = 0; s < 3; s++)
        {
            float y = s * 2.25f;
            LB(c, o, -a + .3f, y, z0 + .2f, a - .3f, y + .25f, z1, Shade(w, .9f));
            for (float x = -a + .72f; x < a - .5f; x += .64f)
            {
                if (rng.Next(9) == 0) continue; // the odd gap where a bottle's been drunk
                uint g = Pick(glass);
                Vis(Shape.Cylinder, L(c, o, x, y + .58f, -.05f), new(.55f, 1.7f, .55f), g, rot: lie);
                Vis(Shape.Cylinder, L(c, o, x, y + .58f, .95f), new(.22f, .5f, .22f), g, rot: lie);
                Vis(Shape.Sphere, L(c, o, x, y + .58f, 1.2f), new(.24f, .24f, .24f), 0x8A6A3AFF);
            }
        }
        Spot(c, o, -1.4f, H, 0); Spot(c, o, 1.4f, H, 0);
    }

    /// <summary>An old travelling trunk: brass corners and straps, and something left on its lid.</summary>
    void Trunk(Vector3 c, int o)
    {
        uint w = Pick(new uint[] { 0x5A3A24FF, 0x3A4A5AFF, 0x6A2A2AFF, 0x4A5A3AFF }); const float a = 2.2f, z0 = -1.3f, z1 = 1.3f, h = 2.2f;
        LB(c, o, -a, 0, z0, a, h, z1, w);
        LB(c, o, -a - .05f, h, z0 - .05f, a + .05f, h + .4f, z1 + .05f, Shade(w, 1.2f));
        foreach (float x in new[] { -1.3f, 1.3f }) Prims.Add(new Prim(Shape.Box, L(c, o, x, (h + .4f) / 2, 0), Sz(o, .3f, h + .5f, z1 - z0 + .2f), 0xB98B3EFF));
        Prims.Add(new Prim(Shape.Box, L(c, o, 0, h - .5f, z1 + .06f), Sz(o, .5f, .5f, .12f), 0xE2B34CFF));
        Spot(c, o, -1, h + .4f, 0); Spot(c, o, 1, h + .4f, 0);
    }

    void Rug(Vector3 c, float hx, float hz)
    {
        // Rugs lie at the same height, so two that overlapped would flicker into each other; skip any that would
        // overlap another rug or the vent grate.
        if (Rugs.Any(r => MathF.Abs(r.y) < .5f && r.x0 < c.X + hx && r.x1 > c.X - hx && r.z0 < c.Z + hz && r.z1 > c.Z - hz)) return; // (other storeys' are already in place, well away)
        if (cur == Main && MathF.Abs(Vent.X - c.X) < hx + 1.6f && MathF.Abs(Vent.Z - c.Z) < hz + 1.6f) return;
        uint col = Pick(Cloths);
        Rugs.Add((c.X - hx, c.Z - hz, c.X + hx, c.Z + hz, 0));
        Vis(Shape.Box, new(c.X, .02f, c.Z), new(hx * 2, .08f, hz * 2), Shade(col, .75f));
        Vis(Shape.Box, new(c.X, .05f, c.Z), new(hx * 2 - .5f, .08f, hz * 2 - .5f), 0xD8B878FF);
        Vis(Shape.Box, new(c.X, .08f, c.Z), new(hx * 2 - .8f, .08f, hz * 2 - .8f), col);
    }

    static Vector3 L(Vector3 c, int o, float x, float y, float z) => c + o switch { 0 => new Vector3(x, y, z), 1 => new Vector3(z, y, -x), 2 => new Vector3(-x, y, -z), _ => new Vector3(-z, y, x) };
    static Vector3 Sz(int o, float x, float y, float z) => o % 2 == 0 ? new(x, y, z) : new(z, y, x);
    static Box BoxL(Vector3 c, int o, float x0, float y0, float z0, float x1, float y1, float z1)
    { var a = L(c, o, x0, y0, z0); var b = L(c, o, x1, y1, z1); return new Box(Vector3.Min(a, b), Vector3.Max(a, b)); }
    void LB(Vector3 c, int o, float x0, float y0, float z0, float x1, float y1, float z1, uint col, Surface s = Surface.Hard, bool glass = false)
    { var b = BoxL(c, o, x0, y0, z0, x1, y1, z1); Block(b.Min, b.Max, col, s, true, glass); }
    void Spot(Vector3 c, int o, float x, float y, float z) => Spots.Add(L(c, o, x, y + .05f, z));

    void TableLamp(Vector3 p)
    {
        Block(p + new Vector3(-.3f, 0, -.3f), p + new Vector3(.3f, 1.3f, .3f), 0, visible: false);
        Vis(Shape.Cylinder, p + new Vector3(0, .1f, 0), new(.9f, .2f, .9f), 0xB98B3EFF);
        Vis(Shape.Cylinder, p + new Vector3(0, .8f, 0), new(.2f, 1.4f, .2f), 0xB98B3EFF);
        Vis(Shape.Cylinder, p + new Vector3(0, 1.9f, 0), new(1.8f, 1.1f, 1.8f), 0xFFC97AFF, true, .55f);
        Lamps.Add(new Lamp { Pos = p + new Vector3(0, 2.2f, 0), Color = new(1.25f, .78f, .38f), Radius = 15 });
    }

    void Table(Vector3 c, int o, bool lamp)
    {
        // Table height is about 1.65x a chair seat's, as in a real room (75cm table, 46cm seat at this scale of ~20cm a unit).
        uint w = Pick(Woods); const float h = TableH; float a = 2.7f, b = R(1.8f, 2.4f);
        LB(c, o, -a, h - .45f, -b, a, h, b, w);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2)
            LB(c, o, i < 0 ? -a : a - .55f, 0, j < 0 ? -b : b - .55f, i < 0 ? -a + .55f : a, h - .45f, j < 0 ? -b + .55f : b, Shade(w, .8f));
        // cloth runner, purely visual
        Prims.Add(new Prim(Shape.Box, L(c, o, 0, h + .01f, 0), Sz(o, 1.8f, .06f, b * 2 + .06f), Pick(Cloths)));
        if (lamp) TableLamp(L(c, o, 0, h, 0));
        Spot(c, o, -1.8f, h, -.8f); Spot(c, o, 1.8f, h, .8f); if (!lamp) Spot(c, o, 0, h, 0);
        if (rng.Next(2) == 0) { float s = 1.5f; LB(c, o, -s / 2, 0, -s / 2, s / 2, s, s / 2, 0xA9844FFF); Spot(c, o, 0, s, 0); }
    }

    void Bookcase(Vector3 c, int o)
    {
        uint w = Pick(Woods); const float a = 2.7f, z0 = -1.1f, z1 = 1.1f, bay = 3f;
        LB(c, o, -a, 0, z0, a, 9.6f, z0 + .2f, Shade(w, .65f));
        LB(c, o, -a, 0, z0 + .2f, -a + .35f, 9.6f, z1, w); LB(c, o, a - .35f, 0, z0 + .2f, a, 9.6f, z1, w);
        for (int s = 0; s < 4; s++)
        {
            float y = .3f + s * bay;
            LB(c, o, -a + .35f, y - .3f, z0 + .2f, a - .35f, y, z1, Shade(w, 1.1f));
            if (s == 3) break;
            // books fill one side, loot sits on the other
            int side = rng.Next(2) == 0 ? -1 : 1; float x = (a - .4f) * side, room = R(1.7f, 2.7f), h = 0, start = x;
            while (room > 0)
            {
                float th = R(.22f, .45f), bh = R(1.6f, 2.4f); h = Math.Max(h, bh);
                float nx = x - side * th;
                Vis(Shape.Box, L(c, o, (x + nx) / 2, y + bh / 2, z0 + 1f), Sz(o, th - .03f, bh, 1.4f), Shade(Pick(Cloths), R(.7f, 1.2f)));
                x = nx; room -= th;
            }
            Solids.Add(new Solid { B = BoxL(c, o, Math.Min(start, x), y, z0 + .2f, Math.Max(start, x), y + h, z0 + 1.7f) });
            Spot(c, o, -side * 1.4f, y, .2f);
        }
        Spot(c, o, R(-1.5f, 1.5f), 9.6f, 0);
    }

    void Clock(Vector3 c, int o)
    {
        uint w = Pick(Woods); var face = o % 2 == 0 ? new Vector3(90, 0, 0) : new Vector3(0, 0, 90);
        LB(c, o, -1.3f, 0, -1, 1.3f, 1.6f, 1, w);
        LB(c, o, -1.3f, 1.6f, -1, 1.3f, 7, .8f, Shade(w, .85f)); // sides stay flush so they can be climbed
        LB(c, o, -1.3f, 7, -1, 1.3f, 9.6f, 1, w);
        Vis(Shape.Cylinder, L(c, o, 0, 8.3f, 1.02f), new(2, .1f, 2), 0xF5E6C0FF, true, 1, face);
        Vis(Shape.Box, L(c, o, 0, 8.65f, 1.1f), Sz(o, .1f, .75f, .05f), 0x20180FFF);
        Vis(Shape.Box, L(c, o, .25f, 8.3f, 1.1f), Sz(o, .55f, .1f, .05f), 0x20180FFF);
        Vis(Shape.Box, L(c, o, 0, 4.3f, .8f), Sz(o, 1.3f, 4, .06f), 0x20180FFF);
        Vis(Shape.Cylinder, L(c, o, 0, 3.1f, .86f), new(.8f, .08f, .8f), 0xE0B050FF, false, 1, face);
        Vis(Shape.Box, L(c, o, 0, 4.6f, .86f), Sz(o, .08f, 2.6f, .05f), 0xE0B050FF);
        LB(c, o, 1.3f, 0, -1, 2.7f, 3, 1, 0xA9844FFF);
        LB(c, o, -2.7f, 0, -.8f, -1.3f, 1.6f, .8f, 0x8A6A3FFF);
        Spot(c, o, 2, 3, 0); Spot(c, o, -2, 1.6f, 0); Spot(c, o, 0, 9.6f, 0);
    }

    /// <summary>An armchair, or a sofa when wider.</summary>
    void Armchair(Vector3 c, int o, float hw = 2.4f)
    {
        uint f = Pick(Cloths);
        LB(c, o, -hw, Gap, -2.2f, hw, 2.6f, 2.2f, f, Surface.Soft);   // up on legs: room to crawl underneath
        LB(c, o, -hw, 2.6f, -2.2f, hw, 7, -1.1f, Shade(f, 1.1f), Surface.Soft);
        LB(c, o, -hw, 2.6f, -1.1f, -hw + .8f, 4.2f, 2.2f, Shade(f, 1.15f), Surface.Soft);
        LB(c, o, hw - .8f, 2.6f, -1.1f, hw, 4.2f, 2.2f, Shade(f, 1.15f), Surface.Soft);
        LB(c, o, -hw + .85f, 2.6f, -1.05f, hw - .85f, 3.1f, 2.1f, Shade(f, 1.3f), Surface.Soft);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) LB(c, o, i * (hw - .4f) - .25f, 0, j * 1.8f - .25f, i * (hw - .4f) + .25f, Gap, j * 1.8f + .25f, 0x3A261AFF);
        Spot(c, o, .3f, 3.1f, .6f); Spot(c, o, -.8f, 7, -1.65f); if (hw > 3) Spot(c, o, hw - 1.6f, 3.1f, .4f);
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
        Spot(c, 0, 1.4f, 2.4f, -1.1f); Spot(c, 0, -1.2f, 2, 1.5f); Spot(c, 0, -1.1f, 4.8f, -1.2f);
    }

    void Cabinet(Vector3 c, int o)
    {
        uint w = Pick(Woods);
        LB(c, o, -2.7f, 0, -1.3f, 2.7f, 3, 1.3f, w);
        Prims.Add(new Prim(Shape.Box, L(c, o, 0, 3.02f, 0), Sz(o, 5.1f, .06f, 2.3f), 0x7B2F45FF));
        // glass case, open along the front
        LB(c, o, -2.7f, 3, -1.3f, 2.7f, 5.4f, -1.2f, 0x9FD0E0FF, glass: true);
        LB(c, o, -2.7f, 3, -1.2f, -2.6f, 5.4f, 1.3f, 0x9FD0E0FF, glass: true);
        LB(c, o, 2.6f, 3, -1.2f, 2.7f, 5.4f, 1.3f, 0x9FD0E0FF, glass: true);
        LB(c, o, -2.7f, 5.4f, -1.3f, 2.7f, 5.6f, 1.3f, 0xB98B3EFF);
        Lamps.Add(new Lamp { Pos = L(c, o, 0, 4.9f, 0), Color = new(.7f, .7f, .55f), Radius = 7 });
        Spot(c, o, -1.7f, 3, -.2f); Spot(c, o, 0, 3, -.2f); Spot(c, o, 1.7f, 3, -.2f);
    }

    void Piano(Vector3 c, int o, bool lamp)
    {
        const uint w = 0x2E2230FF;
        LB(c, o, -2.7f, 0, -1.6f, 2.7f, 6.4f, 0, w);
        LB(c, o, -2.7f, 2.6f, 0, 2.7f, 3.2f, 1.6f, w, Surface.Piano);
        LB(c, o, -2.7f, 0, 1.1f, -2.2f, 2.6f, 1.6f, w); LB(c, o, 2.2f, 0, 1.1f, 2.7f, 2.6f, 1.6f, w);
        for (int i = 0; i < 14; i++)
        {
            float x = -2.45f + i * .377f;
            Prims.Add(new Prim(Shape.Box, L(c, o, x, 3.22f, .85f), Sz(o, .35f, .1f, 1.3f), 0xEFE8D8FF));
            if (i % 7 is not (2 or 6)) Prims.Add(new Prim(Shape.Box, L(c, o, x + .19f, 3.3f, .6f), Sz(o, .18f, .12f, .7f), 0x18141AFF));
        }
        if (lamp) TableLamp(L(c, o, 1.9f, 6.4f, -.8f));
        Spot(c, o, -1.6f, 6.4f, -.8f); Spot(c, o, .3f, 6.4f, -.8f); Spot(c, o, 1.2f, 3.2f, .8f);
    }

    void Fireplace(Vector3 c, int o)
    {
        const uint stone = 0x8C8478FF, marble = 0xD8D0C8FF, soot = 0x1A1414FF;
        LB(c, o, -3.2f, 0, -1.3f, 3.2f, .3f, 1.6f, stone);                        // hearth
        LB(c, o, -3.2f, .3f, -1.3f, -2f, 4f, .6f, marble); LB(c, o, 2f, .3f, -1.3f, 3.2f, 4f, .6f, marble);
        LB(c, o, -3.2f, 4f, -1.3f, 3.2f, 5f, .6f, marble);                        // lintel
        LB(c, o, -2f, .3f, -1.3f, 2f, 4f, -.9f, soot);                            // back of the firebox
        LB(c, o, -3.5f, 5f, -1.3f, 3.5f, 5.45f, 1.1f, Pick(Woods));               // mantel shelf
        LB(c, o, -2.6f, 5.45f, -1.3f, 2.6f, 12.5f, -.5f, Shade(stone, .9f));      // chimney breast
        Vis(Shape.Box, L(c, o, 0, .55f, -.2f), Sz(o, 2.6f, .4f, .6f), 0x5A3420FF);
        Vis(Shape.Box, L(c, o, 0, .85f, -.25f), Sz(o, 2.2f, .3f, .4f), 0xFF7A30FF, true);
        Vis(Shape.Box, L(c, o, 0, 8.5f, -.45f), Sz(o, 3.2f, 2.4f, .12f), 0xB98B3EFF); // a mirror frame over the mantel
        Vis(Shape.Box, L(c, o, 0, 8.5f, -.38f), Sz(o, 2.8f, 2f, .06f), 0x8FA8C0FF, true);
        Lamps.Add(new Lamp { Pos = L(c, o, 0, 1.6f, .9f), Color = new(1.5f, .6f, .22f), Radius = 14 });
        Spot(c, o, -2.5f, 5.45f, .4f); Spot(c, o, 0, 5.45f, .5f); Spot(c, o, 2.5f, 5.45f, .4f);
    }

    void Bed(Vector3 c, int o)
    {
        uint w = Pick(Woods), sheet = Pick(Cloths);
        LB(c, o, -2.6f, 0, -3.8f, 2.6f, 6f, -3.4f, w);                           // headboard, against the wall
        LB(c, o, -2.6f, 0, 3.2f, 2.6f, 3.6f, 3.6f, w);                            // footboard
        LB(c, o, -2.5f, 0, -3.4f, 2.5f, 1.8f, 3.2f, Shade(w, .8f));
        LB(c, o, -2.4f, 1.8f, -3.4f, 2.4f, 2.9f, 3.1f, 0xE8E0D0FF, Surface.Soft); // mattress muffles footsteps
        Vis(Shape.Box, L(c, o, 0, 2.95f, .9f), Sz(o, 4.9f, .12f, 4.4f), sheet);
        for (int i = -1; i <= 1; i += 2) Vis(Shape.Box, L(c, o, i * 1.15f, 3.2f, -2.7f), Sz(o, 1.9f, .5f, 1.1f), 0xF4F0E8FF);
        Spot(c, o, -1.2f, 2.9f, .6f); Spot(c, o, 1.2f, 2.9f, 1.9f); Spot(c, o, 0, 6f, -3.6f);
    }

    void Wardrobe(Vector3 c, int o)
    {
        uint w = Pick(Woods);
        LB(c, o, -2.5f, 0, -1.2f, 2.5f, 9.2f, 1.2f, w);
        LB(c, o, -2.7f, 9.2f, -1.3f, 2.7f, 9.6f, 1.35f, Shade(w, .8f));
        for (int i = -1; i <= 1; i += 2)
        {
            Vis(Shape.Box, L(c, o, i * 1.22f, 4.8f, 1.22f), Sz(o, 2.2f, 8f, .06f), Shade(w, 1.15f));
            Vis(Shape.Sphere, L(c, o, i * .3f, 4.8f, 1.32f), new(.25f, .25f, .25f), 0xE2B34CFF);
        }
        Spot(c, o, R(-1.5f, 1.5f), 9.6f, 0);
    }

    // ---- kitchen and bathroom --------------------------------------------------------------------
    const uint China = 0xF2F0EAFF, Chrome = 0xC8CCD0FF, Brass = 0xC9A24AFF;
    /// <summary>The kitchen's cupboard paint, picked once per house so all its units match.</summary>
    uint UnitPaint => unitPaint ??= Pick(new uint[] { 0x5E7A6AFF, 0xE2DAC4FF, 0x3E5068FF, 0x7A4A3AFF });
    uint? unitPaint;
    /// <summary>A disc facing out from the wall (plates on a dresser), for a piece turned to <paramref name="o"/>.</summary>
    static Vector3 FaceOut(int o) => o % 2 == 0 ? new Vector3(90, 0, 0) : new Vector3(0, 0, 90);

    /// <summary>A range cooker in the old chimney alcove: brick piers, a mantel shelf over it and the chimney breast above.</summary>
    void Range(Vector3 c, int o)
    {
        uint enamel = Pick(new uint[] { 0x8E2F2FFF, 0x2F5E4AFF, 0xE6DFCCFF, 0x2E3A50FF }); const uint brick = 0x9A5A44FF;
        LB(c, o, -3.5f, 0, -1.5f, -2.6f, 12.5f, .4f, brick); LB(c, o, 2.6f, 0, -1.5f, 3.5f, 12.5f, .4f, brick);
        LB(c, o, -3.42f, 6.2f, -1.42f, 3.42f, 6.65f, 1.1f, Pick(Woods));              // mantel shelf, a hop up from the hotplates
        LB(c, o, -2.6f, 6.65f, -1.5f, 2.6f, 12.5f, -.6f, Shade(brick, .9f));          // chimney breast
        LB(c, o, -2.4f, 0, -1.5f, 2.4f, 4.3f, 1.4f, enamel);                           // the cooker
        for (int i = -1; i <= 1; i += 2)
        {
            Vis(Shape.Box, L(c, o, i * 1.15f, 2.1f, 1.43f), Sz(o, 2f, 2.6f, .06f), Shade(enamel, 1.12f));   // oven doors
            LB(c, o, i * 1.2f - .8f, 4.3f, -.9f, i * 1.2f + .8f, 4.55f, .7f, Chrome);                        // hotplate lids
            Vis(Shape.Cylinder, L(c, o, i * 1.2f, 4.6f, -.1f), new(1.5f, .18f, 1.5f), Chrome);
        }
        Vis(Shape.Box, L(c, o, 0, 3.85f, 1.62f), Sz(o, 4.4f, .12f, .12f), Chrome);    // towel rail
        Vis(Shape.Box, L(c, o, -.9f, 3.6f, 1.75f), Sz(o, 1.2f, 1f, .05f), Pick(Cloths)); // a tea towel on it
        Lamps.Add(new Lamp { Pos = L(c, o, 0, 2.4f, 2.6f), Color = new(1.1f, .62f, .3f), Radius = 9 });
        Spot(c, o, -2.9f, 6.65f, .5f); Spot(c, o, 2.9f, 6.65f, .5f); Spot(c, o, 0, 6.65f, .6f);
    }

    /// <summary>A run of base units with a worktop (a sink in it, if <paramref name="sink"/>) and a wall cupboard over it, unless
    /// it's low enough to stand under a window.</summary>
    void Counter(Vector3 c, int o, bool sink, bool cupboard = true)
    {
        uint unit = UnitPaint, top = sink ? 0xD9D2C2FF : 0x9A6B40FF; const float h = 4.3f;
        LB(c, o, -2.7f, 0, -1.5f, 2.7f, .35f, 1.15f, Shade(unit, .55f));             // kick plinth
        LB(c, o, -2.7f, .35f, -1.5f, 2.7f, h, 1.35f, unit);                            // base units
        LB(c, o, -2.7f, h, -1.5f, 2.7f, h + .3f, 1.5f, top);                           // worktop
        for (int i = -1; i <= 1; i += 2)
        {
            Vis(Shape.Box, L(c, o, i * 1.33f, 2.3f, 1.37f), Sz(o, 2.4f, 3.4f, .06f), Shade(unit, 1.12f));
            Vis(Shape.Sphere, L(c, o, i * .35f, 3.7f, 1.45f), new(.22f, .22f, .22f), Brass);
        }
        if (sink)
        {   // a white butler sink set into the worktop, with a pair of taps on the back edge
            Vis(Shape.Box, L(c, o, 0, h + .31f, -.15f), Sz(o, 2.6f, .06f, 1.9f), China);
            Vis(Shape.Box, L(c, o, 0, h + .33f, -.15f), Sz(o, 2.1f, .06f, 1.4f), 0x9AA8B0FF);
            for (int i = -1; i <= 1; i += 2) Vis(Shape.Cylinder, L(c, o, i * .45f, h + .75f, -1.15f), new(.22f, .9f, .22f), Chrome);
            Vis(Shape.Box, L(c, o, 0, h + 1.2f, -.85f), Sz(o, .18f, .16f, .8f), Chrome);
        }
        Spot(c, o, sink ? -2f : -1.3f, h + .3f, .5f); Spot(c, o, sink ? 2f : 1.3f, h + .3f, .6f);
        if (!cupboard) { Spot(c, o, 0, h + .3f, -.8f); return; }
        // the wall cupboard, which a bunny can cling up to
        LB(c, o, -2.7f, 7f, -1.5f, 2.7f, 9.6f, -.2f, unit);
        for (int i = -1; i <= 1; i += 2) Vis(Shape.Box, L(c, o, i * 1.33f, 8.3f, -.17f), Sz(o, 2.4f, 2.2f, .06f), Shade(unit, 1.12f));
        Spot(c, o, R(-1.6f, 1.6f), 9.6f, -.85f);
    }

    void Fridge(Vector3 c, int o)
    {
        const uint body = 0xE6E4DCFF;
        LB(c, o, -1.8f, 0, -1.7f, 1.8f, 9.2f, 1.5f, body);
        Vis(Shape.Box, L(c, o, 0, 6.3f, 1.52f), Sz(o, 3.5f, .08f, .04f), 0x9A9890FF);        // freezer door line
        Vis(Shape.Box, L(c, o, 1.35f, 7.6f, 1.62f), Sz(o, .18f, 1.6f, .18f), Chrome);
        Vis(Shape.Box, L(c, o, 1.35f, 4.2f, 1.62f), Sz(o, .18f, 2.4f, .18f), Chrome);
        for (int k = 0; k < 3; k++) Vis(Shape.Box, L(c, o, R(-1.2f, .6f), R(3.4f, 8.4f), 1.53f + k * .03f), Sz(o, R(.5f, .9f), R(.6f, 1f), .03f), Pick(Cloths)); // notes stuck on with magnets, never quite flush with each other
        Spot(c, o, 0, 9.2f, -.1f);
    }

    /// <summary>A Welsh dresser: a cupboard below and a rack of plates on shelves above.</summary>
    void Dresser(Vector3 c, int o)
    {
        uint w = Pick(Woods); var face = FaceOut(o);
        LB(c, o, -2.7f, 0, -1.4f, 2.7f, 4f, 1.4f, w);
        for (int i = -1; i <= 1; i++) Vis(Shape.Box, L(c, o, i * 1.75f, 2f, 1.42f), Sz(o, 1.5f, 3.2f, .05f), Shade(w, 1.15f));
        LB(c, o, -2.7f, 4f, -1.4f, 2.7f, 4.25f, 1.5f, Shade(w, 1.1f));                  // top
        LB(c, o, -2.7f, 4.25f, -1.4f, 2.7f, 9.6f, -1.2f, Shade(w, .7f));                // back board
        LB(c, o, -2.7f, 4.25f, -1.2f, -2.4f, 9.6f, -.2f, w); LB(c, o, 2.4f, 4.25f, -1.2f, 2.7f, 9.6f, -.2f, w);
        LB(c, o, -2.7f, 9.6f, -1.4f, 2.7f, 9.85f, -.1f, Shade(w, 1.1f));                // cornice
        foreach (float y in new[] { 6f, 7.8f })
        {
            LB(c, o, -2.4f, y - .2f, -1.2f, 2.4f, y, -.2f, w);
            int side = rng.Next(2) == 0 ? -1 : 1;                                        // plates along one half, loot on the other
            for (int k = 0; k < 3; k++)
            {
                float x = side * (.4f + k * .7f);
                Vis(Shape.Cylinder, L(c, o, x, y + .55f, -1.05f), new(1f, .06f, 1f), 0x3E5A9AFF, false, 1, face);
                Vis(Shape.Cylinder, L(c, o, x, y + .55f, -1f), new(.8f, .06f, .8f), 0xEEF0F4FF, false, 1, face);
            }
            Spot(c, o, -side * 1.5f, y, -.7f);
        }
        Spot(c, o, -1.4f, 4.25f, .7f); Spot(c, o, 1.4f, 4.25f, .7f); Spot(c, o, 0, 9.85f, -.75f);
    }

    /// <summary>A roll-top bath on claw feet, high enough off the floor for a crouching bunny (or a vacuum) to get under.</summary>
    void Bathtub(Vector3 c, int o)
    {
        uint outside = Pick(new uint[] { 0x2E3A50FF, 0x6A2E34FF, China, 0x3F5E52FF }); const float a = 3.9f, b = 1.9f, rim = 3.4f;
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2)
        {
            LB(c, o, i * (a - .7f) - .25f, 0, j * (b - .45f) - .25f, i * (a - .7f) + .25f, Gap, j * (b - .45f) + .25f, Brass);
            Vis(Shape.Sphere, L(c, o, i * (a - .7f), .2f, j * (b - .45f)), new(.6f, .4f, .6f), Brass);
        }
        LB(c, o, -a, Gap, -b, a, rim - .6f, b, outside);                                 // the tub itself, with a shallow dip inside
        LB(c, o, -a, rim - .6f, -b, a, rim, -b + .35f, China); LB(c, o, -a, rim - .6f, b - .35f, a, rim, b, China);
        LB(c, o, -a, rim - .6f, -b + .35f, -a + .45f, rim, b - .35f, China); LB(c, o, a - .45f, rim - .6f, -b + .35f, a, rim, b - .35f, China);
        Vis(Shape.Box, L(c, o, 0, rim - .58f, 0), Sz(o, 2 * a - .9f, .04f, 2 * b - .7f), 0xDCE8F0FF);
        LB(c, o, -.9f, rim, -b, .9f, rim + .15f, b, Chrome);                             // a bath rack across the middle
        for (int i = -1; i <= 1; i += 2) Vis(Shape.Cylinder, L(c, o, i * .4f - a + 1.1f, rim + .45f, -b + .2f), new(.25f, .9f, .25f), Chrome); // taps at one end
        Spot(c, o, 0, rim + .15f, 0); Spot(c, o, -2.3f, rim - .6f, .1f); Spot(c, o, 2.4f, rim - .6f, -.1f);
    }

    void Toilet(Vector3 c, int o)
    {
        uint seat = Pick(Woods);
        LB(c, o, -.5f, 0, -1.6f, .5f, 2.6f, -.8f, China);                                // the pipe up the back
        LB(c, o, -1.2f, 2.6f, -1.6f, 1.2f, 5.4f, -.7f, China);                            // cistern
        LB(c, o, -1.3f, 5.4f, -1.65f, 1.3f, 5.6f, -.6f, China);                           // its lid
        LB(c, o, -.6f, 0, -.8f, .6f, 1.6f, .9f, China);                                   // pedestal
        LB(c, o, -1f, 1.6f, -.9f, 1f, 2.2f, 1.6f, China);                                 // bowl
        Vis(Shape.Box, L(c, o, 0, 2.27f, .4f), Sz(o, 1.9f, .12f, 2.2f), seat);
        Vis(Shape.Box, L(c, o, 0, 3.4f, -.6f), Sz(o, 1.9f, 2.2f, .1f), seat);             // the lid, up
        Vis(Shape.Box, L(c, o, -.85f, 5f, -.66f), Sz(o, .5f, .14f, .1f), Chrome);         // flush handle
        Spot(c, o, 0, 5.6f, -1.1f);
    }

    /// <summary>A pedestal basin, with a glass shelf and a mirror on the wall above it.</summary>
    void Basin(Vector3 c, int o)
    {
        LB(c, o, -.45f, 0, -1.3f, .45f, 3.4f, -.4f, China);
        LB(c, o, -1.5f, 3.4f, -1.3f, 1.5f, 4.3f, 1.2f, China);
        Vis(Shape.Box, L(c, o, 0, 4.32f, 0), Sz(o, 2.2f, .04f, 1.6f), 0xC8D8E0FF);
        for (int i = -1; i <= 1; i += 2) Vis(Shape.Cylinder, L(c, o, i * .5f, 4.65f, -1f), new(.22f, .7f, .22f), Chrome);
        LB(c, o, -1.4f, 5.4f, -1.3f, 1.4f, 5.6f, -.5f, 0xBFD8E0FF, glass: true);
        Vis(Shape.Box, L(c, o, 0, 8f, -1.27f), Sz(o, 2.6f, 3.4f, .06f), 0xB98B3EFF);
        Vis(Shape.Box, L(c, o, 0, 8f, -1.22f), Sz(o, 2.3f, 3.1f, .04f), 0x8FA8C0FF, true);
        Spot(c, o, -1f, 4.3f, .6f); Spot(c, o, 0, 5.6f, -.9f);
    }

    // ---- the museum vault ------------------------------------------------------------------------
    const uint Steel = 0x7A8088FF, Gilt = 0xF0C040FF;
    /// <summary>A wall of safe-deposit boxes, a few drawers left pulled out (something sits on each).</summary>
    void Lockers(Vector3 c, int o)
    {
        LB(c, o, -2.7f, 0, -1.2f, 2.7f, 9.6f, .6f, Steel);
        LB(c, o, -2.7f, 9.6f, -1.2f, 2.7f, 9.85f, .7f, Shade(Steel, .8f));
        const int nc = 4, nr = 6; const float cw = 5.4f / nc, rh = 9.2f / nr;
        var open = new HashSet<(int, int)>();
        while (open.Count < 2) open.Add((rng.Next(nc), rng.Next(1, 4))); // rows 1-3: low enough to hop between
        for (int i = 0; i < nc; i++) for (int j = 0; j < nr; j++)
        {
            float x = -2.7f + (i + .5f) * cw, y = .4f + (j + .5f) * rh;
            if (open.Contains((i, j)))
            {   // the box's dark hole, and its drawer pulled out with the lid up
                Vis(Shape.Box, L(c, o, x, y, .61f), Sz(o, cw - .2f, rh - .25f, .04f), 0x1A1C20FF);
                LB(c, o, x - cw / 2 + .15f, y - rh / 2 + .2f, .45f, x + cw / 2 - .15f, y - rh / 2 + .55f, 1.7f, Shade(Steel, 1.1f));
                Spot(c, o, x, y - rh / 2 + .55f, 1.15f);
                continue;
            }
            Vis(Shape.Box, L(c, o, x, y, .62f), Sz(o, cw - .12f, rh - .14f, .05f), Shade(Steel, R(1.05f, 1.2f)));
            Vis(Shape.Sphere, L(c, o, x + cw / 2 - .3f, y, .68f), new(.16f, .16f, .16f), Gilt);
        }
        Spot(c, o, R(-1.6f, 1.6f), 9.85f, -.3f);
    }

    /// <summary>A squat old safe with a dial and a handle, its door shut.</summary>
    void Safe(Vector3 c, int o)
    {
        uint body = Pick(new uint[] { 0x2E4A3AFF, 0x3A3E48FF, 0x5A2A28FF });
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) LB(c, o, i * 1.2f - .2f, 0, j * 1.2f - .2f, i * 1.2f + .2f, .35f, j * 1.2f + .2f, 0x2A2A2AFF);
        LB(c, o, -1.6f, .35f, -1.6f, 1.6f, 3.8f, 1.35f, body);
        Vis(Shape.Box, L(c, o, 0, 2.05f, 1.37f), Sz(o, 2.6f, 2.9f, .05f), Shade(body, 1.2f));
        Vis(Shape.Box, L(c, o, 0, 2.05f, 1.4f), Sz(o, 2.4f, 2.7f, .04f), Gilt);
        Vis(Shape.Box, L(c, o, 0, 2.05f, 1.43f), Sz(o, 2.3f, 2.6f, .04f), body);
        Vis(Shape.Cylinder, L(c, o, -.3f, 2.5f, 1.5f), new(.9f, .14f, .9f), 0xD0D4D8FF, false, 1, FaceOut(o));
        Vis(Shape.Box, L(c, o, .7f, 1.6f, 1.55f), Sz(o, .18f, .9f, .18f), Gilt);
        Spot(c, o, -.7f, 3.8f, -.3f); Spot(c, o, .8f, 3.8f, .4f);
    }

    /// <summary>A steel trolley loaded with gold bars: bars stacked on top (loot sits round them) and more on the shelf below.</summary>
    void Bullion(Vector3 c, int o)
    {
        const float h = 3.2f;
        LB(c, o, -2.8f, h - .3f, -1.8f, 2.8f, h, 1.8f, Steel);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2)
        {
            LB(c, o, i * 2.55f - .2f, .3f, j * 1.55f - .2f, i * 2.55f + .2f, h - .3f, j * 1.55f + .2f, Shade(Steel, .8f));
            Vis(Shape.Cylinder, L(c, o, i * 2.55f, .2f, j * 1.55f), new(.5f, .4f, .5f), 0x2A2A2AFF);
        }
        Vis(Shape.Box, L(c, o, 0, 1.05f, 0), Sz(o, 4.9f, .12f, 3.1f), Shade(Steel, .9f));             // the lower shelf...
        for (int k = 0; k < 6; k++) Vis(Shape.Box, L(c, o, -1.8f + k * .72f, 1.33f, R(-.6f, .6f)), Sz(o, .6f, .42f, 1.3f), Shade(Gilt, R(.9f, 1.05f))); // ...and its bars
        // the pile on top: a solid stack, with bars drawn over it
        LB(c, o, -1.7f, h, -.8f, .1f, h + .5f, .8f, Shade(Gilt, .85f));
        for (int k = 0; k < 3; k++) for (int r = 0; r < 2; r++)
            Vis(Shape.Box, L(c, o, -1.4f + k * .6f, h + .54f, -.4f + r * .8f), Sz(o, .5f, .06f, .7f), Shade(Gilt, 1.08f));
        LB(c, o, -1.3f, h + .5f, -.4f, -.3f, h + .9f, .4f, Gilt);
        Spot(c, o, 1.6f, h, -.9f); Spot(c, o, 1.6f, h, .9f); Spot(c, o, -.8f, h + .9f, 0);
    }

    // ---- Santa's workshop --------------------------------------------------------------------------
    const uint WsRed = 0x8E2A26FF, Snow = 0xEEF2F6FF;
    static readonly uint[] Wraps = { 0xC8303AFF, 0x2E7A46FF, 0x2E5AA8FF, 0xE8C040FF, 0x8A3AA8FF, 0xF0ECE4FF };

    /// <summary>A string of coloured bulbs along a wall at height y (outside, under the eaves).</summary>
    void FairyLights(bool alongX, float at, float a0, float a1, float y)
    {
        uint[] cols = { 0xFF4A4AFF, 0x4AE070FF, 0x4A8AFFFF, 0xFFD040FF };
        Vector3 P(float a, float h) => alongX ? new(a, h, at) : new(at, h, a);
        Vis(Shape.Box, P((a0 + a1) / 2, y + .18f), alongX ? new(a1 - a0, .05f, .05f) : new(.05f, .05f, a1 - a0), 0x1E2A1EFF);
        int k = 0;
        for (float a = a0 + .7f; a < a1 - .3f; a += 1.4f, k++) Vis(Shape.Sphere, P(a, y - .1f * MathF.Abs(MathF.Sin(a * 1.7f))), new(.28f, .36f, .28f), cols[k % cols.Length], true);
    }

    /// <summary>Two wrapped presents, one on the other, 2.4 across and 3.6 tall: something to climb outside a window. Just for
    /// show; the caller blocks it out.</summary>
    void PresentStack(Vector3 c)
    {
        uint a = Pick(Wraps), b = Pick(Wraps.Where(x => x != a).ToArray());
        void Box(float y0, float s, float h, uint col, uint rib)
        {
            Vis(Shape.Box, c + new Vector3(0, y0 + h / 2, 0), new(s, h, s), col);
            Vis(Shape.Box, c + new Vector3(0, y0 + h / 2, 0), new(s + .04f, h + .02f, .3f), rib);
            Vis(Shape.Box, c + new Vector3(0, y0 + h / 2, 0), new(.3f, h + .04f, s + .04f), rib);
        }
        Box(0, 2.4f, 2f, a, 0xE8C040FF); Box(2f, 1.8f, 1.6f, b, 0xF0ECE4FF);
        for (int s = -1; s <= 1; s += 2) Vis(Shape.Sphere, c + new Vector3(s * .25f, 3.72f, 0), new(.5f, .3f, .3f), 0xF0ECE4FF);
    }

    /// <summary>A solid wrapped box (local coordinates), with its ribbon both ways round and a bow on top.</summary>
    void Wrapped(Vector3 c, int o, float x0, float y0, float z0, float x1, float y1, float z1)
    {
        uint col = Pick(Wraps), rib = col == 0xE8C040FF ? 0xC8303AFF : Pick(new uint[] { 0xE8C040FF, 0xF0ECE4FF, 0xC8303AFF });
        LB(c, o, x0, y0, z0, x1, y1, z1, col);
        float mx = (x0 + x1) / 2, mz = (z0 + z1) / 2, my = (y0 + y1) / 2, h = y1 - y0;
        Vis(Shape.Box, L(c, o, mx, my, mz), Sz(o, x1 - x0 + .04f, h + .02f, .24f), rib);
        Vis(Shape.Box, L(c, o, mx, my, mz), Sz(o, .24f, h + .04f, z1 - z0 + .04f), rib);
        Vis(Shape.Sphere, L(c, o, mx, y1 + .1f, mz), new(.45f, .25f, .45f), rib);
    }

    /// <summary>An elf's workbench: tools on a pegboard behind, a shelf above, toys half made on the top.</summary>
    void Workbench(Vector3 c, int o)
    {
        uint w = Pick(Woods); const float h = 3.9f;
        LB(c, o, -2.7f, h - .4f, -1.6f, 2.7f, h, 1.6f, w);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2)
            LB(c, o, i < 0 ? -2.6f : 2.1f, 0, j < 0 ? -1.5f : 1f, i < 0 ? -2.1f : 2.6f, h - .4f, j < 0 ? -1f : 1.5f, Shade(w, .8f));
        LB(c, o, -2.1f, .8f, -1.4f, 2.1f, 1.05f, 1.4f, Shade(w, .85f));                    // the lower shelf
        Vis(Shape.Box, L(c, o, 0, 6.6f, -1.52f), Sz(o, 5.2f, 3.6f, .08f), 0xC8A878FF);      // pegboard
        Vis(Shape.Box, L(c, o, -1.6f, 6.8f, -1.45f), Sz(o, .18f, 1.6f, .08f), 0x6A4A2AFF); Vis(Shape.Box, L(c, o, -1.6f, 7.5f, -1.42f), Sz(o, .8f, .35f, .08f), 0x5A5E66FF); // a hammer
        Vis(Shape.Box, L(c, o, -.2f, 6.6f, -1.45f), Sz(o, 1.8f, .9f, .05f), 0xA8B0B8FF); Vis(Shape.Box, L(c, o, .85f, 6.6f, -1.42f), Sz(o, .4f, 1.1f, .08f), 0x8A3A2AFF); // a saw
        Vis(Shape.Box, L(c, o, 1.6f, 6.5f, -1.45f), Sz(o, .14f, 1.6f, .08f), 0xD8303AFF); Vis(Shape.Box, L(c, o, 1.6f, 5.6f, -1.42f), Sz(o, .1f, .5f, .1f), 0xA8B0B8FF); // a screwdriver
        LB(c, o, -2.7f, 8.6f, -1.6f, 2.7f, 8.85f, -.5f, w);                                 // the shelf above
        // toys in the making
        Vis(Shape.Box, L(c, o, .3f, h + .35f, .2f), Sz(o, 1.2f, .7f, .7f), 0xC8303AFF); Vis(Shape.Box, L(c, o, .6f, h + .9f, .2f), Sz(o, .5f, .5f, .6f), 0xC8303AFF);
        for (int k = -1; k <= 1; k += 2) Vis(Shape.Cylinder, L(c, o, .3f + k * .4f, h + .2f, .58f), new(.4f, .1f, .4f), 0x1E1E22FF, false, 1, FaceOut(o));
        Vis(Shape.Box, L(c, o, 2f, h + .5f, -1f), Sz(o, .9f, 1f, .7f), 0x5A5E66FF);          // a vice
        Spot(c, o, -1.8f, h, .6f); Spot(c, o, 1.7f, h, .5f); Spot(c, o, 0, 8.85f, -1.05f);
    }

    /// <summary>Painted shelves of finished toys, loot on the other half of each shelf.</summary>
    void ToyShelf(Vector3 c, int o)
    {
        uint w = Pick(new uint[] { 0xE8DCC0FF, WsRed, 0x2E5A3AFF, 0x6A4A30FF }); const float a = 2.7f, z0 = -1.1f, z1 = 1.1f;
        LB(c, o, -a, 0, z0, a, 9.6f, z0 + .2f, Shade(w, .7f));
        LB(c, o, -a, 0, z0 + .2f, -a + .35f, 9.6f, z1, w); LB(c, o, a - .35f, 0, z0 + .2f, a, 9.6f, z1, w);
        for (int s = 0; s < 4; s++)
        {
            float y = .3f + s * 3f;
            LB(c, o, -a + .35f, y - .3f, z0 + .2f, a - .35f, y, z1, Shade(w, 1.1f));
            if (s == 3) break;
            int side = rng.Next(2) == 0 ? -1 : 1; float x = side * 1.2f;
            switch (rng.Next(4))
            {
                case 0: // a teddy
                    Vis(Shape.Sphere, L(c, o, x, y + .7f, .1f), new(1.1f, 1.2f, .9f), 0xA8743AFF); Vis(Shape.Sphere, L(c, o, x, y + 1.6f, .1f), new(.8f, .8f, .7f), 0xA8743AFF);
                    for (int k = -1; k <= 1; k += 2) Vis(Shape.Sphere, L(c, o, x + k * .32f, y + 1.95f, .1f), new(.3f, .3f, .2f), 0x8A5A2AFF);
                    break;
                case 1: // a drum
                    Vis(Shape.Cylinder, L(c, o, x, y + .55f, .1f), new(1.4f, 1.1f, 1.4f), 0xC8303AFF); Vis(Shape.Cylinder, L(c, o, x, y + 1.12f, .1f), new(1.42f, .06f, 1.42f), 0xF0ECE4FF);
                    break;
                case 2: // building blocks
                    for (int k = 0; k < 3; k++) Vis(Shape.Box, L(c, o, x + (k - 1) * .5f, y + .25f + (k == 1 ? .5f : 0), .1f), Sz(o, .48f, .48f, .48f), Pick(Wraps));
                    break;
                default: // a toy soldier
                    Vis(Shape.Cylinder, L(c, o, x, y + .55f, .1f), new(.45f, 1.1f, .45f), 0x2E4A8AFF); Vis(Shape.Sphere, L(c, o, x, y + 1.3f, .1f), new(.4f, .4f, .4f), 0xF0C8A8FF);
                    Vis(Shape.Cylinder, L(c, o, x, y + 1.7f, .1f), new(.42f, .6f, .42f), 0x1E1E22FF);
                    break;
            }
            Solids.Add(new Solid { B = BoxL(c, o, x - .75f, y, z0 + .2f, x + .75f, y + 1.9f, .7f) });
            Spot(c, o, -side * 1.3f, y, .2f);
        }
        Spot(c, o, R(-1.5f, 1.5f), 9.6f, 0);
    }

    /// <summary>A pile of three wrapped presents, each a step up from the last.</summary>
    void Presents(Vector3 c, int o)
    {
        Wrapped(c, o, -1.4f, 0, -1.4f, .3f, 1.8f, .2f);
        Wrapped(c, o, -.1f, 0, .3f, 1.4f, 1.3f, 1.4f);
        Wrapped(c, o, -1.2f, 1.8f, -1.2f, -.15f, 2.9f, -.15f);
        Spot(c, o, .75f, 1.3f, .85f); Spot(c, o, -.68f, 2.9f, -.68f); Spot(c, o, 0, 1.8f, -.6f);
    }

    /// <summary>The big tree: tiers of branches hung with glowing baubles and a star, presents round its foot.</summary>
    void Tree(Vector3 c, int o)
    {
        Block(c + new Vector3(-1.2f, 0, -1.2f), c + new Vector3(1.2f, 11.5f, 1.2f), 0, visible: false);
        Vis(Shape.Cylinder, c + new Vector3(0, .03f, 0), new(6.2f, .06f, 6.2f), 0xA8282EFF);   // the tree skirt
        Vis(Shape.Cylinder, c + new Vector3(0, .6f, 0), new(1.6f, 1.2f, 1.6f), 0x6A4A2AFF, taper: .8f);
        uint[] baubles = { 0xFF4A4AFF, 0xFFD040FF, 0x4A8AFFFF, 0xF0ECE4FF, 0xC84AE0FF };
        for (int k = 0; k < 4; k++)
        {
            float y = 1.6f + k * 2.4f, d = 5.6f - k * 1.15f;
            Vis(Shape.Cylinder, c + new Vector3(0, y + 1.6f, 0), new(d, 3.2f, d), Shade(0x1E4A2AFF, 1 + k * .06f), taper: .1f);
            for (int b = 0; b < 6; b++)
            {
                float a = b * 1.047f + k * .5f, r = d * .42f;
                Vis(Shape.Sphere, c + new Vector3(MathF.Sin(a) * r, y + .4f, MathF.Cos(a) * r), new(.42f, .42f, .42f), baubles[(b + k) % baubles.Length], true);
            }
        }
        Vis(Shape.Sphere, c + new Vector3(0, 11.7f, 0), new(.9f, .9f, .3f), 0xFFE070FF, true);
        Lamps.Add(new Lamp { Pos = c + new Vector3(0, 6, 0), Color = new(1.1f, .8f, .45f), Radius = 16 });
        // presents under the tree, out past the trunk
        for (int k = 0; k < 4; k++)
        {
            var dir = k switch { 0 => new Vector3(2f, 0, .4f), 1 => new Vector3(-.4f, 0, 2f), 2 => new Vector3(-2f, 0, -.4f), _ => new Vector3(.4f, 0, -2f) };
            float s = R(.5f, .7f), hh = R(.9f, 1.3f);
            Wrapped(c + dir, 0, -s, 0, -s, s, hh, s);
            Spot(c + dir, 0, 0, hh, 0);
        }
    }

    /// <summary>A sack bulging with letters to Santa, a few spilled on the floor.</summary>
    void Sack(Vector3 c, int o)
    {
        Block(c + new Vector3(-.9f, 0, -.9f), c + new Vector3(.9f, 2f, .9f), 0, visible: false);
        Vis(Shape.Sphere, c + new Vector3(0, 1f, 0), new(1.95f, 2.1f, 1.95f), 0xA88A5AFF);
        Vis(Shape.Cylinder, c + new Vector3(0, 2.1f, 0), new(.6f, .4f, .6f), 0x8A6E42FF, taper: 1.6f);
        Vis(Shape.Torus, c + new Vector3(0, 1.95f, 0), new(.7f, .12f, .7f), 0xC8303AFF);
        for (int k = 0; k < 3; k++) Vis(Shape.Box, c + new Vector3(R(-1.6f, 1.6f), .04f + k * .02f, R(-1.6f, 1.6f)), new(.7f, .04f, .45f), 0xF4F0E4FF, rot: new(0, R(0, 90), 0));
        Spot(c, o, 0, 2f, 0);
    }

    /// <summary>A dappled rocking horse with a red saddle: loot rides on the saddle.</summary>
    void RockingHorse(Vector3 c, int o)
    {
        const uint coat = 0xF0E8DCFF, mane = 0x3A2A22FF;
        for (int j = -1; j <= 1; j += 2) LB(c, o, -1.4f, 0, j * .7f - .12f, 1.4f, .3f, j * .7f + .12f, 0xA8282EFF);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) LB(c, o, i * .75f - .12f, .3f, j * .3f - .12f, i * .75f + .12f, 1.2f, j * .3f + .12f, coat);
        LB(c, o, -1f, 1.2f, -.4f, .9f, 2.1f, .4f, coat);
        LB(c, o, .65f, 2.1f, -.25f, 1.15f, 3f, .25f, coat);
        LB(c, o, .8f, 2.75f, -.24f, 1.38f, 3.2f, .24f, coat);
        Vis(Shape.Box, L(c, o, .6f, 2.7f, 0), Sz(o, .2f, 1.2f, .12f), mane);
        Vis(Shape.Box, L(c, o, -.2f, 2.14f, 0), Sz(o, .9f, .1f, .84f), 0xC8303AFF);
        Vis(Shape.Box, L(c, o, -1.1f, 1.7f, 0), Sz(o, .25f, .9f, .2f), mane);
        for (int k = 0; k < 5; k++) Vis(Shape.Sphere, L(c, o, R(-.8f, .7f), R(1.4f, 1.95f), .41f), new(.2f, .2f, .04f), 0x8A8A90FF);
        Spot(c, o, -.25f, 2.1f, 0);
    }

    /// <summary>Chair and table sizes, kept in real proportion: a 46cm seat 42cm across, a 96cm back, a 76cm table top.</summary>
    public const float ChairSeat = 2.3f, ChairW = 2.1f, ChairBack = 4.8f, TableH = 3.8f;
    /// <summary>Clearance under chairs, sofas and benches: more than a crouching bunny (Player.CrouchH), less than a standing one.</summary>
    public const float Gap = .65f;
    void Chair(Vector3 c, int o)
    {
        uint w = Pick(Woods), cloth = Pick(Cloths);
        // A slipcovered chair: the skirt hangs down to Gap off the floor, so a crouching bunny can crawl in between the
        // short legs, but nobody standing fits. The skirt is solid, so a climb up the side goes straight onto the seat.
        const float s = ChairW / 2, seat = ChairSeat;
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) LB(c, o, i * (s - .2f) - .13f, 0, j * (s - .2f) - .13f, i * (s - .2f) + .13f, Gap, j * (s - .2f) + .13f, Shade(w, .8f));
        LB(c, o, -s, Gap, -s, s, seat - .3f, s, Shade(cloth, .85f), Surface.Soft);
        LB(c, o, -s, seat - .3f, -s, s, seat, s, w);
        Vis(Shape.Box, L(c, o, 0, seat + .07f, .12f), Sz(o, ChairW - .3f, .14f, ChairW - .5f), cloth);
        LB(c, o, -s, seat, -s, s, ChairBack, -s + .26f, w);   // back to about twice the seat height
        if (rng.Next(2) == 0) Spot(c, o, 0, seat, .2f);
    }

    void Plant(Vector3 c)
    {
        Block(c - new Vector3(.75f, 0, .75f), c + new Vector3(.75f, 1.6f, .75f), 0, visible: false);
        Vis(Shape.Cylinder, c + new Vector3(0, .8f, 0), new(1.5f, 1.6f, 1.5f), Pick(new uint[] { 0xB0603AFF, 0x3E5A7AFF, 0xD8D0C0FF }), taper: 1.15f);
        uint g = Shade(0x3F6A35FF, R(.8f, 1.2f));
        for (int k = 0; k < 5; k++)
        {
            float a = k * 1.26f + R(0, .5f), r = k == 0 ? 0 : .55f;
            Vis(Shape.Sphere, c + new Vector3(MathF.Sin(a) * r, 2.3f + R(0, 1.6f), MathF.Cos(a) * r), new(1.2f, R(1.2f, 2f), 1.2f), Shade(g, R(.85f, 1.15f)));
        }
    }

    void FloorLamp(Vector3 c, bool light)
    {
        Block(c - new Vector3(.35f, 0, .35f), c + new Vector3(.35f, 6.2f, .35f), 0, visible: false);
        Vis(Shape.Cylinder, c + new Vector3(0, .1f, 0), new(1.2f, .2f, 1.2f), 0xB98B3EFF);
        Vis(Shape.Cylinder, c + new Vector3(0, 3.2f, 0), new(.18f, 6.2f, .18f), 0xB98B3EFF);
        Vis(Shape.Cylinder, c + new Vector3(0, 6.7f, 0), new(1.9f, 1.2f, 1.9f), 0xFFC97AFF, true, .6f);
        if (light) Lamps.Add(new Lamp { Pos = c + new Vector3(0, 6.6f, 0), Color = new(1.2f, .78f, .4f), Radius = 15 });
    }

    void Billiard(Vector3 c, int o)
    {
        const uint w = 0x5A3420FF, felt = 0x2E7A4AFF;
        // A solid, panelled base so the sides can be climbed.
        LB(c, o, -4.8f, 0, -2.8f, 4.8f, 3.8f, 2.8f, Shade(w, .85f));
        Vis(Shape.Box, L(c, o, 0, 3.5f, 0), Sz(o, 9.7f, .6f, 5.7f), w);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) Vis(Shape.Box, L(c, o, i * 4.5f, 1.6f, j * 2.5f), new(.7f, 3.2f, .7f), w);
        LB(c, o, -4.4f, 3.8f, -2.4f, 4.4f, 3.9f, 2.4f, felt);
        LB(c, o, -4.8f, 3.8f, -2.8f, 4.8f, 4.25f, -2.4f, w); LB(c, o, -4.8f, 3.8f, 2.4f, 4.8f, 4.25f, 2.8f, w);
        LB(c, o, -4.8f, 3.8f, -2.4f, -4.4f, 4.25f, 2.4f, w); LB(c, o, 4.4f, 3.8f, -2.4f, 4.8f, 4.25f, 2.4f, w);
        uint[] balls = { 0xF4F0E8FF, 0xD83A3AFF, 0xF2C230FF, 0x2A5AC8FF, 0x1A1A1AFF };
        for (int k = 0; k < 5; k++) Vis(Shape.Sphere, L(c, o, R(-3.5f, 3.5f), 4.1f, R(-1.8f, 1.8f)), new(.38f, .38f, .38f), balls[k]);
        // a hanging lamp over the table
        Vis(Shape.Cylinder, c + new Vector3(0, 11.5f, 0), new(.08f, 6, .08f), 0x2A2A2AFF);
        Vis(Shape.Box, c + new Vector3(0, 8.4f, 0), Sz(o, 5f, .5f, 1.4f), 0x2E5A3AFF);
        Vis(Shape.Box, c + new Vector3(0, 8.1f, 0), Sz(o, 4.6f, .12f, 1.1f), 0xFFD08AFF, true);
        Lamps.Add(new Lamp { Pos = c + new Vector3(0, 7.6f, 0), Color = new(1.1f, .9f, .55f), Radius = 12 });
        Spot(c, o, -2.6f, 3.9f, .4f); Spot(c, o, .2f, 3.9f, -1f); Spot(c, o, 2.8f, 3.9f, .9f);
    }

    void DiningTable(Vector3 c, int o, float len, bool lamp)
    {
        uint w = Pick(Woods); const float h = TableH, b = 2.2f; float a = len / 2;
        LB(c, o, -a, h - .45f, -b, a, h, b, w);
        foreach (float x in len > 8 ? new[] { -a + .3f, 0, a - .3f } : new[] { -a + .3f, a - .3f })
            for (int j = -1; j <= 1; j += 2) LB(c, o, x - .28f, 0, j * (b - .3f) - .28f, x + .28f, h - .45f, j * (b - .3f) + .28f, Shade(w, .8f));
        Prims.Add(new Prim(Shape.Box, L(c, o, 0, h + .01f, 0), Sz(o, len - .6f, .06f, 1.6f), Pick(Cloths)));
        if (lamp) TableLamp(L(c, o, 0, h, 0));
        for (float x = -a + 1.2f; x < a - .6f; x += 2.4f) if (!lamp || MathF.Abs(x) > 1) Spot(c, o, x, h, rng.Next(2) == 0 ? -1.1f : 1.1f);
    }

    void LowTable(Vector3 c, int o)
    {
        uint w = Pick(Woods); const float h = 2.3f;
        LB(c, o, -2, h - .3f, -1.3f, 2, h, 1.3f, w);
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) LB(c, o, i * 1.7f - .2f, 0, j * 1f - .2f, i * 1.7f + .2f, h - .3f, j * 1f + .2f, Shade(w, .8f));
        Spot(c, o, -1, h, 0); Spot(c, o, 1, h, .3f);
    }

    // ---- museum exhibits -------------------------------------------------------------------
    const uint Marble = 0xB4AEA2FF, MarbleDark = 0x8A8478FF, Gold = 0xD8A838FF;

    /// <summary>A marble plinth with an artefact on top; loot sits beside it.</summary>
    void Plinth(Vector3 c, int o, bool lamp)
    {
        LB(c, o, -1.05f, 0, -1.05f, 1.05f, 3.4f, 1.05f, Marble);
        Vis(Shape.Box, L(c, o, 0, .2f, 0), new(2.5f, .4f, 2.5f), MarbleDark);
        Vis(Shape.Box, L(c, o, 0, 3.5f, 0), new(2.4f, .2f, 2.4f), MarbleDark);
        Block(L(c, o, 0, 3.4f, 0) - new Vector3(1.2f, 0, 1.2f), L(c, o, 0, 3.6f, 0) + new Vector3(1.2f, 0, 1.2f), 0, visible: false);
        // Collides as wide as its top slab all the way down, so climbing the column never catches under the slab's edge.
        Block(L(c, o, 0, 0, 0) - new Vector3(1.2f, 0, 1.2f), L(c, o, 0, 3.4f, 0) + new Vector3(1.2f, 0, 1.2f), 0, visible: false);
        var a = L(c, o, 0, 3.6f, -.45f);
        switch (rng.Next(4))
        {
            case 0: // amphora
                Vis(Shape.Sphere, a + new Vector3(0, .7f, 0), new(1f, 1.2f, 1f), 0xB0603AFF);
                Vis(Shape.Cylinder, a + new Vector3(0, 1.45f, 0), new(.4f, .6f, .4f), 0xB0603AFF, taper: 1.4f);
                Vis(Shape.Torus, a + new Vector3(0, .9f, 0), new(1.02f, .1f, 1.02f), 0x2A1A14FF); break;
            case 1: // marble bust
                Vis(Shape.Box, a + new Vector3(0, .2f, 0), new(.7f, .4f, .7f), MarbleDark);
                Vis(Shape.Sphere, a + new Vector3(0, .65f, 0), new(1.1f, .6f, .7f), Marble);
                Vis(Shape.Sphere, a + new Vector3(0, 1.25f, 0), new(.6f, .75f, .65f), Marble); break;
            case 2: // blue-and-white vase
                Vis(Shape.Cylinder, a + new Vector3(0, .65f, 0), new(.8f, 1.3f, .8f), 0xE8ECF2FF, taper: .65f);
                Vis(Shape.Torus, a + new Vector3(0, .5f, 0), new(.82f, .12f, .82f), 0x2E4E9AFF);
                Vis(Shape.Torus, a + new Vector3(0, 1f, 0), new(.66f, .1f, .66f), 0x2E4E9AFF); break;
            default: // gold mask on a stand
                Vis(Shape.Cylinder, a + new Vector3(0, .4f, 0), new(.15f, .8f, .15f), 0x2A2A2AFF);
                Vis(Shape.Sphere, a + new Vector3(0, 1.05f, 0), new(.8f, 1f, .35f), Gold); break;
        }
        // brass label
        Vis(Shape.Box, L(c, o, 0, 2.6f, 1.07f), Sz(o, .9f, .4f, .04f), 0xC8A040FF);
        if (lamp) Lamps.Add(new Lamp { Pos = L(c, o, 0, 6.5f, .5f), Color = new(.8f, .7f, .5f), Radius = 6 });
        Spot(c, o, 0, 3.6f, .55f);
    }

    /// <summary>A marble figure on a pedestal. The figure can be climbed to a prize on its head.</summary>
    void Statue(Vector3 c, int o)
    {
        LB(c, o, -1.6f, 0, -1.6f, 1.6f, 3f, 1.6f, MarbleDark);
        LB(c, o, -1.75f, 3f, -1.75f, 1.75f, 3.2f, 1.75f, Marble);
        Block(L(c, o, 0, 3.2f, 0) - new Vector3(.7f, 0, .7f), L(c, o, 0, 9.4f, 0) + new Vector3(.7f, 0, .7f), 0, visible: false);
        var b = L(c, o, 0, 3.2f, 0); var fwd = L(Vector3.Zero, o, 0, 0, 1); var rt = L(Vector3.Zero, o, 1, 0, 0);
        for (int s = -1; s <= 1; s += 2) Vis(Shape.Cylinder, b + rt * (s * .32f) + new Vector3(0, 1.3f, 0), new(.5f, 2.6f, .5f), Marble, taper: .8f);
        Vis(Shape.Cylinder, b + new Vector3(0, 3.6f, 0), new(1.3f, 2.4f, .9f), Marble, taper: 1.25f);            // torso
        Vis(Shape.Sphere, b + new Vector3(0, 4.9f, 0), new(1.5f, .5f, .9f), Marble);                              // shoulders
        Vis(Shape.Sphere, b + new Vector3(0, 5.65f, 0), new(.75f, .9f, .8f), Marble);                              // head
        Vis(Shape.Cylinder, b + rt * .85f + new Vector3(0, 4.1f, 0), new(.32f, 1.9f, .32f), Marble);             // arm down
        Vis(Shape.Cylinder, b - rt * .85f + fwd * .3f + new Vector3(0, 5.3f, 0), new(.3f, 1.8f, .3f), Marble);   // arm raised
        Vis(Shape.Sphere, b - rt * .85f + fwd * .3f + new Vector3(0, 6.35f, 0), new(.45f, .45f, .45f), Gold);    // holding a golden orb
        Vis(Shape.Box, b + fwd * .1f + new Vector3(0, 2.6f, 0), new(1.4f, 1.2f, 1.1f), Shade(Marble, .95f));     // drape
        Vis(Shape.Box, L(c, o, 0, 2.2f, 1.62f), Sz(o, 1.2f, .45f, .04f), 0xC8A040FF);
        Spot(c, o, -1.1f, 3.2f, 1.1f); Spot(c, o, 0, 9.4f, 0);
    }

    /// <summary>A suit of armour on a low stand, holding a shield and a spear.</summary>
    void Armour(Vector3 c, int o)
    {
        const uint steel = 0xA8B0BAFF, darkSteel = 0x6A7078FF;
        LB(c, o, -1.05f, 0, -1.05f, 1.05f, .5f, 1.05f, 0x4A3428FF);
        Block(L(c, o, 0, .5f, 0) - new Vector3(.7f, 0, .7f), L(c, o, 0, 7.4f, 0) + new Vector3(.7f, 0, .7f), 0, visible: false);
        var b = L(c, o, 0, .5f, 0); var fwd = L(Vector3.Zero, o, 0, 0, 1); var rt = L(Vector3.Zero, o, 1, 0, 0);
        for (int s = -1; s <= 1; s += 2)
        {
            Vis(Shape.Cylinder, b + rt * (s * .35f) + new Vector3(0, 1.5f, 0), new(.5f, 3f, .5f), steel);
            Vis(Shape.Sphere, b + rt * (s * .35f) + new Vector3(0, 1.6f, 0), new(.55f, .45f, .55f), darkSteel);   // knees
            Vis(Shape.Sphere, b + rt * (s * .95f) + new Vector3(0, 4.9f, 0), new(.7f, .55f, .7f), steel);         // pauldrons
        }
        Vis(Shape.Cylinder, b + new Vector3(0, 4.1f, 0), new(1.4f, 2.2f, 1f), steel, taper: 1.2f);
        Vis(Shape.Cylinder, b + new Vector3(0, 6f, 0), new(.75f, 1.1f, .8f), steel);                                    // helmet
        Vis(Shape.Box, b + fwd * .38f + new Vector3(0, 6.05f, 0), new(.5f, .1f, .1f), 0x1A1A1AFF);                      // visor slit
        Vis(Shape.Sphere, b + new Vector3(0, 6.7f, 0) - fwd * .2f, new(.3f, .6f, .8f), 0xB0303AFF);                       // plume
        Vis(Shape.Box, b - rt * .95f + fwd * .45f + new Vector3(0, 3.5f, 0), Sz(o, .15f, 1.8f, 1.2f), Pick(new uint[] { 0x9C2F3AFF, 0x2F4E8AFF }));
        Vis(Shape.Cylinder, b + rt * .95f + fwd * .3f + new Vector3(0, 4.2f, 0), new(.12f, 8.4f, .12f), 0x5A3A22FF);
        Vis(Shape.Cylinder, b + rt * .95f + fwd * .3f + new Vector3(0, 8.6f, 0), new(.3f, .6f, .3f), steel, taper: .05f);
        Spot(c, o, 0, 7.4f, 0);
    }

    /// <summary>A painted sarcophagus on a low dais.</summary>
    void Sarcophagus(Vector3 c, int o)
    {
        LB(c, o, -3.8f, 0, -1.8f, 3.8f, .3f, 1.8f, 0x8A8478FF);
        LB(c, o, -3.2f, .3f, -1.25f, 3.2f, 2.6f, 1.25f, 0x2E4E8AFF);
        for (int k = 0; k < 5; k++) Vis(Shape.Box, L(c, o, -2.4f + k * 1.2f, 1.45f, 0), Sz(o, .25f, 2.32f, 2.56f), Gold);
        LB(c, o, -3.3f, 2.6f, -1.35f, 3.3f, 3.1f, 1.35f, Gold);
        Vis(Shape.Sphere, L(c, o, 2.4f, 3.2f, 0), Sz(o, 1.3f, .4f, 1.6f), 0xE8B848FF);                // the face
        Vis(Shape.Box, L(c, o, 2.4f, 3.3f, 0), Sz(o, .7f, .12f, .9f), 0x2E4E8AFF);
        Spot(c, o, -2f, 3.1f, .2f); Spot(c, o, 0, 3.1f, -.3f); Spot(c, o, 1, 3.1f, .4f);
    }

    /// <summary>A dinosaur skeleton on a dais. Its tail steps down to the floor, so you can walk up its back to the skull.</summary>
    void Skeleton(Vector3 c, int o)
    {
        const uint bone = 0xE0D4B8FF, boneDark = 0xB8A888FF;
        LB(c, o, -6.6f, 0, -3, 6.6f, .6f, 3, 0x5A5450FF);
        Vis(Shape.Box, L(c, o, 0, .65f, 0), Sz(o, 13f, .1f, 5.8f), 0x6A6460FF);
        // legs
        foreach (float x in new[] { -2.4f, 2.2f }) for (int s = -1; s <= 1; s += 2)
        {
            LB(c, o, x - .3f, .6f, s * 1.1f - .3f, x + .3f, 5.4f, s * 1.1f + .3f, bone);
            Vis(Shape.Box, L(c, o, x + .5f, .8f, s * 1.1f), Sz(o, 1.4f, .3f, .5f), boneDark);
        }
        // spine you can walk along, and ribs around it
        LB(c, o, -4.2f, 5.4f, -.45f, 3.6f, 6.1f, .45f, bone);
        for (float x = -3.4f; x <= 2.9f; x += .7f)
            Vis(Shape.Torus, L(c, o, x, 4.9f, 0), new(2.3f, .14f, 2.6f), boneDark, rot: o % 2 == 0 ? new Vector3(0, 0, 90) : new Vector3(90, 0, 0));
        // the tail steps down towards the floor at the back
        for (int k = 0; k < 6; k++)
        {
            float x0 = -4.2f - (k + 1) * .4f, top = 5.4f - k * .8f;
            LB(c, o, x0, .6f, -.3f, x0 + .4f, top, .3f, k % 2 == 0 ? bone : boneDark);
        }
        // neck climbing to the skull at the front
        for (int k = 0; k < 3; k++) LB(c, o, 3.6f + k * .5f, 5.4f, -.35f, 4.1f + k * .5f, 6.8f + k * .7f, .35f, bone);
        LB(c, o, 5.1f, 7.6f, -.7f, 6.5f, 8.6f, .7f, bone);
        Vis(Shape.Box, L(c, o, 6.1f, 7.4f, 0), Sz(o, 1.2f, .3f, 1.1f), boneDark);                                  // jaw
        for (int s = -1; s <= 1; s += 2) Vis(Shape.Sphere, L(c, o, 5.8f, 8.25f, s * .72f), new(.35f, .35f, .35f), 0x2A2420FF);
        // little arms
        for (int s = -1; s <= 1; s += 2) Vis(Shape.Cylinder, L(c, o, 3.2f, 4.6f, s * .7f), new(.2f, 1.2f, .2f), bone);
        Vis(Shape.Box, L(c, o, 0, .5f, 3.05f), Sz(o, 1.6f, .5f, .04f), 0xC8A040FF);
        Spot(c, o, -5.5f, .6f, 1.8f); Spot(c, o, 4.8f, .6f, -2f); Spot(c, o, -1, 6.1f, 0); Spot(c, o, 5.8f, 8.6f, 0);
    }

    /// <summary>A gallery bench, padded on top.</summary>
    void Bench(Vector3 c, int o)
    {
        for (int i = -1; i <= 1; i += 2) for (int j = -1; j <= 1; j += 2) LB(c, o, i * 2.25f - .2f, 0, j * .65f - .2f, i * 2.25f + .2f, Gap, j * .65f + .2f, 0x2A1E18FF);
        LB(c, o, -2.5f, Gap, -.9f, 2.5f, 1.6f, .9f, 0x3A2A22FF);
        LB(c, o, -2.4f, 1.6f, -.8f, 2.4f, 1.88f, .8f, 0x7A2A34FF, Surface.Soft);
        Spot(c, o, R(-1.5f, 1.5f), 1.88f, 0);
    }

    void Nightstand(Vector3 c, int o, bool lamp)
    {
        uint w = Pick(Woods);
        LB(c, o, -.9f, 0, -.9f, .9f, 2.6f, .9f, w);
        Vis(Shape.Box, L(c, o, 0, 1.8f, .92f), Sz(o, 1.4f, .6f, .06f), Shade(w, 1.2f));
        if (lamp) TableLamp(L(c, o, 0, 2.6f, 0)); else Spot(c, o, 0, 2.6f, 0);
    }

    // ---- queries -------------------------------------------------------------------------
    void BRange(in Box b, out int x0, out int x1, out int z0, out int z1)
    {
        int I(float v, int n) => Math.Clamp((int)MathF.Floor(v / Bk) + 1, 0, n - 1);
        x0 = I(b.Min.X - MinX, buckets.GetLength(0)); x1 = I(b.Max.X - MinX, buckets.GetLength(0));
        z0 = I(b.Min.Z - MinZ, buckets.GetLength(1)); z1 = I(b.Max.Z - MinZ, buckets.GetLength(1));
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
    public float Ray(Vector3 o, Vector3 dir, float max, bool throughGlass = false)
    {
        // Only test solids in the buckets the ray's bounding box touches; Mark skips ones listed in several buckets.
        var end = o + dir * max; BRange(new Box(Vector3.Min(o, end), Vector3.Max(o, end)), out int x0, out int x1, out int z0, out int z1);
        float best = max; stamp++;
        for (int bi = x0; bi <= x1; bi++) for (int bj = z0; bj <= z1; bj++) foreach (var s in buckets[bi, bj])
        {
            if (s.Mark == stamp) continue; s.Mark = stamp; if (throughGlass && s.Glass) continue;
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
    public bool Sees(Vector3 a, Vector3 b, bool throughGlass = false) { var d = b - a; float l = d.Length(); return l < .01f || Ray(a, d / l, l, throughGlass) >= l - .02f; }
    public bool OnRug(Vector3 p) { foreach (var r in Rugs) if (p.X > r.x0 && p.X < r.x1 && p.Z > r.z0 && p.Z < r.z1 && p.Y > r.y - .5f && p.Y < r.y + 3) return p.Y < r.y + .3f; return false; }
    /// <summary>True once through an outside wall (on any storey).</summary>
    public bool Inside(Vector3 p) => p.X > 0 && p.X < W && p.Z > 0 && p.Z < HouseD;
    /// <summary>What to call a spot in the grounds.</summary>
    public string OutsideName(Vector3 p) => Site switch
    {
        Site.Museum => p.Z > HouseD ? "Museum plaza" : p.Z < 0 ? "Loading yard" : "Side courtyard",
        Site.Workshop => p.Z > HouseD ? "Snowy front yard" : p.Z < 0 ? "Reindeer paddock" : "Side yard",
        _ => p.Z > HouseD ? "Front garden" : p.Z < 0 ? "Back garden" : "Side garden",
    };
    public Room? RoomAt(Vector3 p) { foreach (var r in Rooms) if (r.Contains(p, .3f)) return r; return null; }
    public static Vector3 RandomPoint(Random r, Room room) => new(room.X0 + 2 + r.NextSingle() * (room.X1 - room.X0 - 4), room.Y, room.Z0 + 2 + r.NextSingle() * (room.Z1 - room.Z0 - 4));

    // ---- navigation ----------------------------------------------------------------------
    // Each walking grid has a layer of cells per storey; the flights of stairs join the layers. A vacuum keeps to its own
    // storey; people and cats go up and down the stairs.
    /// <summary>Open floor for a vacuum: ground-floor cell (x, z), a cell on a given storey, or under a point.</summary>
    public bool Free(int x, int z) => vacNav.Free(Main.Index, x, z);
    public bool Free(int f, int x, int z) => vacNav.Free(f, x, z);
    public bool Free(Vector3 p) => vacNav.Free(StoreyAt(p.Y), vacNav.X(p.X), vacNav.Z(p.Z));

    /// <summary>Blocks little enclosed patches of floor (under a dining table ringed by chairs, say) that a vacuum could
    /// never drive to, so it never picks one as a goal. Anything bigger is left alone for the self-test to report.</summary>
    static void FillPockets(bool[,] blocked, int max)
    {
        int w = blocked.GetLength(0), d = blocked.GetLength(1);
        var seen = new bool[w, d]; var q = new Queue<(int, int)>(); var comp = new List<(int x, int z)>();
        for (int x0 = 0; x0 < w; x0++) for (int z0 = 0; z0 < d; z0++)
        {
            if (blocked[x0, z0] || seen[x0, z0]) continue;
            comp.Clear(); seen[x0, z0] = true; q.Enqueue((x0, z0));
            while (q.TryDequeue(out var c))
            {
                comp.Add(c);
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int x = c.Item1 + dx, z = c.Item2 + dz;
                    if (x >= 0 && z >= 0 && x < w && z < d && !blocked[x, z] && !seen[x, z]) { seen[x, z] = true; q.Enqueue((x, z)); }
                }
            }
            if (comp.Count < max) foreach (var (x, z) in comp) blocked[x, z] = true;
        }
    }
    NavGrid Grid(bool tall) => tall ? tallNav : vacNav;
    /// <summary>The nearest open floor to a point, on the storey it's on (or the one given).</summary>
    public Vector3 NearestFree(Vector3 p, bool tall = false, int floor = -1)
    {
        var g = Grid(tall); int i = g.Near(floor >= 0 ? floor : StoreyAt(p.Y), p);
        return i < 0 ? p : g.At(i, this);
    }
    /// <summary>A walk on the vacuum's grid (or the person's, if tall), kept to one storey if floor is given.</summary>
    public List<Vector3> Path(Vector3 from, Vector3 to, bool tall = false, int floor = -1) => Route(Grid(tall), from, to, floor);

    // ---- the cat's grid -------------------------------------------------------------------
    public bool CatFree(int x, int z) => catNav.Free(Main.Index, x, z);
    public bool CatFree(Vector3 p) => catNav.Free(StoreyAt(p.Y), catNav.X(p.X), catNav.Z(p.Z));
    /// <summary>The nearest free cell, on the storey the point is on.</summary>
    public Vector3 CatNearestFree(Vector3 p) { int i = catNav.Near(StoreyAt(p.Y), p); return i < 0 ? p : catNav.At(i, this); }
    public List<Vector3> CatPath(Vector3 from, Vector3 to) => Route(catNav, from, to, -1);
    /// <summary>Areas the cat makes its rounds of: every room on every storey, plus the front garden, both sides and the back.</summary>
    public List<(string Name, float X0, float Z0, float X1, float Z1, float Y)> CatZones()
    {
        var l = Rooms.Select(r => (r.Name, r.X0, r.Z0, r.X1, r.Z1, r.Y)).ToList();
        l.Add((OutsideName(new(W / 2, 0, D - 1)), MinX + 2, HouseD + 2, MaxX - 2, D - 2, 0));
        l.Add((OutsideName(new(W / 2, 0, -5)), MinX + 2, MinZ + 2, MaxX - 2, -2, 0));
        l.Add(("West side", MinX + 2, 0, -2, HouseD, 0));
        l.Add(("East side", W + 2, 0, MaxX - 2, HouseD, 0));
        return l;
    }

    /// <summary>The shortest walk on a grid from one point to another, up and down the stairs as needed (or kept to one
    /// storey). The first point is where it starts (a cell, or the spot part-way up a flight), then a point per cell, with
    /// walking points up or down each flight on the way. Empty if there's no way there.</summary>
    List<Vector3> Route(NavGrid g, Vector3 from, Vector3 to, int only)
    {
        var res = new List<Vector3>(); int k = g.Kind;
        // Starting or finishing part-way up a flight: off (or on) it at either end, whichever works out better.
        var sf = only < 0 ? FlightAt(from) : null; var tf = only < 0 ? FlightAt(to) : null;
        if (sf != null && sf == tf) { res.Add(from); res.AddRange(sf.Walk(sf.Along(from), sf.Along(to))); return res; }
        var starts = new List<(int cell, float cost, bool up)>();
        if (sf != null)
        {
            float t = sf.T(from);
            if (sf.FootCell[k] >= 0) starts.Add((sf.FootCell[k], t * sf.Len + 2, false));
            if (sf.ExitCell[k] >= 0) starts.Add((sf.ExitCell[k], (1 - t) * sf.Len + 2, true));
        }
        else { int s = g.Near(only >= 0 ? only : StoreyAt(from.Y), from); if (s >= 0) starts.Add((s, 0, false)); }
        var goals = new List<(int cell, float cost, bool up)>();
        if (tf != null)
        {
            float t = tf.T(to);
            if (tf.FootCell[k] >= 0) goals.Add((tf.FootCell[k], t * tf.Len + 2, true));
            if (tf.ExitCell[k] >= 0) goals.Add((tf.ExitCell[k], (1 - t) * tf.Len + 2, false));
        }
        else { int e = g.Near(only >= 0 ? only : StoreyAt(to.Y), to); if (e >= 0) goals.Add((e, 0, false)); }
        if (starts.Count == 0 || goals.Count == 0) return res;

        int layer = g.W * g.D, n = g.B.Length * layer;
        var cost = new float[n]; Array.Fill(cost, 1e9f); var prev = new int[n]; Array.Fill(prev, -1); var origin = new int[n];
        var gp = goals.Select(q => { var p = g.At(q.cell, this); return new Vector2(p.X, p.Z); }).ToArray();
        float H(int i) { var p = g.At(i, this); var v = new Vector2(p.X, p.Z); float b = 1e9f; foreach (var e in gp) b = MathF.Min(b, Vector2.Distance(v, e)); return b; }
        var q = new PriorityQueue<int, float>();
        for (int i = 0; i < starts.Count; i++) { var s = starts[i]; if (s.cost < cost[s.cell]) { cost[s.cell] = s.cost; origin[s.cell] = i; q.Enqueue(s.cell, s.cost + H(s.cell)); } }
        int bestGoal = -1, bestG = -1; float bestTotal = 1e9f;
        void Relax(int from2, int to2, float c2) { if (c2 < cost[to2]) { cost[to2] = c2; prev[to2] = from2; origin[to2] = origin[from2]; q.Enqueue(to2, c2 + H(to2)); } }
        while (q.TryDequeue(out int c, out float pri))
        {
            if (pri >= bestTotal) break;
            for (int gi = 0; gi < goals.Count; gi++) if (goals[gi].cell == c && cost[c] + goals[gi].cost < bestTotal) { bestTotal = cost[c] + goals[gi].cost; bestGoal = c; bestG = gi; }
            int f = c / layer, r = c % layer, cx = r % g.W, cz = r / g.W;
            for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++)
            {
                if ((dx | dz) == 0 || !g.Free(f, cx + dx, cz + dz) || !g.Free(f, cx + dx, cz) || !g.Free(f, cx, cz + dz)) continue;
                Relax(c, g.Ix(f, cx + dx, cz + dz), cost[c] + (dx != 0 && dz != 0 ? 1.414f : 1));
            }
            if (only < 0) foreach (var fl in Flights)
            {
                // Up or down a flight: its length, its foot and landing, and a little more for the climb.
                if (fl.FootCell[k] == c && fl.ExitCell[k] >= 0) Relax(c, fl.ExitCell[k], cost[c] + fl.Len + 7.4f);
                else if (fl.ExitCell[k] == c && fl.FootCell[k] >= 0) Relax(c, fl.FootCell[k], cost[c] + fl.Len + 7.4f);
            }
        }
        if (bestGoal < 0) return res;
        var cells = new List<int>(); for (int c = bestGoal; c >= 0; c = prev[c]) cells.Add(c); cells.Reverse();
        if (sf != null)
        {   // off the flight it's on first
            bool up = starts[origin[cells[0]]].up;
            res.Add(from); res.AddRange(sf.Walk(sf.Along(from), up ? sf.End + sf.Dir * .6f : sf.Bot - sf.Dir * .6f));
        }
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0 && cells[i] / layer != cells[i - 1] / layer)
            {   // up or down the stairs between these two cells
                var fl = Flights.First(f => (f.FootCell[k] == cells[i - 1] && f.ExitCell[k] == cells[i]) || (f.ExitCell[k] == cells[i - 1] && f.FootCell[k] == cells[i]));
                bool up = fl.FootCell[k] == cells[i - 1];
                res.AddRange(up ? fl.Walk(fl.Bot - fl.Dir * .6f, fl.End + fl.Dir * .6f) : fl.Walk(fl.End + fl.Dir * .6f, fl.Bot - fl.Dir * .6f));
            }
            res.Add(g.At(cells[i], this));
        }
        if (tf != null)
        {   // and on to the spot part-way up the flight it's going to
            bool up = goals[bestG].up;
            res.AddRange(tf.Walk(up ? tf.Bot - tf.Dir * .6f : tf.End + tf.Dir * .6f, tf.Along(to)));
        }
        return res;
    }
}
