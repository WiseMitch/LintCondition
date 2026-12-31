using System.Numerics;
namespace LintCondition;

public struct PlayerInput { public Vector2 Move; public bool Jump, JumpPressed, Sprint, Creep, GrabPressed, GrabHeld, TossPressed; public Vector3 Aim; }

public class LootDef { public string Name = ""; public int Value, Weight; public bool Fragile; public Prim[] Look = Array.Empty<Prim>(); }

public class Loot
{
    public LootDef Def = null!; public Vector3 Pos, Vel; public bool Resting = true, Chipped, Gone; public Player? Holder; public float Spin;
    /// <summary>Where it was displayed when the night began. The maid or guard puts strays back here.</summary>
    public Vector3 Home; public Human? Carrier;
    /// <summary>Sucked up by a vacuum, which has jammed on it. It comes back out when the maid or guard fixes the vacuum.</summary>
    public Vacuum? Swallowed;
    /// <summary>Out in the open where a bunny could pick it up: not stashed, held, carried or inside a vacuum.</summary>
    public bool Loose => !Gone && Holder == null && Carrier == null && Swallowed == null;
    /// <summary>Lying somewhere it doesn't belong, loose: tossed, dropped, or shaken off a bunny.</summary>
    public bool Astray => Loose && Resting && Vector3.DistanceSquared(Pos, Home) > 1.5f;
    /// <summary>Not in its display spot, for whatever reason: stashed, stuck to a bunny, carried, flying or lying elsewhere.</summary>
    public bool Missing => Gone || Holder != null || Vector3.DistanceSquared(Pos, Home) > 1.5f;
    public int Value(LootDef? wanted) => (Chipped ? Def.Value / 2 : Def.Value) * (Def == wanted ? 2 : 1);
}

/// <summary>Things that happened this tick, for sound and on-screen feedback.</summary>
public enum Ev { Step, Jump, Land, Grab, Toss, Clunk, Chip, Deposit, Spotted, Lost, Captured, Respawn, Stomp, Piano, Peck, Minute, Full, QuotaMet, BreakIn, VentFound, Footfall, Swat, Tidy, Missing, Alarm, Meow, Pounce, Charged, Jam, Fixed }
public record struct Event(Ev Kind, Vector3 Pos, string Text = "", int Player = -1);

public class Upgrades
{
    public int[] Levels { get; set; } = new int[5];
    public static readonly (string Name, string Text, int Cost)[] Info =
    {
        ("Static Charge", "Cling to walls for longer", 150),
        ("Extra Fluff", "Carry 3 more weight", 180),
        ("Felt Feet", "Footsteps are 25% quieter", 130),
        ("Tailwind", "Move 7% faster", 170),
        ("Spare Lint", "One more life each night", 240),
    };
    /// <summary>Each level costs more than the last: 1x, then 3x, then 6x the base price.</summary>
    public int Cost(int i) => Info[i].Cost * (Levels[i] + 1) * (Levels[i] + 2) / 2;
    public const int Max = 3;
    /// <summary>A copy with every level kept within 0..Max (for levels that came over the network).</summary>
    public static Upgrades From(IEnumerable<int> levels) { var u = new Upgrades(); int i = 0; foreach (var l in levels.Take(5)) u.Levels[i++] = Math.Clamp(l, 0, Max); return u; }
    /// <summary>Fit a bunny out with these: each player's upgrades are their own.</summary>
    public void Apply(Player p) { p.ClingTime = 2.1f + .5f * Levels[0]; p.Capacity = 9 + 3 * Levels[1]; p.Quiet = 1 - .25f * Levels[2]; p.SpeedMul = 1 + .07f * Levels[3]; }
}

public static class Physics
{
    public static Box Body(Vector3 p, float r, float h) => new(p + new Vector3(-r, 0, -r), p + new Vector3(r, h, r));

    /// <summary>Moves a box one axis at a time. Returns the solid landed on; wall is true if a side was hit.</summary>
    public static Solid? Move(Level l, ref Vector3 p, ref Vector3 v, float r, float h, float dt, bool step, out bool wall)
    {
        wall = false; const float e = .001f;
        for (int a = 0; a < 3; a += 2)
        {
            float d = v[a] * dt; if (d == 0) continue;
            var q = p; q[a] += d;
            var s = l.Hit(Body(q, r, h));
            if (s != null && step && s.B.Max.Y - p.Y is > 0 and < .4f)
            {
                var up = q; up.Y = s.B.Max.Y + e;
                if (!l.Any(Body(up, r, h))) { p = up; continue; }
            }
            for (int guard = 0; s != null && guard < 6; guard++)
            {
                q[a] = d > 0 ? s.B.Min[a] - r - e : s.B.Max[a] + r + e;
                wall = true; v[a] = 0; s = l.Hit(Body(q, r, h));
            }
            if (s == null) p = q;
        }
        {
            float d = v.Y * dt; var q = p; q.Y += d; var s = l.Hit(Body(q, r, h));
            if (s == null) { p = q; return null; }
            if (d <= 0) { p.Y = MathF.Min(p.Y, MathF.Max(q.Y, s.B.Max.Y + e)); v.Y = 0; return s; }
            v.Y = 0; return null;
        }
    }
}

public class Player
{
    public const float R = .42f, H = .85f, CrouchH = .55f;
    public int Id; public Vector3 Pos, Vel; public float Facing, StepDist, Squash, Bob;
    /// <summary>Static charge for clinging to walls (0..1). It never refills on its own: you build it up by running along the
    /// ground, faster on rugs and carpet.</summary>
    public float Static = 1;
    /// <summary>Breath for sprinting (0..1). Drains while you sprint, refills by itself shortly after you stop. Run it dry
    /// and you're winded: no sprinting until it's back over a third.</summary>
    public float Stamina = 1; public bool Winded; float rest;
    /// <summary>True this frame if actually sprinting (button held, moving, with breath to spare).</summary>
    public bool Sprinting;
    public const float SprintDrain = 1 / 4.5f, StaminaRefill = .4f, StaminaDelay = .7f, HeavyRefill = .5f, HeavyDrain = 2f, StaticGain = .3f, RugGain = 1.7f;
    public bool Grounded, Climbing, Creeping, Out, Inside; public float Captured;
    /// <summary>Seconds of grace after a knock that shook everything loose: another hit straight away doesn't count.</summary>
    public float Shaken; public List<Loot> Held = new(); public Vacuum? Riding; public string CaughtBy = "Hoovered up!";
    public Loot? Target; float coyote, jumpBuf, nag;
    /// <summary>At this share of carrying capacity you move at HeavySpeed.</summary>
    public const float HeavyAt = .75f, HeavySpeed = .65f;
    /// <summary>A load (total weight) this heavy stops static cling until some is dropped.</summary>
    public const int ClimbLimit = 9;
    Vector3 cling;
    /// <summary>Crouched in under a chair, sofa or bench, with no room to stand: out of reach of paws, batons and dusters.</summary>
    public bool Tucked;
    public float Height => Creeping ? CrouchH : H;
    public Vector3 Centre => Pos + new Vector3(0, .45f, 0);
    public int Weight { get { int w = 0; foreach (var l in Held) w += l.Def.Weight; return w; } }
    /// <summary>This bunny's own upgrades (set by <see cref="Upgrades.Apply"/>): carrying capacity, cling time, footstep
    /// volume and speed.</summary>
    public int Capacity = 9; public float ClingTime = 2.1f, Quiet = 1, SpeedMul = 1;
    /// <summary>The name this player picked for online play ("" if none). Shown over their bunny to the others.</summary>
    public string Name = "";
    public string Label => Name != "" ? Name : $"Player {Id + 1}";
    public bool Heavy(World w) => Weight >= Capacity * HeavyAt;
    public bool CanClimb => Weight < ClimbLimit;
    public bool Active => !Out && Captured <= 0;

    public void Update(World w, PlayerInput inp, float dt)
    {
        if (Out) return;
        Shaken -= dt;
        if (Captured > 0)
        {
            Captured -= dt;
            if (Captured <= 0)
            {
                if (w.Lives <= 0) { Out = true; return; }
                // Emptied out with the rest of the dust: back in the trash can outside, and you'll have to break in again.
                Pos = w.Level.BinSpawn + new Vector3((Id - (w.Players.Count - 1) / 2f) * .9f, 0, 0); Vel = default; Grounded = false; Climbing = false; Riding = null;
                w.Emit(Ev.Respawn, Pos, $"Tipped out in the trash can. {w.Lives} {(w.Lives == 1 ? "life" : "lives")} left", Id);
            }
            return;
        }
        float load = Weight / (float)Capacity;
        var m = inp.Move; if (m.LengthSquared() > 1) m = Vector2.Normalize(m);
        // Sprinting costs breath; breath comes back on its own a moment after you ease off.
        if (Stamina >= .33f) Winded = false;
        // Crouching (creep) makes you short enough to crawl under chairs and sofas. Let go under one and you stay down
        // until there's room to stand.
        Creeping = inp.Creep || (Creeping && w.Level.Any(Physics.Body(Pos, R, H)));
        Sprinting = inp.Sprint && !Creeping && !Winded && m.LengthSquared() > .1f;
        if (Sprinting) { Stamina -= SprintDrain * dt; rest = StaminaDelay; if (Stamina <= 0) { Stamina = 0; Winded = true; Sprinting = false; } }
        else { rest -= dt; if (rest <= 0) Stamina = MathF.Min(1, Stamina + StaminaRefill * (Heavy(w) ? HeavyRefill : 1) * dt); } // a heavy load: you get your breath back half as fast
        float speed = (Creeping ? 3f : Sprinting ? 9f : 6f) * SpeedMul * (Heavy(w) ? HeavySpeed : 1), hgt = Height;
        var wish = new Vector3(m.X, 0, m.Y) * speed;
        float acc = 1 - MathF.Exp(-(Grounded ? 14 : 5) * dt);
        Vel.X += (wish.X - Vel.X) * acc; Vel.Z += (wish.Z - Vel.Z) * acc;
        if (m.LengthSquared() > .02f) Facing = World.TurnTo(Facing, MathF.Atan2(m.X, m.Y), 12 * dt);

        coyote = Grounded ? .1f : coyote - dt; jumpBuf = inp.JumpPressed ? .12f : jumpBuf - dt;
        if (jumpBuf > 0 && coyote > 0) { Vel.Y = 8f; coyote = jumpBuf = 0; Grounded = false; Riding = null; Squash = -.25f; w.Emit(Ev.Jump, Pos, "", Id); }

        // Static cling: hold jump while pushing into anything vertical.
        bool was = Climbing; Climbing = false; nag -= dt;
        if (inp.Jump && !Grounded && Static > 0 && m.LengthSquared() > .05f && Vel.Y < 5)
        {
            var dir = Vector3.Normalize(new Vector3(m.X, 0, m.Y));
            foreach (var probe in new[] { dir, new Vector3(MathF.Sign(dir.X), 0, 0), new Vector3(0, 0, MathF.Sign(dir.Z)) })
            {
                if (probe == dir || MathF.Abs(Vector3.Dot(probe, dir)) > .35f)
                    if (w.Level.Any(Physics.Body(Pos + probe * .1f, R, hgt))) { Climbing = true; cling = probe; break; }
            }
            // A lip overhead (a table top over its legs, a shelf, a sill): ease back out from under it so the climb carries
            // on up its front edge, instead of pressing your head into the underside.
            if (Climbing && w.Level.Any(Physics.Body(Pos + new Vector3(0, .15f, 0), R, hgt)))
                for (float k = .05f; k <= .5f; k += .05f)
                {
                    var back = Pos - cling * k;
                    if (!w.Level.Any(Physics.Body(back + new Vector3(0, .15f, 0), R, hgt)) && !w.Level.Any(Physics.Body(back, R, hgt))) { Pos.X = back.X; Pos.Z = back.Z; break; }
                }
            if (Climbing && !CanClimb)
            {
                Climbing = false;
                if (nag <= 0) { nag = 2.5f; w.Emit(Ev.Full, Pos, $"Too heavy to climb! Stash or toss until your load is under {ClimbLimit}", Id); }
            }
        }
        if (Climbing)
        {
            Vel.Y = 4.6f * (1 - .25f * load); Vel.X *= .8f; Vel.Z *= .8f; Static = MathF.Max(0, Static - dt / ClingTime * (Heavy(w) ? HeavyDrain : 1)); // weighed down, it burns twice as fast
        }
        else
        {
            if (was && inp.Jump && Static > 0) Vel.Y = MathF.Max(Vel.Y, 4.2f); // hop over the lip
            Vel.Y -= (Vel.Y < 0 ? 26 : 21) * dt;
        }
        if (Vel.Y < -24) Vel.Y = -24;

        // Carried along by the vacuum you're riding, unless it drives under something: then you're scraped off its back.
        if (Riding != null && !w.Level.Any(Physics.Body(Pos + Riding.Delta + new Vector3(0, .02f, 0), R, hgt))) Pos += Riding.Delta;
        float fall = Vel.Y; bool air = !Grounded; var before = Pos;
        var floor = Physics.Move(w.Level, ref Pos, ref Vel, R, hgt, dt, Grounded, out _);
        Grounded = floor != null; Riding = null;
        Tucked = Grounded && Creeping && w.Level.Any(Physics.Body(Pos, .15f, H)); // your middle, not just an ear, under there
        foreach (var vac in w.Vacuums)
        {
            var d = new Vector2(Pos.X - vac.Pos.X, Pos.Z - vac.Pos.Z);
            float vt = vac.Pos.Y + Vacuum.Top;
            if (d.Length() < Vacuum.Radius + .15f && before.Y >= vt - .15f && Pos.Y <= vt + .02f && Pos.Y > vac.Pos.Y - .5f && Vel.Y <= 0)
            {
                Pos.Y = vt; Vel.Y = 0; Grounded = true; Riding = vac;
                // Land on the red button on its back (a hop will do) or drop on it anywhere from high up, and it reboots.
                bool button = fall < -2f && Vector2.Distance(new(Pos.X, Pos.Z), new(vac.Button.X, vac.Button.Z)) < Vacuum.ButtonR + R * .6f;
                if ((button || fall < -8.5f) && vac.Stun <= 0) { vac.Stun = 6; vac.Alert = 0; Vel.Y = 7; Grounded = false; Riding = null; w.Emit(Ev.Stomp, vac.Pos, "Vacuum rebooting", Id); }
            }
        }
        if (Grounded)
        {
            if (air && fall < -6) { Squash = MathF.Min(.45f, -fall * .025f); w.Emit(Ev.Land, Pos, "", Id); if (!inp.Creep) w.Noise(Pos, (3 - fall * .35f) * Quiet); }
            float ran = new Vector2(Pos.X - before.X, Pos.Z - before.Z).Length();
            StepDist += ran;
            // Scuffing along at a run builds up static, more so on a rug or carpet. Riding a vacuum doesn't count.
            if (Sprinting && Riding == null && ran > 4 * dt)
            {
                bool rug = floor?.S == Surface.Soft || w.Level.OnRug(Pos); float was0 = Static;
                Static = MathF.Min(1, Static + StaticGain * (rug ? RugGain : 1) * dt);
                if (was0 < 1 && Static >= 1) w.Emit(Ev.Charged, Pos, "Static fully charged", Id);
            }
            if (StepDist > 1.7f && Riding == null)
            {
                StepDist = 0; bool piano = floor?.S == Surface.Piano, soft = floor?.S == Surface.Soft || w.Level.OnRug(Pos);
                if (piano) { w.Emit(Ev.Piano, Pos, "", Id); w.Noise(Pos, 15); }
                else if (!Creeping)
                {
                    w.Emit(Ev.Step, Pos, "", Id);
                    w.Noise(Pos, (Sprinting ? 10 : 4.5f) * (soft ? .4f : 1) * (1 + load * .4f) * Quiet);
                }
            }
        }
        Squash += (0 - Squash) * (1 - MathF.Exp(-9 * dt)); Bob += new Vector2(Vel.X, Vel.Z).Length() * dt;

        // Loot: grab, stash, toss.
        // In first person, prefer what you're looking at: loot behind you only counts when it's right underfoot.
        Target = null; float best = 1e9f;
        var look = inp.Aim.LengthSquared() > .01f ? Vector3.Normalize(inp.Aim) : Vector3.Zero; var eye = Pos + new Vector3(0, .62f, 0);
        foreach (var l in w.Loots) if (l.Loose)
        {
            var at = l.Pos + new Vector3(0, .3f, 0); float d = Vector3.Distance(at, Centre); if (d > 2.1f) continue;
            float dot = look == Vector3.Zero ? 0 : Vector3.Dot(Vector3.Normalize(at - eye), look);
            if (dot < -.2f && d > 1.2f) continue;
            float score = d * (1.6f - .6f * dot); if (score < best) { best = score; Target = l; }
        }
        if (inp.GrabPressed && Target != null)
        {
            if (Weight + Target.Def.Weight > Capacity) w.Emit(Ev.Full, Pos, "Too heavy! Stash or toss something", Id);
            else { Target.Holder = this; Target.Resting = false; Held.Add(Target); w.Emit(Ev.Grab, Pos, $"{Target.Def.Name}  ${Target.Value(w.Wanted)}", Id); Target = null; }
        }
        if (inp.TossPressed && Held.Count > 0)
        {
            var l = Held[^1]; Held.RemoveAt(Held.Count - 1); l.Holder = null; l.Pos = Pos + new Vector3(0, .7f, 0);
            var f = new Vector3(inp.Aim.X, 0, inp.Aim.Z); f = f.LengthSquared() > .01f ? Vector3.Normalize(f) : new(MathF.Sin(Facing), 0, MathF.Cos(Facing));
            l.Vel = f * 11 + new Vector3(0, 5.5f + inp.Aim.Y * 6, 0); w.Emit(Ev.Toss, Pos, "", Id);
        }
    }
}

