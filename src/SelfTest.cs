using System.Numerics;
namespace LintCondition;

/// <summary>Headless checks: can every piece of loot be reached with starting gear, and does a night run cleanly?</summary>
public static class SelfTest
{
    /// <summary>Which building level i is in: a house, then Santa's workshop, then the museum, round again.</summary>
    static Site SiteOf(int i) => (i % 3) switch { 2 => Site.Museum, 1 => Site.Workshop, _ => Site.House };

    public static int Run(int levels)
    {
        int bad = 0, loot = 0;
        for (int i = 0; i < levels; i++)
        {
            // Houses, workshops and museums in turn.
            int night = 1 + i % 9; var w = new World(1000 + i * 77, night, 1, new Upgrades(), SiteOf(i));
            w.Vacuums.Clear(); w.Dusters.Clear();
            loot += w.Loots.Count;
            // Reachability starts in the garden, so it also proves the house can be broken into.
            int all = w.Loots.Count; var miss = Unreachable(w); bad += miss.Count;
            if (miss.Count == all) Console.WriteLine($"  level {i} night {night}: could not break in");
            foreach (var m in miss) Console.WriteLine($"  level {i} night {night}: cannot reach {m.Def.Name} at {m.Pos}");
            // Every storey's floor is one piece for its vacuums (they don't do stairs).
            var cut = new List<Vector3>();
            foreach (var s in w.Level.Storeys)
            {
                var from = s == w.Level.Main ? w.Level.Dock : w.Level.NearestFree(s.Rooms[0].Centre, false, s.Index);
                for (int x = 0; x < w.Level.Gw; x += 3) for (int z = 0; z < w.Level.Gd; z += 3)
                    if (w.Level.Free(s.Index, x, z) && w.Level.Path(from, new(x + .5f, s.Y, z + .5f), floor: s.Index).Count == 0) cut.Add(new(x + .5f, s.Y, z + .5f));
            }
            if (cut.Count > 0) Console.WriteLine($"  level {i}: {cut.Count} nav cells cut off, e.g. {string.Join(", ", cut.Take(3).Select(p => $"{p.X},{p.Z} ({w.Level.RoomAt(p)?.Name})"))}");
        }
        Console.WriteLine($"Reach: {loot - bad}/{loot} loot reachable across {levels} levels");

        int spotted = 0, captured = 0, banked = 0; 
        for (int i = 0; i < levels; i++)
        {
            var rng = new Random(i); var w = new World(i, 1 + i % 9, 2, new Upgrades(), SiteOf(i)); var inp = new PlayerInput[2];
            for (int f = 0; f < 60 * (World.NightLength + 5) && !w.Won && !w.Lost; f++)
            {
                if (f % 25 == 0) for (int p = 0; p < 2; p++)
                {
                    float a = rng.NextSingle() * 6.28f; bool vent = rng.Next(6) == 0; var d = w.Level.Vent - w.Players[p].Pos; if (vent) a = MathF.Atan2(d.X, d.Z);
                    inp[p] = new PlayerInput { Move = new(MathF.Sin(a), MathF.Cos(a)), Jump = rng.Next(3) > 0, JumpPressed = rng.Next(2) == 0, Sprint = rng.Next(3) == 0, Creep = rng.Next(5) == 0, GrabPressed = true, TossPressed = rng.Next(40) == 0, Aim = Vector3.UnitX };
                }
                w.Update(inp, 1 / 60f);
                foreach (var e in w.Events) { if (e.Kind == Ev.Spotted) spotted++; if (e.Kind == Ev.Captured) captured++; if (e.Kind == Ev.Deposit) banked++; }
                w.Events.Clear();
                foreach (var p in w.Players) if (!float.IsFinite(p.Pos.X + p.Pos.Y + p.Pos.Z) || p.Pos.Y < -.5f || p.Pos.X < w.Level.MinX || p.Pos.X > w.Level.MaxX || p.Pos.Z < w.Level.MinZ || p.Pos.Z > w.Level.D) { Console.WriteLine($"  player escaped in soak {i}: {p.Pos}"); return 1; }
            }
            if (!w.Won && !w.Lost) { Console.WriteLine($"  night {i} never ended"); bad++; }
        }
        Console.WriteLine($"Soak: {levels} nights finished, {spotted} spottings, {captured} captures, {banked} deposits");
        // A full haul carried onto the vent must bank, meet the quota and let the player leave.
        var win = new World(3, 1, 1, new Upgrades()); win.Players[0].Pos = win.Level.Vent + new Vector3(0, .1f, 0);
        foreach (var l in win.Loots) { l.Holder = win.Players[0]; win.Players[0].Held.Add(l); }
        for (int f = 0; f < 90; f++) win.Update(new[] { new PlayerInput { GrabHeld = true } }, 1 / 60f);
        bool ok = win.Won && win.Banked == win.Total && win.VentFound;
        // The vent stays hidden from a player who is still outside.
        var hid = new World(3, 1, 1, new Upgrades()); for (int f = 0; f < 30; f++) hid.Update(new PlayerInput[1], 1 / 60f);
        if (hid.VentFound) { Console.WriteLine("  vent was revealed before anyone got inside"); ok = false; } Console.WriteLine($"Win: {(ok ? "ok" : "FAILED")}, banked ${win.Banked} against a ${win.Quota} quota");
        // Static and stamina: static never refills by itself, only by running along the ground (faster on a rug);
        // sprinting drains stamina until you're winded, and it comes back on its own.
        bool sparkOk = true; float idleGain, walkGain, runGain, rugGain = 0, windedAt = -1, breathBack = -1, lightBack = 0, heavyBack = 0;
        {
            var sw = new World(11, 1, 1, new Upgrades()); sw.Vacuums.Clear(); sw.Humans.Clear(); sw.Dusters.Clear(); sw.Cats.Clear();
            var sp = sw.Players[0]; var lv = sw.Level;
            // Somewhere open indoors, off any rug, with room to run back and forth along x.
            Vector3 home = default; bool found = false;
            for (int tries = 0; tries < 400 && !found; tries++)
            {
                var q = lv.NearestFree(new Vector3(4 + (tries * 7.3f) % (lv.W - 8), 0, 4 + (tries * 3.1f) % (lv.HouseD - 8)), false);
                if (lv.OnRug(q)) continue;
                bool clear = true; for (float dx = -2.5f; dx <= 2.5f && clear; dx += .5f) clear = !lv.Any(Physics.Body(q + new Vector3(dx, .1f, 0), Player.R, Player.H)) && !lv.OnRug(q + new Vector3(dx, 0, 0));
                if (clear) { home = q; found = true; }
            }
            float Run(Vector3 at, float secs, bool sprint, bool still, float swing)
            {
                sp.Pos = at + new Vector3(0, .05f, 0); sp.Vel = default; sp.Static = 0; sp.Stamina = 1; sp.Winded = false;
                for (int f = 0; f < secs * 60; f++)
                {
                    float dir = ((int)(f / (swing * 60)) % 2 == 0) ? 1 : -1;
                    sw.Update(new[] { new PlayerInput { Move = still ? default : new Vector2(dir, 0), Sprint = sprint } }, 1 / 60f);
                    sw.Events.Clear();
                }
                return sp.Static;
            }
            idleGain = Run(home, 5, false, true, 1); walkGain = Run(home, 3, false, false, .35f); runGain = Run(home, 3, true, false, .25f);
            // On the biggest rug, running along its long side.
            var big = lv.Rugs.OrderByDescending(g => (g.x1 - g.x0) * (g.z1 - g.z0)).FirstOrDefault();
            if (lv.Rugs.Count > 0)
            {
                var rc = new Vector3((big.x0 + big.x1) / 2, 0, (big.z0 + big.z1) / 2); bool alongX = big.x1 - big.x0 >= big.z1 - big.z0;
                sp.Pos = rc + new Vector3(0, .05f, 0); sp.Vel = default; sp.Static = 0; sp.Stamina = 1;
                float half = (alongX ? big.x1 - big.x0 : big.z1 - big.z0) / 2 - .6f, swing = MathF.Max(.06f, half / 9);
                for (int f = 0; f < 180; f++)
                {
                    float dir = ((int)(f / (swing * 60) + .5f) % 2 == 0) ? 1 : -1;
                    sw.Update(new[] { new PlayerInput { Move = alongX ? new Vector2(dir, 0) : new Vector2(0, dir), Sprint = true } }, 1 / 60f); sw.Events.Clear();
                }
                rugGain = sp.Static;
            }
            // Sprint flat out until winded, then rest.
            sp.Pos = home + new Vector3(0, .05f, 0); sp.Vel = default; sp.Stamina = 1; sp.Winded = false;
            for (int f = 0; f < 60 * 8; f++)
            {
                float dir = ((int)(f / 15) % 2 == 0) ? 1 : -1;
                bool resting = windedAt >= 0;
                sw.Update(new[] { new PlayerInput { Move = resting ? default : new Vector2(dir, 0), Sprint = !resting } }, 1 / 60f); sw.Events.Clear();
                if (windedAt < 0 && sp.Winded) windedAt = f / 60f;
                if (windedAt >= 0 && breathBack < 0 && sp.Stamina >= .99f) breathBack = f / 60f - windedAt;
            }
            // Getting your breath back from empty, travelling light and then slowed by a heavy load: half as fast.
            float Recover()
            {
                sp.Pos = home + new Vector3(0, .05f, 0); sp.Vel = default; sp.Stamina = 0; sp.Winded = true;
                for (int f = 1; f < 60 * 12; f++) { sw.Update(new PlayerInput[1], 1 / 60f); sw.Events.Clear(); if (sp.Stamina >= .99f) return f / 60f; }
                return 99;
            }
            lightBack = Recover();
            foreach (var l in sw.Loots.Where(l => l.Holder == null).Take(40)) { if (sp.Heavy(sw)) break; l.Holder = sp; l.Resting = false; sp.Held.Add(l); }
            heavyBack = sp.Heavy(sw) ? Recover() : -1;
            foreach (var l in sp.Held) l.Holder = null; sp.Held.Clear();
            float ratio = heavyBack / lightBack;
            sparkOk = found && ratio > 1.8f && ratio < 2.2f && idleGain == 0 && walkGain == 0 && runGain > .5f && runGain < 1.01f && (lv.Rugs.Count == 0 || rugGain > runGain * 1.25f || rugGain >= .99f)
                && windedAt > 3 && windedAt < 6 && breathBack > 0 && breathBack < 4;
            if (!sparkOk) Console.WriteLine($"  static: found {found}, idle {idleGain:0.00}, walk {walkGain:0.00}, run {runGain:0.00}, rug {rugGain:0.00}; winded after {windedAt:0.0}s, breath back in {breathBack:0.0}s, from empty {lightBack:0.0}s light vs {heavyBack:0.0}s slowed");
        }
        Console.WriteLine($"Static: {(sparkOk ? "ok" : "FAILED")}, none back standing or walking, {runGain:P0} from 3s running ({rugGain:P0} on a rug); winded after {windedAt:0.0}s sprinting, breath back {breathBack:0.0}s later, or {heavyBack:0.0}s from empty when slowed vs {lightBack:0.0}s light");
        // Loot scales with the party: a solo share each, so two players get twice the solo amount and four get four times
        // (capped by the display spots there are), and the quota is the same share of it either way.
        bool lootOk = true, catsOk = new[] { 1, 1, 1, 2 }.Select((n, i) => World.CatsFor(i + 1) == n).All(b => b); int lootMin = 999, lootMax = 0; float fill = 1; float catGap = 1e9f;
        foreach (var site in new[] { Site.House, Site.Museum, Site.Workshop }) for (int n = 1; n <= 10; n += 3)
            {
                int night = site switch { Site.Museum => Math.Max(4, n), Site.Workshop => Math.Max(3, n), _ => n }; var got = new int[5]; var quota = new float[5]; int spots = 0;
                for (int pl = 1; pl <= 4; pl++) { var lw = new World(4400 + n, night, pl, new Upgrades(), site); got[pl] = lw.Loots.Count; if (lw.Cats.Count != World.CatsFor(pl)) catsOk = false; for (int a = 0; a < lw.Cats.Count; a++) for (int b = a + 1; b < lw.Cats.Count; b++) catGap = MathF.Min(catGap, Vector3.Distance(lw.Cats[a].Pos, lw.Cats[b].Pos)); spots = lw.SpotCount; quota[pl] = lw.Quota / (float)lw.Total; if (pl == 4) fill = MathF.Min(fill, got[4] / (float)World.LootFor(night, 4)); }
                lootMin = Math.Min(lootMin, got[1]); lootMax = Math.Max(lootMax, got[4]);
                bool scaled = Enumerable.Range(1, 4).All(pl => got[pl] == Math.Min(spots, World.LootFor(night, pl))) && got[1] == World.LootFor(night, 1) && got[2] == 2 * got[1];
                bool fair = Enumerable.Range(2, 3).All(pl => MathF.Abs(quota[pl] - quota[1]) < .03f);
                if (!scaled || !fair) { lootOk = false; Console.WriteLine($"  {site} night {night}: loot {got[1]}/{got[2]}/{got[3]}/{got[4]} for 1-4 players ({spots} spots), quota share {quota[1]:P0}/{quota[2]:P0}/{quota[3]:P0}/{quota[4]:P0}"); }
            }
        if (catGap < 6) catsOk = false; lootOk &= catsOk;
        Console.WriteLine($"Cats per party: {(catsOk ? "ok" : "FAILED")}, 1/1/1/2 cats for 1-4 players, a pair starting at least {catGap:0} apart");
        Console.WriteLine($"Loot: {(lootOk ? "ok" : "FAILED")}, {lootMin} pieces solo up to {lootMax} for four players (where a level runs out of display spots, at least {fill:P0} of four shares still fit), quota the same share for any party");
        // The nightly ramp: each night has at least as much security as the last, sharper eyes and a bigger quota share,
        // and the vacuums and drones actually turn up in the level.
        bool rampOk = true; var ramp = new List<string>(); (int v, int d, float e, float q) last = (0, 0, 0, 0);
        for (int night = 1; night <= 14; night++)
        {
            var rw = new World(7700 + night, night, 1, new Upgrades());
            (int v, int d, float e, float q) now = (rw.Vacuums.Count, rw.Dusters.Count, rw.Sharp, rw.Quota / (float)rw.Total);
            bool harder = now.v >= last.v && now.d >= last.d && now.e >= last.e && now.q >= last.q - .02f && (now.v > last.v || now.d > last.d || now.e > last.e || now.q > last.q + .01f);
            if (now.v != World.VacuumsFor(night) || now.d != World.DustersFor(night) || !harder) rampOk = false;
            ramp.Add($"{night}:{now.v}v{now.d}d"); last = now;
        }
        lootOk &= rampOk;
        // Upgrades: each level costs 1x, 3x, then 6x the base, and in split-screen each bunny gets only its own.
        var shop = new Upgrades(); var prices = new List<int>(); for (int lv = 0; lv < Upgrades.Max; lv++) { prices.Add(shop.Cost(0)); shop.Levels[0]++; }
        var p1 = new Upgrades(); p1.Levels[1] = 3; var p2 = new Upgrades(); p2.Levels[3] = 2; p2.Levels[4] = 1;
        var sw2 = new World(42, 2, 2, p1, false, new[] { p1, p2 });
        bool shopOk = prices.SequenceEqual(new[] { 150, 450, 900 }) && sw2.Players[0].Capacity == 18 && sw2.Players[1].Capacity == 9
            && sw2.Players[0].SpeedMul == 1 && sw2.Players[1].SpeedMul > 1.1f && sw2.Lives == 3 + 1 + 1;
        // Save files: an old one (from before the online run existed) loads as the solo run with a fresh online run, and the
        // two runs come back from disk apart.
        var old = System.Text.Json.JsonSerializer.Deserialize<SaveData>("{\"Night\":6,\"Cash\":900,\"BestNight\":7,\"Up\":{\"Levels\":[1,0,2,0,1]}}")!;
        old.Online ??= new(); old.Fix(); old.Online.Fix();
        var both = new SaveData { Night = 4, Cash = 300 }; both.Online.Night = 2; both.Online.Cash = 75; both.Online.Up.Levels[3] = 1;
        var back = System.Text.Json.JsonSerializer.Deserialize<SaveData>(System.Text.Json.JsonSerializer.Serialize(both))!;
        bool saveOk = old.Night == 6 && old.Cash == 900 && old.Up.Levels[2] == 2 && old.Online.Night == 1 && old.Online.Cash == 0 && old.Up2.Levels.Length == 5
            && back.Night == 4 && back.Cash == 300 && back.Up.Levels[3] == 0 && back.Online.Night == 2 && back.Online.Cash == 75 && back.Online.Up.Levels[3] == 1;
        shopOk &= saveOk; if (!saveOk) Console.WriteLine("  save: the solo and online runs didn't load back apart (or an old save didn't load)");
        lootOk &= shopOk;
        Console.WriteLine($"Upgrades: {(shopOk ? "ok" : "FAILED")}, Static Charge costs {string.Join(" / ", prices.Select(p => $"${p}"))}; split-screen bunnies carry {sw2.Players[0].Capacity} and {sw2.Players[1].Capacity} with their own upgrades, {sw2.Lives} lives");
        Console.WriteLine($"Nightly ramp: {(rampOk ? "ok" : "FAILED")}, every night harder than the last ({string.Join(" ", ramp)}), eyes x{new World(1, 14, 1, new Upgrades()).Sharp:0.00} by night 14");
        // Load rules: 75% of capacity slows you down, a load of 9+ stops climbing, however few items make it up.
        // Opera Glasses weigh 3, so three of them are a load of 9 in only three items.
        var glasses = Catalogue.All.First(d => d.Weight == 3);
        float walkLight = Walk(0), walkHeavy = Walk(7), climbFree = Climb(glasses, 2), climbFull = Climb(glasses, 3), climbButtons = Climb(Catalogue.All[0], 9);
        // Static burns twice as fast on a climb while slowed by a heavy load (seven buttons) as when travelling light (five).
        float drainLight = Drain(Catalogue.All[0], 5), drainHeavy = Drain(Catalogue.All[0], 7);
        bool loadOk = drainHeavy / drainLight > 1.8f && drainHeavy / drainLight < 2.2f && walkHeavy < walkLight * .75f && climbFree > 3 && climbFull < 2f && climbButtons < 2f; // a plain jump tops out near 1.5
        Console.WriteLine($"Load: {(loadOk ? "ok" : "FAILED")}, walked {walkLight:0.0} light vs {walkHeavy:0.0} heavy, climbed {climbFree:0.0} at load 6 vs {climbFull:0.0} at load 9 (3 items) and {climbButtons:0.0} at load 9 (9 items); static lasted {1 / drainLight:0.0}s climbing light vs {1 / drainHeavy:0.0}s slowed");
        // Crawling: crouched, you fit under chairs, sofas and benches (and can't be got at there); standing, you don't.
        // Let go of crouch under one and you stay down until you've crawled back out.
        int crawlTries = 0, crawlIn = 0, standOut = 0, stayDown = 0, standUp = 0, kinds = 0;
        for (int i = 0; i < 6; i++)
        {
            var cw = new World(5100 + i, 3, 1, new Upgrades(), i % 2 == 1); var cl = cw.Level; var cp = cw.Players[0];
            cw.Vacuums.Clear(); cw.Dusters.Clear(); cw.Humans.Clear(); cw.Cats.Clear();
            var seats = cl.Solids.Where(s => MathF.Abs(s.B.Min.Y - Level.Gap) < .01f && s.B.Max.Y > Level.Gap + .5f && s.B.Max.X - s.B.Min.X > 1.5f && s.B.Max.Z - s.B.Min.Z > 1.5f).Take(8).ToList();
            kinds += seats.Select(s => MathF.Round(s.B.Max.Y, 1)).Distinct().Count();
            foreach (var s in seats)
            {
                var mid = (s.B.Min + s.B.Max) / 2; mid.Y = 0; float hx = (s.B.Max.X - s.B.Min.X) / 2, hz = (s.B.Max.Z - s.B.Min.Z) / 2;
                bool Under(Vector3 q) => MathF.Abs(q.X - mid.X) < hx - .3f && MathF.Abs(q.Z - mid.Z) < hz - .3f;
                foreach (var dir in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
                {
                    float reach = MathF.Abs(dir.X) > 0 ? hx : hz; var start = mid - dir * (reach + 1.3f) + new Vector3(0, .02f, 0);
                    bool free = true; for (float k = 0; k <= 1.3f - Player.R - .05f && free; k += .1f) free = !cl.Any(Physics.Body(start + dir * k, Player.R, Player.H));
                    if (!free) continue;
                    crawlTries++;
                    PlayerInput Go(Vector3 d, bool creep) => new() { Move = new(d.X, d.Z), Creep = creep };
                    void Run(PlayerInput pi, float secs) { for (int f = 0; f < secs * 60; f++) { cw.Update(new[] { pi }, 1 / 60f); cw.Events.Clear(); } }
                    cp.Pos = start; cp.Vel = default; cp.Creeping = false; Run(Go(dir, false), 1.6f);
                    if (!Under(cp.Pos) && !cp.Tucked) standOut++;
                    cp.Pos = start; cp.Vel = default;
                    for (int f = 0; f < 60 * 3; f++) { float left = Vector3.Dot(mid - cp.Pos, dir); cw.Update(new[] { Go(left > .2f ? dir : default, true) }, 1 / 60f); cw.Events.Clear(); }
                    if (Under(cp.Pos) && cp.Tucked) crawlIn++;
                    Run(Go(default, false), .5f);
                    if (cp.Creeping && cp.Tucked && !cw.Hit(cp, default, "the test", Ev.Peck, 0)) stayDown++; // and nothing can hit you under there
                    Run(Go(-dir, false), 3f);
                    if (!cp.Creeping && !cp.Tucked && !Under(cp.Pos)) standUp++;
                    break;
                }
            }
        }
        bool crawlOk = crawlTries >= 10 && kinds >= 2 && crawlIn == crawlTries && standOut == crawlTries && stayDown == crawlTries && standUp == crawlTries;
        Console.WriteLine($"Crawl: {(crawlOk ? "ok" : "FAILED")}, {crawlTries} chairs, sofas and benches: crawled under {crawlIn}, kept out standing {standOut}, stayed down under {stayDown}, stood up outside {standUp}");
        // The vacuum is low enough to drive under sofas, armchairs and benches (not chairs: too narrow between the legs),
        // and a bunny hiding under one gets hoovered up.
        int vacSeats = 0, vacUnder = 0, vacChairs = 0, vacChairsIn = 0, vacTries = 0, vacCaught = 0;
        for (int i = 0; i < 6; i++)
        {
            var vw = new World(5100 + i, 3, 1, new Upgrades(), i % 2 == 1); var vl = vw.Level; var vp = vw.Players[0];
            vw.Dusters.Clear(); vw.Humans.Clear(); vw.Cats.Clear(); var vac = vw.Vacuums[0]; vw.Vacuums.Clear(); vw.Vacuums.Add(vac);
            var under = vl.Solids.Where(s => MathF.Abs(s.B.Min.Y - Level.Gap) < .01f && s.B.Max.Y > Level.Gap + .5f && s.B.Max.X - s.B.Min.X > 1.5f && s.B.Max.Z - s.B.Min.Z > 1.5f && s.B.Max.Z < vl.HouseD).ToList();
            var tested = 0;
            foreach (var s in under)
            {
                var mid = (s.B.Min + s.B.Max) / 2; mid.Y = 0; var sz = s.B.Max - s.B.Min;
                bool chair = MathF.Abs(sz.X - Level.ChairW) < .01f && MathF.Abs(sz.Z - Level.ChairW) < .01f;
                bool free = vl.Free((int)mid.X, (int)mid.Z) && vl.Path(vl.Dock, mid).Count > 0;
                if (chair) { vacChairs++; if (free) vacChairsIn++; continue; }
                vacSeats++; if (free) vacUnder++;
                if (!free || tested >= 3) continue;
                tested++; vacTries++;
                vp.Pos = mid + new Vector3(0, .02f, 0); vp.Vel = default; vp.Creeping = true; vp.Captured = 0; vp.Out = false; vw.Lives = 9;
                vac.Pos = vl.NearestFree(mid + new Vector3(7, 0, 0)); vac.Stun = 0; vac.State = Vacuum.Mode.Patrol; vac.Alert = 0; vac.Hear(vw, mid);
                bool caught = false;
                for (int f = 0; f < 60 * 25 && !caught; f++)
                {
                    vw.Update(new[] { new PlayerInput { Creep = true } }, 1 / 60f);
                    caught = vw.Events.Any(e => e.Kind == Ev.Captured); vw.Events.Clear();
                    if (vac.State == Vacuum.Mode.Patrol && f % 120 == 0) vac.Hear(vw, mid); // keep it coming if it gives up
                }
                if (caught) vacCaught++; else Console.WriteLine($"  level {i}: the vacuum never got the bunny under the {(sz.Y > 2 ? "sofa or armchair" : "bench")} at {mid} (vacuum ended at {vac.Pos})");
                vp.Captured = 0; vp.Out = false;
            }
        }
        // Lower down, it still spots a bunny out in the open in front of it.
        int seenTries = 0, seenOk = 0;
        for (int i = 0; i < 6; i++)
        {
            var sw = new World(5200 + i, 3, 1, new Upgrades(), i % 2 == 1); sw.Dusters.Clear(); sw.Humans.Clear(); sw.Cats.Clear();
            var v = sw.Vacuums[0]; sw.Vacuums.Clear(); sw.Vacuums.Add(v); var sp = sw.Players[0]; var sl = sw.Level;
            foreach (var room in sl.Rooms.Take(4))
            {
                var a = sl.NearestFree(room.Centre); var dir = Vector3.UnitX; var b = a + dir * 6;
                if (sl.Any(Physics.Body(b + new Vector3(0, .02f, 0), Player.R, Player.H)) || !sl.Sees(a + new Vector3(0, .42f, 0), b + new Vector3(0, .5f, 0))) continue;
                seenTries++; v.Pos = a; v.Yaw = MathF.PI / 2; v.State = Vacuum.Mode.Search; v.Timer = 99; v.Alert = 0; sp.Pos = b + new Vector3(0, .02f, 0); sp.Vel = default;
                bool spot = false;
                for (int f = 0; f < 180 && !spot; f++) { v.Yaw = MathF.PI / 2; sw.Update(new PlayerInput[1], 1 / 60f); spot = v.State == Vacuum.Mode.Chase || v.Alert > .5f; sw.Events.Clear(); }
                if (spot) seenOk++;
            }
        }
        Console.WriteLine($"  vacuum eyesight: spotted {seenOk}/{seenTries} bunnies standing 6 ahead in the open");
        // The reboot button: a hop onto the red button stuns it; a short drop onto the rim doesn't; a long drop anywhere does.
        int btnHop = 0, btnRim = 0, btnHigh = 0, btnTries = 0;
        for (int i = 0; i < 6; i++)
        {
            var bw = new World(5300 + i, 3, 1, new Upgrades()); bw.Dusters.Clear(); bw.Humans.Clear(); bw.Cats.Clear();
            var v = bw.Vacuums[0]; bw.Vacuums.Clear(); bw.Vacuums.Add(v); var bp = bw.Players[0]; var bl = bw.Level;
            // a spot with nothing overhead, so the drops from above land on the vacuum and not a table beside it
            var at = Enumerable.Range(i, bl.Rooms.Count).Select(k => bl.NearestFree(bl.Rooms[k % bl.Rooms.Count].Centre))
                .FirstOrDefault(p => !bl.Any(Physics.Body(p + new Vector3(0, .02f, 0), 1.6f, Vacuum.Top + 6)), bl.NearestFree(bl.Rooms[i % bl.Rooms.Count].Centre));
            btnTries++;
            bool Stomped(Vector3 from, Vector2 move, bool hop)
            {
                v.Pos = at; v.Yaw = 0; v.Stun = 0; v.State = Vacuum.Mode.Search; v.Timer = 99; bp.Pos = from; bp.Vel = default; bp.Riding = null; bp.Captured = 0; bp.Shaken = 0; bw.Lives = 9;
                for (int f = 0; f < 120; f++)
                {
                    var inp = new PlayerInput { Move = f < 40 ? move : default, Jump = hop && f < 20, JumpPressed = hop && f == 1 };
                    bw.Update(new[] { inp }, 1 / 60f);
                    bool s = bw.Events.Any(e => e.Kind == Ev.Stomp); bw.Events.Clear(); if (s) return true;
                }
                return false;
            }
            if (Stomped(at + new Vector3(0, Vacuum.Top + 1, -.1f), default, false)) btnHop++;                       // a hop's worth of fall, onto the button
            if (!Stomped(at + new Vector3(.95f, Vacuum.Top + 1, 0), default, false)) btnRim++;            // same, onto the edge: no
            if (Stomped(at + new Vector3(.95f, Vacuum.Top + 4, 0), default, false)) btnHigh++;            // from high up, anywhere: yes
        }
        Console.WriteLine($"  reboot button: a hop onto it stunned {btnHop}/{btnTries}, onto the rim {btnTries - btnRim}/{btnTries}, a high drop onto the rim {btnHigh}/{btnTries}");
        bool btnOk = btnHop == btnTries && btnRim == btnTries && btnHigh == btnTries;
        bool vacOk = vacTries >= 6 && vacCaught == vacTries && vacUnder >= vacSeats * .8f && vacChairsIn == 0 && btnOk && seenOk >= seenTries * .9f && seenTries >= 6;
        Console.WriteLine($"Vacuum under: {(vacOk ? "ok" : "FAILED")}, drives under {vacUnder}/{vacSeats} sofas, armchairs and benches, {vacChairsIn}/{vacChairs} chairs; caught {vacCaught}/{vacTries} bunnies hiding under them");
        // Jamming: a vacuum that runs over loot on the floor swallows it and stalls (harmless meanwhile); the maid or guard
        // walks over, kneels to fix it, out pops the piece, and they put it back where it belongs.
        int jamTries = 0, jammed = 0, harmless = 0, fixedBy = 0, tidiedBack = 0; float fixMax = 0, jamTidyMax = 0;
        for (int i = 0; i < 6; i++)
        {
            var jw = new World(5400 + i, 3, 1, new Upgrades(), i % 2 == 1); jw.Dusters.Clear(); jw.Cats.Clear();
            var v = jw.Vacuums[0]; jw.Vacuums.Clear(); jw.Vacuums.Add(v); var jl = jw.Level; var jp = jw.Players[0]; var h = jw.Humans[0];
            var room = jl.Rooms.OrderByDescending(r => Vector3.Distance(r.Centre, h.Pos)).First();
            v.Pos = jl.NearestFree(room.Centre); v.Yaw = 0; v.Stun = 0;
            var piece = jw.Loots.Where(l => l.Home.Y > 1).OrderBy(l => Vector3.Distance(l.Home, v.Pos)).First();
            piece.Pos = v.Pos + new Vector3(0, 0, 1); piece.Vel = default; piece.Resting = true; jamTries++;
            jp.Pos = jl.Start; jw.Lives = 9; // out in the garden, out of everyone's way
            jw.Update(new PlayerInput[1], 1 / 60f); jw.Events.Clear();
            if (v.Jammed != piece || piece.Loose) { Console.WriteLine($"  level {i}: the vacuum didn't swallow the {piece.Def.Name}"); continue; }
            jammed++;
            // Stalled: it sits still and a bunny right next to it is safe.
            var at = v.Pos; jp.Pos = v.Pos + new Vector3(Vacuum.Radius + Player.R + .05f, .02f, 0); bool caught = false;
            for (int f = 0; f < 120; f++) { jw.Update(new PlayerInput[1], 1 / 60f); caught |= jw.Events.Any(e => e.Kind == Ev.Captured); jw.Events.Clear(); }
            if (!caught && Vector3.Distance(at, v.Pos) < .01f) harmless++;
            jp.Pos = jl.Start;
            float fixAt = -1, tidyAt = -1;
            for (int f = 0; f < 60 * 150 && tidyAt < 0; f++)
            {
                jw.Update(new PlayerInput[1], 1 / 60f);
                if (fixAt < 0 && jw.Events.Any(e => e.Kind == Ev.Fixed && e.Text.Contains("fixed"))) fixAt = f / 60f;
                jw.Events.Clear();
                if (fixAt >= 0 && piece.Pos == piece.Home && piece.Resting && piece.Carrier == null) tidyAt = f / 60f;
            }
            if (fixAt >= 0) { fixedBy++; fixMax = Math.Max(fixMax, fixAt); } else Console.WriteLine($"  level {i}: the {h.Name} never fixed the vacuum (vacuum at {v.Pos}, {h.Name} at {h.Pos}, {h.State})");
            if (tidyAt >= 0) { tidiedBack++; jamTidyMax = Math.Max(jamTidyMax, tidyAt); } else if (fixAt >= 0) Console.WriteLine($"  level {i}: the {piece.Def.Name} never went back (at {piece.Pos}, {h.Name} {h.State})");
        }
        bool jamOk = jamTries >= 6 && jammed == jamTries && harmless == jamTries && fixedBy == jamTries && tidiedBack >= jamTries - 1;
        Console.WriteLine($"Jam: {(jamOk ? "ok" : "FAILED")}, {jammed}/{jamTries} vacuums swallowed floor loot and stalled ({harmless} harmless meanwhile); the maid or guard fixed {fixedBy} (within {fixMax:0}s) and put {tidiedBack} pieces back (within {jamTidyMax:0}s)");
        bool onlineOk = Online();
        // People: the maid or guard can walk to every room, spots a bunny in plain view, and the swing lands.
        int stranded = 0;
        for (int i = 0; i < levels; i++)
        {
            var w = new World(1000 + i * 77, 1 + i % 9, 1, new Upgrades(), SiteOf(i)); var h = w.Humans[0];
            foreach (var r in w.Level.Rooms)
                if (w.Level.Path(h.Pos, w.Level.NearestFree(r.Centre, true), true).Count == 0) { stranded++; Console.WriteLine($"  level {i}: the {h.Name} can't walk to the {r.Name}"); }
        }
        bool peopleOk = stranded == 0;
        foreach (bool guard in new[] { false, true })
        {
            var w = new World(5, 4, 1, new Upgrades(), guard); w.Vacuums.Clear(); w.Dusters.Clear();
            var h = w.Humans[0]; var p = w.Players[0]; p.Inside = true;
            // Stand the bunny a few steps in front of them with an armful of loot, and keep it there.
            p.Pos = w.Level.NearestFree(h.Pos + h.Fwd * 3, false) + new Vector3(0, .05f, 0); var stand = p.Pos;
            var d = p.Pos - h.Pos; h.Yaw = MathF.Atan2(d.X, d.Z); h.State = Human.Mode.Pause; h.Timer = 99;
            foreach (var l in w.Loots.Take(3)) { l.Holder = p; l.Resting = false; p.Held.Add(l); }
            // The first hit should knock everything loose and cost nothing; back in front of them empty-handed, the next costs a life.
            int lives = w.Lives; bool seen = false, struck = false, caught = false; int livesAfterFirst = -1, heldAfterFirst = -1;
            for (int f = 0; f < 60 * 20 && !caught; f++)
            {
                if (p.Active && p.Captured <= 0 && (p.Vel.Y == 0 || f % 120 == 0)) { p.Pos = stand; p.Vel = default; }
                w.Update(new PlayerInput[1], 1 / 60f);
                foreach (var e in w.Events)
                {
                    seen |= e.Kind == Ev.Spotted;
                    if (e.Kind == Ev.Peck && !struck) { struck = true; livesAfterFirst = w.Lives; heldAfterFirst = p.Held.Count; h.State = Human.Mode.Pause; h.Timer = 99; }
                    caught |= e.Kind == Ev.Captured;
                }
                w.Events.Clear();
            }
            bool right = struck && livesAfterFirst == lives && heldAfterFirst == 0 && caught && w.Lives == lives - 1;
            if (!seen || !right) { peopleOk = false; Console.WriteLine($"  {h.Name}: spotted {seen}, first hit {struck} (lives {lives}->{livesAfterFirst}, holding {heldAfterFirst}), then caught {caught} (lives {w.Lives})"); }
        }
        // Left alone (nobody broke in), they sweep every room, and a stray dropped on the floor ends up back on display.
        float sweepMax = 0, tidyMax = 0;
        for (int i = 0; i < Math.Min(levels, 6); i++)
        {
            var w = new World(2000 + i * 53, 1 + i, 1, new Upgrades(), SiteOf(i)); w.Vacuums.Clear(); w.Dusters.Clear(); w.Cats.Clear(); var h = w.Humans[0]; // no cat to spot the bunny waiting in the garden and call them away
            // Knock the loot nearest the far end off its shelf onto the floor of another room.
            var room = w.Level.Rooms.OrderBy(r => Vector3.Distance(r.Centre, h.Pos)).ElementAt(w.Level.Rooms.Count / 2);
            var stray = w.Loots.OrderBy(l => Vector3.Distance(l.Home, room.Centre)).First();
            stray.Pos = w.Level.NearestFree(room.Centre, true) + new Vector3(.4f, .05f, .3f); stray.Resting = true;
            float swept = -1, tidied = -1;
            for (int f = 0; f < 60 * 400 && (swept < 0 || tidied < 0); f++)
            {
                w.Update(new PlayerInput[1], 1 / 60f); w.Events.Clear();
                if (swept < 0 && h.RoomsVisited == w.Level.Rooms.Count) swept = f / 60f;
                if (tidied < 0 && stray.Pos == stray.Home && stray.Carrier == null && stray.Resting) tidied = f / 60f;
            }
            if (swept < 0 || tidied < 0) { peopleOk = false; Console.WriteLine($"  level {i}: the {h.Name} visited {h.RoomsVisited}/{w.Level.Rooms.Count} rooms, stray {(tidied < 0 ? $"still at {stray.Pos}, home {stray.Home}" : "returned")}"); }
            sweepMax = MathF.Max(sweepMax, swept); tidyMax = MathF.Max(tidyMax, tidied);
        }
        // Missing loot: with nothing touched they suspect nothing; take three pieces and they notice the gaps and raise the alarm.
        int falseAlarms = 0; float noticeMax = 0, againMax = 0;
        for (int i = 0; i < Math.Min(levels, 6); i++)
        {
            var calm = new World(3000 + i * 41, 1 + i, 1, new Upgrades(), SiteOf(i)); calm.Vacuums.Clear(); calm.Dusters.Clear();
            for (int f = 0; f < 60 * 60; f++) { calm.Update(new PlayerInput[1], 1 / 60f); calm.Events.Clear(); }
            falseAlarms += calm.Humans[0].Suspicion;
            var w = new World(3000 + i * 41, 1 + i, 1, new Upgrades(), SiteOf(i)); w.Dusters.Clear(); w.Cats.Clear(); var h = w.Humans[0]; var thief = w.Players[0];
            // The bunny (still out in the garden, and with no cat about, so nobody chases it) has three pieces from the room furthest from the guard.
            var far = w.Level.Rooms.Where(r => w.Loots.Count(l => r.Contains(l.Home)) >= 3).OrderByDescending(r => Vector3.Distance(r.Centre, h.Pos)).First();
            foreach (var l in w.Loots.Where(l => far.Contains(l.Home)).Take(3)) { l.Holder = thief; l.Resting = false; thief.Held.Add(l); }
            float raised = -1;
            for (int f = 0; f < 60 * (int)World.NightLength && raised < 0; f++)
            {
                w.Update(new PlayerInput[1], 1 / 60f);
                foreach (var e in w.Events) if (e.Kind == Ev.Alarm) raised = f / 60f;
                w.Events.Clear();
            }
            if (raised < 0 || thief.Held.Count < 3) { peopleOk = false; Console.WriteLine($"  level {i}: within one night the {h.Name} noticed only {h.Suspicion}/3 gaps in the {far.Name}; unseen at {string.Join(", ", thief.Held.Where(l => !h.Noticed(l)).Select(l => l.Home))}"); }
            noticeMax = MathF.Max(noticeMax, raised);
            if (raised < 0) continue;
            // Three more from another room: that's six gaps, and the alarm should go off a second time (but not on a fourth or fifth).
            var next = w.Level.Rooms.Where(r => r != far && w.Loots.Count(l => r.Contains(l.Home) && l.Holder == null) >= 3).OrderByDescending(r => Vector3.Distance(r.Centre, h.Pos)).FirstOrDefault();
            if (next == null) continue;
            foreach (var l in w.Loots.Where(l => next.Contains(l.Home) && l.Holder == null).Take(3).ToList()) { l.Holder = thief; l.Resting = false; thief.Held.Add(l); }
            w.Time = World.NightLength; float again = -1; int early = 0;
            for (int f = 0; f < 60 * (int)World.NightLength && again < 0; f++)
            {
                w.Update(new PlayerInput[1], 1 / 60f);
                foreach (var e in w.Events) if (e.Kind == Ev.Alarm) { if (h.Suspicion >= 6) again = f / 60f; else early++; }
                w.Events.Clear();
            }
            if (again < 0 || early > 0 || h.Alarms != 2) { peopleOk = false; Console.WriteLine($"  level {i}: second alarm {again:0}s after taking three from the {next.Name}; {h.Suspicion} gaps noticed, {h.Alarms} alarms, {early} too early"); }
            againMax = MathF.Max(againMax, again);
        }
        if (falseAlarms > 0) { peopleOk = false; Console.WriteLine($"  {falseAlarms} spots wrongly noticed as empty on undisturbed nights"); }
        Console.WriteLine($"Missing: {(falseAlarms == 0 ? "no false alarms" : "FALSE ALARMS")}, three gaps found and the alarm raised within {noticeMax:0}s, three more and it went off again within {againMax:0}s");
        Console.WriteLine($"People: {(peopleOk ? "ok" : "FAILED")}, every room walkable in {levels} levels; a first hit from the maid or guard drops all your loot, the next costs a life; whole map swept within {sweepMax:0}s, strays put back within {tidyMax:0}s");
        // Views: nothing taller than a window's or hung picture's bottom edge stands in front of it.
        int blocked = 0, windows = 0, hung = 0, dropped = 0;
        for (int i = 0; i < levels; i++)
        {
            var lv = new Level(700 + i * 37, 1 + i % 9, SiteOf(i));
            foreach (var v in lv.Views)
            {
                if (v.Off) { dropped++; continue; }
                if (v.Window) windows++; else hung++;
                float d0 = MathF.Min(v.Face, v.Face + v.Inward * Level.ViewDepth), d1 = MathF.Max(v.Face, v.Face + v.Inward * Level.ViewDepth);
                foreach (var s in lv.Standing)
                {
                    if (MathF.Abs(s.Base - v.Base) > 1) continue; // another storey
                    bool front = v.AlongX ? s.X0 < v.A1 && s.X1 > v.A0 && s.Z0 < d1 && s.Z1 > d0 : s.Z0 < v.A1 && s.Z1 > v.A0 && s.X0 < d1 && s.X1 > d0;
                    if (front && s.Top > v.Y0 + .1f) { blocked++; if (blocked <= 4) Console.WriteLine($"  level {i}: something {s.Top:0.0} tall stands in front of a {(v.Window ? "window" : "picture")} at {v.A0:0.0}-{v.A1:0.0} on the wall at {v.Face:0.0}"); }
                }
            }
        }
        Console.WriteLine($"Views: {(blocked == 0 ? "ok" : "FAILED")}, {windows} windows and {hung} pictures in clear view across {levels} levels ({dropped} pictures left off where a fireplace or other feature stands)");
        // Kitchen and bathroom: every house has both, behind real walls. The kitchen is at the back with the cat flap and has
        // only doorways; the bathroom is off the street front with a single door, into a bedroom.
        int roomFails = 0, kSpots = 0, bSpots = 0, houses = 0;
        void RoomFail(string s) { roomFails++; if (roomFails <= 6) Console.WriteLine("  " + s); }
        for (int i = 0; i < Math.Max(levels, 12); i++)
        {
            int night = 1 + i % 9; var lv = new Level(1300 + i * 29, night, false); houses++;
            var k = lv.Kitchen; var b = lv.Bathroom;
            if (k == null || b == null) { RoomFail($"house {i}: no kitchen or bathroom"); continue; }
            if (k.Row != 0 || !k.Contains(new(lv.BackX, 0, 2), .1f)) RoomFail($"house {i}: the kitchen isn't at the back with the cat flap");
            if (b.Front || b == k) RoomFail($"house {i}: the bathroom is on the street front");
            var (kd, ko) = lv.Joins(k); var (bd, bo) = lv.Joins(b);
            if (ko > 0 || kd == 0) RoomFail($"house {i}: the kitchen has {kd} doors and {ko} open walls");
            if (bo > 0 || bd != 1) RoomFail($"house {i}: the bathroom has {bd} doors and {bo} open walls");
            var bedNext = lv.Rooms.Any(r => r.T.Feature == Piece.Bed && r.Floor == b.Floor && Math.Abs(r.Col - b.Col) + Math.Abs(r.Row - b.Row) == 1);
            if (!bedNext) RoomFail($"house {i}: no bedroom beside the bathroom");
            kSpots += lv.Spots.Count(s => k.Contains(s)); bSpots += lv.Spots.Count(s => b.Contains(s));
            if (lv.Rooms.Count != lv.Rooms.Select(r => r.Name).Distinct().Count()) RoomFail($"house {i}: two rooms share a name");
        }
        if (new Level(5, 3, true).Kitchen != null) RoomFail("the museum has a kitchen");
        // The museum vault: at the back, one doorway (its door ajar) into the gallery in front, never a way in from outside,
        // and stocked with nothing but vault treasures.
        int vaultLoot = 0, museums = 0;
        for (int i = 0; i < Math.Max(levels / 2, 8); i++)
        {
            var mw = new World(1700 + i * 31, 1 + i % 9, 1 + i % 4, new Upgrades(), true); var lv = mw.Level; var v = lv.Vault; museums++;
            if (v == null) { RoomFail($"museum {i}: no vault"); continue; }
            if (v.Row != 0 || v.Name != "Vault") RoomFail($"museum {i}: the vault isn't a back room");
            var (vd, vo) = lv.Joins(v); if (vd != 1 || vo != 0) RoomFail($"museum {i}: the vault has {vd} doors and {vo} open walls");
            if (v.Contains(new(lv.BackX, 0, 2), .1f) || v.Contains(new(lv.SideAt - lv.SideOut, 0, lv.SideZ), .1f) || lv.VentRoom == v) RoomFail($"museum {i}: a way in or the vent is in the vault");
            if (lv.Views.Any(w => !w.Off && v.Contains(w.AlongX ? new(w.A0 / 2 + w.A1 / 2, w.Base, w.Face + w.Inward) : new(w.Face + w.Inward, w.Base, w.A0 / 2 + w.A1 / 2)))) RoomFail($"museum {i}: a window or painting in the vault");
            var inside = mw.Loots.Where(l => v.Contains(l.Home)).ToList(); vaultLoot += inside.Count;
            if (inside.Count < 3) RoomFail($"museum {i}: only {inside.Count} pieces in the vault");
            if (inside.Any(l => !Catalogue.Vault.Contains(l.Def)) || mw.Loots.Any(l => !v.Contains(l.Home) && Catalogue.Vault.Contains(l.Def))) RoomFail($"museum {i}: vault treasure in the wrong place");
        }
        // Santa's workshop: the tree is always up, no kitchen, bathroom or vault, nothing but toys to steal, and the head elf on duty.
        int shops = 0, trees = 0, toySpots = 0;
        for (int i = 0; i < Math.Max(levels / 2, 8); i++)
        {
            var sw = new World(2600 + i * 37, 1 + i % 9, 1 + i % 4, new Upgrades(), Site.Workshop); var lv = sw.Level; shops++;
            var tree = lv.Rooms.FirstOrDefault(r => r.T.Centre == Centre.Tree);
            if (lv.Rooms.Count(r => r.T.Centre == Centre.Tree) != 1 || lv.Rooms.Count(r => r.T.Tiles) > 1) RoomFail($"workshop {i}: {lv.Rooms.Count(r => r.T.Centre == Centre.Tree)} tree rooms, {lv.Rooms.Count(r => r.T.Tiles)} kitchens");
            if (tree == null) RoomFail($"workshop {i}: no tree room");
            else if (lv.Solids.Any(s => tree.Contains(s.B.Min + (s.B.Max - s.B.Min) / 2) && s.B.Max.Y > 11 && s.B.Max.Y < 12 && s.B.Max.X - s.B.Min.X < 2.6f)) trees++;
            if (lv.Kitchen != null || lv.Bathroom != null || lv.Vault != null) RoomFail($"workshop {i}: has a kitchen, bathroom or vault");
            if (!lv.Entries.Any(e => e.Name == "LETTER SLOT") || !lv.Entries.Any(e => e.Name == "ELF FLAP")) RoomFail($"workshop {i}: the ways in aren't named for the workshop");
            if (sw.Loots.Any(l => !Catalogue.Workshop.Contains(l.Def))) RoomFail($"workshop {i}: loot that isn't a toy");
            if (sw.Humans.Count == 0 || sw.Humans.Any(h => !h.Elf || h.Name != "head elf")) RoomFail($"workshop {i}: no head elf on duty");
            if (lv.Rooms.Count != lv.Rooms.Select(r => r.Name).Distinct().Count()) RoomFail($"workshop {i}: two rooms share a name");
            toySpots += lv.Spots.Count;
        }
        if (trees < shops) RoomFail($"workshop: the tree only stood in {trees} of {shops} workshops");
        Console.WriteLine($"Rooms: {(roomFails == 0 ? "ok" : "FAILED")}, a walled-in kitchen and bathroom in all {houses} houses ({kSpots / houses} and {bSpots / houses} loot spots in them on average), a vault in all {museums} museums holding {vaultLoot / Math.Max(1, museums)} treasures on average, and the tree in {trees} of {shops} workshops ({toySpots / shops} loot spots)");
        // Entries: from the lawn in front of every way in, walking at it (climbing where needed) gets a bunny inside.
        int shut = 0, tried = 0;
        for (int i = 0; i < levels; i++)
        {
            var ew = new World(900 + i * 41, 1 + i % 9, 1, new Upgrades(), SiteOf(i)); ew.Vacuums.Clear(); ew.Humans.Clear(); var ep = ew.Players[0];
            foreach (var (pos, name) in ew.Level.Entries)
            {
                tried++;
                // which way is in: towards the nearest point inside the house
                var lv = ew.Level; var inner = new Vector3(Math.Clamp(pos.X, 1, lv.W - 1), 0, Math.Clamp(pos.Z, 1, lv.HouseD - 1));
                var dir = Vector3.Normalize(new Vector3(inner.X - pos.X, 0, inner.Z - pos.Z));
                // Windows are reached from the water butt, bin, urn or crates below them: start on top of it, as a player would.
                bool high = pos.Y > 6;
                bool got = false;
                foreach (var from in high ? new[] { 1.3f, 1.8f, 2.3f } : new[] { 3.5f })
                {
                    ep.Pos = new Vector3(pos.X, high ? 4.2f : .1f, pos.Z) - dir * from; ep.Vel = default; ep.Static = 1; ep.Climbing = false; ep.Inside = false;
                    for (int f = 0; f < 60; f++) { ep.Update(ew, default, 1 / 60f); ew.Events.Clear(); } // settle on top
                    for (int f = 0; f < 600 && !got; f++)
                    {
                        ep.Update(ew, new PlayerInput { Move = new(dir.X, dir.Z), Jump = f % 90 < 70, JumpPressed = f % 90 == 0 }, 1 / 60f); ew.Events.Clear();
                        got = lv.Inside(ep.Pos);
                    }
                    if (got) break;
                }
                if (!got) { shut++; Console.WriteLine($"  level {i}: couldn't get in through the {name} (stuck at {ep.Pos})"); }
            }
        }
        Console.WriteLine($"Entries: {(shut == 0 ? "ok" : "FAILED")}, {tried - shut}/{tried} ways in usable across {levels} levels");
        // Trash can: every level has one out front, clear of the ways in; a caught bunny lands beside it, outside, with room
        // for four, and can walk from there back out to the garden gate.
        int binBad = 0, binFar = 0; float binMin = 1e9f;
        for (int i = 0; i < levels; i++)
        {
            var bw = new World(900 + i * 41, 1 + i % 9, 4, new Upgrades(), SiteOf(i)); bw.Vacuums.Clear(); bw.Humans.Clear(); bw.Cats.Clear(); bw.Dusters.Clear();
            var lv = bw.Level; string? why = null;
            float away = Math.Min(MathF.Abs(lv.Bin.X - lv.DoorX), MathF.Abs(lv.Bin.X - lv.WindowX)); binMin = Math.Min(binMin, away);
            if (lv.Bin.Z < lv.HouseD + 1 || lv.Inside(lv.BinSpawn)) why = "it's not outside";
            else if (lv.Entries.Any(e => Vector2.Distance(new(e.Pos.X, e.Pos.Z), new(lv.Bin.X, lv.Bin.Z)) < 5)) why = "it's in front of a way in";
            var p = bw.Players[3]; bw.Lives = 9; bw.Capture(p, "test");
            for (int f = 0; f < 200; f++) { bw.Update(new PlayerInput[4], 1 / 60f); bw.Events.Clear(); }
            if (why == null && (Vector3.Distance(p.Pos, lv.BinSpawn) > 2.5f || lv.Inside(p.Pos) || !p.Active)) why = $"the bunny came back at {p.Pos}, not by the can at {lv.BinSpawn}";
            if (why == null) foreach (var q in bw.Players) { q.Pos = lv.BinSpawn + new Vector3((q.Id - 1.5f) * .9f, 0, 0); if (lv.Any(Physics.Body(q.Pos + new Vector3(0, .05f, 0), Player.R, Player.H))) why = "no room for four bunnies beside it"; }
            if (why == null)
            {
                p.Pos = lv.BinSpawn; bool home = false;
                for (int f = 0; f < 3600 && !home; f++)
                {
                    var d = lv.Start - p.Pos; var m = Vector2.Normalize(new(d.X, d.Z));
                    var inp = new PlayerInput[4]; inp[3] = new PlayerInput { Move = m, Jump = f % 60 < 30, JumpPressed = f % 60 == 0 };
                    bw.Update(inp, 1 / 60f); bw.Events.Clear(); home = new Vector2(d.X, d.Z).Length() < 2;
                }
                if (!home) { binFar++; why = $"couldn't walk from the can to the gate (stuck at {p.Pos})"; }
            }
            if (why != null) { binBad++; Console.WriteLine($"  level {i}{(lv.Museum ? " (museum)" : "")}: trash can at {lv.Bin}: {why}"); }
        }
        Console.WriteLine($"Trash can: {(binBad == 0 ? "ok" : "FAILED")}, {levels - binBad}/{levels} levels have one out front that a caught bunny lands beside (at least {binMin:0.0} from the door and window)");
        // The cat: over one night it gets round (nearly) every room and patch of garden, going in and out of the house; a bunny
        // it spots gets stalked and pounced on (and loses loot); one up high only gets yowled at.
        bool catOk = true; float catCover = 1, catTime = 0; int catCross = 99;
        for (int i = 0; i < Math.Min(levels, 6); i++)
        {
            var cw = new World(1500 + i * 61, 1 + i, 1, new Upgrades(), SiteOf(i)); cw.Vacuums.Clear(); cw.Humans.Clear(); cw.Dusters.Clear();
            var lurker = cw.Players[0]; var cat = cw.Cats[0]; float covered = -1; // the bunny waits down the vent, out of sight
            for (int f = 0; f < 60 * (int)World.NightLength; f++)
            {
                lurker.Pos = cw.Level.Vent + new Vector3(0, .1f, 0); lurker.Vel = default;
                cw.Update(new PlayerInput[1], 1 / 60f); cw.Events.Clear();
                if (covered < 0 && cat.ZonesVisited >= cat.ZoneCount * .9f && cat.Crossings >= 2) covered = f / 60f;
            }
            float frac = cat.ZonesVisited / (float)cat.ZoneCount; catCover = MathF.Min(catCover, frac); catCross = Math.Min(catCross, cat.Crossings); catTime = MathF.Max(catTime, covered);
            if (covered < 0) { catOk = false; Console.WriteLine($"  level {i}: the cat covered {cat.ZonesVisited}/{cat.ZoneCount} areas and went in or out {cat.Crossings} times in a night (never got to {string.Join(", ", cat.Unvisited)}; ended at {cat.Pos}, {cat.State})"); }
        }
        int pounced = 0, yowled = 0, highPounced = 0, climbedTo = 0, perches = 0;
        for (int i = 0; i < 6; i++)
        {
            var cw = new World(1700 + i * 29, 3, 1, new Upgrades(), SiteOf(i)); cw.Vacuums.Clear(); cw.Humans.Clear(); cw.Dusters.Clear();
            var cat = cw.Cats[0]; var p = cw.Players[0];
            // A bunny on the floor a few strides in front of it, carrying three things.
            // (In front of it if there's a clear spot there, else turned to face the first clear spot round about.)
            Vector3 spot = cat.Pos; float yaw0 = cat.Yaw;
            for (int k = 0; k < 16 && spot == cat.Pos; k++)
            {
                cat.Yaw = yaw0 + (k % 2 == 0 ? 1 : -1) * ((k + 1) / 2) * MathF.PI / 8;
                for (float d = 6; d > 3; d -= .5f) { var q = cat.Pos + cat.Fwd * d; if (cw.Level.CatFree(q) && cw.Level.Sees(cat.Eye, q + new Vector3(0, .45f, 0))) { spot = q; break; } }
            }
            if (spot == cat.Pos) { cat.Yaw = yaw0 + MathF.PI; spot = cat.Pos + cat.Fwd * 4; }
            p.Pos = new(spot.X, spot.Y + .02f, spot.Z); p.Vel = default;
            for (int k = 0; k < 3; k++) { var l = new Loot { Def = Catalogue.All[0], Holder = p, Resting = false }; cw.Loots.Add(l); p.Held.Add(l); }
            bool hit = false;
            for (int f = 0; f < 60 * 20 && !hit; f++) { cw.Update(new PlayerInput[1], 1 / 60f); hit = cw.Events.Any(e => e.Kind == Ev.Pounce); cw.Events.Clear(); }
            if (hit && p.Held.Count < 3) pounced++;
            // Now up on furniture out of reach from the floor but within a leap: it should bound up after the bunny and pounce.
            var tall = cw.Level.Solids.Where(s => cw.Level.Above(s.B.Max) > 4.8f && cw.Level.Above(s.B.Max) < Cat.LeapUp - .2f && s.B.Max.X - s.B.Min.X > 1.5f && s.B.Max.Z - s.B.Min.Z > 1.5f && cw.Level.Inside(s.B.Min) && cw.Level.Inside(s.B.Max))
                .OrderBy(s => Vector3.Distance((s.B.Min + s.B.Max) / 2, cat.Pos)).ToList();
            foreach (var s in tall)
            {
                var c = (s.B.Min + s.B.Max) / 2; var top = new Vector3(c.X, s.B.Max.Y + .02f, c.Z);
                if (cw.Level.Any(Physics.Body(top, Player.R, Player.H))) continue;
                // The cat a couple of strides away on the same side of the walls (a short walk, not round through the cat flap).
                Vector3? beside = null;
                foreach (var off in new[] { new Vector3(2.5f, 0, 0), new Vector3(-2.5f, 0, 0), new Vector3(0, 0, 2.5f), new Vector3(0, 0, -2.5f), new Vector3(3.5f, 0, 0), new Vector3(-3.5f, 0, 0), new Vector3(0, 0, 3.5f), new Vector3(0, 0, -3.5f) })
                {
                    var q = cw.Level.CatNearestFree(c + off); var route = cw.Level.CatPath(q, cw.Level.CatNearestFree(c));
                    if (cw.Level.Inside(q) && route.Count > 0 && route.Count < 9) { beside = q; break; }
                }
                if (beside == null) continue;
                p.Pos = top; p.Vel = default; p.Captured = 0; p.Shaken = 0;
                var near = beside.Value; cat.Pos = near; cat.Base = near.Y; cat.Ground = 0; cat.Yaw = MathF.Atan2(c.X - near.X, c.Z - near.Z); cat.Notice(p); // it watched the bunny climb up there
                int climbs0 = cat.Climbs; bool up = false;
                for (int f = 0; f < 60 * 10 && !up; f++)
                {
                    if (p.Pos.Y < top.Y - .5f) break;  // knocked off
                    p.Vel = new(0, MathF.Min(0, p.Vel.Y), 0);
                    cw.Update(new PlayerInput[1], 1 / 60f);
                    up = cw.Events.Any(e => e.Kind == Ev.Pounce); cw.Events.Clear();
                }
                perches++; if (up && cat.Climbs > climbs0) climbedTo++;
                break;
            }
            // And hovering high over open floor, with nothing to climb: it can only sit underneath and yowl.
            {
                var open = cw.Level.CatNearestFree(cw.Level.Start + new Vector3(4, 0, -4));
                var sky = new Vector3(open.X, 14, open.Z);
                cat.Pos = cw.Level.CatNearestFree(open + new Vector3(2, 0, 0)); cat.Base = cat.Pos.Y; cat.Ground = 0; cat.State = Cat.Mode.Chase; cat.Alert = 1; cat.Timer = 3; cat.Yaw = MathF.Atan2(open.X - cat.Pos.X, open.Z - cat.Pos.Z);
                bool meow = false, jumped = false;
                for (int f = 0; f < 60 * 6; f++)
                {
                    p.Pos = sky; p.Vel = default; p.Captured = 0; p.Shaken = 0;
                    cw.Update(new PlayerInput[1], 1 / 60f);
                    meow |= cw.Events.Any(e => e.Kind == Ev.Meow) && cat.State == Cat.Mode.Watch; jumped |= cw.Events.Any(e => e.Kind == Ev.Pounce); cw.Events.Clear();
                }
                if (meow) yowled++; if (jumped) highPounced++;
            }
        }
        // Its meow calls whoever's on duty, from anywhere in the house, and never the vacuums: only a person calls them.
        int called = 0, vacCalled = 0, callTrials = 0;
        for (int i = 0; i < 6; i++)
        {
            var cw = new World(1900 + i * 31, 3, 1, new Upgrades(), SiteOf(i)); cw.Dusters.Clear();
            var cat = cw.Cats[0]; var p = cw.Players[0]; var h = cw.Humans[0];
            // The cat somewhere well away from the person, staring up at a bunny hovering out of reach.
            var spot = cw.Level.CatZones().Select(z => cw.Level.CatNearestFree(new Vector3((z.X0 + z.X1) / 2, z.Y, (z.Z0 + z.Z1) / 2)))
                .OrderByDescending(q => Vector3.Distance(q, h.Pos)).First();
            cat.Pos = spot; cat.Base = spot.Y; cat.Ground = 0; p.Pos = spot + new Vector3(0, 14, 0); p.Vel = default; p.Inside = cw.Level.Inside(spot);
            foreach (var v in cw.Vacuums) { v.State = Vacuum.Mode.Patrol; v.Alert = 0; }
            cat.State = Cat.Mode.Chase; cat.Alert = 1; cat.Timer = 3;
            bool meowed = false, came = false, vac = false;
            for (int f = 0; f < 60 * 4; f++)
            {
                p.Pos = spot + new Vector3(0, 14, 0); p.Vel = default;
                cw.Update(new PlayerInput[1], 1 / 60f);
                meowed |= cw.Events.Any(e => e.Kind == Ev.Meow); cw.Events.Clear();
                if (meowed) { came |= h.State == Human.Mode.Investigate; vac |= cw.Vacuums.Any(v => v.State is Vacuum.Mode.Investigate); }
            }
            if (!meowed) continue;
            callTrials++; if (came) called++; if (vac) vacCalled++;
        }
        if (callTrials < 4 || called < callTrials || vacCalled > 0) { catOk = false; Console.WriteLine($"  cat: meowed in {callTrials}/6 trials, the person came {called} times, a vacuum came {vacCalled} times"); }
        if (pounced < 5 || highPounced > 0 || yowled < 4 || climbedTo < perches - 1 || perches < 3) { catOk = false; Console.WriteLine($"  cat: pounced on {pounced}/6 bunnies on the floor, climbed up to {climbedTo}/{perches} up on furniture, yowled at {yowled}/6 out of reach, pounced on {highPounced} out of reach"); }
        Console.WriteLine($"Cat: {(catOk ? "ok" : "FAILED")}, covered at least {catCover:P0} of the grounds and went in and out {catCross}+ times a night (90% and 2 crossings within {catTime:0}s); pounced on {pounced}/6 bunnies on the floor, climbed up after {climbedTo}/{perches} on furniture, yowled at {yowled}/6 out of reach; its meow fetched the person {called}/{callTrials} times and the vacuums {vacCalled}");
        // Lips: climbing a chair (seat over its legs) or a museum plinth (top slab over its column) from any side gets
        // you on top, rather than stuck under the overhang.
        int lipTries = 0, lipStuck = 0;
        for (int i = 0; i < levels; i++)
        {
            bool museum = i % 3 == 2;
            var lw = new World(1200 + i * 53, 1 + i % 9, 1, new Upgrades(), museum); lw.Vacuums.Clear(); lw.Humans.Clear(); lw.Dusters.Clear(); var lp = lw.Players[0]; var lv = lw.Level;
            // chair seats are ChairW square and .3 thick; plinth tops 2.4 square and .2 thick at 3.4
            var tops = lv.Solids.Where(s => { var z = s.B.Max - s.B.Min; return museum
                ? MathF.Abs(z.X - 2.4f) < .01f && MathF.Abs(z.Z - 2.4f) < .01f && MathF.Abs(s.B.Min.Y - 3.4f) < .01f && MathF.Abs(z.Y - .2f) < .01f
                : MathF.Abs(z.X - Level.ChairW) < .01f && MathF.Abs(z.Z - Level.ChairW) < .01f && MathF.Abs(s.B.Min.Y - (Level.ChairSeat - .3f)) < .01f && MathF.Abs(z.Y - .3f) < .01f; }).Take(6).ToList();
            foreach (var top in tops)
            {
                var c = (top.B.Min + top.B.Max) / 2; float half = (top.B.Max.X - top.B.Min.X) / 2;
                foreach (var d in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
                {
                    var start = new Vector3(c.X, .02f, c.Z) + d * (half + Player.R + .4f);
                    if (lv.Any(Physics.Body(start + new Vector3(0, .05f, 0), Player.R + .3f, 6))) continue; // something else in the way
                    lipTries++; lp.Pos = start; lp.Vel = default; lp.Static = 1; lp.Climbing = false; lp.Grounded = true;
                    bool up = false; float peak = 0;
                    for (int f = 0; f < 240 && !up; f++)
                    {
                        peak = MathF.Max(peak, lp.Pos.Y);
                        lp.Update(lw, new PlayerInput { Move = new(-d.X, -d.Z), Jump = true, JumpPressed = f == 0 }, 1 / 60f); lw.Events.Clear();
                        up = lp.Grounded && lp.Pos.Y > top.B.Max.Y - .05f;
                    }
                    up |= peak > top.B.Max.Y + .5f; // up and over a chair back counts: holding forward carries you off the far side
                    if (!up) { lipStuck++; if (lipStuck <= 4) Console.WriteLine($"  level {i}: stuck climbing a {(museum ? "plinth" : "chair")} from {d}, at {lp.Pos} (top {top.B.Max.Y:0.00})"); }
                }
            }
        }
        Console.WriteLine($"Lips: {(lipStuck == 0 ? "ok" : "FAILED")}, {lipTries - lipStuck}/{lipTries} climbs onto chairs and plinths made it to the top");
        // Flicker: two differently coloured boxes with same-facing faces on one plane fight over the depth buffer.
        int fights = 0;
        for (int i = 0; i < Math.Min(levels, 9); i++)
        {
            var lv = new Level(500 + i * 31, 1 + i, SiteOf(i)); var found = ZFights(lv); fights += found.Count;
            foreach (var f in found.Take(4)) Console.WriteLine($"  level {i}{(lv.Museum ? " (museum)" : "")}: z-fight at {f}");
        }
        Console.WriteLine($"Flicker: {(fights == 0 ? "ok" : "FAILED")}, {fights} coplanar overlaps");
        return bad == 0 && ok && loadOk && crawlOk && vacOk && jamOk && onlineOk && sparkOk && lootOk && peopleOk && blocked == 0 && roomFails == 0 && shut == 0 && binBad == 0 && lipStuck == 0 && catOk && fights == 0 ? 0 : 1;
    }

    /// <summary>Pairs of axis-aligned boxes whose same-facing faces share a plane and overlap, in different colours.</summary>
    public static List<string> ZFights(Level lv)
    {
        var boxes = lv.Prims.Where(p => p.Kind == Shape.Box && p.Rot == default).Select(p => (Min: p.C - p.S / 2, Max: p.C + p.S / 2, p.Color)).ToList();
        const float Cell = 2, Eps = .002f, Area = .02f;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < boxes.Count; i++)
            for (int x = (int)MathF.Floor(boxes[i].Min.X / Cell); x <= (int)MathF.Floor(boxes[i].Max.X / Cell); x++)
                for (int z = (int)MathF.Floor(boxes[i].Min.Z / Cell); z <= (int)MathF.Floor(boxes[i].Max.Z / Cell); z++)
                { if (!grid.TryGetValue((x, z), out var l)) grid[(x, z)] = l = new(); l.Add(i); }
        var seen = new HashSet<(int, int)>(); var res = new List<string>();
        static float C(Vector3 v, int a) => a == 0 ? v.X : a == 1 ? v.Y : v.Z;
        foreach (var l in grid.Values)
            for (int u = 0; u < l.Count; u++) for (int v = u + 1; v < l.Count; v++)
            {
                int a = Math.Min(l[u], l[v]), b = Math.Max(l[u], l[v]); var A = boxes[a]; var B = boxes[b];
                if (A.Color == B.Color || !seen.Add((a, b))) continue;
                for (int ax = 0; ax < 3; ax++)
                {
                    bool hi = MathF.Abs(C(A.Max, ax) - C(B.Max, ax)) < Eps, lo = MathF.Abs(C(A.Min, ax) - C(B.Min, ax)) < Eps;
                    if (!hi && !lo) continue;
                    int p = (ax + 1) % 3, q = (ax + 2) % 3;
                    float op = MathF.Min(C(A.Max, p), C(B.Max, p)) - MathF.Max(C(A.Min, p), C(B.Min, p));
                    float oq = MathF.Min(C(A.Max, q), C(B.Max, q)) - MathF.Max(C(A.Min, q), C(B.Min, q));
                    // Faces on the floor (y = 0 bottoms) are never seen.
                    if (ax == 1 && lo && !hi && MathF.Abs(C(A.Min, 1)) < .3f) continue;
                    if (op <= Area || oq <= Area) continue;
                    // A face is hidden when some other box fills the space just in front of the whole shared patch.
                    float P = hi ? C(A.Max, ax) : C(A.Min, ax);
                    float p0 = MathF.Max(C(A.Min, p), C(B.Min, p)), p1 = MathF.Min(C(A.Max, p), C(B.Max, p));
                    float q0 = MathF.Max(C(A.Min, q), C(B.Min, q)), q1 = MathF.Min(C(A.Max, q), C(B.Max, q));
                    // Collision solids count too: the camera never gets inside a wall.
                    bool Covers(Vector3 mn, Vector3 mx) =>
                        (hi ? C(mn, ax) <= P + Eps && C(mx, ax) > P + Eps : C(mx, ax) >= P - Eps && C(mn, ax) < P - Eps) &&
                        C(mn, p) <= p0 + Eps && C(mx, p) >= p1 - Eps && C(mn, q) <= q0 + Eps && C(mx, q) >= q1 - Eps;
                    bool hidden = l.Any(k => k != a && k != b && Covers(boxes[k].Min, boxes[k].Max)) || lv.Solids.Any(s => Covers(s.B.Min, s.B.Max));
                    if (!hidden)
                    {   // Or covered by several boxes together: every sample just in front of the patch is inside something.
                        hidden = true;
                        for (int si = 0; si < 9 && hidden; si++)
                        {
                            float[] fr = { .15f, .53f, .85f }; // off-centre, so samples don't land exactly on a box boundary
                            float sp = p0 + (p1 - p0) * fr[si % 3], sq = q0 + (q1 - q0) * fr[si / 3];
                            var pt = new float[3]; pt[ax] = P + (hi ? .006f : -.006f); pt[p] = sp; pt[q] = sq; var v3 = new Vector3(pt[0], pt[1], pt[2]);
                            bool In(Vector3 mn, Vector3 mx) => v3.X > mn.X && v3.X < mx.X && v3.Y > mn.Y && v3.Y < mx.Y && v3.Z > mn.Z && v3.Z < mx.Z;
                            var near = grid.TryGetValue(((int)MathF.Floor(v3.X / Cell), (int)MathF.Floor(v3.Z / Cell)), out var nl) ? nl : l;
                            hidden = near.Any(k => k != a && k != b && In(boxes[k].Min, boxes[k].Max)) || lv.Solids.Any(s => In(s.B.Min, s.B.Max));
                        }
                    }
                    if (!hidden) { res.Add($"{(A.Min + A.Max) / 2:0.00} size {A.Max - A.Min:0.00} #{A.Color:X8} / {(B.Min + B.Max) / 2:0.00} size {B.Max - B.Min:0.00} #{B.Color:X8} {"xyz"[ax]}{(hi ? "+" : "-")}"); break; }
                }
            }
        return res;
    }

    /// <summary>Online play over loopback: only the right room and password get in, four players at most, everyone's copy of
    /// the world matches the host's, guests' controls move their bunnies, a tampered message gets the sender cut off, and
    /// someone dropping out is taken out of the night.</summary>
    static bool Online()
    {
        string why = ""; bool ok = true; void Fail(string s) { ok = false; why += (why == "" ? "" : "; ") + s; }
        HostSession? host = null; var guests = new List<ClientSession>();
        try
        {
            host = new HostSession("Attic Heist", "dusty-bunny-42", 0, loopbackOnly: true); int port = host.Net.Port;
            string Refused(string room, string pw) { try { SecureLink.Connect("127.0.0.1", port, room, pw).Close(); return ""; } catch (IOException e) { return e.Message; } }
            string badPw = Refused("Attic Heist", "dusty-bunny-43"), badRoom = Refused("Cellar Heist", "dusty-bunny-42");
            if (!badPw.Contains("Wrong")) Fail($"wrong password: '{badPw}'"); if (!badRoom.Contains("Wrong")) Fail($"wrong room: '{badRoom}'");
            for (int i = 0; i < 3; i++) guests.Add(new ClientSession(SecureLink.Connect("127.0.0.1", port, i == 1 ? "  attic heist " : "Attic Heist", "dusty-bunny-42"), "127.0.0.1"));
            var t0 = DateTime.UtcNow; while (host.Guests < 3 && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(5)) Thread.Sleep(10);
            var stray = new List<Event>();
            // A fifth player gets through the handshake, then is told the game is full.
            var fifth = new ClientSession(SecureLink.Connect("127.0.0.1", port, "Attic Heist", "dusty-bunny-42"), "127.0.0.1");
            t0 = DateTime.UtcNow; while (fifth.Ended == null && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(3)) { Thread.Sleep(20); fifth.Pump(stray); }
            if (fifth.Ended?.Contains("full") != true) Fail($"a fifth player got '{fifth.Ended}'");
            host.Lobby(); Thread.Sleep(150); foreach (var g in guests) g.Pump(stray);
            if (host.Guests != 3 || guests.Any(g => g.InLobby != 4)) Fail($"lobby shows {string.Join("/", guests.Select(g => g.InLobby))} with {host.Guests} guests");
            // Everyone brings their own upgrades: the host has Extra Fluff 2, guest 1 Extra Fluff 1 and Tailwind 3, guest 2
            // Spare Lint 2, guest 3 nothing.
            var up = new Upgrades(); up.Levels[1] = 2;
            guests[0].SendKit(new[] { 0, 1, 0, 3, 0 }, "Pip"); guests[1].SendKit(new[] { 0, 0, 0, 0, 2 }, "  Sir Fluffington the Third\n"); guests[2].SendKit(new int[5]);
            Thread.Sleep(150); host.Lobby();
            var w = host.Begin(777, 3, Site.House, up, "Biscuit"); Thread.Sleep(150);
            foreach (var g in guests) g.Pump(stray);
            if (guests.Any(g => g.World == null || g.World.Players.Count != 4)) Fail("guests didn't start the night");
            else
            {
                var cap = w.Players.Select(p => p.Capacity).ToArray(); bool fast = w.Players[1].SpeedMul > 1.2f && w.Players[0].SpeedMul == 1 && w.Players[2].SpeedMul == 1;
                if (!cap.SequenceEqual(new[] { 15, 12, 9, 9 }) || !fast || w.Lives != 3 + 3 + 2) Fail($"each player's own upgrades: carry {string.Join("/", cap)}, lives {w.Lives}");
                if (guests.Any(g => !g.World!.Players.Select(p => p.Capacity).SequenceEqual(cap) || g.World.Lives != w.Lives)) Fail("a guest's copy has different upgrades");
                // Names: everyone sees the same ones, tidied up (printable, at most 16 characters), with a fallback for no name.
                var names = w.Players.Select(p => p.Label).ToArray(); var want = new[] { "Biscuit", "Pip", "Sir Fluffington", "Player 4" };
                if (!names.SequenceEqual(want) || guests.Any(g => !g.World!.Players.Select(p => p.Label).SequenceEqual(want))) Fail($"names: host sees {string.Join("/", names)}, guests see {string.Join(" | ", guests.Select(g => string.Join("/", g.World!.Players.Select(p => p.Label))))}");
            }
            if (ok)
            {
                var pending = new PlayerInput[4]; var events = guests.Select(_ => new List<Event>()).ToArray(); var start = w.Players.Select(p => p.Pos).ToArray();
                for (int f = 0; f < 60 * 6; f++)
                {
                    for (int k = 0; k < 3; k++) { float a = f * .01f + k * 2; guests[k].SendInput(new PlayerInput { Move = new(MathF.Sin(a), MathF.Cos(a)), Sprint = k == 0, JumpPressed = f % 90 == k * 20, Jump = f % 90 < k * 20 + 10, Aim = Vector3.UnitX }, 1 / 60f); }
                    Thread.Sleep(f % 10 == 0 ? 2 : 0); host.Pump(pending); pending[0] = new PlayerInput { Move = new(1, 0) };
                    for (int s = 0; s < 2; s++) { w.Update(pending, 1 / 120f); for (int i = 0; i < 4; i++) pending[i].JumpPressed = pending[i].GrabPressed = pending[i].TossPressed = false; }
                    host.Send(1 / 60f); w.Events.Clear();
                    for (int k = 0; k < 3; k++) guests[k].Pump(events[k]);
                }
                // Let the last snapshot land, then compare everyone's world byte for byte with the host's.
                for (int f = 0; f < 3; f++) { host.Send(1); w.Events.Clear(); Thread.Sleep(120); for (int k = 0; k < 3; k++) guests[k].Pump(events[k]); }
                var truth = Net.Snap(w, new Net.Baseline(), Array.Empty<Event>());
                int same = guests.Count(g => Net.Snap(g.World!, new Net.Baseline(), Array.Empty<Event>()).AsSpan().SequenceEqual(truth));
                int moved = Enumerable.Range(1, 3).Count(i => Vector3.Distance(start[i], w.Players[i].Pos) > 3);
                if (same != 3) Fail($"{same}/3 worlds matched the host's");
                if (moved != 3) Fail($"{moved}/3 guests moved");
                if (events.Any(e => e.Count == 0)) Fail("events didn't arrive");
                float perSnap = host.BytesSent / (float)Math.Max(1, host.Snaps);
                // Tampering: flip a bit in guest 3's next message. The host must drop it and take that bunny out of the night.
                guests[2].Link.TamperNext = true; guests[2].SendInput(default, 1);
                t0 = DateTime.UtcNow; while (!w.Players[3].Out && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(3)) { Thread.Sleep(20); host.Pump(pending); }
                if (!w.Players[3].Out) Fail("a tampered message was accepted");
                // A guest leaving: out of the night too, and the host keeps going.
                guests[1].Dispose(); t0 = DateTime.UtcNow; while (!w.Players[2].Out && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(3)) { Thread.Sleep(20); host.Pump(pending); }
                if (!w.Players[2].Out) Fail("a guest who left stayed in the night");
                // The host going: the rest are told.
                host.Dispose(); host = null; t0 = DateTime.UtcNow; while (guests[0].Ended == null && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(3)) { Thread.Sleep(20); guests[0].Pump(stray); }
                if (guests[0].Ended == null) Fail("a guest wasn't told the host left");
                bool links = Net.ParseLink(Net.Link("192.168.1.20", 27015, "Attic Heist"), out var la, out var lp, out var lr) && la == "192.168.1.20" && lp == 27015 && lr == "Attic Heist";
                if (!links) Fail("join links don't round-trip");
                string cross = CrossProcess(); if (cross != "") Fail("two processes: " + cross);
                Console.WriteLine($"Online: {(ok ? "ok" : "FAILED")}, wrong password and wrong room refused, 4 players max, 3/3 guests' worlds identical to the host's after 6s, {perSnap / 1024:0.0} KB per snapshot (~{perSnap * 60 / 1024:0} KB/s per guest), tampering cut off, dropouts and a closing host handled, and a guest in a separate process kept an identical world{(ok ? "" : ": " + why)}");
                return ok;
            }
        }
        catch (Exception e) { Fail(e.GetType().Name + ": " + e.Message); }
        finally { host?.Dispose(); foreach (var g in guests) g.Link.Close(); }
        Console.WriteLine($"Online: FAILED: {why}");
        return false;
    }

    /// <summary>The world, boiled down to a short fingerprint of everything a snapshot carries.</summary>
    static string StateHash(World w) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Net.Snap(w, new Net.Baseline(), Array.Empty<Event>())))[..16];

    /// <summary>Run as a separate process (like a friend's PC): join, wander about for the night the host starts, and once the
    /// host goes quiet print a fingerprint of this copy of the world for the host to compare.</summary>
    public static int NetGuest(string address, int port, string room, string password)
    {
        try
        {
            using var g = new ClientSession(SecureLink.Connect(address, port, room, password), address);
            var evs = new List<Event>(); var t0 = DateTime.UtcNow; var quiet = DateTime.UtcNow; int seen = 0, snaps = 0;
            while (DateTime.UtcNow - t0 < TimeSpan.FromSeconds(40))
            {
                g.Pump(evs);
                if (g.Ended != null) { Console.WriteLine("ENDED " + g.Ended); return 3; }
                if (g.Received != seen) { if (g.World != null) snaps += g.Received - seen; seen = g.Received; quiet = DateTime.UtcNow; }
                if (g.World != null)
                {
                    float a = (float)(DateTime.UtcNow - t0).TotalSeconds;
                    g.SendInput(new PlayerInput { Move = new(MathF.Sin(a), MathF.Cos(a * .7f)), Sprint = true, JumpPressed = (int)(a * 2) % 3 == 0, Aim = Vector3.UnitZ }, 1 / 60f);
                    if (snaps > 30 && DateTime.UtcNow - quiet > TimeSpan.FromSeconds(1.5)) { Console.WriteLine($"HASH {StateHash(g.World)} {snaps}"); return 0; }
                }
                Thread.Sleep(16);
            }
            Console.WriteLine("TIMEOUT"); return 2;
        }
        catch (Exception e) { Console.WriteLine("ERROR " + e.Message); return 1; }
    }

    /// <summary>A hosting check on this PC's real network: open a room, wait for the router to forward the port, then join it
    /// through the home address and through the public one (the latter only works if the router loops traffic back).</summary>
    public static int NetCheck(int port)
    {
        using var h = new NetHost("Net Check", "net-check-password", port);
        Console.WriteLine($"Listening on port {h.Port}. Addresses here: {string.Join(", ", NetHost.LocalAddresses())}");
        var t0 = DateTime.UtcNow; while (h.Forwarding.StartsWith("Asking") && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(20)) Thread.Sleep(100);
        Console.WriteLine($"Router: {h.Forwarding}{(h.PublicAddress != null ? $" (public address {h.PublicAddress})" : "")}");
        bool Try(string where)
        {
            try { using var l = SecureLink.Connect(where, h.Port, "net check", "net-check-password", 6000); Console.WriteLine($"Join via {where}:{h.Port}: ok, handshake done"); return true; }
            catch (Exception e) { Console.WriteLine($"Join via {where}:{h.Port}: failed: {e.Message}"); return false; }
        }
        var home = NetHost.LocalAddresses().FirstOrDefault(); bool ok = home != null && Try(home);
        if (h.PublicAddress != null) Try(h.PublicAddress);
        return ok && h.PublicAddress != null ? 0 : 1;
    }

    /// <summary>The host's end of the two-process check.</summary>
    static string CrossProcess()
    {
        using var host = new HostSession("Spare Room", "lint-and-fluff", 0, loopbackOnly: true);
        var exe = Environment.ProcessPath!; var dll = typeof(SelfTest).Assembly.Location;
        bool viaDotnet = Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var psi = new System.Diagnostics.ProcessStartInfo(exe) { RedirectStandardOutput = true, UseShellExecute = false };
        if (viaDotnet) psi.ArgumentList.Add(dll);
        foreach (var a in new[] { "--netguest", "127.0.0.1", host.Net.Port.ToString(), "spare room", "lint-and-fluff" }) psi.ArgumentList.Add(a);
        using var child = System.Diagnostics.Process.Start(psi)!;
        var t0 = DateTime.UtcNow; while (host.Guests < 1 && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(15)) Thread.Sleep(20);
        if (host.Guests < 1) { try { child.Kill(); } catch { } return "the second process never joined"; }
        host.Lobby(); Thread.Sleep(100);
        var w = host.Begin(4242, 5, Site.House, new Upgrades()); var pending = new PlayerInput[World.MaxPlayers];
        for (int f = 0; f < 60 * 5; f++)
        {
            host.Pump(pending); pending[0] = new PlayerInput { Move = new(0, 1) };
            for (int s = 0; s < 2; s++) { w.Update(pending, 1 / 120f); for (int i = 0; i < pending.Length; i++) pending[i].JumpPressed = pending[i].GrabPressed = pending[i].TossPressed = false; }
            host.Send(1 / 60f); w.Events.Clear(); Thread.Sleep(16);
        }
        host.Send(1); w.Events.Clear(); // the last word, then quiet
        string mine = StateHash(w), line = "";
        var read = child.StandardOutput.ReadLineAsync(); if (read.Wait(TimeSpan.FromSeconds(20))) line = read.Result ?? "";
        if (!child.WaitForExit(5000)) try { child.Kill(); } catch { }
        if (!line.StartsWith("HASH ")) return $"the second process said '{line}'";
        var parts = line.Split(' ');
        return parts[1] == mine ? (Vector3.Distance(w.Players[1].Pos, w.Level.Start) > 3 ? "" : "the second process's bunny never moved") : $"its world ({parts[1]}) differs from the host's ({mine})";
    }

    static (World, Player) Loaded(LootDef def, int items)
    {
        var w = new World(3, 1, 1, new Upgrades()); var p = w.Players[0]; w.Vacuums.Clear();
        for (int i = 0; i < items; i++) { var l = new Loot { Def = def, Holder = p, Resting = false }; w.Loots.Add(l); p.Held.Add(l); }
        return (w, p);
    }
    static float Walk(int items)
    {
        var (w, p) = Loaded(Catalogue.All[0], items); p.Pos = new(5, .1f, w.Level.D - 1.5f); float x0 = p.Pos.X;
        for (int f = 0; f < 60; f++) { p.Update(w, new PlayerInput { Move = new(1, 0) }, 1 / 60f); w.Events.Clear(); }
        return p.Pos.X - x0;
    }
    /// <summary>Share of a full static charge burnt per second spent clinging, with this load.</summary>
    static float Drain(LootDef def, int items)
    {
        var (w, p) = Loaded(def, items); p.Pos = new(w.Level.DoorX + 7, .1f, w.Level.HouseD + 1.6f); p.Static = 1; float clung = 0;
        for (int f = 0; f < 150 && p.Static > 0; f++) { p.Update(w, new PlayerInput { Move = new(0, -1), Jump = true, JumpPressed = f < 3 }, 1 / 60f); if (p.Climbing) clung += 1 / 60f; w.Events.Clear(); }
        return clung > 0 ? (1 - p.Static) / clung : 0;
    }
    static float Climb(LootDef def, int items)
    {
        var (w, p) = Loaded(def, items); p.Pos = new(w.Level.DoorX + 7, .1f, w.Level.HouseD + 1.6f); float top = 0;
        for (int f = 0; f < 120; f++) { p.Update(w, new PlayerInput { Move = new(0, -1), Jump = true, JumpPressed = f < 3 }, 1 / 60f); top = MathF.Max(top, p.Pos.Y); w.Events.Clear(); }
        return top;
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
                pl.Pos = from; pl.Vel = default; pl.Static = 1; pl.Grounded = true; pl.Climbing = false; w.Time = 200;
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
