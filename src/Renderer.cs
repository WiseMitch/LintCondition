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
uniform int nLamp; uniform vec4 lampPos[40]; uniform vec3 lampCol[40];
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
    readonly Mesh[] fluff = new Mesh[4]; readonly Mesh[] ear = new Mesh[4]; readonly Mesh ball, foot, vac, brush, duster, rotor, cone, glint; Mesh plume, baton, torch, catBody, catHead, catFace, catUpper, catLower, catTail;
    // People: [0] the maid, [1] the guard, [2] the head elf. Limbs hang from their hip or shoulder pivot so they can swing.
    readonly Mesh[] hips = new Mesh[3], chest = new Mesh[3], thigh = new Mesh[3], shin = new Mesh[3], shoe = new Mesh[3], upper = new Mesh[3], fore = new Mesh[3];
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

        // One fur colour per seat: online nights have up to four bunnies.
        uint[] root = { 0xA79CC4FF, 0x86B3A6FF, 0xC9A089FF, 0x8FA6C9FF }, tip = { 0xDCD2F2FF, 0xCDEBDDFF, 0xF2DCCBFF, 0xD2E0F4FF };
        for (int i = 0; i < fluff.Length; i++)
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
            new(Shape.Cylinder, new(0, .84f, -.1f), new(1f, .16f, 1f), 0x39404AFF), new(Shape.Cylinder, new(0, .92f, -.1f), new(.8f, .12f, .8f), 0xFF5548FF, true), // the big red reboot button
            new(Shape.Box, new(0, .47f, 1.02f), new(1.35f, .34f, .3f), 0x1C2128FF), new(Shape.Box, new(0, .2f, 1.02f), new(1.6f, .16f, .36f), 0x15181DFF),
            // status light set into the shell (no aerial: it has to fit under the sofas)
            new(Shape.Sphere, new(-.75f, .8f, -.45f), new(.2f, .16f, .2f), 0xFFB04AFF, true),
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
        foreach (var d in Catalogue.All.Concat(Catalogue.Museum).Concat(Catalogue.Vault).Concat(Catalogue.Workshop)) loot[d] = new MeshBuilder().Add(d.Look).Build();
        BuildPeople();
        BuildCat();
    }
    static Mesh One(Prim p) => new MeshBuilder().Add(p).Build();

    /// <summary>The cat, modelled near-white so each coat is a tint: about 1.4 to the shoulder and 2.2 long (a big tom, at
    /// ~20cm a unit). Parts are modelled at their joints: body about its middle, head at the neck, legs hanging from the hip
    /// (upper and lower 0.6 each), and one tail segment reaching back 0.42 along -z.</summary>
    void BuildCat()
    {
        const uint Fur = 0xF2F0EEFF, Stripe = 0xB8B4B0FF, Belly = 0xFFFFFFFF;
        static Prim Sp(float x, float y, float z, float dx, float dy, float dz, uint c, bool glow = false, Vector3 rot = default) => new(Shape.Sphere, new(x, y, z), new(dx, dy, dz), c, glow, rot: rot);
        catBody = new MeshBuilder().Add(new[] { Sp(0, 0, 0, 1f, .9f, 2.2f, Fur), Sp(0, .05f, .72f, 1f, 1f, 1f, Fur), Sp(0, 0, -.7f, 1.06f, 1f, 1f, Fur), Sp(0, -.22f, .1f, .8f, .5f, 1.7f, Belly) }
            .Concat(Enumerable.Range(0, 5).Select(i => Sp(0, .35f, -.75f + i * .36f, .8f, .16f, .14f, Stripe)))).Build();
        catHead = new MeshBuilder().Add(new[]
        {
            Sp(0, .2f, .3f, .9f, .8f, .8f, Fur), Sp(0, .04f, .66f, .5f, .34f, .36f, Belly), Sp(0, .45f, .28f, .5f, .12f, .4f, Stripe),
            new(Shape.Cylinder, new(.27f, .62f, .24f), new(.32f, .42f, .16f), Fur, rot: new(0, 0, -18), taper: .08f),
            new(Shape.Cylinder, new(-.27f, .62f, .24f), new(.32f, .42f, .16f), Fur, rot: new(0, 0, 18), taper: .08f),
        }).Build();
        catFace = new MeshBuilder().Add(new[]
        {
            Sp(.2f, .3f, .64f, .16f, .12f, .07f, 0xA8F47AFF, true), Sp(-.2f, .3f, .64f, .16f, .12f, .07f, 0xA8F47AFF, true),
            Sp(.2f, .3f, .675f, .05f, .1f, .04f, 0x101010FF), Sp(-.2f, .3f, .675f, .05f, .1f, .04f, 0x101010FF),
            Sp(0, .13f, .85f, .13f, .08f, .06f, 0xE89AA8FF),
            new(Shape.Cylinder, new(.27f, .6f, .3f), new(.17f, .26f, .04f), 0xE8A0A8FF, rot: new(0, 0, -18), taper: .1f),
            new(Shape.Cylinder, new(-.27f, .6f, .3f), new(.17f, .26f, .04f), 0xE8A0A8FF, rot: new(0, 0, 18), taper: .1f),
        }).Build();
        catUpper = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .36f, .36f, .36f, Fur), new Prim(Shape.Cylinder, new(0, -.3f, 0), new(.3f, .6f, .3f), Fur, taper: .85f) }).Build();
        catLower = new MeshBuilder().Add(new[] { new Prim(Shape.Cylinder, new(0, -.3f, 0), new(.22f, .6f, .22f), Fur), Sp(0, -.6f, .06f, .28f, .14f, .36f, Belly) }).Build();
        catTail = new MeshBuilder().Add(Sp(0, 0, -.2f, .22f, .22f, .64f, Fur)).Build(); // long enough to overlap its neighbours round a curve
    }
    static readonly Color[] Coats = { new(236, 150, 72, 255), new(52, 52, 60, 255), new(150, 152, 162, 255), new(240, 226, 200, 255) };

    /// <summary>Trots with diagonal pairs of legs, belly to the floor when stalking, stretched out in a pounce, sat up to watch
    /// or wash, and the tail tells you which: up when strolling, low and twitching when it's hunting.</summary>
    void Kitty(Cat c, float time)
    {
        var tint = Coats[c.Coat]; float g = c.Gait, ph = c.Phase, cr = c.Crouch;
        bool sit = c.State is Cat.Mode.Sit or Cat.Mode.Groom or Cat.Mode.Watch, pounce = c.State == Cat.Mode.Pounce;
        float t = pounce ? MathF.Min(1, c.Leap / c.LeapDur) : 0, hop = 0; // Pos already follows the leap's arc
        float bodyY = 1.2f - .32f * cr + MathF.Abs(MathF.Sin(ph)) * .07f * g, pitch = 0;
        if (sit) { bodyY = 1f; pitch = -.6f; }
        if (pounce) pitch = (t - .5f) * .9f;
        var body = Rx(pitch) * T(0, bodyY + hop + c.Ground, 0) * Ry(c.Yaw) * T(c.Pos);
        Draw(catBody, body, tint);
        float theta = MathF.Acos(Math.Clamp((bodyY - .1f) / 1.2f, 0, 1));
        foreach (var (x, z, off, front) in new[] { (.3f, .8f, 0f, true), (-.3f, .8f, MathF.PI, true), (.3f, -.8f, MathF.PI, false), (-.3f, -.8f, 0f, false) })
        {
            float s = MathF.Sin(ph + off), swing = .6f * g * s * (1 - .5f * cr), lift = MathF.Max(0, MathF.Cos(ph + off)) * .9f * g;
            float up = -theta - swing, low = 2 * theta + lift;
            if (sit) { if (front) { up = .6f; low = 0; } else { up = -1.45f; low = 2.6f; } }
            if (pounce) { up = front ? -1.15f + t * .6f : 1.1f - t * .4f; low = .25f; }
            var u = Rx(up) * T(x, -.1f, z) * body; Draw(catUpper, u, tint);
            Draw(catLower, Rx(low) * T(0, -.6f, 0) * u, tint);
        }
        // Head: level with the ground whatever the body's doing, looking up at a bunny out of reach, down when washing.
        float hp = -pitch + (cr * .1f), hy = Math.Clamp(c.Turn * .15f, -.5f, .5f);
        if (c.State == Cat.Mode.Watch) hp -= .7f;
        if (c.State == Cat.Mode.Groom) { hp += .7f + MathF.Sin(time * 7) * .2f; hy = .5f; }
        if (c.State == Cat.Mode.Sit) hy = MathF.Sin(time * .7f + c.Coat) * .5f;
        var head = Rx(hp) * Ry(hy) * T(0, .3f - .1f * cr, 1.05f) * body;
        Draw(catHead, head, tint); Draw(catFace, head);
        // Tail, six segments.
        var seg = T(0, .3f, -1.08f) * body;
        for (int k = 0; k < 6; k++)
        {
            float a, b;
            if (sit) { a = k == 0 ? -1.2f + .6f : .05f; b = .42f; }
            else if (pounce) { a = k == 0 ? .2f : 0; b = 0; }
            else if (cr > .5f || c.State == Cat.Mode.Chase) { a = k == 0 ? -.05f : 0; b = MathF.Sin(time * 9 + k) * .22f * k / 6f; }
            else { a = k == 0 ? 1f : (k < 3 ? .05f : -.18f); b = MathF.Sin(time * 2.2f + k * .6f) * .14f; }
            seg = Rx(a) * Ry(b) * (k == 0 ? seg : T(0, 0, -.4f) * seg);
            Draw(catTail, S(1 - k * .08f) * seg, tint);
        }
    }

    /// <summary>Modelled about 10 units tall and drawn at 0.78 scale, so a person stands about 8 units: roughly 1.75m
    /// against a 75cm table.</summary>
    void BuildPeople()
    {
        const uint Skin = 0xE8B898FF, Skin2 = 0xC08A68FF;
        static Prim Cy(float x, float y, float z, float d, float h, uint c, float taper = 1, float dz = 0) => new(Shape.Cylinder, new(x, y, z), new(d, h, dz == 0 ? d : dz), c, taper: taper);
        static Prim Sp(float x, float y, float z, float dx, float dy, float dz, uint c, bool glow = false) => new(Shape.Sphere, new(x, y, z), new(dx, dy, dz), c, glow);
        static Prim Bx(float x, float y, float z, float dx, float dy, float dz, uint c, bool glow = false) => new(Shape.Box, new(x, y, z), new(dx, dy, dz), c, glow);
        // The maid: black dress, white apron and cap, hair in a bun.
        const uint Dress = 0x26242EFF, Apron = 0xEEEAE2FF, Hair = 0x5A3A24FF;
        // Body parts are modelled in place (feet on the floor); the renderer pivots them at the hip (y 4.45) and waist (y 5.6).
        // Limbs hang from their joint: thigh and shin 2.1 long, upper arm 1.5, forearm to the hand 1.55.
        hips[0] = new MeshBuilder().Add(new[] { Cy(0, 4.6f, 0, 3f, 2.6f, Dress, .58f), new(Shape.Box, new(0, 4.5f, 1.02f), new(1.5f, 2.3f, .12f), Apron, rot: new(-13, 0, 0)), Bx(0, 5.85f, 0, 2.05f, .3f, 1.55f, Apron) }).Build();
        chest[0] = new MeshBuilder().Add(new[]
        {
            Cy(0, 6.95f, 0, 1.9f, 2.3f, Dress, .86f, 1.4f), Bx(0, 6.8f, .72f, .95f, 1.3f, .1f, Apron),
            Cy(0, 8.2f, 0, .62f, .5f, Skin),
            new(Shape.Torus, new(0, 8.25f, 0), new(1f, .16f, .8f), Apron),
            Sp(0, 9.1f, 0, 1.36f, 1.5f, 1.36f, Skin), Sp(0, 9.4f, -.12f, 1.44f, 1.1f, 1.4f, Hair), Sp(0, 9.4f, -.72f, .72f, .72f, .72f, Hair),
            Bx(0, 9.98f, .12f, 1.2f, .2f, .42f, Apron), Sp(-.25f, 9.18f, .62f, .14f, .17f, .08f, 0x241A1AFF), Sp(.25f, 9.18f, .62f, .14f, .17f, .08f, 0x241A1AFF),
            Sp(0, 8.92f, .66f, .14f, .12f, .12f, 0xD08070FF),
        }).Build();
        const uint Stocking = 0x2E2A32FF;
        thigh[0] = new MeshBuilder().Add(new[] { Cy(0, -1.05f, 0, .58f, 2.1f, Stocking, .88f) }).Build();
        shin[0] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .52f, .52f, .52f, Stocking), Cy(0, -1.05f, 0, .5f, 2.1f, Stocking, .72f) }).Build();
        shoe[0] = new MeshBuilder().Add(new[] { Bx(0, -.15f, .22f, .56f, .3f, 1f, 0x151318FF), Sp(0, -.06f, 0, .4f, .3f, .4f, Stocking) }).Build();
        upper[0] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .66f, .66f, .66f, Dress), Cy(0, -.75f, 0, .62f, 1.5f, Dress, .92f) }).Build();
        fore[0] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .56f, .56f, .56f, Dress), Cy(0, -.18f, 0, .58f, .36f, Dress), Cy(0, -.38f, 0, .62f, .12f, Apron), Cy(0, -.95f, 0, .42f, 1.1f, Skin, .85f), Sp(0, -1.55f, .05f, .46f, .5f, .4f, Skin) }).Build();
        // The guard: navy uniform, peaked cap, belt and badge.
        const uint Navy = 0x2C3650FF, Shirt = 0x4A5C80FF, Dark = 0x17181CFF, Gold = 0xE2B34CFF;
        hips[1] = new MeshBuilder().Add(new[] { Cy(0, 4.85f, 0, 2f, 1.1f, Navy, .96f, 1.5f), Bx(0, 5.45f, 0, 2.1f, .34f, 1.6f, Dark), Bx(0, 5.45f, .8f, .4f, .3f, .06f, Gold) }).Build();
        chest[1] = new MeshBuilder().Add(new[]
        {
            Cy(0, 7f, 0, 2.15f, 2.9f, Shirt, .9f, 1.5f), Bx(0, 7.2f, .7f, .18f, 1.6f, .1f, Dark), Sp(-.55f, 7.75f, .68f, .3f, .36f, .1f, Gold),
            Bx(-.7f, 8.35f, 0, .55f, .14f, 1.1f, Navy), Bx(.7f, 8.35f, 0, .55f, .14f, 1.1f, Navy), Cy(0, 8.45f, 0, .66f, .5f, Skin2),
            Sp(0, 9.2f, 0, 1.3f, 1.45f, 1.3f, Skin2), Cy(0, 9.95f, 0, 1.42f, .5f, Navy, 1.12f), Bx(0, 9.76f, .7f, 1.1f, .1f, .55f, Dark),
            Bx(0, 10.02f, .75f, .26f, .26f, .06f, Gold), Sp(-.24f, 9.25f, .6f, .14f, .16f, .08f, 0x1A1418FF), Sp(.24f, 9.25f, .6f, .14f, .16f, .08f, 0x1A1418FF),
            Bx(0, 8.86f, .6f, .5f, .1f, .12f, 0x3A2A22FF),
        }).Build();
        thigh[1] = new MeshBuilder().Add(new[] { Cy(0, -1.05f, 0, .76f, 2.1f, Navy, .9f) }).Build();
        shin[1] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .68f, .68f, .68f, Navy), Cy(0, -1.05f, 0, .66f, 2.1f, Navy, .9f) }).Build();
        shoe[1] = new MeshBuilder().Add(new[] { Bx(0, -.15f, .24f, .64f, .34f, 1.1f, Dark), Sp(0, -.05f, 0, .5f, .34f, .5f, Navy) }).Build();
        upper[1] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .68f, .68f, .68f, Shirt), Cy(0, -.75f, 0, .64f, 1.5f, Shirt, .94f) }).Build();
        fore[1] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .6f, .6f, .6f, Shirt), Cy(0, -.65f, 0, .58f, 1.3f, Shirt, .88f), Sp(0, -1.55f, .05f, .48f, .52f, .42f, Skin2) }).Build();
        // Santa's head elf: green tunic with a gold-buckled belt, striped stockings, curly-toed shoes, pointed ears and a tall
        // red hat with a pom-pom.
        const uint Tunic = 0x2E7A46FF, Tunic2 = 0x23603AFF, Red = 0xC8303AFF, White = 0xF4F0E8FF, ESkin = 0xF0C0A0FF;
        hips[2] = new MeshBuilder().Add(new[]
        {
            Cy(0, 4.75f, 0, 2.5f, 1.5f, Tunic, .72f), Bx(0, 5.5f, 0, 2.05f, .3f, 1.55f, 0x2A1E16FF), Bx(0, 5.5f, .78f, .5f, .4f, .06f, Gold),
            Bx(-.85f, 4.05f, .55f, .45f, .4f, .12f, Tunic2), Bx(.85f, 4.05f, .55f, .45f, .4f, .12f, Tunic2), // the jagged hem
        }).Build();
        chest[2] = new MeshBuilder().Add(new[]
        {
            Cy(0, 6.95f, 0, 1.9f, 2.3f, Tunic, .86f, 1.4f), new(Shape.Torus, new(0, 8.1f, 0), new(1.35f, .3f, 1.1f), White),
            Sp(0, 7.3f, .74f, .22f, .22f, .12f, Gold), Sp(0, 6.6f, .76f, .22f, .22f, .12f, Gold),
            Cy(0, 8.25f, 0, .58f, .45f, ESkin),
            Sp(0, 9.05f, 0, 1.36f, 1.42f, 1.36f, ESkin),
            new(Shape.Box, new(-.78f, 9.25f, -.05f), new(.14f, .5f, .3f), ESkin, rot: new(0, 0, 35)), new(Shape.Box, new(.78f, 9.25f, -.05f), new(.14f, .5f, .3f), ESkin, rot: new(0, 0, -35)),
            Sp(-.25f, 9.12f, .62f, .14f, .17f, .08f, 0x241A1AFF), Sp(.25f, 9.12f, .62f, .14f, .17f, .08f, 0x241A1AFF),
            Sp(-.42f, 8.84f, .56f, .22f, .14f, .08f, 0xF09A90FF), Sp(.42f, 8.84f, .56f, .22f, .14f, .08f, 0xF09A90FF), Sp(0, 8.95f, .7f, .2f, .18f, .16f, 0xE8A888FF),
            Cy(0, 9.7f, 0, 1.5f, .3f, White), Cy(0, 10.5f, -.1f, 1.3f, 1.4f, Red, .45f), Cy(0, 11.35f, -.35f, .58f, .7f, Red, .3f),
            Sp(0, 11.78f, -.5f, .44f, .44f, .44f, White),
        }).Build();
        // Striped stockings: red and white rings round each leg.
        var legT = new List<Prim> { Cy(0, -1.05f, 0, .5f, 2.1f, White, .88f) };
        var legS = new List<Prim> { Sp(0, 0, 0, .46f, .46f, .46f, White), Cy(0, -1.05f, 0, .44f, 2.1f, White, .74f) };
        for (int r = 0; r < 4; r++) { legT.Add(Cy(0, -.25f - r * .52f, 0, .53f - r * .012f, .24f, Red)); legS.Add(Cy(0, -.25f - r * .5f, 0, .47f - r * .03f, .24f, Red)); }
        thigh[2] = new MeshBuilder().Add(legT.ToArray()).Build();
        shin[2] = new MeshBuilder().Add(legS.ToArray()).Build();
        shoe[2] = new MeshBuilder().Add(new[]
        {
            Bx(0, -.15f, .22f, .56f, .3f, 1f, Tunic2), Sp(0, -.06f, 0, .4f, .3f, .4f, White),
            new(Shape.Cylinder, new(0, .02f, .8f), new(.3f, .5f, .3f), Tunic2, taper: .2f, rot: new(-55, 0, 0)), Sp(0, .2f, 1.0f, .16f, .16f, .16f, Gold),
        }).Build();
        upper[2] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .66f, .66f, .66f, Tunic), Cy(0, -.75f, 0, .62f, 1.5f, Tunic, .92f) }).Build();
        fore[2] = new MeshBuilder().Add(new[] { Sp(0, 0, 0, .56f, .56f, .56f, Tunic), Cy(0, -.18f, 0, .58f, .36f, Tunic), Cy(0, -.38f, 0, .66f, .16f, White), Cy(0, -.95f, 0, .42f, 1.1f, ESkin, .85f), Sp(0, -1.55f, .05f, .46f, .5f, .4f, ESkin) }).Build();
        // Tools, all held with the grip at the origin and pointing along +y.
        plume = new MeshBuilder().Fluff(.62f, 180, 0xC8C0D0FF, 0xFFF8F0FF, 11).Build();
        baton = new MeshBuilder().Add(new[] { Cy(0, .9f, 0, .26f, 2.6f, Dark), Cy(0, -.3f, 0, .3f, .4f, 0x303238FF), Bx(.25f, .5f, 0, .5f, .14f, .14f, Dark) }).Build();
        torch = new MeshBuilder().Add(new[] { Cy(0, .4f, 0, .3f, 1.1f, 0x3A3E46FF), Cy(0, 1f, 0, .44f, .3f, 0x3A3E46FF, 1.1f), new(Shape.Cylinder, new(0, 1.17f, 0), new(.38f, .04f, .38f), 0xFFF2C0FF, true) }).Build();
    }
    int U(string n) => loc.TryGetValue(n, out int l) ? l : loc[n] = GetShaderLocation(shader, n);

    public void SetLevel(Level l)
    {
        if (hasRoom) { UnloadMesh(room); UnloadMesh(glass); }
        room = new MeshBuilder().Add(l.Prims.Where(p => !p.Glass)).Build(); glass = new MeshBuilder().Add(l.Prims.Where(p => p.Glass)).Add(new Prim(Shape.Box, new(0, -50, 0), Vector3.One, 0)).Build();
        hasRoom = true; puffs.Clear(); lamps = l.Lamps.ToArray();
    }
    Lamp[] lamps = Array.Empty<Lamp>();
    const int MaxLamps = 40;

    /// <summary>The house has more lamps than the shader takes, so each view gets the ones nearest its camera.</summary>
    void PickLamps(Vector3 eye)
    {
        // (Lamps a floor or more away count as further off: they're behind a floor or ceiling.)
        var near = lamps.OrderBy(x => Vector3.Distance(x.Pos, eye) - x.Radius + (MathF.Abs(x.Pos.Y - eye.Y) > 12 ? 40 : 0)).Take(MaxLamps).ToArray();
        SetShaderValue(shader, U("nLamp"), near.Length, ShaderUniformDataType.Int);
        if (near.Length == 0) return;
        SetShaderValueV(shader, U("lampPos"), near.Select(x => new Vector4(x.Pos, x.Radius)).ToArray(), ShaderUniformDataType.Vec4, near.Length);
        SetShaderValueV(shader, U("lampCol"), near.Select(x => x.Color).ToArray(), ShaderUniformDataType.Vec3, near.Length);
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
        var lv = w.Level; float ew = lv.MaxX - lv.MinX, ed = lv.D - lv.MinZ;
        var mid = new Vector3((lv.MinX + lv.MaxX) / 2, 3, (lv.MinZ + lv.D) / 2); float size = MathF.Sqrt(ew * ew + ed * ed) + 6;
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
        PickLamps(cam.Position);
        // Only two vacuum headlights fit in the shader: light the nearest awake ones.
        var sp = new Vector4[2]; var sd = new Vector3[2]; var sc = new Vector3[2];
        // The guard's torch competes for the same two slots.
        var lights = w.Vacuums.Where(v => v.Stun <= 0).Select(v => { var c = Mood(v); return (P: v.Eye, D: v.Fwd, R: Vacuum.Range + 2, C: new Vector3(c.R, c.G, c.B) / 255f * 2.2f); })
            .Concat(w.Humans.Where(h => h.Guard && h.Carrying == null).Select(h => (P: h.Torch, D: h.TorchDir, R: 20f, C: new Vector3(1.9f, 1.75f, 1.3f))));
        var lit = lights.OrderBy(l => Vector3.Distance(l.P, cam.Position)).Take(2).ToList();
        for (int i = 0; i < lit.Count; i++) { sp[i] = new(lit[i].P, lit[i].R); sd[i] = lit[i].D; sc[i] = lit[i].C; }
        SetShaderValueV(shader, U("spotPos"), sp, ShaderUniformDataType.Vec4, 2); SetShaderValueV(shader, U("spotDir"), sd, ShaderUniformDataType.Vec3, 2); SetShaderValueV(shader, U("spotCol"), sc, ShaderUniformDataType.Vec3, 2);
        Rlgl.EnableShader(shader.Id); int slot = 10; Rlgl.ActiveTextureSlot(slot); Rlgl.EnableTexture(shadow.Depth.Id);
        Rlgl.SetUniform(U("shadowMap"), &slot, (int)ShaderUniformDataType.Int, 1); Rlgl.ActiveTextureSlot(0);

        Draw(room, Matrix4x4.Identity); Movers(w, time, viewer);
        // Puffs right at the lens would blot out a first-person view.
        foreach (var q in puffs) if (Vector3.DistanceSquared(q.P, cam.Position) > .36f) Draw(ball, S(q.Size * MathF.Min(1, q.Life * 3)) * T(q.P), q.C);

        // Glints make loot readable from across the room.
        var toCam = cam.Position;
        foreach (var l in w.Loots) if (l.Loose)
        {
            float tw = MathF.Sin(time * 2.2f + l.Spin * 3); if (tw < .2f && l.Def != w.Wanted) continue;
            float yaw = MathF.Atan2(toCam.X - l.Pos.X, toCam.Z - l.Pos.Z);
            Draw(glint, S(MathF.Max(.5f, tw)) * Rz(time) * Ry(yaw) * T(l.Pos + new Vector3(0, .95f, 0)), l.Def == w.Wanted ? new Color(255, 190, 70, 255) : new Color(190, 235, 255, 255));
        }
        Rlgl.DisableDepthMask();
        Draw(glass, Matrix4x4.Identity, new Color(255, 255, 255, 34));
        BeginBlendMode(BlendMode.Additive);
        foreach (var v in w.Vacuums) if (v.Stun <= 0 && v.Jammed == null)
        {
            var c = Mood(v); c.A = 14;
            Draw(cone, S(7.5f, 9.5f, 7.5f) * S(1, 1, .16f) * Rx(-MathF.PI / 2) * Ry(v.Yaw) * T(v.Eye), c);
        }
        foreach (var h in w.Humans) if (h.Guard && h.Carrying == null) Draw(cone, S(5f, 12f, 5f) * Rx(-MathF.PI / 2) * Rx(.4f) * Ry(h.Yaw) * T(h.Torch), new Color(255, 240, 200, 10));
        EndBlendMode(); Rlgl.EnableDepthMask();
        EndMode3D();
        Rlgl.Viewport(0, 0, GetRenderWidth(), sh);
    }

    public static Color Mood(Vacuum v) => v.State switch
    {
        Vacuum.Mode.Chase => new Color(255, 70, 50, 255), Vacuum.Mode.Patrol when v.Alert < .15f => new Color(255, 225, 160, 255), _ => new Color(255, 165, 50, 255),
    };

    /// <summary>Loot, enemies and bunnies. The first-person viewer's own bunny is skipped (it still casts a shadow).</summary>
    void Movers(World w, float time, Player? viewer = null)
    {
        foreach (var l in w.Loots) if (l.Loose) Draw(loot[l.Def], S(1.25f) * Ry(l.Spin) * T(l.Pos), l.Chipped ? new Color(150, 140, 140, 255) : null);
        foreach (var v in w.Vacuums)
        {
            bool dead = v.Stun > 0 || v.Jammed != null;
            // Jammed: a judder, and the piece it choked on sticking out of the top.
            float wob = v.Jammed != null ? MathF.Sin(time * 47) * .012f : v.Stun > 0 ? MathF.Sin(time * 30) * .05f * MathF.Min(1, v.Stun) : v.State == Vacuum.Mode.Chase ? MathF.Sin(time * 50) * .015f : 0;
            var m = S(1, Vacuum.Top / Vacuum.ModelTop, 1) * Rz(wob) * Ry(v.Yaw) * T(v.Pos); Draw(vac, m); // a low-profile robot
            var c = dead ? new Color(60, 90, 130, 255) : Mood(v);
            if (v.Jammed != null) Draw(loot[v.Jammed.Def], S(1.1f) * Rx(.5f) * Ry(v.Yaw) * T(v.Pos + new Vector3(0, Vacuum.Top - .25f, 0)), v.Jammed.Chipped ? new Color(150, 140, 140, 255) : null);
            for (int i = -1; i <= 1; i += 2)
            {
                float open = dead ? .06f : v.State == Vacuum.Mode.Chase ? .17f : .24f;
                Draw(ball, S(.26f, open, .08f) * T(i * .33f, .48f, 1.17f) * m, c);
                Draw(brush, Ry(v.Spin * i) * T(i * .95f, .07f, .85f) * m);
            }
        }
        foreach (var d in w.Dusters)
        {
            var m = Rz(MathF.Sin(time * 3) * .12f) * Ry(d.Yaw) * T(d.Pos + new Vector3(0, MathF.Sin(time * 2.4f) * .15f, 0));
            Draw(duster, S(1.15f) * m); Draw(rotor, Ry(time * 26) * T(0, 1.4f, 0) * m);
        }
        foreach (var h in w.Humans) Person(h, time);
        foreach (var c in w.Cats) Kitty(c, time);
        foreach (var p in w.Players) if (p.Active && p != viewer) Bunny(p, time);
    }

    /// <summary>A walk cycle driven by distance walked: knees bend through the swing, the heel strikes and the toe pushes off,
    /// the hips drop over the planted foot, shift and twist, and the chest and arms counter-swing a beat behind.
    /// Everything scales with Gait, so starting, stopping and turning on the spot blend in and out.</summary>
    void Person(Human h, float time)
    {
        int k = h.Guard ? 1 : h.Elf ? 2 : 0; float g = h.Gait, A = h.Amp * g, ph = h.Phase;
        static float Smooth(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }
        static float Mix(float a, float b, float t) => a + (b - a) * t;

        // Legs: [0] right (model -x), [1] left. Thigh swings forward by th, knee folds back by kn.
        Span<float> th = stackalloc float[2], kn = stackalloc float[2], ft = stackalloc float[2];
        float hipY = 0, crouch = Smooth(0, 1, h.Bend);
        for (int i = 0; i < 2; i++)
        {
            float p = ph + i * MathF.PI, s = MathF.Sin(p), c = MathF.Cos(p);
            th[i] = A * s + .55f * crouch;
            // The knee folds as the leg swings through, and stays soft as the foot lands.
            kn[i] = g * (1.05f * (A / .45f) * MathF.Pow(MathF.Max(0, c), 1.4f) * (s < .6f ? 1 : 1 - (s - .6f) * 2) + .1f) + 1.1f * crouch;
            // Foot flat on the ground, toe tipped down at push-off and up at heel strike.
            ft[i] = th[i] - kn[i] + g * (.45f * MathF.Pow(MathF.Max(0, -s), 2) * (c > 0 ? 1 : .35f) - .22f * MathF.Pow(MathF.Max(0, s), 2) * (c > 0 ? 1 : .2f));
            float drop = 2.1f * MathF.Cos(th[i]) + 2.1f * MathF.Cos(th[i] - kn[i]) + .3f;
            hipY = MathF.Max(hipY, drop);
        }

        // Swing: wind up over the shoulder (leaning back), then whip down and through, then ease back.
        float t = h.State == Human.Mode.Swing ? h.Swing / Human.SwingTime : 0, wind = h.State == Human.Mode.Swing ? Smooth(0, .72f, t) : 0;
        float hit = h.State == Human.Mode.Swing ? Smooth(.72f, 1, t) : h.Follow;
        float breathe = MathF.Sin(time * 1.9f + (h.Guard ? 1 : 0)) * .025f;
        float pR = ph, sR = MathF.Sin(pR), cR = MathF.Cos(pR);
        float twist = g * .1f * sR - .25f * wind + .3f * hit, roll = g * .045f * cR, shift = g * .14f * cR;
        // Bending to pick something up folds at the hips and knees; reaching up to a shelf straightens tall.
        float bend = Smooth(0, 1, h.Bend), reach = Smooth(0, 1, h.Reaching);
        float lean = .025f + .018f * h.Speed + .3f * hit - .14f * wind + breathe * .3f + .8f * bend + .25f * reach * (1 - h.ReachHigh) - .08f * reach * h.ReachHigh;
        float turnLean = Math.Clamp(-h.Turn * .045f * (.3f + g), -.12f, .12f);
        float idle = h.State is Human.Mode.Pause or Human.Mode.Search ? MathF.Sin(time * 1.1f) * .05f * (1 - g) : 0; // weight shifting from foot to foot

        var root = S(.78f) * Rz(turnLean) * Ry(h.Yaw) * T(h.Pos);
        var hipF = Ry(twist * .7f) * Rz(roll + idle * .5f) * T(shift + idle * 1.4f, hipY, 0) * root;
        Draw(hips[k], T(0, -4.45f, 0) * hipF);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1 : 1;
            var tf = Rx(-th[i]) * T(side * .42f, 0, 0) * hipF; Draw(thigh[k], tf);
            var sf = Rx(kn[i]) * T(0, -2.1f, 0) * tf; Draw(shin[k], sf);
            Draw(shoe[k], Rx(ft[i]) * T(0, -2.1f, 0) * sf);
        }
        var chestF = Rz(-roll * .6f) * Rx(lean) * Ry(-twist * 1.5f) * T(0, 1.15f + breathe * .4f, 0) * hipF;
        Draw(chest[k], T(0, -5.6f, 0) * chestF);

        // Arms counter-swing with the opposite leg, a beat behind (follow-through), elbows softly bent.
        var up = new float[2]; var el = new float[2];
        for (int i = 0; i < 2; i++)
        {
            float p = ph + i * MathF.PI - .45f, s = MathF.Sin(p), C = (.3f + .05f * h.Speed) * g;
            up[i] = C * s + .04f - breathe * .5f;
            el[i] = -(.22f + g * .45f * MathF.Max(0, -s) + breathe * .3f);
        }
        float worldR = 0, worldL = 0; // the forearms' pitch in the chest frame, for aiming the tools
        // Right arm: dusting when the maid stops, and the weapon swing for both.
        if (!h.Guard && h.Busy > .01f)
        {
            float b = Smooth(0, 1, h.Busy), f = time * 5.5f;
            up[0] = Mix(up[0], -1.25f + .22f * MathF.Sin(f), b); el[0] = Mix(el[0], -.75f + .32f * MathF.Sin(f + .9f), b);
        }
        if (wind > 0 || hit > 0)
        {
            float u = Mix(up[0], -2.7f, wind), e = Mix(el[0], -1.35f, wind);
            up[0] = Mix(u, 1.05f, hit); el[0] = Mix(e, -.1f, hit);
        }
        // Left arm: the guard holds the torch out ahead, bobbing a little with each step.
        if (h.Guard && h.Carrying == null) { up[1] = -1f + g * .05f * MathF.Sin(2 * ph) - breathe * .3f; el[1] = -.45f; }
        // Left arm also carries strays: held in front at the chest, reached down to pick up, held out to a shelf to put back.
        if (h.Carrying != null) { up[1] = -.55f + g * .04f * MathF.Sin(2 * ph); el[1] = -1.15f; }
        if (bend > 0) { up[1] = Mix(up[1], -.35f, bend); el[1] = Mix(el[1], -.05f, bend); }
        if (reach > 0) { up[1] = Mix(up[1], -(1f + 1.7f * h.ReachHigh), reach); el[1] = Mix(el[1], -.15f, reach); }

        Matrix4x4 Arm(int i, out Matrix4x4 hand)
        {
            float side = i == 0 ? -1 : 1;
            var uf = Rx(up[i]) * T(side * 1.25f, 2.45f, 0) * chestF; Draw(upper[k], uf);
            var ff = Rx(el[i]) * T(0, -1.5f, 0) * uf; Draw(fore[k], ff);
            hand = T(0, -1.55f, .3f) * ff; return ff;
        }
        Arm(0, out var rHand); Arm(1, out var lHand);
        worldR = up[0] + el[0] + lean; worldL = up[1] + el[1] + lean;
        if (h.Guard)
        {
            Draw(baton, Rx(2.4f) * rHand); // tip forward and down; over the shoulder in a wind-up
            if (h.Carrying == null) Draw(torch, Rx(2f - worldL) * lHand); // always aimed ahead and down (Human.TorchDir)
            else Draw(torch, Rx(MathF.PI) * T(1.15f, 1.2f, .2f) * hipF); // clipped to the belt, lens down
        }
        else
        {
            // Walking, the duster rides along with the hand; dusting, it flicks at the furniture.
            float rel = Mix(1.55f, .95f + .35f * MathF.Sin(time * 9.5f) - worldR, Smooth(0, 1, h.Busy) * (1 - wind) * (1 - hit));
            var tool = Rx(rel) * rHand; Draw(plume, T(0, 1.9f, 0) * tool); Draw(baton, S(.6f, .7f, .6f) * tool, new Color(120, 70, 40, 255));
        }
        // A stray being carried home sits in the left hand.
        if (h.Carrying != null) Draw(loot[h.Carrying.Def], S(1.25f) * Ry(h.Yaw) * T(lHand.Translation + new Vector3(0, -.35f, 0)), h.Carrying.Chipped ? new Color(150, 140, 140, 255) : null);
    }

    void Bunny(Player p, float time)
    {
        float run = MathF.Min(1, new Vector2(p.Vel.X, p.Vel.Z).Length() / 6), hop = p.Grounded ? MathF.Abs(MathF.Sin(p.Bob * 1.6f)) * .16f * run : 0;
        float breathe = MathF.Sin(time * 3 + p.Id) * .02f, sq = p.Squash - breathe, low = p.Creeping && p.Grounded ? Player.CrouchH / Player.H : 1, grow = 1 + p.Weight * .012f;
        var root = Ry(p.Facing) * T(p.Pos);
        var body = S((1 + sq * .5f) * grow, (1 - sq) * low * grow, (1 + sq * .5f) * grow) * Rx(p.Climbing ? -.5f : run * .16f) * T(0, .46f * low * grow + hop, 0) * root;
        int fur = (p.Id % fluff.Length + fluff.Length) % fluff.Length;
        Draw(fluff[fur], body);
        float flop = Math.Clamp(-p.Vel.Y * .05f, -.5f, .7f) - run * .45f;
        for (int i = -1; i <= 1; i += 2)
        {
            Draw(ear[fur], Rx(flop + MathF.Sin(p.Bob * 3.2f) * .12f * run) * Rz(-i * (.22f + (p.Creeping ? .5f : 0))) * T(i * .17f, .33f, -.04f) * body);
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
