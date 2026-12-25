using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;
using static Landingz.Units;

namespace Landingz;

/// <summary>Flight instruments. Displays are painted on one 1536x512 texture used both in the 3D cockpit and as outside-view overlays.</summary>
public sealed class Hud
{
    public readonly RenderTexture2D Displays = LoadRenderTexture(1536, 512);
    static readonly Color Black = new(6, 9, 12, 255), SkyC = new(38, 108, 176, 255), Earth = new(122, 80, 42, 255);

    public Hud() => SetTextureFilter(Displays.Texture, TextureFilter.Bilinear);

    // pixel-space helpers for the render texture
    static void T(string s, float x, float y, float size, Color c, float align = 0)
    {
        if (align != 0) x -= MeasureTextEx(Gfx.Font, s, size, 0).X * align;
        DrawTextEx(Gfx.Font, s, new Vector2(x, y), size, 0, c);
    }
    static void L(float x0, float y0, float x1, float y1, Color c, float t = 3) => DrawLineEx(new(x0, y0), new(x1, y1), t, c);

    public static bool PrimaryDead(FlightSession f) => f.S.Has(Failure.Instruments) || f.S.RebootSeconds > 0;
    public static bool NavDead(FlightSession f) => f.S.Has(Failure.Electrical) || f.S.RebootSeconds > 0;

    public void PaintDisplays(FlightSession f, double time)
    {
        BeginTextureMode(Displays);
        ClearBackground(Black);
        if (PrimaryDead(f)) { Dead(0, f, time); Dead(1024, f, time); } else { Pfd(f); Eicas(f); }
        if (NavDead(f)) Dead(512, f, time); else Nd(f, 512);
        if (f.S.Has(Failure.Electrical) && f.S.Battery <= 0) DrawRectangle(0, 0, 1536, 512, Black);
        for (int i = 0; i < 3; i++) DrawRectangleLinesEx(new Rectangle(i * 512, 0, 512, 512), 5, new Color(40, 44, 50, 255));
        EndTextureMode();
    }

    static void Dead(int x, FlightSession f, double time)
    {
        if (f.S.RebootSeconds > 0)
        {
            T("AVIONICS RESTART", x + 256, 200, 34, Theme.Amber, 0.5f);
            DrawRectangle(x + 106, 256, 300, 14, new Color(40, 44, 50, 255));
            DrawRectangle(x + 106, 256, (int)(300 * Math.Clamp(1 - f.S.RebootSeconds / 45, 0, 1)), 14, Theme.Amber);
        }
        else { L(x + 60, 60, x + 452, 452, new Color(120, 24, 20, 255), 4); L(x + 452, 60, x + 60, 452, new Color(120, 24, 20, 255), 4); T(x == 512 ? "OFF" : "FAIL", x + 256, 226, 44, Theme.Red, 0.5f); }
    }

    /// <summary>The danger called out right now, as shown on the primary display and in the middle of the screen.</summary>
    static (string Text, bool Red)? Shout(FlightSession f) => f.Outcome == Outcome.Flying && f.Alarm.Call is { } c ? Alarms.Calls[c] : null;

    static void Pfd(FlightSession f)
    {
        ref var s = ref f.S;
        const float cx = 250, cy = 236, ppd = 9.5f;
        BeginScissorMode(100, 70, 300, 330);
        Rlgl.PushMatrix();
        Rlgl.Translatef(cx, cy, 0); Rlgl.Rotatef((float)-s.RollDeg, 0, 0, 1);
        float p = (float)s.PitchDeg * ppd;
        DrawRectangle(-500, (int)(-1200 + p), 1000, 1200, SkyC); DrawRectangle(-500, (int)p, 1000, 1200, Earth);
        L(-500, p, 500, p, Color.White, 3);
        for (int d = -30; d <= 30; d += 5)
        {
            if (d == 0) continue;
            float y = p - d * ppd, w = d % 10 == 0 ? 52 : 26;
            L(-w, y, w, y, Color.White, 2.5f);
            if (d % 10 == 0) T(Math.Abs(d).ToString(), w + 8, y - 11, 22, Color.White);
        }
        Rlgl.PopMatrix();
        // bank scale
        for (int a = -60; a <= 60; a += 10) { if (Math.Abs(a) is 40 or 50) continue; float r = (a - 90) * MathF.PI / 180, l = a % 30 == 0 ? 16 : 9; L(cx + MathF.Cos(r) * 142, cy + MathF.Sin(r) * 142, cx + MathF.Cos(r) * (142 + l), cy + MathF.Sin(r) * (142 + l), Color.White, 2); }
        float ra = (float)(-s.RollDeg - 90) * MathF.PI / 180, slip = (float)Clamp(s.BetaDeg * 3, -26, 26);
        var tip = new Vector2(cx + MathF.Cos(ra) * 140, cy + MathF.Sin(ra) * 140);
        DrawCircleV(tip, 6, Theme.Amber);
        DrawRectangle((int)(cx + slip - 11), 392 - 14, 22, 9, Theme.Amber); L(cx - 13, 376, cx - 13, 390, Color.White, 2); L(cx + 13, 376, cx + 13, 390, Color.White, 2);
        EndScissorMode();
        // aircraft symbol and flight director
        L(cx - 88, cy, cx - 38, cy, Black, 9); L(cx + 38, cy, cx + 88, cy, Black, 9); L(cx - 86, cy, cx - 40, cy, Theme.Amber, 5); L(cx + 40, cy, cx + 86, cy, Theme.Amber, 5); DrawCircle((int)cx, (int)cy, 4, Theme.Amber);
        if (f.Rings.Length == 0)
        {
            var (dr, dp) = Director(f);
            L(cx + dr, cy - 60, cx + dr, cy + 60, Theme.Magenta, 4); L(cx - 60, cy - dp, cx + 60, cy - dp, Theme.Magenta, 4);
        }
        if (Shout(f) is var (shout, red)) { float w = MeasureTextEx(Gfx.Font, shout, 34, 0).X + 16; DrawRectangle((int)(cx - w / 2), 94, (int)w, 38, Black); T(shout, cx, 96, 34, red ? Theme.Red : Theme.Amber, 0.5f); }

        Tape(8, 70, 88, 330, s.IasKts, 10, 1.7f, true, f); Tape(404, 70, 100, 330, s.Y / Ft, 100, 0.19f, false, f);
        // vertical speed, radio altitude
        T($"{Math.Round(s.VsFpm / 10) * 10 + 0.0:0}", 500, 404, 24, s.WheelAgl < 60 && s.VsFpm < -900 ? Theme.Red : Color.White, 1);
        if (s.WheelAgl < 760) T($"{Math.Max(0, s.WheelAgl) / Ft:0}", cx, 340, 34, s.WheelAgl < 60 ? Theme.Amber : Color.White, 0.5f);
        T($"GS {s.GsKts:0}", 10, 404, 24, Color.White);
        T(f.Nav.Ils ? f.Nav.Mode == "ILS" ? "LOC    G/S" : "LNAV    G/P" : "NAV    VNAV", cx, 34, 26, f.Nav.Ils ? Theme.Green : Theme.Magenta, 0.5f);
        T(f.RouteHold || f.AutoPilot ? "AP" : "FD", 20, 34, 26, Theme.Green);
        // LOC and GS diamonds
        if (f.Nav.Ils && f.Rings.Length == 0)
        {
            for (int i = -2; i <= 2; i++) { if (i != 0) { DrawCircleLines((int)(cx + i * 44), 416, 5, Color.White); DrawCircleLines(390, (int)(cy + i * 44), 5, Color.White); } }
            L(cx, 406, cx, 426, Color.White); L(380, cy, 400, cy, Color.White);
            Diamond(cx - (float)f.Nav.LocDots * 44, 416); Diamond(390, cy + (float)f.Nav.GsDots * 44);
        }
        // heading strip
        BeginScissorMode(100, 440, 300, 60);
        DrawRectangle(100, 440, 300, 60, new Color(24, 30, 36, 255));
        for (int d = -40; d <= 40; d++)
        {
            int h = (int)Math.Round(s.HeadingDeg) + d;
            if (((h % 5) + 5) % 5 != 0) continue;
            float x = cx + (float)(h - s.HeadingDeg) * 5;
            L(x, 440, x, h % 10 == 0 ? 454 : 448, Color.White, 2);
            if (h % 10 == 0) T($"{(((h + 359) % 360 + 360) % 360 + 1) / 10:00}", x, 458, 24, Color.White, 0.5f);
        }
        DrawPoly(new((float)(cx + Clamp(AngleDiff(f.Nav.Ils ? f.Nav.CourseDeg : f.Nav.BearingDeg, s.HeadingDeg) * 5, -144, 144)), 446), 3, 9, 90, Theme.Magenta);
        EndScissorMode();
        L(cx, 432, cx, 446, Theme.Amber, 4);
        static void Diamond(float x, float y) => DrawPoly(new(x, y), 4, 10, 0, Theme.Magenta);
    }

