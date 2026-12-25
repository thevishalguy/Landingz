using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Raylib_cs;
using static Landingz.Units;

namespace Landingz;

/// <summary>
/// All audio. Engines, wind, tyres and rain are synthesised sample by sample from the flight state;
/// one-shot effects are generated at startup and the altitude callouts are spoken by the Windows voice.
/// </summary>
public static unsafe class Sfx
{
    public enum Fx { Screech, Thump, Crash, Thunder, Caution, Warning, Clunk, Gate, Click, Win, Beeper, Chime, Cavalry, Whoop, Bell, Siren, Chimes, Cricket }
    enum P { Eng0, Eng1, Eng2, Eng3, Outside, Air, Gear, FlapMotor, GearMotor, Roll, Rain, Reverse, Shaker, Brake, Cabin, Count }

    const int Rate = 44100;
    static readonly float[] want = new float[(int)P.Count], now = new float[(int)P.Count];
    static readonly float[][] effects = new float[Enum.GetValues<Fx>().Length][];
    static readonly Dictionary<string, float[]> speech = new();
    struct Voice { public float[]? Data; public int Pos; public float L, R; }
    static readonly Voice[] voices = new Voice[16];
    static readonly object gate = new();
    static int horn = -1, hornNow = -1, hornPos; static float hornGain;      // the alarm that repeats until its cause is gone
    static AudioStream stream;
    static bool ready;
    public static bool On = true;
    public static int Phrases { get { lock (speech) return speech.Count; } }

    // ---- setup -------------------------------------------------------------------------------------------
    public static void Init()
    {
        Generate();
        Raylib.InitAudioDevice();
        ready = Raylib.IsAudioDeviceReady();
        if (!ready) return;                                              // no sound card: the game still runs
        Raylib.SetAudioStreamBufferSizeDefault(2048);
        stream = Raylib.LoadAudioStream(Rate, 32, 2);
        Raylib.SetAudioStreamCallback(stream, &Fill);
        Raylib.PlayAudioStream(stream);
        var t = new Thread(() => Speak(false)) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start();
    }
    public static void Close() { if (ready) { Raylib.StopAudioStream(stream); Raylib.UnloadAudioStream(stream); Raylib.CloseAudioDevice(); ready = false; } }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Fill(void* buffer, uint frames) { try { Render(new Span<float>(buffer, (int)frames * 2)); } catch (Exception) { new Span<float>(buffer, (int)frames * 2).Clear(); } }

    // ---- one-shots ---------------------------------------------------------------------------------------
    public static void Play(Fx fx, float volume = 1, float pan = 0) => Start(effects[(int)fx], volume, pan);
    static void Start(float[]? data, float volume, float pan)
    {
        if (data == null || !On) return;
        lock (gate)
        {
            int slot = 0;
            for (int i = 0; i < voices.Length; i++) { if (voices[i].Data == null) { slot = i; break; } if (voices[i].Pos > voices[slot].Pos) slot = i; }
            voices[slot] = new Voice { Data = data, L = volume * Math.Min(1, 1 - pan), R = volume * Math.Min(1, 1 + pan) };
        }
    }

    static double voiceFree; static int speaking;                                 // samples left of the phrase in the air
    /// <summary>Speaks a phrase unless another one is still running; urgent phrases always speak.</summary>
    static void Say(string text, double time, bool urgent = false)
    {
        float[]? d; lock (speech) speech.TryGetValue(text, out d);
        if (time < voiceFree && !urgent) return;
        if (d == null) { Play(text == "pull" ? Fx.Whoop : urgent ? Fx.Warning : Fx.Click, 0.8f); voiceFree = time + 0.4; return; }   // no Windows voice installed
        Start(d, 0.95f, 0); speaking = d.Length; voiceFree = time + d.Length / (double)Rate + 0.05;
    }