public class Vacuum
{
    /// <summary>Low enough (Top) to drive under sofas, armchairs, benches and tables, which stand Level.Gap off the floor.
    /// Chairs are too narrow between the legs for it.</summary>
    public const float Radius = 1.2f, Top = .58f, ModelTop = .95f;
    public enum Mode { Patrol, Investigate, Chase, Search }
    public Mode State; public Vector3 Pos, Delta; public float Yaw, Stun, Alert, Timer, Spin; public bool Sucking;
    /// <summary>The storey it keeps to: vacuums don't do stairs.</summary>
    public int Floor;
    List<Vector3> path = new(); int at; float repath; Player? prey; Vector3 lastSeen;
    public Vector3 Fwd => new(MathF.Sin(Yaw), 0, MathF.Cos(Yaw));
    public Vector3 Eye => Pos + new Vector3(0, .42f, 0) + Fwd * .9f;
    /// <summary>The big red button on top: land on it and the vacuum reboots.</summary>
    public Vector3 Button => Pos - Fwd * .1f + new Vector3(0, Top, 0);
    public const float ButtonR = .4f;
    public const float Range = 14, CosHalf = .80f;

    public void Hear(World w, Vector3 p)
    {
        if (Stun > 0 || Jammed != null || State == Mode.Chase || w.Level.StoreyAt(p.Y) != Floor) return;
        if (State == Mode.Patrol) w.Emit(Ev.Lost, Pos, "?");
        State = Mode.Investigate; Timer = 9; Go(w, p);
    }
    void Go(World w, Vector3 p) { path = w.Level.Path(Pos, p, floor: Floor); at = path.Count > 1 ? 1 : 0; }

    /// <summary>The loot it's choked on: it sits dead until the maid or guard comes and fixes it.</summary>
    public Loot? Jammed;
    float jamT;
    /// <summary>A moment after it's spat something out or caught a bunny (whose loot goes everywhere) when it won't hoover loot.</summary>
    public float NoSuck;
    /// <summary>If nobody comes (there's no one on duty, or they can't get to it), it clears itself after this long.</summary>
    public const float SelfClear = 90, SelfClearAlone = 20;

    /// <summary>Hoovering up loot lying about jams it: it swallows the piece and stalls, and calls for help.</summary>
    void Jam(World w, Loot l)
    {
        Jammed = l; jamT = 0; l.Swallowed = this; l.Pos = Pos + new Vector3(0, .2f, 0); l.Vel = default; l.Resting = true;
        State = Mode.Patrol; Alert = 0; path.Clear(); Sucking = false; prey = null;
        var who = w.Humans.FirstOrDefault();
        w.Emit(Ev.Jam, Pos, who != null ? $"A vacuum choked on the {l.Def.Name}! The {who.Name} is coming to fix it" : $"A vacuum choked on the {l.Def.Name}!");
        foreach (var h in w.Humans) h.Fix(w, this);
    }
    /// <summary>Unjammed: the piece pops out of the top and lands nearby (for whoever's quickest), and it reboots.</summary>
    public void Unjam(World w, Human? by)
    {
        var l = Jammed; if (l == null) return;
        Jammed = null; l.Swallowed = null; l.Pos = Pos + new Vector3(0, Top + .3f, 0); l.Resting = false;
        float a = w.Rng.NextSingle() * MathF.Tau; l.Vel = new Vector3(MathF.Sin(a) * 2.5f, 5, MathF.Cos(a) * 2.5f);
        Stun = 1.5f; NoSuck = 6;
        w.Emit(Ev.Fixed, Pos, by != null ? $"The {by.Name} fixed the vacuum. Out popped the {l.Def.Name}" : $"The vacuum coughed up the {l.Def.Name}");
    }

    public void Update(World w, float dt)
    {
        var start = Pos; Sucking = false;
        if (Jammed != null)
        {
            jamT += dt; Delta = default; Spin += dt * MathF.Max(0, 3 - jamT) * 3; // brushes grind to a halt
            if (jamT > (w.Humans.Count == 0 ? SelfClearAlone : SelfClear)) Unjam(w, null);
            return;
        }
        if (Stun > 0) { Stun -= dt; State = Mode.Patrol; path.Clear(); Delta = default; return; }

        Player? seen = null; float best = 1e9f;
        foreach (var p in w.Players) if (p.Active && !w.InVent(p) && p.Riding != this)
        {
            var d = p.Centre - Eye; float dist = d.Length(); var flat = new Vector3(d.X, 0, d.Z);
            if (dist > Range || d.Y > 3.2f || d.Y < -4) continue;
            float cos = flat.Length() < .01f ? 1 : Vector3.Dot(Vector3.Normalize(flat), Fwd);
            if (cos < CosHalf && dist > 2.2f) continue;
            if (!w.Level.Sees(Eye, p.Centre)) continue;
            if (dist < best) { best = dist; seen = p; }
        }
        if (seen != null)
        {
            float bulk = 1 + seen.Weight * .05f, rate = (seen.Creeping ? .55f : 1.15f) * bulk * (1.6f - best / Range) * w.Sharp;
            Alert = MathF.Min(1, Alert + rate * dt); lastSeen = seen.Pos;
            if (Alert >= 1 && State != Mode.Chase) { State = Mode.Chase; prey = seen; repath = 0; w.Emit(Ev.Spotted, Pos, "!"); }
            if (State == Mode.Chase) { prey = seen; Timer = 3.5f; }
        }
        else Alert = MathF.Max(0, Alert - dt * (State == Mode.Chase ? .1f : .35f));

        float speed = w.Pace(3.75f, .22f, 6f);
        switch (State)
        {
            case Mode.Patrol:
                if (at >= path.Count) { var mine = w.Level.Storeys[Floor].Rooms; Go(w, Level.RandomPoint(w.Rng, mine[w.Rng.Next(mine.Count)])); }
                break;
            case Mode.Investigate:
                speed = 5; Timer -= dt;
                if (at >= path.Count) { State = Mode.Search; Timer = 2.6f; }
                else if (Timer < 0) State = Mode.Patrol;
                break;
            case Mode.Search:
                Timer -= dt; Yaw += dt * 2.4f; if (Timer <= 0) State = Mode.Patrol; break;
            case Mode.Chase:
                speed = w.Pace(6.75f, .22f, 8.4f); Timer -= dt; repath -= dt;
                if (repath <= 0) { repath = .3f; Go(w, lastSeen); }
                if (Timer <= 0 || (prey != null && (!prey.Active || w.InVent(prey)))) { State = Mode.Search; Timer = 2.6f; Alert = 0; w.Emit(Ev.Lost, Pos, "?"); }
                break;
        }
        if (w.Overdrive) speed *= 1.12f;

        if (at < path.Count && State != Mode.Search)
        {
            // In a straight run at prey go directly, otherwise follow the grid path.
            var goal = path[at];
            var to = new Vector3(goal.X - Pos.X, 0, goal.Z - Pos.Z); float d = to.Length();
            if (d < .45f) at++;
            else
            {
                float want = MathF.Atan2(to.X, to.Z); Yaw = World.TurnTo(Yaw, want, (State == Mode.Chase ? 5.5f : 3.4f) * dt);
                float align = MathF.Max(0, MathF.Cos(World.Wrap(want - Yaw)));
                Pos += to / d * MathF.Min(d, speed * align * align * dt);
            }
        }
        Spin += dt * 9;

        // Loot lying on the floor (not on display) gets hoovered up, and jams it.
        NoSuck -= dt;
        if (NoSuck <= 0) foreach (var l in w.Loots)
            if (l.Loose && l.Pos.Y < Pos.Y + Top + .3f && l.Pos.Y > Pos.Y - .5f && l.Missing && new Vector2(l.Pos.X - Pos.X, l.Pos.Z - Pos.Z).Length() < Radius + .1f)
            { Jam(w, l); Delta = Pos - start; return; }

        foreach (var p in w.Players) if (p.Active && !w.InVent(p) && p.Riding != this && p.Pos.Y < Pos.Y + Top - .25f && p.Pos.Y > Pos.Y - .5f) // down at floor level, not coming in to land on its back
        {
            var d = new Vector3(Pos.X - p.Pos.X, 0, Pos.Z - p.Pos.Z); float dist = d.Length();
            // Hiding under furniture doesn't help here: the vacuum fits under sofas, armchairs and benches too.
            if (dist < Radius + Player.R + .1f) { w.Capture(p, this); continue; }
            if (State == Mode.Chase && dist < 4.6f && Vector3.Dot(-d / dist, Fwd) > .6f && w.Level.Sees(Eye, p.Centre))
            { Sucking = true; p.Vel += d / dist * (5.2f - dist) * 7 * dt; }
        }
        Delta = Pos - start;
    }
}

/// <summary>A feather duster on rotors. Patrols up high, where the vacuum can't reach, and swats loot loose.</summary>
public class Duster
{
    public Vector3 Pos, Goal; public float Yaw, Alert, Swoop, Rest; Player? prey;
    /// <summary>The room it guards. It never chases anyone out of it, so it never flies through walls.</summary>
    public Room Room = null!;
    public const float Range = 10;
    public void Update(World w, float dt)
    {
        Rest -= dt;
        if (Swoop > 0 && prey != null)
        {
            Swoop -= dt; var to = prey.Centre - Pos; float d = to.Length();
            if (!prey.Active || w.InVent(prey) || prey.Pos.Y < Room.Y + 1.5f || !Room.Contains(prey.Pos, -.5f)) Swoop = 0;
            else
            {
                Pos += to / MathF.Max(d, .01f) * MathF.Min(d, 7.5f * dt); Yaw = MathF.Atan2(to.X, to.Z);
                if (d < 1.2f)
                {
                    var k = new Vector3(to.X, 0, to.Z); k = k.LengthSquared() > .01f ? Vector3.Normalize(k) : Vector3.UnitX;
                    w.Hit(prey, k * 9 + new Vector3(0, 5, 0), "the feather duster", Ev.Peck, 12, callsVacuums: false); Swoop = 0; Rest = 5; Alert = 0;
                }
            }
            return;
        }
        var g = Goal - Pos; if (g.Length() < 1) Goal = Level.RandomPoint(w.Rng, Room) + new Vector3(0, 10.5f + w.Rng.NextSingle() * 2, 0);
        else { Pos += Vector3.Normalize(g) * 3.2f * dt; Yaw = World.TurnTo(Yaw, MathF.Atan2(g.X, g.Z), 2 * dt); }
        Player? seen = null;
        if (Rest <= 0) foreach (var p in w.Players)
            if (p.Active && p.Pos.Y > Room.Y + 2.3f && Room.Contains(p.Pos, -.5f) && Vector3.Distance(p.Centre, Pos) < Range && w.Level.Sees(Pos, p.Centre)) seen = p;
        Alert = Math.Clamp(Alert + dt * (seen == null ? -.5f : seen.Creeping ? .35f : .8f), 0, 1);
        if (seen != null && Alert >= 1) { prey = seen; Swoop = 3; w.Emit(Ev.Spotted, Pos, "!"); }
    }
}

