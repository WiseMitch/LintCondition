using System.Numerics;
using System.Text.Json;
using Raylib_cs;
using static Raylib_cs.Raylib;
namespace LintCondition;

/// <summary>One run's progress: the night you're on, your savings and the upgrades you've bought.</summary>
public class RunData
{
    public int Night { get; set; } = 1; public int Cash { get; set; } public Upgrades Up { get; set; } = new();
    /// <summary>Player 2's own upgrades in split-screen (paid for from the same savings).</summary>
    public Upgrades Up2 { get; set; } = new();
    /// <summary>Mend anything missing or out of range (an old or hand-edited save).</summary>
    public void Fix() { if (Up?.Levels is not { Length: 5 }) Up = new(); if (Up2?.Levels is not { Length: 5 }) Up2 = new(); Night = Math.Max(1, Night); Cash = Math.Max(0, Cash); }
}

/// <summary>The save file. Its own run (inherited) is the solo and split-screen one; online play keeps a separate run in
/// <see cref="Online"/>, starting from night 1 with no savings or upgrades.</summary>
public class SaveData : RunData
{
    public int BestNight { get; set; } = 1; public int Lifetime { get; set; }
    public RunData Online { get; set; } = new();
    public float Sens { get; set; } = 1; public float Volume { get; set; } = .7f;
    /// <summary>Last online room, host address and port typed in (never the password).</summary>
    public string NetRoom { get; set; } = ""; public string NetAddress { get; set; } = ""; public int NetPort { get; set; } = SecureLink.Port;
    /// <summary>The name other players see over this player's bunny online.</summary>
    public string NetName { get; set; } = ""; }

public class Game
{
    enum Screen { Title, Help, Play, Pause, Result, Shop, Online, HostForm, JoinForm, Lobby, Heist }
    /// <summary>Where "Back" on the heist choice returns to.</summary>
    Screen heistBack = Screen.Title;
    /// <summary>The workshop: where Back goes online, and whose upgrades are on show in split-screen (0 or 1).</summary>
    Screen shopBack = Screen.Result; int shopFor;
    void OpenShop(Screen from) { shopBack = from; Go(Screen.Shop); }
    void ChooseHeist(Screen from) { heistBack = from; Go(Screen.Heist); menu = (int)site; }
    class Eye { public float Yaw = -MathF.PI / 2, Pitch = .38f, Dist = 6.5f; public Vector3 Look; public string Toast = "", Room = ""; public float ToastT; public Camera3D Cam; }

    static readonly Color Ink = new(24, 20, 36, 255), Paper = new(246, 236, 214, 255), Gold = new(255, 200, 92, 255), Mint = new(143, 240, 192, 255), Rose = new(255, 108, 104, 255), Dim = new(178, 170, 196, 255);
    readonly Renderer gfx; readonly Audio snd; readonly string savePath; SaveData save = new();
    Screen screen = Screen.Title; World world; readonly Eye[] eyes = { new(), new(), new(), new() }; int players = 1, menu; float time, acc, shake; bool quit; Site site; int earned;
    /// <summary>The players this computer controls and shows: one, both halves of split-screen, or online just its own bunny.</summary>
    int[] local = { 0 };
    // Online play: hosting, or a guest in someone else's game (never both), plus a join in progress and the last problem.
    HostSession? host; ClientSession? guest; Task<SecureLink>? joining; string netMsg = "", joinAddress = "";
    readonly string[] hostForm = { "", "", "", "" }, joinForm = { "", "", "", "" }; // the last field of each is your name
    bool Online => host != null || guest != null;
    /// <summary>Which keyboard controls a player uses: player 1's, or player 2's in split-screen.</summary>
    int Slot(int id) => Online ? 0 : Array.IndexOf(local, id) is int k and >= 0 ? k : 0;
    float S => GetScreenHeight() / 720f;