    /// <summary>Flight-director offsets in pixels: steering toward the path, clipped to the attitude window.</summary>
    public static (float roll, float pitch) Director(FlightSession f)
    {
        var n = f.Nav; ref var s = ref f.S;
        double want = n.Ils ? n.CourseDeg - Clamp(Math.Atan2(n.XtkM, 1500) / Deg, -35, 35) : n.BearingDeg;
        double bank = Clamp(AngleDiff(want, s.TrackDeg) * 1.3, -25, 25);
        double gamma = n.Ils ? -f.Destination.GlideDeg + Clamp(-n.GsErrorM * 0.05, -3, 3) : Clamp((n.TargetAltM - s.Y) * 0.012, -4.5, 7);
        return ((float)Clamp((bank - s.RollDeg) * 2.4, -80, 80), (float)Clamp((gamma - s.GammaDeg) * 12, -90, 90));
    }

    static void Tape(int x, int y, int w, int h, double v, int step, float scale, bool speed, FlightSession f)
    {
        BeginScissorMode(x, y, w, h);
        DrawRectangle(x, y, w, h, new Color(24, 30, 36, 255));
        float cy = 236;
        int start = (int)(v / step) - 14;
        for (int i = start; i < start + 29; i++)
        {
            int val = i * step; if (val < 0) continue;
            float yy = cy - (float)(val - v) * scale;
            L(speed ? x + w - 12 : x, yy, speed ? x + w : x + 12, yy, Color.White, 2);
            if (i % 2 == 0) T(val.ToString(), speed ? x + w - 18 : x + 18, yy - 12, 23, Theme.Dim, speed ? 1 : 0);
        }
        if (speed)
        {
            float Y(double k) => cy - (float)(k - v) * scale;
            DrawRectangle(x + w - 6, (int)Y(f.S.VstallKts * 1.05), 6, 600, Theme.Red);
            DrawRectangle(x + w - 6, (int)Y(f.Ac.VneKts) - 600, 6, 600, Theme.Red);
            DrawPoly(new(x + w - 10, Y(f.S.VrefKts + 5)), 4, 9, 0, Theme.Magenta);
        }
        EndScissorMode();
        DrawRectangle(x, (int)cy - 21, w, 42, Black); DrawRectangleLinesEx(new Rectangle(x, cy - 21, w, 42), 2, Theme.Amber);
        T($"{v:0}", x + w / 2f, cy - 16, 32, Color.White, 0.5f);
    }