/// <summary>The person on night duty: a maid with a feather duster in a house, a security guard with a baton and a torch
/// in the museum. Walks the rooms on foot, sees much further and higher than a vacuum (shelf tops included), but has to
/// walk round furniture and can't reach under it. The maid's swat knocks you flying and shakes loot loose; the guard's
/// baton costs a life. Between alarms they sweep the whole building, going to whichever room they've looked in least
/// recently, and tidy up: any loot they see lying out of place gets picked up and put back where it was on display.</summary>
public class Human
{
    public enum Mode { Patrol, Pause, Investigate, Chase, Search, Swing, Fetch, Stoop, Return, Place, Fix, Mend }
    /// <summary>A jammed vacuum they're on their way to fix (Fix), then kneeling to clear it (Mend).</summary>
    public Vacuum? Fixing;
    public const float MendTime = 2.6f;
    /// <summary>Called when a vacuum chokes: drop what they're doing and go and fix it, unless they're busy chasing,
    /// swinging or putting something back, in which case it's their next job.</summary>
    public void Fix(World w, Vacuum v)
    {
        cantFix.Remove(v); if (Fixing is { Jammed: not null }) return;
        Fixing = v;
        if (State is Mode.Patrol or Mode.Pause or Mode.Search or Mode.Investigate or Mode.Fetch) StartFix();
    }
    readonly HashSet<Vacuum> cantFix = new(); Loot? popped;
    void StartFix() { target = null; State = Mode.Fix; repath = 0; path.Clear(); at = 0; }
    /// <summary>The stray they're carrying back, the one they're going for, and every stray they know about.</summary>
    public Loot? Carrying; Loot? target; readonly HashSet<Loot> known = new(), unreachable = new();
    readonly Dictionary<Room, float> visited = new(); float clock, scan;
    public int RoomsVisited => visited.Count;
    /// <summary>Empty display spots they've spotted. Each one makes them warier: quicker to spot you, brisker on patrol,
    /// and at the third they raise the alarm and send every vacuum to look.</summary>
    readonly HashSet<Loot> missing = new();
    public int Suspicion => Mirrored >= 0 ? Mirrored : missing.Count;
    /// <summary>Online, a joining player's copy has no idea what was noticed: the host sends the count, kept here.</summary>
    public int Mirrored = -1;
    public bool Noticed(Loot l) => missing.Contains(l);
    /// <summary>Every this many gaps noticed, the alarm goes off again (at 3, 6, 9...).</summary>
    public const int AlarmAt = 3;
    /// <summary>How many times they've raised the alarm tonight.</summary>
    public int Alarms => Suspicion / AlarmAt;
    /// <summary>The gap count at which they'll raise it next.</summary>
    public int NextAlarm => (Alarms + 1) * AlarmAt;
    float Wary => 1 + .12f * MathF.Min(Suspicion, 6);
    /// <summary>Eased poses: bending to pick up, and reaching out to put back (with how high the shelf is, 0 to 1).</summary>
    public float Bend, Reaching, ReachHigh;
    public Mode State; public Vector3 Pos; public float Yaw, Alert, Timer, Swing, Cool; public bool Guard;
    /// <summary>Santa's head elf (the workshop): does the maid's rounds with the maid's feather duster, in an elf's outfit.</summary>
    public bool Elf;
    /// <summary>Animation state, all eased so the body never snaps: walking speed, how much of a stride is in the legs (0 standing,
    /// 1 full stride), stride phase (one step per half turn), turn rate, how busy the maid's dusting arm is, and the follow-through
    /// after a swing (1 at the moment of the hit, fading to 0).</summary>
    public float Speed, Gait, Phase, Turn, Busy, Follow;
    List<Vector3> path = new(); int at; float repath; Player? prey; Vector3 lastSeen;
    public const float R = 1.1f, Height = 8f, Reach = 3.4f, SwingTime = .55f;
    public float Range => Guard ? 22 : 18;
    public Vector3 Fwd => new(MathF.Sin(Yaw), 0, MathF.Cos(Yaw));
    public Vector3 Eye => Pos + new Vector3(0, 7.2f, 0) + Fwd * .4f;
    /// <summary>The guard's torch: held low in the left hand, pointed ahead and down.</summary>
    public Vector3 Torch => Pos + new Vector3(0, 5.4f, 0) + Fwd * 2.6f + new Vector3(Fwd.Z, 0, -Fwd.X) * .98f;
    public Vector3 TorchDir => Vector3.Normalize(Fwd + new Vector3(0, -.42f, 0));
    public string Name => Guard ? "guard" : Elf ? "head elf" : "maid";

    public void Hear(World w, Vector3 p)
    {
        if (State is Mode.Chase or Mode.Swing or Mode.Stoop or Mode.Place or Mode.Mend) return;
        if (State is Mode.Patrol or Mode.Pause) w.Emit(Ev.Lost, Pos, "?");
        State = Mode.Investigate; Timer = 10; Go(w, p);
    }
    void Go(World w, Vector3 p) { path = w.Level.Path(Pos, p, true); at = path.Count > 1 ? 1 : 0; }
    bool Hunts(World w, Player p) => p.Active && p.Inside && w.Level.Inside(p.Pos) && !w.InVent(p);

    public void Update(World w, float dt)
    {
        Cool -= dt; float yaw0 = Yaw, moved = 0; clock += dt;
        var here = w.Level.RoomAt(Pos); if (here != null) visited[here] = clock;
        Notice(w, dt);
        if (Carrying != null) Carrying.Pos = Pos + Fwd * 1.3f + new Vector3(0, 4.2f, 0);
        // Sight. People look down at the floor and up at shelves alike; anything perched up high is easier to spot.
        Player? seen = null; float best = 1e9f;
        foreach (var p in w.Players) if (Hunts(w, p))
        {
            var d = p.Centre - Eye; float dist = d.Length(); var flat = new Vector3(d.X, 0, d.Z);
            if (dist > Range) continue;
            float cos = flat.Length() < .01f ? 1 : Vector3.Dot(Vector3.Normalize(flat), Fwd);
            if (cos < (Guard ? .55f : .62f) && flat.Length() > 3) continue;
            if (!w.Level.Sees(Eye, p.Centre)) continue;
            if (dist < best) { best = dist; seen = p; }
        }
        if (seen != null && State != Mode.Swing)
        {
            float bulk = 1 + seen.Weight * .05f, perch = seen.Pos.Y - Pos.Y > 2.5f ? 1.3f : 1;
            float rate = (seen.Creeping ? .45f : 1f) * bulk * perch * (1.5f - best / Range) * w.Sharp * Wary;
            Alert = MathF.Min(1, Alert + rate * dt); lastSeen = seen.Pos;
            if (Alert >= 1 && State != Mode.Chase) { State = Mode.Chase; prey = seen; repath = 0; w.Emit(Ev.Spotted, Pos, Guard ? "Hey! Stop right there!" : Elf ? "Naughty list! Naughty list!" : "Shoo! Shoo!"); }
            if (State == Mode.Chase) { prey = seen; Timer = 4; }
        }
        else if (State != Mode.Swing) Alert = MathF.Max(0, Alert - dt * (State == Mode.Chase ? .1f : .3f));

        float speed = (Guard ? 3.4f : 3f) * (1 + (Wary - 1) * .35f) * w.Pace(1, .025f, 1.3f);
        switch (State)
        {
            case Mode.Patrol:
                // A stray spotted on the way takes priority over the sweep.
                if (Carrying == null && Pick(w) != null) { NextJob(w); break; }
                if (at >= path.Count)
                {   // Arrived: stop a while to dust (or shine the torch round), then on to the next job.
                    State = Mode.Pause; Timer = 2f + w.Rng.NextSingle() * 2.5f;
                }
                break;
            case Mode.Pause:
                Timer -= dt; Yaw += dt * MathF.Sin(Timer * 1.3f) * .9f;
                if (Timer <= 0) NextJob(w);
                break;
            case Mode.Fetch:
                speed = Guard ? 3.8f : 3.5f; repath -= dt;
                if (target == null || !target.Astray) { target = null; State = Mode.Pause; Timer = .6f; break; }
                {
                    var off = target.Pos - Pos; float fd = new Vector2(off.X, off.Z).Length();
                    if (fd < 2.9f) { State = Mode.Stoop; Timer = 1; break; }
                    if (repath <= 0) { repath = .7f; Go(w, target.Pos); if (path.Count == 0) { GiveUp(); break; } }
                    // Got as close as the floor allows and it's still out of reach: under or behind something.
                    if (at >= path.Count && repath < .5f) GiveUp();
                }
                break;
            case Mode.Stoop:
                Timer -= dt;
                if (target != null) { var tp = target.Pos - Pos; Yaw = World.TurnTo(Yaw, MathF.Atan2(tp.X, tp.Z), 4 * dt); }
                if (Timer < .45f && Carrying == null && target != null)
                {
                    if (target.Astray && new Vector2(target.Pos.X - Pos.X, target.Pos.Z - Pos.Z).Length() < 3.5f) { Carrying = target; target.Carrier = this; target.Resting = false; target.Vel = default; }
                    known.Remove(target); target = null;
                }
                if (Timer <= 0) NextJob(w);
                break;
            case Mode.Return:
                speed = Guard ? 3.6f : 3.2f;
                if (Carrying == null) { State = Mode.Pause; Timer = .5f; break; }
                if (at >= path.Count) { State = Mode.Place; Timer = 1.1f; ReachHigh = Math.Clamp((Carrying.Home.Y - Pos.Y - 2) / 9, 0, 1); }
                break;
            case Mode.Place:
                Timer -= dt;
                if (Carrying != null)
                {
                    var hp = Carrying.Home - Pos; Yaw = World.TurnTo(Yaw, MathF.Atan2(hp.X, hp.Z), 4 * dt);
                    if (Timer < .5f)
                    {
                        var l = Carrying; Carrying = null; l.Carrier = null; l.Pos = l.Home; l.Vel = default; l.Resting = true; known.Remove(l);
                        bool near = w.Players.Any(p => p.Active && p.Inside && Vector3.Distance(p.Pos, Pos) < 30);
                        w.Emit(Ev.Tidy, l.Pos, near ? $"The {Name} put the {l.Def.Name} back" : "");
                    }
                }
                if (Timer <= 0) { State = Mode.Pause; Timer = 1 + w.Rng.NextSingle(); }
                break;
            case Mode.Fix:
                speed = Guard ? 4.4f : 4f; repath -= dt;
                if (Fixing?.Jammed == null) { Fixing = null; State = Mode.Pause; Timer = .5f; break; }
                {
                    var off = Fixing.Pos - Pos; float fd = new Vector2(off.X, off.Z).Length();
                    if (fd < R + Vacuum.Radius + 1.2f) { State = Mode.Mend; Timer = MendTime; break; }
                    if (repath <= 0)
                    {
                        repath = 1; Go(w, w.Level.NearestFree(Fixing.Pos, true));
                        if (path.Count == 0) { cantFix.Add(Fixing); Fixing = null; State = Mode.Pause; Timer = .8f; break; } // can't get there: it'll clear itself in time
                    }
                    // As close as the floor allows (it's under something, or tucked in a corner): reach over and fix it anyway.
                    if (at >= path.Count && repath < .8f) { if (fd < 6) { State = Mode.Mend; Timer = MendTime; } else { cantFix.Add(Fixing); Fixing = null; State = Mode.Pause; Timer = .8f; } }
                }
                break;
            case Mode.Mend:
                Timer -= dt;
                if (Fixing != null)
                {
                    var fp = Fixing.Pos - Pos; Yaw = World.TurnTo(Yaw, MathF.Atan2(fp.X, fp.Z), 4 * dt);
                    if (Timer < .6f && Fixing.Jammed != null) { popped = Fixing.Jammed; Fixing.Unjam(w, this); }
                }
                // Watch where the piece lands, then go and put it back.
                if (Timer <= 0 && (popped == null || popped.Resting || Timer < -3))
                {
                    if (popped is { Astray: true }) known.Add(popped);
                    popped = null; Fixing = null; NextJob(w);
                }
                break;
            case Mode.Investigate:
                speed = Guard ? 4.6f : 4.2f; Timer -= dt;
                if (at >= path.Count) { State = Mode.Search; Timer = searchLong ? 5.5f : 3; searchLong = false; }
                else if (Timer < 0) { State = Mode.Patrol; searchLong = false; }
                break;
            case Mode.Search:
                Timer -= dt; Yaw += dt * 1.9f * MathF.Sin(Timer * 1.7f); if (Timer <= 0) { State = Mode.Patrol; path.Clear(); at = 0; } break;
            case Mode.Chase:
                speed = w.Pace(Guard ? 5.7f : 5.3f, .17f, 7.6f); Timer -= dt; repath -= dt;
                if (repath <= 0) { repath = .4f; Go(w, lastSeen); }
                if (Timer <= 0 || prey == null || !Hunts(w, prey)) { State = Mode.Search; Timer = 3; Alert = 0; w.Emit(Ev.Lost, Pos, "?"); break; }
                // Close enough and low enough to reach: wind up a swing.
                var to = prey.Pos - Pos; float flat = new Vector2(to.X, to.Z).Length();
                if (Cool <= 0 && flat < Reach && prey.Pos.Y - Pos.Y < 6 && prey.Pos.Y - Pos.Y > -2 && w.Level.Sees(Eye, prey.Centre)) { State = Mode.Swing; Swing = 0; }
                break;
            case Mode.Swing:
                Swing += dt;
                if (prey != null) { var tp = prey.Pos - Pos; Yaw = World.TurnTo(Yaw, MathF.Atan2(tp.X, tp.Z), 4 * dt); }
                if (Swing >= SwingTime)
                {
                    Strike(w); State = Mode.Search; Timer = 2.2f; Cool = 1.4f; Swing = 0;
                }
                break;
        }
        if (w.Overdrive) speed *= 1.1f;

        bool going = false;
        if (at < path.Count && State is Mode.Patrol or Mode.Investigate or Mode.Chase or Mode.Fetch or Mode.Return or Mode.Fix)
        {
            var goal = path[at];
            var to = new Vector3(goal.X - Pos.X, 0, goal.Z - Pos.Z); float d = to.Length();
            // Cut gently across the corners of the grid path instead of marching to every cell centre.
            if (d < (at < path.Count - 1 ? 1.4f : .5f)) at++;
            else
            {
                // Turn with an ease-in rather than at a fixed rate, and speed up and slow down instead of starting dead.
                float want = MathF.Atan2(to.X, to.Z), diff = World.Wrap(want - Yaw), rate = (State == Mode.Chase ? 5f : 3f) * dt;
                Yaw += Math.Clamp(diff * (1 - MathF.Exp(-7 * dt)), -rate, rate);
                float align = MathF.Max(0, MathF.Cos(World.Wrap(want - Yaw)));
                Speed += (speed * align * align - Speed) * (1 - MathF.Exp(-4 * dt)); going = true;
                moved = MathF.Min(d, Speed * dt); Pos += to / d * moved;
                Pos.Y += (goal.Y - Pos.Y) * MathF.Min(1, moved / d); // up or down the stairs
            }
        }
        if (!going) Speed += (0 - Speed) * (1 - MathF.Exp(-7 * dt));
        Animate(w, dt, yaw0, moved);

        // Nobody walks through a person: bunnies at foot height get shoved aside.
        foreach (var p in w.Players) if (p.Active && p.Pos.Y < Pos.Y + Height - .5f && p.Pos.Y > Pos.Y - 1)
        {
            var d = new Vector2(p.Pos.X - Pos.X, p.Pos.Z - Pos.Z); float dist = d.Length(), min = R + Player.R;
            if (dist < min)
            {
                var n = dist > .01f ? d / dist : new Vector2(MathF.Sin(Yaw), MathF.Cos(Yaw));
                var q = p.Pos + new Vector3(n.X, 0, n.Y) * (min - dist);
                if (!w.Level.Any(Physics.Body(q, Player.R, Player.H))) p.Pos = q;
            }
        }
    }

