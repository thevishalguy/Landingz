using System.Numerics;
using Raylib_cs;
using static Landingz.Units;

namespace Landingz;

/// <summary>Spinning globe, flat tactical map, route selection and the in-flight route map.</summary>
public sealed class WorldMapNavigator
{
    const int TexW = 1440, TexH = 720;
    Texture2D map;
    Mesh globe;
    internal float lon = 78, lat = 16; float dist = 3.1f, spinIdle;
    internal bool flat; bool dragging;
    Vector2 dragFrom;
    /// <summary>Airports of the trip in the order chosen; the first is the departure.</summary>
    public readonly List<Airport> Plan = new() { AirportDatabase.Get("TRZ"), AirportDatabase.Get("SIN") };
    /// <summary>The trip ends where it began.</summary>
    public bool Round = true;
    public bool Emergency;
    Vector2? turnTo;
    /// <summary>Departure time in minutes after midnight, local.</summary>
    public int DepartAt = 9 * 60;
    Trip? trip;
    string routeKey = "";

    /// <summary>Built the first time a map is opened.</summary>
    void Ready()
    {
        if (map.Id != 0) return;
        map = BuildMap();
        var b = new MeshBuilder();
        const int U = 96, V = 48;
        for (int i = 0; i < U; i++)
            for (int j = 0; j < V; j++)
            {
                void P(int a, int e) { float u = a / (float)U, v = e / (float)V; var p = OnGlobe(90 - v * 180, u * 360 - 180, 1); b.Vert(p, p, Color.White, new Vector2(u, v)); }
                P(i, j); P(i, j + 1); P(i + 1, j + 1); P(i, j); P(i + 1, j + 1); P(i + 1, j);
            }
        globe = b.Upload();
    }

    static Texture2D BuildMap()
    {
        var px = new Color[TexW * TexH];
        Parallel.For(0, TexH, y =>
        {
            double la = 90 - (y + 0.5) * 180 / TexH;
            for (int x = 0; x < TexW; x++)
            {
                double lo = (x + 0.5) * 360 / TexW - 180;
                double n = TerrainField.Noise(x / 9.0, y / 9.0) * 0.6 + TerrainField.Noise(x / 3.0, y / 3.0) * 0.4;
                Vector3 c;
                // noise breaks up the straight polygon edges
                if (WorldData.IsLand(la + (n - 0.5) * 0.9, lo + (TerrainField.Noise(x / 4.0 + 90, y / 4.0) - 0.5) * 1.2))
                {
                    double a = Math.Abs(la) + (n - 0.5) * 9, b = TerrainField.Noise(x / 22.0, y / 22.0) - 0.5;
                    c = Vector3.Lerp(new(.17f, .37f, .22f), new(.36f, .46f, .28f), (float)Smooth(8, 28, a));
                    c = Vector3.Lerp(c, new(.40f, .47f, .40f), (float)Smooth(45, 60, a)); c = Vector3.Lerp(c, new(.84f, .89f, .92f), (float)Smooth(62, 72, a));
                    if (WorldData.IsDesert(la + b * 6 + (n - 0.5) * 3, lo + b * 9)) c = new(.62f, .53f, .37f);
                    c *= 0.82f + 0.32f * (float)n;
                }
                else c = new Vector3(.055f, .15f, .22f) * (0.92f + 0.16f * (float)n);
                bool grid = x % (TexW / 12) == 0 || y % (TexH / 6) == 0;
                if (grid) c = Vector3.Lerp(c, new(.55f, .68f, .74f), 0.16f);
                px[y * TexW + x] = new Color((byte)Math.Min(255, c.X * 255), (byte)Math.Min(255, c.Y * 255), (byte)Math.Min(255, c.Z * 255), (byte)255);
            }
        });
        var img = Raylib.GenImageColor(TexW, TexH, Color.Black);
        var t = Raylib.LoadTextureFromImage(img);
        Raylib.UnloadImage(img);
        Raylib.UpdateTexture(t, px);
        Raylib.SetTextureFilter(t, TextureFilter.Bilinear);
        return t;
    }

    static Vector3 OnGlobe(double la, double lo, double r)
    {
        double p = la * Deg, l = lo * Deg;
        return new((float)(Math.Cos(p) * Math.Sin(l) * r), (float)(Math.Sin(p) * r), (float)(Math.Cos(p) * Math.Cos(l) * r));
    }