    /// <summary>HSI / navigation display: heading-up rose, magenta course, DME, cross-track and wind.</summary>
    static void Nd(FlightSession f, int ox)
    {
        ref var s = ref f.S; var n = f.Nav; double hdg = s.HeadingDeg;
        float cx = ox + 256, cy = 300, r = 190;
        float A(double brg) => (float)((AngleDiff(brg, hdg) - 90) * Deg);
        Vector2 On(double brg, float rad) => new(cx + MathF.Cos(A(brg)) * rad, cy + MathF.Sin(A(brg)) * rad);
        DrawCircleLines((int)cx, (int)cy, r, Color.White); DrawCircleLines((int)cx, (int)cy, r / 2, new Color(70, 80, 88, 255));
        for (int h = 0; h < 360; h += 10)
        {
            Vector2 a = On(h, r), b = On(h, h % 30 == 0 ? r - 16 : r - 9);
            DrawLineEx(a, b, 2, Color.White);
            if (h % 30 == 0) { var t = On(h, r - 32); T(h == 0 ? "N" : h == 90 ? "E" : h == 180 ? "S" : h == 270 ? "W" : (h / 10).ToString(), t.X, t.Y - 12, 24, Color.White, 0.5f); }
        }
        // course needle with a deviation bar: full scale 2.5 dots
        double dev = n.Ils ? n.LocDots : Clamp(n.XtkM / Nm / 0.8, -2.5, 2.5);
        Vector2 u = On(n.CourseDeg, 1) - new Vector2(cx, cy), v = new(-u.Y, u.X), c = new(cx, cy);
        DrawLineEx(c + u * 92, c + u * 150, 5, Theme.Magenta); DrawLineEx(c - u * 92, c - u * 150, 5, Theme.Magenta);
        DrawPoly(c + u * 152, 3, 13, (float)(MathF.Atan2(u.Y, u.X) / Deg), Theme.Magenta);
        for (int i = -2; i <= 2; i++) if (i != 0) DrawCircleLines((int)(c + v * i * 30).X, (int)(c + v * i * 30).Y, 5, Color.White);
        var bar = c - v * (float)dev * 30; DrawLineEx(bar - u * 84, bar + u * 84, 5, n.Ils ? Theme.Green : Theme.Magenta);
        // the route, to scale: circle clipping keeps far waypoints from bending the line
        double range = n.Ils ? Clamp(Math.Ceiling(n.PathM / Nm / 5) * 5, 5, 40) : n.DmeNm < 8 ? 10 : n.DmeNm < 35 ? 40 : 160, px = r / range;
        Vector2 Rel(double east, double north) { double a = hdg * Deg; return new((float)((east * Math.Cos(a) - north * Math.Sin(a)) * px), (float)(-(east * Math.Sin(a) + north * Math.Cos(a)) * px)); }
        void Seg(Vector2 a, Vector2 b, float w)
        {
            var d = b - a; float A2 = Vector2.Dot(d, d), B = Vector2.Dot(a, d), C = Vector2.Dot(a, a) - r * r, disc = B * B - A2 * C;
            if (A2 < 1e-6f || disc <= 0) return;
            float q = MathF.Sqrt(disc), t0 = Math.Max(0, (-B - q) / A2), t1 = Math.Min(1, (-B + q) / A2);
            if (t0 < t1) DrawLineEx(c + a + d * t0, c + a + d * t1, w, Gfx.Fade(Theme.Magenta, 0.8f));
        }
        void Fix(Vector2 p, string name) { if (p.Length() > r) return; DrawPoly(c + p, 4, 7, 45, Color.White); T(name, c.X + p.X + 10, c.Y + p.Y - 8, 19, Color.White); }
        if (n.Ils || n.Waypoint == "JOIN")
        {
            var ap = f.Destination;
            double sx = s.X, sz = s.Z;
            Vector2 At(double along, double lat) { var (x, z) = ap.ToWorld(along, lat); return Rel((x - sx) / Nm, -(z - sz) / Nm); }
            for (int k = 0; k < 24; k++) { var (a0, l0) = Nav.PointOnPath(ap, k * Nm); var (a1, l1) = Nav.PointOnPath(ap, (k + 1) * Nm); Seg(At(a0, l0), At(a1, l1), 2); }
            Vector2 p0 = At(0, 0), p1 = At(ap.Length, 0); if (p0.Length() < r && p1.Length() < r) DrawLineEx(c + p0, c + p1, 7, Color.White);
            if (!n.Ils) { double b = n.BearingDeg * Deg; var j = Rel(Math.Sin(b) * n.DmeNm, Math.Cos(b) * n.DmeNm); Seg(default, j, 2); Fix(j, "JOIN"); }
        }
        else if (f.Route != null)
        {
            Vector2 To(double la, double lo) { double d = Native.flight_geo_distance_nm(f.Lat, f.Lon, la, lo), b = Native.flight_geo_bearing(f.Lat, f.Lon, la, lo) * Deg; return Rel(Math.Sin(b) * d, Math.Cos(b) * d); }
            var pts = f.Route.Points; double cr = n.CourseDeg * Deg, off = n.XtkM / Nm;
            Vector2 Along(double d) => Rel(Math.Sin(cr) * d - Math.Cos(cr) * off, Math.Cos(cr) * d + Math.Sin(cr) * off);
            Seg(Along(-range * 2), n.DmeNm < range ? To(pts[f.Leg].Lat, pts[f.Leg].Lon) : Along(range * 2), 3);
            for (int i = f.Leg; i < pts.Length; i++)
            {
                if (Native.flight_geo_distance_nm(f.Lat, f.Lon, pts[i].Lat, pts[i].Lon) > range) break;
                var p = To(pts[i].Lat, pts[i].Lon); Fix(p, pts[i].Name);
                if (i + 1 < pts.Length)
                {
                    double b = Native.flight_geo_bearing(pts[i].Lat, pts[i].Lon, pts[i + 1].Lat, pts[i + 1].Lon) * Deg, d = Math.Min(range * 2, Native.flight_geo_distance_nm(pts[i].Lat, pts[i].Lon, pts[i + 1].Lat, pts[i + 1].Lon));
                    Seg(p, p + Rel(Math.Sin(b) * d, Math.Cos(b) * d), 2);
                }
            }
        }
        T($"{range / 2:0}", cx + 6, cy - r / 2 - 24, 19, Theme.Dim); T($"{range:0}", cx + 6, cy - r + 6, 19, Theme.Dim);
        DrawTriangle(new(cx, cy - 14), new(cx - 10, cy + 12), new(cx + 10, cy + 12), Color.White);
        L(cx, cy - r - 12, cx, cy - r + 4, Theme.Amber, 4);
        T($"HDG {Wrap360(s.HeadingDeg):000}", cx, 78, 26, Color.White, 0.5f);
        T(n.Mode, ox + 20, 18, 28, n.Ils ? Theme.Green : Theme.Magenta);
        T(n.Ils && n.Mode == "ILS" ? $"{n.Waypoint} {f.Destination.Runway}" : n.Waypoint, ox + 492, 18, 28, Theme.Magenta, 1);
        T($"{n.DmeNm:0.0} NM", ox + 492, 50, 28, Color.White, 1);
        if (f.MinutesToGo > 0) T($"{f.Destination.Code} {(int)f.MinutesToGo / 60}:{(int)f.MinutesToGo % 60:00}", ox + 492, 80, 22, Theme.Dim, 1);
        double xt = n.XtkM / Nm;
        T($"XTK {Math.Abs(xt):0.00} {(xt > 0.005 ? "R" : xt < -0.005 ? "L" : "")}", ox + 20, 482, 24, Color.White);
        T($"CRS {n.CourseDeg:000}", ox + 492, 482, 24, Theme.Magenta, 1);
        double ws = Math.Sqrt(s.WindX * s.WindX + s.WindZ * s.WindZ) / Kt, wd = Wrap360(Math.Atan2(-s.WindX, s.WindZ) / Deg);
        T($"WIND {wd:000}/{ws:00}", ox + 20, 50, 24, Color.White);
    }

    static (string text, Color color) Label(FlightSession f, int i) => f.S.EngineAt(i) switch
    {
        EngineState.Fire => ("FIRE", Theme.Red), EngineState.Failed => ("FAIL", Theme.Amber), EngineState.Flameout => ("FLAME OUT", Theme.Amber), EngineState.Restarting => ("STARTING", Theme.Amber), EngineState.Shutdown => ("SHUT", Theme.Amber),
        EngineState.Off => ("OFF", Theme.Dim), _ => f.S.ReverserPos > 0.5 ? ("REV", Theme.Green) : ("RUNNING", Theme.Green)
    };