    /// <summary>Stride length grows with speed; the legs cycle by distance walked, so feet never skate.</summary>
    public float Reach01 => Math.Clamp((Speed - .3f) / 2.2f, 0, 1);
    public float Amp => .2f + .045f * MathF.Min(Speed, 7);
    void Animate(World w, float dt, float yaw0, float moved)
    {
        float k = 1 - MathF.Exp(-6 * dt);
        Turn += (World.Wrap(Yaw - yaw0) / MathF.Max(dt, 1e-4f) - Turn) * k;
        // Turning on the spot still takes little steps.
        float shuffle = MathF.Min(.45f, MathF.Abs(Turn) * .35f) * (1 - Reach01);
        Gait += (MathF.Max(Reach01, shuffle) - Gait) * k;
        float stepLen = 2 * Height * .41f * MathF.Sin(Amp) * .85f;
        float before = Phase;
        Phase += moved / stepLen * MathF.PI + MathF.Abs(Turn) * dt * 1.1f * (1 - Reach01);
        // Settle the feet together when stopping: drift to the nearest point where both legs are under the body.
        if (Gait < .15f) { float rest = MathF.Round(Phase / MathF.PI) * MathF.PI; Phase += (rest - Phase) * k; }
        if (MathF.Floor(Phase / MathF.PI) > MathF.Floor(before / MathF.PI) && Speed > .6f) w.Emit(Ev.Footfall, Pos); // a heel strike you can hear coming
        Busy += ((State == Mode.Pause && !Guard && Carrying == null ? 1 : 0) - Busy) * (1 - MathF.Exp(-4 * dt));
        Bend += ((State is Mode.Stoop or Mode.Mend ? 1 : 0) - Bend) * (1 - MathF.Exp(-7 * dt));
        Reaching += ((State == Mode.Place ? 1 : 0) - Reaching) * (1 - MathF.Exp(-7 * dt));
        Follow = MathF.Max(0, Follow - dt * 1.8f);
    }

    /// <summary>Every so often, look over the loot for anything lying out of place within sight.</summary>
    void Notice(World w, float dt)
    {
        scan -= dt; if (scan > 0) return; scan = .25f;
        known.RemoveWhere(l => !l.Astray); unreachable.RemoveWhere(l => !l.Astray);
        foreach (var l in w.Loots)
        {
            if (!l.Astray || known.Contains(l)) continue;
            var at = l.Pos + new Vector3(0, .3f, 0); var d = at - Eye; float dist = d.Length(); var flat = new Vector3(d.X, 0, d.Z);
            if (dist > Range) continue;
            if (flat.Length() > 3 && Vector3.Dot(Vector3.Normalize(flat), Fwd) < .45f) continue;
            if (w.Level.Sees(Eye, at)) known.Add(l);
        }
        // Empty spots on display. Something put back (by them) can be missed all over again if it goes a second time.
        missing.RemoveWhere(l => !l.Missing); var here = w.Level.RoomAt(Pos);
        List<Loot>? gaps = null;
        foreach (var l in w.Loots)
        {
            if (!l.Missing || missing.Contains(l) || l.Carrier == this) continue;
            var at = l.Home + new Vector3(0, .3f, 0); var d = at - Eye; float dist = d.Length(); var flat = new Vector3(d.X, 0, d.Z);
            // An empty spot is harder to notice than a person, except in the room they're in: they glance round that
            // whole room as they cross it, and standing still to look round (or searching) they take it all in too.
            bool sameRoom = here != null && here.Contains(l.Home);
            if (dist > (sameRoom ? 40 : Range * .8f)) continue; // the whole of their own room, however big
            float cone = sameRoom || State is Mode.Pause or Mode.Search ? -1.1f : .5f;
            if (flat.Length() > 3 && Vector3.Dot(Vector3.Normalize(flat), Fwd) < cone) continue;
            // Look at the gap itself, a little in front of it and just above it: shelves and the display's own edge
            // shouldn't hide an empty space, and display-case glass doesn't either.
            var toward = flat.Length() > .01f ? -flat / flat.Length() * .7f : Vector3.Zero;
            // A glance down at low shelves counts too, as if stooping a little to look in.
            var low = Pos + new Vector3(0, 4f, 0) + Fwd * .6f;
            bool Look(Vector3 e) => w.Level.Sees(e, at, true) || w.Level.Sees(e, at + toward, true) || w.Level.Sees(e, at + new Vector3(0, .8f, 0), true);
            if (Look(Eye) || (dist < Range * .5f && Look(low))) (gaps ??= new()).Add(l);
        }
        if (gaps == null) return;
        int before = Suspicion; foreach (var l in gaps) missing.Add(l);
        var spot = gaps[0].Home;
        string what = gaps.Count == 1 ? $"the {gaps[0].Def.Name} is" : $"{gaps.Count} things are";
        w.Emit(Ev.Missing, spot, $"The {Name} noticed {what} missing!");
        // Go and have a good look round where it was, unless busy with something more pressing.
        if (State is Mode.Patrol or Mode.Pause or Mode.Search or Mode.Fetch)
        {
            target = null; State = Mode.Investigate; Timer = 12; Go(w, spot); searchLong = true;
        }
        // Each third gap sets it off again, sending every vacuum to search the spot.
        if (Suspicion / AlarmAt > before / AlarmAt)
        {
            foreach (var v in w.Vacuums) v.Hear(w, spot);
            string again = Alarms > 1 ? " again" : "";
            w.Emit(Ev.Alarm, spot, Guard ? $"The guard raised the alarm{again}! The vacuums are on the hunt" : $"The {Name} sent the vacuums to search{again}!");
        }
    }
    bool searchLong;
    /// <summary>The nearest stray they know of and can reach: on the floor or a surface, not up on a high shelf.</summary>
    Loot? Pick(World w) => known.Where(l => l.Astray && !unreachable.Contains(l) && l.Pos.Y - w.Level.BaseAt(l.Pos.Y) < 6.5f).OrderBy(l => Vector3.DistanceSquared(l.Pos, Pos)).FirstOrDefault();
    void GiveUp() { if (target != null) unreachable.Add(target); target = null; State = Mode.Pause; Timer = .8f; }

    /// <summary>Put back what's in hand; else fetch the nearest known stray; else sweep on to the room checked least recently.</summary>
    void NextJob(World w)
    {
        if (Carrying != null)
        {
            State = Mode.Return; Go(w, w.Level.NearestFree(Carrying.Home, true));
            if (path.Count == 0) { State = Mode.Place; Timer = 1.1f; ReachHigh = Math.Clamp((Carrying.Home.Y - Pos.Y - 2) / 9, 0, 1); }
            return;
        }
        // A choked vacuum comes before tidying.
        if (Fixing?.Jammed == null) Fixing = w.Vacuums.Where(v => v.Jammed != null && !cantFix.Contains(v)).OrderBy(v => Vector3.DistanceSquared(v.Pos, Pos)).FirstOrDefault();
        if (Fixing != null) { StartFix(); return; }
        target = Pick(w);
        if (target != null) { State = Mode.Fetch; repath = 0; path.Clear(); at = 0; return; }
        var here = w.Level.RoomAt(Pos);
        var next = w.Level.Rooms.Where(r => r != here).DefaultIfEmpty(here ?? w.Level.Rooms[0])
            .OrderBy(r => (visited.TryGetValue(r!, out float v) ? v : -1000) + Vector3.Distance(r!.Centre, Pos) * .6f).First()!;
        State = Mode.Patrol; Go(w, Level.RandomPoint(w.Rng, next));
        if (path.Count == 0) { visited[next] = clock; State = Mode.Pause; Timer = 1; }
    }

    void Strike(World w)
    {
        Follow = 1;
        w.Emit(Ev.Swat, Pos + Fwd * 2);
        foreach (var p in w.Players)
        {
            if (!Hunts(w, p)) continue;
            var to = p.Pos - Pos; var flat = new Vector3(to.X, 0, to.Z); float d = flat.Length();
            if (d > Reach + .5f || p.Pos.Y - Pos.Y > 6.5f || p.Pos.Y - Pos.Y < -2 || (d > 1 && Vector3.Dot(flat / d, Fwd) < .25f)) continue;
            var k = d > .01f ? flat / d : Fwd;
            w.Hit(p, k * 12 + new Vector3(0, 7, 0), "the " + Name, Ev.Peck, 16);
        }
        Alert = 0;
    }
}

/// <summary>The house cat (the museum has one too). It makes its rounds of the whole grounds, garden and house alike,
/// strolling between them through the cat flap or under the loading-bay shutter, and always heading for whichever room
/// or patch of garden it checked longest ago. Spot a bunny and it crouches and stalks, then charges and pounces: a hit
/// sends you tumbling, knocks a couple of things loose and the yowl brings the vacuums and the people. Climbing out of
/// reach doesn't shake it off: it bounds up after you, chair to table to shelf, and pounces from there. Only somewhere
/// with nothing within a cat's leap (or too narrow for it to land on) leaves it sat underneath yowling, which brings
/// everyone else just the same.</summary>
public class Cat
{
    public enum Mode { Prowl, Sit, Search, Stalk, Chase, Pounce, Watch, Groom }
    /// <summary>Pos.Y is the height of whatever it's standing on: Base on the floor, more up on the furniture.</summary>
    public Mode State; public Vector3 Pos; public float Yaw, Alert, Timer;
    /// <summary>The height of the floor it's walking on: its storey's, or partway up the stairs.</summary>
    public float Base;
    /// <summary>Coat colour (0 ginger, 1 black, 2 grey, 3 cream), and eased animation state: walking speed, how much stride is in
    /// the legs, stride phase, turn rate, height of a sill or step underfoot, the current leap's progress, length and extra
    /// height, and how far down in a stalking crouch it is.</summary>
    public int Coat; public float Speed, Gait, Phase, Turn, Ground, Leap, LeapDur = .55f, Hop, Crouch;
    /// <summary>True while the leap in progress is a pounce at a bunny rather than a hop up or down.</summary>
    public bool Striking;
    List<Vector3> path = new(); int at; float repath, clock, yowl, think; Player? prey; Vector3 lastSeen, leapFrom, leapTo; bool struck;
    Mode after;
    readonly Dictionary<int, float> visited = new(); List<(string Name, float X0, float Z0, float X1, float Z1, float Y)>? zones;
    public int ZonesVisited => visited.Count; public int ZoneCount => zones?.Count ?? 0;
    /// <summary>Where it hasn't been yet tonight (for the self-test).</summary>
    public IEnumerable<string> Unvisited => zones == null ? Enumerable.Empty<string>() : zones.Where((z, i) => !visited.ContainsKey(i)).Select(z => $"{z.Name} ({z.X0:0},{z.Z0:0})-({z.X1:0},{z.Z1:0})");
    /// <summary>How many times it has gone between the house and the garden, and how often it has leapt onto furniture.</summary>
    public int Crossings, Climbs; bool wasInside, started;
    public const float Range = 16, R = .9f, Height = 2.1f, ReachUp = 4.2f, LeapUp = 6.5f, PounceRange = 4.4f;
    public Vector3 Fwd => new(MathF.Sin(Yaw), 0, MathF.Cos(Yaw));
    public Vector3 Eye => Pos + new Vector3(0, 1.8f + Ground, 0) + Fwd * 1.3f;
    public bool Bored => State == Mode.Groom;
    /// <summary>Up on the furniture rather than on the floor.</summary>
    public bool Up => Pos.Y - Base > .6f;

    bool Hunts(World w, Player p) => p.Active && p.Captured <= 0 && !w.InVent(p);
    static bool Humans(World w) => w.Humans.Count > 0;
    void Go(World w, Vector3 p) { path = w.Level.CatPath(Pos, p); at = path.Count > 1 ? 1 : 0; }

    public void Hear(World w, Vector3 p)
    {
        if (State is Mode.Chase or Mode.Pounce or Mode.Watch or Mode.Groom or Mode.Stalk) return;
        if (State is not Mode.Search) w.Emit(Ev.Lost, Pos, "?");
        State = Mode.Search; Timer = 9; if (Up) Down(w, Mode.Search); else Go(w, p);
    }

    int ZoneAt(Vector3 p) { if (zones != null) for (int i = 0; i < zones.Count; i++) { var z = zones[i]; if (p.X > z.X0 && p.X < z.X1 && p.Z > z.Z0 && p.Z < z.Z1 && p.Y > z.Y - 1 && p.Y < z.Y + Level.StoreyH - 1) return i; } return -1; }

