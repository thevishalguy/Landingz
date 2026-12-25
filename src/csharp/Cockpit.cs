using System.Numerics;
using Raylib_cs;

namespace Landingz;

/// <summary>Per-type flight deck: window layout in degrees around the pilot's eye, trim colours, horizontal field of view and controls.</summary>
public record CockpitSpec(float Fov, float LookDown, float Sill, float Brow, float[] Pillars, float PillarWidth, float PillarLean,
                          Color Trim, Color Shield, Color Frame, bool Yoke, bool Hud, int Levers, float NoseCap);

public sealed class Cockpit
{
    // captain's seat: the aircraft centreline is to the right of the eye
    const float CX = 0.53f;

    public static readonly CockpitSpec[] Specs =
    {
        // 747-400: tall upper-deck view down over the nose, brown and tan
        new(76, 11f, -21, 17, new float[] { -78, -36, 27, 74 }, 4.2f, 9, new(132, 108, 82, 255), new(58, 47, 38, 255), new(110, 90, 69, 255), true, false, 4, 1.0f),
        // A380: six panes, thin posts, blue-grey
        new(82, 9.5f, -18, 23, new float[] { -98, -62, -28, 24, 62, 98 }, 2.4f, 5, new(98, 116, 134, 255), new(42, 50, 60, 255), new(120, 138, 156, 255), false, false, 4, 0),
        // A350: four wraparound panes inside a black mask
        new(85, 9f, -17, 21, new float[] { -88, -42, 27, 80 }, 3.0f, 14, new(66, 72, 80, 255), new(32, 35, 39, 255), new(18, 19, 22, 255), false, false, 2, 0),
        // 777: long nose, brown over grey
        new(77, 9.5f, -17, 19, new float[] { -80, -38, 27, 76 }, 3.6f, 8, new(124, 112, 98, 255), new(54, 47, 41, 255), new(136, 126, 114, 255), true, false, 2, 0.5f),
        // 787: four big curved panes, slim posts, dark composite trim
        new(81, 9f, -16, 26, new float[] { -56, 27, 88 }, 1.9f, 12, new(56, 60, 66, 255), new(30, 32, 36, 255), new(44, 47, 52, 255), true, true, 2, 0),
    };

    public readonly CockpitSpec Spec;
    readonly Mesh frame, panel, screens, yoke, lever, stick, combiner, nose;
    readonly AircraftProfile ac;

    public Cockpit(int id)
    {
        Spec = Specs[id]; ac = Native.Profile(id);
        frame = BuildFrame().Upload(); panel = BuildPanel(id).Upload(); screens = BuildScreens().Upload();
        yoke = BuildYoke().Upload(); lever = BuildLever().Upload(); stick = BuildStick().Upload();
        combiner = BuildCombiner().Upload(); nose = BuildNose().Upload();
    }

    static Vector3 Dir(float azDeg, float elDeg, float r)
    {
        float a = azDeg * MathF.PI / 180, e = elDeg * MathF.PI / 180;
        return new Vector3(MathF.Sin(a) * MathF.Cos(e), MathF.Sin(e), -MathF.Cos(a) * MathF.Cos(e)) * r;
    }

    /// <summary>Lower edge of the glass: flat over the glareshield, dropping toward the side windows.</summary>
    float Sill(float az) => Spec.Sill - 9 * MathF.Pow(Math.Clamp((MathF.Abs(az) - 35) / 60, 0, 1), 1.2f);
    float Brow(float az) => Spec.Brow - 5 * MathF.Pow(Math.Clamp(MathF.Abs(az - 10) / 110, 0, 1), 1.5f);

