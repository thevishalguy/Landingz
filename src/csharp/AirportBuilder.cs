using System.Numerics;
using Raylib_cs;
using static Landingz.Units;

namespace Landingz;

/// <summary>Turns an airport's ground plan into meshes: runways, taxiways, aprons, terminals, parked aircraft, towns and trees.</summary>
public sealed class AirportBuilder
{
    public enum LampKind { Taxi, Flood, Beacon, Town }
    public record struct Lamp(Vector3 P, float Size, Color C, LampKind Kind);
    public sealed class Chunk { public Vector3 Centre; public Mesh Houses, Trees; }

    // vertex alpha selects the surface in the shader
    const byte Asphalt = 255, Concrete = 204, PaintCode = 153, Dock = 84, Office = 128, Home = 153, Glass = 178, Metal = 204;

    public Mesh Ground, SideRunways, Runway, Paint, Buildings, Planes;
    public readonly List<Chunk> Chunks = new();
    public readonly List<Lamp> Lamps = new();

    readonly Airport ap;
    readonly TerrainField field;
    readonly Layout plan;
    readonly Taxiways tw;
    readonly Random r;
    readonly Quaternion facing;
    readonly double L, W;
    readonly int side;
    MeshBuilder gr = new(), sr = new(), rw = new(), pt = new(), bl = new(), pl = new();
    readonly Dictionary<(int, int), (MeshBuilder h, MeshBuilder t)> cells = new();

    /// <summary>A runway's own axes, placed in the frame of the landing runway.</summary>
    readonly record struct Frame(Airport Ap, double A0, double L0, double Turn)
    {
        public (double a, double l) Main(double a, double l) { double s = Math.Sin(Turn * Deg), c = Math.Cos(Turn * Deg); return (A0 + a * c - l * s, L0 + a * s + l * c); }
        public Vector3 At(double a, double l, double y = 0) { var (ma, ml) = Main(a, l); var (x, z) = Ap.ToWorld(ma, ml); return new((float)x, (float)y, (float)z); }
    }
    readonly Frame main;