    static unsafe void Eicas(FlightSession f)
    {
        ref var s = ref f.S;
        int n = f.Ac.Engines; float left = 1100, w = 420f / n;
        void Name(string t, float y) => T(t, 1036, y, 22, Theme.Cyan);
        Name("N1", 88); Name("EGT", 184); Name("N2", 214); Name("FF t/h", 244);
        for (int i = 0; i < n; i++)
        {
            float cx = left + w * (i + 0.5f), r = n == 2 ? 72 : 48, cy = 98; var (text, c) = Label(f, i); bool lit = s.EngineAt(i) is EngineState.Running or EngineState.Restarting;
            DrawRing(new(cx, cy), r - 9, r, -210, -210 + 240 * (float)Clamp(s.N1[i] / 110, 0, 1), 32, s.EngineAt(i) == EngineState.Fire ? Theme.Red : Theme.Green);
            DrawRingLines(new(cx, cy), r - 9, r, -210, 30, 32, Theme.Dim);
            T($"{s.N1[i]:0.0}", cx, cy - 14, n == 2 ? 34 : 26, lit ? Color.White : c, 0.5f); T(text == "RUNNING" ? $"ENG {i + 1}" : text, cx, cy + r * 0.62f, n == 2 ? 22 : 19, text == "RUNNING" ? Theme.Dim : c, 0.5f);
            T($"{s.Egt[i]:0}", cx, 182, 25, s.Egt[i] > 950 ? Theme.Red : Color.White, 0.5f); T($"{s.N2[i]:0}", cx, 212, 25, Color.White, 0.5f); T($"{s.FuelFlow[i] / 1000:0.0}", cx, 242, 25, Color.White, 0.5f);
        }
        L(1036, 278, 1524, 278, Theme.Edge, 2);
        float x = 1036, y = 288;
        void Row(string a, string b, Color c) { T(a, x, y, 23, Theme.Cyan); T(b, x + 236, y, 25, c, 1); y += 44; }
        Row("FUEL", $"{s.Fuel / 1000:0.0} t", s.Fuel < 3000 ? Theme.Red : s.Has(Failure.FuelLeak) ? Theme.Amber : Color.White);
        Row("FLAPS", $"{s.FlapsDeg:0}\u00B0 / {f.In.FlapsNotch * 15}\u00B0", Math.Abs(s.FlapsDeg - f.In.FlapsNotch * 15) > 0.5 ? Theme.Amber : Theme.Green);
        Row("GEAR", s.GearPos > 0.95 ? "DOWN" : s.GearPos < 0.05 ? (s.Has(Failure.GearJam) ? "JAMMED" : "UP") : "MOVING", s.GearPos > 0.95 ? Theme.Green : s.GearPos < 0.05 && !s.Has(Failure.GearJam) ? Color.White : Theme.Amber);
        Row("SPEEDBRK", s.SpoilerPos > 0.05 ? $"{s.SpoilerPos * 60:0}\u00B0" : "RET", s.SpoilerPos > 0.05 ? Theme.Amber : Color.White);
        Row("WEIGHT", $"{s.Mass / 1000:0} t", Color.White);
        x = 1290; y = 288;
        if (f.Alarm.List.Count > 0)
        {   // messages push the control page aside
            foreach (var (text, red) in f.Alarm.List.Take(7)) { T(text, x, y, 25, red ? Theme.Red : Theme.Amber); y += 31; }
            return;
        }
        Row("HYD", $"{s.Hydraulics * 100:0}%{(s.AuxHyd != 0 ? " AUX" : "")}", s.Hydraulics < 0.6 ? Theme.Red : s.Hydraulics < 0.95 ? Theme.Amber : Theme.Green);
        Row("RUD TRIM", Math.Abs(f.In.RudderTrim) < 0.01 ? "0" : $"{Math.Abs(f.In.RudderTrim) * 100:0} {(f.In.RudderTrim > 0 ? "R" : "L")}", Color.White);
        // where the surfaces really are: aileron, elevator, rudder
        void Bar(string a, double v, bool upright)
        {
            T(a, x, y, 23, Theme.Cyan); float cx = x + 176, cy = y + 13; if (upright) cx = x + 216;
            if (upright) { L(cx, cy - 18, cx, cy + 18, Theme.Dim, 3); DrawRectangle((int)cx - 9, (int)(cy - v * 18) - 3, 18, 6, Theme.Green); } else { L(cx - 56, cy, cx + 56, cy, Theme.Dim, 3); L(cx, cy - 8, cx, cy + 8, Theme.Dim, 2); DrawRectangle((int)(cx + v * 56) - 3, (int)cy - 9, 6, 18, Theme.Green); }
            y += 44;
        }
        Bar("AILERON", Clamp(s.Aileron, -1, 1), false); Bar("ELEVATOR", Clamp(s.Elevator / 0.55, -1, 1), true); Bar("RUDDER", Clamp(s.Rudder, -1, 1), false);
    }

    /// <summary>Start and stop button for every engine. live: clicks count.</summary>
    public static unsafe void Engines(FlightSession f, double time, bool live, bool panel)
    {
        if (f.Outcome != Outcome.Flying || f.Rings.Length > 0) return;
        int n = f.Ac.Engines; bool all = f.S.OnGround == 0 && !panel; for (int i = 0; i < n; i++) all &= f.S.EngineAt(i) == EngineState.Running;
        if (all) return;                                                                    // airborne with the key panel off: only shown when an engine needs it
        const float w = 120, h = 98; float x = 1576 - n * w, y = 530;
        Gfx.Fill(x, y, n * w, h, new Color(10, 16, 21, 205));
        bool Press(string t, float bx, float by, Color? on)
        {
            bool over = live && Gfx.Hover(bx, by, 54, 32); Gfx.Fill(bx, by, 54, 32, on ?? (over ? Theme.PanelHot : Theme.Panel)); Gfx.Frame(bx, by, 54, 32, over ? Theme.AmberHot : Theme.Edge); Gfx.Text(t, bx + 27, by + 8, 17, on != null ? Theme.Ink : Theme.Text, 0.5f);
            return live && Gfx.Clicked(bx, by, 54, 32);
        }
        for (int i = 0; i < n; i++, x += w)
        {
            var st = f.S.EngineAt(i); var (text, c) = Label(f, i);
            Key($"{i + 5}", x + 6, y + 7, 21, false); Gfx.Text($"Engine {i + 1}", x + 34, y + 9, 18, Theme.Text); Gfx.Text(st == EngineState.Restarting ? $"Starting {f.S.N1[i]:0}%" : text[0] + text[1..].ToLowerInvariant(), x + 6, y + 34, 17, c);
            if (Press("START", x + 4, y + 58, st == EngineState.Running ? Theme.Green : st == EngineState.Restarting && time % 0.8 < 0.5 ? Theme.Amber : null)) f.Engine(i, true);
            if (Press("STOP", x + 62, y + 58, st is EngineState.Off or EngineState.Shutdown or EngineState.Failed or EngineState.Flameout ? Theme.Dim : null)) f.Engine(i, false);
        }
    }

    /// <summary>Master warning and caution lights with the messages behind them. live: a click on a light silences it.</summary>
    public static void Alerts(FlightSession f, double time, bool live)
    {
        var a = f.Alarm; if (f.Outcome != Outcome.Flying || a.List.Count == 0) return;
        const float x = 306, w = 92, h = 30; float y = 128; bool blink = time % 0.6 < 0.4;
        void Light(string t, float lx, bool on, Color c)
        {
            Gfx.Fill(lx, y, w, h, on && blink ? c : new Color(10, 16, 21, 200)); Gfx.Frame(lx, y, w, h, on ? c : Theme.Edge); Gfx.Text(t, lx + w / 2, y + 6, 19, on ? blink ? Theme.Ink : c : Theme.Dim, 0.5f);
            if (on && live && Gfx.Clicked(lx, y, w, h)) a.Silence();
        }
        Light("WARNING", x, a.Warning, Theme.Red); Light("CAUTION", x + w + 4, a.Caution, Theme.Amber); y += h + 4;
        if (a.Warning || a.Caution) { Gfx.Fill(x, y, 2 * w + 4, 26, new Color(10, 16, 21, 200)); Key("9", x + 4, y + 3, 20, true); Gfx.Text("Silence", x + 34, y + 4, 18, Theme.Text); y += 28; }
        foreach (var (text, red) in a.List.Take(6)) { Gfx.Fill(x, y, 2 * w + 4, 24, new Color(10, 16, 21, 200)); Gfx.Text(text, x + 8, y + 3, 19, red ? Theme.Red : Theme.Amber); y += 24; }
    }

    static readonly string[] CamNames = { "COCKPIT", "CHASE", "WING", "CABIN" };