    public Game()
    {
        SetTraceLogLevel(TraceLogLevel.Warning);
        SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint);
        InitWindow(1280, 720, "Lint Condition"); SetWindowMinSize(960, 540); SetExitKey(KeyboardKey.Null); SetTargetFPS(120);
        savePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LintCondition", "save.json");
        try { if (File.Exists(savePath)) save = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(savePath)) ?? new(); } catch { save = new(); }
        save.Online ??= new(); save.Fix(); save.Online.Fix();
        gfx = new Renderer(); snd = new Audio { Volume = save.Volume };
        world = new World(11, 1, 1, new Upgrades()); gfx.SetLevel(world.Level);
    }
    void Save()
    {
        if (shooting) return; // screenshot runs use made-up progress: never write it over the player's save
        save.Volume = snd.Volume;
        try { Directory.CreateDirectory(Path.GetDirectoryName(savePath)!); File.WriteAllText(savePath, JsonSerializer.Serialize(save)); } catch { /* playing without a save is fine */ }
    }

    /// <summary>The museum is played at the difficulty of the current night, but never easier than night 4.</summary>
    int MuseumNight => Math.Max(run.Night, 4);
    /// <summary>Santa's workshop: never easier than night 3.</summary>
    int WorkshopNight => Math.Max(run.Night, 3);
    int NightAt(Site where) => where switch { Site.Museum => MuseumNight, Site.Workshop => WorkshopNight, _ => run.Night };
    /// <summary>The run being played: online games keep their own, apart from solo and split-screen.</summary>
    RunData run => Online ? save.Online : save;
    void StartNight(int? seed = null)
    {
        int s = seed ?? Random.Shared.Next(), night = NightAt(site);
        // Hosting: everyone in the room comes along, each on their own computer. Otherwise one or two on this screen.
        if (host != null) { world = host.Begin(s, night, site, run.Up, save.NetName); players = world.Players.Count; local = new[] { 0 }; }
        else { world = new World(s, night, players, save.Up, site, new[] { save.Up, save.Up2 }); local = players == 2 ? new[] { 0, 1 } : new[] { 0 }; }
        Begin();
    }
    /// <summary>Into a night that's been set up (here, or by the host for a guest).</summary>
    void Begin()
    {
        gfx.SetLevel(world.Level); acc = 0; earned = 0; Array.Clear(pending);
        foreach (var e in eyes) { e.Yaw = 0; e.Pitch = -.15f; e.Look = world.Level.Start; e.ToastT = 0; e.Room = ""; }
        string head = world.Level.Site switch
        {
            Site.Museum => $"THE MUSEUM (night {world.Night} difficulty). Priceless exhibits, tighter security. Stash ${world.Quota}",
            Site.Workshop => $"SANTA'S WORKSHOP (night {world.Night} difficulty). Toys, trinkets and a head elf on patrol. Stash ${world.Quota}",
            _ => $"Night {world.Night}: stash ${world.Quota}",
        };
        foreach (var e in eyes) Toast(e, $"{head}. Break in: {world.Level.BreakInHint}", 8);
        var mine = local.ToHashSet(); snd.Ears = p => mine.Contains(p.Id);
        Go(Screen.Play);
    }
    /// <summary>Stop hosting or leave someone's game. With a reason, it's shown on the online screen.</summary>
    void LeaveOnline(string? why = null)
    {
        host?.Dispose(); guest?.Dispose(); host = null; guest = null; joining = null;
        local = new[] { 0 }; players = 1; snd.Ears = _ => true; netMsg = why ?? "";
        Go(why != null ? Screen.Online : Screen.Title);
    }
    void ToTitle() { if (Online) LeaveOnline(); else Go(Screen.Title); }
    void Go(Screen s) { screen = s; menu = 0; if (s == Screen.Play) DisableCursor(); else EnableCursor(); }
    static void Toast(Eye e, string t, float secs = 2.4f) { e.Toast = t; e.ToastT = secs; }

    public void Run()
    {
        while (!WindowShouldClose() && !quit) Frame(MathF.Min(GetFrameTime(), .1f));
        Save(); CloseAudioDevice(); CloseWindow();
    }

    void Frame(float dt)
    {
        time += dt;
        if (IsKeyPressed(KeyboardKey.F11)) ToggleBorderlessWindowed();
        if (screen == Screen.Play)
        {
            if (IsKeyPressed(KeyboardKey.Escape) || IsKeyPressed(KeyboardKey.P) || !IsWindowFocused()) Go(Screen.Pause);
            else Play(dt, true);
        }
        else
        {
            // Resume keys are read here, not in the pause menu, so the Esc that opened the menu can't also close it in the same frame.
            if (screen == Screen.Pause && (IsKeyPressed(KeyboardKey.Escape) || IsKeyPressed(KeyboardKey.P))) Go(Screen.Play);
            else if (screen == Screen.Pause && Online) Play(dt, false); // online the night goes on for everyone else
            else { gfx.Tick(dt); TitleCam(); }
        }
        NetIdle();
        snd.Update(dt, screen == Screen.Play ? world : null, screen == Screen.Pause);
        BeginDrawing(); DrawAll(); EndDrawing();
    }

    // ---- input ---------------------------------------------------------------------------
    readonly PlayerInput[] pending = new PlayerInput[World.MaxPlayers];
    /// <summary>Player <paramref name="id"/>'s controls: keyboard set <paramref name="slot"/> (0 is WASD and mouse, 1 the arrows) plus a gamepad.</summary>
    PlayerInput Read(int id, int slot, float dt)
    {
        int i = slot; var e = eyes[id]; var r = new PlayerInput(); Vector2 m = default;
        bool D(KeyboardKey k) => IsKeyDown(k); bool P(KeyboardKey k) => IsKeyPressed(k);
        int pad = local.Length == 1 ? 0 : IsGamepadAvailable(1) ? i : i == 1 ? 0 : -1;
        if (i == 0)
        {
            m.X = (D(KeyboardKey.D) ? 1 : 0) - (D(KeyboardKey.A) ? 1 : 0); m.Y = (D(KeyboardKey.W) ? 1 : 0) - (D(KeyboardKey.S) ? 1 : 0);
            var md = GetMouseDelta(); e.Yaw -= md.X * .0032f * save.Sens; e.Pitch += md.Y * .0028f * save.Sens;
            r.Jump = D(KeyboardKey.Space); r.JumpPressed = P(KeyboardKey.Space); r.Sprint = D(KeyboardKey.LeftShift); r.Creep = D(KeyboardKey.LeftControl) || D(KeyboardKey.C);
            r.GrabPressed = P(KeyboardKey.E) || IsMouseButtonPressed(MouseButton.Left); r.GrabHeld = D(KeyboardKey.E) || IsMouseButtonDown(MouseButton.Left); r.TossPressed = P(KeyboardKey.Q) || IsMouseButtonPressed(MouseButton.Right);
        }
        else
        {
            m.X = (D(KeyboardKey.Right) ? 1 : 0) - (D(KeyboardKey.Left) ? 1 : 0); m.Y = (D(KeyboardKey.Up) ? 1 : 0) - (D(KeyboardKey.Down) ? 1 : 0);
            e.Yaw += ((D(KeyboardKey.Comma) ? 1 : 0) - (D(KeyboardKey.Period) ? 1 : 0)) * 2.4f * dt;
            r.Jump = D(KeyboardKey.RightShift); r.JumpPressed = P(KeyboardKey.RightShift); r.Sprint = D(KeyboardKey.RightControl); r.Creep = D(KeyboardKey.Slash);
            r.GrabPressed = P(KeyboardKey.Enter); r.GrabHeld = D(KeyboardKey.Enter); r.TossPressed = P(KeyboardKey.Backspace);
        }
        if (pad >= 0 && IsGamepadAvailable(pad))
        {
            float A(GamepadAxis a) { float v = GetGamepadAxisMovement(pad, a); return MathF.Abs(v) < .18f ? 0 : v; }
            m += new Vector2(A(GamepadAxis.LeftX), -A(GamepadAxis.LeftY)); e.Yaw -= A(GamepadAxis.RightX) * 2.8f * dt * save.Sens; e.Pitch += A(GamepadAxis.RightY) * 2f * dt * save.Sens;
            bool B(GamepadButton b) => IsGamepadButtonDown(pad, b); bool Q(GamepadButton b) => IsGamepadButtonPressed(pad, b);
            r.Jump |= B(GamepadButton.RightFaceDown); r.JumpPressed |= Q(GamepadButton.RightFaceDown); r.Sprint |= B(GamepadButton.LeftTrigger1) || B(GamepadButton.RightTrigger2); r.Creep |= B(GamepadButton.LeftTrigger2) || B(GamepadButton.RightFaceRight);
            r.GrabPressed |= Q(GamepadButton.RightFaceLeft); r.GrabHeld |= B(GamepadButton.RightFaceLeft); r.TossPressed |= Q(GamepadButton.RightFaceUp) || Q(GamepadButton.RightTrigger1);
        }
        e.Pitch = Math.Clamp(e.Pitch, -1.35f, 1.35f);
        var f = new Vector2(-MathF.Sin(e.Yaw), -MathF.Cos(e.Yaw)); var right = new Vector2(-f.Y, f.X);
        r.Move = f * m.Y + right * m.X; r.Aim = new(f.X, -MathF.Sin(e.Pitch), f.Y); return r;
    }

    /// <summary>One frame of a night. <paramref name="control"/> is false while paused online: the night carries on, but this
    /// computer's bunny stands still.</summary>
    void Play(float dt, bool control)
    {
        if (guest != null)
        {
            // A guest only sends its controls and shows whatever the host says happened.
            var me = local[0]; guest.SendInput(control ? Read(me, 0, dt) : new PlayerInput { Aim = pending[me].Aim }, dt);
            var evs = new List<Event>(); guest.Pump(evs); world.Events.AddRange(evs);
            if (guest.Ended != null) { LeaveOnline(guest.Ended); return; }
        }
        else
        {
            foreach (int id in local)
            {
                var n = control ? Read(id, Slot(id), dt) : default; var o = pending[id];
                // A press must survive until a simulation step consumes it.
                n.JumpPressed |= o.JumpPressed; n.GrabPressed |= o.GrabPressed; n.TossPressed |= o.TossPressed; pending[id] = n;
            }
            host?.Pump(pending);
            acc += dt; const float h = 1 / 120f;
            while (acc >= h)
            {
                acc -= h; world.Update(pending, h);
                for (int i = 0; i < pending.Length; i++) { pending[i].JumpPressed = pending[i].GrabPressed = pending[i].TossPressed = false; }
            }
            host?.Send(dt); // before Feedback clears this frame's events
        }
        Feedback(); gfx.Tick(dt); shake = MathF.Max(0, shake - dt * 2);
        foreach (int id in local) Follow(id, dt);
        if (world.Won || world.Lost) Finish();
    }

    /// <summary>Online upkeep outside a night: the lobby, a join in progress, and a guest waiting for the next night.</summary>
    void NetIdle()
    {
        if (joining is { IsCompleted: true } j)
        {
            joining = null;
            if (j.IsCompletedSuccessfully) { guest = new ClientSession(j.Result, joinAddress); netMsg = ""; Go(Screen.Lobby); }
            else { netMsg = j.Exception?.InnerException?.Message ?? "Couldn't join"; }
        }
        if (host != null && screen is not (Screen.Play or Screen.Pause)) host.Lobby();
        if (guest != null && screen is not (Screen.Play or Screen.Pause))
        {
            guest.SendKit(run.Up.Levels, save.NetName); // the host fits this guest's bunny out with what they bought
            var evs = new List<Event>(); guest.Pump(evs);
            if (guest.Ended != null) { LeaveOnline(guest.Ended); return; }
            if (guest.NewNight && guest.World != null) { guest.NewNight = false; world = guest.World; players = world.Players.Count; local = new[] { guest.You }; site = world.Level.Site; Begin(); }
        }
    }

    void Feedback()
    {
        foreach (var e in world.Events)
        {
            snd.Handle(e, world); var lint = new Color(205, 195, 225, 255);
            switch (e.Kind)
            {
                case Ev.Land: gfx.Burst(e.Pos, 7, lint, 1.6f); break;
                case Ev.Grab: gfx.Burst(e.Pos + Vector3.UnitY, 6, Gold, 1.6f); break;
                case Ev.Deposit: gfx.Burst(e.Pos + Vector3.UnitY * .4f, 12, Mint, 2.6f); break;
                case Ev.Captured: gfx.Burst(e.Pos + Vector3.UnitY * .5f, 40, lint, 5); shake = 1; break;
                case Ev.Jam: gfx.Burst(e.Pos + Vector3.UnitY * .7f, 24, lint, 3); break; // a puff of dust as it chokes
                case Ev.Fixed: gfx.Burst(e.Pos + Vector3.UnitY * .7f, 10, lint, 2); break;
                case Ev.Stomp: gfx.Burst(e.Pos + Vector3.UnitY, 18, new Color(120, 190, 255, 255), 3); shake = .5f; break;
                case Ev.Peck: gfx.Burst(e.Pos, 20, new Color(255, 160, 170, 255), 3); shake = .5f; break;
                case Ev.Swat: gfx.Burst(e.Pos + Vector3.UnitY * .3f, 14, lint, 2.5f); break;
                case Ev.Pounce: gfx.Burst(e.Pos + Vector3.UnitY * .5f, 24, lint, 3.5f); shake = .6f; break;
                case Ev.Chip: gfx.Burst(e.Pos, 10, Color.White, 2); break;
            }
            if (e.Text.Length > 1) foreach (int i in local) if (e.Player < 0 || e.Player == i) Toast(eyes[i], e.Text, e.Kind is Ev.QuotaMet or Ev.Minute ? 4 : 2);
        }
        world.Events.Clear();
    }

    /// <summary>First person: the camera sits at the bunny's eyes. A player who is out watches through their partner's eyes.</summary>
    void Follow(int i, float dt)
    {
        var e = eyes[i]; var p = Viewed(i); var aim = e;
        // Out for the night: watch through someone else's eyes (their own camera if they're on this screen, else where they face).
        if (p != world.Players[i]) aim = local.Contains(p.Id) ? eyes[p.Id] : new Eye { Yaw = p.Facing + MathF.PI, Pitch = 0 };
        e.ToastT -= dt;
        float run = MathF.Min(1, new Vector2(p.Vel.X, p.Vel.Z).Length() / 6);
        float h = (p.Creeping && p.Grounded ? .42f : .62f) + (p.Grounded ? MathF.Sin(p.Bob * 3.2f) * .035f * run : 0);
        var eye = p.Pos + new Vector3(0, h, 0);
        // Follow exactly sideways; ease only vertically so stepping onto rugs and ledges doesn't jolt the view.
        e.Look = Vector3.Distance(e.Look, eye) > 3 ? eye : new(eye.X, e.Look.Y + (eye.Y - e.Look.Y) * (1 - MathF.Exp(-22 * dt)), eye.Z);
        var fwd = new Vector3(-MathF.Sin(aim.Yaw) * MathF.Cos(aim.Pitch), -MathF.Sin(aim.Pitch), -MathF.Cos(aim.Yaw) * MathF.Cos(aim.Pitch));
        var j = shake * .06f * new Vector3(MathF.Sin(time * 71), MathF.Sin(time * 83), 0);
        e.Cam = new Camera3D(e.Look + j, e.Look + j + fwd, Vector3.UnitY, 75, CameraProjection.Perspective);
    }
    void TitleCam()
    {
        if (screen is Screen.Pause or Screen.Play) return;
        // Look at the bunny on the vent from inside the room, whichever wall the vent is on.
        var n = world.Level.VentNormal; var t = new Vector3(n.Z, 0, n.X);
        var p = world.Players[0]; p.Pos = world.Level.Vent + new Vector3(0, .13f, 0); p.Facing = MathF.Atan2(n.X, n.Z); p.Vel = default; float a = -MathF.PI / 2 + MathF.PI + MathF.Sin(time * .15f) * .35f;
        var at = p.Pos + new Vector3(0, .95f, 0); eyes[0].Cam = new Camera3D(at + (n * MathF.Sin(a) + t * MathF.Cos(a)) * 4.2f + new Vector3(0, .75f, 0), at + new Vector3(0, .1f, 0) + t * 1.5f, Vector3.UnitY, 55, CameraProjection.Perspective);
    }

    void Finish()
    {
        if (guest != null)
        {
            // A guest keeps the night's haul in their own savings too; the host decides what happens next.
            earned = world.Won ? world.Banked : 0; if (world.Won) { run.Cash += earned; save.Lifetime += earned; }
            Save(); Go(Screen.Result); return;
        }
        host?.Reopen(); // friends can join between nights
        if (world.Won) { earned = world.Banked; run.Cash += earned; save.Lifetime += earned; if (site == Site.House) run.Night++; if (!Online) save.BestNight = Math.Max(save.BestNight, save.Night); }
        else { earned = -(run.Cash / 4); run.Cash += earned; }
        Save(); Go(Screen.Result);
    }

    // ---- drawing -------------------------------------------------------------------------
    static void Text(string s, float x, float y, float size, Color c, float align = 0)
    {
        var f = GetFontDefault(); float sp = size / 10; var w = MeasureTextEx(f, s, size, sp).X;
        var p = new Vector2(MathF.Round(x - w * align), MathF.Round(y)); var sh = new Color(12, 9, 20, c.A * 3 / 4);
        DrawTextEx(f, s, p + new Vector2(size * .08f), size, sp, sh); DrawTextEx(f, s, p, size, sp, c);
    }
    static void Panel(float x, float y, float w, float h, float a = .8f) => DrawRectangleRounded(new Rectangle(x, y, w, h), MathF.Min(1, 20 / MathF.Min(w, h)), 6, Fade(Ink, a));

    /// <summary>Whose eyes view i looks through: their own, or their partner's once they are out.</summary>
    Player Viewed(int i) => world.Players[i].Out ? world.Players.FirstOrDefault(q => !q.Out && q.Id != i) ?? world.Players[i] : world.Players[i];

    void DrawAll()
    {
        float W = GetScreenWidth(), H = GetScreenHeight(), s = S;
        gfx.Shadows(world, time); ClearBackground(new Color(10, 11, 20, 255));
        bool live = screen is Screen.Play or Screen.Pause;
        if (live && local.Length == 2)
        {
            for (int i = 0; i < 2; i++) { var r = new Rectangle(i * W / 2, 0, W / 2, H); gfx.View(world, eyes[local[i]].Cam, time, r, Viewed(local[i])); }
            for (int i = 0; i < 2; i++) Hud(local[i], new Rectangle(i * W / 2, 0, W / 2, H));
            DrawRectangleRec(new Rectangle(W / 2 - 2 * s, 0, 4 * s, H), Ink); Shared(W);
        }
        else { int me = live ? local[0] : 0; var r = new Rectangle(0, 0, W, H); gfx.View(world, eyes[me].Cam, time, r, live ? Viewed(me) : null); if (live) { Hud(me, r); Shared(W); } }

        switch (screen)
        {
            case Screen.Title:
                DrawRectangleGradientH(0, 0, (int)(W * .62f), (int)H, Fade(Ink, .92f), Fade(Ink, 0));
                Text("LINT", 70 * s, 90 * s, 110 * s, Paper); Text("CONDITION", 70 * s, 185 * s, 70 * s, Gold);
                Text("A dust bunny's guide to after-hours antiques", 74 * s, 268 * s, 20 * s, Dim);
                int c = Menu(74 * s, 306 * s, $"Solo: night {save.Night}", $"Split-screen co-op: night {save.Night}", "Online co-op: up to 4 players", "How to play", save.Night > 1 || save.Cash > 0 ? "Start over from night 1" : "", "Quit");
                if (c is 0 or 1) { players = c == 1 ? 2 : 1; ChooseHeist(Screen.Title); }
                else if (c == 2) { netMsg = ""; Go(Screen.Online); }
                else if (c == 3) Go(Screen.Help); else if (c == 4) { save = new SaveData { BestNight = save.BestNight, Lifetime = save.Lifetime, Sens = save.Sens, NetRoom = save.NetRoom, NetAddress = save.NetAddress, NetPort = save.NetPort, NetName = save.NetName, Online = save.Online }; Save(); } // (the online run carries on)
                else if (c == 5) quit = true;
                Text($"Cash ${save.Cash}   Furthest night {save.BestNight}   Lifetime haul ${save.Lifetime}", 74 * s, H - 50 * s, 20 * s, Dim); break;
            case Screen.Help: Help(W, H, s); break;
            case Screen.Pause:
                DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .65f)); Text("PAUSED", W / 2, 130 * s, 60 * s, Paper, .5f);
                if (Online) Text("Online: the night carries on while you're paused", W / 2, 200 * s, 20 * s, Gold, .5f);
                int k = Menu(W / 2 - 190 * s, 240 * s, "Resume", $"Mouse sensitivity  < {save.Sens:0.0} >", $"Volume  < {snd.Volume * 100:0}% >", host != null ? "Close the room (ends it for everyone)" : guest != null ? "Leave the game" : "Abandon night");
                int dx = (IsKeyPressed(KeyboardKey.Right) ? 1 : 0) - (IsKeyPressed(KeyboardKey.Left) ? 1 : 0);
                if (k == 1 || (menu == 1 && dx != 0)) { save.Sens += (dx == 0 ? 1 : dx) * .2f; if (save.Sens > 2.41f) save.Sens = .2f; if (save.Sens < .19f) save.Sens = .2f; }
                if (k == 2 || (menu == 2 && dx != 0)) { snd.Volume += (dx == 0 ? 1 : dx) * .1f; if (snd.Volume > 1.01f) snd.Volume = 0; if (snd.Volume < 0) snd.Volume = 0; }
                if (k == 0) Go(Screen.Play); if (k == 3) { Save(); ToTitle(); } break;
            case Screen.Result:
                DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .7f)); Text(world.EndText, W / 2, 130 * s, 50 * s, world.Won ? Mint : Rose, .5f);
                Text($"Stashed ${world.Banked} of ${world.Total}   (quota ${world.Quota})", W / 2, 215 * s, 30 * s, Paper, .5f);
                Text(world.Won ? $"${earned} added to your savings" : earned < 0 ? $"${-earned} of your savings got vacuumed up too" : "Nothing lost but dignity", W / 2, 262 * s, 20 * s, Gold, .5f);
                if (guest != null)
                {
                    Text("Waiting for the host to start the next night...", W / 2, 300 * s, 20 * s, Dim, .5f);
                    int g = Menu(W / 2 - 190 * s, 340 * s, "Visit the workshop", "Leave the game");
                    if (g == 0) OpenShop(Screen.Result); else if (g == 1) LeaveOnline(); break;
                }
                if (host != null) Text($"Room \"{host.Net.Room}\": {host.Players} of {World.MaxPlayers} players. Whoever's in when you start comes along", W / 2, 300 * s, 20 * s, Dim, .5f);
                int q = Menu(W / 2 - 190 * s, 340 * s, "Visit the workshop", world.Won || site != Site.House ? $"On to night {run.Night}" : $"Retry night {run.Night}", host != null ? "Close the room" : "Title screen");
                if (q == 0) OpenShop(Screen.Result); else if (q == 1) ChooseHeist(Screen.Result); else if (q == 2) ToTitle(); break;
            case Screen.Heist: Heist(W, H, s); break;
            case Screen.Shop: Shop(W, H, s); break;
            case Screen.Online: OnlineMenu(W, H, s); break;
            case Screen.HostForm: HostForm(W, H, s); break;
            case Screen.JoinForm: JoinForm(W, H, s); break;
            case Screen.Lobby: Lobby(W, H, s); break;
        }
        if (live) return;
        Text("F11 full screen", W - 20 * s, H - 50 * s, 20 * s, Dim, 1);
    }

    float step = 48;
    int Menu(float x, float y, params string[] items)
    {
        float s = S; int hit = -1, n = items.Length; 
        int d = (IsKeyPressed(KeyboardKey.Down) || IsKeyPressed(KeyboardKey.S) || IsGamepadButtonPressed(0, GamepadButton.LeftFaceDown) ? 1 : 0) - (IsKeyPressed(KeyboardKey.Up) || IsKeyPressed(KeyboardKey.W) || IsGamepadButtonPressed(0, GamepadButton.LeftFaceUp) ? 1 : 0);
        if (d != 0) do menu = (menu + d + n) % n; while (items[menu] == "");
        float yy = y;
        for (int i = 0; i < n; i++)
        {
            if (items[i] == "") continue;
            var r = new Rectangle(x - 12 * s, yy - 8 * s, 440 * s, 42 * s); bool over = CheckCollisionPointRec(GetMousePosition(), r);
            if (over && GetMouseDelta() != Vector2.Zero) menu = i;
            if (over && IsMouseButtonPressed(MouseButton.Left)) { menu = i; hit = i; }
            if (menu == i) { DrawRectangleRounded(r, .4f, 6, Gold); DrawTextEx(GetFontDefault(), items[i], new(x, yy + 3 * s), 20 * s, 2 * s, Ink); }
            else Text(items[i], x, yy + 3 * s, 20 * s, Paper);
            yy += step * s;
        }
        if (IsKeyPressed(KeyboardKey.Enter) || IsGamepadButtonPressed(0, GamepadButton.RightFaceDown)) hit = menu;
        return hit;
    }

    void Help(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .86f)); float x = W / 2 - 560 * s; Text("HOW TO PLAY", x, 40 * s, 40 * s, Gold);
        // Kept to a dozen short lines so they clear the controls table below and the right-hand edge.
        string[] t = {
            "Break in from the garden: letterbox, open window, or go round for the side window and cat flap.",
            "Stick loot to your fluff. At 75% load you're slow, tire and lose static fast; 9+ can't climb.",
            "Meet the quota, then hold grab on the vent to leave. Stay for more cash to spend on your own upgrades.",
            "Creep to crawl under chairs, sofas and benches. Only the vacuum fits under sofas and benches too.",
            "Hold jump on walls to climb on static. It won't refill: sprint on the floor to charge it (rugs best).",
            "The robot vacuum sees what its light touches and hears footsteps, thuds and piano keys.",
            "It can't climb or touch you on the vent. Jump onto the red button on its back to reboot it.",
            "Toss loot to distract. A vacuum that hoovers up loot jams until the maid (guard, elf) fixes it.",
            "Each night adds vacuums, flying dusters (from night 2) and sharper eyes. Creep or drop to shake a duster.",
            "A maid sweeps every room, spots you up high and puts strays back where they belong.",
            "Only she or the guard calls the vacuums: every third empty display spot sends them hunting.",
            "The cat prowls house and garden, pounces, climbs after you, and its meow calls the maid.",
            "After the night, pick the house, the museum (a guard with a baton) or Santa's workshop (a head elf).",
            "Any hit but a vacuum's makes you drop everything. Hit again with nothing: a life, and out to the trash can." };
        for (int i = 0; i < t.Length; i++) { DrawCircle((int)(x + 6 * s), (int)(120 * s + i * 24 * s), 4 * s, Mint); Text(t[i], x + 24 * s, 110 * s + i * 24 * s, 20 * s, Paper); }
        string[,] k = { { "", "Player 1", "Player 2", "Gamepad" }, { "Move", "WASD", "Arrow keys", "Left stick" }, { "Look", "Mouse", ", and .", "Right stick" }, { "Jump / climb", "Space", "Right Shift", "A" }, { "Grab / leave", "E or left click", "Enter", "X" }, { "Toss", "Q or right click", "Backspace", "Y or RB" }, { "Sprint", "Left Shift", "Right Ctrl", "LB or RT" }, { "Creep / crouch", "Left Ctrl or C", "/", "B or LT" } };
        for (int r = 0; r < 8; r++) for (int c = 0; c < 4; c++) Text(k[r, c], x + (c == 0 ? 0 : -60 + c * 280) * s, (446 + r * 28) * s, 20 * s, r == 0 ? Gold : c == 0 ? Dim : Paper);
        Text("Esc or click to go back", W / 2, H - 50 * s, 20 * s, Dim, .5f);
        if (IsKeyPressed(KeyboardKey.Escape) || IsKeyPressed(KeyboardKey.Enter) || IsMouseButtonPressed(MouseButton.Left) || IsGamepadButtonPressed(0, GamepadButton.RightFaceRight)) Go(Screen.Title);
    }

    void Shop(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .8f)); float x = W / 2 - 440 * s;
        Text("WORKSHOP", x, 60 * s, 50 * s, Gold); Text($"${run.Cash}", x + 880 * s, 66 * s, 40 * s, Mint, 1);
        // Upgrades belong to one bunny. Online, this computer's player buys their own; in split-screen, pick whose to buy.
        bool split = players == 2 && !Online; if (!split) shopFor = 0;
        var up = shopFor == 1 ? run.Up2 : run.Up;
        string whose = Online ? "Your own upgrades: everyone online buys their own." : split ? $"Shopping for player {shopFor + 1}. Each bunny has its own upgrades." : "";
        Text(whose, x, 122 * s, 20 * s, Dim);
        var names = new string[7]; for (int i = 0; i < 5; i++) names[i] = Upgrades.Info[i].Name;
        names[5] = guest != null ? "Back" : $"On to night {run.Night}"; names[6] = split ? $"Switch to player {2 - shopFor}" : "";
        int c = Menu(x, 160 * s, names);
        for (int i = 0; i < 5; i++)
        {
            float y = 163 * s + i * 48 * s; int lv = up.Levels[i]; bool max = lv >= Upgrades.Max;
            for (int j = 0; j < Upgrades.Max; j++) DrawRectangleRounded(new Rectangle(x + (330 + j * 28) * s, y + 3 * s, 20 * s, 14 * s), .5f, 4, menu == i ? (j < lv ? Ink : new Color(214, 160, 60, 255)) : j < lv ? Mint : new Color(80, 72, 104, 255));
            Text(Upgrades.Info[i].Text, x + 450 * s, y, 20 * s, Dim); Text(max ? "MAX" : $"${up.Cost(i)}", x + 880 * s, y, 20 * s, max ? Mint : run.Cash >= up.Cost(i) ? Gold : Rose, 1);
        }
        if (c is >= 0 and < 5 && up.Levels[c] < Upgrades.Max)
        {
            int cost = up.Cost(c); if (run.Cash >= cost) { run.Cash -= cost; up.Levels[c]++; Save(); snd.Play(Ev.Deposit); } else snd.Play(Ev.Full);
        }
        if (c == 6 || (split && IsKeyPressed(KeyboardKey.Tab))) shopFor = 1 - shopFor;
        if (c == 5 && guest == null) ChooseHeist(Screen.Shop);
        else if (c == 5 || IsKeyPressed(KeyboardKey.Escape)) { var back = guest != null || host != null ? shopBack : Screen.Title; Go(back); }
    }

    /// <summary>After picking the night: which place to rob.</summary>
    void Heist(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .8f)); float x = W / 2 - 300 * s;
        Text($"NIGHT {run.Night}", x, 90 * s, 50 * s, Gold);
        string who = host != null ? $"Online, {host.Players} of {World.MaxPlayers} players" : players == 2 ? "Split-screen co-op" : "Solo";
        Text($"{who}. Where to tonight?", x, 155 * s, 20 * s, Dim);
        int c = Menu(x, 210 * s, "The house", $"The museum (night {MuseumNight} difficulty)", $"Santa's workshop (night {WorkshopNight} difficulty)", "Back");
        string hint = menu switch { 0 => "A family home: rooms full of antiques, a maid, robot vacuums and the cat.", 1 => "Exhibit halls with priceless pieces on plinths, and a night guard with a baton.", 2 => "Toy benches, presents and the big tree, a head elf, extra dusters and a snowy yard.", _ => "" };
        Text(hint, x, 420 * s, 20 * s, Paper);
        if (menu is >= 0 and <= 2) Text(World.Brief(NightAt((Site)menu), (Site)menu), x, 450 * s, 20 * s, Dim);
        if (c is >= 0 and <= 2) { site = (Site)c; netMsg = ""; StartNight(); }
        else if (c == 3 || IsKeyPressed(KeyboardKey.Escape)) { var back = heistBack; Go(back); if (back == Screen.Result) menu = 1; }
    }

    // ---- online ----------------------------------------------------------------------------
    void OnlineMenu(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .82f)); float x = W / 2 - 300 * s;
        Text("ONLINE CO-OP", x, 60 * s, 50 * s, Gold);
        Text("Up to 4 players, each on their own computer. One of you hosts: their PC runs the game.", x, 130 * s, 20 * s, Paper);
        Text("Everyone needs the room name and password. The link is encrypted end to end.", x, 158 * s, 20 * s, Dim);
        // Online is its own run, apart from solo: hosting picks up from its night, and everyone spends their online savings.
        var on = save.Online; bool fresh = on.Night == 1 && on.Cash == 0 && on.Up.Levels.All(l => l == 0) && on.Up2.Levels.All(l => l == 0);
        Text($"Your online run: night {on.Night}, ${on.Cash} saved. It's kept apart from your solo run.", x, 186 * s, 20 * s, Mint);
        int c = Menu(x, 230 * s, "Host a game", "Join a game", fresh ? "" : "Start the online run over from night 1", "Back");
        if (netMsg != "") Text(netMsg, x, 440 * s, 20 * s, Rose);
        if (c == 2) { save.Online = new(); Save(); netMsg = ""; menu = 0; return; }
        if (c == 3) c = 2;
        if (c == 0) { hostForm[0] = hostForm[0] == "" ? save.NetRoom : hostForm[0]; hostForm[2] = save.NetPort.ToString(); hostForm[3] = hostForm[3] == "" ? save.NetName : hostForm[3]; netMsg = ""; Go(Screen.HostForm); }
        else if (c == 1) { joinForm[0] = joinForm[0] == "" ? save.NetAddress : joinForm[0]; joinForm[1] = joinForm[1] == "" ? save.NetRoom : joinForm[1]; joinForm[3] = joinForm[3] == "" ? save.NetName : joinForm[3]; netMsg = ""; Go(Screen.JoinForm); }
        else if (c == 2 || IsKeyPressed(KeyboardKey.Escape)) Go(Screen.Title);
    }

    void HostForm(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .82f)); float x = W / 2 - 400 * s;
        Text("HOST A GAME", x, 60 * s, 50 * s, Gold);
        Text("Pick a room name and a password (8+ characters) and tell your friends both. Only players", x, 130 * s, 20 * s, Paper);
        Text("with both get in, and the password itself never crosses the network.", x, 156 * s, 20 * s, Paper);
        int c = Form(x, 210 * s, new[] { "Room name", "Password", "Port", "Your name" }, hostForm, new[] { false, true, false, false }, "Open the room", "Back");
        if (netMsg != "") Text(netMsg, x, 566 * s, 20 * s, Rose);
        if (c == 1 || IsKeyPressed(KeyboardKey.Escape)) { netMsg = ""; Go(Screen.Online); return; }
        if (c != 0) return;
        string room = hostForm[0].Trim(), pw = hostForm[1];
        if (room.Length == 0) { netMsg = "Give the room a name"; return; }
        if (pw.Length < 8) { netMsg = "Use a password of at least 8 characters"; return; }
        if (!int.TryParse(hostForm[2], out int port) || port is < 1024 or > 65535) { netMsg = "The port should be a number from 1024 to 65535 (27015 is usual)"; return; }
        try { host = new HostSession(room, pw, port); }
        catch (Exception e) { netMsg = $"Couldn't open port {port}: {e.Message}"; return; }
        save.NetRoom = room; save.NetPort = port; save.NetName = hostForm[3] = Net.CleanName(hostForm[3]); Save(); hostForm[1] = "";
        players = 1; local = new[] { 0 }; netMsg = ""; Go(Screen.Lobby);
    }

    void JoinForm(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .82f)); float x = W / 2 - 400 * s;
        Text("JOIN A GAME", x, 60 * s, 50 * s, Gold);
        Text("Paste the host's join link (lint://...) or type their address, then the room name and", x, 130 * s, 20 * s, Paper);
        Text("password they gave you. Ctrl+V pastes.", x, 156 * s, 20 * s, Paper);
        // A pasted join link fills in the room as well.
        if (Net.ParseLink(joinForm[0], out var la, out var lp, out var lr)) { joinForm[0] = lp == SecureLink.Port ? la : $"{(la.Contains(':') ? $"[{la}]" : la)}:{lp}"; if (lr != "") joinForm[1] = lr; }
        bool busy = joining != null;
        int c = Form(x, 210 * s, new[] { "Host address", "Room name", "Password", "Your name" }, joinForm, new[] { false, false, true, false }, busy ? "Connecting..." : "Join", "Back");
        if (netMsg != "") Text(netMsg, x, 566 * s, 20 * s, Rose);
        if (c == 1 || IsKeyPressed(KeyboardKey.Escape)) { joining = null; netMsg = ""; Go(Screen.Online); return; }
        if (c != 0 || busy) return;
        if (!Net.SplitHost(joinForm[0], out var addr, out int port)) { netMsg = "Type the host's address, like 192.168.1.20 or 192.168.1.20:27015"; return; }
        string room = joinForm[1].Trim(), pw = joinForm[2];
        if (room.Length == 0 || pw.Length == 0) { netMsg = "Fill in the room name and password"; return; }
        save.NetAddress = joinForm[0].Trim(); save.NetRoom = room; save.NetName = joinForm[3] = Net.CleanName(joinForm[3]); Save(); netMsg = ""; joinAddress = addr;
        joining = Task.Run(() => SecureLink.Connect(addr, port, room, pw));
    }

    List<string>? lobbyIps; float lobbyIpsAt;
    void Lobby(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .82f)); float x = W / 2 - 420 * s;
        if (guest != null)
        {
            Text("JOINED", x, 60 * s, 50 * s, Gold);
            Text($"Connected securely to {guest.Address}.", x, 130 * s, 20 * s, Paper);
            Text(guest.InLobby > 0 ? $"{guest.InLobby} of {World.MaxPlayers} players in the room. You're player {guest.You + 1}." : "Waiting for the room...", x, 158 * s, 20 * s, Paper);
            Text("Waiting for the host to start the night...", x, 200 * s, 20 * s, Dim);
            int g = Menu(x, 260 * s, "Visit the workshop", "Leave");
            if (g == 0) OpenShop(Screen.Lobby); else if (g == 1 || IsKeyPressed(KeyboardKey.Escape)) LeaveOnline();
            return;
        }
        if (host == null) { Go(Screen.Online); return; }
        if (lobbyIps == null || time - lobbyIpsAt > 5) { lobbyIps = NetHost.LocalAddresses(); lobbyIpsAt = time; }
        var ips = lobbyIps; string? pub = host.Net.PublicAddress;
        // Friends on the internet need the public address; the link uses it once the router has agreed to forward the port.
        string addr = pub ?? ips.FirstOrDefault() ?? "your-address", link = Net.Link(addr, host.Net.Port, host.Net.Room);
        Text($"ROOM: {host.Net.Room}", x, 50 * s, 46 * s, Gold);
        Text($"{host.Players} of {World.MaxPlayers} players in: you{(save.NetName != "" ? $" ({save.NetName})" : "")}{string.Concat(host.Net.Peers.Where(q => !q.Link.Closed).Select((q, i) => $", {(q.Name != "" ? q.Name : $"player {i + 2}")}"))}", x, 112 * s, 20 * s, Paper);
        Text(pub != null ? $"Over the internet: join at {port(pub)}" : $"Over the internet: {host.Net.Forwarding}", x, 150 * s, 20 * s, pub != null ? Paper : Gold);
        if (pub == null && host.Net.Forwarding.Contains("by hand")) Text($"(Forward TCP port {host.Net.Port} to {ips.FirstOrDefault() ?? "this PC"} in your router's settings, then use its public address.)", x, 174 * s, 20 * s, Dim);
        Text($"Same house or network: join at {(ips.Count > 0 ? string.Join(" or ", ips.Take(2).Select(i => port(i))) : "this PC's address")}", x, 202 * s, 20 * s, Paper);
        Text($"Join link: {link}   (send the password separately)", x, 236 * s, 20 * s, Mint);
        int c = Menu(x, 290 * s, $"Start night {run.Night}", "Copy the join link", "Close the room");
        if (netMsg != "") Text(netMsg, x, 500 * s, 20 * s, Mint);
        if (c == 0) { netMsg = ""; ChooseHeist(Screen.Lobby); }
        else if (c == 1) { SetClipboardText(link); netMsg = pub != null ? "Join link copied (with your internet address). Tell friends the password another way." : "Join link copied (same-network address). Tell friends the password another way."; }
        else if (c == 2 || IsKeyPressed(KeyboardKey.Escape)) LeaveOnline();
        string port(string ip) => host.Net.Port == SecureLink.Port ? ip : $"{ip}:{host.Net.Port}";
    }

    /// <summary>A little form: text fields (secret ones show stars) and buttons under them. Up, Down or Tab move between
    /// rows, typing fills the selected field, Ctrl+V pastes, and Enter or a click presses a button (returns its index).</summary>
    int Form(float x, float y, string[] labels, string[] values, bool[] secret, params string[] buttons)
    {
        float s = S; int rows = labels.Length + buttons.Length, hit = -1;
        bool shift = IsKeyDown(KeyboardKey.LeftShift) || IsKeyDown(KeyboardKey.RightShift), ctrl = IsKeyDown(KeyboardKey.LeftControl) || IsKeyDown(KeyboardKey.RightControl);
        int d = (IsKeyPressed(KeyboardKey.Down) || (IsKeyPressed(KeyboardKey.Tab) && !shift) ? 1 : 0) - (IsKeyPressed(KeyboardKey.Up) || (IsKeyPressed(KeyboardKey.Tab) && shift) ? 1 : 0);
        menu = (menu + d + rows) % rows;
        if (menu < labels.Length)
        {
            ref string v = ref values[menu];
            for (int ch = GetCharPressed(); ch > 0; ch = GetCharPressed()) if (ch >= 32 && ch < 127 && v.Length < 80) v += (char)ch;
            if ((IsKeyPressed(KeyboardKey.Backspace) || IsKeyPressedRepeat(KeyboardKey.Backspace)) && v.Length > 0) v = v[..^1];
            if (ctrl && IsKeyPressed(KeyboardKey.V)) { var clip = GetClipboardText_() ?? ""; v = (v + new string(clip.Where(ch => ch >= 32 && ch < 127).ToArray())).Trim(); if (v.Length > 200) v = v[..200]; }
            if (IsKeyPressed(KeyboardKey.Enter)) menu++;
        }
        else if (IsKeyPressed(KeyboardKey.Enter)) hit = menu - labels.Length;
        else while (GetCharPressed() > 0) { }
        float yy = y;
        for (int i = 0; i < rows; i++)
        {
            bool field = i < labels.Length; var r = field ? new Rectangle(x + 220 * s, yy - 6 * s, 580 * s, 38 * s) : new Rectangle(x - 12 * s, yy - 8 * s, 440 * s, 42 * s);
            bool over = CheckCollisionPointRec(GetMousePosition(), field ? new Rectangle(x, r.Y, r.X + r.Width - x, r.Height) : r);
            if (over && IsMouseButtonPressed(MouseButton.Left)) { menu = i; if (!field) hit = i - labels.Length; }
            if (field)
            {
                Text(labels[i], x, yy + 3 * s, 20 * s, menu == i ? Gold : Dim);
                DrawRectangleRounded(r, .3f, 6, Fade(Paper, .1f)); if (menu == i) DrawRectangleRoundedLinesEx(r, .3f, 6, 2 * s, Gold);
                string shown = secret[i] ? new string('*', values[i].Length) : values[i];
                while (shown.Length > 0 && MeasureTextEx(GetFontDefault(), shown, 20 * s, 2 * s).X > r.Width - 30 * s) shown = shown[1..];
                Text(shown + (menu == i && time % 1 < .55f ? "_" : ""), r.X + 12 * s, yy + 3 * s, 20 * s, Paper);
                yy += 52 * s;
            }
            else
            {
                if (i == labels.Length) yy += 16 * s;
                string b = buttons[i - labels.Length];
                if (menu == i) { DrawRectangleRounded(r, .4f, 6, Gold); DrawTextEx(GetFontDefault(), b, new(x, yy + 3 * s), 20 * s, 2 * s, Ink); } else Text(b, x, yy + 3 * s, 20 * s, Paper);
                yy += 48 * s;
            }
        }
        return hit;
    }

    void Shared(float W)
    {
        float s = S; int t = (int)MathF.Ceiling(world.Time); Panel(W / 2 - 150 * s, 10 * s, 300 * s, 74 * s);
        Text($"{t / 60}:{t % 60:00}", W / 2, 16 * s, 30 * s, world.Overdrive && time % 1 < .5f ? Rose : Paper, .5f);
        float f = Math.Clamp(world.Banked / (float)world.Quota, 0, 1); var bar = new Rectangle(W / 2 - 130 * s, 50 * s, 260 * s, 24 * s);
        DrawRectangleRounded(bar, .6f, 6, new Color(70, 62, 92, 255)); if (f > .06f) DrawRectangleRounded(new Rectangle(bar.X, bar.Y, bar.Width * f, bar.Height), .6f, 6, f >= 1 ? new Color(52, 150, 108, 255) : new Color(176, 116, 40, 255));
        Text($"${world.Banked} / ${world.Quota}", W / 2, 53 * s, 20 * s, Paper, .5f);
    }

    void Hud(int i, Rectangle r)
    {
        var e = eyes[i]; var p = world.Players[i]; float s = S, H = r.Height; int vw = (int)r.Width;
        BeginScissorMode((int)r.X, 0, vw, (int)H);
        Vector2 Proj(Vector3 v) => GetWorldToScreenEx(v, e.Cam, vw, (int)H) + new Vector2(r.X, 0);
        bool Front(Vector3 v) => Vector3.Dot(v - e.Cam.Position, e.Cam.Target - e.Cam.Position) > .5f;

        // Markers pinned to the screen edge when out of view: ways in while outside, the vent once inside.
        void Marker(Vector3 m, string label, Color c)
        {
            var f3 = Vector3.Normalize(e.Cam.Target - e.Cam.Position); var rt = Vector3.Normalize(Vector3.Cross(f3, Vector3.UnitY)); Vector2 at;
            if (Front(m)) at = Proj(m); else at = new(r.X + (Vector3.Dot(m - e.Cam.Position, rt) > 0 ? vw : 0), H * .6f);
            at.X = Math.Clamp(at.X, r.X + 50 * s, r.X + vw - 50 * s); at.Y = Math.Clamp(at.Y, 120 * s, H - 150 * s);
            DrawPoly(at, 4, 9 * s, 0, c); Text($"{label} {Vector3.Distance(p.Pos, m):0}", at.X, at.Y + 12 * s, 20 * s, c, .5f);
        }
        var vent = world.Level.Vent + new Vector3(0, 1.6f, 0);
        if (world.Level.Inside(p.Pos)) { if (world.VentFound && Vector3.Distance(p.Pos, vent) > 5) Marker(vent, "VENT", Mint); }
        else foreach (var (pos, name) in world.Level.Entries) if (Vector3.Distance(p.Pos, pos) > 2.5f) Marker(pos, name, Gold);
        var here = world.Level.RoomAt(p.Pos); if (here != null) e.Room = here.Name; else if (!world.Level.Inside(p.Pos)) e.Room = world.Level.OutsideName(p.Pos);
        // Online: a small name tag over another player's bunny while you're looking at them (and can see them).
        if (Online)
        {
            var fwd = Vector3.Normalize(e.Cam.Target - e.Cam.Position); var me = Viewed(i);
            foreach (var o in world.Players)
            {
                if (o.Id == p.Id || o == me || o.Out) continue;
                var a = o.Pos + new Vector3(0, 1.3f, 0); var to = a - e.Cam.Position; float dist = to.Length();
                if (dist > 30 || dist < .5f || !Front(a)) continue;
                float cos = Vector3.Dot(to / dist, fwd), need = MathF.Cos(MathF.Max(.14f, MathF.Atan(1.6f / dist))); // about 8 degrees, wider up close
                if (cos < need || !world.Level.Sees(e.Cam.Position, o.Centre)) continue;
                var at = Proj(a); Text(o.Label, at.X, at.Y - 18 * s, 16 * s, Fade(Paper, Math.Clamp((cos - need) / (1 - need) * 4, .45f, 1)), .5f);
            }
        }
        foreach (var v in world.Vacuums)
        {
            var a = v.Pos + new Vector3(0, 2.1f, 0); if (!Front(a) || Vector3.Distance(a, e.Cam.Position) > 34) continue; var q = Proj(a);
            if (v.Stun > 0) Text("z z z", q.X, q.Y, 20 * s, new Color(140, 200, 255, 255), .5f);
            else if (v.State == Vacuum.Mode.Chase) Text("!", q.X, q.Y - 20 * s, 50 * s, Rose, .5f);
            else if (v.State != Vacuum.Mode.Patrol) Text("?", q.X, q.Y - 10 * s, 40 * s, Gold, .5f);
            if (v.Alert > .02f && v.State != Vacuum.Mode.Chase) { DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s, 7 * s), Ink); DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s * v.Alert, 7 * s), Rose); }
        }
        foreach (var h in world.Humans)
        {
            var a = h.Pos + new Vector3(0, 9.2f, 0); if (!Front(a) || Vector3.Distance(a, e.Cam.Position) > 44) continue; var q = Proj(a);
            if (h.State is Human.Mode.Chase or Human.Mode.Swing) Text("!", q.X, q.Y - 20 * s, 50 * s, Rose, .5f);
            else if (h.State is Human.Mode.Investigate or Human.Mode.Search) Text("?", q.X, q.Y - 10 * s, 40 * s, Gold, .5f);
            if (h.Alert > .02f && h.State is not (Human.Mode.Chase or Human.Mode.Swing)) { DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s, 7 * s), Ink); DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s * h.Alert, 7 * s), Rose); }
        }
        foreach (var c in world.Cats)
        {
            var a = c.Pos + new Vector3(0, 3.2f + c.Ground, 0); if (!Front(a) || Vector3.Distance(a, e.Cam.Position) > 34) continue; var q = Proj(a);
            if (c.State is Cat.Mode.Chase or Cat.Mode.Pounce or Cat.Mode.Watch) Text("!", q.X, q.Y - 20 * s, 50 * s, Rose, .5f);
            else if (c.State is Cat.Mode.Stalk or Cat.Mode.Search) Text("?", q.X, q.Y - 10 * s, 40 * s, Gold, .5f);
            else if (c.Bored) Text("~", q.X, q.Y - 10 * s, 36 * s, new Color(140, 200, 255, 255), .5f);
            if (c.Alert > .02f && c.State is not (Cat.Mode.Chase or Cat.Mode.Pounce or Cat.Mode.Watch)) { DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s, 7 * s), Ink); DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s * c.Alert, 7 * s), Rose); }
        }
        foreach (var d in world.Dusters) if (d.Alert > .02f && Front(d.Pos)) { var q = Proj(d.Pos + new Vector3(0, 2, 0)); Text(d.Swoop > 0 ? "!" : "?", q.X, q.Y, 40 * s, d.Swoop > 0 ? Rose : Gold, .5f); }
        // Being watched from off screen still matters.
        float hot = world.Vacuums.Where(v => v.Stun <= 0).Select(v => v.State == Vacuum.Mode.Chase ? 1 : v.Alert * .6f)
            .Concat(world.Humans.Select(h => h.State is Human.Mode.Chase or Human.Mode.Swing ? 1 : h.Alert * .6f))
            .Concat(world.Cats.Select(c => c.State is Cat.Mode.Chase or Cat.Mode.Pounce ? 1 : c.Alert * .6f)).DefaultIfEmpty(0).Max();
        if (hot > .05f) { int g = (int)(70 * s); var c = Fade(Rose, hot * (.35f + .12f * MathF.Sin(time * 9))); DrawRectangleGradientH((int)r.X, 0, g, (int)H, c, Fade(Rose, 0)); DrawRectangleGradientH((int)r.X + vw - g, 0, g, (int)H, Fade(Rose, 0), c); }

        if (p.Target != null && p.Active)
        {
            var q = Proj(p.Target.Pos + new Vector3(0, 1.5f, 0)); bool wd = p.Target.Def == world.Wanted, fits = p.Weight + p.Target.Def.Weight <= p.Capacity; string n = $"{p.Target.Def.Name}  ${p.Target.Value(world.Wanted)}";
            string sub = fits ? $"{(Slot(i) == 0 ? "E" : "Enter")} to grab, weight {p.Target.Def.Weight}{(p.Target.Def.Fragile ? ", fragile" : "")}" : "Too heavy right now";
            float w = MathF.Max(MeasureTextEx(GetFontDefault(), n, 20 * s, 2 * s).X, MeasureTextEx(GetFontDefault(), sub, 20 * s, 2 * s).X) + 28 * s;
            q.X = Math.Clamp(q.X, r.X + w / 2 + 8, r.X + vw - w / 2 - 8); q.Y = MathF.Max(q.Y, 160 * s);
            Panel(q.X - w / 2, q.Y - 54 * s, w, 58 * s, .85f); Text(n, q.X, q.Y - 47 * s, 20 * s, wd ? Gold : Paper, .5f); Text(sub, q.X, q.Y - 22 * s, 20 * s, fits ? Dim : Rose, .5f);
        }

        // Crosshair: gold when there's something to grab.
        if (p.Active) { var c = new Vector2(r.X + vw / 2, H / 2); var col = p.Target != null ? Gold : Fade(Paper, .7f); DrawCircleV(c, 5.5f * s, Fade(Ink, .55f)); DrawCircleV(c, 3.8f * s, col); }
        float x = r.X + 18 * s, y = H - 128 * s; Text(e.Room, x + 4 * s, y - 28 * s, 20 * s, Dim); Panel(x, y, 300 * s, 110 * s);
        Text($"Load {p.Weight}/{p.Capacity}", x + 14 * s, y + 11 * s, 20 * s, p.Weight >= p.Capacity || !p.CanClimb ? Rose : p.Heavy(world) ? Gold : Paper);
        // Load warnings sit above the room name.
        string warn = (p.Heavy(world) ? "SLOWED" : "") + (p.Heavy(world) && !p.CanClimb ? "  " : "") + (p.CanClimb ? "" : "CAN'T CLIMB");
        if (warn != "") Text(warn, x + 4 * s, y - 54 * s, 20 * s, p.CanClimb ? Gold : Rose); Text($"${p.Held.Sum(l => l.Value(world.Wanted))}", x + 286 * s, y + 11 * s, 20 * s, Gold, 1);
        for (int k = 0; k < p.Capacity; k++) { float cw = 272 * s / p.Capacity; DrawRectangleRec(new Rectangle(x + 14 * s + k * cw, y + 36 * s, cw - 3 * s, 12 * s), k < p.Weight ? Gold : new Color(80, 72, 104, 255)); }
        // Static (for climbing) only charges as you run along the ground; stamina (for running) refills by itself.
        var track = new Color(80, 72, 104, 255);
        Text("Static", x + 14 * s, y + 57 * s, 20 * s, Dim); DrawRectangleRec(new Rectangle(x + 96 * s, y + 61 * s, 190 * s, 10 * s), track);
        var zap = !p.CanClimb ? new Color(110, 100, 130, 255) : p.Static < .3f ? Rose : new Color(130, 200, 255, 255);
        if (p.Sprinting && p.Grounded && p.Static < 1 && (int)(GetTime() * 12) % 2 == 0) zap = new Color(220, 240, 255, 255); // crackles while charging
        DrawRectangleRec(new Rectangle(x + 96 * s, y + 61 * s, 190 * s * Math.Clamp(p.Static, 0, 1), 10 * s), zap);
        Text("Stamina", x + 14 * s, y + 81 * s, 20 * s, Dim); DrawRectangleRec(new Rectangle(x + 96 * s, y + 85 * s, 190 * s, 10 * s), track);
        DrawRectangleRec(new Rectangle(x + 96 * s, y + 85 * s, 190 * s * Math.Clamp(p.Stamina, 0, 1), 10 * s), p.Winded ? Rose : new Color(140, 230, 160, 255));
        float rx = r.X + vw - 18 * s; Text($"Lives {world.Lives}", rx, H - 72 * s, 20 * s, world.Lives <= 1 ? Rose : Paper, 1); Text($"Wanted: {world.Wanted.Name}", rx, H - 44 * s, 20 * s, Gold, 1);
        if (!world.VentFound && world.Level.Inside(p.Pos)) Text("Vent: not found yet", rx, H - 100 * s, 20 * s, Dim, 1);
        // How much the person on duty has noticed is gone.
        foreach (var h in world.Humans) if (h.Suspicion > 0)
        {
            string cap = h.Guard ? "Guard" : h.Elf ? "Head elf" : "Maid";
            Text(h.Alarms > 0 ? $"{cap}: {h.Alarms}x ALARM, {h.Suspicion}/{h.NextAlarm} missing" : $"{cap}: suspicious ({h.Suspicion}/{h.NextAlarm} missing)", rx, H - (world.VentFound || !world.Level.Inside(p.Pos) ? 100 : 128) * s, 20 * s, h.Alarms > 0 ? Rose : Gold, 1);
        }

        if (world.InVent(p) && world.Banked >= world.Quota && p.Active)
        {
            Text(world.LeaveHold > 0 ? "Leaving..." : world.Players.Count > 1 ? "Everyone on the vent, then hold grab to leave" : "Hold E to leave", r.X + vw / 2, H * .7f, 20 * s, Mint, .5f);
            DrawRectangleRec(new Rectangle(r.X + vw / 2 - 100 * s, H * .7f + 28 * s, 200 * s * Math.Clamp(world.LeaveHold / .9f, 0, 1), 8 * s), Mint);
        }
        if (!p.Active) Text(p.Out ? "Out for the night" : p.CaughtBy, r.X + vw / 2, H * .42f, 40 * s, Rose, .5f);
        else if (e.ToastT > 0)
        {
            // Long messages wrap so they fit half a screen in co-op.
            var lines = new List<string> { "" }; foreach (var word in e.Toast.Split(' ')) { if (MeasureTextEx(GetFontDefault(), lines[^1] + " " + word, 20 * s, 2 * s).X > vw - 60 * s) lines.Add(""); lines[^1] = (lines[^1] + " " + word).Trim(); }
            for (int k = 0; k < lines.Count; k++) Text(lines[k], r.X + vw / 2, (104 + k * 26) * s, 20 * s, Fade(Paper, MathF.Min(1, e.ToastT * 2)), .5f);
        }
        EndScissorMode();
    }

    // ---- developer screenshots -------------------------------------------------------------
    bool shooting;
    public void Shots(string dir)
    {
        shooting = true;
        Directory.CreateDirectory(dir); save = new SaveData { Night = 5, Cash = 420 }; save.Up.Levels[0] = 2;
        void Snap(string n) { for (int i = 0; i < 2; i++) { BeginDrawing(); DrawAll(); EndDrawing(); } var im = LoadImageFromScreen(); ExportImage(im, Path.Combine(dir, n + ".png")); UnloadImage(im); }
        TitleCam(); time = 1; Snap("1-title"); Go(Screen.Help); Snap("2-help"); Go(Screen.Shop); Snap("3-shop"); players = 2; shopFor = 1; save.Up2.Levels[3] = 1; Snap("3b-shop-player-2"); players = 1; shopFor = 0; ChooseHeist(Screen.Title); Snap("3a-heist");
        // The online screens: the choice, both forms, and a lobby (hosted on this PC only).
        save.Online.Night = 3; save.Online.Cash = 610; Go(Screen.Online); Snap("3b-online");
        hostForm[0] = "Attic Heist"; hostForm[1] = "dusty-bunny-42"; hostForm[2] = "27015"; hostForm[3] = "Biscuit"; Go(Screen.HostForm); Snap("3c-host");
        joinForm[0] = "192.168.1.20"; joinForm[1] = "Attic Heist"; joinForm[2] = "dusty-bunny-42"; joinForm[3] = "Pip"; Go(Screen.JoinForm); menu = 2; Snap("3d-join");
        host = new HostSession("Attic Heist", "dusty-bunny-42", 0, loopbackOnly: true); Go(Screen.Lobby); Snap("3e-lobby"); LeaveOnline(); Go(Screen.Title);
        // This game as a guest in someone else's: the lobby, then a night streamed from a host running here alongside.
        using (var other = new HostSession("Den", "fluffy-paws-9", 0, loopbackOnly: true))
        {
            save.NetName = "Pip"; guest = new ClientSession(SecureLink.Connect("127.0.0.1", other.Net.Port, "Den", "fluffy-paws-9"), "127.0.0.1");
            for (int i = 0; i < 100 && other.Guests < 1; i++) Thread.Sleep(20);
            other.Lobby(); Go(Screen.Lobby); for (int i = 0; i < 10; i++) { Thread.Sleep(10); NetIdle(); } Snap("3f-guest-lobby");
            var hw = other.Begin(9, 3, Site.House, new Upgrades(), "Biscuit"); var hp = new PlayerInput[World.MaxPlayers];
            for (int i = 0; i < 20 && screen != Screen.Play; i++) { Thread.Sleep(20); NetIdle(); }
            for (int f = 0; f < 90; f++)
            {
                other.Pump(hp); hp[0] = new PlayerInput { Move = new(-.3f, -1) }; hw.Update(hp, 1 / 60f); other.Send(1 / 60f); hw.Events.Clear();
                Thread.Sleep(5); Play(1 / 60f, false);
            }
            eyes[local[0]].Yaw = MathF.PI; Follow(local[0], 1); Snap("3g-guest-night");
            // Looking at the host's bunny shows their name.
            { var d = world.Players[0].Pos - world.Players[local[0]].Pos; eyes[local[0]].Yaw = MathF.Atan2(-d.X, -d.Z); eyes[local[0]].Pitch = -.05f; Follow(local[0], 1); Snap("3h-name-tag"); }
            LeaveOnline(); Go(Screen.Title);
        }
        StartNight(5); var p = world.Players[0]; for (int i = 0; i < 30; i++) { world.Update(new PlayerInput[1], 1 / 60f); Follow(0, .05f); } Snap("4-start");
        void Put(Vector3 at, float yaw, float pitch) { p.Pos = at; p.Vel = default; eyes[0].Yaw = yaw; eyes[0].Pitch = pitch; eyes[0].Look = at; eyes[0].Dist = 7; for (int i = 0; i < 25; i++) { p.Update(world, default, 1 / 60f); Follow(0, .05f); } }
        var big = world.Loots.OrderByDescending(l => l.Pos.Y).ToList();
        foreach (var l in world.Loots.Take(5)) { l.Holder = p; l.Resting = false; p.Held.Add(l); }
        Put(big[2].Pos + new Vector3(.9f, .3f, .3f), 1.1f, .5f); Snap("5-high");
        var v = world.Vacuums[0]; Vector3 cell = world.Level.NearestFree(new(world.Level.W / 2, 0, Level.Margin + Level.Cell));
        v.Pos = cell; v.Yaw = MathF.PI / 2; v.State = Vacuum.Mode.Chase; v.Alert = 1; Put(cell + new Vector3(5, .1f, .4f), MathF.PI / 2 + .5f, .3f); p.Facing = MathF.PI / 2; eyes[0].Yaw = MathF.PI / 2; Snap("6-chase");
        v.State = Vacuum.Mode.Patrol; v.Alert = 0; Put(cell + new Vector3(-1, .1f, 5), .6f, .9f);
        eyes[0].Cam = new Camera3D(new(world.Level.W / 2, 34, world.Level.D + 14), new(world.Level.W / 2, 0, world.Level.D / 2 - 1), Vector3.UnitY, 50, CameraProjection.Perspective); Snap("7-overview");
        Grounds("7");
        // Chairs at a table, to check they're in proportion.
        var seats = world.Level.Solids.Where(s => { var z = s.B.Max - s.B.Min; return MathF.Abs(z.X - Level.ChairW) < .01f && MathF.Abs(z.Z - Level.ChairW) < .01f && MathF.Abs(s.B.Max.Y - Level.ChairSeat) < .01f; }).ToList();
        if (seats.Count > 0)
        {
            var ch = (seats[seats.Count / 2].B.Min + seats[seats.Count / 2].B.Max) / 2;
            var tbl = world.Level.Solids.Where(s => MathF.Abs(s.B.Max.Y - Level.TableH) < .01f).OrderBy(s => Vector3.Distance((s.B.Min + s.B.Max) / 2, ch)).FirstOrDefault();
            var mid = tbl != null ? ((tbl.B.Min + tbl.B.Max) / 2 + ch) / 2 : ch; mid.Y = 2.5f;
            eyes[0].Cam = new Camera3D(mid + new Vector3(9, 6, 9), mid, Vector3.UnitY, 50, CameraProjection.Perspective); Snap("7e-table-chairs");
        }
        // The vacuum half under a sofa or armchair.
        var sofa = world.Level.Solids.FirstOrDefault(s => MathF.Abs(s.B.Min.Y - Level.Gap) < .01f && s.B.Max.Y > 2 && s.B.Max.Z < world.Level.HouseD && world.Level.Free((int)((s.B.Min.X + s.B.Max.X) / 2), (int)((s.B.Min.Z + s.B.Max.Z) / 2)));
        if (sofa != null)
        {
            var sm = (sofa.B.Min + sofa.B.Max) / 2; sm.Y = 0; var sz = sofa.B.Max - sofa.B.Min; var out1 = sz.X < sz.Z ? Vector3.UnitX : Vector3.UnitZ;
            if (!world.Level.Free((int)(sm + out1 * 3).X, (int)(sm + out1 * 3).Z)) out1 = -out1;
            v.Pos = sm + out1 * .9f; v.Yaw = MathF.Atan2(-out1.X, -out1.Z); v.State = Vacuum.Mode.Patrol;
            var eye = sm + out1 * 8 + Vector3.Cross(out1, Vector3.UnitY) * 4 + new Vector3(0, 2.2f, 0);
            eyes[0].Cam = new Camera3D(eye, sm + new Vector3(0, .6f, 0), Vector3.UnitY, 50, CameraProjection.Perspective); Snap("7f-vacuum-under-sofa");
        }
        // A vacuum choked on loot, then the maid kneeling to fix it.
        {
            var lv = world.Level; var hm = world.Humans.FirstOrDefault(); var room = lv.Rooms.OrderBy(r => Vector3.Distance(r.Centre, hm?.Pos ?? lv.Start)).Skip(1).First();
            v.Pos = lv.NearestFree(room.Centre); v.Stun = 0; v.State = Vacuum.Mode.Patrol; v.Yaw = .7f; p.Pos = lv.Start;
            var piece = world.Loots.Where(l => l.Loose && l.Home.Y > 1).OrderBy(l => Vector3.Distance(l.Home, v.Pos)).First(); piece.Pos = v.Pos + new Vector3(0, 0, 1); piece.Resting = true;
            world.Update(new PlayerInput[1], 1 / 60f); world.Events.Clear();
            eyes[0].Cam = new Camera3D(v.Pos + new Vector3(4, 3, 5), v.Pos + new Vector3(0, .4f, 0), Vector3.UnitY, 50, CameraProjection.Perspective); Snap("7g-vacuum-jammed");
            for (int i = 0; i < 60 * 60 && hm != null && hm.State != Human.Mode.Mend; i++) { world.Update(new PlayerInput[1], 1 / 60f); world.Events.Clear(); }
            for (int i = 0; i < 40; i++) { world.Update(new PlayerInput[1], 1 / 60f); world.Events.Clear(); }
            if (hm != null) { var mid = (hm.Pos + v.Pos) / 2; eyes[0].Cam = new Camera3D(mid + new Vector3(9, 8, 11), mid + new Vector3(0, 2, 0), Vector3.UnitY, 50, CameraProjection.Perspective); Snap("7h-maid-fixing"); }
        }
        // The kitchen and the bathroom, each seen from both of its front corners, up near the ceiling.
        foreach (var (rm, n) in new[] { (world.Level.Kitchen, "7i-kitchen"), (world.Level.Bathroom, "7j-bathroom") })
        {
            if (rm == null) continue;
            for (int k = 0; k < 2; k++)
            {
                float ex = k == 0 ? rm.X0 + 1.2f : rm.X1 - 1.2f, ax = k == 0 ? rm.X1 - 2 : rm.X0 + 2;
                eyes[0].Cam = new Camera3D(new(ex, rm.Y + 11.5f, rm.Z1 - 1.2f), new(ax, rm.Y + 2.5f, rm.Z0 + 2), Vector3.UnitY, 62, CameraProjection.Perspective); Snap(k == 0 ? n : n + "-2");
            }
        }
        Stairs("7k");
        // Each flight of stairs: from the foot, looking up it, and from the landing above, looking down the stairwell.
        void Stairs(string n)
        {
            int k = 0;
            foreach (var fl in world.Level.Flights)
            {
                var foot = fl.P(fl.Bot - fl.Dir * 2.3f, fl.Y0 + 3.5f);
                eyes[0].Cam = new Camera3D(foot, fl.P(fl.End, fl.Y1 + 1), Vector3.UnitY, 70, CameraProjection.Perspective); Snap($"{n}-stairs{k}-up");
                var top = fl.P(fl.End + fl.Dir * 3, 0, -3.5f); top.Y = fl.Y1 + 9;
                eyes[0].Cam = new Camera3D(top, fl.P((fl.Bot + fl.End) / 2, fl.Y0 + 4), Vector3.UnitY, 60, CameraProjection.Perspective); Snap($"{n}-stairs{k}-down");
                k++;
            }
        }
        // Round the side and back: an overview from behind, then the back way in and the side window close up.
        void Grounds(string n)
        {
            var lv = world.Level;
            eyes[0].Cam = new Camera3D(new(lv.W / 2 + 20, 44, lv.MinZ - 18), new(lv.W / 2, 0, lv.HouseD / 2 - 4), Vector3.UnitY, 55, CameraProjection.Perspective); Snap(n + "b-back-overview");
            eyes[0].Cam = new Camera3D(new(lv.BackX + 6, 3.5f, -11), new(lv.BackX, 2.5f, -1), Vector3.UnitY, 60, CameraProjection.Perspective); Snap(n + "c-back-entry");
            eyes[0].Cam = new Camera3D(new(lv.SideAt + lv.SideOut * 9, 4.5f, lv.SideZ + 6), new(lv.SideAt, 5.5f, lv.SideZ), Vector3.UnitY, 60, CameraProjection.Perspective); Snap(n + "d-side-window");
            eyes[0].Cam = new Camera3D(lv.Bin + new Vector3(7, 5, 10), lv.Bin + new Vector3(0, 1.5f, 1), Vector3.UnitY, 55, CameraProjection.Perspective); Snap(n + "e-trash-can");
        }
        players = 2; save.Night = 1; StartNight(9); for (int i = 0; i < 30; i++) { world.Update(new PlayerInput[2], 1 / 60f); Follow(0, .05f); Follow(1, .05f); } eyes[1].Yaw = 1; Follow(1, .05f); Snap("8-coop");
        // A full online night: four bunnies, each in their own fur.
        players = 4; StartNight(9); for (int i = 0; i < 20; i++) world.Update(new PlayerInput[4], 1 / 60f);
        { var st = world.Level.Start; eyes[0].Cam = new Camera3D(st + new Vector3(.9f, 1.4f, -3.2f), st + new Vector3(.9f, .5f, 0), Vector3.UnitY, 55, CameraProjection.Perspective); Snap("8b-four-bunnies"); }
        // Museum night: the plaza, an overview, and a look round the galleries.
        players = 1; save.Night = 4; site = Site.Museum; StartNight(21); site = Site.House; p = world.Players[0];
        for (int i = 0; i < 30; i++) { world.Update(new PlayerInput[1], 1 / 60f); Follow(0, .05f); } Snap("10-museum-plaza");
        eyes[0].Cam = new Camera3D(new(world.Level.W / 2, 40, world.Level.D + 16), new(world.Level.W / 2, 0, world.Level.D / 2 - 4), Vector3.UnitY, 50, CameraProjection.Perspective); Snap("11-museum-overview"); Grounds("11"); Stairs("11f");
        var hall = world.Level.EntryRoom; Put(new Vector3(world.Level.DoorX, .1f, hall.Z1 - 3), 0, .05f); Snap("12-museum-hall");
        var deep = world.Level.Rooms.First(r => r.Row == 0 && r != world.Level.Vault); Put(deep.Centre + new Vector3(0, .1f, (deep.Z1 - deep.Z0) / 2 - 2.5f), 0, -.1f); Snap("13-museum-gallery");
        // The vault: its door standing ajar, seen from the gallery, then the strongroom inside.
        if (world.Level.Vault is Room vault)
        {
            var vd = world.Level.VaultDoorAt;
            eyes[0].Cam = new Camera3D(vd + new Vector3(7, 7, 15), vd + new Vector3(0, 4, 0), Vector3.UnitY, 55, CameraProjection.Perspective); Snap("13b-vault-door");
            eyes[0].Cam = new Camera3D(new(vault.X0 + 1.2f, vault.Y + 12, vault.Z1 - 1.2f), new(vault.X1 - 2, vault.Y + 2.5f, vault.Z0 + 2), Vector3.UnitY, 62, CameraProjection.Perspective); Snap("13d-vault-inside");
            eyes[0].Cam = new Camera3D(new(vault.X1 - 1.2f, vault.Y + 12, vault.Z0 + 1.2f), new(vault.X0 + 2, vault.Y + 2.5f, vault.Z1 - 2), Vector3.UnitY, 62, CameraProjection.Perspective); Snap("13e-vault-inside-2");
        }
        // The people on duty, seen from bunny height: the guard here, then the maid in a house.
        Kit(world.Cats[0], "16-museum-cat");
        Person(world.Humans[0], "14-guard");
        players = 1; save.Night = 4; StartNight(5); p = world.Players[0]; Person(world.Humans[0], "15-maid");
        Kit(world.Cats[0], "17-cat");
        // Santa's workshop: the snowy front yard, an overview, the tree, a look in every room, and the head elf.
        players = 1; save.Night = 3; site = Site.Workshop; StartNight(31); site = Site.House; p = world.Players[0];
        for (int i = 0; i < 30; i++) { world.Update(new PlayerInput[1], 1 / 60f); Follow(0, .05f); } Snap("20-workshop-yard");
        eyes[0].Cam = new Camera3D(new(world.Level.W / 2, 40, world.Level.D + 16), new(world.Level.W / 2, 0, world.Level.D / 2 - 4), Vector3.UnitY, 50, CameraProjection.Perspective); Snap("21-workshop-overview"); Grounds("21");
        { var dx = world.Level.DoorX; var hd = world.Level.HouseD; eyes[0].Cam = new Camera3D(new(dx + 6, 6, hd + 16), new(dx, 6, hd), Vector3.UnitY, 55, CameraProjection.Perspective); Snap("21b-workshop-front"); }
        Stairs("21f");
        foreach (var (rm, n) in world.Level.Rooms.Select((r, n) => (r, n)))
        {
            eyes[0].Cam = new Camera3D(new(rm.X0 + 1.2f, rm.Y + 12, rm.Z1 - 1.2f), new(rm.X1 - 2, rm.Y + 2.5f, rm.Z0 + 2), Vector3.UnitY, 62, CameraProjection.Perspective);
            Snap($"22-workshop-room{n}-{new string(rm.Name.Where(char.IsLetter).ToArray())}");
        }
        Person(world.Humans[0], "23-head-elf");
        // The cat close up at bunny height: strolling, sat, stalking and mid-pounce.
        void Kit(Cat c, string name)
        {
            var at = world.Level.CatNearestFree(world.Level.Start + new Vector3(5, 0, -5)); c.Pos = at; c.Base = at.Y; c.Yaw = 0; c.Ground = 0; if (name == "17-cat") c.Coat = 0; // in the open, where it shows
            void Pose(string n) { eyes[0].Cam = new Camera3D(at + new Vector3(4.2f, 1.6f, 2.4f), at + new Vector3(0, 1.1f, .3f), Vector3.UnitY, 55, CameraProjection.Perspective); Snap(name + n); }
            c.State = Cat.Mode.Prowl; c.Gait = 1; c.Crouch = 0; c.Phase = .8f; Pose("-walk");
            c.State = Cat.Mode.Sit; c.Gait = 0; Pose("-sit");
            c.State = Cat.Mode.Stalk; c.Crouch = 1; c.Gait = .5f; Pose("-stalk");
            c.State = Cat.Mode.Pounce; c.Crouch = 0; c.LeapDur = .55f; c.Leap = .25f; c.Pos = at + new Vector3(0, 1.4f, 0); Pose("-pounce"); c.Pos = at;
            c.State = Cat.Mode.Sit; c.Leap = 0;
        }
        void Person(Human h, string name)
        {
            var spot = world.Level.NearestFree(h.Pos + new Vector3(0, 0, 10), true); h.State = Human.Mode.Pause; h.Timer = 99;
            var look = h.Pos - spot; h.Yaw = MathF.Atan2(-look.X, -look.Z); float yaw = MathF.Atan2(-look.X, -look.Z); // the camera's yaw faces the other way
            Put(spot + new Vector3(0, .1f, 0), yaw, -.3f); p.Facing = h.Yaw + MathF.PI; h.Busy = 1; Snap(name);
            h.State = Human.Mode.Swing; h.Swing = Human.SwingTime * .6f; Snap(name + "-swing"); h.State = Human.Mode.Pause; h.Busy = 0;
            // Side on, mid-stride at a few points through the walk cycle.
            float face = h.Yaw; h.Yaw = face + MathF.PI / 2; h.State = Human.Mode.Patrol; h.Gait = 1; h.Speed = 3.5f;
            for (int i = 0; i < 3; i++) { h.Phase = .3f + i * 1.05f; Snap($"{name}-walk{i}"); }
            // Carrying a stray home, then bending to pick one up.
            var l = world.Loots.OrderByDescending(x => x.Def.Value).First(); h.Carrying = l; l.Carrier = h; h.Phase = 1.2f; Snap($"{name}-carry");
            h.Carrying = null; l.Carrier = null; h.Gait = 0; h.Speed = 0; h.State = Human.Mode.Stoop; h.Bend = 1; Snap($"{name}-stoop"); h.Bend = 0;
            h.Yaw = face; h.Gait = 0; h.Speed = 0; h.Phase = 0; h.State = Human.Mode.Pause;
        }
        world.Banked = 300; world.Won = true; world.EndText = "Clean getaway"; players = 1; site = Site.House; Finish(); TitleCam(); Snap("9-result");
        CloseAudioDevice(); CloseWindow();
    }
}