    public AirportBuilder(Airport ap, TerrainField field)
    {
        this.ap = ap; this.field = field; plan = field.Plan; r = new Random(ap.Code[0] * 131 + ap.Code[2]);
        L = ap.Length; W = ap.Width; side = plan.Side; tw = new Taxiways(ap); main = new Frame(ap, 0, 0, 0);
        facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(-ap.HeadingDeg * Deg));
        if (ap.Surface == Surface.Carrier) Carrier(); else Field();
        Ground = gr.Upload(); SideRunways = sr.Upload(); Runway = rw.Upload(); Paint = pt.Upload(); Buildings = bl.Upload(); Planes = pl.Upload();
        foreach (var (k, (h, t)) in cells)
            Chunks.Add(new Chunk { Centre = new(k.Item1 * 1000 + 500, 0, k.Item2 * 1000 + 500), Houses = h.Upload(), Trees = t.Upload() });
        gr = sr = rw = pt = bl = pl = null!; cells.Clear();                    // only needed while building
    }

    public void Unload()
    {
        MeshBuilder.Free(ref Ground); MeshBuilder.Free(ref SideRunways); MeshBuilder.Free(ref Runway); MeshBuilder.Free(ref Paint); MeshBuilder.Free(ref Buildings); MeshBuilder.Free(ref Planes);
        foreach (var c in Chunks) { MeshBuilder.Free(ref c.Houses); MeshBuilder.Free(ref c.Trees); }
        Chunks.Clear();
    }

    // ---- small helpers ---------------------------------------------------------------------------------
    static Color Tone(Color c, double k, byte a) => new((byte)Clamp(c.R * k, 0, 255), (byte)Clamp(c.G * k, 0, 255), (byte)Clamp(c.B * k, 0, 255), a);
    static void Flat(MeshBuilder b, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector2 u0, Vector2 u1, Vector2 u2, Vector2 u3)
    {
        var c = b.Paint; var n = Vector3.UnitY;
        b.Vert(p0, n, c, u0); b.Vert(p1, n, c, u1); b.Vert(p2, n, c, u2); b.Vert(p0, n, c, u0); b.Vert(p2, n, c, u2); b.Vert(p3, n, c, u3);
    }
    static void Slab(MeshBuilder b, Frame f, double a0, double a1, double l0, double l1, double y = 0) =>
        Flat(b, f.At(a0, l0, y), f.At(a0, l1, y), f.At(a1, l1, y), f.At(a1, l0, y), new((float)a0, (float)l0), new((float)a0, (float)l1), new((float)a1, (float)l1), new((float)a1, (float)l0));

    /// <summary>A strip of pavement along a line of points in the main frame, with an optional yellow centreline.</summary>
    void Taxi(double width, bool line, params (double a, double l)[] p)
    {
        double run = 0;
        for (int i = 0; i + 1 < p.Length; i++)
        {
            double da = p[i + 1].a - p[i].a, dl = p[i + 1].l - p[i].l, len = Math.Sqrt(da * da + dl * dl); if (len < 0.1) continue;
            double na = -dl / len, nl = da / len, ea = da / len * 6, el = dl / len * 6;
            void Band(MeshBuilder b, double w, double y, double ext)
            {
                double k = ext / 6;
                Vector3 V(double a, double l, double s) => main.At(a + na * s, l + nl * s, y);
                Flat(b, V(p[i].a - ea * k, p[i].l - el * k, -w / 2), V(p[i].a - ea * k, p[i].l - el * k, w / 2), V(p[i + 1].a + ea * k, p[i + 1].l + el * k, w / 2), V(p[i + 1].a + ea * k, p[i + 1].l + el * k, -w / 2),
                    new((float)run, (float)(-w / 2)), new((float)run, (float)(w / 2)), new((float)(run + len), (float)(w / 2)), new((float)(run + len), (float)(-w / 2)));
            }
            gr.Paint = Tone(taxiTone, 0.97 + r.NextDouble() * 0.06, Asphalt); Band(gr, width, 0.01, 6);
            if (line) { pt.Paint = new Color((byte)206, (byte)168, (byte)44, PaintCode); Band(pt, 0.45, 0.05, 0); }
            for (double d = 20; d < len; d += 55)
                foreach (int s in new[] { -1, 1 }) Lamps.Add(new(main.At(p[i].a + da * d / len + na * s * width / 2, p[i].l + dl * d / len + nl * s * width / 2, 0.4), 0.32f, new Color(50, 90, 255, 230), LampKind.Taxi));
            run += len;
        }
    }
    Color taxiTone = new(92, 92, 93, 255);

    /// <summary>Box with metre-scaled wall coordinates. w runs across the runway, d along it (before q).</summary>
    static void Block(MeshBuilder b, Vector3 foot, float w, float h, float d, Quaternion q, Color wall, byte code, Color roof, bool top = true)
    {
        Vector3 P(float x, float y, float z) => foot + Vector3.Transform(new Vector3(x * w / 2, y * h, z * d / 2), q);
        void Wall(Vector3 a, Vector3 c, float len, Vector3 n)
        {
            n = Vector3.Transform(n, q); var col = wall with { A = code }; var up = new Vector3(0, h, 0);
            b.Vert(a, n, col, new(0, 0)); b.Vert(c, n, col, new(len, 0)); b.Vert(c + up, n, col, new(len, h));
            b.Vert(a, n, col, new(0, 0)); b.Vert(c + up, n, col, new(len, h)); b.Vert(a + up, n, col, new(0, h));
        }
        Wall(P(-1, 0, 1), P(1, 0, 1), w, Vector3.UnitZ); Wall(P(1, 0, -1), P(-1, 0, -1), w, -Vector3.UnitZ);
        Wall(P(1, 0, 1), P(1, 0, -1), d, Vector3.UnitX); Wall(P(-1, 0, -1), P(-1, 0, 1), d, -Vector3.UnitX);
        if (!top) return;
        b.Paint = roof with { A = 255 };
        Flat(b, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), default, new(w, 0), new(w, d), new(0, d));
    }

    static void Gable(MeshBuilder b, Vector3 foot, float w, float h, float d, Color wall, Color roof, float rise)
    {
        Block(b, foot, w, h, d, Quaternion.Identity, wall, Home, roof, false);
        bool alongX = w > d; float hw = w / 2, hd = d / 2, o = 0.35f;
        Vector3 V(float x, float y, float z) => foot + new Vector3(x, y, z);
        b.Paint = roof with { A = 255 };
        if (alongX)
        {
            Vector3 r0 = V(-hw - o, h + rise, 0), r1 = V(hw + o, h + rise, 0);
            b.Quad(V(-hw - o, h - o * .5f, hd + o), V(hw + o, h - o * .5f, hd + o), r1, r0); b.Quad(V(hw + o, h - o * .5f, -hd - o), V(-hw - o, h - o * .5f, -hd - o), r0, r1);
            b.Paint = wall with { A = 255 }; b.Tri(V(hw, h, hd), V(hw, h, -hd), V(hw, h + rise, 0)); b.Tri(V(-hw, h, -hd), V(-hw, h, hd), V(-hw, h + rise, 0));
        }
        else
        {
            Vector3 r0 = V(0, h + rise, -hd - o), r1 = V(0, h + rise, hd + o);
            b.Quad(V(hw + o, h - o * .5f, hd + o), V(hw + o, h - o * .5f, -hd - o), r0, r1); b.Quad(V(-hw - o, h - o * .5f, -hd - o), V(-hw - o, h - o * .5f, hd + o), r1, r0);
            b.Paint = wall with { A = 255 }; b.Tri(V(-hw, h, hd), V(hw, h, hd), V(0, h + rise, hd)); b.Tri(V(hw, h, -hd), V(-hw, h, -hd), V(0, h + rise, -hd));
        }
    }

    /// <summary>Hall with a vaulted roof whose axis runs along local Z.</summary>
    static void Vault(MeshBuilder b, Vector3 foot, float w, float h, float d, float rise, Quaternion q, Color wall, byte code, Color roof)
    {
        Block(b, foot, w, h, d, q, wall, code, roof, false);
        const int n = 10; float over = w * 0.04f;
        Vector3 P(int i, float z) { float a = MathF.PI * i / n; return foot + Vector3.Transform(new Vector3(-MathF.Cos(a) * (w / 2 + over), h + MathF.Sin(a) * rise, z * (d / 2 + over)), q); }
        Vector3 N(int i) { float a = MathF.PI * i / n; return Vector3.Transform(Vector3.Normalize(new Vector3(-MathF.Cos(a) * rise, MathF.Sin(a) * w / 2 + 0.01f, 0)), q); }
        var c = roof with { A = 255 };
        for (int i = 0; i < n; i++)
        {
            b.Vert(P(i, -1), N(i), c); b.Vert(P(i, 1), N(i), c); b.Vert(P(i + 1, 1), N(i + 1), c);
            b.Vert(P(i, -1), N(i), c); b.Vert(P(i + 1, 1), N(i + 1), c); b.Vert(P(i + 1, -1), N(i + 1), c);
            b.Paint = wall with { A = 255 };
            foreach (float z in new[] { -1f, 1f }) b.Tri(foot + Vector3.Transform(new Vector3(0, h, z * d / 2), q), P(i, z), P(i + 1, z));
        }
    }

    // ---- airfield ----------------------------------------------------------------------------------------
    bool ice;
    void Field()
    {
        ice = ap.Surface == Surface.Icy;
        taxiTone = ice ? new(150, 158, 166, 255) : plan.Biome == Biome.Desert ? new(132, 126, 114, 255) : new(92, 92, 93, 255);
        foreach (var s in plan.Strips) RunwayStrip(sr, new Frame(ap, s.Along, s.Lateral, s.Turn), s.Length, s.Width, s.Near, s.Far, false);
        RunwayStrip(rw, main, L, W, ap.Runway, $"{(ap.RunwayNumber + 17) % 36 + 1:00}", true);

        double face = plan.TermFace, mid = tw.Mid, half = tw.Half, apronFrom;
        if (plan.Taxiway)
        {
            // taxiways outside the closest parallel runway on the terminal side, plus one squeezed between the pair
            double inner = tw.Inner, t1 = tw.Main, t2 = tw.Second;
            if (inner > 0) Taxi(23, true, (0, side * inner / 2), (L, side * inner / 2));
            Taxi(23, true, (10, side * t1), (L - 10, side * t1));
            if (t2 > 0) Taxi(23, true, (L * 0.12, side * t2), (L * 0.9, side * t2));
            foreach (double a in tw.SquareExits) { Taxi(26, true, (a, side * W * 0.4), (a, side * t1)); HoldLine(a); }
            foreach (double a in tw.FastExits) Taxi(24, true, tw.FastExit(a));
            apronFrom = tw.ApronFrom;
            double End(double a) => tw.Gates.Contains(a) ? tw.GateFace - Taxiways.NoseGap : apronFrom + 60;
            foreach (double a in tw.Links)
            {
                Taxi(24, true, (a, side * t1), (a, side * (apronFrom + 10)));
                foreach (int s in new[] { -1, 1 }) Fillet(a, side * t1, s, side);
                pt.Paint = new Color((byte)206, (byte)168, (byte)44, PaintCode); Slab(pt, main, a - 0.25, a + 0.25, Math.Min(side * apronFrom, side * End(a)), Math.Max(side * apronFrom, side * End(a)), 0.06);
                if (tw.Gates.Contains(a)) Slab(pt, main, a - 3, a + 3, side * End(a) - 0.25, side * End(a) + 0.25, 0.06);
            }
            foreach (double a in tw.SquareExits) foreach (int s in new[] { -1, 1 }) if (a + s * 60 > 0 && a + s * 60 < L) { Fillet(a, side * t1, s, -side); Fillet(a, side * W * 0.45, s, side); }
            Signs();
            foreach (var s in plan.Strips.Where(s => Math.Abs(s.Turn) < 10 && Math.Abs(s.Lateral) > 900))
            {   // the far runway has its own taxiway, towards us
                double l = s.Lateral - Math.Sign(s.Lateral) * 180;
                Taxi(23, true, (s.Along + 10, l), (s.Along + s.Length - 10, l));
                foreach (double k in new[] { 0.01, 0.35, 0.6, 0.99 }) Taxi(24, true, (s.Along + s.Length * k, l), (s.Along + s.Length * k, s.Lateral - Math.Sign(s.Lateral) * 15));
                if (s.Lateral * side > 0) foreach (double k in new[] { -0.5, 0.5 }) Taxi(23, true, (mid + half * k, side * (face + 230)), (mid + half * k, l));
            }
        }
        else
        {
            apronFrom = W / 2 + 28;
            foreach (double k in new[] { -0.75, 0.75 }) { double a = Clamp(mid + half * k, 14, L - 14); Taxi(ap.Length < 700 ? 14 : 22, true, (a, side * W * 0.4), (a, side * (apronFrom + 8))); }
        }
        bool tiny = L < 700;
        gr.Paint = Tone(ice ? new(160, 168, 176, 255) : new(148, 146, 140, 255), 1, Concrete);
        double depth = plan.Style is Terminal.Small or Terminal.Linear ? 14 : 214, a0 = Math.Max(4, mid - half - 70), a1 = Math.Min(L - 4, mid + half + 70);
        Slab(gr, main, a0, a1, Math.Min(side * apronFrom, side * (face + depth)), Math.Max(side * apronFrom, side * (face + depth)), 0.02);
        for (double a = a0; a <= a1; a += 90) { Lamps.Add(new(main.At(a, side * (face - 4), 22), 1.5f, new Color(255, 214, 160, 235), LampKind.Flood)); if (!tiny) Rod(main.At(a, side * (face - 4)), main.At(a, side * (face - 4), 22), 0.22f, new Color(150, 154, 158, 255)); }

        TerminalArea(mid, half, face, tiny);
        Extras(mid, half, face, tiny);
        Countryside();
    }

    /// <summary>Paved inside corner, so wide turns stay on the pavement.</summary>
    void Fillet(double a, double l, int da, int dl)
    {
        gr.Paint = Tone(taxiTone, 1, Asphalt); const double R = 48; Vector3 c = main.At(a, l, 0.012);
        for (int k = 0; k < 8; k++)
        {
            (double x, double y) P(int i) { double t = i / 8.0; return (R * (1 - t) * (1 - t), R * t * t); }
            var (x0, y0) = P(k); var (x1, y1) = P(k + 1);
            Vector3 p0 = main.At(a + da * x0, l + dl * y0, 0.012), p1 = main.At(a + da * x1, l + dl * y1, 0.012);
            Flat(gr, c, p0, p1, p1, new((float)a, (float)l), new((float)(a + da * x0), (float)(l + dl * y0)), new((float)(a + da * x1), (float)(l + dl * y1)), new((float)(a + da * x1), (float)(l + dl * y1)));
        }
    }

    /// <summary>Red runway boards at the holding points and yellow boards along the taxiway.</summary>
    void Signs()
    {
        void Board(double a, double l, Color c)
        {
            bl.Paint = c; bl.Box(main.At(a, l, 0.9), new Vector3(3.4f, 1.3f, 0.3f), facing); bl.Paint = new Color(40, 42, 46, 255);
            foreach (int s in new[] { -1, 1 }) bl.Box(main.At(a, l + s * 1.2, 0.15), new Vector3(0.12f, 0.3f, 0.12f), facing);
            Lamps.Add(new(main.At(a, l, 0.9), 0.5f, c with { A = 200 }, LampKind.Taxi));
        }
        foreach (double a in tw.SquareExits) foreach (int s in new[] { -1, 1 }) Board(a + s * 19, side * (tw.HoldLat + 2), new Color(196, 30, 34, 255));
        foreach (double a in tw.Links) Board(a + 19, side * (tw.Main + 20), new Color(236, 190, 40, 255));
    }

    void HoldLine(double a)
    {
        pt.Paint = new Color((byte)206, (byte)168, (byte)44, PaintCode);
        double l = side * (W / 2 + 60);
        for (int k = 0; k < 2; k++) Slab(pt, main, a - 11, a + 11, l + side * k * 1.2, l + side * k * 1.2 + 0.5, 0.05);
        for (int k = 0; k < 6; k++) Slab(pt, main, a - 11 + k * 4, a - 9 + k * 4, l + side * 3, l + side * 3 + 0.5, 0.05);
    }

    void RunwayStrip(MeshBuilder b, Frame f, double len, double w, string near, string far, bool primary)
    {
        double y = primary ? 0.03 : 0.02;
        int tone = 64 + r.Next(-5, 9);
        var basis = ice ? new Color(150, 162, 172, 255) : plan.Biome is Biome.Desert or Biome.Dry && tone > 66 ? new Color(118, 114, 106, 255) : new Color(tone, tone + 1, tone + 4, 255);
        gr.Paint = Tone(ice ? new(190, 198, 206, 255) : new(98, 97, 92, 255), 1, Asphalt);
        Slab(gr, f, -60, len + 60, -w / 2 - 7.5, w / 2 + 7.5);
        double aim = Math.Min(primary ? ap.Aim : 300, len * 0.13);
        // rubber laid down by landing aircraft, strongest just past each aiming point
        double Rubber(double a, double l)
        {
            double wheel = Math.Exp(-Math.Pow((Math.Abs(l) - 4.6) / 2.6, 2)) + 0.35 * Math.Exp(-l * l / 6), s = Math.Max(300, aim) * 0.85;
            return ice ? 0 : wheel * (0.62 * Math.Exp(-Math.Pow((a - aim - 110) / s, 2)) + 0.34 * Math.Exp(-Math.Pow((len - a - aim - 110) / s, 2)) + 0.10);
        }
        double[] across = { -w / 2, -9.5, -6.5, -4.6, -2.4, 0, 2.4, 4.6, 6.5, 9.5, w / 2 };
        Color At(double a, double l) => Tone(basis, 1 - Math.Min(0.62, Rubber(a, l)), Asphalt);
        for (double a = 0; a < len - 0.1;)
        {
            double step = Math.Min(Math.Min(a, len - a) < 1100 ? 40 : 120, len - a), e = a + step;
            for (int i = 0; i + 1 < across.Length; i++)
            {
                double l0 = across[i], l1 = across[i + 1]; if (Skip(f, a + step / 2, 0, primary)) continue;
                Vector3 n = Vector3.UnitY;
                b.Vert(f.At(a, l0, y), n, At(a, l0), new((float)a, (float)l0)); b.Vert(f.At(a, l1, y), n, At(a, l1), new((float)a, (float)l1)); b.Vert(f.At(e, l1, y), n, At(e, l1), new((float)e, (float)l1));
                b.Vert(f.At(a, l0, y), n, At(a, l0), new((float)a, (float)l0)); b.Vert(f.At(e, l1, y), n, At(e, l1), new((float)e, (float)l1)); b.Vert(f.At(e, l0, y), n, At(e, l0), new((float)e, (float)l0));
            }
            a = e;
        }

        pt.Paint = ice ? new Color((byte)44, (byte)52, (byte)62, PaintCode) : new Color((byte)236, (byte)237, (byte)233, PaintCode);
        void Mark(double a0, double a1, double l0, double l1) { if (!Skip(f, (a0 + a1) / 2, (l0 + l1) / 2, primary)) Slab(pt, f, a0, a1, l0, l1, 0.06); }
        double edge = w / 2 - 1.2;
        for (double a = 0; a < len; a += 60) foreach (int s in new[] { -1, 1 }) Mark(a, Math.Min(len, a + 60), s * edge - 0.45, s * edge + 0.45);
        for (double a = 110; a < len - 130; a += 50) Mark(a, a + 30, -0.45, 0.45);
        foreach (bool end in new[] { false, true })
        {
            double T(double a) => end ? len - a : a;
            void Bar(double a0, double a1, double l0, double l1) => Mark(Math.Min(T(a0), T(a1)), Math.Max(T(a0), T(a1)), end ? -l1 : l0, end ? -l0 : l1);
            int bars = (int)(w / 7.5);
            for (int i = 0; i < bars; i++) foreach (int s in new[] { -1, 1 }) { double l = s * (3.1 + i * 3.4); Bar(6, 36, l - 0.9, l + 0.9); }
            string id = end ? far : near; bool letter = id.Length > 2;
            if (letter) Glyph(id[2], 44, 0);
            Glyph(id[0], letter ? 72 : 46, -4.3); Glyph(id[1], letter ? 72 : 46, 4.3);
            if (len > 1200) foreach (int s in new[] { -1, 1 }) Bar(aim, aim + 50, s > 0 ? 7 : -14, s > 0 ? 14 : -7);
            for (int k = 1; k <= 3 && len > 1800; k++)
                foreach (int s in new[] { -1, 1 }) for (int i = 0; i <= 3 - k; i++) if (Math.Abs(k * 150 - aim) > 60) { double l = s * (8 + i * 3.2); Bar(k * 150, k * 150 + 22, l - 0.9, l + 0.9); }

            void Glyph(char c, double at, double lc)
            {
                if (!Strokes.TryGetValue(c, out var lines)) return;
                const double h = 18, gw = 5.6, t = 0.85;
                foreach (var line in lines)
                    for (int i = 0; i + 3 < line.Length; i += 2)
                    {
                        double x0 = (line[i] - 0.5) * gw, y0 = line[i + 1] * h, x1 = (line[i + 2] - 0.5) * gw, y1 = line[i + 3] * h, d = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                        double ux = (x1 - x0) / d * 0.5, uy = (y1 - y0) / d * 0.5, px = -(y1 - y0) / d * t, py = (x1 - x0) / d * t;
                        Vector3 P(double x, double yy) => f.At(T(at + yy), (end ? -1 : 1) * (lc + x), 0.06);
                        Vector2 U(double x, double yy) => new((float)(at + yy), (float)(lc + x));
                        Flat(pt, P(x0 - ux + px, y0 - uy + py), P(x0 - ux - px, y0 - uy - py), P(x1 + ux - px, y1 + uy - py), P(x1 + ux + px, y1 + uy + py), U(x0 + px, y0 + py), U(x0 - px, y0 - py), U(x1 - px, y1 - py), U(x1 + px, y1 + py));
                    }
            }
        }
        if (!primary)
            for (double a = 0; a <= len; a += 60) foreach (int s in new[] { -1, 1 }) Lamps.Add(new(f.At(a, s * (w / 2 + 1), 0.5), 0.4f, new Color(255, 244, 220, 150), LampKind.Taxi));
    }

    /// <summary>Side runways stop their paint and surface where they cross ours.</summary>
    bool Skip(Frame f, double a, double l, bool primary)
    {
        if (primary) return false;
        var (ma, ml) = f.Main(a, l);
        return ma > -10 && ma < L + 10 && Math.Abs(ml) < W / 2 + 6;
    }

    static double[] Arc(double cx, double cy, double rx, double ry, double from, double to, int n = 9)
    {
        var p = new double[(n + 1) * 2];
        for (int i = 0; i <= n; i++) { double a = (from + (to - from) * i / n) * Deg; p[i * 2] = cx + Math.Cos(a) * rx; p[i * 2 + 1] = cy + Math.Sin(a) * ry; }
        return p;
    }
    static readonly Dictionary<char, double[][]> Strokes = new()
    {
        ['0'] = new[] { Arc(.5, .5, .42, .46, 0, 360, 16) }, ['1'] = new[] { new[] { .28, .78, .55, .96, .55, .04 } },
        ['2'] = new[] { Arc(.5, .72, .40, .24, 160, -30, 7), new[] { .85, .60, .10, .04, .92, .04 } }, ['3'] = new[] { Arc(.46, .74, .40, .22, 150, -80, 7), Arc(.46, .28, .44, .25, 85, -150, 8) },
        ['4'] = new[] { new[] { .70, .04, .70, .96, .08, .32, .95, .32 } }, ['5'] = new[] { new[] { .86, .96, .20, .96, .14, .54 }, Arc(.46, .32, .42, .28, 125, -150, 9) },
        ['6'] = new[] { Arc(.5, .30, .40, .26, 0, 360, 14), new[] { .12, .36, .30, .72, .70, .96 } }, ['7'] = new[] { new[] { .10, .96, .90, .96, .40, .04 } },
        ['8'] = new[] { Arc(.5, .74, .36, .22, 0, 360, 12), Arc(.5, .27, .42, .24, 0, 360, 12) }, ['9'] = new[] { Arc(.5, .70, .40, .26, 0, 360, 14), new[] { .88, .64, .70, .28, .30, .04 } },
        ['L'] = new[] { new[] { .15, .96, .15, .04, .90, .04 } }, ['R'] = new[] { new[] { .15, .04, .15, .96, .55, .96 }, Arc(.55, .74, .32, .22, 90, -90, 6), new[] { .55, .52, .15, .52 }, new[] { .50, .52, .90, .04 } },
        ['C'] = new[] { Arc(.55, .5, .42, .46, 50, 310, 12) },
    };

    // ---- terminals -----------------------------------------------------------------------------------------
    static readonly Color White = new(214, 218, 220, 255), Roof = new(168, 174, 178, 255), Slate = new(112, 120, 126, 255);
    static readonly Color[] Liveries = { new(30, 74, 132, 255), new(150, 44, 52, 255), new(18, 104, 96, 255), new(214, 132, 34, 255), new(86, 62, 128, 255), new(52, 56, 64, 255), new(60, 130, 70, 255), new(28, 126, 176, 255) };

    Vector3 Pt(double a, double p, double y = 0) => main.At(a, side * p, y);
    /// <summary>Hall in terminal axes: a along the runway, p metres out from our centreline.</summary>
    void Hall(double a0, double a1, double p0, double p1, float h, float rise, byte code = Glass) =>
        Vault(bl, Pt((a0 + a1) / 2, (p0 + p1) / 2), (float)(p1 - p0), h, (float)(a1 - a0), rise, facing, White, code, Roof);

    void Rod(Vector3 a, Vector3 b, float rad, Color c) { bl.Paint = c; bl.Rod(a, b, rad, 5); }

    /// <summary>Too close to a gate the player uses for another aircraft.</summary>
    bool Ours(double a) => Taxiways.At(ap) && tw.Gates.Any(g => Math.Abs(a - g) < 78);

    void Gate(double a, double p, double dirA, double dirP, double room, double fill = 0.8, float lift = 4.6f)
    {
        if (a < 20 || a > L - 20 || (dirP > 0.5 && Ours(a))) return;
        // lead-in line, bridge and usually an aircraft, nose towards (dirA, dirP)
        pt.Paint = new Color((byte)206, (byte)168, (byte)44, PaintCode);
        double na = -dirP, np = dirA;
        Flat(pt, Pt(a - na * .3, p - np * .3, 0.06), Pt(a + na * .3, p + np * .3, 0.06), Pt(a + na * .3 - dirA * room, p + np * .3 - dirP * room, 0.06), Pt(a - na * .3 - dirA * room, p - np * .3 - dirP * room, 0.06), new(0, 0), new(1, 0), new(1, 50), new(0, 50));
        double len = room > 68 ? (r.NextDouble() < 0.55 ? 60 + r.NextDouble() * 8 : 40) : Math.Min(room - 6, 38 + r.NextDouble() * 5);
        bool present = r.NextDouble() < fill;
        if (lift > 0)
        {
            var from = Pt(a + dirA * 6 + na * 9, p + dirP * 6 + np * 9, lift); var to = Pt(a - dirA * (len * 0.11 + 2) + na * (present ? 3.6 : 9), p - dirP * (len * 0.11 + 2) + np * (present ? 3.6 : 9), lift);
            var d = to - from; var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(d.X, d.Z));
            bl.Paint = new Color(186, 190, 194, 255); bl.Box((from + to) / 2, new Vector3(2.8f, 2.9f, d.Length()), q);
            Rod(to with { Y = 0 }, to, 0.5f, new Color(90, 94, 98, 255));
        }
        if (present) Plane(Pt(a - dirA * (len / 2 + 4), p - dirP * (len / 2 + 4)), Pt(a, p) - Pt(a - dirA, p - dirP), (float)len);
        if (r.NextDouble() < 0.7)
            for (int k = 0; k < 3; k++)
            {
                var v = Pt(a - dirA * (12 + r.NextDouble() * len * 0.5) + na * (10 + r.NextDouble() * 6) * (k % 2 * 2 - 1), p - dirP * (12 + r.NextDouble() * len * 0.5) + np * (10 + r.NextDouble() * 6) * (k % 2 * 2 - 1));
                Block(bl, v, 2.2f, 1.6f + r.NextSingle() * 1.4f, 4.5f + r.NextSingle() * 3, Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.NextSingle() * 3), k == 0 ? new(220, 186, 60, 255) : new(222, 224, 226, 255), 255, new(200, 200, 198, 255));
            }
    }

    void TerminalArea(double mid, double half, double face, bool tiny)
    {
        switch (plan.Style)
        {
            case Terminal.Small:
                double w = tiny ? 14 : 38, d = tiny ? 8 : 20;
                Hall(mid - w, mid + w, face, face + d, tiny ? 4 : 9, tiny ? 1.2f : 3f, tiny ? Home : Glass);
                if (Taxiways.At(ap))
                    foreach (double g in tw.Gates) { Hall(g - 18, g + 18, face, face + 14, 6, 2); Block(bl, Pt((g + mid) / 2, face + 7), 5, 4.4f, (float)Math.Abs(g - mid), facing, White, Office, Slate); }      // our gates have their own lounge
                for (int i = 0; i < plan.Gates; i++)
                {
                    double a = mid + (i - (plan.Gates - 1) / 2.0) * (tiny ? 24 : 50), len = tiny ? 15 : Math.Min(face - W / 2 - 50, 38);
                    if (len < 12 || a < 15 || a > L - 15 || Ours(a)) continue;
                    Plane(Pt(a, face - 14 - len / 2), Pt(a + 0.4, face) - Pt(a, face - 1), (float)len, tiny);
                }
                break;
            case Terminal.Linear:
                Hall(mid - half, mid + half, face, face + 46, 15, 6);
                Block(bl, Pt(mid, face + 62), 30, 11, (float)half * 1.3f, facing, White, Office, Slate);
                int n = Math.Max(1, (int)(2 * half / 68));
                for (int i = 0; i < n; i++) Gate(mid - half + (i + 0.5) * 2 * half / n, face - 5, 0, 1, face - W / 2 > 200 ? 74 : 52);
                break;
            case Terminal.Piers:
                Hall(mid - half, mid + half, face + 150, face + 206, 20, 8);
                int piers = tw.Halls;
                for (int i = 0; i < piers; i++)
                {
                    double a = mid - half + (i + 0.5) * 2 * half / piers;
                    Vault(bl, Pt(a, face + 78), 144, 9, 26, 0.1f, facing, White, Glass, Roof);
                    Vault(bl, Pt(a, face + 78, 9), 26, 0.2f, 144, 4, facing * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), White, 255, Roof);
                    Gate(a, face, 0, 1, 74);
                    foreach (int s in new[] { -1, 1 }) foreach (double p in new[] { 38, 104 }) Gate(a + s * 18, face + p, -s, 0, Math.Min(74, half / piers - 24));
                }
                break;
            case Terminal.Satellites:
                Hall(mid - half, mid + half, face + 150, face + 206, 24, 10);
                foreach (int s in new[] { -1, 1 })
                {
                    double c = mid + s * half * 0.52, h = half * 0.42; int g = Math.Max(2, (int)(2 * h / 64));
                    Hall(c - h, c + h, face + 26, face + 58, 13, 5);
                    for (int i = 0; i < g; i++) { Gate(c - h + (i + 0.5) * 2 * h / g, face + 21, 0, 1, 74); Gate(c - h + (i + 0.5) * 2 * h / g, face + 63, 0, -1, 52); }
                }
                break;
            case Terminal.Crescent:
                int rings = tw.Halls;
                for (int k = 0; k < rings; k++)
                {
                    double c = mid - half + (k + 0.5) * 2 * half / rings, rad = Math.Min(125, half / rings - 92); const int seg = 9;
                    for (int i = 0; i < seg; i++)
                    {
                        double t = Math.PI * (i + 0.5) / seg, da = Math.Cos(t), dp = -Math.Sin(t);
                        var outward = Pt(c + da, 1000 + dp) - Pt(c, 1000);
                        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(outward.X, outward.Z) - MathF.PI / 2);
                        Vault(bl, Pt(c + da * rad, face + rad + 12 + dp * rad), 26, 13, (float)(Math.PI * rad / seg) + 9, 5, q, White, Glass, Roof);
                        if (i % 1 == 0) Gate(c + da * (rad + 16), face + rad + 12 + dp * (rad + 16), -da, -dp, 72, 0.75);
                    }
                    Block(bl, Pt(c, face + rad + 30), 34, 17, (float)rad * 0.9f, facing, White, Office, Slate);
                }
                break;
        }
    }

    void Extras(double mid, double half, double face, bool tiny)
    {
        double end = mid + half + 120 < L ? mid + half + 90 : mid - half - 90;
        Tower(Pt(end, face + (tiny ? 12 : 60)), (float)plan.TowerH);
        if (!tiny)
        {
            int stands = 0;                                                               // maintenance hangars and cargo sheds before the terminal
            for (double a = mid - half - 150; a > 60 && stands < 5; a -= 104, stands++)
            {
                Vault(bl, Pt(a, face + 52), 78, stands % 2 == 0 ? 17 : 11, 88, stands % 2 == 0 ? 9 : 2, facing, new Color(176, 184, 190, 255), Metal, Slate);
                if (r.NextDouble() < 0.6) Plane(Pt(a, face - 34), Pt(a + 0.3, face) - Pt(a, face - 1), 40);
            }
            if (stands > 0) { gr.Paint = Tone(new(140, 138, 132, 255), 1, Concrete); double x0 = Math.Max(10, mid - half - 150 - stands * 104 + 40), x1 = mid - half - 60, p0 = face - 72, p1 = face + 14; Slab(gr, main, x0, x1, Math.Min(side * p0, side * p1), Math.Max(side * p0, side * p1), 0.015); }
            for (int i = 0; i < 6; i++)                                                    // fuel farm
            {
                bl.Xf = Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(Pt(Clamp(end + 130, 20, L + 200) + i % 3 * 34, face + 70 + i / 3 * 34));
                bl.Paint = new Color(222, 224, 222, 255); bl.Lathe(Vector3.Zero, new[] { (0f, 13f), (12f, 13f), (14f, 0.2f) }, 18); bl.Xf = null;
            }
            // car park behind the terminal
            double back = face + (plan.Style is Terminal.Linear ? 84 : plan.Style == Terminal.Small ? 30 : 216);
            gr.Paint = Tone(new(78, 79, 82, 255), 1, Asphalt); double cw = Math.Min(half, 180);
            Slab(gr, main, mid - cw, mid + cw, Math.Min(side * back, side * (back + 62)), Math.Max(side * back, side * (back + 62)), 0.02);
            for (int row = 0; row < 6; row++)
                for (double a = mid - cw + 6; a < mid + cw - 6; a += 3.1)
                {
                    if (r.NextDouble() > 0.62) continue;
                    int g = r.Next(3); var c = g == 0 ? new Color(206, 208, 210, 255) : g == 1 ? new Color(60, 64, 70, 255) : new Color(r.Next(40, 190), r.Next(40, 120), r.Next(40, 160), 255);
                    Block(bl, Pt(a, back + 6 + row * 10), 4.4f, 1.0f, 1.9f, facing, c, 255, c); Block(bl, Pt(a, back + 6.2 + row * 10, 1.0), 2.3f, 0.6f, 1.6f, facing, new(40, 46, 54, 255), 255, c);
                }
        }
        var orange = new Color(214, 92, 34, 255); var pale = new Color(230, 230, 226, 255);
        for (int i = 0; i < 4; i++) { bl.Paint = orange; bl.Box(main.At(ap.Aim, -W / 2 - 15 - i * 9, 0.5), new Vector3(1.6f, 1, 1.2f), facing); }      // PAPI
        if (L > 1200)
        {
            for (int i = -9; i <= 9; i++) if (field.Height(X(main.At(L + 190, i * 2.4)), Z(main.At(L + 190, i * 2.4))) > 0.5) Rod(main.At(L + 190, i * 2.4), main.At(L + 190, i * 2.4, 2.6), 0.12f, orange);
            var gs = main.At(ap.Aim, -side * 122); Block(bl, gs, 3, 2.6f, 4, facing, pale, 255, Slate);                                           // glide-slope mast
            for (int k = 0; k < 6; k++) Rod(gs + new Vector3(2.4f, k * 2.4f, 0), gs + new Vector3(2.4f, k * 2.4f + 2.4f, 0), 0.22f, k % 2 == 0 ? orange : pale);
        }
        foreach (double a in new[] { Math.Min(250, L * 0.2), L - Math.Min(250, L * 0.2) })                                                       // windsocks, blown downwind
        {
            var p = main.At(a, -side * (W / 2 + 42)); Rod(p, p + new Vector3(0, 6, 0), 0.09f, pale);
            double from = Math.Atan2(ap.Weather.CrosswindFromRight, ap.Weather.Headwind) + Math.PI; var d = main.At(Math.Cos(from), Math.Sin(from));
            for (int k = 0; k < 5; k++) Rod(p + new Vector3(0, 6 - k * 0.12f, 0) + d * k * 0.8f, p + new Vector3(0, 5.88f - k * 0.12f, 0) + d * (k + 1) * 0.8f, 0.42f - k * 0.05f, k % 2 == 0 ? orange : pale);
        }
        if (ap.Surface != Surface.ShortStrip)
            for (int d = 60; d <= 780; d += 60)                                                                                                 // approach light gantries, on piles over water
            {
                var p = main.At(-d, 0); double g = field.Height(p.X, p.Z) - ap.Elev; float foot = (float)Math.Max(g, -ap.Elev);
                foreach (int s in new[] { -1, 1 }) Rod(main.At(-d, s * 2.6, foot), main.At(-d, s * 2.6, 1.1), g < -2 ? 0.35f : 0.1f, new Color(150, 152, 150, 255));
                Rod(main.At(-d, -3.4, 1.1), main.At(-d, 3.4, 1.1), 0.12f, new Color(196, 160, 60, 255));
            }
        if (plan.Docks)
        {
            gr.Paint = new Color((byte)20, (byte)40, (byte)46, Dock);
            Slab(gr, main, -150, L + 120, -side * (W / 2 + 26) - 45, -side * (W / 2 + 26) + 45, 0.0);
            Slab(gr, main, -150, L + 120, side * (face + 130) - 40, side * (face + 130) + 40, 0.0);
        }
        if (plan.RoadCrossing)
        {
            double a = L * 0.74; Taxi(15, false, (a, -420), (a, 420));
            pt.Paint = new Color((byte)236, (byte)237, (byte)233, PaintCode);
            for (double l = -400; l < 400; l += 9) if (Math.Abs(l) > W / 2 + 4) Slab(pt, main, a - 0.12, a + 0.12, l, l + 4, 0.05);
            foreach (int s in new[] { -1, 1 }) for (int k = 0; k < 12; k++) Block(bl, main.At(a + (k % 2 == 0 ? 3 : -3), s * (W / 2 + 60 + k * 7)), 4.4f, 1.4f, 1.9f, facing, k % 3 == 0 ? new(150, 40, 40, 255) : new(200, 204, 208, 255), 255, new(70, 74, 80, 255));
        }
    }
    static double X(Vector3 v) => v.X; static double Z(Vector3 v) => v.Z;

    void Tower(Vector3 foot, float h)
    {
        float k = Math.Clamp(h / 60, 0.35f, 1.3f);
        bl.Xf = Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(foot);        // lathe axis upright
        bl.Paint = new Color(204, 206, 204, 255); bl.Lathe(Vector3.Zero, new[] { (0f, 7.5f * k), (h * 0.12f, 5.2f * k), (h * 0.78f, 4.4f * k), (h * 0.84f, 8.6f * k), (h * 0.87f, 8.8f * k) }, 16);
        bl.Paint = new Color(30, 44, 54, 255); bl.Lathe(Vector3.Zero, new[] { (h * 0.87f, 7.4f * k), (h * 0.95f, 9.0f * k) }, 16);
        bl.Paint = new Color(188, 190, 190, 255); bl.Lathe(Vector3.Zero, new[] { (h * 0.95f, 9.6f * k), (h * 0.975f, 9.4f * k), (h * 0.985f, 0.1f) }, 16); bl.Xf = null;
        Rod(foot + new Vector3(0, h * 0.98f, 0), foot + new Vector3(0, h * 1.12f, 0), 0.2f * k, new Color(200, 60, 40, 255));
        Lamps.Add(new(foot + new Vector3(0, h * 1.12f, 0), 1.4f, new Color(255, 50, 40, 255), LampKind.Beacon));
        Block(bl, foot + new Vector3(0, 0, 0), 26 * k, 7 * k, 20 * k, facing, White, Office, Slate);
    }

    /// <summary>Simplified parked airliner or, when small, a light turboprop.</summary>
    void Plane(Vector3 at, Vector3 nose, float len, bool prop = false)
    {
        var accent = Liveries[r.Next(Liveries.Length)];
        pl.Xf = Matrix4x4.CreateRotationY(MathF.Atan2(-nose.X, -nose.Z)) * Matrix4x4.CreateTranslation(at);
        float rad = prop ? len * 0.065f : len * 0.046f + 0.2f, y = prop ? rad + 0.9f : rad + len * 0.034f + 0.6f, h = len / 2, span = prop ? len * 1.15f : len * 0.93f;
        pl.Paint = new Color(238, 240, 242, 255);
        pl.Lathe(new(0, y, 0), new[] { (-h, 0.05f), (-h + rad * 0.5f, rad * 0.55f), (-h + rad * 1.4f, rad * 0.88f), (-h + rad * 2.6f, rad), (h * 0.42f, rad) }, 14);
        pl.Paint = accent; pl.Lathe(new(0, y + rad * 0.10f, 0), new[] { (h * 0.42f, rad * 0.98f), (h * 0.72f, rad * 0.66f), (h, rad * 0.12f) }, 14);
        pl.Paint = new Color(26, 32, 40, 255); pl.Box(new(0, y + rad * 0.42f, -h + rad * 1.25f), new(rad * 1.42f, rad * 0.34f, rad * 0.7f));
        foreach (int s in new[] { -1, 1 }) pl.Box(new(s * rad * 0.985f, y + rad * 0.2f, -h * 0.12f), new(0.05f, rad * 0.14f, len * 0.56f));
        void Foil(Vector3 a, Vector3 b, float ca, float cb, float t, bool fin)
        {
            var off = fin ? new Vector3(t, 0, 0) : new Vector3(0, t, 0);
            Vector3 a1 = a + new Vector3(0, 0, ca), b1 = b + new Vector3(0, 0, cb);
            pl.Quad(a + off, b + off * .4f, b1, a1); pl.Quad(a - off, a1, b1, b - off * .4f); pl.Quad(a + off, a - off, b - off * .4f, b + off * .4f);
        }
        float wy = prop ? y + rad : y - rad * 0.55f, sweep = prop ? 0 : span * 0.24f;
        pl.Paint = new Color(178, 184, 190, 255);
        foreach (int s in new[] { -1, 1 })
        {
            Foil(new(s * rad * 0.6f, wy, -len * 0.10f), new(s * span / 2, wy + span * 0.035f, -len * 0.10f + sweep), prop ? len * 0.14f : len * 0.20f, len * 0.05f, len * 0.008f, false);
            Foil(new(s * 0.2f, y + rad * 0.5f, h - len * 0.13f), new(s * span * 0.19f, y + rad * 0.7f, h - len * 0.05f), len * 0.09f, len * 0.035f, len * 0.004f, false);
            float ex = span * 0.165f, ez = prop ? -len * 0.18f : -len * 0.10f + sweep * 0.33f - len * 0.05f, er = prop ? rad * 0.42f : rad * 0.58f;
            pl.Lathe(new(s * ex, prop ? wy - er * 0.4f : wy - er * 0.9f, ez), new[] { (0f, er * 0.9f), (er * 0.6f, er), (er * 2.4f, er * 0.95f), (er * 3.6f, er * 0.55f) }, 12);
            pl.Paint = new Color(34, 36, 40, 255); pl.Lathe(new(s * ex, prop ? wy - er * 0.4f : wy - er * 0.9f, ez), new[] { (0.12f, er * 0.88f), (0.3f, 0.02f) }, 12);
            pl.Rod(new(s * rad * 1.1f, 0, len * 0.05f), new(s * rad * 1.1f, y - rad * .6f, len * 0.05f), len * 0.012f); pl.Paint = new Color(178, 184, 190, 255);
        }
        pl.Paint = new Color(34, 36, 40, 255); pl.Rod(new(0, 0, -h + rad * 3), new(0, y - rad * .8f, -h + rad * 3), len * 0.009f);
        pl.Paint = accent; Foil(new(0, y + rad * 0.6f, h - len * 0.19f), new(0, y + rad + len * 0.155f, h - len * 0.045f), len * 0.16f, len * 0.06f, len * 0.005f, true);
        pl.Xf = null;
    }

    // ---- towns, woods and hedgerows -----------------------------------------------------------------------------
    (MeshBuilder h, MeshBuilder t) Cell(Vector3 p)
    {
        var k = ((int)MathF.Floor(p.X / 1000), (int)MathF.Floor(p.Z / 1000));
        if (!cells.TryGetValue(k, out var c)) cells[k] = c = (new(), new());
        return c;
    }

    static readonly Color[] Tiles = { new(146, 78, 58, 255), new(124, 66, 52, 255), new(98, 92, 88, 255), new(82, 84, 90, 255), new(160, 104, 74, 255) };
    static readonly Color[] Walls = { new(214, 204, 186, 255), new(196, 184, 166, 255), new(224, 220, 212, 255), new(176, 126, 98, 255), new(206, 190, 160, 255) };

    void Tree(Vector3 p, float s, int kind, Color c)
    {
        var b = Cell(p).t; float turn = r.NextSingle() * 3, w = kind == 2 ? s * 0.42f : s * 0.52f;
        var col = c with { A = kind == 1 ? (byte)255 : kind == 2 ? (byte)178 : (byte)102 };
        int blades = Gfx.Quality == 0 ? 2 : 3;
        for (int k = 0; k < blades; k++)
        {
            float a = turn + k * MathF.PI / blades; var d = new Vector3(MathF.Cos(a) * w, 0, MathF.Sin(a) * w); var n = new Vector3(-MathF.Sin(a), 0, MathF.Cos(a)); var up = new Vector3(0, s, 0); var q = p - new Vector3(0, 0.3f, 0);
            b.Vert(q - d, n, col, new(0, 0)); b.Vert(q + d, n, col, new(1, 0)); b.Vert(q + d + up, n, col, new(1, 1));
            b.Vert(q - d, n, col, new(0, 0)); b.Vert(q + d + up, n, col, new(1, 1)); b.Vert(q - d + up, n, col, new(0, 1));
        }
    }

    void Countryside()
    {
        var box = plan.Extent(L); double ox = field.Ox, oz = field.Oz;
        bool palms = plan.Biome is Biome.Tropical or Biome.Desert, pines = plan.Biome is Biome.Alpine or Biome.Snow or Biome.Highland;
        Color Leaf() => plan.Biome switch
        {
            Biome.Snow => new(120 + r.Next(40), 132 + r.Next(40), 130 + r.Next(40), 255), Biome.Dry or Biome.Desert => new(82 + r.Next(24), 92 + r.Next(24), 46 + r.Next(16), 255),
            Biome.Tropical => new(42 + r.Next(26), 84 + r.Next(34), 30 + r.Next(16), 255), Biome.Alpine or Biome.Highland => new(34 + r.Next(18), 58 + r.Next(22), 32 + r.Next(14), 255),
            _ => new(52 + r.Next(30), 80 + r.Next(30), 32 + r.Next(16), 255)
        };
        int Kind() => palms && r.NextDouble() < 0.4 ? 3 : pines || (plan.Biome == Biome.Temperate && r.NextDouble() < 0.2) ? 2 : 1;
        bool Clear(double a, double l, double pad) => a > box.a0 - pad && a < box.a1 + pad && l > box.l0 - pad && l < box.l1 + pad;
        // the approach stays open; nothing taller than the slope allows
        bool Blocked(double a, double l, double h)
        {
            if (Clear(a, l, 70)) return true;
            double d = a < 0 ? -a : a > L ? a - L : 0;
            if (Math.Abs(l) < 260 + d * 0.15 && h > Math.Max(0, (d - 60) * 0.028)) return true;
            if (ap.BendDeg != 0) { var (fa, fl) = (a + ap.BendNm * Nm, l); double t = (fl * Math.Cos(ap.BendDeg * Deg) + fa * Math.Sin(ap.BendDeg * Deg)); if (Math.Abs(t) < 300 && h > 15) return true; }
            return false;
        }
        bool Put(double x, double z, double h, out Vector3 p, out double a, out double l)
        {
            (a, l) = ap.ToRunway(x, z); p = default;
            if (Blocked(a, l, h)) return false;
            double g = field.Height(x, z);
            if (g < 1.6) return false;
            double slope = Math.Abs(field.Height(x + 12, z) - g) + Math.Abs(field.Height(x, z + 12) - g);
            if (slope > 5) return false;
            p = new((float)x, (float)(g - ap.Elev - 0.4), (float)z); return true;
        }

        // town blocks share the 128 x 64 m street grid that the ground shader paints
        double reach = Gfx.Quality switch { 0 => 2800, 1 => 4000, _ => 5200 }; var c = main.At(L / 2, 0); int houses = 0; double rx = L / 2 + 6500;
        double sx = Math.Abs(Math.Sin(ap.HeadingDeg * Deg)), sz = Math.Abs(Math.Cos(ap.HeadingDeg * Deg)), ex = rx * sx + reach * sz, ez = rx * sz + reach * sx;
        var blocks = new List<(double gx, double gz, double urban, double lat)>();
        for (double gx = Math.Floor((c.X - ex + ox) / 128) * 128; gx < c.X + ex + ox; gx += 128)
            for (double gz = Math.Floor((c.Z - ez + oz) / 64) * 64; gz < c.Z + ez + oz; gz += 64)
            {
                var (a, l) = ap.ToRunway(gx + 64 - ox, gz + 32 - oz);
                if (a < -6500 || a > L + 4500 || Math.Abs(l) > reach) continue;
                double u = field.LandUse(gx + 64, gz + 32).urban;
                if (u > 0.4) blocks.Add((gx, gz, u, Math.Min(Math.Abs(l), 9999)));
            }
        double keep = Math.Min(1, (Gfx.Quality switch { 0 => 350.0, 1 => 700.0, _ => 1150.0 }) / Math.Max(1, blocks.Count));
        foreach (var (gx, gz, u, lat) in blocks)
        {
            if (lat > (Gfx.Quality switch { 0 => 700, 1 => 1000, _ => 1400 }) && r.NextDouble() > keep) continue;
            double centre = TerrainField.Noise(gx / 1500 + 40, gz / 1500);
            var (ba, bl2) = ap.ToRunway(gx + 64 - ox, gz + 32 - oz);
            if (centre > 0.66 && lat > 1700)                                              // tower blocks, well clear of the approach
                for (int i = 0; i < 3; i++)
                {
                    double h = 18 + Math.Pow(r.NextDouble(), 2) * (plan.Urban > 0.6 ? 150 : 60) * (centre - 0.5) * 2; float w = 18 + r.NextSingle() * 14;
                    if (Put(gx + 24 + i * 40 - ox, gz + 32 - oz, h, out var p, out _, out _)) { int g = r.Next(120, 205); Block(Cell(p).h, p, w, (float)h, 20 + r.NextSingle() * 16, Quaternion.Identity, new(g, g, g - 6, 255), r.NextDouble() < 0.3 ? Glass : Office, Slate); }
                }
            else if (centre < 0.34 && r.NextDouble() < 0.10)                                                       // sheds and small industry
            {
                for (int i = 0; i < 2; i++) if (Put(gx + 34 + i * 60 - ox, gz + 32 - oz, 9, out var p, out _, out _)) Block(Cell(p).h, p, 42 + r.NextSingle() * 10, 7 + r.NextSingle() * 4, 34 + r.NextSingle() * 10, Quaternion.Identity, Tone(new(188, 192, 196, 255), 0.75 + r.NextDouble() * 0.3, 255), Metal, Tone(r.Next(4) == 0 ? new(120, 146, 168, 255) : new(176, 178, 176, 255), 0.7 + r.NextDouble() * 0.35, 255));
            }
            else
                for (int i = 0; i < 14; i++)
                {
                    if (r.NextDouble() < 0.10) continue;
                    double x = gx + 13 + i % 7 * 17 + r.NextDouble() * 3 - ox, z = gz + (i < 7 ? 17 : 47) + r.NextDouble() * 3 - oz; if (!Put(x, z, 9, out var p, out _, out _)) continue;
                    float w = 9 + r.NextSingle() * 4, d = 8 + r.NextSingle() * 3; bool flat = plan.Biome is Biome.Desert or Biome.Highland || (palms && r.NextDouble() < 0.5);
                    var wall = Walls[r.Next(Walls.Length)]; float h = 3.2f + r.Next(2) * 2.8f;
                    if (flat) Block(Cell(p).h, p, w, h + 0.6f, d, Quaternion.Identity, wall, Home, Tone(wall, 0.85, 255));
                    else Gable(Cell(p).h, p, w, h, d, wall, plan.Biome == Biome.Snow ? new(226, 230, 234, 255) : Tiles[r.Next(Tiles.Length)], 2.2f + r.NextSingle());
                    if (++houses % 2 == 0 && Put(x + 8, z + 7, 7, out var tp, out _, out _)) Tree(tp, 5 + r.NextSingle() * 4, Kind(), Leaf());
                }
        }

        // woods and scattered trees, densest where the ground colour says woodland
        int want = plan.Biome switch { Biome.Desert => 700, Biome.Highland => 500, Biome.Dry => 4500, _ => 9500 };
        want = want * (Gfx.Quality switch { 0 => 4, 1 => 7, _ => 10 }) / 10;
        for (int i = 0, tries = 0; i < want && tries < want * 5; tries++)
        {
            double near = r.NextDouble(), l = (r.Next(2) * 2 - 1) * (40 + near * near * 3600) + (r.NextDouble() < .5 ? box.l0 : box.l1) * (r.NextDouble() < .5 ? 0.5 : 1), a = -5200 + r.NextDouble() * (L + 9000);
            var (x, z) = ap.ToWorld(a, l); var (farm, urban, wood) = field.LandUse(x + ox, z + oz);
            if (r.NextDouble() > 0.06 + wood * 0.94 || urban > 0.5) continue;
            if (farm > 0.5) { double gx = x + ox; x += Math.Round(gx / plan.ParcelX) * plan.ParcelX - gx + r.NextDouble() * 3; }          // hedgerow trees stand on field edges
            float s = (pines ? 9 : 7) + r.NextSingle() * 9;
            if (!Put(x, z, s, out var p, out _, out _)) continue;
            Tree(p, s, Kind(), Leaf()); i++;
        }
        // a tree line outside the fence, close enough to give speed on the roll
        if (plan.Biome is not (Biome.Desert or Biome.Highland))
            for (double a = box.a0; a < box.a1; a += 13)
                foreach (double l in new[] { box.l0 - 95, box.l1 + 95 })
                    if (r.NextDouble() < 0.55) { var (x, z) = ap.ToWorld(a + r.NextDouble() * 8, l + r.NextDouble() * 22 * Math.Sign(l)); if (Put(x, z, 8, out var p, out _, out _)) Tree(p, 7 + r.NextSingle() * 6, Kind(), Leaf()); }
    }

    // ---- ship ----------------------------------------------------------------------------------------------------
    void Carrier()
    {
        void Deck(MeshBuilder b, double a0, double a1, double l0, double l1, double y) => Slab(b, main, a0, a1, l0, l1, y);
        rw.Paint = Tone(new(66, 69, 73, 255), 1, Asphalt); Deck(rw, 0, L, -W / 2, W / 2, 0.03);
        bl.Paint = new Color(104, 110, 116, 255);
        float bottom = -(float)ap.Elev, wf = (float)W / 2;
        bl.Quad(main.At(0, -wf), main.At(0, wf), main.At(18, wf - 14, bottom), main.At(18, -wf + 14, bottom));
        bl.Quad(main.At(L, -wf), main.At(L, wf), main.At(L - 40, 6, bottom), main.At(L - 40, -6, bottom));
        foreach (int s in new[] { -1, 1 }) bl.Quad(main.At(0, s * wf), main.At(L, s * wf), main.At(L - 40, s * 6, bottom), main.At(18, s * (wf - 14), bottom));
        rw.Paint = Tone(new(70, 73, 77, 255), 1, Asphalt); Deck(rw, L * 0.55, L * 0.80, W / 2, W / 2 + 26, 0.03);
        var grey = new Color(116, 122, 128, 255);
        Block(bl, main.At(L * 0.67, W / 2 + 16), 14, 18, 46, facing, grey, 255, grey); Block(bl, main.At(L * 0.68, W / 2 + 16, 18), 9, 9, 22, facing, grey, Office, grey);
        Rod(main.At(L * 0.68, W / 2 + 16, 26), main.At(L * 0.68, W / 2 + 16, 46), 0.8f, grey);
        pt.Paint = new Color((byte)236, (byte)237, (byte)233, PaintCode);
        foreach (int s in new[] { -1, 1 }) Deck(pt, 0, L, s * (W / 2 - 2) - 0.4, s * (W / 2 - 2) + 0.4, 0.06);
        for (double a = 20; a < L - 30; a += 40) Deck(pt, a, a + 24, -0.45, 0.45, 0.06);
        pt.Paint = new Color((byte)206, (byte)190, (byte)80, PaintCode);
        for (int i = 0; i < 5; i++) Deck(pt, 60 + i * 30, 60.6 + i * 30, -W / 2 + 6, W / 2 - 6, 0.07);                  // arrestor wires
        Lamps.Add(new(main.At(L * 0.68, W / 2 + 16, 46), 1.4f, new Color(255, 50, 40, 255), LampKind.Beacon));
    }
}