    /// <summary>Screen overlay: conformal cues, messages, failures and the checklist.</summary>
    public void Overlay(FlightSession f, Camera3D cam, int view, int warp, bool brakes, double time, bool panel)
    {
        ref var s = ref f.S;
        bool dead = PrimaryDead(f);
        var hudGreen = new Color(126, 255, 150, 235);
        var line = view == 0 && Cockpit.Specs[f.AircraftId].Hud ? hudGreen : new Color(236, 244, 246, 225);

        if (!dead && s.TasKts > 40)          // flight-path vector and guidance, conformal with the world
        {
            var q = new Quaternion((float)s.Qx, (float)s.Qy, (float)s.Qz, (float)s.Qw);
            var dir = Vector3.Normalize(new Vector3((float)s.Vx, (float)s.Vy, (float)s.Vz));
            Vector2 At(Vector3 d) => GetWorldToScreen(cam.Position + d * 400, cam);
            var fwd = Vector3.Normalize(cam.Target - cam.Position);
            if (view < 2 && f.Rings.Length == 0 && s.OnGround == 0 && s.WheelAgl > 2)      // guidance ring: put the flight-path symbol inside it
            {
                var (track, gamma) = Autopilot.Guide(f);
                var want = new Vector3((float)(Math.Sin(track * Deg) * Math.Cos(gamma * Deg)), (float)Math.Sin(gamma * Deg), (float)(-Math.Cos(track * Deg) * Math.Cos(gamma * Deg)));
                bool on = Vector3.Dot(want, dir) > 0.9997f;
                var aim = At(want); if (Vector3.Dot(want, fwd) > 0.5f && aim.Y > 95 * Gfx.S && aim.X > 0) DrawRing(aim, 21 * Gfx.S, 25 * Gfx.S, 0, 360, 40, on ? Theme.Green : Theme.Magenta);
                if (view == 1 && Vector3.Dot(dir, fwd) > 0.5f) { var p = At(dir); float k = Gfx.S; DrawCircleLinesV(p, 9 * k, line); DrawLineEx(p + new Vector2(9, 0) * k, p + new Vector2(24, 0) * k, 2 * k, line); DrawLineEx(p - new Vector2(9, 0) * k, p - new Vector2(24, 0) * k, 2 * k, line); }
            }
            if (view == 0)
            {
                if (Vector3.Dot(dir, fwd) > 0.5f)
                {
                    var p = At(dir); float k = Gfx.S;
                    DrawCircleLinesV(p, 9 * k, line); DrawLineEx(p + new Vector2(9, 0) * k, p + new Vector2(24, 0) * k, 2 * k, line); DrawLineEx(p - new Vector2(9, 0) * k, p - new Vector2(24, 0) * k, 2 * k, line); DrawLineEx(p - new Vector2(0, 9) * k, p - new Vector2(0, 18) * k, 2 * k, line);
                    double h = s.HeadingDeg * Deg;
                    Vector3 Hz(double off, double el) => new((float)(Math.Sin(h + off * Deg) * Math.Cos(el * Deg)), (float)Math.Sin(el * Deg), (float)(-Math.Cos(h + off * Deg) * Math.Cos(el * Deg)));
                    foreach (int e in new[] { -10, -5, 0, 5, 10 })
                    {
                        double inner = e == 0 ? 3 : 4, outer = e == 0 ? 13 : 7;
                        foreach (int side in new[] { -1, 1 }) DrawLineEx(At(Hz(side * inner, e)), At(Hz(side * outer, e)), (e == 0 ? 2 : 1.4f) * k, Gfx.Fade(line, e == 0 ? 0.75f : 0.45f));
                    }
                }
            }
        }

        // rings: arrow to the next gate
        if (f.Rings.Length > 0)
        {
            int i = Array.FindIndex(f.Rings, r => !r.Passed && !r.Missed);
            if (i >= 0)
            {
                var r = f.Rings[i]; double dx = r.X - s.X, dz = r.Z - s.Z, d = Math.Sqrt(dx * dx + dz * dz);
                double off = AngleDiff(Math.Atan2(dx, -dz) / Deg, s.TrackDeg), up = Math.Atan2(r.Y - s.Y, d) / Deg - s.GammaDeg;
                Gfx.Text($"Ring {i + 1}   {d / 1000:0.0} km   {(Math.Abs(off) < 1 ? "on course" : off > 0 ? $"{off:0}\u00B0 right" : $"{-off:0}\u00B0 left")}   {(Math.Abs(up) < 0.7 ? "level" : up > 0 ? "climb" : "descend")}", 800, 92, 26, Theme.Amber, 0.5f);
            }
        }

        // primary readouts; the standby pair survives display failures
        void Box(float x, string label, string value, Color c) { Gfx.Fill(x, 20, 150, 62, new Color(10, 16, 21, 170)); Gfx.Text(label, x + 12, 25, 17, Theme.Dim); Gfx.Text(value, x + 138, 40, 36, c, 1); }
        bool slow = s.OnGround == 0 && s.IasKts < s.VrefKts - 8;
        Box(24, dead ? "Standby IAS" : "IAS kt", $"{s.IasKts:0}", s.StallWarning != 0 || s.IasKts > f.Ac.VneKts - 10 ? Theme.Red : slow ? Theme.Amber : line);
        if (!dead) { Box(182, "Target kt", $"{(s.OnGround != 0 ? f.RotateKts : f.Nav.Ils && f.Nav.PathM < 11000 ? s.VrefKts + 5 : f.Nav.Ils ? 200 : s.Y / Ft < 10000 ? 245 : 280):0}", Theme.Magenta); Box(340, "Throttle", $"{f.In.Throttle * 100:0}%", line); }
        Box(1426, dead ? "Standby ALT" : "ALT ft", $"{s.Y / Ft:0}", line);
        if (!dead) { Box(1268, "V/S fpm", $"{Math.Round(s.VsFpm / 10) * 10 + 0.0:0}", s.WheelAgl < 80 && s.VsFpm < -900 && s.OnGround == 0 ? Theme.Red : line); Box(1110, "Radio ft", s.WheelAgl < 760 ? $"{Math.Max(0, s.WheelAgl) / Ft:0}" : "---", line); }

        // state chips
        float x = 24;
        void Chip(string t, Color c, bool on = true) { if (!on) return; float w = Gfx.Measure(t, 19) + 20; Gfx.Fill(x, 90, w, 28, new Color(10, 16, 21, 190)); Gfx.Text(t, x + 10, 94, 19, c); x += w + 6; }
        Chip($"FLAPS {f.In.FlapsNotch * 15}\u00B0", Theme.Green, f.In.FlapsNotch > 0); Chip(s.GearPos > 0.95 ? "GEAR DOWN" : "GEAR MOVING", s.GearPos > 0.95 ? Theme.Green : Theme.Amber, s.GearPos > 0.02);
        Chip("AIRBRAKE", Theme.Amber, s.SpoilerPos > 0.05); Chip("BRAKES", Theme.Amber, brakes); Chip("REVERSE", Theme.Green, s.ReverserPos > 0.3); Chip("AUTO-PILOT", Theme.Green, f.AutoPilot); Chip("ROUTE HOLD", Theme.Green, f.RouteHold);
        Chip($"{f.Cabin.Count} PASSENGERS {f.Cabin.Mood.ToUpperInvariant()}", f.Cabin.Comfort > 65 ? Theme.Green : f.Cabin.Comfort > 40 ? Theme.Amber : Theme.Red, f.Rings.Length == 0);
        Chip($"TIME x{warp}", Theme.Cyan, warp > 1); Chip($"BATTERY {s.Battery * 7:0.0} min", s.Battery < 0.3 ? Theme.Red : Theme.Amber, s.Has(Failure.Electrical));

        // approach deviation, mid screen edges
        if (!dead && f.Nav.Ils && f.Rings.Length == 0 && s.OnGround == 0)
        {
            Gfx.Text($"{f.Destination.Code} RWY {f.Destination.Runway}   {f.Nav.DmeNm:0.0} NM", 800, 24, 24, line, 0.5f);
            for (int i = -2; i <= 2; i++) if (i != 0) DrawCircleLinesV(Gfx.P(800 + i * 40, 66), 4 * Gfx.S, line);
            Gfx.Line(800, 57, 800, 75, line); DrawPoly(Gfx.P(800 - (float)f.Nav.LocDots * 40, 66), 4, 9 * Gfx.S, 0, Theme.Magenta);
            for (int i = -2; i <= 2; i++) if (i != 0) DrawCircleLinesV(Gfx.P(1570, 400 + i * 40), 4 * Gfx.S, line);
            Gfx.Line(1561, 400, 1579, 400, line); DrawPoly(Gfx.P(1570, 400 + (float)f.Nav.GsDots * 40), 4, 9 * Gfx.S, 0, Theme.Magenta);
        }
        else if (f.Rings.Length == 0 && s.OnGround == 0 && !dead)
        {
            string eta = f.MinutesToGo > 0 ? $"   {(int)f.MinutesToGo / 60} h {(int)f.MinutesToGo % 60:00}" : "";
            Gfx.Fill(560, 14, 480, 42, new Color(12, 18, 25, 190)); Gfx.Text($"{f.Nav.Waypoint}  {f.Nav.DmeNm:0.0} NM   {f.Destination.Code} {f.DistanceToGoNm:0} NM{eta}", 800, 24, 24, Theme.Magenta, 0.5f);
        }

        if (f.Stage is Stage.Gate or Stage.Pushback)
        {
            Gfx.Fill(520, 14, 560, 42, new Color(12, 18, 25, 190));
            Gfx.Text(f.Stage == Stage.Gate ? $"Boarding {f.Cabin.Count * f.Boarded:0} of {f.Cabin.Count}   Fuel {s.Fuel / 1000:0.0} of {f.FuelOrdered / 1000:0.0} t" : $"Pushback at {f.Route!.Dep.Code}", 800, 24, 24, Theme.Green, 0.5f);
        }
        if (f.Taxiing)
        {
            var m = f.Move!; bool wait = f.Stage == Stage.TaxiOut; double left = wait && !f.Radio.TakeoffCleared ? Math.Max(0, m.HoldAt - m.Index * TaxiPath.Step) : m.Left;
            Gfx.Fill(560, 14, 480, 42, new Color(12, 18, 25, 190));
            Gfx.Text($"{(wait ? $"Taxi to runway {f.Route!.Dep.Runway}" : "Taxi to the gate")}   {left:0} m   {s.GsKts:0} kt", 800, 24, 24, Theme.Green, 0.5f);
        }
        if (f.Trip is { } trip && f.Outcome == Outcome.Flying)
        {   // the timetable for this leg, in the local time of each airport
            var leg = trip.Legs[f.TripLeg]; bool gate = f.AtDeparture && s.OnGround != 0; double plan = trip.Times[f.TripLeg].On, eta = f.EtaUtc;
            string text = $"{(gate ? "Departs" : "Departed")} {leg.Dep.Code} {Clock.At(f.DepartUtc, leg.Dep, trip)}   Now {Clock.Here(f)}   Arrives {leg.Arr.Code} {Clock.At(gate ? plan : eta, leg.Arr, trip)}" + (gate ? "" : ", " + Clock.Against(eta, plan));
            float w = Gfx.Measure(text, 19) + 24; float left = Math.Max(800 - w / 2, x + 4);
            Gfx.Fill(left, 82, w, 28, new Color(12, 18, 25, 190)); Gfx.Text(text, left + 12, 86, 19, Theme.Text);
        }
        RadioLog(f, time);

        if (Shout(f) is var (shout, red)) Gfx.Text(shout, 800, 250, 60, red ? Theme.Red : Theme.Amber, 0.5f);

        // messages, newest first
        float y = 132;
        for (int i = f.Messages.Count - 1, shown = 0; i >= 0 && shown < 4; i--)
        {
            var m = f.Messages[i]; double age = f.Watched - m.Time, life = m.Tone == Tone.Warning ? 14 : 9;
            if (age > life) continue;
            Gfx.Text(m.Text, 800, y, shown == 0 ? 27 : 22, Gfx.Fade(Theme.Of(m.Tone), (float)Math.Min(1, (life - age) / 2)), 0.5f);
            y += shown == 0 ? 34 : 28; shown++;
        }

        Checklist(f, time);
        if (view != 0)
        {
            DrawTexturePro(Displays.Texture, new Rectangle(0, 0, 512, -512), Gfx.R(24, 636, 240, 240), Vector2.Zero, 0, Color.White);
            DrawTexturePro(Displays.Texture, new Rectangle(512, 0, 1024, -512), Gfx.R(1096, 636, 480, 240), Vector2.Zero, 0, Color.White);
        }
        if (panel) Controls(f, view); else Gfx.Text("K controls   H help   Esc pause", 24, 872, 18, Gfx.Fade(Theme.Text, 0.6f));
        if (f.Outcome == Outcome.Flying) Coach(f, view == 0 ? 720 : 680, view == 0 ? 582 : 790, time);
    }