    /// <summary>The planned trip, or null until two airports are chosen.</summary>
    public Trip? TripFor(int aircraft)
    {
        if (Plan.Count < 2) return null;
        string key = $"{string.Join(" ", Plan.Select(a => a.Code))} {Round} {aircraft} {DepartAt}";
        if (trip == null || routeKey != key) { trip = new Trip(Plan[0], Round ? Plan[0] : Plan[^1], Native.Profile(aircraft), Round ? Plan.Skip(1) : Plan.Skip(1).SkipLast(1), DepartAt); routeKey = key; }
        return trip;
    }

    /// <summary>Adds an airport to the end of the trip, or takes it out again.</summary>
    void Pick(Airport a)
    {
        if (!Plan.Remove(a)) { if (Plan.Count == Trip.MaxPicks) return; Plan.Add(a); turnTo = new((float)a.Lon, (float)Clamp(a.Lat, -60, 60)); }
        spinIdle = 0;
    }

    public enum Action { None, Back, Next }

    public Action Run(int aircraft, double time)
    {
        Ready();
        var r = TripFor(aircraft); var stops = r?.Stops ?? Array.Empty<Airport>(); var legs = r?.Legs ?? Array.Empty<Route>();
        Color Tint(Airport a) => Plan.Count > 0 && a == Plan[0] ? Theme.Green : Plan.Contains(a) ? Theme.Magenta : stops.Contains(a) ? Theme.Cyan : Theme.Amber;
        bool overMap = Gfx.Hover(330, 132, 940, 560);
        if (Raylib.IsKeyPressed(KeyboardKey.Tab)) flat = !flat;
        spinIdle += Raylib.GetFrameTime();
        Airport? hover = null;
        Raylib.ClearBackground(new Color(9, 14, 20, 255));

        var spots = new List<(Airport a, Vector2 p)>();
        if (!flat)
        {
            if (overMap && Raylib.IsMouseButtonPressed(MouseButton.Left)) { dragging = true; dragFrom = Raylib.GetMousePosition(); }
            if (dragging && Raylib.IsMouseButtonDown(MouseButton.Left)) { var d = Raylib.GetMouseDelta(); lon -= d.X * 0.16f * dist / 3; lat = Math.Clamp(lat + d.Y * 0.16f * dist / 3, -85, 85); spinIdle = 0; }
            if (overMap) dist = Math.Clamp(dist - Raylib.GetMouseWheelMove() * 0.18f, 1.7f, 4.5f);
            if (spinIdle > 6) lon += Raylib.GetFrameTime() * 3.5f;
            if (dragging) turnTo = null;
            if (turnTo is { } go)
            {
                float k = 1 - MathF.Exp(-Raylib.GetFrameTime() * 5), far = (float)AngleDiff(go.X, lon); lon += far * k; lat += (go.Y - lat) * k;
                if (Math.Abs(far) + Math.Abs(go.Y - lat) < 0.3f) turnTo = null;
            }
            lon = (float)(Wrap360(lon + 180) - 180);

            var eye = OnGlobe(lat, lon, dist);
            var up = OnGlobe(lat + 1, lon, 1) - OnGlobe(lat, lon, 1);
            var cam = new Camera3D(eye, new Vector3(0, 0, 0) - Vector3.Normalize(up) * 0.12f, Vector3.Normalize(up), 42, CameraProjection.Perspective);
            Rlgl.SetClipPlanes(0.05, 50);
            Gfx.Begin3D(cam, Theme.Back);
            var side = Vector3.Normalize(Vector3.Cross(up, eye));
            Gfx.Set("sunDir", Vector3.Normalize(eye + side * dist * 0.7f + up * 20)); Gfx.Set("sunCol", new Vector3(1f, .96f, .88f)); Gfx.Set("ambient", new Vector3(.34f, .38f, .44f));
            Gfx.Studio(); Gfx.Set("fogDensity", 0f); Gfx.Set("camPos", eye); Gfx.Set("night", 0f); Gfx.Set("lampOn", 0f);
            Gfx.BeginGlow(cam); Gfx.Sprite(-Vector3.Normalize(eye) * 0.3f, 1.42f, new Color(70, 150, 205, 90)); Gfx.EndGlow();
            Gfx.Draw(globe, Matrix4x4.Identity, null, map);
            Gfx.BeginGlow(cam);
            if (r != null) Arc(r, (la, lo, h, t) =>
            {
                float pulse = MathF.Pow(MathF.Max(0, 1 - MathF.Abs((float)((time * 0.35) % 1.2) - t) * 9), 2);
                Gfx.Sprite(OnGlobe(la, lo, 1.004 + h), 0.011f + pulse * 0.018f, new Color(255, 84, 214, 235));
            });
            foreach (var w in legs.SelectMany(q => q.Points[1..^1])) Gfx.Sprite(OnGlobe(w.Lat, w.Lon, 1.006), 0.017f, new Color(255, 255, 255, 220));
            foreach (var a in AirportDatabase.All)
                Gfx.Sprite(OnGlobe(a.Lat, a.Lon, 1.005), Plan.Contains(a) ? 0.032f : stops.Contains(a) ? 0.028f : 0.017f, Tint(a));
            Gfx.EndGlow();
            Gfx.End3D();
            foreach (var a in AirportDatabase.All)
            {
                var p = OnGlobe(a.Lat, a.Lon, 1.0);
                if (Vector3.Dot(p, Vector3.Normalize(eye)) > 1 / dist + 0.02f) spots.Add((a, Raylib.GetWorldToScreen(p, cam)));
            }
        }
        else
        {
            var box = Gfx.R(330, 130, 940, 470);
            Raylib.DrawTexturePro(map, new Rectangle(0, 0, TexW, TexH), box, Vector2.Zero, 0, Color.White);
            foreach (var leg in legs) DrawRouteFlat(leg, box, Theme.Magenta);
            foreach (var a in AirportDatabase.All) { var p = Flat(box, a.Lat, a.Lon); spots.Add((a, p)); Raylib.DrawCircleV(p, 4 * Gfx.S, Tint(a)); }
        }

        foreach (var (a, p) in spots)
        {
            bool main = Plan.Contains(a) || stops.Contains(a);
            if (overMap && Vector2.Distance(p, Raylib.GetMousePosition()) < 13 * Gfx.S && hover == null) hover = a;
            if (main || hover == a) { Vector2 q = (p - new Vector2(Gfx.Ox, Gfx.Oy)) / Gfx.S; bool edge = q.X > 1210; Gfx.Text(a.Code, q.X + (edge ? -11 : 11), q.Y - 12, 23, main ? Theme.Text : Theme.Amber, edge ? 1 : 0); }
        }
        if (Raylib.IsMouseButtonReleased(MouseButton.Left))
        {
            if (hover != null && Vector2.Distance(dragFrom, Raylib.GetMousePosition()) < 6) Pick(hover);
            dragging = false;
        }
        if (flat && Raylib.IsMouseButtonPressed(MouseButton.Left)) dragFrom = Raylib.GetMousePosition();

        Gfx.Text("World routes", 48, 34, 44, Theme.Text);
        string hint = Plan.Count switch { 0 => "Choose the airport to start from", 1 => "Choose the next airport", Trip.MaxPicks => "The trip is full", _ => "Choose more airports in order, or continue" };
        Gfx.Fill(322, 44, Gfx.Measure(hint, 24) + 16, 36, new Color(9, 14, 20, 215)); Gfx.Text(hint, 330, 50, 24, Theme.Amber);
        if (Gfx.Button(flat ? "Globe" : "Flat map", 1130, 40, 140, 42)) flat = !flat;
        List(a => Plan.Contains(a) ? Tint(a) : null);
        Itinerary(r);

        var info = hover ?? null;
        Gfx.Fill(330, 702, 940, 100, Theme.Panel);
        if (info != null)
        {
            Gfx.Text($"{info.Code}  {info.Name}", 350, 716, 26, Theme.Text);
            Gfx.Text($"Runway {info.Runway}   {info.LengthFt:N0} ft   {info.Surface switch { Surface.Icy => "icy", Surface.ShortStrip => "short strip", _ => "asphalt" }}   elevation {info.ElevFt:N0} ft   {info.Weather.Sky.ToString().ToLowerInvariant()}   {Math.Abs(info.Lat):0.00}{(info.Lat < 0 ? "S" : "N")} {Math.Abs(info.Lon):0.00}{(info.Lon < 0 ? "W" : "E")}", 350, 756, 20, Theme.Dim);
        }
        else if (r != null)
        {
            void Stat(float x, string label, string v) { Gfx.Text(label, x, 714, 18, Theme.Dim); Gfx.Text(v, x, 736, 30, Theme.Text); }
            Stat(350, "Distance", $"{r.DistanceNm:N0} NM"); Stat(540, "Flight time", $"{(int)r.Minutes / 60} h {(int)r.Minutes % 60:00} min"); Stat(730, "Range", $"{Route.RangeNm(Native.Profile(aircraft)):N0} NM"); Stat(890, "First leg fuel", $"{r.Legs[0].FuelKg / 1000:0.0} t"); Stat(1070, "Aircraft", Hangar.Names[aircraft].Split(' ')[1]);
        }
        for (int i = 0; i < r?.Warnings.Length && i < 2; i++) Gfx.Text(r.Warnings[i], 800, 812 + i * 24, 19, Theme.Amber, 0.5f);

        Gfx.Text("Departure time", 232, 822, 17, Theme.Dim); Gfx.Text($"{DepartAt / 60:00}:{DepartAt % 60:00}", 315, 842, 28, Theme.Text, 0.5f);
        if (Gfx.Button("-", 232, 840, 40, 32)) DepartAt = (DepartAt + 1410) % 1440;
        if (Gfx.Button("+", 358, 840, 40, 32)) DepartAt = (DepartAt + 30) % 1440;

        void Tick(string text, float y, ref bool on)
        {
            if (Gfx.Clicked(1290, y - 4, 262, 34)) on = !on;
            Gfx.Frame(1290, y, 26, 26, Theme.Amber); if (on) Gfx.Fill(1295, y + 5, 16, 16, Theme.Amber); Gfx.Text(text, 1324, y + 5, 17, Theme.Text);
        }
        Tick("Return to the first airport", 738, ref Round); Tick("Random mid-flight emergency", 774, ref Emergency);
        if (Gfx.Button("Back", 48, 820, 160, 52) || Raylib.IsKeyPressed(KeyboardKey.Escape)) return Action.Back;
        if (Gfx.Button("Choose aircraft", 1290, 820, 262, 52, r != null, true) || (r != null && Raylib.IsKeyPressed(KeyboardKey.Enter))) return Action.Next;
        return Action.None;
    }