    /// <summary>Off to the room or bit of garden it checked longest ago (never-visited ones first), nearer ones winning ties.</summary>
    void NextZone(World w)
    {
        if (Up) { Down(w, Mode.Prowl); return; }
        zones ??= w.Level.CatZones();
        // How far it is on foot: a room seen from the garden (or the garden from a room) is the walk round via the flap.
        var flap = new Vector3(w.Level.BackX, 0, -.5f); bool inside = w.Level.Inside(Pos);
        // Another storey is the walk to the stairs and up (or down) them as well.
        int here = w.Level.StoreyAt(Pos.Y);
        float Walk(Vector3 c) => (w.Level.Inside(c) == inside ? Vector3.Distance(c, Pos) : Vector3.Distance(Pos, flap) + Vector3.Distance(flap, c))
            + Math.Abs(w.Level.StoreyAt(c.Y) - here) * 30;
        var order = Enumerable.Range(0, zones.Count).OrderBy(i =>
        {
            var z = zones[i]; var c = new Vector3((z.X0 + z.X1) / 2, z.Y, (z.Z0 + z.Z1) / 2);
            return (visited.TryGetValue(i, out var t) ? t : -1000) + Walk(c) * .4f + w.Rng.NextSingle() * 8;
        }).ToList();
        foreach (int i in order)
        {
            if (i == ZoneAt(Pos) && zones.Count > 1) continue;
            var z = zones[i];
            for (int tries = 0; tries < 6; tries++)
            {
                var goal = w.Level.CatNearestFree(new(z.X0 + w.Rng.NextSingle() * (z.X1 - z.X0), z.Y, z.Z0 + w.Rng.NextSingle() * (z.Z1 - z.Z0)));
                Go(w, goal);
                if (path.Count > 0) { State = Mode.Prowl; return; }
            }
            visited[i] = clock; // nowhere it can get to there
        }
        State = Mode.Sit; Timer = 2;
    }

    // ---- furniture -----------------------------------------------------------------------
    static Box Body(Vector3 p) => new(p + new Vector3(-.45f, .05f, -.45f), p + new Vector3(.45f, 1.5f, .45f));
    /// <summary>Room to stand here: nothing in the way of its body, and something under its paws (or the floor).</summary>
    static bool Stands(World w, Vector3 p) => !w.Level.Any(Body(p)) && (p.Y - w.Level.BaseAt(p.Y) < .6f || w.Level.Any(new Box(p + new Vector3(-.3f, -.2f, -.3f), p + new Vector3(.3f, -.01f, .3f))));

    /// <summary>The best place to land within a leap: on top of some piece of furniture big enough for a cat, as close as
    /// possible to where it wants to be, in clear view, and (if <paramref name="closer"/>) actually nearer the bunny.</summary>
    Vector3? Perch(World w, Vector3 toward, float minY, float maxY, bool closer)
    {
        Vector3? best = null; float score = 1e9f, now = Vector3.Distance(Pos, toward);
        foreach (var s in w.Level.Solids)
        {
            var b = s.B; float top = b.Max.Y;
            if (top <= minY || top > maxY || b.Max.X - b.Min.X < 1f || b.Max.Z - b.Min.Z < 1f) continue;
            if (b.Max.X < Pos.X - 9 || b.Min.X > Pos.X + 9 || b.Max.Z < Pos.Z - 9 || b.Min.Z > Pos.Z + 9) continue;
            var c = new Vector3(Math.Clamp(toward.X, b.Min.X + .45f, b.Max.X - .45f), top, Math.Clamp(toward.Z, b.Min.Z + .45f, b.Max.Z - .45f));
            if (!Stands(w, c)) { c = new((b.Min.X + b.Max.X) / 2, top, (b.Min.Z + b.Max.Z) / 2); if (!Stands(w, c)) continue; }
            float far = Vector2.Distance(new(c.X, c.Z), new(Pos.X, Pos.Z)); if (far > 8.5f || far < .6f) continue;
            if (duds.Any(d => Vector3.Distance(d, c) < 1.5f)) continue;
            float d = Vector3.Distance(c, toward); if (closer && d > now - 1) continue;
            if (!Clear(w, c)) continue;
            float sc = d + far * .3f; if (sc < score) { score = sc; best = c; }
        }
        return best;
    }

    /// <summary>Room for a leap to <paramref name="to"/>: straight up to that height, then across. (Looking up from right
    /// under a shelf it can't see the top, but it knows it's there.)</summary>
    bool Clear(World w, Vector3 to)
    {
        var lift = new Vector3(Pos.X, MathF.Max(Pos.Y, to.Y) + 1.2f, Pos.Z);
        return w.Level.Sees(Pos + new Vector3(0, 1.2f, 0), lift) && w.Level.Sees(lift, to + new Vector3(0, .7f, 0));
    }
    /// <summary>Nothing overhead (not tucked under a table or a chair seat), so there's room to leap up.</summary>
    bool Open(World w) => OpenAt(w, Pos);
    static bool OpenAt(World w, Vector3 q) => w.Level.Sees(q + new Vector3(0, 1.2f, 0), q + new Vector3(0, 7.5f, 0));
    /// <summary>The nearest floor spot near <paramref name="near"/> with clear air above it, to sit and yowl from or leap from.</summary>
    Vector3? OpenSpot(World w, Vector3 near)
    {
        for (float r = 0; r <= 4; r += 1)
            for (int a = 0; a < (r == 0 ? 1 : 8); a++)
            {
                var q = w.Level.CatNearestFree(new Vector3(near.X + MathF.Sin(a * .785f) * r, Base, near.Z + MathF.Cos(a * .785f) * r));
                if (OpenAt(w, q)) return q;
            }
        return null;
    }
    /// <summary>Perches it tried that led nowhere this chase, so it doesn't hop on and off the same chair.</summary>
    readonly List<Vector3> duds = new(); Vector3? openGoal;
    /// <summary>Set it on a bunny it knows is there (as if it had just watched you climb).</summary>
    public void Notice(Player p) { prey = p; lastSeen = p.Pos; Alert = 1; State = Mode.Chase; Timer = 3; repath = 0; think = 0; duds.Clear(); openGoal = null; }

    /// <summary>A leap from where it is to <paramref name="to"/>: a hop up or down, or (striking) a pounce.</summary>
    void Jump(World w, Vector3 to, bool strike, Mode then)
    {
        leapFrom = Pos; leapTo = to; Leap = 0; struck = false; Striking = strike; after = then; State = Mode.Pounce;
        float dist = Vector3.Distance(Pos, to); LeapDur = Math.Clamp(.32f + dist * .055f, .4f, .8f);
        Hop = MathF.Max(strike ? 1.1f : .7f, MathF.Max(0, to.Y - Pos.Y) * .35f + .8f);
        if (to.Y > Pos.Y + .5f) Climbs++;
        if (strike) w.Emit(Ev.Swat, Pos);
    }
    /// <summary>Back down to the floor, as near as it can land.</summary>
    void Down(World w, Mode then)
    {
        var f = w.Level.CatNearestFree(new Vector3(Pos.X, Base, Pos.Z) + Fwd * 1.5f);
        Jump(w, f, false, then);
    }
    /// <summary>Where to land a pounce on someone: on whatever they're standing on, or the floor.</summary>
    Vector3 Landing(World w, Player p)
    {
        var aim = p.Pos + new Vector3(p.Vel.X, 0, p.Vel.Z) * .25f;
        float pb = w.Level.BaseAt(p.Pos.Y);
        if (p.Pos.Y - pb < .6f && w.Level.FlightAt(p.Pos) == null) return w.Level.CatNearestFree(new(aim.X, pb, aim.Z));
        var on = new Vector3(aim.X, p.Pos.Y, aim.Z);
        if (Stands(w, on)) return on;
        var here = new Vector3(p.Pos.X, p.Pos.Y, p.Pos.Z); if (Stands(w, here)) return here;
        return Perch(w, p.Pos, p.Pos.Y - 1.5f, p.Pos.Y + .5f, false) ?? here; // somewhere beside them; failing that, a scramble
    }

    /// <summary>What to do about a bunny it's after: pounce if it can, otherwise get closer (along the floor, along the
    /// furniture it's on, or with a leap up or down), and sit and yowl if there's no way at all.</summary>
    void Hunt(World w, float dt, ref float speed)
    {
        if (prey == null) return;
        var to = prey.Pos - Pos; float flat = new Vector2(to.X, to.Z).Length(), rise = prey.Pos.Y - Pos.Y;
        bool view = w.Level.Sees(Eye, prey.Centre) || Clear(w, prey.Pos);
        // Hiding under a chair or sofa: it can't get a paw in, so it sits outside and yowls for the maid or guard.
        if (prey.Tucked && !Up && flat < 3.5f) { State = Mode.Watch; Timer = 12; yowl = 0; openGoal = null; return; }
        if (view && !prey.Tucked && rise < ReachUp && rise > -8 && flat < PounceRange + MathF.Max(0, -rise) * .3f) { Jump(w, Landing(w, prey), true, Mode.Chase); return; }
        think -= dt;
        if (Up)
        {
            // Pad along the top towards them if it's one surface; else leap on (or back down) when it's time to decide.
            if (MathF.Abs(rise) < .8f && flat > .5f)
            {
                var step = Pos + new Vector3(to.X, 0, to.Z) / flat * MathF.Min(flat, 3.2f * dt);
                Yaw = World.TurnTo(Yaw, MathF.Atan2(to.X, to.Z), 7 * dt);
                if (Stands(w, step)) { Speed += (3.2f - Speed) * (1 - MathF.Exp(-6 * dt)); Pos = step; return; }
            }
            if (think > 0) return; think = .3f;
            if (rise > .8f && Perch(w, prey.Pos, Pos.Y + .3f, Pos.Y + LeapUp, true) is Vector3 up) { Jump(w, up, false, Mode.Chase); return; }
            if (rise < -.8f || flat > 9)
            {
                if (prey.Pos.Y - w.Level.BaseAt(prey.Pos.Y) > .6f && Perch(w, prey.Pos, prey.Pos.Y - 1.5f, Pos.Y - .3f, true) is Vector3 lower) { Jump(w, lower, false, Mode.Chase); return; }
                Down(w, Mode.Chase); return;
            }
            if (rise > .8f)
            {
                // As high as it can get from here. Right underneath with clear air above, it sits and yowls; otherwise
                // it gets down and tries again from somewhere better.
                if (flat < 2.2f && Open(w)) { State = Mode.Watch; Timer = 12; yowl = 0; } else { duds.Add(Pos); Down(w, Mode.Chase); }
            }
            return;
        }
        // On the floor: run there, and once underneath something they've climbed, go up after them.
        // (Upstairs or down, it just takes the stairs.)
        bool sameFloor = w.Level.StoreyAt(prey.Pos.Y) == w.Level.StoreyAt(Pos.Y) && w.Level.FlightAt(prey.Pos) == null && w.Level.FlightAt(Pos) == null;
        if (sameFloor && rise >= ReachUp - .5f && flat < 9 && think <= 0)
        {
            think = .3f;
            if (Perch(w, prey.Pos, Base + .6f, Base + LeapUp, true) is Vector3 up) { Jump(w, up, false, Mode.Chase); return; }
            if (flat < 3.5f)
            {
                if (Open(w)) { State = Mode.Watch; Timer = 12; yowl = 0; openGoal = null; return; }
                openGoal ??= OpenSpot(w, prey.Pos);
                if (openGoal == null) { State = Mode.Watch; Timer = 12; yowl = 0; return; }   // nowhere better: yowl from here
            }
        }
        speed = w.Pace(7.35f, .16f, 8.7f); repath -= dt;
        if (openGoal is Vector3 og && Vector2.Distance(new(og.X, og.Z), new(Pos.X, Pos.Z)) < .5f) openGoal = null;
        if (repath <= 0) { repath = .35f; Go(w, openGoal ?? lastSeen); }
    }

