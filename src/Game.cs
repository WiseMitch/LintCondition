using System.Numerics;
using System.Text.Json;
using Raylib_cs;
using static Raylib_cs.Raylib;
namespace LintCondition;

public class SaveData { public int Night { get; set; } = 1; public int Cash { get; set; } public int BestNight { get; set; } = 1; public int Lifetime { get; set; } public Upgrades Up { get; set; } = new(); public float Sens { get; set; } = 1; public float Volume { get; set; } = .7f; }

public class Game
{
    enum Screen { Title, Help, Play, Pause, Result, Shop }
    class Eye { public float Yaw = -MathF.PI / 2, Pitch = .38f, Dist = 6.5f; public Vector3 Look; public string Toast = ""; public float ToastT; public Camera3D Cam; }

    static readonly Color Ink = new(24, 20, 36, 255), Paper = new(246, 236, 214, 255), Gold = new(255, 200, 92, 255), Mint = new(143, 240, 192, 255), Rose = new(255, 108, 104, 255), Dim = new(178, 170, 196, 255);
    readonly Renderer gfx; readonly Audio snd; readonly string savePath; SaveData save = new();
    Screen screen = Screen.Title; World world; readonly Eye[] eyes = { new(), new() }; int players = 1, menu; float time, acc, shake; bool quit; int earned;
    float S => GetScreenHeight() / 720f;