    /// <summary>The trip in order, with local times; a click takes an airport out.</summary>
    void Itinerary(Trip? r)
    {
        Gfx.Text(Round ? "Round trip" : "Trip", 1290, 100, 22, Theme.Magenta);
        if (Plan.Count > 0 && Gfx.Button("Clear", 1472, 92, 80, 30)) { Plan.Clear(); return; }
        var path = r == null ? Plan.ToArray() : r.Stops.Prepend(r.Dep).Append(r.Arr).ToArray(); float row = Math.Min(52, 600f / Math.Max(1, path.Length)), size = Math.Min(20, row * 0.42f);
        for (int i = 0; i < path.Length; i++)
        {
            var a = path[i]; float y = 130 + i * row; bool auto = r != null && i > 0 && i < path.Length - 1 && r.Auto[i - 1], home = i > 0 && a == path[0], fixedRow = auto || home; bool hot = !fixedRow && Gfx.Hover(1290, y, 262, row - 3);
            var c = i == 0 || home ? Theme.Green : auto ? Theme.Cyan : Theme.Magenta;
            Gfx.Fill(1290, y, 262, row - 3, hot ? Theme.PanelHot : Theme.Panel); Gfx.Fill(1290, y, 4, row - 3, c);
            Gfx.Text(a.Code, 1302, y + 3, size, c); string name = a.Name.Split(',')[0]; if (name.Length > 19) name = name[..18] + "."; Gfx.Text(name, 1302 + size * 2.6f, y + 3 + size * 0.08f, size * 0.86f, Theme.Text); if (!fixedRow) Gfx.Text("x", 1540, y + 3, size, hot ? Theme.Red : Theme.Faint, 1);
            string when = r == null ? "" : (i > 0 ? $"arrives {Clock.At(r.Times[i - 1].On, a, r)}" : "") + (i > 0 && i < path.Length - 1 ? ", " : "") + (i < path.Length - 1 ? $"departs {Clock.At(r.Times[i].Off, a, r)}" : "") + (auto ? "  out of range" : "");
            Gfx.Text(when, 1302, y + 4 + size * 1.15f, Math.Min(size * 0.78f, size * 0.78f * 244 / Math.Max(1, Gfx.Measure(when, size * 0.78f))), Theme.Dim);
            if (hot && Gfx.Clicked(1290, y, 262, row - 3)) { Plan.Remove(a); return; }
        }
    }