    public void Update(World w, float dt)
    {
        clock += dt; float yaw0 = Yaw, moved = 0; var pos0 = Pos;
        zones ??= w.Level.CatZones();
        if (!started) { started = true; wasInside = w.Level.Inside(Pos); }
        int zi = ZoneAt(Pos); if (zi >= 0 && !Up) visited[zi] = clock;
        bool inside = w.Level.Inside(Pos); if (inside != wasInside) { Crossings++; wasInside = inside; }
        yowl -= dt;

        // Sight: a wide, sharp night-time view. Bored after a catch, it takes no notice for a while.
        Player? seen = null; float best = 1e9f;
        if (State is not (Mode.Pounce or Mode.Groom))
            foreach (var p in w.Players) if (Hunts(w, p))
            {
                var d = p.Centre - Eye; float dist = d.Length(); var flat = new Vector3(d.X, 0, d.Z);
                if (dist > Range) continue;
                float cos = flat.Length() < .01f ? 1 : Vector3.Dot(Vector3.Normalize(flat), Fwd);
                if (cos < .35f && flat.Length() > 2.5f) continue;
                if (!w.Level.Sees(Eye, p.Centre)) continue;
                if (dist < best) { best = dist; seen = p; }
            }
        if (seen != null)
        {
            float moving = new Vector2(seen.Vel.X, seen.Vel.Z).Length() > 1 ? 1.25f : .8f; // cats spot movement
            float rate = (seen.Creeping ? .45f : 1f) * moving * (1.5f - best / Range) * w.Sharp;
            Alert = MathF.Min(1, Alert + rate * dt); lastSeen = seen.Pos; prey = seen;
            if (State is Mode.Prowl or Mode.Sit or Mode.Search && Alert > .3f) { State = Mode.Stalk; repath = 0; w.Emit(Ev.Lost, Pos, "?"); }
            if (State == Mode.Stalk && (Alert >= 1 || (Alert > .7f && best < 5)))
            { State = Mode.Chase; repath = 0; Timer = 3; w.Emit(Ev.Meow, Pos, Humans(w) ? $"The cat's spotted you! The {w.Humans[0].Name} heard it" : "The cat's spotted you!"); w.Meow(Pos); }
            if (State is Mode.Chase or Mode.Watch) Timer = State == Mode.Watch ? MathF.Max(Timer, 1) : 3;
        }
        else if (prey != null && State is Mode.Chase or Mode.Watch && Hunts(w, prey) && new Vector2(prey.Pos.X - Pos.X, prey.Pos.Z - Pos.Z).Length() < 7)
        {   // Out of sight on top of something close by: it knows perfectly well where you went.
            lastSeen = prey.Pos; if (State == Mode.Chase) Timer = MathF.Max(Timer, 1.5f);
        }
        else if (State is not (Mode.Pounce or Mode.Watch)) Alert = MathF.Max(0, Alert - dt * (State == Mode.Chase ? .12f : .25f));

        float speed = 4.1f; // a brisk trot: it has a lot of ground to cover
        switch (State)
        {
            case Mode.Prowl:
                if (at >= path.Count) { State = Mode.Sit; Timer = 1f + w.Rng.NextSingle() * 1.8f; }
                break;
            case Mode.Sit:
                Timer -= dt; Yaw += dt * MathF.Sin(clock * .9f) * .6f;
                if (Timer <= 0) NextZone(w);
                break;
            case Mode.Search:
                speed = 4.6f; Timer -= dt;
                if (Up) { Down(w, Mode.Search); break; }
                if (at >= path.Count) { State = Mode.Sit; Timer = 2.5f; }
                else if (Timer < 0) NextZone(w);
                break;
            case Mode.Stalk:
                // Belly low, creeping in: the moment to back off or get up high.
                speed = 1.7f; repath -= dt;
                if (Up) { State = Mode.Chase; Timer = 3; break; }
                if (repath <= 0) { repath = .5f; Go(w, lastSeen); }
                if (Alert < .15f) { State = Mode.Search; Timer = 4; Go(w, lastSeen); }
                break;
            case Mode.Chase:
                Timer -= dt;
                if (Timer <= 0 || prey == null || !Hunts(w, prey)) { State = Mode.Search; Timer = 4; Alert = .3f; w.Emit(Ev.Lost, Pos, "?"); if (!Up) Go(w, lastSeen); break; }
                Hunt(w, dt, ref speed);
                break;
            case Mode.Watch:
                // Sat as high as it can get, staring up and yowling. The racket brings everyone running.
                Timer -= dt; think -= dt;
                if (prey == null || !Hunts(w, prey)) { State = Mode.Search; Timer = 3; break; }
                {
                    var tp = prey.Pos - Pos; Yaw = World.TurnTo(Yaw, MathF.Atan2(tp.X, tp.Z), 4 * dt);
                    float flat = new Vector2(tp.X, tp.Z).Length();
                    bool reach = prey.Pos.Y - Pos.Y < ReachUp && flat < PounceRange && !prey.Tucked;
                    bool route = think <= 0 && Perch(w, prey.Pos, Pos.Y + .3f, Pos.Y + LeapUp, true) != null;
                    if (think <= 0) think = 1;
                    if (reach || route || flat > 7) { State = Mode.Chase; Timer = 3; repath = 0; think = 0; break; }
                }
                if (yowl <= 0) { yowl = 2.6f; w.Emit(Ev.Meow, Pos, Timer > 11 ? (Humans(w) ? $"The cat's yowling at you! The {w.Humans[0].Name}'s coming" : "The cat's yowling at you!") : ""); w.Meow(Pos); }
                if (Timer <= 0) { State = Mode.Groom; Timer = 5; Alert = 0; }
                break;
            case Mode.Pounce:
            {
                Leap += dt; float t = MathF.Min(1, Leap / LeapDur);
                Pos = Vector3.Lerp(leapFrom, leapTo, t) + new Vector3(0, 4 * t * (1 - t) * Hop, 0);
                var dir = leapTo - leapFrom; if (dir.X * dir.X + dir.Z * dir.Z > .01f) Yaw = World.TurnTo(Yaw, MathF.Atan2(dir.X, dir.Z), 10 * dt);
                if (Striking && !struck && t > .4f)
                    foreach (var p in w.Players) if (Hunts(w, p))
                    {
                        var off = p.Pos - Pos; float fd = new Vector2(off.X, off.Z).Length();
                        if (fd > 1.8f || MathF.Abs(p.Pos.Y - Pos.Y - .3f) > 1.7f) continue;
                        var kb = fd > .01f ? new Vector3(off.X, 0, off.Z) / fd : Fwd;
                        if (w.Hit(p, kb * 11 + new Vector3(0, 6.5f, 0), "the cat", Ev.Pounce, 0)) { struck = true; w.Meow(Pos); } // a pleased meow fetches the maid or guard
                    }
                if (t >= 1)
                {
                    Pos = leapTo;
                    // Nothing to land on after all (it moved, or was too narrow): it drops to whatever's below.
                    if (!Stands(w, Pos))
                    {
                        float fb = w.Level.BaseAt(Pos.Y);
                        var below = Perch(w, Pos, fb + .6f, Pos.Y - .2f, false);
                        if (below is Vector3 b && Vector2.Distance(new(b.X, b.Z), new(Pos.X, Pos.Z)) < 2) Pos = b;
                        else Pos = w.Level.CatNearestFree(Pos);
                    }
                    // Landed on the stairs, it walks on from there; anywhere else, its floor is its storey's.
                    Base = w.Level.FlightAt(Pos) != null ? Pos.Y : w.Level.BaseAt(Pos.Y);
                    if (!Up) Pos.Y = Base;
                    think = .15f; path.Clear(); at = 0;
                    // Pleased with itself after a catch, it sits down for a wash; a miss and it carries on after you.
                    if (struck) { State = Mode.Groom; Timer = 7; Alert = 0; }
                    else if (after == Mode.Chase && prey != null && Hunts(w, prey)) { State = Mode.Chase; Timer = 3; repath = 0; }
                    else if (after == Mode.Prowl) { State = Mode.Sit; Timer = .3f; }
                    else { State = Mode.Search; Timer = 3; Alert = MathF.Max(Alert, .3f); if (!Up) Go(w, lastSeen); }
                }
                break;
            }
            case Mode.Groom:
                Timer -= dt; if (Timer <= 0) NextZone(w);
                break;
        }
        if (w.Overdrive) speed *= 1.1f;

        bool going = false;
        if (!Up && at < path.Count && State is Mode.Prowl or Mode.Search or Mode.Stalk or Mode.Chase)
        {
            var goal = path[at];
            var to = new Vector3(goal.X - Pos.X, 0, goal.Z - Pos.Z); float d = to.Length();
            if (d < (at < path.Count - 1 ? 1.2f : .4f)) at++;
            else
            {
                float want = MathF.Atan2(to.X, to.Z), diff = World.Wrap(want - Yaw), rate = (State == Mode.Chase ? 7f : 4f) * dt;
                Yaw += Math.Clamp(diff * (1 - MathF.Exp(-9 * dt)), -rate, rate);
                float align = MathF.Max(0, MathF.Cos(World.Wrap(want - Yaw)));
                Speed += (speed * align * align - Speed) * (1 - MathF.Exp(-5 * dt)); going = true;
                moved = MathF.Min(d, Speed * dt); Pos += to / d * moved;
                Pos.Y += (goal.Y - Pos.Y) * MathF.Min(1, moved / d); Base = Pos.Y; // up or down the stairs
            }
        }
        if (Up && State == Mode.Chase) { moved = new Vector2(Pos.X - pos0.X, Pos.Z - pos0.Z).Length(); going = moved > 0; }
        if (!going && State != Mode.Pounce) Speed += (0 - Speed) * (1 - MathF.Exp(-8 * dt));
        if (State == Mode.Pounce) moved = 0;

        // On the floor it hops up onto sills and steps (the cat flap's sill, the back step) rather than wading through them.
        float gy = 0;
        if (!Up && State != Mode.Pounce && w.Level.FlightAt(Pos) == null)
        {
            var under = w.Level.Hit(new Box(Pos + new Vector3(-.35f, 0, -.35f), Pos + new Vector3(.35f, .6f, .35f)));
            gy = under != null && under.B.Max.Y < Pos.Y + .6f ? MathF.Max(0, under.B.Max.Y - Pos.Y) : 0;
        }
        Ground += (gy - Ground) * (1 - MathF.Exp(-14 * dt));

        // Animation: stride by distance, eased crouch for stalking.
        float k = 1 - MathF.Exp(-6 * dt);
        Turn += (World.Wrap(Yaw - yaw0) / MathF.Max(dt, 1e-4f) - Turn) * k;
        Gait += (Math.Clamp(Speed / 2.5f, 0, 1) - Gait) * k;
        float stepLen = 1.1f + Speed * .12f;
        Phase += moved / stepLen * MathF.PI + MathF.Abs(Turn) * dt * .8f * (1 - Gait);
        Crouch += ((State is Mode.Stalk ? 1 : 0) - Crouch) * (1 - MathF.Exp(-5 * dt));

        // A bunny at the cat's feet (on the floor or up on the same piece of furniture) gets nudged aside.
        if (State != Mode.Pounce)
            foreach (var p in w.Players) if (p.Active && p.Pos.Y > Pos.Y - .5f && p.Pos.Y < Pos.Y + Height + Ground)
            {
                var d = new Vector2(p.Pos.X - Pos.X, p.Pos.Z - Pos.Z); float dist = d.Length(), min = R + Player.R;
                if (dist < min)
                {
                    var n = dist > .01f ? d / dist : new Vector2(Fwd.X, Fwd.Z);
                    var q = p.Pos + new Vector3(n.X, 0, n.Y) * (min - dist);
                    if (!w.Level.Any(Physics.Body(q, Player.R, Player.H))) p.Pos = q;
                }
            }
    }
}

public class World
{
    public const float NightLength = 420;
    public readonly Level Level; public readonly int Night; public readonly Random Rng;
    public readonly List<Player> Players = new(); public readonly List<Loot> Loots = new();
    public readonly List<Vacuum> Vacuums = new(); public readonly List<Duster> Dusters = new(); public readonly List<Human> Humans = new(); public readonly List<Cat> Cats = new();
    public readonly List<Event> Events = new();
    public float Time = NightLength; public int Banked, Quota, Total, Lives; public LootDef Wanted;
    public bool Overdrive => Time < 60; public bool Won, Lost;
    /// <summary>The vent's location stays off the HUD until someone has walked into its room or spotted it.</summary>
    public bool VentFound; public string EndText = ""; public float LeaveHold;

    /// <summary>How much loot is put out: a solo share per player (so two players get twice a solo night's worth, four
    /// get four times), capped by how many display spots the level has.</summary>
    public static int LootFor(int night, int players) => (17 + night * 2) * Math.Clamp(players, 1, MaxPlayers);
    public const int MaxPlayers = 4;

    // ---- The nightly ramp: every night is a notch harder than the last, with no ceiling until the caps below. ----
    /// <summary>How far into the run tonight is: 0 on night 1, one more each night after. Every per-night ramp reads it.</summary>
    public float Heat => Night - 1;
    /// <summary>How much quicker the vacuums, people and cats notice a bunny than on night 1: +8% a night, up to 2.2x (night 16).</summary>
    public float Sharp => MathF.Min(2.2f, 1 + .08f * Heat);
    /// <summary>A pursuer's speed: its night-1 speed plus a little more each night, capped so a sprinting bunny (9) can always pull away.</summary>
    public float Pace(float night1, float perNight, float cap) => MathF.Min(cap, night1 + perNight * Heat);
    /// <summary>Vacuums on patrol: 2 on nights 1-2, one more every two nights, up to 6 from night 9 (the museum adds one).</summary>
    public static int VacuumsFor(int night) => Math.Min(6, 2 + (night - 1) / 2);
    /// <summary>Feather-duster drones: none on night 1, then 1, one more every two nights, up to 6 from night 11.</summary>
    public static int DustersFor(int night) => night <= 1 ? 0 : Math.Min(6, 1 + (night - 1) / 2);
    /// <summary>The share of tonight's loot you must stash: 28% on night 1, +4.5% a night, up to 72% (night 11).</summary>
    public static float QuotaShare(int night) => MathF.Min(.72f, .28f + .045f * (night - 1));
    /// <summary>A one-line rundown of a night's security, for the heist screen.</summary>
    public static string Brief(int night, bool museum) => Brief(night, museum ? Site.Museum : Site.House);
    /// <summary>Extra security on top of a house night's: the museum has one more vacuum and at least three dusters, Santa's
    /// workshop at least two dusters (the elves keep a few flying).</summary>
    public static (int vacuums, int dusters) Security(int night, Site site) => site switch
    {
        Site.Museum => (VacuumsFor(night) + 1, Math.Max(DustersFor(night) + 1, 3)),
        Site.Workshop => (VacuumsFor(night), Math.Max(DustersFor(night) + 1, 2)),
        _ => (VacuumsFor(night), DustersFor(night)),
    };
    public static string Brief(int night, Site site)
    {
        var (v, d) = Security(night, site);
        int sharp = (int)MathF.Round((MathF.Min(2.2f, 1 + .08f * (night - 1)) - 1) * 100);
        string drones = d == 0 ? "no drones" : d == 1 ? "1 drone" : $"{d} drones";
        return $"Security: {v} vacuums, {drones}{(sharp > 0 ? $", eyes {sharp}% sharper" : "")}. Stash {(int)MathF.Round(QuotaShare(night) * 100)}% of the loot.";
    }
    /// <summary>Cats on the prowl: one on a solo night; in a party, one per two players (rounded down), so 2 or 3 get one and 4 get two.</summary>
    public static int CatsFor(int players) => players <= 1 ? 1 : Math.Clamp(players, 1, MaxPlayers) / 2;
    /// <summary>Display spots actually available (for the self-test).</summary>
    public int SpotCount => Level.Spots.Count;