    public Game()
    {
        SetTraceLogLevel(TraceLogLevel.Warning);
        SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint);
        InitWindow(1280, 720, "Lint Condition"); SetWindowMinSize(960, 540); SetExitKey(KeyboardKey.Null); SetTargetFPS(120);
        savePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LintCondition", "save.json");
        try { if (File.Exists(savePath)) save = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(savePath)) ?? new(); } catch { save = new(); }
        if (save.Up?.Levels is not { Length: 5 }) save.Up = new();
        save.Night = Math.Max(1, save.Night);
        gfx = new Renderer(); snd = new Audio { Volume = save.Volume };
        world = new World(11, 1, 1, new Upgrades()); gfx.SetLevel(world.Level);
    }
    void Save()
    {
        save.Volume = snd.Volume;
        try { Directory.CreateDirectory(Path.GetDirectoryName(savePath)!); File.WriteAllText(savePath, JsonSerializer.Serialize(save)); } catch { /* playing without a save is fine */ }
    }

    void StartNight(int? seed = null)
    {
        world = new World(seed ?? Random.Shared.Next(), save.Night, players, save.Up); gfx.SetLevel(world.Level); acc = 0; earned = 0;
        for (int i = 0; i < 2; i++) { eyes[i].Yaw = -.2f; eyes[i].Pitch = .38f; eyes[i].Look = world.Level.Vent; eyes[i].ToastT = 0; }
        foreach (var e in eyes) Toast(e, $"Night {save.Night}: stash ${world.Quota}. Buyer wants: {world.Wanted.Name} (double pay)", 5);
        Go(Screen.Play);
    }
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
            else Play(dt);
        }
        else { gfx.Tick(dt); TitleCam(); }
        snd.Update(dt, screen == Screen.Play ? world : null, screen == Screen.Pause);
        BeginDrawing(); DrawAll(); EndDrawing();
    }

    // ---- input ---------------------------------------------------------------------------
    readonly PlayerInput[] pending = new PlayerInput[2];
    PlayerInput Read(int i, float dt)
    {
        var e = eyes[i]; var r = new PlayerInput(); Vector2 m = default;
        bool D(KeyboardKey k) => IsKeyDown(k); bool P(KeyboardKey k) => IsKeyPressed(k);
        int pad = players == 1 ? 0 : IsGamepadAvailable(1) ? i : i == 1 ? 0 : -1;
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
        e.Pitch = Math.Clamp(e.Pitch, -.5f, 1.3f);
        var f = new Vector2(-MathF.Sin(e.Yaw), -MathF.Cos(e.Yaw)); var right = new Vector2(-f.Y, f.X);
        r.Move = f * m.Y + right * m.X; r.Aim = new(f.X, -MathF.Sin(e.Pitch - .38f), f.Y); return r;
    }

    void Play(float dt)
    {
        for (int i = 0; i < players; i++)
        {
            var n = Read(i, dt); var o = pending[i];
            // A press must survive until a simulation step consumes it.
            n.JumpPressed |= o.JumpPressed; n.GrabPressed |= o.GrabPressed; n.TossPressed |= o.TossPressed; pending[i] = n;
        }
        acc += dt; const float h = 1 / 120f;
        while (acc >= h)
        {
            acc -= h; world.Update(pending, h);
            for (int i = 0; i < 2; i++) { pending[i].JumpPressed = pending[i].GrabPressed = pending[i].TossPressed = false; }
        }
        Feedback(); gfx.Tick(dt); shake = MathF.Max(0, shake - dt * 2);
        for (int i = 0; i < players; i++) Follow(i, dt);
        if (world.Won || world.Lost) Finish();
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
                case Ev.Stomp: gfx.Burst(e.Pos + Vector3.UnitY, 18, new Color(120, 190, 255, 255), 3); shake = .5f; break;
                case Ev.Peck: gfx.Burst(e.Pos, 20, new Color(255, 160, 170, 255), 3); shake = .5f; break;
                case Ev.Chip: gfx.Burst(e.Pos, 10, Color.White, 2); break;
            }
            if (e.Text.Length > 1) for (int i = 0; i < players; i++) if (e.Player < 0 || e.Player == i) Toast(eyes[i], e.Text, e.Kind is Ev.QuotaMet or Ev.Minute ? 4 : 2);
        }
        world.Events.Clear();
    }

    void Follow(int i, float dt)
    {
        var e = eyes[i]; var p = world.Players[i]; if (p.Out && players > 1) p = world.Players[1 - i];
        e.ToastT -= dt; var look = p.Pos + new Vector3(0, 1.15f, 0);
        e.Look = Vector3.Distance(e.Look, look) > 12 ? look : Vector3.Lerp(e.Look, look, 1 - MathF.Exp(-16 * dt));
        var dir = new Vector3(MathF.Sin(e.Yaw) * MathF.Cos(e.Pitch), MathF.Sin(e.Pitch), MathF.Cos(e.Yaw) * MathF.Cos(e.Pitch));
        float free = MathF.Max(1.1f, world.Level.Ray(e.Look, dir, 6.8f) - .3f);
        e.Dist = free < e.Dist ? free : e.Dist + (free - e.Dist) * (1 - MathF.Exp(-5 * dt));
        var j = shake * .12f * new Vector3(MathF.Sin(time * 71), MathF.Sin(time * 83), 0);
        e.Cam = new Camera3D(e.Look + dir * e.Dist + j, e.Look + j, Vector3.UnitY, 62, CameraProjection.Perspective);
    }
    void TitleCam()
    {
        if (screen is Screen.Pause or Screen.Play) return;
        var p = world.Players[0]; p.Pos = world.Level.Vent + new Vector3(0, .13f, 0); p.Facing = MathF.PI / 2; p.Vel = default; float a = -MathF.PI / 2 + MathF.PI + MathF.Sin(time * .15f) * .35f;
        var at = p.Pos + new Vector3(0, .95f, 0); eyes[0].Cam = new Camera3D(at + new Vector3(MathF.Sin(a) * 4.2f, .75f, MathF.Cos(a) * 4.2f), at + new Vector3(0, .1f, 1.5f), Vector3.UnitY, 55, CameraProjection.Perspective);
    }

    void Finish()
    {
        if (world.Won) { earned = world.Banked; save.Cash += earned; save.Lifetime += earned; save.Night++; save.BestNight = Math.Max(save.BestNight, save.Night); }
        else { earned = -(save.Cash / 4); save.Cash += earned; }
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

    void DrawAll()
    {
        float W = GetScreenWidth(), H = GetScreenHeight(), s = S;
        gfx.Shadows(world, time); ClearBackground(new Color(10, 11, 20, 255));
        bool live = screen is Screen.Play or Screen.Pause;
        if (live && players == 2)
        {
            for (int i = 0; i < 2; i++) { var r = new Rectangle(i * W / 2, 0, W / 2, H); gfx.View(world, eyes[i].Cam, time, r, null); }
            for (int i = 0; i < 2; i++) Hud(i, new Rectangle(i * W / 2, 0, W / 2, H));
            DrawRectangleRec(new Rectangle(W / 2 - 2 * s, 0, 4 * s, H), Ink); Shared(W);
        }
        else { var r = new Rectangle(0, 0, W, H); gfx.View(world, eyes[0].Cam, time, r, null); if (live) { Hud(0, r); Shared(W); } }

        switch (screen)
        {
            case Screen.Title:
                DrawRectangleGradientH(0, 0, (int)(W * .62f), (int)H, Fade(Ink, .92f), Fade(Ink, 0));
                Text("LINT", 70 * s, 90 * s, 110 * s, Paper); Text("CONDITION", 70 * s, 185 * s, 70 * s, Gold);
                Text("A dust bunny's guide to after-hours antiques", 74 * s, 268 * s, 20 * s, Dim);
                int c = Menu(74 * s, 330 * s, $"Solo: night {save.Night}", $"Split-screen co-op: night {save.Night}", "How to play", save.Night > 1 || save.Cash > 0 ? "Start over from night 1" : "", "Quit");
                if (c is 0 or 1) { players = c + 1; StartNight(); }
                else if (c == 2) Go(Screen.Help); else if (c == 3) { save = new SaveData { BestNight = save.BestNight, Lifetime = save.Lifetime, Sens = save.Sens }; Save(); } else if (c == 4) quit = true;
                Text($"Cash ${save.Cash}   Furthest night {save.BestNight}   Lifetime haul ${save.Lifetime}", 74 * s, H - 50 * s, 20 * s, Dim); break;
            case Screen.Help: Help(W, H, s); break;
            case Screen.Pause:
                DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .65f)); Text("PAUSED", W / 2, 130 * s, 60 * s, Paper, .5f);
                int k = Menu(W / 2 - 190 * s, 240 * s, "Resume", $"Mouse sensitivity  < {save.Sens:0.0} >", $"Volume  < {snd.Volume * 100:0}% >", "Abandon night");
                int dx = (IsKeyPressed(KeyboardKey.Right) ? 1 : 0) - (IsKeyPressed(KeyboardKey.Left) ? 1 : 0);
                if (k == 1 || (menu == 1 && dx != 0)) { save.Sens += (dx == 0 ? 1 : dx) * .2f; if (save.Sens > 2.41f) save.Sens = .2f; if (save.Sens < .19f) save.Sens = .2f; }
                if (k == 2 || (menu == 2 && dx != 0)) { snd.Volume += (dx == 0 ? 1 : dx) * .1f; if (snd.Volume > 1.01f) snd.Volume = 0; if (snd.Volume < 0) snd.Volume = 0; }
                if (k == 0 || IsKeyPressed(KeyboardKey.Escape)) Go(Screen.Play); if (k == 3) { Save(); Go(Screen.Title); } break;
            case Screen.Result:
                DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .7f)); Text(world.EndText, W / 2, 130 * s, 50 * s, world.Won ? Mint : Rose, .5f);
                Text($"Stashed ${world.Banked} of ${world.Total}   (quota ${world.Quota})", W / 2, 215 * s, 30 * s, Paper, .5f);
                Text(world.Won ? $"${earned} added to your savings" : earned < 0 ? $"${-earned} of your savings got vacuumed up too" : "Nothing lost but dignity", W / 2, 262 * s, 20 * s, Gold, .5f);
                int q = Menu(W / 2 - 190 * s, 340 * s, "Visit the workshop", world.Won ? $"On to night {save.Night}" : $"Retry night {save.Night}", "Title screen");
                if (q == 0) Go(Screen.Shop); else if (q == 1) StartNight(); else if (q == 2) Go(Screen.Title); break;
            case Screen.Shop: Shop(W, H, s); break;
        }
        if (live) return;
        Text("F11 full screen", W - 20 * s, H - 50 * s, 20 * s, Dim, 1);
    }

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
            yy += 48 * s;
        }
        if (IsKeyPressed(KeyboardKey.Enter) || IsGamepadButtonPressed(0, GamepadButton.RightFaceDown)) hit = menu;
        return hit;
    }

    void Help(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .86f)); float x = W / 2 - 560 * s; Text("HOW TO PLAY", x, 40 * s, 40 * s, Gold);
        string[] t = {
            "Climb the furniture, stick loot to your fluff, and carry it to the glowing floor vent.",
            "Meet the quota, then hold grab on the vent to leave. Stay longer for more cash.",
            "Hold jump against anything vertical to cling and climb until your static runs out.",
            "The robot vacuum sees what its light touches and hears footsteps, thuds and piano keys.",
            "It cannot climb, and it will not touch you on the vent. Drop onto its back from high up to reboot it.",
            "Toss loot to make a distracting noise. Fragile pieces lose half their value if they land hard.",
            "From night 3 a flying feather duster guards the high shelves. Creep or drop to shake it off." };
        for (int i = 0; i < t.Length; i++) { DrawCircle((int)(x + 6 * s), (int)(120 * s + i * 34 * s), 4 * s, Mint); Text(t[i], x + 24 * s, 110 * s + i * 34 * s, 20 * s, Paper); }
        string[,] k = { { "", "Player 1", "Player 2", "Gamepad" }, { "Move", "WASD", "Arrow keys", "Left stick" }, { "Look", "Mouse", ", and .", "Right stick" }, { "Jump / climb", "Space", "Right Shift", "A" }, { "Grab / leave", "E or left click", "Enter", "X" }, { "Toss", "Q or right click", "Backspace", "Y or RB" }, { "Sprint", "Left Shift", "Right Ctrl", "LB or RT" }, { "Creep", "Left Ctrl or C", "/", "B or LT" } };
        for (int r = 0; r < 8; r++) for (int c = 0; c < 4; c++) Text(k[r, c], x + (c == 0 ? 0 : -60 + c * 280) * s, (372 + r * 32) * s, 20 * s, r == 0 ? Gold : c == 0 ? Dim : Paper);
        Text("Esc or click to go back", W / 2, H - 50 * s, 20 * s, Dim, .5f);
        if (IsKeyPressed(KeyboardKey.Escape) || IsKeyPressed(KeyboardKey.Enter) || IsMouseButtonPressed(MouseButton.Left) || IsGamepadButtonPressed(0, GamepadButton.RightFaceRight)) Go(Screen.Title);
    }

    void Shop(float W, float H, float s)
    {
        DrawRectangle(0, 0, (int)W, (int)H, Fade(Ink, .8f)); float x = W / 2 - 440 * s;
        Text("WORKSHOP", x, 60 * s, 50 * s, Gold); Text($"${save.Cash}", x + 880 * s, 66 * s, 40 * s, Mint, 1);
        var names = new string[6]; for (int i = 0; i < 5; i++) names[i] = Upgrades.Info[i].Name; names[5] = $"Start night {save.Night}";
        int c = Menu(x, 160 * s, names);
        for (int i = 0; i < 5; i++)
        {
            float y = 163 * s + i * 48 * s; int lv = save.Up.Levels[i]; bool max = lv >= Upgrades.Max;
            for (int j = 0; j < Upgrades.Max; j++) DrawRectangleRounded(new Rectangle(x + (330 + j * 28) * s, y + 3 * s, 20 * s, 14 * s), .5f, 4, menu == i ? (j < lv ? Ink : new Color(214, 160, 60, 255)) : j < lv ? Mint : new Color(80, 72, 104, 255));
            Text(Upgrades.Info[i].Text, x + 450 * s, y, 20 * s, Dim); Text(max ? "MAX" : $"${save.Up.Cost(i)}", x + 880 * s, y, 20 * s, max ? Mint : save.Cash >= save.Up.Cost(i) ? Gold : Rose, 1);
        }
        if (c is >= 0 and < 5 && save.Up.Levels[c] < Upgrades.Max)
        {
            int cost = save.Up.Cost(c); if (save.Cash >= cost) { save.Cash -= cost; save.Up.Levels[c]++; Save(); snd.Play(Ev.Deposit); } else snd.Play(Ev.Full);
        }
        if (c == 5) StartNight(); if (IsKeyPressed(KeyboardKey.Escape)) Go(Screen.Title);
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

        // Vent marker, pinned to the screen edge when it is out of view.
        var vent = world.Level.Vent + new Vector3(0, 1.6f, 0); float vd = Vector3.Distance(p.Pos, vent);
        if (vd > 5)
        {
            var f3 = Vector3.Normalize(e.Cam.Target - e.Cam.Position); var rt = Vector3.Normalize(Vector3.Cross(f3, Vector3.UnitY)); Vector2 at;
            if (Front(vent)) at = Proj(vent); else at = new(r.X + (Vector3.Dot(vent - e.Cam.Position, rt) > 0 ? vw : 0), H * .6f);
            at.X = Math.Clamp(at.X, r.X + 50 * s, r.X + vw - 50 * s); at.Y = Math.Clamp(at.Y, 120 * s, H - 150 * s);
            DrawPoly(at, 4, 9 * s, 0, Mint); Text($"VENT {vd:0}", at.X, at.Y + 12 * s, 20 * s, Mint, .5f);
        }
        foreach (var v in world.Vacuums)
        {
            var a = v.Pos + new Vector3(0, 2.1f, 0); if (!Front(a) || Vector3.Distance(a, e.Cam.Position) > 34) continue; var q = Proj(a);
            if (v.Stun > 0) Text("z z z", q.X, q.Y, 20 * s, new Color(140, 200, 255, 255), .5f);
            else if (v.State == Vacuum.Mode.Chase) Text("!", q.X, q.Y - 20 * s, 50 * s, Rose, .5f);
            else if (v.State != Vacuum.Mode.Patrol) Text("?", q.X, q.Y - 10 * s, 40 * s, Gold, .5f);
            if (v.Alert > .02f && v.State != Vacuum.Mode.Chase) { DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s, 7 * s), Ink); DrawRectangleRec(new Rectangle(q.X - 30 * s, q.Y + 32 * s, 60 * s * v.Alert, 7 * s), Rose); }
        }
        foreach (var d in world.Dusters) if (d.Alert > .02f && Front(d.Pos)) { var q = Proj(d.Pos + new Vector3(0, 2, 0)); Text(d.Swoop > 0 ? "!" : "?", q.X, q.Y, 40 * s, d.Swoop > 0 ? Rose : Gold, .5f); }
        // Being watched from off screen still matters.
        float hot = world.Vacuums.Where(v => v.Stun <= 0).Select(v => v.State == Vacuum.Mode.Chase ? 1 : v.Alert * .6f).DefaultIfEmpty(0).Max();
        if (hot > .05f) { int g = (int)(70 * s); var c = Fade(Rose, hot * (.35f + .12f * MathF.Sin(time * 9))); DrawRectangleGradientH((int)r.X, 0, g, (int)H, c, Fade(Rose, 0)); DrawRectangleGradientH((int)r.X + vw - g, 0, g, (int)H, Fade(Rose, 0), c); }

        if (p.Target != null && p.Active)
        {
            var q = Proj(p.Target.Pos + new Vector3(0, 1.5f, 0)); bool wd = p.Target.Def == world.Wanted, fits = p.Weight + p.Target.Def.Weight <= world.Capacity; string n = $"{p.Target.Def.Name}  ${p.Target.Value(world.Wanted)}";
            string sub = fits ? $"{(i == 0 ? "E" : "Enter")} to grab, weight {p.Target.Def.Weight}{(p.Target.Def.Fragile ? ", fragile" : "")}" : "Too heavy right now";
            float w = MathF.Max(MeasureTextEx(GetFontDefault(), n, 20 * s, 2 * s).X, MeasureTextEx(GetFontDefault(), sub, 20 * s, 2 * s).X) + 28 * s;
            q.X = Math.Clamp(q.X, r.X + w / 2 + 8, r.X + vw - w / 2 - 8); q.Y = MathF.Max(q.Y, 160 * s);
            Panel(q.X - w / 2, q.Y - 54 * s, w, 58 * s, .85f); Text(n, q.X, q.Y - 47 * s, 20 * s, wd ? Gold : Paper, .5f); Text(sub, q.X, q.Y - 22 * s, 20 * s, fits ? Dim : Rose, .5f);
        }

        float x = r.X + 18 * s, y = H - 104 * s; Panel(x, y, 300 * s, 86 * s);
        Text($"Load {p.Weight}/{world.Capacity}", x + 14 * s, y + 11 * s, 20 * s, p.Weight >= world.Capacity ? Rose : Paper); Text($"${p.Held.Sum(l => l.Value(world.Wanted))}", x + 286 * s, y + 11 * s, 20 * s, Gold, 1);
        for (int k = 0; k < world.Capacity; k++) { float cw = 272 * s / world.Capacity; DrawRectangleRec(new Rectangle(x + 14 * s + k * cw, y + 36 * s, cw - 3 * s, 12 * s), k < p.Weight ? Gold : new Color(80, 72, 104, 255)); }
        Text("Static", x + 14 * s, y + 57 * s, 20 * s, Dim); DrawRectangleRec(new Rectangle(x + 96 * s, y + 61 * s, 190 * s, 10 * s), new Color(80, 72, 104, 255));
        DrawRectangleRec(new Rectangle(x + 96 * s, y + 61 * s, 190 * s * MathF.Max(0, p.Stamina), 10 * s), p.Stamina < .3f ? Rose : new Color(130, 200, 255, 255));
        float rx = r.X + vw - 18 * s; Text($"Lives {world.Lives}", rx, H - 72 * s, 20 * s, world.Lives <= 1 ? Rose : Paper, 1); Text($"Wanted: {world.Wanted.Name}", rx, H - 44 * s, 20 * s, Gold, 1);

        if (world.InVent(p) && world.Banked >= world.Quota && p.Active)
        {
            Text(world.LeaveHold > 0 ? "Leaving..." : players > 1 ? "Everyone on the vent, then hold grab to leave" : "Hold E to leave", r.X + vw / 2, H * .7f, 20 * s, Mint, .5f);
            DrawRectangleRec(new Rectangle(r.X + vw / 2 - 100 * s, H * .7f + 28 * s, 200 * s * Math.Clamp(world.LeaveHold / .9f, 0, 1), 8 * s), Mint);
        }
        if (!p.Active) Text(p.Out ? "Out for the night" : "Hoovered up!", r.X + vw / 2, H * .42f, 40 * s, Rose, .5f);
        else if (e.ToastT > 0)
        {
            // Long messages wrap so they fit half a screen in co-op.
            var lines = new List<string> { "" }; foreach (var word in e.Toast.Split(' ')) { if (MeasureTextEx(GetFontDefault(), lines[^1] + " " + word, 20 * s, 2 * s).X > vw - 60 * s) lines.Add(""); lines[^1] = (lines[^1] + " " + word).Trim(); }
            for (int k = 0; k < lines.Count; k++) Text(lines[k], r.X + vw / 2, (104 + k * 26) * s, 20 * s, Fade(Paper, MathF.Min(1, e.ToastT * 2)), .5f);
        }
        EndScissorMode();
    }

    // ---- developer screenshots -------------------------------------------------------------
    public void Shots(string dir)
    {
        Directory.CreateDirectory(dir); save = new SaveData { Night = 5, Cash = 420 }; save.Up.Levels[0] = 2;
        void Snap(string n) { for (int i = 0; i < 2; i++) { BeginDrawing(); DrawAll(); EndDrawing(); } var im = LoadImageFromScreen(); ExportImage(im, Path.Combine(dir, n + ".png")); UnloadImage(im); }
        TitleCam(); time = 1; Snap("1-title"); Go(Screen.Help); Snap("2-help"); Go(Screen.Shop); Snap("3-shop");
        StartNight(5); var p = world.Players[0]; for (int i = 0; i < 30; i++) { world.Update(new PlayerInput[1], 1 / 60f); Follow(0, .05f); } Snap("4-start");
        void Put(Vector3 at, float yaw, float pitch) { p.Pos = at; p.Vel = default; eyes[0].Yaw = yaw; eyes[0].Pitch = pitch; eyes[0].Look = at; eyes[0].Dist = 7; for (int i = 0; i < 25; i++) { p.Update(world, default, 1 / 60f); Follow(0, .05f); } }
        var big = world.Loots.OrderByDescending(l => l.Pos.Y).ToList();
        foreach (var l in world.Loots.Take(5)) { l.Holder = p; l.Resting = false; p.Held.Add(l); }
        Put(big[2].Pos + new Vector3(.9f, .3f, .3f), 1.1f, .5f); Snap("5-high");
        var v = world.Vacuums[0]; Vector3 cell = world.Level.NearestFree(new(world.Level.W / 2, 0, Level.Margin + Level.Cell));
        v.Pos = cell; v.Yaw = MathF.PI / 2; v.State = Vacuum.Mode.Chase; v.Alert = 1; Put(cell + new Vector3(5, .1f, .4f), MathF.PI / 2 + .5f, .3f); p.Facing = MathF.PI / 2; eyes[0].Yaw = MathF.PI / 2; Snap("6-chase");
        v.State = Vacuum.Mode.Patrol; v.Alert = 0; Put(cell + new Vector3(-1, .1f, 5), .6f, .9f);
        eyes[0].Cam = new Camera3D(new(world.Level.W / 2, 34, world.Level.D + 14), new(world.Level.W / 2, 0, world.Level.D / 2 - 1), Vector3.UnitY, 50, CameraProjection.Perspective); Snap("7-overview");
        players = 2; save.Night = 1; StartNight(9); for (int i = 0; i < 30; i++) { world.Update(new PlayerInput[2], 1 / 60f); Follow(0, .05f); Follow(1, .05f); } eyes[1].Yaw = 1; Follow(1, .05f); Snap("8-coop");
        world.Banked = 300; world.Won = true; world.EndText = "Clean getaway"; players = 1; Finish(); TitleCam(); Snap("9-result");
        CloseAudioDevice(); CloseWindow();
    }
}