    int first;                                    // top row of the scrolled list
    void List(Func<Airport, Color?> mark)
    {
        const float x = 48, top = 128, row = 20.4f; const int shown = 33; var all = AirportDatabase.All; int last = all.Length - shown;
        Gfx.Text("Airports (click to add)", x, 100, 22, Theme.Amber);
        if (Gfx.Hover(x, top, 262, shown * row)) first = Math.Clamp(first - (int)MathF.Round(Raylib.GetMouseWheelMove() * 3), 0, last);
        Gfx.Fill(x + 256, top, 5, shown * row, Theme.Panel); Gfx.Fill(x + 256, top + shown * row * first / all.Length, 5, shown * row * shown / all.Length, Theme.Dim);
        for (int i = 0; i < shown; i++)
        {
            var a = all[first + i]; float y = top + i * row; var c = mark(a);
            bool hot = Gfx.Hover(x, y, 252, row);
            if (c != null || hot) Gfx.Fill(x, y, 252, row - 1, c != null ? Theme.PanelHot : Theme.Panel);
            if (c is { } bar) Gfx.Fill(x, y, 4, row - 1, bar);
            Gfx.Text(a.Code, x + 12, y + 1, 18, c ?? Theme.Text);
            string name = a.Name.Split(',')[0]; if (name.Length > 21) name = name[..20] + ".";
            Gfx.Text(name, x + 62, y + 2, 16, c != null || hot ? Theme.Text : Theme.Dim);
            if (Gfx.Clicked(x, y, 252, row)) { Pick(a); return; }
        }
    }

