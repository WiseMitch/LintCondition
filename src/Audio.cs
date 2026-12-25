using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;
namespace LintCondition;

/// <summary>Every sound is synthesised at start-up, so the game ships with no audio files.</summary>
public class Audio
{
    const int Rate = 22050; readonly Random rng = new(4);
    readonly Dictionary<Ev, Sound> fx = new(); readonly Sound pluck, bass, hum, tick; readonly Sound[] voices = new Sound[6]; int voice;
    readonly bool on; float beat; int step, note = 4; public float Volume = .7f;
    static readonly float[] Scale = { 0, 3, 5, 7, 10, 12, 15, 17, 19 };

    public Audio()
    {
        InitAudioDevice(); on = IsAudioDeviceReady(); if (!on) return; // no sound card: play silently
        float Sin(float f, float t) => MathF.Sin(MathF.Tau * f * t);
        float N() => rng.NextSingle() * 2 - 1;
        fx[Ev.Step] = Make(.06f, t => N() * MathF.Exp(-t * 90) * .16f);
        fx[Ev.Jump] = Make(.16f, t => Sin(260 + t * 1700, t) * MathF.Exp(-t * 16) * .28f);
        fx[Ev.Land] = Make(.16f, t => (Sin(95 - t * 200, t) + N() * .2f) * MathF.Exp(-t * 26) * .5f);
        fx[Ev.Grab] = Make(.25f, t => (Sin(660, t) + (t > .07f ? Sin(990, t) : 0)) * MathF.Exp(-t * 14) * .25f);
        fx[Ev.Toss] = Make(.2f, t => N() * MathF.Sin(MathF.PI * t / .2f) * .14f);
        fx[Ev.Clunk] = Make(.2f, t => (Sin(420, t) + Sin(631, t) * .6f + N() * .3f) * MathF.Exp(-t * 32) * .4f);
        fx[Ev.Chip] = Make(.4f, t => (Sin(2300, t) + Sin(3170, t) + Sin(4210, t)) * MathF.Exp(-t * 16) * .16f);
        fx[Ev.Deposit] = Make(.5f, t => (Sin(784, t) * (t < .1f ? 1 : 0) + Sin(1047, t) * (t is > .08f and < .2f ? 1 : 0) + (t > .16f ? Sin(1319, t) : 0)) * MathF.Exp(-t * 5) * .22f);
        fx[Ev.Spotted] = Make(.5f, t => MathF.Sign(Sin(t < .12f ? 440 : 622, t)) * MathF.Exp(-t * 6) * .2f);
        fx[Ev.Lost] = Make(.3f, t => Sin(520 + MathF.Sin(t * 22) * 60, t) * MathF.Exp(-t * 9) * .2f);
        fx[Ev.Captured] = Make(.9f, t => (N() * .4f + Sin(500 - t * 480, t)) * MathF.Exp(-t * 3) * .4f);
        fx[Ev.Respawn] = Make(.35f, t => Sin(300 + t * 900, t) * MathF.Exp(-t * 7) * .22f);
        fx[Ev.Stomp] = Make(.7f, t => MathF.Sign(Sin(340 - t * 380, t)) * MathF.Exp(-t * 5) * .26f);
        fx[Ev.Peck] = Make(.2f, t => (N() + Sin(200, t)) * MathF.Exp(-t * 22) * .4f);
        fx[Ev.Minute] = Make(1.6f, t => (Sin(523, t) + Sin(1318, t) * .4f) * MathF.Exp(-(t % .5f) * 6) * .3f);
        fx[Ev.Full] = Make(.22f, t => MathF.Sign(Sin(150, t)) * MathF.Exp(-t * 14) * .2f);
        fx[Ev.QuotaMet] = Make(1f, t => (Sin(523, t) + (t > .12f ? Sin(659, t) : 0) + (t > .24f ? Sin(784, t) : 0) + (t > .36f ? Sin(1047, t) : 0)) * MathF.Exp(-t * 3) * .16f);
        // A door-hinge creak, then a little sneaky chime.
        fx[Ev.BreakIn] = Make(.9f, t => (Sin(170 + MathF.Sin(t * 45) * 35, t) * MathF.Exp(-t * 5) * .5f + (t > .35f ? Sin(1047, t) + Sin(1568, t) * .5f : 0) * MathF.Exp(-(t - .35f) * 6)) * .22f);
        fx[Ev.VentFound] = Make(.6f, t => (Sin(660, t) + (t > .1f ? Sin(880, t) : 0) + (t > .2f ? Sin(1320, t) * .6f : 0)) * MathF.Exp(-t * 6) * .18f);
        // A heavy, muffled footfall: someone big is walking nearby.
        fx[Ev.Footfall] = Make(.22f, t => (Sin(62 - t * 60, t) + N() * .25f) * MathF.Exp(-t * 22) * .55f);
        // A whoosh through the air.
        fx[Ev.Swat] = Make(.3f, t => N() * MathF.Sin(MathF.PI * t / .3f) * MathF.Sin(MathF.PI * t / .3f) * .35f);
        // Something set gently back on its shelf.
        fx[Ev.Tidy] = Make(.25f, t => (Sin(880, t) + Sin(1320, t) * .5f) * MathF.Exp(-t * 18) * .14f);
        // A puzzled two-note "hm?", and an alarm warble.
        fx[Ev.Missing] = Make(.5f, t => Sin(t < .2f ? 392 : 330, t) * MathF.Exp(-(t % .2f) * 8) * .2f);
        fx[Ev.Alarm] = Make(1.4f, t => MathF.Sign(Sin(MathF.Sin(t * 14) > 0 ? 880 : 660, t)) * MathF.Min(1, (1.4f - t) * 3) * .12f);
        // A rising-falling "mrrOW", a nasal tone with a couple of harmonics; and a hiss and thump for the pounce.
        fx[Ev.Meow] = Make(.7f, t => { float f = 480 + 380 * MathF.Sin(MathF.PI * MathF.Min(1, t / .55f)); float e = MathF.Min(1, t * 14) * MathF.Max(0, 1 - t / .7f); return (Sin(f, t) * .6f + Sin(f * 2, t) * .3f + Sin(f * 3, t) * .15f) * e * .22f; });
        fx[Ev.Pounce] = Make(.5f, t => (N() * MathF.Exp(-t * 7) * .35f + Sin(90 - t * 80, t) * MathF.Exp(-MathF.Max(0, t - .12f) * 25) * (t > .12f ? .5f : 0)) * .8f);
        // A crackle and a rising zing: you're fully charged.
        fx[Ev.Charged] = Make(.45f, t => ((N() > .82f ? N() : 0) * MathF.Exp(-t * 9) * .5f + Sin(900 + t * 1800, t) * MathF.Min(1, t * 30) * MathF.Exp(-t * 6) * .18f));
        // A vacuum choking: a rattle that grinds down to a stall. And a spanner clink and a whirr back to life.
        fx[Ev.Jam] = Make(.9f, t => (N() * .5f * (MathF.Sin(t * 90) > 0 ? 1 : .3f) + MathF.Sign(Sin(160 - t * 120, t)) * .4f) * MathF.Exp(-t * 3) * .3f);
        fx[Ev.Fixed] = Make(.8f, t => ((t < .12f ? Sin(1900, t) + Sin(2700, t) * .6f : 0) * MathF.Exp(-t * 30) + (t > .25f ? Sin(110 + (t - .25f) * 300, t) * .5f : 0) * MathF.Min(1, (.8f - t) * 6)) * .25f);
        fx[Ev.Piano] =Make(.9f, t => (Sin(262, t) + Sin(524, t) * .5f + Sin(786, t) * .25f) * MathF.Exp(-t * 4) * .35f);
        pluck = Make(.8f, t => (Sin(220, t) + Sin(440, t) * .35f + Sin(663, t) * .12f) * MathF.Exp(-t * 7) * .22f);
        bass = Make(.6f, t => (Sin(55, t) + Sin(110, t) * .5f) * MathF.Exp(-t * 6) * .4f);
        tick = Make(.03f, t => N() * MathF.Exp(-t * 200) * .1f);
        // Whole cycles only, so the loop point is silent.
        hum = Make(1f, t => (Sin(110, t) * .5f + Sin(220, t) * .3f + Sin(331, t) * .2f + Sin(447, t) * .1f) * .3f);
        for (int i = 0; i < voices.Length; i++) voices[i] = LoadSoundAlias(pluck);
    }