    /// <summary>The last radio calls and cabin announcements, and what T will say.</summary>
    static void RadioLog(FlightSession f, double time)
    {
        if (f.Rings.Length > 0) return;
        const float x = 1110, w = 466; float y = 112; var log = f.Radio.Log; int from = log.Count;
        while (from > 0 && log.Count - from < 3 && f.Watched - log[from - 1].Watched < 26) from--;
        void Entry(string head, string text, Color c, bool key)
        {
            var rows = new List<string>(); string line = "";
            foreach (string word in text.Split(' ')) { string t = line.Length == 0 ? word : line + " " + word; if (Gfx.Measure(t, 19) > w - (key ? 66 : 24)) { rows.Add(line); line = word; } else line = t; }
            rows.Add(line); float h = 27 + rows.Count * 21; Gfx.Fill(x, y, w, h, new Color(10, 16, 21, 190)); Gfx.Fill(x, y, 3, h, c);
            Gfx.Text(head, x + 12, y + 4, 16, c); if (key) Key("T", x + w - 42, y + 8, 30, time % 1 < 0.7);
            for (int i = 0; i < rows.Count; i++) Gfx.Text(rows[i], x + 12, y + 22 + i * 21, 19, Theme.Text);
            y += h + 4;
        }
        for (int i = from; i < log.Count; i++) { var c = log[i]; Entry(c.From switch { Speaker.Tower => "Air traffic control", Speaker.Pilot => "You", _ => "Cabin" }, c.Text, c.From switch { Speaker.Tower => Theme.Cyan, Speaker.Pilot => Theme.Green, _ => Theme.Amber }, false); }
        if (f.Radio.Reply is { } reply && f.Outcome == Outcome.Flying) Entry("Your answer", reply, Theme.Amber, true);
    }

