using System.Numerics;
namespace LintCondition;

public struct PlayerInput { public Vector2 Move; public bool Jump, JumpPressed, Sprint, Creep, GrabPressed, GrabHeld, TossPressed; public Vector3 Aim; }

public class LootDef { public string Name = ""; public int Value, Weight; public bool Fragile; public Prim[] Look = Array.Empty<Prim>(); }

public class Loot
{
    public LootDef Def = null!; public Vector3 Pos, Vel; public bool Resting = true, Chipped, Gone; public Player? Holder; public float Spin;
    public int Value(LootDef? wanted) => (Chipped ? Def.Value / 2 : Def.Value) * (Def == wanted ? 2 : 1);
}

/// <summary>Things that happened this tick, for sound and on-screen feedback.</summary>
public enum Ev { Step, Jump, Land, Grab, Toss, Clunk, Chip, Deposit, Spotted, Lost, Captured, Respawn, Stomp, Piano, Peck, Minute, Full, QuotaMet }
public record struct Event(Ev Kind, Vector3 Pos, string Text = "", int Player = -1);

public class Upgrades
{
    public int[] Levels { get; set; } = new int[5];
    public static readonly (string Name, string Text, int Cost)[] Info =
    {
        ("Static Charge", "Cling to walls for longer", 90),
        ("Extra Fluff", "Carry 3 more weight", 110),
        ("Felt Feet", "Footsteps are 25% quieter", 80),
        ("Tailwind", "Move 7% faster", 100),
        ("Spare Lint", "One more life each night", 140),
    };
    public int Cost(int i) => Info[i].Cost * (Levels[i] + 1);
    public const int Max = 3;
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
    public const float R = .42f, H = .85f;
    public int Id; public Vector3 Pos, Vel; public float Facing, Stamina = 1, StepDist, Squash, Bob;
    public bool Grounded, Climbing, Creeping, Out; public float Captured; public List<Loot> Held = new(); public Vacuum? Riding;
    public Loot? Target; float coyote, jumpBuf;
    public Vector3 Centre => Pos + new Vector3(0, .45f, 0);
    public int Weight { get { int w = 0; foreach (var l in Held) w += l.Def.Weight; return w; } }
    public bool Active => !Out && Captured <= 0;

