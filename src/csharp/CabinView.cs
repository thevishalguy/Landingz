using System.Numerics;
using Raylib_cs;

namespace Landingz;

/// <summary>The cabin with its passengers, seen from the front galley, and the people who walk off at the stand. Built the first time it is shown.</summary>
public sealed class CabinView
{
    const int Rows = 13; const float Pitch = 0.86f, First = -1.7f;
    readonly float half, floor, z0;                       // half width inside, floor height and front of the cabin in body axes
    readonly Mesh shell, seats, calm, brace;
    static readonly Mesh[] walkers = new Mesh[6]; static bool made;
    float sway, nod;

    public Vector3 Eye => new(0, floor + 1.72f, z0 + 0.1f);

    public CabinView(AircraftModel m, Passengers who)
    {
        half = m.FuseW / 2 - 0.16f; floor = m.CentreY - 0.75f; z0 = -4;
        shell = Shell().Upload(); var r = new Random(who.Count); var s = new MeshBuilder(); var a = new MeshBuilder(); var b = new MeshBuilder();
        double full = who.Count / (double)who.Capacity;
        for (int row = 0; row < Rows; row++)
            foreach (float x in Columns())
            {
                float z = z0 - First + row * Pitch; Seat(s, new Vector3(x, floor, z));
                if (r.NextDouble() > full) continue;
                int look = r.Next(); Person(a, new Vector3(x, floor + 0.46f, z), look, false); Person(b, new Vector3(x, floor + 0.46f, z), look, true);
            }
        seats = s.Upload(); calm = a.Upload(); brace = b.Upload();
    }

    /// <summary>Seat centres across the cabin: three blocks with two aisles.</summary>
    IEnumerable<float> Columns()
    {
        const float w = 0.5f, aisle = 0.52f; int side = half > 3 ? 3 : 2, mid = half > 2.75f ? 4 : 3;
        for (int i = 0; i < mid; i++) yield return (i - (mid - 1) / 2f) * w;
        foreach (int s in new[] { -1, 1 }) for (int i = 0; i < side; i++) { float x = mid * w / 2 + aisle + (i + 0.5f) * w; if (x < half - 0.22f) yield return s * x; }
    }

    MeshBuilder Shell()
    {
        var b = new MeshBuilder(); float back = z0 - First + Rows * Pitch + 0.6f, front = z0 - 0.6f, top = floor + 2.35f;
        Color wall = new(206, 208, 206, 255), lower = new(168, 172, 174, 255), carpet = new(44, 54, 74, 255), ceiling = new(228, 230, 230, 255);
        b.Paint = carpet; b.Quad(new(-half, floor, front), new(half, floor, front), new(half, floor, back), new(-half, floor, back));
        b.Paint = ceiling; b.Quad(new(-half * 0.62f, top, back), new(half * 0.62f, top, back), new(half * 0.62f, top, front), new(-half * 0.62f, top, front));
        b.Paint = new Color(150, 156, 164, 255); b.Quad(new(-half, floor, back), new(half, floor, back), new(half, top, back), new(-half, top, back));
        b.Paint = new Color(96, 104, 120, 255); b.Box(new(0, floor + 1.0f, back - 0.05f), new(1.5f, 2.0f, 0.06f));
        foreach (int s in new[] { -1, 1 })
        {
            float X(float y) => s * (half - 0.35f * MathF.Pow(Math.Max(0, y - 1.2f) / 1.15f, 2));
            void Wall(float y0, float y1, float a, float c, Color k) { b.Paint = k; b.Quad(new(X(y0), floor + y0, a), new(X(y0), floor + y0, c), new(X(y1), floor + y1, c), new(X(y1), floor + y1, a)); }
            Wall(0, 0.86f, front, back, lower); Wall(1.30f, 1.62f, front, back, wall);
            for (float z = front; z < back - 0.2f; z += 0.56f)                               // panels between the windows, with a frame
            {
                Wall(0.86f, 1.30f, z, z + 0.26f, wall);
                foreach (var (y, h) in new[] { (0.86f, 0.03f), (1.27f, 0.03f) }) Wall(y, y + h, z + 0.26f, z + 0.56f, new Color(180, 184, 186, 255));
            }
            b.Paint = new Color(222, 224, 224, 255);                                          // lockers
            Vector3 L(float x, float y, float z) => new(s * x, floor + y, z);
            b.Quad(L(half - 0.05f, 1.62f, front), L(half - 0.05f, 1.62f, back), L(half - 0.62f, 1.72f, back), L(half - 0.62f, 1.72f, front));
            b.Quad(L(half - 0.62f, 1.72f, front), L(half - 0.62f, 1.72f, back), L(half * 0.62f, 2.35f, back), L(half * 0.62f, 2.35f, front));
            b.Paint = new Color(120, 124, 128, 255); for (float z = front + 1; z < back; z += 1.1f) b.Box(L(half - 0.62f, 1.75f, z), new(0.03f, 0.05f, 0.03f));
        }
        b.Paint = new Color(222, 224, 224, 255); b.Box(new(0, floor + 2.06f, (front + back) / 2), new(1.5f, 0.42f, back - front - 1.8f));
        b.Paint = new Color(255, 214, 120, 0); foreach (int s in new[] { -1, 1 }) b.Box(new(s * 1.05f, top - 0.02f, (front + back) / 2), new(0.10f, 0.02f, back - front));
        return b;
    }