    static Sound Make(float len, Func<float, float> f)
    {
        int n = (int)(len * Rate); using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        for (int i = 0; i < n; i++) w.Write((short)(Math.Clamp(f(i / (float)Rate), -1, 1) * 32000));
        var wave = LoadWaveFromMemory(".wav", ms.ToArray()); var s = LoadSoundFromWave(wave); UnloadWave(wave); return s;
    }

    public void Play(Ev e, float vol = 1, float pitch = 1)
    {
        if (!on || !fx.TryGetValue(e, out var s)) return;
        SetSoundVolume(s, vol); SetSoundPitch(s, pitch); PlaySound(s);
    }
    /// <summary>Whose ears to hear through. Online, that's only this computer's bunny; otherwise everyone on screen.</summary>
    public Func<Player, bool> Ears = _ => true;
    public void Handle(Event e, World w)
    {
        float near = 1;
        if (e.Kind is not (Ev.Minute or Ev.Deposit or Ev.QuotaMet or Ev.Missing or Ev.Alarm)) near = w.Players.Where(p => !p.Out && Ears(p)).Select(p => Math.Clamp(1 - Vector3.Distance(p.Pos, e.Pos) / (e.Kind == Ev.Footfall ? 40 : 30), 0, 1)).DefaultIfEmpty(1).Max();
        float pitch = e.Kind switch { Ev.Piano => MathF.Pow(2, Scale[rng.Next(6)] / 12), Ev.Step or Ev.Footfall => .8f + rng.NextSingle() * .4f, _ => 1 };
        Play(e.Kind, near, pitch);
    }