    /// <param name="up">Everyone's upgrades, unless <paramref name="kits"/> gives each player their own.</param>
    /// <param name="kits">One set of upgrades per player (in player order): online, and in split-screen, each bunny buys its own.</param>
    public World(int seed, int night, int players, Upgrades up, bool museum = false, IReadOnlyList<Upgrades>? kits = null)
        : this(seed, night, players, up, museum ? Site.Museum : Site.House, kits) { }
    public World(int seed, int night, int players, Upgrades up, Site site, IReadOnlyList<Upgrades>? kits = null)
    {
        Night = night; Rng = new Random(seed ^ 0x5bd1); Level = new Level(seed, night, site);
        Upgrades Kit(int i) => kits != null && i < kits.Count ? kits[i] : up;
        // The lives are shared: 3, one more for each extra player, and one for every level of Spare Lint anyone has bought.
        Lives = 3 + (players - 1) + Enumerable.Range(0, players).Sum(i => Kit(i).Levels[4]);
        // Everyone starts out in the front garden and has to break in.
        for (int i = 0; i < players; i++) { var p = new Player { Id = i, Pos = Level.Start + new Vector3(i * .9f - .4f, 0, 0), Facing = MathF.PI }; Kit(i).Apply(p); Players.Add(p); }

        // Better loot sits higher up (off the floor of whichever storey it's on).
        var spots = Level.Spots.OrderBy(s => Level.Above(s) + Rng.NextSingle() * 4).ToList();
        int count = Math.Min(spots.Count, LootFor(night, players));
        // The vault holds a handful of treasures (5, one more per player, unless the level is short of spots), and those always
        // stay when the other spots are thinned out.
        var vault = Level.Vault;
        if (vault != null)
        {
            var inVault = spots.Where(s => vault.Contains(s)).ToList();
            while (inVault.Count > 5 + players && spots.Count > count) { var s = inVault[Rng.Next(inVault.Count)]; inVault.Remove(s); spots.Remove(s); }
        }
        while (spots.Count > count)
        {
            int k = Rng.Next(spots.Count);
            if (vault != null && vault.Contains(spots[k]) && spots.Any(s => !vault.Contains(s))) continue;
            spots.RemoveAt(k);
        }
        var cat = Level.Site switch { Site.Museum => Catalogue.Museum, Site.Workshop => Catalogue.Workshop, _ => Catalogue.All };
        for (int i = 0; i < spots.Count; i++)
        {
            int t = Math.Clamp((int)((i + .5f) / spots.Count * cat.Length + Rng.NextSingle() * 3 - 1.5f), 0, cat.Length - 1);
            var def = vault != null && vault.Contains(spots[i]) ? Catalogue.Vault[Rng.Next(Catalogue.Vault.Length)] : cat[t];
            Loots.Add(new Loot { Def = def, Pos = spots[i], Home = spots[i], Spin = Rng.NextSingle() * 6.28f });
        }
        Wanted = Loots[Rng.Next(Loots.Count / 2, Loots.Count)].Def;
        Total = Loots.Sum(l => l.Value(Wanted));
        Quota = (int)(Total * QuotaShare(night)) / 5 * 5;

        // Roughly one vacuum per 20-25 cells of floor; their docks spread over different rooms.
        // The museum has tighter security: an extra vacuum and at least three dusters on patrol.
        var (vacs, dusters) = Security(night, Level.Site);
        // Vacuums don't do stairs, so every storey gets its own: the first docks on the ground floor, the rest take turns
        // round the storeys (ground floor first), spread over different rooms on each.
        var floors = new List<Level.Storey> { Level.Main }; floors.AddRange(Level.Storeys.Where(s => s != Level.Main));
        vacs = Math.Max(vacs, floors.Count);
        var spreads = floors.Select(s =>
        {
            var l = s.Rooms.Where(r => r != Level.VentRoom && r != Level.EntryRoom).OrderBy(_ => Rng.Next()).ToList();
            return l.Count > 0 ? l : s.Rooms.ToList();
        }).ToList();
        for (int i = 0; i < vacs; i++)
        {
            int fi = i % floors.Count; var spread = spreads[fi]; var s = floors[fi];
            var pos = i == 0 ? Level.Dock : Level.NearestFree(Level.RandomPoint(Rng, spread[(i / floors.Count) % spread.Count]), false, s.Index);
            Vacuums.Add(new Vacuum { Pos = pos, Floor = s.Index, Yaw = -MathF.PI / 2 });
        }
        var rooms = Level.Rooms.OrderBy(_ => Rng.Next()).ToList();

        for (int i = 0; i < dusters; i++)
        {
            var room = rooms[i % rooms.Count]; var p = room.Centre + new Vector3(0, 11, 0);
            Dusters.Add(new Duster { Pos = p, Goal = p, Room = room });
        }
        // One person on night duty, starting in the room furthest from the way in.
        var post = Level.Rooms.OrderByDescending(r => Vector3.Distance(r.Centre, Level.Start)).First();
        var at = Level.NearestFree(post.Centre, true);
        Humans.Add(new Human { Pos = at, Guard = Level.Museum, Elf = Level.Workshop, Yaw = Rng.NextSingle() * 6.28f, State = Human.Mode.Pause, Timer = 3 });
        // And the cats (one solo, one per two players in a party), each starting indoors or out (well away from the
        // bunnies and from each other), wherever it happened to be napping. With two, one starts in and one out.
        var zones = Level.CatZones(); bool indoors = Rng.Next(2) == 0; var taken = new HashSet<int>(); int coat0 = -1;
        for (int k = 0; k < CatsFor(players); k++, indoors = !indoors)
        {
            var pool = Enumerable.Range(0, zones.Count).Where(i => (i < Level.Rooms.Count) == indoors && !taken.Contains(i)).ToList();
            if (pool.Count == 0) pool = Enumerable.Range(0, zones.Count).Where(i => !taken.Contains(i)).ToList(); if (pool.Count == 0) pool = Enumerable.Range(0, zones.Count).ToList();
            int li = pool.OrderByDescending(i => Vector3.Distance(new((zones[i].X0 + zones[i].X1) / 2, 0, (zones[i].Z0 + zones[i].Z1) / 2), Level.Start)).Take(3).OrderBy(_ => Rng.Next()).First();
            taken.Add(li); var lair = zones[li];
            var nap = Level.CatNearestFree(new((lair.X0 + lair.X1) / 2, lair.Y, (lair.Z0 + lair.Z1) / 2));
            int coat = k == 0 ? (coat0 = Rng.Next(4)) : (coat0 + k * 2) % 4;   // a different coat, so you can tell them apart
            Cats.Add(new Cat { Pos = nap, Base = nap.Y, Coat = coat, Yaw = Rng.NextSingle() * 6.28f, State = Cat.Mode.Sit, Timer = 3 + Rng.NextSingle() * 3 });
        }
    }

    public static float Wrap(float a) => MathF.IEEERemainder(a, MathF.Tau);
    public static float TurnTo(float a, float b, float max) => a + Math.Clamp(Wrap(b - a), -max, max);
    public void Emit(Ev k, Vector3 p, string t = "", int pl = -1) => Events.Add(new Event(k, p, t, pl));
    public bool InVent(Player p) => p.Pos.Y < 1.6f && p.Pos.Y > -.5f && MathF.Abs(p.Pos.X - Level.Vent.X) < 1.9f && MathF.Abs(p.Pos.Z - Level.Vent.Z) < 1.7f;
    /// <summary>A sound that carries <paramref name="radius"/>. With <paramref name="vacuums"/> off, only the people and the cat
    /// react: the vacuums are only ever called in by a person (or by hearing you themselves).</summary>
    public void Noise(Vector3 p, float radius, bool vacuums = true)
    {
        if (vacuums) foreach (var v in Vacuums) if (Vector2.Distance(new(v.Pos.X, v.Pos.Z), new(p.X, p.Z)) < radius) v.Hear(this, p);
        // People hear a little less far than the vacuum's microphones, and only once you're indoors.
        // (A floor or two between deadens it: only the storey it's on, give or take the stairs.)
        if (Level.Inside(p)) foreach (var h in Humans) if (MathF.Abs(h.Pos.Y - p.Y) < 10 && Vector2.Distance(new(h.Pos.X, h.Pos.Z), new(p.X, p.Z)) < radius * .8f) h.Hear(this, p);
        // The cat's ears work indoors and out.
        foreach (var c in Cats) if (MathF.Abs(c.Pos.Y - p.Y) < 10 && Vector2.Distance(new(c.Pos.X, c.Pos.Z), new(p.X, p.Z)) < radius * .9f) c.Hear(this, p);
    }

    /// <summary>The cat meowing: whoever's on duty hears it from anywhere in the house and comes to see what it's found
    /// (to the nearest spot indoors if the cat's out in the garden). It doesn't bring the vacuums; only a person does that.</summary>
    public void Meow(Vector3 p)
    {
        var lv = Level;
        foreach (var h in Humans)
            h.Hear(this, lv.NearestFree(new Vector3(Math.Clamp(p.X, 1.5f, lv.W - 1.5f), p.Y, Math.Clamp(p.Z, 1.5f, lv.HouseD - 1.5f)), true));
    }

    public void Scatter(Player p, int n)
    {
        for (int i = 0; i < n && p.Held.Count > 0; i++)
        {
            var l = p.Held[^1]; p.Held.RemoveAt(p.Held.Count - 1); l.Holder = null; l.Pos = p.Pos + new Vector3(0, .6f, 0);
            float a = Rng.NextSingle() * 6.28f; l.Vel = new(MathF.Sin(a) * 4, 6, MathF.Cos(a) * 4);
        }
    }
    /// <summary>A hit from anything but a vacuum. Carrying anything, you're knocked flying and drop the lot (with a moment's
    /// grace before another hit counts); carrying nothing, it costs a life.</summary>
    public bool Hit(Player p, Vector3 knock, string who, Ev kind, float noise, bool callsVacuums = true)
    {
        void Racket() { if (noise > 0) Noise(p.Pos, noise, callsVacuums); }
        if (p.Captured > 0 || p.Shaken > 0 || p.Tucked) return false; // under a chair or sofa, nothing can get at you
        if (p.Held.Count == 0) { Emit(kind, p.Pos, "", p.Id); Capture(p, $"Caught empty-handed by {who}!"); Racket(); return true; }
        p.Vel = knock; p.Grounded = false; p.Riding = null; p.Climbing = false; p.Shaken = 1.5f;
        int n = p.Held.Count; Scatter(p, n);
        Emit(kind, p.Pos, $"Hit by {who}! You dropped everything. The next hit costs a life", p.Id); Racket();
        return true;
    }
    public void Capture(Player p, Vacuum v)
    {
        v.State = Vacuum.Mode.Search; v.Timer = 2.6f; v.Alert = 0; v.NoSuck = 4; Capture(p, "Hoovered up!");
    }
    public void Capture(Player p, string text)
    {
        Scatter(p, 99); p.Captured = 2.2f; p.Riding = null; Lives--; p.CaughtBy = text;
        Emit(Ev.Captured, p.Pos, text, p.Id);
    }

    public void Update(PlayerInput[] inputs, float dt)
    {
        if (Won || Lost) return;
        float t0 = Time; Time -= dt; if (t0 > 60 && Time <= 60) Emit(Ev.Minute, default, "One minute to opening! The vacuum speeds up");
        foreach (var v in Vacuums) v.Update(this, dt);
        foreach (var d in Dusters) d.Update(this, dt);
        foreach (var h in Humans) h.Update(this, dt);
        foreach (var c in Cats) c.Update(this, dt);
        for (int i = 0; i < Players.Count; i++) Players[i].Update(this, inputs[i], dt);
        foreach (var p in Players) if (!p.Inside && p.Active && Level.Inside(p.Pos))
        {
            p.Inside = true; Emit(Ev.BreakIn, p.Pos, $"You're in! The buyer wants the {Wanted.Name} (double pay). Find the floor vent", p.Id);
        }
        if (!VentFound) foreach (var p in Players)
        {
            if (!p.Active || !p.Inside) continue;
            var vent = Level.Vent + new Vector3(0, .4f, 0);
            if (Level.VentRoom.Contains(p.Pos) || (Vector3.Distance(p.Centre, vent) < 15 && Level.Sees(p.Centre, vent)))
            {
                VentFound = true; Emit(Ev.VentFound, Level.Vent, "Found the floor vent! It's marked for everyone now"); break;
            }
        }

        foreach (var l in Loots)
        {
            if (l.Resting || !l.Loose) continue;
            l.Vel.Y -= 22 * dt; float hit = l.Vel.Length(); var vy = l.Vel.Y;
            var f = Physics.Move(Level, ref l.Pos, ref l.Vel, .22f, .4f, dt, false, out bool wall);
            if ((f != null || wall) && hit > 5)
            {
                Emit(Ev.Clunk, l.Pos); Noise(l.Pos, 13);
                if (l.Def.Fragile && !l.Chipped && hit > 9) { l.Chipped = true; Emit(Ev.Chip, l.Pos, $"{l.Def.Name} chipped: half value"); }
            }
            if (f != null)
            {
                if (vy < -4) l.Vel.Y = -vy * .3f; else if (hit < 1.5f) l.Resting = true;
                l.Vel.X *= .55f; l.Vel.Z *= .55f;
            }
            if (Vector2.Distance(new(l.Pos.X, l.Pos.Z), new(Level.Vent.X, Level.Vent.Z)) < 1.6f && l.Pos.Y < 1 && l.Pos.Y > -.5f) Bank(l);
        }
        // Touching the vent stashes everything stuck to you.
        bool leaving = false; int active = 0, ready = 0;
        for (int i = 0; i < Players.Count; i++)
        {
            var p = Players[i]; if (p.Out) continue; active++;
            if (!p.Active || !InVent(p)) continue;
            foreach (var l in p.Held) { l.Holder = null; Bank(l); }
            p.Held.Clear(); ready++; leaving |= inputs[i].GrabHeld;
        }
        LeaveHold = Banked >= Quota && leaving && ready == active && active > 0 ? LeaveHold + dt : 0;
        if (LeaveHold > .9f) { Won = true; EndText = "Clean getaway"; }
        else if (active == 0) { Lost = Banked < Quota; Won = !Lost; EndText = Won ? "All swept up, but the quota was met" : "All swept up"; }
        else if (Time <= 0) { Time = 0; Won = Banked >= Quota; Lost = !Won; EndText = Won ? "Out just before opening" : "The shop opened"; }
    }
    void Bank(Loot l)
    {
        int before = Banked; l.Gone = true; Banked += l.Value(Wanted); Emit(Ev.Deposit, Level.Vent, $"+${l.Value(Wanted)}  {l.Def.Name}");
        if (before < Quota && Banked >= Quota) Emit(Ev.QuotaMet, Level.Vent, "Quota met! Hold grab at the vent to leave, or keep going");
    }
}

public static class Catalogue
{
    static Vector3 V(float x, float y, float z) => new(x, y, z);
    static Prim B(float x, float y, float z, float a, float b, float c, uint col, bool glow = false) => new(Shape.Box, V(x, y, z), V(a, b, c), col, glow);
    static Prim C(float x, float y, float z, float d, float h, uint col, float taper = 1, float rx = 0) => new(Shape.Cylinder, V(x, y, z), V(d, h, d), col, false, false, V(rx, 0, 0), taper);
    static Prim S(float x, float y, float z, float d, uint col, float sy = 1, bool glow = false) => new(Shape.Sphere, V(x, y, z), V(d, d * sy, d), col, glow);
    static Prim T(float x, float y, float z, float d, float th, uint col, float rx = 0) => new(Shape.Torus, V(x, y, z), V(d, th, d), col, false, false, V(rx, 0, 0));
    const uint Brass = 0xE2B34CFF, Silver = 0xC9D2DAFF;