    static void Seat(MeshBuilder b, Vector3 p)
    {
        b.Paint = new Color(38, 62, 104, 255);
        b.Box(p + new Vector3(0, 0.36f, -0.02f), new(0.44f, 0.16f, 0.46f)); b.Box(p + new Vector3(0, 0.80f, 0.26f), new(0.44f, 0.78f, 0.12f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.10f));
        b.Paint = new Color(214, 218, 222, 255); b.Box(p + new Vector3(0, 1.14f, 0.24f), new(0.30f, 0.16f, 0.12f));
        b.Paint = new Color(70, 74, 82, 255); foreach (int s in new[] { -1, 1 }) b.Box(p + new Vector3(s * 0.235f, 0.58f, 0), new(0.04f, 0.05f, 0.40f));
    }

    static readonly Color[] Skin = { new(236, 196, 164, 255), new(214, 164, 126, 255), new(172, 120, 84, 255), new(122, 80, 56, 255), new(88, 58, 42, 255) };
    static readonly Color[] Hair = { new(34, 28, 26, 255), new(62, 42, 30, 255), new(112, 78, 46, 255), new(186, 150, 92, 255), new(156, 156, 156, 255), new(28, 28, 32, 255) };
    static readonly Color[] Wear = { new(170, 54, 52, 255), new(46, 92, 146, 255), new(230, 226, 214, 255), new(58, 118, 86, 255), new(208, 156, 52, 255), new(92, 74, 122, 255), new(60, 64, 72, 255), new(196, 122, 96, 255), new(92, 146, 160, 255) };

    /// <summary>A seated passenger facing forward, upright or folded into the brace position.</summary>
    static void Person(MeshBuilder b, Vector3 hip, int look, bool folded)
    {
        var skin = Skin[look % Skin.Length]; var hair = Hair[look / 7 % Hair.Length]; var wear = Wear[look / 43 % Wear.Length]; bool longHair = look / 11 % 2 == 0; float tall = 0.92f + look / 13 % 5 * 0.035f;
        var lean = Matrix4x4.CreateRotationX(folded ? -1.05f : 0.10f) * Matrix4x4.CreateTranslation(hip); var old = b.Xf;
        b.Paint = new Color(48, 54, 70, 255); foreach (int s in new[] { -1, 1 }) { b.Box(hip + new Vector3(s * 0.09f, 0.05f, -0.22f), new(0.14f, 0.13f, 0.44f)); b.Box(hip + new Vector3(s * 0.09f, -0.20f, -0.42f), new(0.12f, 0.42f, 0.12f)); }
        b.Xf = lean; b.Paint = wear; b.Box(new(0, 0.27f * tall, 0.02f), new(0.36f, 0.46f * tall, 0.21f)); b.Box(new(0, 0.48f * tall, 0.02f), new(0.26f, 0.06f, 0.17f));
        foreach (int s in new[] { -1, 1 })
        {
            b.Paint = wear; Vector3 shoulder = new(s * 0.21f, 0.44f * tall, 0.02f), elbow = folded ? new(s * 0.22f, 0.50f, -0.26f) : new(s * 0.23f, 0.17f, -0.05f), hand = folded ? new(s * 0.07f, 0.80f * tall, -0.10f) : new(s * 0.12f, 0.12f, -0.27f);
            b.Rod(shoulder, elbow, 0.052f, 5); b.Rod(elbow, hand, 0.043f, 5); b.Paint = skin; b.Box(hand, new(0.07f, 0.06f, 0.08f));
        }
        b.Paint = skin; b.Rod(new(0, 0.48f * tall, 0.02f), new(0, 0.58f * tall, 0.01f), 0.05f, 6); Head(b, new(0, 0.69f * tall, -0.005f), skin, hair, longHair, lean); b.Xf = old;
    }