    MeshBuilder BuildFrame()
    {
        var b = new MeshBuilder();
        const float r = 1.25f;
        void Band(Func<float, float> lo, Func<float, float> hi, Color c, float radius)
        {
            b.Paint = c;
            for (float az = -150; az < 150; az += 5)
                b.Quad(Dir(az, lo(az), radius), Dir(az + 5, lo(az + 5), radius), Dir(az + 5, hi(az + 5), radius), Dir(az, hi(az), radius));
        }
        // window surround, overhead and side walls
        Band(Brow, az => Brow(az) + 3.5f, Spec.Frame, r);
        Band(az => Brow(az) + 3.5f, _ => 58, Spec.Trim, r + 0.02f);
        Band(_ => 58, _ => 89, new Color(Spec.Trim.R * 2 / 3, Spec.Trim.G * 2 / 3, Spec.Trim.B * 2 / 3, 255), r + 0.04f);
        Band(az => Sill(az) - 4, Sill, Spec.Frame, r);
        Band(_ => -88, az => Sill(az) - 4, new Color(Spec.Trim.R * 3 / 4, Spec.Trim.G * 3 / 4, Spec.Trim.B * 3 / 4, 255), r + 0.02f);

        foreach (float az in Spec.Pillars)                      // posts lean outward toward the sill
        {
            float lean = MathF.Sign(az - 27 + 0.01f) * Spec.PillarLean * (MathF.Abs(az - 27) < 1 ? 0 : 1);
            const int n = 8;
            for (int i = 0; i < n; i++)
            {
                float t0 = i / (float)n, t1 = (i + 1) / (float)n;
                float e0 = Single.Lerp(Sill(az) - 1, Brow(az) + 1, t0), e1 = Single.Lerp(Sill(az) - 1, Brow(az) + 1, t1);
                float a0 = az + lean * (0.5f - t0), a1 = az + lean * (0.5f - t1), w = Spec.PillarWidth / 2;
                float w0 = w * (1 + 0.9f * MathF.Pow(MathF.Abs(2 * t0 - 1), 4)), w1 = w * (1 + 0.9f * MathF.Pow(MathF.Abs(2 * t1 - 1), 4));
                b.Paint = Spec.Frame;
                b.Quad(Dir(a0 - w0, e0, r - 0.05f), Dir(a0 + w0, e0, r - 0.05f), Dir(a1 + w1, e1, r - 0.05f), Dir(a1 - w1, e1, r - 0.05f));
                b.Paint = new Color(Spec.Frame.R / 2, Spec.Frame.G / 2, Spec.Frame.B / 2, 255);              // rubber seal
                b.Quad(Dir(a0 + w0, e0, r - 0.05f), Dir(a0 + w0 + 0.7f, e0, r), Dir(a1 + w1 + 0.7f, e1, r), Dir(a1 + w1, e1, r - 0.05f));
                b.Quad(Dir(a0 - w0, e0, r - 0.05f), Dir(a0 - w0 - 0.7f, e0, r), Dir(a1 - w1 - 0.7f, e1, r), Dir(a1 - w1, e1, r - 0.05f));
            }
        }
        // overhead panel with switch rows
        b.Paint = new Color(52, 56, 62, 255);
        b.Box(new Vector3(CX, 0.62f, -0.55f), new Vector3(0.62f, 0.05f, 0.55f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f));
        return b;
    }

    float ShieldY => MathF.Tan((Spec.Sill + 1.5f) * MathF.PI / 180) * 0.92f;