    public void Update(World w, PlayerInput inp, float dt)
    {
        if (Out) return;
        if (Captured > 0)
        {
            Captured -= dt;
            if (Captured <= 0)
            {
                if (w.Lives <= 0) { Out = true; return; }
                Pos = w.Level.Vent + new Vector3(Id * .8f - .4f, .1f, 0); Vel = default; w.Emit(Ev.Respawn, Pos, "", Id);
            }
            return;
        }
        float load = Weight / (float)w.Capacity;
        float speed = (inp.Creep ? 3f : inp.Sprint ? 9f : 6f) * w.SpeedMul * (1 - .32f * load);
        Creeping = inp.Creep;
        var m = inp.Move; if (m.LengthSquared() > 1) m = Vector2.Normalize(m);
        var wish = new Vector3(m.X, 0, m.Y) * speed;
        float acc = 1 - MathF.Exp(-(Grounded ? 14 : 5) * dt);
        Vel.X += (wish.X - Vel.X) * acc; Vel.Z += (wish.Z - Vel.Z) * acc;
        if (m.LengthSquared() > .02f) Facing = World.TurnTo(Facing, MathF.Atan2(m.X, m.Y), 12 * dt);

        coyote = Grounded ? .1f : coyote - dt; jumpBuf = inp.JumpPressed ? .12f : jumpBuf - dt;
        if (jumpBuf > 0 && coyote > 0) { Vel.Y = 8f; coyote = jumpBuf = 0; Grounded = false; Riding = null; Squash = -.25f; w.Emit(Ev.Jump, Pos, "", Id); }

        // Static cling: hold jump while pushing into anything vertical.
        bool was = Climbing; Climbing = false;
        if (inp.Jump && !Grounded && Stamina > 0 && m.LengthSquared() > .05f && Vel.Y < 5)
        {
            var dir = Vector3.Normalize(new Vector3(m.X, 0, m.Y));
            foreach (var probe in new[] { dir, new Vector3(MathF.Sign(dir.X), 0, 0), new Vector3(0, 0, MathF.Sign(dir.Z)) })
            {
                if (probe == dir || MathF.Abs(Vector3.Dot(probe, dir)) > .35f)
                    if (w.Level.Any(Physics.Body(Pos + probe * .1f, R, H))) { Climbing = true; break; }
            }
        }
        if (Climbing)
        {
            Vel.Y = 4.6f * (1 - .25f * load); Vel.X *= .8f; Vel.Z *= .8f; Stamina -= dt / w.ClingTime;
        }
        else
        {
            if (was && inp.Jump && Stamina > 0) Vel.Y = MathF.Max(Vel.Y, 4.2f); // hop over the lip
            Vel.Y -= (Vel.Y < 0 ? 26 : 21) * dt;
        }
        if (Vel.Y < -24) Vel.Y = -24;

        if (Riding != null) { Pos += Riding.Delta; }
        float fall = Vel.Y; bool air = !Grounded; var before = Pos;
        var floor = Physics.Move(w.Level, ref Pos, ref Vel, R, H, dt, Grounded, out _);
        Grounded = floor != null; Riding = null;
        foreach (var vac in w.Vacuums)
        {
            var d = new Vector2(Pos.X - vac.Pos.X, Pos.Z - vac.Pos.Z);
            if (d.Length() < Vacuum.Radius + .15f && before.Y >= Vacuum.Top - .15f && Pos.Y <= Vacuum.Top + .02f && Vel.Y <= 0)
            {
                Pos.Y = Vacuum.Top; Vel.Y = 0; Grounded = true; Riding = vac;
                if (fall < -8.5f && vac.Stun <= 0) { vac.Stun = 6; vac.Alert = 0; Vel.Y = 7; Grounded = false; Riding = null; w.Emit(Ev.Stomp, vac.Pos, "Vacuum rebooting", Id); }
            }
        }
        if (Grounded)
        {
            Stamina = MathF.Min(1, Stamina + dt * 1.8f);
            if (air && fall < -6) { Squash = MathF.Min(.45f, -fall * .025f); w.Emit(Ev.Land, Pos, "", Id); if (!inp.Creep) w.Noise(Pos, (3 - fall * .35f) * w.Quiet); }
            StepDist += new Vector2(Pos.X - before.X, Pos.Z - before.Z).Length();
            if (StepDist > 1.7f && Riding == null)
            {
                StepDist = 0; bool piano = floor?.S == Surface.Piano, soft = floor?.S == Surface.Soft || w.Level.OnRug(Pos);
                if (piano) { w.Emit(Ev.Piano, Pos, "", Id); w.Noise(Pos, 15); }
                else if (!inp.Creep)
                {
                    w.Emit(Ev.Step, Pos, "", Id);
                    w.Noise(Pos, (inp.Sprint ? 10 : 4.5f) * (soft ? .4f : 1) * (1 + load * .4f) * w.Quiet);
                }
            }
        }
        Squash += (0 - Squash) * (1 - MathF.Exp(-9 * dt)); Bob += new Vector2(Vel.X, Vel.Z).Length() * dt;

        // Loot: grab, stash, toss.
        Target = null; float best = 1.9f;
        foreach (var l in w.Loots) if (!l.Gone && l.Holder == null)
        {
            float d = Vector3.Distance(l.Pos + new Vector3(0, .3f, 0), Centre); if (d < best) { best = d; Target = l; }
        }
        if (inp.GrabPressed && Target != null)
        {
            if (Weight + Target.Def.Weight > w.Capacity) w.Emit(Ev.Full, Pos, "Too heavy! Stash or toss something", Id);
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
    public const float Radius = 1.2f, Top = .95f;
    public enum Mode { Patrol, Investigate, Chase, Search }
    public Mode State; public Vector3 Pos, Delta; public float Yaw, Stun, Alert, Timer, Spin; public bool Sucking;
    List<Vector3> path = new(); int at; float repath; Player? prey; Vector3 lastSeen;
    public Vector3 Fwd => new(MathF.Sin(Yaw), 0, MathF.Cos(Yaw));
    public Vector3 Eye => Pos + new Vector3(0, .7f, 0) + Fwd * .9f;
    public const float Range = 14, CosHalf = .80f;

    public void Hear(World w, Vector3 p)
    {
        if (Stun > 0 || State == Mode.Chase) return;
        if (State == Mode.Patrol) w.Emit(Ev.Lost, Pos, "?");
        State = Mode.Investigate; Timer = 9; Go(w, p);
    }
    void Go(World w, Vector3 p) { path = w.Level.Path(Pos, p); at = path.Count > 1 ? 1 : 0; }

    public void Update(World w, float dt)
    {
        var start = Pos; Sucking = false;
        if (Stun > 0) { Stun -= dt; State = Mode.Patrol; path.Clear(); Delta = default; return; }

        Player? seen = null; float best = 1e9f;
        foreach (var p in w.Players) if (p.Active && !w.InVent(p) && p.Riding != this)
        {
            var d = p.Centre - Eye; float dist = d.Length(); var flat = new Vector3(d.X, 0, d.Z);
            if (dist > Range || d.Y > 3.2f) continue;
            float cos = flat.Length() < .01f ? 1 : Vector3.Dot(Vector3.Normalize(flat), Fwd);
            if (cos < CosHalf && dist > 2.2f) continue;
            if (!w.Level.Sees(Eye, p.Centre)) continue;
            if (dist < best) { best = dist; seen = p; }
        }
        if (seen != null)
        {
            float bulk = 1 + seen.Weight * .05f, rate = (seen.Creeping ? .55f : 1.15f) * bulk * (1.6f - best / Range) * (1 + w.Night * .05f);
            Alert = MathF.Min(1, Alert + rate * dt); lastSeen = seen.Pos;
            if (Alert >= 1 && State != Mode.Chase) { State = Mode.Chase; prey = seen; repath = 0; w.Emit(Ev.Spotted, Pos, "!"); }
            if (State == Mode.Chase) { prey = seen; Timer = 3.5f; }
        }
        else Alert = MathF.Max(0, Alert - dt * (State == Mode.Chase ? .1f : .35f));

        float speed = 3.6f + w.Night * .15f;
        switch (State)
        {
            case Mode.Patrol:
                if (at >= path.Count) Go(w, new(w.Rng.NextSingle() * w.Level.W, 0, w.Rng.NextSingle() * w.Level.D));
                break;
            case Mode.Investigate:
                speed = 5; Timer -= dt;
                if (at >= path.Count) { State = Mode.Search; Timer = 2.6f; }
                else if (Timer < 0) State = Mode.Patrol;
                break;
            case Mode.Search:
                Timer -= dt; Yaw += dt * 2.4f; if (Timer <= 0) State = Mode.Patrol; break;
            case Mode.Chase:
                speed = MathF.Min(8.1f, 6.6f + w.Night * .15f); Timer -= dt; repath -= dt;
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

        foreach (var p in w.Players) if (p.Active && !w.InVent(p) && p.Riding != this && p.Pos.Y < .8f)
        {
            var d = new Vector3(Pos.X - p.Pos.X, 0, Pos.Z - p.Pos.Z); float dist = d.Length();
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
    public const float Range = 10;
    public void Update(World w, float dt)
    {
        Rest -= dt;
        if (Swoop > 0 && prey != null)
        {
            Swoop -= dt; var to = prey.Centre - Pos; float d = to.Length();
            if (!prey.Active || w.InVent(prey) || prey.Pos.Y < 1.5f) Swoop = 0;
            else
            {
                Pos += to / MathF.Max(d, .01f) * MathF.Min(d, 7.5f * dt); Yaw = MathF.Atan2(to.X, to.Z);
                if (d < 1.2f)
                {
                    var k = new Vector3(to.X, 0, to.Z); k = k.LengthSquared() > .01f ? Vector3.Normalize(k) : Vector3.UnitX;
                    prey.Vel = k * 9 + new Vector3(0, 5, 0); prey.Grounded = false;
                    if (prey.Held.Count > 0) w.Scatter(prey, 1);
                    w.Emit(Ev.Peck, Pos, "Swatted!", prey.Id); w.Noise(Pos, 12); Swoop = 0; Rest = 5; Alert = 0;
                }
            }
            return;
        }
        var g = Goal - Pos; if (g.Length() < 1) Goal = new(3 + w.Rng.NextSingle() * (w.Level.W - 6), 10.5f + w.Rng.NextSingle() * 2, 3 + w.Rng.NextSingle() * (w.Level.D - 6));
        else { Pos += Vector3.Normalize(g) * 3.2f * dt; Yaw = World.TurnTo(Yaw, MathF.Atan2(g.X, g.Z), 2 * dt); }
        Player? seen = null;
        if (Rest <= 0) foreach (var p in w.Players)
            if (p.Active && p.Pos.Y > 2.3f && Vector3.Distance(p.Centre, Pos) < Range && w.Level.Sees(Pos, p.Centre)) seen = p;
        Alert = Math.Clamp(Alert + dt * (seen == null ? -.5f : seen.Creeping ? .35f : .8f), 0, 1);
        if (seen != null && Alert >= 1) { prey = seen; Swoop = 3; w.Emit(Ev.Spotted, Pos, "!"); }
    }
}

public class World
{
    public const float NightLength = 210;
    public readonly Level Level; public readonly int Night; public readonly Random Rng;
    public readonly List<Player> Players = new(); public readonly List<Loot> Loots = new();
    public readonly List<Vacuum> Vacuums = new(); public readonly List<Duster> Dusters = new();
    public readonly List<Event> Events = new();
    public float Time = NightLength; public int Banked, Quota, Total, Lives; public LootDef Wanted;
    public bool Overdrive => Time < 60; public bool Won, Lost; public string EndText = ""; public float LeaveHold;
    public readonly int Capacity; public readonly float SpeedMul, Quiet, ClingTime;

    public World(int seed, int night, int players, Upgrades up)
    {
        Night = night; Rng = new Random(seed ^ 0x5bd1); Level = new Level(seed, night);
        ClingTime = 2.1f + .5f * up.Levels[0]; Capacity = 9 + 3 * up.Levels[1]; Quiet = 1 - .25f * up.Levels[2]; SpeedMul = 1 + .07f * up.Levels[3];
        Lives = 3 + up.Levels[4] + (players - 1);
        for (int i = 0; i < players; i++) Players.Add(new Player { Id = i, Pos = Level.Vent + new Vector3(i * .9f - .4f, .1f, 0), Facing = MathF.PI });

        // Better loot sits higher up.
        var spots = Level.Spots.OrderBy(s => s.Y + Rng.NextSingle() * 4).ToList();
        int count = Math.Min(spots.Count, 15 + night * 2 + players * 2);
        while (spots.Count > count) spots.RemoveAt(Rng.Next(spots.Count));
        for (int i = 0; i < spots.Count; i++)
        {
            int t = Math.Clamp((int)((i + .5f) / spots.Count * Catalogue.All.Length + Rng.NextSingle() * 3 - 1.5f), 0, Catalogue.All.Length - 1);
            Loots.Add(new Loot { Def = Catalogue.All[t], Pos = spots[i], Spin = Rng.NextSingle() * 6.28f });
        }
        Wanted = Loots[Rng.Next(Loots.Count / 2, Loots.Count)].Def;
        Total = Loots.Sum(l => l.Value(Wanted));
        Quota = (int)(Total * MathF.Min(.62f, .24f + .04f * night)) / 5 * 5;

        int vacs = night >= 5 ? 2 : 1;
        for (int i = 0; i < vacs; i++) Vacuums.Add(new Vacuum { Pos = i == 0 ? Level.Dock : Level.NearestFree(new(Level.W - 2, 0, Level.D / 2)), Yaw = -MathF.PI / 2 });
        for (int i = 0; i < (night >= 7 ? 2 : night >= 3 ? 1 : 0); i++) { var p = new Vector3(Level.W - 6, 11, 6 + i * 9); Dusters.Add(new Duster { Pos = p, Goal = p }); }
    }

    public static float Wrap(float a) => MathF.IEEERemainder(a, MathF.Tau);
    public static float TurnTo(float a, float b, float max) => a + Math.Clamp(Wrap(b - a), -max, max);
    public void Emit(Ev k, Vector3 p, string t = "", int pl = -1) => Events.Add(new Event(k, p, t, pl));
    public bool InVent(Player p) => p.Pos.Y < 1.6f && MathF.Abs(p.Pos.X - Level.Vent.X) < 1.9f && MathF.Abs(p.Pos.Z - Level.Vent.Z) < 1.7f;
    public void Noise(Vector3 p, float radius)
    {
        foreach (var v in Vacuums) if (Vector2.Distance(new(v.Pos.X, v.Pos.Z), new(p.X, p.Z)) < radius) v.Hear(this, p);
    }

    public void Scatter(Player p, int n)
    {
        for (int i = 0; i < n && p.Held.Count > 0; i++)
        {
            var l = p.Held[^1]; p.Held.RemoveAt(p.Held.Count - 1); l.Holder = null; l.Pos = p.Pos + new Vector3(0, .6f, 0);
            float a = Rng.NextSingle() * 6.28f; l.Vel = new(MathF.Sin(a) * 4, 6, MathF.Cos(a) * 4);
        }
    }
    public void Capture(Player p, Vacuum v)
    {
        Scatter(p, 99); p.Captured = 2.2f; p.Riding = null; Lives--; v.State = Vacuum.Mode.Search; v.Timer = 2.6f; v.Alert = 0;
        Emit(Ev.Captured, p.Pos, "Hoovered up!", p.Id);
    }

    public void Update(PlayerInput[] inputs, float dt)
    {
        if (Won || Lost) return;
        float t0 = Time; Time -= dt; if (t0 > 60 && Time <= 60) Emit(Ev.Minute, default, "One minute to opening! The vacuum speeds up");
        foreach (var v in Vacuums) v.Update(this, dt);
        foreach (var d in Dusters) d.Update(this, dt);
        for (int i = 0; i < Players.Count; i++) Players[i].Update(this, inputs[i], dt);

        foreach (var l in Loots)
        {
            if (l.Gone || l.Resting || l.Holder != null) continue;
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
            if (Vector2.Distance(new(l.Pos.X, l.Pos.Z), new(Level.Vent.X, Level.Vent.Z)) < 1.6f && l.Pos.Y < 1) Bank(l);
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
}