    static void Head(MeshBuilder b, Vector3 c, Color skin, Color hair, bool longHair, Matrix4x4 body)
    {
        b.Xf = Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(c) * body;                    // lathe axis upright
        b.Paint = skin; b.Lathe(Vector3.Zero, new[] { (-0.125f, 0.03f), (-0.10f, 0.066f), (-0.03f, 0.092f), (0.05f, 0.096f), (0.11f, 0.07f), (0.13f, 0.01f) }, 9);
        b.Xf = Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(c + new Vector3(0, 0.012f, 0.022f)) * body;
        b.Paint = hair; b.Lathe(Vector3.Zero, new[] { (longHair ? -0.17f : 0.015f, longHair ? 0.085f : 0.099f), (0.05f, 0.106f), (0.11f, 0.082f), (0.14f, 0.01f) }, 9);
        b.Xf = body; b.Paint = new Color(30, 30, 34, 255); foreach (int s in new[] { -1, 1 }) b.Box(c + new Vector3(s * 0.034f, 0.012f, -0.092f), new(0.018f, 0.014f, 0.012f));
        b.Paint = new Color(skin.R * 4 / 5, skin.G * 3 / 4, skin.B * 3 / 4, 255); b.Box(c + new Vector3(0, -0.014f, -0.10f), new(0.02f, 0.035f, 0.022f));
        b.Paint = new Color(150, 70, 66, 255); b.Box(c + new Vector3(0, -0.055f, -0.082f), new(0.042f, 0.011f, 0.012f));
    }

    public void Draw(Matrix4x4 body, FlightSession f, float dt)
    {
        ref var s = ref f.S; float k = 1 - MathF.Exp(-dt * 4);
        sway += ((float)Math.Clamp(s.RollRate * 0.004 + s.BetaDeg * 0.006, -0.12, 0.12) - sway) * k; nod += ((float)Math.Clamp((1 - s.GLoad) * 0.12, -0.10, 0.10) - nod) * k;
        Gfx.Draw(shell, body); Gfx.Draw(seats, body);
        // people lean from the hips: a shear that is zero at seat height
        var lean = Matrix4x4.Identity; float hip = floor + 0.46f; lean.M21 = sway; lean.M41 = -sway * hip; lean.M23 = nod; lean.M43 = -nod * hip;
        Gfx.Draw(f.Cabin.Brace ? brace : calm, lean * body);
    }

    /// <summary>A standing passenger, drawn on the way through the jet bridge.</summary>
    public static Mesh Walker(int i)
    {
        if (!made)
        {
            made = true; var up = Matrix4x4.Identity;
            for (int k = 0; k < walkers.Length; k++)
            {
                var b = new MeshBuilder();
                b.Paint = new Color(50, 56, 72, 255); foreach (int s in new[] { -1, 1 }) b.Box(new(s * 0.09f, 0.42f, s * 0.12f), new(0.13f, 0.84f, 0.15f));
                b.Paint = Wear[k * 4 % Wear.Length]; b.Box(new(0, 1.12f, 0), new(0.38f, 0.58f, 0.22f)); foreach (int s in new[] { -1, 1 }) b.Rod(new(s * 0.22f, 1.36f, 0), new(s * 0.24f, 0.82f, s * -0.10f), 0.05f, 5);
                Head(b, new(0, 1.58f, 0), Skin[k * 3 % Skin.Length], Hair[k % Hair.Length], k % 2 == 1, up); b.Xf = null; b.Paint = new Color(60, 62, 70, 255); b.Box(new(0.34f, 0.32f, 0.12f), new(0.16f, 0.5f, 0.3f));
                walkers[k] = b.Upload();
            }
        }
        return walkers[i * 5 % walkers.Length];
    }

    public void Unload() { var (a, b, c, d) = (shell, seats, calm, brace); MeshBuilder.Free(ref a); MeshBuilder.Free(ref b); MeshBuilder.Free(ref c); MeshBuilder.Free(ref d); }
}