    // ---- the controls, always on screen --------------------------------------------------------------
    static float Key(string label, float x, float y, float h, bool lit)
    {
        float w = Math.Max(h, Gfx.Measure(label, h * 0.74f) + 12);
        Gfx.Fill(x, y, w, h, lit ? Theme.Amber : new Color(38, 52, 64, 235)); Gfx.Frame(x, y, w, h, lit ? Theme.AmberHot : Theme.Edge);
        Gfx.Text(label, x + w / 2, y + h * 0.13f, h * 0.74f, lit ? Theme.Ink : Theme.Text, 0.5f);
        return w;
    }

    static void Controls(FlightSession f, int view)
    {
        static bool Down(params KeyboardKey[] k) => k.Any(q => IsKeyDown(q));
        ref var s = ref f.S; ref var u = ref f.In; const float x = 24, row = 22;
        float y = 318;
        Gfx.Fill(x, y - 6, 280, row * 14 + 8, new Color(10, 16, 21, 165));
        void Row(string text, bool active, params (string label, bool lit)[] keys)
        {
            float kx = x + 8; foreach (var (label, lit) in keys) kx += Key(label, kx, y, 19, lit) + 4;
            Gfx.Text(text, x + 104, y + 1, 17, active ? Theme.Amber : Theme.Text); y += row;
        }
        Row("Nose down / up", false, ("W", Down(KeyboardKey.W, KeyboardKey.Up)), ("S", Down(KeyboardKey.S, KeyboardKey.Down)));
        Row("Bank left / right", false, ("A", Down(KeyboardKey.A, KeyboardKey.Left)), ("D", Down(KeyboardKey.D, KeyboardKey.Right)));
        Row(f.Taxiing ? "Steer the nose wheel" : "Rudder", false, ("Q", Down(KeyboardKey.Q)), ("E", Down(KeyboardKey.E)));
        Row($"Throttle {u.Throttle * 100:0}%", false, ("Shift", Down(KeyboardKey.LeftShift, KeyboardKey.RightShift)), ("Ctrl", Down(KeyboardKey.LeftControl, KeyboardKey.RightControl)));
        Row($"Flaps {u.FlapsNotch * 15}\u00B0", u.FlapsNotch > 0, ("F", Down(KeyboardKey.F)));
        Row(u.GearDown != 0 ? s.GearPos > 0.95 ? "Gear down" : "Gear moving" : "Gear up", u.GearDown != 0, ("G", Down(KeyboardKey.G)));
        Row(u.Airbrake != 0 ? "Airbrakes out" : "Airbrakes", u.Airbrake != 0, ("B", Down(KeyboardKey.B)));
        Row("Wheel brakes", u.WheelBrake != 0, ("Space", Down(KeyboardKey.Space)));
        Row("Reverse thrust", u.Reversers != 0, ("R", Down(KeyboardKey.R)));
        Row("Camera: " + CamNames[view].ToLowerInvariant(), false, ("C", Down(KeyboardKey.C)));
        Row(f.Radio.Reply != null ? "Answer the radio" : "Radio", f.Radio.Reply != null, ("T", Down(KeyboardKey.T)));
        Row(f.Assist ? "Assist landing on" : "Assist landing off", f.Assist, ("L", Down(KeyboardKey.L)));
        Row(f.AutoPilot ? "Auto-pilot on" : "Auto-pilot off", f.AutoPilot, ("P", Down(KeyboardKey.P)));
        Row(Sfx.On ? "Sound on, panel, help" : "Sound off, panel, help", false, ("V", Down(KeyboardKey.V)), ("K", Down(KeyboardKey.K)), ("H", Down(KeyboardKey.H)));
    }

    /// <summary>One line that says what to do next and which key does it.</summary>
    static void Coach(FlightSession f, float cx, float y, double time)
    {
        var (key, text) = NextStep(f);
        if (text.Length == 0) return;
        float tw = Gfx.Measure(text, 24), kw = key.Length == 0 ? 0 : Math.Max(36, Gfx.Measure(key, 26) + 12) + 14, w = tw + kw + 36, x = cx - w / 2;
        Gfx.Fill(x, y, w, 52, new Color(10, 16, 21, 205)); Gfx.Fill(x, y, 4, 52, key.Length == 0 ? Theme.Green : Theme.Amber);
        if (key.Length > 0) Key(key, x + 18, y + 8, 36, time % 1 < 0.7);
        Gfx.Text(text, x + 18 + kw, y + 14, 24, Theme.Text);
    }