    MeshBuilder BuildPanel(int id)
    {
        var b = new MeshBuilder { Paint = Spec.Shield };
        float y = ShieldY;
        // glareshield: curved hood across both seats
        for (int i = 0; i < 24; i++)
        {
            float x0 = -0.62f + i * 0.096f, x1 = x0 + 0.096f;
            float D(float x) => 0.10f * MathF.Pow(MathF.Abs(x - CX) / 1.15f, 3);
            Vector3 A(float x) => new(x, y - D(x) * 0.6f, -1.02f + D(x)); Vector3 B(float x) => new(x, y - 0.035f - D(x) * 0.6f, -0.78f + D(x));
            Vector3 C(float x) => new(x, y - 0.075f - D(x) * 0.6f, -0.78f + D(x)); Vector3 E(float x) => new(x, y - 0.075f - D(x) * 0.6f, -0.90f + D(x));
            b.Quad(A(x0), A(x1), B(x1), B(x0)); b.Quad(B(x0), B(x1), C(x1), C(x0)); b.Quad(C(x0), C(x1), E(x1), E(x0));
        }
        // autopilot strip
        b.Paint = new Color(38, 41, 45, 255);
        b.Box(new Vector3(CX, y - 0.052f, -0.785f), new Vector3(0.62f, 0.05f, 0.03f));
        for (int i = 0; i < 7; i++) { b.Paint = new Color(255, 176, 46, 0); b.Box(new Vector3(CX - 0.26f + i * 0.087f, y - 0.046f, -0.769f), new Vector3(0.044f, 0.013f, 0.004f)); b.Paint = new Color(120, 124, 128, 255); b.Box(new Vector3(CX - 0.26f + i * 0.087f, y - 0.066f, -0.766f), new Vector3(0.014f, 0.014f, 0.014f)); }
        // instrument panel
        b.Paint = Spec.Trim;
        b.Quad(new(-0.9f, y - 0.07f, -0.90f), new(1.96f, y - 0.07f, -0.90f), new(1.96f, y - 0.62f, -0.78f), new(-0.9f, y - 0.62f, -0.78f));
        // centre pedestal
        b.Paint = new Color(Spec.Trim.R * 4 / 5, Spec.Trim.G * 4 / 5, Spec.Trim.B * 4 / 5, 255);
        b.Box(new Vector3(CX, y - 0.62f, -0.42f), new Vector3(0.36f, 0.18f, 0.75f));
        b.Paint = new Color(40, 42, 46, 255);
        b.Box(new Vector3(CX, y - 0.525f, -0.40f), new Vector3(0.30f, 0.02f, 0.66f));
        return b;
    }

    /// <summary>Four panes from one render texture: PFD, ND, engines, then the first officer's PFD.</summary>
    MeshBuilder BuildScreens()
    {
        var b = new MeshBuilder();
        float y = ShieldY - 0.10f;
        const float s = 0.255f;
        void Pane(float x, float u0, float u1)
        {
            Vector3 P(float dx, float dy) => new(x + dx, y - dy, -0.892f + dy * 0.218f);
            b.Paint = Color.White;
            b.Screen(P(0, 0), P(s, 0), P(s, s), P(0, s), u0, u1);
        }
        Pane(-0.1275f, 0, 1 / 3f); Pane(0.138f, 1 / 3f, 2 / 3f); Pane(CX - s / 2, 2 / 3f, 1); Pane(0.667f, 1 / 3f, 2 / 3f); Pane(0.932f, 0, 1 / 3f);
        return b;
    }

