using System.Numerics;
namespace LintCondition;

/// <summary>Headless checks: can every piece of loot be reached with starting gear, and does a night run cleanly?</summary>
public static class SelfTest
{
    public static int Run(int levels)
    {
        int bad = 0, loot = 0;
        for (int i = 0; i < levels; i++)
        {
            int night = 1 + i % 9; var w = new World(1000 + i * 77, night, 1, new Upgrades());
            w.Vacuums.Clear(); w.Dusters.Clear();
            loot += w.Loots.Count; var miss = Unreachable(w); bad += miss.Count;
            foreach (var m in miss) Console.WriteLine($"  level {i} night {night}: cannot reach {m.Def.Name} at {m.Pos}");
            int cut = 0; var v0 = new Vacuum { Pos = w.Level.Dock };
            for (int x = 0; x < w.Level.Gw; x += 3) for (int z = 0; z < w.Level.Gd; z += 3) if (w.Level.Free(x, z) && w.Level.Path(v0.Pos, new(x + .5f, 0, z + .5f)).Count == 0) cut++;
            if (cut > 0) Console.WriteLine($"  level {i}: {cut} nav cells cut off");
        }
        Console.WriteLine($"Reach: {loot - bad}/{loot} loot reachable across {levels} levels");

        int spotted = 0, captured = 0, banked = 0; 
        for (int i = 0; i < levels; i++)
        {
            var rng = new Random(i); var w = new World(i, 1 + i % 9, 2, new Upgrades()); var inp = new PlayerInput[2];
            for (int f = 0; f < 60 * 215 && !w.Won && !w.Lost; f++)
            {
                if (f % 25 == 0) for (int p = 0; p < 2; p++)
                {
                    float a = rng.NextSingle() * 6.28f; bool vent = rng.Next(6) == 0; var d = w.Level.Vent - w.Players[p].Pos; if (vent) a = MathF.Atan2(d.X, d.Z);
                    inp[p] = new PlayerInput { Move = new(MathF.Sin(a), MathF.Cos(a)), Jump = rng.Next(3) > 0, JumpPressed = rng.Next(2) == 0, Sprint = rng.Next(3) == 0, Creep = rng.Next(5) == 0, GrabPressed = true, TossPressed = rng.Next(40) == 0, Aim = Vector3.UnitX };
                }
                w.Update(inp, 1 / 60f);
                foreach (var e in w.Events) { if (e.Kind == Ev.Spotted) spotted++; if (e.Kind == Ev.Captured) captured++; if (e.Kind == Ev.Deposit) banked++; }
                w.Events.Clear();
                foreach (var p in w.Players) if (!float.IsFinite(p.Pos.X + p.Pos.Y + p.Pos.Z) || p.Pos.Y < -.5f || p.Pos.X < 0 || p.Pos.X > w.Level.W || p.Pos.Z < 0 || p.Pos.Z > w.Level.D) { Console.WriteLine($"  player escaped in soak {i}: {p.Pos}"); return 1; }
            }
            if (!w.Won && !w.Lost) { Console.WriteLine($"  night {i} never ended"); bad++; }
        }
        Console.WriteLine($"Soak: {levels} nights finished, {spotted} spottings, {captured} captures, {banked} deposits");
        // A full haul carried onto the vent must bank, meet the quota and let the player leave.
        var win = new World(3, 1, 1, new Upgrades()); foreach (var l in win.Loots) { l.Holder = win.Players[0]; win.Players[0].Held.Add(l); }
        for (int f = 0; f < 90; f++) win.Update(new[] { new PlayerInput { GrabHeld = true } }, 1 / 60f);
        bool ok = win.Won && win.Banked == win.Total; Console.WriteLine($"Win: {(ok ? "ok" : "FAILED")}, banked ${win.Banked} against a ${win.Quota} quota");
        return bad == 0 && ok ? 0 : 1;
    }

    // Explores the level by actually driving the player: walk, hop and climb in eight directions from every resting place found.
    static List<Loot> Unreachable(World w)
    {
        var left = new List<Loot>(w.Loots); var pl = w.Players[0]; var seen = new HashSet<(int, int, int)>(); var q = new Queue<Vector3>();
        void Visit(Vector3 p) { if (seen.Add(((int)MathF.Round(p.X / .8f), (int)MathF.Round(p.Y / .5f), (int)MathF.Round(p.Z / .8f)))) q.Enqueue(p); }
        w.Loots.Clear(); Visit(pl.Pos); var one = new PlayerInput[1];
        while (q.Count > 0 && left.Count > 0)
        {
            var from = q.Dequeue();
            for (int d = 0; d < 8; d++) for (int kind = 0; kind < 2; kind++)
            {
                pl.Pos = from; pl.Vel = default; pl.Stamina = 1; pl.Grounded = true; pl.Climbing = false; w.Time = 200;
                float a = d * MathF.PI / 4; bool ok = false; int frames = kind == 0 ? 10 : 200;
                for (int f = 0; f < frames + 60; f++)
                {
                    bool go = f < frames;
                    one[0] = new PlayerInput { Move = go ? new(MathF.Sin(a), MathF.Cos(a)) : default, Jump = kind == 1 && go, JumpPressed = kind == 1 && f == 0 };
                    pl.Update(w, one[0], 1 / 60f);
                    for (int i = left.Count - 1; i >= 0; i--) if (Vector3.Distance(left[i].Pos + new Vector3(0, .3f, 0), pl.Centre) < 1.85f) left.RemoveAt(i);
                    if (f > 6 && pl.Grounded && (kind == 0 ? !go : true)) { ok = true; if (kind == 0 || f > 20) { if (kind == 1) Visit(pl.Pos); break; } }
                }
                if (ok) Visit(pl.Pos);
            }
            w.Events.Clear();
        }
        return left;
    }
}