    /// <summary>Visits samples along the great circle with an arc height that grows with distance.</summary>
    static void Arc(Trip t, Action<double, double, double, float> visit)
    {
        double before = 0;
        foreach (var leg in t.Legs)
        {
            Arc(leg, (la, lo, h, k) => visit(la, lo, h, (float)((before + k * leg.DistanceNm) / t.DistanceNm)));
            before += leg.DistanceNm;
        }
    }

    static void Arc(Route r, Action<double, double, double, float> visit)
    {
        double brg = Native.flight_geo_bearing(r.Dep.Lat, r.Dep.Lon, r.Arr.Lat, r.Arr.Lon);
        int n = (int)Clamp(r.DistanceNm / 22, 16, 420);
        for (int i = 0; i <= n; i++)
        {
            double t = i / (double)n;
            Native.flight_geo_destination(r.Dep.Lat, r.Dep.Lon, brg, r.DistanceNm * t, out double la, out double lo);
            visit(la, lo, Math.Sin(t * Math.PI) * Math.Min(0.16, r.DistanceNm / 36000), (float)t);
        }
    }

    static Vector2 Flat(Rectangle b, double la, double lo) => new(b.X + (float)((lo + 180) / 360) * b.Width, b.Y + (float)((90 - la) / 180) * b.Height);

    static void DrawRouteFlat(Route r, Rectangle box, Color c)
    {
        Vector2? prev = null;
        Arc(r, (la, lo, _, _) =>
        {
            var p = Flat(box, la, lo);
            if (prev is { } q && Math.Abs(q.X - p.X) < box.Width / 2) Raylib.DrawLineEx(q, p, 3 * Gfx.S, c);
            prev = p;
        });
        foreach (var w in r.Points[1..^1]) Raylib.DrawCircleV(Flat(box, w.Lat, w.Lon), 4 * Gfx.S, Color.White);
    }