    public static (string key, string text) NextStep(FlightSession f)
    {
        ref var s = ref f.S; ref var u = ref f.In; var nav = f.Nav;
        bool fire = false, flame = false; int alive = 0;
        for (int i = 0; i < f.Ac.Engines; i++) { var e = s.EngineAt(i); fire |= e == EngineState.Fire; flame |= e == EngineState.Flameout; alive += e is EngineState.Running or EngineState.Fire ? 1 : 0; }
        if (fire) return ("1", "Engine fire: pull the fire handle");
        if (s.AuxHyd == 0 && (s.Has(Failure.HydraulicLeak) || s.Has(Failure.RudderHardover) || s.Has(Failure.AsymFlaps))) return ("2", "Controls are failing: start the auxiliary pump");
        if (alive == 0 && s.Fuel <= 0 && f.Outcome == Outcome.Flying) return ("", s.OnGround != 0 ? "Out of fuel" : "Out of fuel: glide to a runway");
        if (flame && f.CanRestart) return s.InAsh != 0 ? ("W", "Descend out of the ash before a restart") : ("3", "Clear of the ash: restart the engines");
        if (s.Has(Failure.GearJam) && s.GearPos < 0.02) return ("4", "Gear is jammed: release it by gravity");
        if (f.Stage == Stage.Gate) return f.Boarded < 1 ? ("", "Passengers are boarding and the truck is filling the tanks") : ("Enter", "Ready. Call the tug for the pushback");
        int off = -1; bool starting = false; for (int i = f.Ac.Engines - 1; i >= 0; i--) { if (s.EngineAt(i) == EngineState.Off) off = i; starting |= s.EngineAt(i) == EngineState.Restarting; }
        if (f.Stage == Stage.Pushback && f.NoStart != null) return ("", "The jet bridge moves away, then the tug pushes you back");
        if (f.Chocked) return alive > 0 ? ("Enter", "Stop the engines: press STOP on each, or Enter for all") : ("", "Engines are running down");
        if (f.AtDeparture && s.OnGround != 0 && s.GsKts < 12 && (f.Stage != Stage.TaxiOut || s.GsKts < 1 || alive == 0))      // the checks before moving off and before the take-off
        {
            if (off >= 0) return ($"{off + 5}", $"Start engine {off + 1}: press START or {off + 5}");
            if (f.Stage == Stage.Pushback) return ("", starting ? "Engines are starting. The tug pushes you back" : "The tug pushes you back. Then you taxi with Q, E and the throttle");
            if (starting && alive == 0) return ("", "Wait until an engine runs at idle, about 22% N1");
            if (u.FlapsNotch == 0 && !f.AutoPilot) return ("F", "Flaps 15\u00B0 for the take-off");
            if (starting && f.Stage == Stage.Flying) return ("", "Wait until all engines run");
        }
        if (f.Stage == Stage.TaxiIn && f.Move!.Left < 60) return s.GsKts > 6 ? ("Space", "Slow down for the gate") : ("Space", "Stop with the nose wheel on the yellow bar");
        if (f.Taxiing)
        {
            bool atHold = f.Stage == Stage.TaxiOut && f.Move!.HoldAt - f.Move.Index * TaxiPath.Step < 60 && !f.Radio.TakeoffCleared;
            if (atHold) return f.Radio.Reply != null ? ("T", "Hold here. Answer the tower to enter the runway") : ("", "Hold short of the runway and wait for the tower");
            double steer = Autopilot.TaxiSteer(f), over = s.GsKts * Kt - Autopilot.TaxiSpeed(f);
            if (over > 2) return ("Space", "Too fast for the taxiway ahead: brake");
            if (u.Throttle < 0.08 && s.GsKts < 4) return ("Shift", "Add a little power to start rolling");
            if (Math.Abs(steer) > 0.12) return (steer < 0 ? "Q" : "E", $"Steer {(steer < 0 ? "left" : "right")} to follow the green lights");
            return f.Stage == Stage.TaxiIn ? ("Enter", "Follow the green lights to the gate, or end the flight here") : ("", "Follow the green lights");
        }
        if (f.AutoPilot)
            return s.OnGround != 0 ? ("", s.GsKts < 1 ? "" : f.AtDeparture ? "Auto-pilot is taking off" : "Auto-pilot is braking")
                : !nav.Ils && f.Rings.Length == 0 && s.WheelAgl > 250 ? ("X", "Auto-pilot is flying. X speeds up time") : ("", "Auto-pilot is flying. Bank or pitch to take over");
        if (f.Rings.Length > 0) return ("", "Steer through the amber ring");
        bool ground = s.OnGround != 0, atDep = f.AtDeparture;
        if (ground)
        {
            if (atDep) return u.Throttle < 0.95 ? ("Shift", "Hold for full throttle") : s.IasKts > f.RotateKts - 3 ? ("S", "Raise the nose gently") : ("", $"Accelerating. Raise the nose at {f.RotateKts:0} kt");
            return s.GsKts < 1 ? ("", "") : f.Pilot.Steering ? ("", "Down. Braking and steering are automatic") : s.GsKts > 70 && u.Reversers == 0 && alive > 0 ? ("R", "Hold for reverse thrust") : u.WheelBrake == 0 ? ("Space", "Hold to brake") : ("", "Keep it on the centreline with Q and E");
        }
        if (s.StallWarning != 0) return ("W", "Stalling: lower the nose and add power");
        if (f.Alarm.Call is "pull" or "terrain" or "low" or "shear") return ("S", "Nose up and full throttle with Shift");
        if (!nav.Ils)
        {
            if (f.RouteHold) return ("X", "Route hold is flying. X speeds up time");
            if (atDep && s.WheelAgl > 20 && u.GearDown != 0) return ("G", "Gear up");
            if (atDep && s.WheelAgl > 250 && u.FlapsNotch > 0 && s.IasKts > s.VrefKts + 45) return ("F", "Flaps up: press until they show 0\u00B0");
            double turn = AngleDiff(nav.BearingDeg, s.TrackDeg), up = (nav.TargetAltM - s.Y) / Ft;
            if (s.WheelAgl < 250) return ("", "Climb straight ahead");
            if (Math.Abs(turn) > 12) return (turn < 0 ? "A" : "D", $"Turn {(turn < 0 ? "left" : "right")} to {(Math.Round(nav.BearingDeg) + 359) % 360 + 1:000}\u00B0 for {nav.Waypoint}{(f.Route != null ? ", or press N" : "")}");
            if (up < -700 && s.VsFpm > -500) return ("W", $"Descend to {nav.TargetAltM / Ft:N0} ft");
            if (up > 700 && s.VsFpm < 300) return ("S", $"Climb to {nav.TargetAltM / Ft:N0} ft");
            return f.Route != null ? ("N", "Follow the route automatically") : ("", "On course");
        }
        double nm = nav.PathM / Nm;
        if (s.WheelAgl < 12) return f.Pilot.Steering ? ("", "Hands off: it flares by itself") : ("S", "Raise the nose gently and close the throttle");
        if (alive > 0 || nm < 4)
        {
            if (u.FlapsNotch == 0 && nm < 11 && s.IasKts < 235) return ("F", "Flaps 15\u00B0");
            if (u.GearDown == 0 && nm < 8) return ("G", "Gear down");
            if (u.FlapsNotch == 1 && nm < 6.6 && s.IasKts < 200) return ("F", "Flaps 30\u00B0 for landing");
        }
        if (f.Assist) return ("", f.Pilot.Steering ? alive == 0 ? "No engines: the assist is managing the glide" : "Assist is flying the approach. Any flight key takes over" : "");
        if (alive > 0 && s.IasKts < s.VrefKts - 4) return ("Shift", "Too slow: add power");
        if (nm < 9 && s.IasKts > s.VrefKts + 45) return ("Ctrl", "Too fast: reduce power");
        if (f.Pilot.Steering) return ("", "Lined up. Let go of the keys and it lands softly");
        if (nav.GsDots < -1) return ("S", "Too low: raise the nose");
        if (nav.GsDots > 1) return ("W", "Too high: lower the nose");
        if (nav.LocDots > 0.8) return ("A", "The runway is to your left");
        if (nav.LocDots < -0.8) return ("D", "The runway is to your right");
        return ("", "On the approach path");
    }

    static void Checklist(FlightSession f, double time)
    {
        ref var s = ref f.S;
        bool fire = false, flame = false;
        for (int i = 0; i < f.Ac.Engines; i++) { fire |= s.EngineAt(i) == EngineState.Fire; flame |= s.EngineAt(i) == EngineState.Flameout && s.Fuel > 0; }
        bool hyd = s.AuxHyd == 0 && (s.Has(Failure.HydraulicLeak) || s.Has(Failure.RudderHardover) || s.Has(Failure.AsymFlaps));
        bool gear = s.Has(Failure.GearJam) && s.GearPos < 0.02;
        if (!(fire || (flame && f.CanRestart) || hyd || gear)) return;
        float y = 150;
        Gfx.Text("Emergency checklist", 24, y, 21, Theme.Amber); y += 30;
        void Item(string key, string text, bool on)
        {
            if (!on) return;
            bool blink = time % 1 < 0.65;
            Gfx.Fill(24, y, 270, 34, new Color(10, 16, 21, 190)); Gfx.Fill(24, y, 34, 34, blink ? Theme.Red : new Color(110, 34, 30, 255));
            Gfx.Text(key, 41, y + 5, 24, Color.White, 0.5f); Gfx.Text(text, 68, y + 7, 20, Theme.Text); y += 40;
        }
        Item("1", "Fire handle", fire); Item("2", "Auxiliary hydraulic pump", hyd); Item("3", s.InAsh != 0 ? "Restart (leave ash first)" : "Engine restart", flame && f.CanRestart); Item("4", "Gravity gear drop", gear);
    }
}
