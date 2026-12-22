using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;
namespace LintCondition;

public class Renderer
{
    const string Vs = @"#version 330
in vec3 vertexPosition; in vec3 vertexNormal; in vec4 vertexColor;
uniform mat4 mvp; uniform mat4 matModel; uniform mat4 matNormal;
out vec3 wp; out vec3 nrm; out vec4 col;
void main(){ wp=vec3(matModel*vec4(vertexPosition,1.0)); nrm=mat3(matNormal)*vertexNormal; col=vertexColor; gl_Position=mvp*vec4(vertexPosition,1.0); }";
    const string Fs = @"#version 330
in vec3 wp; in vec3 nrm; in vec4 col; out vec4 finalColor;
uniform vec4 colDiffuse; uniform vec3 eye; uniform vec3 moonDir; uniform mat4 lightVP; uniform sampler2D shadowMap;
uniform int nLamp; uniform vec4 lampPos[14]; uniform vec3 lampCol[14];
uniform vec4 spotPos[2]; uniform vec3 spotDir[2]; uniform vec3 spotCol[2]; uniform float exposure;
float shade(vec3 n){
  vec4 p=lightVP*vec4(wp+n*0.07,1.0); vec3 q=p.xyz/p.w*0.5+0.5;
  if(q.x<0.0||q.x>1.0||q.y<0.0||q.y>1.0||q.z>1.0) return 1.0;
  float s=0.0; vec2 t=1.0/vec2(textureSize(shadowMap,0));
  for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++) s+=(q.z-0.00002>texture(shadowMap,q.xy+vec2(x,y)*t*1.2).r)?0.0:1.0;
  return s/9.0; }