    // ---- synthesis -----------------------------------------------------------------------------------------
    static uint seed = 2463534242;
    static float Noise() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed / 2147483648f - 1; }
    static readonly float[] fan = new float[4], core = new float[4], shaft = new float[4], roarA = new float[4], roarB = new float[4];
    static float airA, airB, gearA, rollA, rollB, rainA, revA, cabA, motor, motor2, shake, brakeP, bump, outL, outR, squealN;

    /// <summary>Fills interleaved stereo. Also called by the self-test, without a sound card.</summary>
    public static void Render(Span<float> o)
    {
        const float Tau = MathF.Tau, Dt = 1f / Rate;
        static float Adv(ref float p, float hz) { p += hz * Dt; p -= MathF.Floor(p); return p; }
        static float Lp(ref float z, float x, float k) => z += (x - z) * k;
        static float K(float hz) => 1 - MathF.Exp(-Tau * hz * Dt);
        for (int start = 0; start < o.Length / 2; start += 64)
        {
            for (int i = 0; i < now.Length; i++) now[i] += ((On ? want[i] : 0) - now[i]) * 0.03f;
            float outside = now[(int)P.Outside], air = now[(int)P.Air], gear = now[(int)P.Gear], roll = now[(int)P.Roll], rain = now[(int)P.Rain], rev = now[(int)P.Reverse],
                  shaker = now[(int)P.Shaker], brake = now[(int)P.Brake], fm = now[(int)P.FlapMotor], gm = now[(int)P.GearMotor], cabin = now[(int)P.Cabin];
            float kAir = K(180 + 900 * air * (0.6f + outside)), kAir2 = K(60 + 160 * air), kGear = K(130 + 120 * air), kRoll = K(70 + 130 * roll), kOut = K(outside > 0.5f ? 11000 : 5200), kRev = K(420), kRain = K(2600), kCab = K(900);
            for (int n = start; n < Math.Min(start + 64, o.Length / 2); n++)
            {
                float l = 0, r = 0;
                for (int e = 0; e < 4; e++)
                {
                    float n1 = now[e]; if (n1 < 0.01f) continue;
                    float tune = 1 + e * 0.0061f, power = n1 * n1;
                    float blade = MathF.Sin(Tau * Adv(ref fan[e], 860 * n1 * tune)), turbine = MathF.Sin(Tau * Adv(ref core[e], (1500 + 1700 * n1) * tune)), s = Adv(ref shaft[e], 58 * n1 * tune);
                    float buzz = (s * 2 - 1) * power * power;                                      // buzz-saw at take-off power
                    float roar = Lp(ref roarA[e], Lp(ref roarB[e], Noise(), K0(n1)), K0(n1));
                    float v = roar * (0.9f + 5.1f * power) * (0.42f + 0.58f * outside)
                            + blade * (0.016f + 0.020f * n1) * (0.55f + 0.9f * outside) + turbine * (0.005f + 0.013f * outside) * (1.2f - 0.6f * n1) + buzz * 0.030f;
                    float pan = e == 0 ? -0.35f : e == 1 ? 0.35f : e == 2 ? -0.6f : 0.6f;
                    l += v * (1 - pan); r += v * (1 + pan);
                }
                l *= 0.55f; r *= 0.55f;
                float white = Noise(), w2 = Noise();
                float a1 = Lp(ref airA, white, kAir), a2 = Lp(ref airB, w2, kAir2);
                l += (a1 * 0.75f + a2 * 1.6f) * air; r += (a1 * 0.62f + a2 * 1.8f) * air;
                float g = Lp(ref gearA, white, kGear) * gear * air * 3.6f; l += g; r += g;
                float c = Lp(ref cabA, w2, kCab) * cabin * 0.05f; l += c; r += c;
                if (roll > 0.001f)
                {
                    float rr = Lp(ref rollA, Lp(ref rollB, white, kRoll), kRoll) * roll * 6.5f;
                    bump += roll * 12 * Dt; if (bump >= 1) bump -= 1;                              // concrete joints
                    rr += MathF.Sin(bump * 60) * MathF.Exp(-bump * 26) * roll * 0.16f; l += rr; r += rr;
                }
                if (rev > 0.001f) { float x = Lp(ref revA, white, kRev) * rev * (1.7f + 0.5f * MathF.Sin(Tau * shaft[0])); l += x; r += x; }
                if (rain > 0.001f) { float h = white - Lp(ref rainA, white, kRain); float drop = w2 > 0.9992f ? 0.4f : 0; l += (h * 0.030f + drop * 0.35f) * rain; r += (h * 0.030f + drop * 0.25f) * rain; }
                if (fm > 0.001f) { float x = (MathF.Sin(Tau * Adv(ref motor, 212)) + 0.5f * MathF.Sin(Tau * motor * 3)) * 0.035f * fm; l += x; r += x; }
                if (gm > 0.001f) { float x = (MathF.Sin(Tau * Adv(ref motor2, 318)) + 0.6f * MathF.Sin(Tau * motor2 * 2)) * 0.040f * gm + a2 * 0.8f * gm; l += x; r += x; }
                if (shaker > 0.01f) { float x = Adv(ref shake, 27) < 0.35f ? white * 0.30f * shaker : 0; l += x; r += x; }
                if (brake > 0.001f) { Lp(ref squealN, white, 0.01f); float x = MathF.Sin(Tau * Adv(ref brakeP, 1150 + 900 * squealN)) * 0.018f * brake; l += x; r += x; }
                o[n * 2] = Lp(ref outL, l, kOut) * 0.6f; o[n * 2 + 1] = Lp(ref outR, r, kOut) * 0.6f;
            }
        }
        lock (gate)
        {
            bool talking = speaking > 0; speaking = Math.Max(0, speaking - o.Length / 2);
            if (hornNow != horn && hornGain < 0.01f) { hornNow = horn; hornPos = 0; }
            if (hornNow >= 0)
            {
                var d = effects[hornNow]; float to = On && hornNow == horn ? talking ? 0.3f : 1 : 0;              // spoken warnings come first
                for (int n = 0; n < o.Length / 2; n++) { hornGain += (to - hornGain) * 0.002f; float s = d[hornPos] * hornGain; o[n * 2] += s; o[n * 2 + 1] += s; hornPos = (hornPos + 1) % d.Length; }
            }
            for (int v = 0; v < voices.Length; v++)
            {
                ref var q = ref voices[v]; if (q.Data == null) continue;
                int count = Math.Min(o.Length / 2, q.Data.Length - q.Pos);
                if (On) for (int n = 0; n < count; n++) { float s = q.Data[q.Pos + n]; o[n * 2] += s * q.L; o[n * 2 + 1] += s * q.R; }
                q.Pos += count; if (q.Pos >= q.Data.Length) q.Data = null;
            }
        }
        for (int n = 0; n < o.Length; n++) o[n] = MathF.Tanh(o[n] * 1.1f) * 0.92f;                      // soft limiter
        static float K0(float n1) => 0.006f + 0.075f * n1 * n1;
    }

    static float[] Make(double seconds, Func<float, float> f)
    {
        var d = new float[(int)(seconds * Rate)];
        for (int i = 0; i < d.Length; i++) d[i] = f(i / (float)Rate) * Math.Min(1, (d.Length - i) / 400f);
        return d;
    }
    public static void Generate()
    {
        float Tone(float t, float hz) => MathF.Sin(MathF.Tau * hz * t);
        float z1 = 0, z2 = 0, z3 = 0;
        float Low(float k) { z1 += (Noise() - z1) * k; z2 += (z1 - z2) * k; return z2; }
        effects[(int)Fx.Screech] = Make(0.75, t => { float n = Noise(); z3 += (n - z3) * 0.22f; return ((n - z3) * 0.16f + Tone(t + 0.0006f * n, 940 - 260 * t) * 0.22f + Tone(t, 1420 - 300 * t) * 0.08f) * MathF.Exp(-t * 6.5f) * Math.Min(1, t * 90); });
        effects[(int)Fx.Thump] = Make(0.6, t => Tone(t, 62 - 40 * t) * MathF.Exp(-t * 11) * 0.8f + Low(0.08f) * MathF.Exp(-t * 9) * 1.6f);
        effects[(int)Fx.Crash] = Make(3.2, t => Low(0.10f) * 3.2f * MathF.Exp(-t * 1.3f) + Noise() * 0.5f * MathF.Exp(-t * 5) + (Tone(t, 410) + Tone(t, 667) + Tone(t, 1093)) * 0.10f * MathF.Exp(-(t % 0.37f) * 14) * MathF.Exp(-t * 1.6f));
        effects[(int)Fx.Thunder] = Make(5, t => Low(0.018f) * 7 * (MathF.Exp(-t * 0.8f) * (0.6f + 0.4f * Tone(t, 1.7f)) + 0.6f * MathF.Exp(-MathF.Abs(t - 1.2f) * 3)) * Math.Min(1, t * 14));
        effects[(int)Fx.Caution] = Make(0.9, t => (Tone(t, 880) + 0.4f * Tone(t, 1760)) * 0.20f * MathF.Exp(-t * 5) + (t > 0.22f ? (Tone(t, 660) + 0.4f * Tone(t, 1320)) * 0.20f * MathF.Exp(-(t - 0.22f) * 5) : 0));
        effects[(int)Fx.Warning] = Make(0.95, t => (Tone(t, 740) + 0.5f * Tone(t, 1480) + 0.3f * Tone(t, 2220)) * 0.17f * MathF.Exp(-(t % 0.3f) * 9));
        effects[(int)Fx.Clunk] = Make(0.35, t => Tone(t, 88) * MathF.Exp(-t * 26) * 0.7f + Noise() * MathF.Exp(-t * 90) * 0.35f + Tone(t, 310) * MathF.Exp(-t * 40) * 0.2f);
        effects[(int)Fx.Gate] = Make(0.7, t => { float s = 0; for (int i = 0; i < 3; i++) { float q = t - i * 0.07f; if (q > 0) s += Tone(q, 660 * (1 + i * 0.25f)) * MathF.Exp(-q * 7) * 0.16f; } return s; });
        effects[(int)Fx.Click] = Make(0.06, t => (Tone(t, 1900) * 0.12f + Noise() * 0.05f) * MathF.Exp(-t * 110));
        effects[(int)Fx.Win] = Make(1.8, t => { float s = 0; float[] f = { 392, 494, 587, 784 }; for (int i = 0; i < 4; i++) { float q = t - i * 0.12f; if (q > 0) s += (Tone(q, f[i]) + 0.3f * Tone(q, f[i] * 2)) * MathF.Exp(-q * 2.6f) * 0.11f; } return s; });
        // cockpit alarms. Boeing: beeper for cautions, bell for fire, two-tone siren for the rest. Airbus: one chime, the same chime repeated, cricket, and a bugle call when the auto-pilot lets go
        float Reed(float t, float hz) => Tone(t, hz) + 0.45f * Tone(t, 3 * hz) + 0.2f * Tone(t, 5 * hz);
        float Ding(float q) => (Tone(q, 1175) + 0.6f * Tone(q, 1480) + 0.25f * Tone(q, 2350)) * MathF.Exp(-q * 8) * Math.Min(1, q * 400) * 0.24f;
        effects[(int)Fx.Beeper] = Make(1, t => t % 0.25f < 0.13f ? Reed(t, 1000) * 0.13f * Math.Min(1, Math.Min(t % 0.25f, 0.13f - t % 0.25f) * 300) : 0);
        effects[(int)Fx.Chime] = Make(0.7, Ding);
        effects[(int)Fx.Chimes] = Make(0.64, t => Ding(t % 0.32f));
        effects[(int)Fx.Bell] = Make(1, t => MathF.Sin(MathF.Tau * 1480 * t + 1.1f * Tone(t, 4070)) * MathF.Exp(-(t * 11 % 1) * 4) * 0.26f);
        effects[(int)Fx.Siren] = Make(0.6, t => Reed(t, t < 0.3f ? 850 : 600) * 0.15f * Math.Min(1, Math.Min(t % 0.3f, 0.3f - t % 0.3f) * 300));
        effects[(int)Fx.Cricket] = Make(0.48, t => t % 0.16f < 0.10f && t * 75 % 1 < 0.55f ? (Tone(t, 2900) + 0.5f * Tone(t, 3650)) * 0.20f : 0);
        effects[(int)Fx.Cavalry] = Make(1.35, t => { float[] f = { 523, 659, 784, 523, 659, 784, 1047 }; int i = Math.Min(6, (int)(t / 0.13f)); float q = t - i * 0.13f; return Reed(t, f[i]) * 0.15f * Math.Min(1, q * 200) * (i < 6 ? Math.Min(1, (0.13f - q) * 120) : MathF.Exp(-q * 3)); });
        effects[(int)Fx.Whoop] = Make(0.9, t => { float q = t % 0.45f; const float T = 0.38f, Up = 2.6f; return q > T ? 0 : MathF.Sin(MathF.Tau * 380 * T / MathF.Log(Up) * (MathF.Pow(Up, q / T) - 1)) * 0.45f * Math.Min(1, Math.Min(q, T - q) * 80); });
    }

    // ---- spoken callouts, rendered once by the voice built into Windows ------------------------------------------
    static readonly (string key, string text)[] Lines =
    {
        ("1000", "one thousand"), ("500", "five hundred"), ("2500", "twenty five hundred"), ("300", "approaching minimums"), ("300a", "hundred above"), ("200", "minimums"), ("10a", "retard"), ("100", "one hundred"), ("50", "fifty"), ("40", "forty"), ("30", "thirty"), ("20", "twenty"), ("10", "ten"),
        ("sink", "sink rate"), ("pull", "pull up"), ("gear", "too low, gear"), ("bank", "bank angle, bank angle"), ("glide", "glide slope"), ("stall", "stall, stall"), ("flaps", "too low, flaps"), ("low", "too low, terrain"), ("terrain", "terrain, terrain"), ("shear", "wind shear, wind shear, wind shear"), ("dont", "don't sink"), ("speeda", "speed, speed, speed"), ("v1", "vee one"), ("rotate", "rotate"), ("speed", "airspeed low"), ("brakes", "eighty knots")
    };
    static readonly System.Collections.Concurrent.BlockingCollection<(string text, Speaker who)> calls = new();
    /// <summary>Queues a radio call or cabin announcement for the voice thread; when several pile up only the newest are spoken.</summary>
    public static void Radio(string text, Speaker who) { while (calls.Count > 2 && calls.TryTake(out _)) { } if (On && ready) calls.Add((text, who)); }

    /// <summary>Renders the callouts, then stays to speak radio calls while the game runs.</summary>
    static double radioVoice; static volatile int radioSpoken;                                               // seconds of the sample call, self-test only
    public static void Speak(bool once)
    {
        try
        {
            if (Type.GetTypeFromProgID("SAPI.SpVoice") is not { } tv || Type.GetTypeFromProgID("SAPI.SpMemoryStream") is not { } tm) return;
            static object? Call(object o, string name, BindingFlags kind, params object[] a) => o.GetType().InvokeMember(name, kind, null, o, a);
            object voice = Activator.CreateInstance(tv)!;
            Call(voice, "Rate", BindingFlags.SetProperty, 2);
            float[]? Voice(string text, Speaker? radio)
            {
                object mem = Activator.CreateInstance(tm)!;
                object fmt = Call(mem, "Format", BindingFlags.GetProperty)!; Call(fmt, "Type", BindingFlags.SetProperty, 22);       // 22 kHz, 16 bit, mono
                Call(voice, "AudioOutputStream", BindingFlags.SetProperty, mem);
                Call(voice, "Speak", BindingFlags.InvokeMethod, text, radio == null ? 0 : 8);                              // 8: the text carries pitch marks
                if (Call(mem, "GetData", BindingFlags.InvokeMethod) is not byte[] raw) return null;
                var pcm = MemoryMarshal.Cast<byte, short>(raw.AsSpan(0, raw.Length & ~1)).ToArray();
                int a = Array.FindIndex(pcm, v => Math.Abs((int)v) > 300), b = Array.FindLastIndex(pcm, v => Math.Abs((int)v) > 300);
                if (a < 0) return null;
                var d = new float[(b - a) * 2]; float hp = 0, lp = 0, peak = 0.01f;
                for (int i = 0; i < d.Length; i++)
                {
                    float s = (i & 1) == 0 ? pcm[a + i / 2] : (pcm[a + i / 2] + pcm[Math.Min(a + i / 2 + 1, pcm.Length - 1)]) * 0.5f;
                    s /= 32768; hp += (s - hp) * (radio == Speaker.Cabin ? 0.03f : radio == null ? 0.05f : 0.12f); lp += (s - hp - lp) * (radio is Speaker.Tower or Speaker.Pilot ? 0.42f : 1); d[i] = MathF.Tanh(lp * (radio is Speaker.Tower ? 7f : 3f)); peak = Math.Max(peak, Math.Abs(d[i]));   // small cockpit speaker
                }
                float level = radio == null ? 0.62f : 0.42f; uint hiss = 1;
                for (int i = 0; i < d.Length; i++) { d[i] *= level / peak; if (radio is Speaker.Tower) { hiss = hiss * 1664525 + 1013904223; d[i] += (hiss / 4294967296f - 0.5f) * 0.03f; } }
                return d;
            }
            foreach (var (key, text) in Lines)
                if (Voice(text, null) is { } d) { if (key is "pull" or "shear") d = (key == "pull" ? effects[(int)Fx.Whoop] : effects[(int)Fx.Siren]).Concat(d).ToArray(); lock (speech) speech[key] = d; }
            if (once) { radioVoice = Voice("<pitch absmiddle=\"-4\"/>" + Atc.Spoken("Landingz 46, runway 27, cleared to land"), Speaker.Tower)?.Length / (double)Rate ?? 0; return; }
            foreach (var (text, who) in calls.GetConsumingEnumerable())
            {
                string words = System.Security.SecurityElement.Escape(Atc.Spoken(text)) ?? "";
                int pitch = who == Speaker.Tower ? -4 : who == Speaker.Cabin ? 5 : 1;
                Call(voice, "Rate", BindingFlags.SetProperty, who == Speaker.Cabin ? 1 : 3);
                if (Voice($"<pitch absmiddle=\"{pitch}\"/>{words}", who) is not { } d || !On) continue;
                Start(d, 0.8f, who == Speaker.Pilot ? -0.15f : 0.1f); radioSpoken++;
                Thread.Sleep((int)(d.Length * 1000L / Rate) + 150);                              // one at a time
            }
        }
        catch (Exception e) when (e is COMException or TargetInvocationException or MissingMethodException or InvalidCastException or NotSupportedException) { }                       // callouts fall back to chimes
    }

    // ---- driven by the flight ------------------------------------------------------------------------------------
    static double lastAgl, lastFlaps, lastGear, lastGs, quiet, callAt, shoutAt; static string? lastCallout;
    static int lastTouch, lastMessages, lastPassed, lastChimes; static double lastCall; static bool saidV1, saidRotate, said80, ended; static object? session;

    public static void Silence() { Array.Clear(want); horn = -1; }

    public static void Update(FlightSession f, int view, double time, float dt, bool paused, float flash)
    {
        ref var s = ref f.S;
        if (session != f) { session = f; lastAgl = s.WheelAgl; lastFlaps = s.FlapsDeg; lastGear = s.GearPos; lastTouch = s.Touchdowns; lastMessages = f.Messages.Count; lastPassed = 0; lastChimes = 0; lastCall = -1; saidV1 = saidRotate = said80 = ended = false; quiet = time + 1.5; lastGs = s.GsKts; }
        if (paused) { Silence(); return; }
        bool over = f.Outcome == Outcome.Lost && s.Crash != Crash.None, outside = view == 1, airbus = Alarms.Airbus(f); var alarm = f.Alarm;
        float ias = (float)Clamp(s.IasKts / 250, 0, 1.4);
        for (int i = 0; i < 4; i++) want[i] = over || i >= f.Ac.Engines ? 0 : (float)Clamp(s.N1[i] / 100, 0, 1.1) * (view == 2 ? 1.08f : 1);
        void Set(P p, double v) => want[(int)p] = over ? 0 : (float)v;
        Set(P.Outside, outside ? 1 : view == 2 ? 0.35 : 0); Set(P.Air, ias * ias * (outside ? 0.30 : 0.42) * (1 + 0.5 * s.SpoilerPos)); Set(P.Gear, s.GearPos * 0.9 + s.FlapsDeg / 30 * 0.35); Set(P.Cabin, outside ? 0 : 1);
        Set(P.FlapMotor, Math.Abs(s.FlapsDeg - lastFlaps) > 0.02 * dt ? outside ? 0.3 : 1 : 0); Set(P.GearMotor, Math.Abs(s.GearPos - lastGear) > 1e-5 ? 1 : 0);
        Set(P.Roll, s.OnGround != 0 ? Clamp(s.GsKts / 130, 0, 1.2) * (outside ? 0.6 : 1) : 0); Set(P.Reverse, s.ReverserPos * Clamp(s.GsKts / 60, 0.3, 1));
        Set(P.Rain, f.Weather.Sky is Sky.Rain or Sky.Storm ? 0.35 + ias * 0.5 : 0); Set(P.Shaker, s.StallWarning != 0 && s.OnGround == 0 && !airbus ? 1 : 0);
        Set(P.Brake, s.OnGround != 0 && f.In.WheelBrake != 0 && s.GsKts is > 3 and < 45 ? 1 - s.GsKts / 45 : 0);
        horn = f.Outcome == Outcome.Flying && alarm.Horn(airbus) is { } tone ? (int)tone : -1;
        bool rang = alarm.Chimes > lastChimes || horn >= 0; if (alarm.Chimes > lastChimes && f.Outcome == Outcome.Flying) Play(airbus ? Fx.Chime : Fx.Beeper); lastChimes = alarm.Chimes;
        if (lastGear < 0.98 && s.GearPos >= 0.98) Play(Fx.Clunk);
        if (lastGear > 0.02 && s.GearPos <= 0.02) Play(Fx.Clunk, 0.7f);
        if (flash > 0.9f && time > shoutAt) { Play(Fx.Thunder, 0.8f); shoutAt = time + 4; }
        if (s.Touchdowns != lastTouch) { float hit = (float)Clamp(-s.TdFpm / 500, 0.3, 1.3); Play(Fx.Screech, 0.6f + 0.4f * hit, -0.2f); Play(Fx.Screech, 0.5f, 0.3f); Play(Fx.Thump, hit); lastTouch = s.Touchdowns; }
        for (; lastMessages < f.Messages.Count; lastMessages++) if (!rang && f.Messages[lastMessages].Tone is Tone.Warning or Tone.Caution) Play(Fx.Caution, 0.7f);
        lastMessages = f.Messages.Count;
        foreach (var c in f.Radio.Log) if (c.Time > lastCall) Radio(c.Text, c.From);
        if (f.Radio.Log.Count > 0) lastCall = f.Radio.Log[^1].Time;
        int passed = f.Rings.Count(r => r.Passed); if (passed > lastPassed) Play(Fx.Gate); lastPassed = passed;
        if (f.Outcome != Outcome.Flying && !ended) { ended = true; if (over) Play(Fx.Crash); else if (f.Outcome == Outcome.Won) Play(Fx.Win); else Play(Fx.Caution); }

        double agl = s.WheelAgl / Ft, was = lastAgl / Ft;
        if (f.Outcome == Outcome.Flying && time > quiet && !s.Has(Failure.Electrical))
        {
            bool air = s.OnGround == 0, final = f.Nav.Ils && f.Rings.Length == 0;
            if (!air && f.AtDeparture && !f.Taxiing && s.Touchdowns == 0)
            {
                if (!said80 && lastGs < 80 && s.GsKts >= 80) { said80 = true; Say("brakes", time); }
                if (!saidV1 && s.IasKts > f.RotateKts - 8) { saidV1 = true; Say("v1", time); }
                if (!saidRotate && s.IasKts > f.RotateKts) { saidRotate = true; Say("rotate", time, true); }
            }
            string? call = alarm.Call; bool red = call != null && Alarms.Calls[call].Red;
            if (air && final && !red)
                foreach (int h in new[] { 2500, 1000, 500, 300, 200, 100, 50, 40, 30, 20, 10 })
                    if (was > h && agl <= h) { Say(airbus && h is 300 or 10 ? h + "a" : h.ToString(), time, h <= 100); break; }
            if (call != null && time > voiceFree && (call != lastCallout || time > callAt) && (call != "stall" || airbus))                          // Boeings shake the control column instead
            { Say(airbus && call == "speed" ? "speeda" : call, time); callAt = time + (red ? call == "shear" ? 6 : 1.8 : 3.5); lastCallout = call; }
            if (call == null) lastCallout = null;
        }
        lastAgl = s.WheelAgl; lastFlaps = s.FlapsDeg; lastGear = s.GearPos; lastGs = s.GsKts;
    }

    /// <summary>Self-test: renders each situation without a sound card and measures it. Returns a list of problems.</summary>
    public static List<string> Check()
    {
        var bad = new List<string>(); Generate(); On = true;
        (double rms, float peak) Measure(double seconds)
        {
            var b = new float[(int)(seconds * Rate) * 2]; for (int i = 0; i < b.Length; i += 4096) Render(b.AsSpan(i, Math.Min(4096, b.Length - i)));
            double sum = 0; float peak = 0; for (int i = b.Length / 2; i < b.Length; i++) { sum += b[i] * b[i]; peak = Math.Max(peak, Math.Abs(b[i])); if (!float.IsFinite(b[i])) bad.Add("not a number in the mix"); }
            return (Math.Sqrt(sum / (b.Length / 2)), peak);
        }
        void Level(string name, double lo, double hi) { var (rms, peak) = Measure(1); Console.WriteLine($"sound {name,-22} rms {rms:0.000} peak {peak:0.00}"); if (rms < lo || rms > hi || peak > 0.999f) bad.Add($"{name}: rms {rms:0.000} peak {peak:0.00}"); }
        Silence(); Level("silence", 0, 0.002);
        void Eng(float n) { for (int i = 0; i < 2; i++) want[i] = n; }
        want[(int)P.Cabin] = 1; Eng(0.25f); Level("idle, cockpit", 0.003, 0.2); Eng(1); want[(int)P.Air] = 0.3f; Level("take-off, cockpit", 0.03, 0.5);
        want[(int)P.Outside] = 1; Level("take-off, outside", 0.05, 0.6); Eng(0.55f); want[(int)P.Gear] = 1.2f; Level("approach, outside", 0.03, 0.5);
        want[(int)P.Roll] = 1; want[(int)P.Reverse] = 1; Level("landing roll", 0.05, 0.6); Silence(); Measure(1);
        foreach (P p in new[] { P.Rain, P.Shaker, P.GearMotor, P.FlapMotor, P.Brake }) { want[(int)p] = 1; Level(p.ToString(), 0.003, 0.5); Silence(); Measure(1); }
        foreach (var fx in new[] { Fx.Bell, Fx.Siren, Fx.Chimes, Fx.Cricket }) { horn = (int)fx; Level($"{fx}, repeating", 0.02, 0.5); horn = -1; Measure(0.5); Level($"{fx}, off", 0, 0.002); }
        foreach (var fx in Enum.GetValues<Fx>()) { double e = Math.Sqrt(effects[(int)fx].Average(v => v * v)); if (e < 0.004 || effects[(int)fx].Any(v => Math.Abs(v) > 2.5f || !float.IsFinite(v))) bad.Add($"effect {fx}: level {e:0.000}"); }
        var t = new Thread(() => Speak(true)); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(20000);
        Console.WriteLine($"sound {Phrases} of {Lines.Length} spoken callouts available");
        if (Phrases > 0)
        {   // the queue as it runs in the game: three calls in, all spoken
            foreach (var w in Enum.GetValues<Speaker>()) calls.Add(($"Test {w} 270", w)); var q = new Thread(() => Speak(false)) { IsBackground = true }; q.SetApartmentState(ApartmentState.STA); q.Start();
            for (int i = 0; i < 200 && radioSpoken < 3; i++) Thread.Sleep(100); if (radioSpoken < 3) bad.Add($"only {radioSpoken} of 3 queued radio calls spoken");
        }
        Console.WriteLine($"sound radio call {radioVoice:0.0} s"); if (Phrases > 0 && radioVoice is < 1.5 or > 12) bad.Add($"radio call lasts {radioVoice:0.0} s");
        return bad;
    }
}
