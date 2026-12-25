using System.Numerics;
using Raylib_cs;
using static Landingz.Units;

namespace Landingz;

/// <summary>What happens around the aircraft at the player's gates: jet bridge with passengers, fuel truck and pushback tug.</summary>
public static class GateCrew
{
    static Mesh outer, inner, cab, legs, truck, tug; static bool made;
    static Airport? at; static Taxiways way = null!;

    static void Make()
    {
        made = true; var steel = new Color(196, 200, 204, 255); var dark = new Color(58, 62, 68, 255);
        Mesh Tunnel(float w, float h)
        {   // one metre long, stretched to fit; open at window height so the people inside can be seen
            var b = new MeshBuilder { Paint = steel };
            b.Box(new(0, -0.12f, 0.5f), new(w, 0.24f, 1)); b.Box(new(0, h, 0.5f), new(w, 0.2f, 1));
            foreach (int s in new[] { -1, 1 }) { b.Box(new(s * w / 2, 0.42f, 0.5f), new(0.08f, 0.9f, 1)); b.Box(new(s * w / 2, h - 0.25f, 0.5f), new(0.08f, 0.4f, 1)); for (int i = 0; i <= 5; i++) b.Box(new(s * w / 2, h / 2, i / 5f), new(0.07f, h, 0.012f)); }
            return b.Upload();
        }
        outer = Tunnel(3.1f, 2.75f); inner = Tunnel(2.7f, 2.5f);
        var c = new MeshBuilder { Paint = steel };
        c.Box(new(0, -0.12f, 0), new(3.6f, 0.24f, 3.4f)); c.Box(new(0, 2.75f, 0), new(3.7f, 0.25f, 3.5f)); foreach (int s in new[] { -1, 1 }) foreach (int t in new[] { -1, 1 }) c.Box(new(s * 1.7f, 1.3f, t * 1.6f), new(0.16f, 2.7f, 0.16f));
        c.Paint = new Color(236, 176, 40, 255); foreach (int t in new[] { -1, 1 }) c.Box(new(0, 0.45f, t * 1.65f), new(3.4f, 0.9f, 0.08f)); c.Paint = dark; c.Box(new(1.75f, 2.65f, 0), new(0.5f, 0.5f, 3.4f)); cab = c.Upload();
        var l = new MeshBuilder { Paint = new Color(150, 154, 158, 255) };        // one metre high, stretched to the bridge
        foreach (int s in new[] { -1, 1 }) l.Box(new(s * 1.1f, 0.5f, 0), new(0.3f, 1, 0.3f)); l.Box(new(0, 0.16f, 0), new(2.8f, 0.08f, 0.6f)); l.Paint = dark; foreach (int s in new[] { -1, 1 }) l.Box(new(s * 1.3f, 0.09f, 0), new(0.45f, 0.18f, 1.0f)); legs = l.Upload();

        void Wheels(MeshBuilder b, float r, float x, params float[] zs) { b.Paint = new Color(26, 27, 30, 255); foreach (float z in zs) foreach (int s in new[] { -1, 1 }) b.Rod(new(s * x - 0.18f, r, z), new(s * x + 0.18f, r, z), r, 12); }
        var f = new MeshBuilder();                                                 // fuel truck, driving towards -Z
        Wheels(f, 0.52f, 1.05f, -3.9f, 1.2f, 2.5f, 3.8f); f.Paint = dark; f.Box(new(0, 0.85f, 0.2f), new(1.5f, 0.3f, 9.6f));
        f.Paint = new Color(238, 240, 240, 255); f.Box(new(0, 1.35f, -4.0f), new(2.4f, 1.1f, 2.0f)); f.Box(new(0, 2.25f, -3.8f), new(2.3f, 0.8f, 1.6f)); f.Paint = new Color(30, 42, 52, 255); f.Box(new(0, 2.25f, -4.62f), new(2.1f, 0.6f, 0.06f)); foreach (int s in new[] { -1, 1 }) f.Box(new(s * 1.16f, 2.25f, -3.9f), new(0.04f, 0.5f, 1.0f));
        f.Paint = new Color(244, 246, 246, 255); f.Lathe(new(0, 2.15f, -2.7f), new[] { (0f, 0.9f), (0.25f, 1.2f), (7.2f, 1.2f), (7.45f, 0.9f) }, 20);
        f.Paint = new Color(208, 48, 36, 255); foreach (int s in new[] { -1, 1 }) f.Box(new(s * 1.2f, 2.15f, 1.0f), new(0.05f, 0.45f, 6.6f)); f.Paint = new Color(236, 176, 40, 255); f.Box(new(0, 1.0f, 5.0f), new(2.3f, 0.5f, 0.2f)); truck = f.Upload();
        var g = new MeshBuilder();                                                 // tug; its bar reaches back to the nose wheel
        Wheels(g, 0.62f, 1.25f, -2.4f, 1.9f); g.Paint = new Color(240, 186, 36, 255); g.Box(new(0, 0.95f, -0.2f), new(2.7f, 0.9f, 6.8f)); g.Paint = new Color(236, 238, 238, 255); g.Box(new(-0.4f, 1.75f, -2.2f), new(1.6f, 0.9f, 1.7f));
        g.Paint = new Color(30, 42, 52, 255); g.Box(new(-0.4f, 1.8f, -1.33f), new(1.4f, 0.55f, 0.05f)); g.Paint = new Color(190, 60, 40, 255); g.Rod(new(0, 0.55f, 3.2f), new(0, 0.55f, 6.2f), 0.09f, 6); tug = g.Upload();
    }