void main(){
  vec3 base=pow(col.rgb*colDiffuse.rgb,vec3(2.2)); vec3 n=normalize(nrm); vec3 v=normalize(eye-wp);
  vec3 L=mix(vec3(0.10,0.085,0.12),vec3(0.17,0.21,0.34),n.y*0.5+0.5);
  float d=max(dot(n,-moonDir),0.0); if(d>0.0) L+=vec3(0.36,0.50,0.85)*d*shade(n);
  vec3 spec=vec3(0.0);
  for(int i=0;i<nLamp;i++){ vec3 l=lampPos[i].xyz-wp; float r=length(l); l/=max(r,0.001); float a=clamp(1.0-r/lampPos[i].w,0.0,1.0); a*=a;
    L+=lampCol[i]*a*clamp(dot(n,l)*0.75+0.25,0.0,1.0)*1.7; spec+=lampCol[i]*a*pow(max(dot(n,normalize(l+v)),0.0),40.0)*0.25; }
  for(int i=0;i<2;i++){ if(spotPos[i].w<0.5) continue; vec3 l=wp-spotPos[i].xyz; float r=length(l); l/=max(r,0.001);
    float c=smoothstep(0.78,0.88,dot(l,spotDir[i]))*pow(clamp(1.0-r/spotPos[i].w,0.0,1.0),0.7); L+=spotCol[i]*c*clamp(dot(n,-l)*0.6+0.4,0.0,1.0); }
  float rim=pow(1.0-max(dot(n,v),0.0),3.0); L+=vec3(0.16,0.20,0.34)*rim;
  vec3 c=mix(base*2.2,base*L*2.0+spec,col.a);
  float fog=1.0-exp(-pow(length(eye-wp)*0.013,2.0)); c=mix(c,vec3(0.012,0.014,0.030),fog*0.8);
  c*=exposure; c=c*(2.51*c+0.03)/(c*(2.43*c+0.59)+0.14);
  finalColor=vec4(pow(clamp(c,0.0,1.0),vec3(1.0/2.2)),colDiffuse.a); }";

    const int ShadowSize = 4096;
    readonly Shader shader; Material mat; readonly RenderTexture2D shadow;
    readonly Dictionary<string, int> loc = new();
    readonly Mesh[] fluff = new Mesh[2]; readonly Mesh[] ear = new Mesh[2]; readonly Mesh ball, foot, vac, brush, duster, rotor, cone, glint;
    readonly Dictionary<LootDef, Mesh> loot = new();
    Mesh room, glass; bool hasRoom; Matrix4x4 lightVP;
    static readonly Vector3 Moon = Vector3.Normalize(new(.42f, -1f, .3f));

    // A tiny pool of lint puffs for landings, pickups and pratfalls.
    struct Puff { public Vector3 P, V; public float Life, Size; public Color C; }
    readonly List<Puff> puffs = new(); readonly Random rng = new();

    public unsafe Renderer()
    {
        shader = LoadShaderFromMemory(Vs, Fs); mat = LoadMaterialDefault(); mat.Shader = shader;
        shader.Locs[(int)ShaderLocationIndex.MatrixModel] = GetShaderLocation(shader, "matModel");
        shader.Locs[(int)ShaderLocationIndex.MatrixNormal] = GetShaderLocation(shader, "matNormal");
        shadow = new RenderTexture2D { Id = Rlgl.LoadFramebuffer() };
        shadow.Texture.Width = shadow.Texture.Height = ShadowSize;
        Rlgl.EnableFramebuffer(shadow.Id);
        shadow.Depth.Id = Rlgl.LoadTextureDepth(ShadowSize, ShadowSize, false);
        shadow.Depth.Width = shadow.Depth.Height = ShadowSize;
        Rlgl.FramebufferAttach(shadow.Id, shadow.Depth.Id, FramebufferAttachType.Depth, FramebufferAttachTextureType.Texture2D, 0);
        Rlgl.DisableFramebuffer();

        uint[] root = { 0xA79CC4FF, 0x86B3A6FF }, tip = { 0xDCD2F2FF, 0xCDEBDDFF };
        for (int i = 0; i < 2; i++)
        {
            fluff[i] = new MeshBuilder().Fluff(.42f, 260, root[i], tip[i], 7 + i).Build();
            ear[i] = new MeshBuilder().Add(new Prim(Shape.Sphere, new(0, .24f, 0), new(.17f, .6f, .13f), root[i])).Add(new Prim(Shape.Sphere, new(0, .25f, .035f), new(.09f, .42f, .08f), 0xF0A9B8FF)).Build();
        }
        ball = One(new Prim(Shape.Sphere, default, Vector3.One, 0xFFFFFFFF)); foot = One(new Prim(Shape.Sphere, default, new(.2f, .13f, .3f), 0xF2ECFAFF));
        vac = new MeshBuilder().Add(new Prim[]
        {
            new(Shape.Cylinder, new(0, .42f, 0), new(2.36f, .5f, 2.36f), 0xE9DFC9FF, taper: .96f),
            new(Shape.Cylinder, new(0, .24f, 0), new(2.44f, .22f, 2.44f), 0x39404AFF),
            new(Shape.Cylinder, new(0, .72f, 0), new(1.9f, .14f, 1.9f), 0xE07A4FFF, taper: .92f),
            new(Shape.Cylinder, new(0, .84f, -.1f), new(.8f, .16f, .8f), 0x39404AFF), new(Shape.Cylinder, new(0, .92f, -.1f), new(.55f, .1f, .55f), 0xFF5548FF, true),
            new(Shape.Box, new(0, .47f, 1.02f), new(1.35f, .34f, .3f), 0x1C2128FF), new(Shape.Box, new(0, .2f, 1.02f), new(1.6f, .16f, .36f), 0x15181DFF),
            new(Shape.Cylinder, new(-.85f, 1.05f, -.5f), new(.06f, .6f, .06f), 0x39404AFF), new(Shape.Sphere, new(-.85f, 1.38f, -.5f), new(.16f, .16f, .16f), 0xFFB04AFF, true),
        }).Build();
        brush = new MeshBuilder().Add(Enumerable.Range(0, 6).Select(i => new Prim(Shape.Box, default, new(1f, .05f, .06f), 0xF3C95FFF, rot: new(0, i * 30, 0)))).Build();
        duster = new MeshBuilder().Fluff(.55f, 220, 0xD9728EFF, 0xFFC4B0FF, 3).Add(new Prim[]
        {
            new(Shape.Cylinder, new(0, .75f, 0), new(.16f, .9f, .16f), 0x5A3A2AFF), new(Shape.Sphere, new(0, .1f, .5f), new(.42f, .42f, .25f), 0x1C2128FF),
            new(Shape.Sphere, new(0, .1f, .62f), new(.24f, .24f, .1f), 0xFFD25AFF, true),
        }).Build();
        rotor = new MeshBuilder().Add(new Prim(Shape.Box, default, new(2.2f, .05f, .2f), 0xE8D8B0FF)).Add(new Prim(Shape.Box, default, new(.2f, .05f, 2.2f), 0xE8D8B0FF)).Build();
        cone = One(new Prim(Shape.Cylinder, new(0, -.5f, 0), new(1.5f, 1, 1.5f), 0xFFFFFFFF, true, taper: .02f));
        glint = new MeshBuilder().Add(new Prim(Shape.Box, default, new(.03f, .5f, .03f), 0xFFFFFFFF, true)).Add(new Prim(Shape.Box, default, new(.34f, .03f, .03f), 0xFFFFFFFF, true)).Build();
        foreach (var d in Catalogue.All) loot[d] = new MeshBuilder().Add(d.Look).Build();
    }
    static Mesh One(Prim p) => new MeshBuilder().Add(p).Build();
    int U(string n) => loc.TryGetValue(n, out int l) ? l : loc[n] = GetShaderLocation(shader, n);

    public void SetLevel(Level l)
    {
        if (hasRoom) { UnloadMesh(room); UnloadMesh(glass); }
        room = new MeshBuilder().Add(l.Prims.Where(p => !p.Glass)).Build(); glass = new MeshBuilder().Add(l.Prims.Where(p => p.Glass)).Add(new Prim(Shape.Box, new(0, -50, 0), Vector3.One, 0)).Build();
        hasRoom = true; puffs.Clear();
        int n = Math.Min(14, l.Lamps.Count);
        SetShaderValue(shader, U("nLamp"), n, ShaderUniformDataType.Int);
        SetShaderValueV(shader, U("lampPos"), l.Lamps.Take(n).Select(x => new Vector4(x.Pos, x.Radius)).ToArray(), ShaderUniformDataType.Vec4, n);
        SetShaderValueV(shader, U("lampCol"), l.Lamps.Take(n).Select(x => x.Color).ToArray(), ShaderUniformDataType.Vec3, n);
    }

    public void Burst(Vector3 p, int n, Color c, float power = 3)
    {
        for (int i = 0; i < n && puffs.Count < 300; i++)
            puffs.Add(new Puff { P = p, V = new Vector3(rng.NextSingle() - .5f, rng.NextSingle() * .8f, rng.NextSingle() - .5f) * power * 2, Life = .5f + rng.NextSingle() * .5f, Size = .1f + rng.NextSingle() * .16f, C = c });
    }
    public void Tick(float dt)
    {
        for (int i = puffs.Count - 1; i >= 0; i--)
        {
            var q = puffs[i]; q.Life -= dt; q.V *= MathF.Exp(-3 * dt); q.V.Y -= dt * 1.5f; q.P += q.V * dt; q.P.Y = MathF.Max(.05f, q.P.Y);
            if (q.Life <= 0) puffs.RemoveAt(i); else puffs[i] = q;
        }
    }

    void Draw(Mesh m, Matrix4x4 x, Color? tint = null)
    {
        SetMaterialColour(tint ?? Color.White); DrawMesh(m, mat, Matrix4x4.Transpose(x));
    }
    unsafe void SetMaterialColour(Color c) => mat.Maps[(int)MaterialMapIndex.Albedo].Color = c;
    static Matrix4x4 T(float x, float y, float z) => Matrix4x4.CreateTranslation(x, y, z);
    static Matrix4x4 T(Vector3 p) => Matrix4x4.CreateTranslation(p);
    static Matrix4x4 S(float s) => Matrix4x4.CreateScale(s);
    static Matrix4x4 S(float x, float y, float z) => Matrix4x4.CreateScale(x, y, z);
    static Matrix4x4 Rx(float a) => Matrix4x4.CreateRotationX(a);
    static Matrix4x4 Ry(float a) => Matrix4x4.CreateRotationY(a);
    static Matrix4x4 Rz(float a) => Matrix4x4.CreateRotationZ(a);

    /// <summary>Renders the moonlight depth map. Call once per frame, before any view.</summary>
    public void Shadows(World w, float time)
    {
        var mid = new Vector3(w.Level.W / 2, 3, w.Level.D / 2); float size = MathF.Sqrt(w.Level.W * w.Level.W + w.Level.D * w.Level.D) + 6;
        var cam = new Camera3D(mid - Moon * 60, mid, Vector3.UnitZ, size, CameraProjection.Orthographic);
        BeginTextureMode(shadow); ClearBackground(Color.White); BeginMode3D(cam);
        lightVP = Raymath.MatrixMultiply(Rlgl.GetMatrixModelview(), Rlgl.GetMatrixProjection());
        Draw(room, Matrix4x4.Identity); Movers(w, time);
        EndMode3D(); EndTextureMode();
    }

    public unsafe void View(World w, Camera3D cam, float time, Rectangle vp, Player? viewer)
    {
        BeginMode3D(cam);
        Rlgl.DrawRenderBatchActive();
        int sh = GetRenderHeight(); float k = sh / (float)GetScreenHeight();
        Rlgl.Viewport((int)(vp.X * k), (int)(sh - (vp.Y + vp.Height) * k), (int)(vp.Width * k), (int)(vp.Height * k));
        Rlgl.SetMatrixProjection(Raymath.MatrixPerspective(cam.FovY * MathF.PI / 180, vp.Width / vp.Height, .1, 300));

        SetShaderValue(shader, U("eye"), cam.Position, ShaderUniformDataType.Vec3);
        SetShaderValue(shader, U("moonDir"), Moon, ShaderUniformDataType.Vec3);
        SetShaderValue(shader, U("exposure"), 1.35f, ShaderUniformDataType.Float);
        SetShaderValueMatrix(shader, U("lightVP"), lightVP);
        var sp = new Vector4[2]; var sd = new Vector3[2]; var sc = new Vector3[2];
        for (int i = 0; i < Math.Min(2, w.Vacuums.Count); i++)
        {
            var v = w.Vacuums[i]; if (v.Stun > 0) continue;
            sp[i] = new(v.Eye, Vacuum.Range + 2); sd[i] = v.Fwd; var c = Mood(v); sc[i] = new Vector3(c.R, c.G, c.B) / 255f * 2.2f;
        }
        SetShaderValueV(shader, U("spotPos"), sp, ShaderUniformDataType.Vec4, 2); SetShaderValueV(shader, U("spotDir"), sd, ShaderUniformDataType.Vec3, 2); SetShaderValueV(shader, U("spotCol"), sc, ShaderUniformDataType.Vec3, 2);
        Rlgl.EnableShader(shader.Id); int slot = 10; Rlgl.ActiveTextureSlot(slot); Rlgl.EnableTexture(shadow.Depth.Id);
        Rlgl.SetUniform(U("shadowMap"), &slot, (int)ShaderUniformDataType.Int, 1); Rlgl.ActiveTextureSlot(0);

        Draw(room, Matrix4x4.Identity); Movers(w, time);
        foreach (var q in puffs) Draw(ball, S(q.Size * MathF.Min(1, q.Life * 3)) * T(q.P), q.C);

        // Glints make loot readable from across the room.
        var toCam = cam.Position;
        foreach (var l in w.Loots) if (!l.Gone && l.Holder == null)
        {
            float tw = MathF.Sin(time * 2.2f + l.Spin * 3); if (tw < .2f && l.Def != w.Wanted) continue;
            float yaw = MathF.Atan2(toCam.X - l.Pos.X, toCam.Z - l.Pos.Z);
            Draw(glint, S(MathF.Max(.5f, tw)) * Rz(time) * Ry(yaw) * T(l.Pos + new Vector3(0, .95f, 0)), l.Def == w.Wanted ? new Color(255, 190, 70, 255) : new Color(190, 235, 255, 255));
        }
        Rlgl.DisableDepthMask();
        Draw(glass, Matrix4x4.Identity, new Color(255, 255, 255, 34));
        BeginBlendMode(BlendMode.Additive);
        foreach (var v in w.Vacuums) if (v.Stun <= 0)
        {
            var c = Mood(v); c.A = 14;
            Draw(cone, S(7.5f, 9.5f, 7.5f) * S(1, 1, .16f) * Rx(-MathF.PI / 2) * Ry(v.Yaw) * T(v.Eye), c);
        }
        EndBlendMode(); Rlgl.EnableDepthMask();
        EndMode3D();
        Rlgl.Viewport(0, 0, GetRenderWidth(), sh);
    }

    public static Color Mood(Vacuum v) => v.State switch
    {
        Vacuum.Mode.Chase => new Color(255, 70, 50, 255), Vacuum.Mode.Patrol when v.Alert < .15f => new Color(255, 225, 160, 255), _ => new Color(255, 165, 50, 255),
    };

    void Movers(World w, float time)
    {
        foreach (var l in w.Loots) if (!l.Gone && l.Holder == null) Draw(loot[l.Def], S(1.25f) * Ry(l.Spin) * T(l.Pos), l.Chipped ? new Color(150, 140, 140, 255) : null);
        foreach (var v in w.Vacuums)
        {
            float wob = v.Stun > 0 ? MathF.Sin(time * 30) * .05f * MathF.Min(1, v.Stun) : v.State == Vacuum.Mode.Chase ? MathF.Sin(time * 50) * .015f : 0;
            var m = Rz(wob) * Ry(v.Yaw) * T(v.Pos); Draw(vac, m);
            var c = v.Stun > 0 ? new Color(60, 90, 130, 255) : Mood(v);
            for (int i = -1; i <= 1; i += 2)
            {
                float open = v.Stun > 0 ? .06f : v.State == Vacuum.Mode.Chase ? .17f : .24f;
                Draw(ball, S(.26f, open, .08f) * T(i * .33f, .48f, 1.17f) * m, c);
                Draw(brush, Ry(v.Spin * i) * T(i * .95f, .07f, .85f) * m);
            }
        }
        foreach (var d in w.Dusters)
        {
            var m = Rz(MathF.Sin(time * 3) * .12f) * Ry(d.Yaw) * T(d.Pos + new Vector3(0, MathF.Sin(time * 2.4f) * .15f, 0));
            Draw(duster, S(1.15f) * m); Draw(rotor, Ry(time * 26) * T(0, 1.4f, 0) * m);
        }
        foreach (var p in w.Players) if (p.Active) Bunny(p, time);
    }

    void Bunny(Player p, float time)
    {
        float run = MathF.Min(1, new Vector2(p.Vel.X, p.Vel.Z).Length() / 6), hop = p.Grounded ? MathF.Abs(MathF.Sin(p.Bob * 1.6f)) * .16f * run : 0;
        float breathe = MathF.Sin(time * 3 + p.Id) * .02f, sq = p.Squash - breathe, low = p.Creeping && p.Grounded ? .78f : 1, grow = 1 + p.Weight * .012f;
        var root = Ry(p.Facing) * T(p.Pos);
        var body = S((1 + sq * .5f) * grow, (1 - sq) * low * grow, (1 + sq * .5f) * grow) * Rx(p.Climbing ? -.5f : run * .16f) * T(0, .46f * low * grow + hop, 0) * root;
        Draw(fluff[p.Id], body);
        float flop = Math.Clamp(-p.Vel.Y * .05f, -.5f, .7f) - run * .45f;
        for (int i = -1; i <= 1; i += 2)
        {
            Draw(ear[p.Id], Rx(flop + MathF.Sin(p.Bob * 3.2f) * .12f * run) * Rz(-i * (.22f + (p.Creeping ? .5f : 0))) * T(i * .17f, .33f, -.04f) * body);
            float blink = (time * .37f + p.Id * .4f) % 1 < .035f ? .15f : 1;
            Draw(ball, S(.2f, .25f * blink, .1f) * T(i * .155f, .09f, .4f) * body, new Color(28, 22, 38, 255));
            if (blink == 1) Draw(ball, S(.075f, .08f, .05f) * T(i * .155f + .035f, .145f, .445f) * body);
            float ph = p.Bob * 1.6f + (i > 0 ? MathF.PI / 2 : 0);
            Draw(foot, T(i * .2f, .07f + MathF.Max(0, MathF.Sin(ph * 2)) * .13f * run, .08f + MathF.Cos(ph * 2) * .16f * run) * root);
        }
        Draw(ball, S(.09f, .065f, .06f) * T(0, .0f, .46f) * body, new Color(240, 150, 170, 255));
        for (int i = 0; i < p.Held.Count; i++)
        {
            // Loot sticks in a spiral over the back.
            float a = MathF.PI + (i % 2 == 0 ? 1 : -1) * (.25f + i * .42f), y = .32f - (i % 5) * .13f, r = .46f;
            var at = new Vector3(MathF.Sin(a) * r * MathF.Sqrt(1 - y * y), y + .12f, MathF.Cos(a) * r * MathF.Sqrt(1 - y * y));
            Draw(loot[p.Held[i].Def], S(.72f) * Rx(-.7f) * Ry(a + MathF.PI) * T(at) * body);
        }
    }

    public void Icon(LootDef d, Camera3D cam, Matrix4x4 m) => Draw(loot[d], m);
}