    /// <summary>Sorted from pocket change to prize pieces.</summary>
    public static readonly LootDef[] All =
    {
        new() { Name = "Coat Button", Value = 8, Weight = 1, Look = new[] { C(0,.1f,0,.7f,.16f,0xC05A5AFF), T(0,.18f,0,.62f,.1f,0xD87A70FF), C(.1f,.19f,0,.1f,.04f,0x401818FF), C(-.1f,.19f,0,.1f,.04f,0x401818FF) } },
        new() { Name = "Glass Marble", Value = 12, Weight = 1, Look = new[] { S(0,.27f,0,.52f,0x4FB0D8FF), S(0,.3f,.06f,.46f,0xE8F4C0FF,.3f) } },
        new() { Name = "Silver Thimble", Value = 15, Weight = 1, Look = new[] { C(0,.28f,0,.5f,.55f,Silver,.72f), T(0,.05f,0,.54f,.1f,Silver), S(0,.54f,0,.36f,Silver,.6f) } },
        new() { Name = "Thread Spool", Value = 18, Weight = 2, Look = new[] { C(0,.06f,0,.6f,.12f,0xC79A62FF), C(0,.36f,0,.48f,.5f,0xD65C7CFF), C(0,.66f,0,.6f,.12f,0xC79A62FF) } },
        new() { Name = "Brass Key", Value = 24, Weight = 1, Look = new[] { T(0,.08f,-.32f,.4f,.1f,Brass), B(0,.08f,.12f,.1f,.1f,.6f,Brass), B(.12f,.08f,.34f,.18f,.09f,.09f,Brass), B(.1f,.08f,.18f,.14f,.09f,.08f,Brass) } },
        new() { Name = "Painted Teacup", Value = 34, Weight = 2, Fragile = true, Look = new[] { C(0,.05f,0,.8f,.08f,0xF2E9DCFF), C(0,.32f,0,.38f,.45f,0xF2E9DCFF,1.6f), T(0,.45f,0,.6f,.08f,0x4F86B0FF), T(.34f,.34f,0,.28f,.07f,0xF2E9DCFF,90) } },
        new() { Name = "Pocket Compass", Value = 42, Weight = 2, Look = new[] { C(0,.12f,0,.75f,.22f,Brass), C(0,.24f,0,.6f,.04f,0xF5EBD0FF), B(0,.28f,.1f,.07f,.03f,.25f,0xC03838FF), B(0,.28f,-.1f,.07f,.03f,.25f,0x303848FF), T(0,.12f,.46f,.2f,.06f,Brass) } },
        new() { Name = "Signet Ring", Value = 52, Weight = 1, Look = new[] { T(0,.32f,0,.55f,.12f,Brass,90), B(0,.62f,0,.26f,.14f,.26f,0xD03A55FF) } },
        new() { Name = "Opera Glasses", Value = 60, Weight = 3, Look = new[] { C(-.2f,.2f,0,.3f,.6f,0x2C2A38FF,1.3f,90), C(.2f,.2f,0,.3f,.6f,0x2C2A38FF,1.3f,90), B(0,.24f,0,.3f,.1f,.14f,Brass), T(-.2f,.2f,.3f,.4f,.07f,Brass,90), T(.2f,.2f,.3f,.4f,.07f,Brass,90) } },
        new() { Name = "Snow Globe", Value = 72, Weight = 3, Fragile = true, Look = new[] { C(0,.12f,0,.7f,.25f,0x6B3A2AFF,.85f), S(0,.52f,0,.68f,0xA8D4ECFF), S(0,.4f,0,.7f,0xF4F8FFFF,.45f) } },
        new() { Name = "Music Box", Value = 90, Weight = 4, Look = new[] { B(0,.22f,0,.85f,.42f,.6f,0x7B3F5CFF), B(0,.46f,0,.9f,.08f,.65f,Brass), B(0,.22f,.31f,.3f,.2f,.03f,0xF0D890FF), C(.5f,.24f,0,.08f,.2f,Brass), S(.5f,.38f,0,.14f,0xF2E9DCFF), S(0,.62f,0,.22f,0xF3B8CCFF,1.4f) } },
        new() { Name = "Jewelled Egg", Value = 130, Weight = 4, Fragile = true, Look = new[] { C(0,.08f,0,.45f,.16f,Brass,.6f), S(0,.55f,0,.62f,0x2F8F7AFF,1.35f), T(0,.55f,0,.62f,.08f,Brass), S(0,.55f,.31f,.16f,0xFF5A78FF,1,true), S(.31f,.55f,0,.16f,0x8AD8FFFF,1,true), S(-.31f,.55f,0,.16f,0x8AD8FFFF,1,true), S(0,1f,0,.14f,0xFFE08AFF,1,true) } },
    };

    const uint Gold = 0xF0C040FF;
    /// <summary>Museum-night loot: rarer, heavier, worth more. Sorted from cheapest to priciest.</summary>
    public static readonly LootDef[] Museum =
    {
        new() { Name = "Ancient Coin", Value = 20, Weight = 1, Look = new[] { C(0,.06f,0,.6f,.12f,Gold), C(0,.13f,0,.42f,.03f,0xC89830FF), B(0,.15f,0,.16f,.03f,.16f,0xA87820FF) } },
        new() { Name = "Flint Arrowhead", Value = 26, Weight = 1, Look = new[] { B(0,.08f,0,.34f,.14f,.5f,0x5A5A62FF), B(0,.08f,.3f,.18f,.12f,.2f,0x4A4A52FF), B(0,.08f,-.32f,.12f,.1f,.24f,0x7A5A3AFF) } },
        new() { Name = "Fossil Tooth", Value = 34, Weight = 1, Look = new[] { C(0,.32f,0,.38f,.64f,0xE0D0A8FF,.15f), C(0,.06f,0,.42f,.12f,0xB8A880FF) } },
        new() { Name = "Clay Figurine", Value = 44, Weight = 2, Fragile = true, Look = new[] { C(0,.25f,0,.5f,.5f,0xB0603AFF,.7f), S(0,.64f,0,.3f,0xB0603AFF), S(0,.4f,0,.5f,0xC07048FF,.5f) } },
        new() { Name = "War Medal", Value = 52, Weight = 1, Look = new[] { B(0,.32f,0,.3f,.3f,.06f,0xB0303AFF), C(0,.08f,0,.46f,.1f,Gold), S(0,.1f,0,.14f,0xF8E0A0FF,1,true) } },
        new() { Name = "Golden Scarab", Value = 66, Weight = 1, Look = new[] { S(0,.16f,0,.56f,Gold,.45f), S(0,.16f,.28f,.24f,0xD8A838FF,.7f), B(0,.24f,-.05f,.04f,.04f,.4f,0x8A6A20FF), S(0,.3f,0,.14f,0x3AB0A0FF,1,true) } },
        new() { Name = "Jade Dragon", Value = 84, Weight = 3, Fragile = true, Look = new[] { C(0,.06f,0,.7f,.12f,0x2A2A2AFF), S(0,.36f,0,.62f,0x3A9A6AFF,.6f), S(.28f,.6f,0,.28f,0x4AAA7AFF), C(-.3f,.3f,0,.14f,.4f,0x3A9A6AFF,.2f,60) } },
        new() { Name = "Silver Chalice", Value = 98, Weight = 3, Look = new[] { C(0,.06f,0,.6f,.12f,Silver), C(0,.32f,0,.14f,.4f,Silver), C(0,.66f,0,.6f,.42f,Silver,1.4f), S(0,.5f,.26f,.14f,0x5A8AE0FF,1,true) } },
        new() { Name = "Ruby Brooch", Value = 118, Weight = 2, Look = new[] { T(0,.08f,0,.6f,.12f,Gold), S(0,.16f,0,.36f,0xE02A48FF,.6f,true), S(.22f,.12f,.2f,.1f,0xF4F0E8FF), S(-.22f,.12f,.2f,.1f,0xF4F0E8FF) } },
        new() { Name = "Gold Death Mask", Value = 150, Weight = 4, Look = new[] { S(0,.5f,0,.8f,Gold,1.3f), B(0,.6f,.32f,.5f,.08f,.06f,0x2E4E8AFF), B(0,.32f,.34f,.24f,.06f,.06f,0x8A5A20FF), S(-.18f,.66f,.3f,.12f,0x2A2A2AFF), S(.18f,.66f,.3f,.12f,0x2A2A2AFF) } },
        new() { Name = "Little Crown", Value = 190, Weight = 4, Fragile = true, Look = new[] { C(0,.2f,0,.8f,.4f,Gold), T(0,.04f,0,.8f,.1f,0xC89830FF), S(0,.46f,.38f,.16f,0xE02A48FF,1,true), S(.38f,.46f,0,.16f,0x3A7AE0FF,1,true), S(-.38f,.46f,0,.16f,0x3AB06AFF,1,true), S(0,.5f,-.38f,.14f,0xF4F0E8FF) } },
    };

    /// <summary>Santa's workshop: toys and Christmas trinkets, worth a bit more than a house's. Sorted from cheapest to priciest.</summary>
    public static readonly LootDef[] Workshop =
    {
        new() { Name = "Candy Cane", Value = 14, Weight = 1, Look = new[] { C(0,.28f,0,.16f,.56f,0xF4F0E8FF), T(.13f,.58f,0,.28f,.08f,0xD8303AFF,90), C(0,.2f,0,.17f,.07f,0xD8303AFF), C(0,.38f,0,.17f,.07f,0xD8303AFF) } },
        new() { Name = "Jingle Bell", Value = 20, Weight = 1, Look = new[] { S(0,.26f,0,.48f,Gold), B(0,.12f,0,.36f,.03f,.06f,0x8A6A20FF), T(0,.54f,0,.16f,.05f,Gold,90), S(0,.12f,.18f,.1f,0x3A2A10FF) } },
        new() { Name = "Spinning Top", Value = 26, Weight = 1, Look = new[] { C(0,.12f,0,.44f,.24f,0xD8303AFF,.1f), C(0,.32f,0,.56f,.16f,0x2E7A46FF), C(0,.48f,0,.1f,.2f,0xE8C040FF) } },
        new() { Name = "Tin Soldier", Value = 34, Weight = 1, Look = new[] { C(0,.03f,0,.34f,.06f,0x2E5A3AFF), C(0,.24f,0,.2f,.36f,0x2E4A8AFF), B(0,.38f,0,.24f,.18f,.18f,0xC8303AFF), S(0,.54f,0,.16f,0xF0C8A8FF), C(0,.68f,0,.16f,.18f,0x1E1E22FF) } },
        new() { Name = "Glass Bauble", Value = 44, Weight = 1, Fragile = true, Look = new[] { S(0,.3f,0,.56f,0x3A6ADAFF), C(0,.62f,0,.16f,.1f,Gold), S(-.12f,.38f,.2f,.12f,0xF4F8FFFF,1,true) } },
        new() { Name = "Toy Train", Value = 54, Weight = 2, Look = new[] { B(-.1f,.2f,0,.56f,.24f,.32f,0xC8303AFF), B(.18f,.36f,0,.2f,.28f,.32f,0x2E5A3AFF), C(-.25f,.38f,0,.12f,.2f,0x1E1E22FF), C(-.25f,.1f,.17f,.18f,.06f,0x1E1E22FF,1,90), C(.2f,.1f,.17f,.18f,.06f,0x1E1E22FF,1,90) } },
        new() { Name = "Teddy Bear", Value = 64, Weight = 2, Look = new[] { S(0,.24f,0,.5f,0xA8743AFF,1.1f), S(0,.6f,0,.36f,0xA8743AFF), S(-.14f,.76f,0,.14f,0x8A5A2AFF), S(.14f,.76f,0,.14f,0x8A5A2AFF), S(0,.56f,.16f,.12f,0xD8B890FF), B(0,.42f,0,.3f,.06f,.3f,0xD8303AFF) } },
        new() { Name = "Nutcracker", Value = 80, Weight = 3, Fragile = true, Look = new[] { C(0,.04f,0,.38f,.08f,0x1E1E22FF), C(0,.26f,0,.24f,.36f,0x2E3A6AFF), C(0,.56f,0,.3f,.26f,0xC8303AFF), S(0,.8f,0,.24f,0xF0C8A8FF), C(0,1.02f,0,.26f,.26f,0x1E1E22FF), B(0,.72f,.12f,.16f,.06f,.04f,0xF4F0E8FF) } },
        new() { Name = "Golden Star", Value = 100, Weight = 2, Look = new[] { C(0,.06f,0,.24f,.12f,0x5A3A2AFF), S(0,.46f,0,.6f,Gold,.9f,true), B(0,.46f,0,.9f,.16f,.1f,Gold), B(0,.46f,0,.16f,.9f,.1f,Gold) } },
        new() { Name = "Silver Sleigh Bell", Value = 124, Weight = 3, Look = new[] { S(0,.32f,0,.62f,Silver), T(0,.32f,0,.64f,.06f,0xA8B0B8FF), T(0,.68f,0,.2f,.06f,Silver,90), B(0,.18f,0,.46f,.04f,.06f,0x5A5E66FF), B(0,.06f,0,.7f,.1f,.14f,0xC8303AFF) } },
        new() { Name = "Santa's Pocket Watch", Value = 160, Weight = 2, Look = new[] { C(0,.1f,0,.7f,.2f,Gold), C(0,.21f,0,.56f,.03f,0xF4F0E8FF), B(0,.23f,.08f,.05f,.02f,.18f,0x1E1E22FF), B(.06f,.23f,0,.14f,.02f,.04f,0x1E1E22FF), T(0,.1f,.42f,.18f,.05f,Gold), S(0,.25f,0,.06f,0xD8303AFF,1,true) } },
    };

    /// <summary>What's kept in the museum vault: whatever sits in there is one of these instead.</summary>
    public static readonly LootDef[] Vault =
    {
        new() { Name = "Bearer Bonds", Value = 110, Weight = 1, Look = new[] { B(0,.06f,0,.8f,.12f,.56f,0xE8E0C0FF), B(0,.13f,0,.82f,.03f,.12f,0xB03A3AFF), B(.05f,.15f,.02f,.76f,.03f,.5f,0xD8CFA8FF) } },
        new() { Name = "Gold Bar", Value = 150, Weight = 5, Look = new[] { B(0,.16f,0,.9f,.32f,.46f,Gold), B(0,.34f,0,.7f,.06f,.3f,0xF8DC70FF), B(0,.34f,.05f,.3f,.02f,.1f,0xC89830FF) } },
        new() { Name = "Uncut Diamond", Value = 220, Weight = 1, Fragile = true, Look = new[] { C(0,.12f,0,.6f,.24f,0xDDF4FFFF,1.5f), C(0,.36f,0,.9f,.26f,0xC8ECFFFF,.4f), S(0,.3f,0,.3f,0xFFFFFFFF,1,true) } },
    };
}