    /// <summary>In-flight map (M): world view with the route, or a local approach plan near the airport.</summary>
    public void DrawTactical(FlightSession f)
    {
        Ready();
        Gfx.Fill(300, 130, 1000, 640, new Color(10, 16, 21, 238)); Gfx.Frame(300, 130, 1000, 640, Theme.Edge);
        ref var s = ref f.S;
        if (f.Route != null && !f.Nav.Ils)
        {
            Gfx.Text($"{f.Route.Dep.Code} to {f.Route.Arr.Code}" + (f.Trip is { Legs.Length: > 1 } t ? $"   leg {f.TripLeg + 1} of {t.Legs.Length}{(f.MoreLegs ? $", then on to {t.Legs[f.TripLeg + 1].Arr.Code}" : "")}" : ""), 324, 146, 28, Theme.Text);
            var box = Gfx.R(320, 190, 960, 480);
            Raylib.DrawTexturePro(map, new Rectangle(0, 0, TexW, TexH), box, Vector2.Zero, 0, Color.White);
            if (f.Trip != null) foreach (var leg in f.Trip.Legs) if (leg != f.Route) DrawRouteFlat(leg, box, new Color(150, 90, 140, 200));
            DrawRouteFlat(f.Route, box, Theme.Magenta);
            var me = Flat(box, f.Lat, f.Lon);
            Plane(me, s.HeadingDeg, 11 * Gfx.S);
            for (int i = f.Leg; i < f.Route.Points.Length; i++)
            {
                var w = f.Route.Points[i];
                float x = 330 + (i - f.Leg) * 158;
                Gfx.Text(w.Name, x, 688, 24, i == f.Leg ? Theme.Magenta : Theme.Text);
                Gfx.Text($"{Native.flight_geo_distance_nm(f.Lat, f.Lon, w.Lat, w.Lon):0} NM", x, 716, 20, Theme.Dim);
            }
            return;
        }
        var ap = f.Destination;
        Gfx.Text($"{ap.Name}   runway {ap.Runway}   {ap.LengthFt:N0} ft", 324, 146, 28, Theme.Text);
        // plan view, runway heading up
        double range = Math.Max(6000, Math.Min(32000, f.Nav.PathM * 1.15 + 1500));
        const float cx = 800, top = 240, scaleH = 480;
        Vector2 M(double a, double l) => Gfx.P(cx + (float)(l / range * scaleH), top + (float)(-a / range * scaleH));
        Raylib.BeginScissorMode((int)(Gfx.Ox + 304 * Gfx.S), (int)(Gfx.Oy + 184 * Gfx.S), (int)(992 * Gfx.S), (int)(580 * Gfx.S));
        for (int nm = 2; nm <= 16; nm += 2) { var p = M(-nm * Nm, 0); float rr = (float)(nm * Nm / range * scaleH) * Gfx.S; Raylib.DrawCircleLinesV(M(0, 0), rr, new Color(52, 68, 80, 255)); Gfx.Text($"{nm}", cx + 8, (p.Y - Gfx.Oy) / Gfx.S - 10, 17, Theme.Faint); }
        for (double d = 0; d < 26000; d += 600) { var (a0, l0) = Nav.PointOnPath(ap, d); var (a1, l1) = Nav.PointOnPath(ap, d + 600); Raylib.DrawLineEx(M(a0, l0), M(a1, l1), 3 * Gfx.S, Theme.Magenta); }
        Raylib.DrawLineEx(M(0, 0), M(ap.Length, 0), 9 * Gfx.S, Color.White);
        foreach (var r in f.Rings) { var (a, l) = ap.ToRunway(r.X, r.Z); Raylib.DrawCircleLinesV(M(a, l), 9 * Gfx.S, r.Passed ? Theme.Green : r.Missed ? Theme.Red : Theme.Amber); }
        var (pa, pl) = ap.ToRunway(s.X, s.Z);
        Plane(M(pa, pl), s.HeadingDeg - ap.HeadingDeg, 13 * Gfx.S);
        Raylib.EndScissorMode();
        Gfx.Text($"{f.Nav.PathM / Nm:0.0} NM to threshold   {(f.Nav.GsErrorM > 0 ? "above" : "below")} path by {Math.Abs(f.Nav.GsErrorM) / Ft:0} ft", 324, 734, 21, Theme.Dim);
    }

    static void Plane(Vector2 p, double hdg, float r)
    {
        float a = (float)(hdg * Deg);
        Vector2 D(float ang, float k) => p + new Vector2(MathF.Sin(a + ang), -MathF.Cos(a + ang)) * r * k;
        Raylib.DrawTriangle(D(0, 1.3f), D(-2.5f, 1), D(0, -0.35f), Color.White); Raylib.DrawTriangle(D(0, 1.3f), D(0, -0.35f), D(2.5f, 1), Color.White);
    }
}