    /// <summary>Improvised minor-pentatonic tiptoe music that speeds up when you are hunted.</summary>
    public void Update(float dt, World? w, bool paused)
    {
        if (!on) return;
        SetMasterVolume(Volume);
        float heat = 0, vol = 0;
        if (w != null && !paused)
            foreach (var v in w.Vacuums)
            {
                heat = MathF.Max(heat, v.State == Vacuum.Mode.Chase && v.Stun <= 0 ? 1 : v.Alert * .4f);
                foreach (var p in w.Players) if (p.Active && Ears(p) && v.Stun <= 0) vol = MathF.Max(vol, Math.Clamp(1 - Vector3.Distance(p.Pos, v.Pos) / 18, 0, 1));
            }
        if (w != null && !paused) foreach (var h in w.Humans) heat = MathF.Max(heat, h.State is Human.Mode.Chase or Human.Mode.Swing ? 1 : h.Alert * .4f);
        if (w != null && !paused) foreach (var c in w.Cats) heat = MathF.Max(heat, c.State is Cat.Mode.Chase or Cat.Mode.Pounce ? 1 : c.Alert * .4f);
        SetSoundVolume(hum, vol * vol * .8f); SetSoundPitch(hum, 1 + heat * .35f);
        if (vol > 0) { if (!IsSoundPlaying(hum)) PlaySound(hum); } else StopSound(hum);
        if (paused) return;
        beat -= dt; if (beat > 0) return;
        beat += .26f - heat * .1f; if (beat < 0) beat = 0;
        int s = step++ % 16;
        if (s is 0 or 6 or 10) { SetSoundPitch(bass, s == 6 ? 1.5f : (step / 32) % 2 == 0 ? 1 : .89f); SetSoundVolume(bass, .55f); PlaySound(bass); }
        if (s % 4 == 2 && w != null) { SetSoundVolume(tick, .6f); PlaySound(tick); }
        if (rng.NextSingle() < (s % 2 == 0 ? .55f : .2f) + heat * .25f)
        {
            note = Math.Clamp(note + rng.Next(-2, 3), 0, Scale.Length - 1);
            var v = voices[voice++ % voices.Length]; SetSoundPitch(v, MathF.Pow(2, Scale[note] / 12)); SetSoundVolume(v, .5f); PlaySound(v);
        }
    }
}