    static float Ease(double t) => (float)Smooth(0, 1, t);

    /// <param name="since">Seconds since the aircraft was parked.</param>
    public static void Draw(FlightSession f, AircraftModel m, Matrix4x4 body, double since)
    {
        if (f.Site is not { } ap || f.S.WheelAgl > 200 || !Taxiways.At(ap)) return;
        if (!made) Make();
        if (at != ap) { at = ap; way = new Taxiways(ap); }
        bool parked = f.Stage == Stage.Parked, home = f.Stage is Stage.Gate or Stage.Pushback; float gear = (float)f.Ac.GearHeight, side = Math.Sign(way.Stand(0, f.Ac).l);
        Vector3 At(double a, double l, double y) { var (x, z) = ap.ToWorld(a, l); return new((float)(x - f.S.X), (float)(ap.Elev + y - f.S.Y), (float)(z - f.S.Z)); }
        Matrix4x4 Pose(double a, double l, double turn) => Matrix4x4.CreateRotationY((float)(-(ap.HeadingDeg + turn) * Deg)) * Matrix4x4.CreateTranslation(At(a, l, gear));
        // 1 with the bridge at the door and the truck beside the wing, 0 when they are clear
        double t = f.Stage switch { Stage.Gate => 1, Stage.Pushback => 1 - f.StageTime / 8, Stage.Parked => (since - 0.5) / 5, _ => 0 };
        foreach (double gate in way.Gates)
        {
            var (a, l, turn) = way.Stand(gate, f.Ac); bool used = (parked || home) && gate == f.Move!.Gate;
            var stand = parked && used ? body : Pose(a, l, turn); float u = used ? Ease(t) : 0;
            Vector3 On(float x, float y, float z) => Vector3.Transform(new Vector3(x, y - gear, z), stand);
            float sill = m.CentreY - 0.75f + gear, wall = -m.FuseW / 2;
            Vector3 root = At(gate + side * 16, side * (way.GateFace - 0.5), 4.6), dock = On(wall - 1.75f, sill, m.DoorZ), away = On(wall - 8.5f, sill, m.DoorZ - 5), end = Vector3.Lerp(away, dock, u);
            var d = end - root; float len = d.Length() - 1.6f; var level = Matrix4x4.CreateRotationY(MathF.Atan2(d.X, d.Z)); var turnTo = Matrix4x4.CreateRotationX(-MathF.Asin(d.Y / d.Length())) * level; var dir = Vector3.Normalize(d);
            float first = Math.Min(len * 0.62f, 12);
            Gfx.Draw(outer, Matrix4x4.CreateScale(1, 1, first) * turnTo * Matrix4x4.CreateTranslation(root)); Gfx.Draw(inner, Matrix4x4.CreateScale(1, 1, len - first + 0.8f) * turnTo * Matrix4x4.CreateTranslation(root + dir * (first - 0.8f)));
            var face = stand; face.Translation = end; Gfx.Draw(cab, face);
            foreach (float k in new[] { 0.06f, 0.86f }) { var p = root + dir * len * k; float down = p.Y - (float)(ap.Elev - f.S.Y); Gfx.Draw(legs, Matrix4x4.CreateScale(1, down, 1) * level * Matrix4x4.CreateTranslation(p - new Vector3(0, down, 0))); }

            if (!used) continue;
            // people walk through the bridge: in while boarding, out after the flight
            bool boarding = f.Stage == Stage.Gate && f.Boarded < 1;
            if (boarding || (parked && u >= 1))
            {
                double clock = boarding ? f.StageTime + 20 : since - 5.5, whole = (len + 3.5) / 1.4;
                for (int i = Math.Max(0, (int)((clock - whole) / 1.5)); i * 1.5 < clock; i++)
                {
                    double gone = (clock - i * 1.5 - (i * 37 % 10) * 0.05) / whole; if (gone is < 0 or > 1) continue;
                    float w = (float)(boarding ? gone : 1 - gone) * (len + 3.5f); var last = On(wall + 0.3f, sill, m.DoorZ); bool bridge = w < len + 1.6f;
                    var p = bridge ? root + dir * w : Vector3.Lerp(end, last, (w - len - 1.6f) / 1.9f); var go = (bridge ? dir : Vector3.Normalize(last - end)) * (boarding ? 1 : -1);
                    Gfx.Draw(CabinView.Walker(i), Matrix4x4.CreateScale(0.94f + i * 13 % 7 * 0.02f) * Matrix4x4.CreateRotationY(MathF.Atan2(-go.X, -go.Z)) * Matrix4x4.CreateTranslation(p + new Vector3(0, MathF.Abs(MathF.Sin((float)gone * 60)) * 0.04f, 0)), Color.White);
                }
            }
            // the truck stands ahead of the right wing, tail to the fuselage, and drives straight out
            float bay = m.FuseW / 2 + 8.5f, tz = m.EnginePos(0).Z - 9;
            if (u > 0.01f) Gfx.Draw(truck, Matrix4x4.CreateRotationY(-MathF.PI / 2) * Matrix4x4.CreateTranslation(bay + (1 - u) * 45, -gear, tz) * stand);
            if (f.Stage == Stage.Gate) { hose ??= Hose(); Gfx.Draw(hose.Value, Matrix4x4.CreateScale(1, gear + m.CentreY - m.FuseH * 0.36f, m.EnginePos(0).Z + 1 - tz) * Matrix4x4.CreateTranslation(m.FuseW / 2 + 3.2f, -gear, tz) * stand); }
        }
        if (home || (f.Stage == Stage.TaxiOut && f.StageTime < 14))
        {
            var pose = body; double off = 0;
            if (!home) { var (a, l) = f.Move!.Points[0]; double h = f.Move.HeadingAt(0) * Deg; pose = Pose(a + Math.Cos(h) * f.Ac.MainGearZ, l + Math.Sin(h) * f.Ac.MainGearZ, h / Deg); off = Math.Max(0, f.StageTime - 1) * 5; }
            Gfx.Draw(tug, (home ? Matrix4x4.Identity : Matrix4x4.CreateRotationY((float)Math.Min(1, off / 8) * MathF.PI / 2)) * Matrix4x4.CreateTranslation((float)-off, -gear, (float)f.Ac.NoseGearZ - 6.4f) * pose);
        }
    }

    static Mesh? hose;
    /// <summary>From the truck at the origin up to the wing at (0, 1, 1).</summary>
    static Mesh Hose()
    {
        var b = new MeshBuilder { Paint = new Color(30, 32, 36, 255) }; Vector3 P(float t) => new(0, 0.2f + 0.8f * t * t, t);
        for (int i = 0; i < 10; i++) b.Rod(P(i / 10f), P((i + 1) / 10f), 0.05f, 6);
        return b.Upload();
    }
}