    static MeshBuilder BuildYoke()
    {
        var b = new MeshBuilder { Paint = new Color(46, 44, 43, 255) };
        b.Box(Vector3.Zero, new Vector3(0.15f, 0.07f, 0.045f));
        foreach (float s in new[] { -1f, 1f })
        {
            b.Rod(new(s * 0.05f, 0, 0), new(s * 0.155f, 0.015f, 0), 0.016f);
            b.Rod(new(s * 0.155f, 0.012f, 0), new(s * 0.172f, 0.115f, 0.01f), 0.017f);
            b.Rod(new(s * 0.172f, 0.115f, 0.01f), new(s * 0.140f, 0.140f, 0.01f), 0.015f);
        }
        b.Paint = new Color(150, 40, 36, 255); b.Box(new(-0.165f, 0.13f, 0.02f), new(0.014f, 0.014f, 0.014f));
        b.Paint = new Color(170, 172, 174, 255); b.Box(new(0, 0.005f, 0.024f), new(0.07f, 0.03f, 0.004f));
        return b;
    }
    static MeshBuilder BuildLever()
    {
        var b = new MeshBuilder { Paint = new Color(150, 152, 156, 255) };
        b.Box(new(0, 0.05f, 0), new(0.012f, 0.10f, 0.02f));
        b.Paint = new Color(226, 226, 222, 255); b.Box(new(0, 0.11f, 0), new(0.032f, 0.03f, 0.035f));
        return b;
    }
    static MeshBuilder BuildStick()
    {
        var b = new MeshBuilder { Paint = new Color(34, 36, 40, 255) };
        b.Rod(new(0, 0, 0), new(0, 0.12f, 0.015f), 0.02f); b.Box(new(0, 0.13f, 0.01f), new(0.045f, 0.05f, 0.05f));
        b.Paint = new Color(190, 40, 36, 255); b.Box(new(0, 0.158f, 0.005f), new(0.014f, 0.01f, 0.014f));
        return b;
    }
    static MeshBuilder BuildCombiner()
    {
        var b = new MeshBuilder { Paint = new Color(70, 78, 84, 255) };
        foreach (float x in new[] { 0f, 2 * CX })
        {
            Vector3 P(float dx, float dy) => new(x + dx, dy, -0.62f);
            Vector3[] q = { P(-0.17f, 0.115f), P(0.17f, 0.115f), P(0.155f, -0.105f), P(-0.155f, -0.105f) };
            for (int i = 0; i < 4; i++) b.Rod(q[i], q[(i + 1) % 4], 0.0022f, 5);
            b.Rod(P(-0.12f, 0.115f), P(-0.12f, 0.24f), 0.006f); b.Rod(P(0.12f, 0.115f), P(0.12f, 0.24f), 0.006f);
        }
        return b;
    }
    /// <summary>The sloping nose cap that the 747 and 777 crews see below the windscreen.</summary>
    MeshBuilder BuildNose()
    {
        var b = new MeshBuilder { Paint = new Color(206, 210, 214, 255) };
        if (Spec.NoseCap <= 0) return b;
        float y0 = -0.70f + 0.16f * Spec.NoseCap, len = 3.4f;
        Vector3 P(float t, float a) => new(CX + MathF.Sin(a) * 2.6f * MathF.Sqrt(1 - t * t * 0.96f), y0 - t * t * 1.9f - (1 - MathF.Cos(a)) * 1.5f, -1.5f - t * len);
        for (int i = 0; i < 8; i++)
            for (int k = -6; k < 6; k++)
                b.Quad(P(i / 8f, k * 0.24f), P(i / 8f, (k + 1) * 0.24f), P((i + 1) / 8f, (k + 1) * 0.24f), P((i + 1) / 8f, k * 0.24f));
        return b;
    }

    /// <summary>eye: body-to-render transform with its origin at the pilot's eye.</summary>
    public void Draw(Matrix4x4 eye, in FlightInput u, Texture2D displays, float cabinLight)
    {
        Gfx.Set("squash", 1f); Gfx.Set("fogDensity", 0f);
        Gfx.Draw(nose, eye);
        var tint = Shade(cabinLight);
        Gfx.Draw(frame, eye, tint); Gfx.Draw(panel, eye, tint);
        float y = ShieldY;
        for (int i = 0; i < Spec.Levers; i++)
        {
            float x = CX + (i - (Spec.Levers - 1) / 2f) * 0.045f;
            Gfx.Draw(lever, Matrix4x4.CreateRotationX(0.55f - (float)u.Throttle * 1.1f) * Matrix4x4.CreateTranslation(x, y - 0.52f, -0.50f) * eye, tint);
        }
        if (Spec.Yoke)
        {
            var m = Matrix4x4.CreateScale(0.92f) * Matrix4x4.CreateRotationZ((float)-u.Roll * 0.85f) * Matrix4x4.CreateRotationX(-0.25f) * Matrix4x4.CreateTranslation(0, y - 0.115f, -0.57f + (float)u.Pitch * 0.055f);
            Gfx.Draw(yoke, m * eye, tint);
        }
        else
            Gfx.Draw(stick, Matrix4x4.CreateRotationZ((float)-u.Roll * 0.3f) * Matrix4x4.CreateRotationX((float)u.Pitch * 0.3f) * Matrix4x4.CreateTranslation(-0.42f, y - 0.42f, -0.52f) * eye, tint);
        Gfx.Set("emissive", 1f);
        Gfx.Draw(screens, eye, null, displays);
        Gfx.Set("emissive", 0f);
        if (Spec.Hud) Gfx.Draw(combiner, eye, tint);
        Gfx.Set("squash", 0f);
    }

    static Color Shade(float k) { byte v = (byte)Math.Clamp(255 * k, 0, 255); return new Color(v, v, v, (byte)255); }
}
