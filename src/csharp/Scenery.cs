using System.Numerics;
using Raylib_cs;
using static Landingz.Units;

namespace Landingz;

/// <summary>Sky, sun, fog, quadtree terrain, runway with lights, buildings and weather particles.</summary>
public sealed class Scenery : IDisposable
{
    readonly Mesh sky;
    readonly Vector3[] stars;
    readonly Random rng = new(5);
    TerrainField? field;
    Airport? site;
    Weather? weather;
    AirportBuilder? port;
    readonly Dictionary<(int level, long x, long z), Mesh> tiles = new();
    readonly HashSet<(int, long, long)> used = new();
    int budget;
    readonly Vector3[] drops = new Vector3[700];
    readonly Vector4[] puffs = new Vector4[30];
    readonly List<(float d, Vector3 p, float r, Color c, int v)> sprites = new();
    double nextBolt = 3, boltUntil;
    Vector3 boltAt;
    int boltSeed;

    public Vector3 SunDir, FogColor, Zenith;
    public float NightAmount, Visibility = 60000, Flash;

    public Scenery()
    {
        var b = new MeshBuilder();
        for (int i = 0; i < 24; i++)                    // unit dome, textured with a horizon-to-zenith gradient
            for (int j = 0; j < 14; j++)
            {
                Vector3 P(int a, int e) { float az = a * MathF.Tau / 24, el = -MathF.PI / 2 + e * MathF.PI / 14; return new(MathF.Cos(el) * MathF.Sin(az), MathF.Sin(el), MathF.Cos(el) * MathF.Cos(az)); }
                void V(Vector3 p) => b.Vert(p, -p, Color.White);
                V(P(i, j)); V(P(i + 1, j)); V(P(i + 1, j + 1)); V(P(i, j)); V(P(i + 1, j + 1)); V(P(i, j + 1));
            }
        sky = b.Upload();
        stars = Enumerable.Range(0, 260).Select(_ => { float a = rng.NextSingle() * MathF.Tau, y = 0.05f + rng.NextSingle() * 0.95f, r = MathF.Sqrt(1 - y * y); return new Vector3(r * MathF.Cos(a), y, r * MathF.Sin(a)); }).ToArray();
        for (int i = 0; i < drops.Length; i++) drops[i] = new(rng.NextSingle(), rng.NextSingle(), rng.NextSingle());
        for (int i = 0; i < puffs.Length; i++) puffs[i] = new(rng.NextSingle(), rng.NextSingle(), rng.NextSingle(), rng.NextSingle());
    }

    // ---- atmosphere ------------------------------------------------------------------------------
    double dark;
    /// <param name="darkness">0 day to 1 night; by default whatever the weather says.</param>
    public void SetWeather(Weather w, double darkness = -1)
    {
        double d = darkness < 0 ? w.Night ? 1 : 0 : Math.Round(darkness * 100) / 100;
        if (weather == w && dark == d) return;
        Palette(w with { Night = d > 0.5 }); dark = d;
        if (d > 0 && d < 1)
        {   // dawn and dusk: between the two palettes, with a warm horizon under an open sky
            float k = (float)d, warm = 4 * k * (1 - k) * (w.Sky == Sky.Clear ? 1 : 0.25f);
            Palette(w with { Night = false }); var (f0, z0, s0, a0, t0, g0, n0, v0) = (FogColor, Zenith, sunStrength, ambientLevel, sunTint, sunGlow, NightAmount, SunDir);
            Palette(w with { Night = true });
            FogColor = Vector3.Lerp(f0, FogColor, k) + new Vector3(.20f, .05f, -.05f) * warm; Zenith = Vector3.Lerp(z0, Zenith, k) + new Vector3(.03f, .01f, .02f) * warm;
            sunStrength = s0 + (sunStrength - s0) * k; ambientLevel = Vector3.Lerp(a0, ambientLevel, k); sunTint = Vector3.Lerp(t0, sunTint, k) * new Vector3(1, 1 - .22f * warm, 1 - .42f * warm);
            sunGlow = Vector3.Lerp(g0, sunGlow, k) * new Vector3(1, 1 - .25f * warm, 1 - .5f * warm); NightAmount = n0 + (NightAmount - n0) * k; SunDir = Vector3.Normalize(Vector3.Lerp(v0, SunDir, k) with { Y = 0.62f - 0.4f * warm });
        }
        weather = w;
    }

    void Palette(Weather w)
    {
        Visibility = (float)w.Visibility;
        NightAmount = w.Night ? 1 : w.Sky == Sky.Storm ? 0.35f : 0;
        bool gloom = w.Sky is Sky.Rain or Sky.Storm or Sky.Fog or Sky.Snow;
        SunDir = Vector3.Normalize(w.Night ? new(-0.4f, 0.7f, 0.5f) : new(0.5f, 0.62f, 0.45f));
        (FogColor, Zenith) = w switch
        {
            { Night: true, Sky: Sky.Storm } => (new(.045f, .055f, .075f), new(.012f, .016f, .028f)),
            { Night: true } => (new(.055f, .075f, .12f), new(.008f, .014f, .035f)),
            { Sky: Sky.Storm } => (new Vector3(.33f, .37f, .41f), new Vector3(.13f, .16f, .20f)),
            { Sky: Sky.Ash } => (new(.50f, .42f, .35f), new(.22f, .19f, .18f)),
            { Sky: Sky.Rain } => (new(.55f, .60f, .64f), new(.33f, .39f, .45f)),
            { Sky: Sky.Snow } => (new(.72f, .77f, .82f), new(.46f, .54f, .62f)),
            { Sky: Sky.Fog } => (new(.68f, .71f, .73f), new(.55f, .60f, .64f)),
            _ => (new(.70f, .80f, .88f), new(.14f, .33f, .62f))
        };
        bool open = w.Sky is Sky.Clear or Sky.Ash;
        sunStrength = w.Night ? 0.17f : gloom ? 0.20f : w.Sky == Sky.Ash ? 0.55f : 1.05f;
        ambientLevel = w.Night ? new Vector3(.19f, .22f, .30f) : w.Sky == Sky.Storm ? new(.30f, .33f, .37f) : gloom ? new(.50f, .53f, .57f) : new(.34f, .41f, .52f);
        sunTint = w.Night ? new(.62f, .74f, 1f) : w.Sky == Sky.Ash ? new(1f, .72f, .48f) : new(1f, .93f, .80f);
        sunGlow = !open ? Vector3.Zero : w.Night ? new(.05f, .06f, .09f) : w.Sky == Sky.Ash ? new(.75f, .42f, .20f) : new(1f, .84f, .60f);
        cover = w.Sky switch { Sky.Clear => 0.30f, Sky.Ash => 0.55f, Sky.Snow => 0.95f, _ => 1.0f };
        cloudGloom = open ? 0 : w.Sky == Sky.Snow ? 0.55f : 0.9f;
        wetness = w.Sky is Sky.Rain or Sky.Storm ? 1 : w.Sky == Sky.Fog ? 0.35f : 0;
    }
    float cover, cloudGloom, wetness;
    Vector3 sunTint = Vector3.One, sunGlow;
    float sunStrength = 1;
    Vector3 ambientLevel;

    public void ApplyLighting(Vector3 camPos, double time)
    {
        var f = new Vector3(Flash);
        Gfx.Set("sunDir", SunDir); Gfx.Set("sunCol", sunTint * sunStrength + f * 0.6f); Gfx.Set("sunGlow", sunGlow);
        Gfx.Set("ambient", ambientLevel + f * 0.5f); Gfx.Set("fogCol", FogColor + f * 0.2f); Gfx.Set("zenith", Zenith + f * 0.15f);
        Gfx.Set("camPos", camPos); Gfx.Set("fogDensity", 1.35f / Visibility); Gfx.Set("night", NightAmount); Gfx.Set("wet", wetness); Gfx.Set("time", (float)(time % 4096));
        Gfx.Set("cover", cover); Gfx.Set("gloom", cloudGloom); Gfx.Set("drift", new Vector2((float)((time * 0.0006 + CloudX * 6e-6) % 1), (float)(CloudZ * 6e-6 % 1)));
    }
    static double Mod(double v) => (v % 65536 + 65536) % 65536;

    void FieldUniforms(double ox, double oz)
    {
        var plan = field!.Plan;
        float dry = field.Desert || plan.Biome == Biome.Desert ? 1 : plan.Biome is Biome.Dry or Biome.Highland ? 0.6f : 0, snow = field.Snow || plan.Biome == Biome.Snow ? 1 : 0;
        Gfx.Set("land", new Vector4((float)plan.ParcelX, (float)plan.ParcelZ, dry, snow));
        if (site is not { } ap || ap.Surface == Surface.Carrier) { Gfx.Set("fieldBox", new Vector4(1e7f, -1e7f, 1e7f, -1e7f)); return; }
        double h = ap.HeadingDeg * Deg; var e = plan.Extent(ap.Length);
        Gfx.Set("field", new Vector4((float)-ox, (float)-oz, (float)Math.Sin(h), (float)Math.Cos(h)));
        Gfx.Set("fieldBox", new Vector4((float)e.a0 - 40, (float)e.a1 + 40, (float)e.l0 - 40, (float)e.l1 + 40));
    }

    public void DrawSky(Camera3D cam)
    {
        Rlgl.DisableDepthMask();
        Gfx.DrawSky(sky, Matrix4x4.CreateScale(800) * Matrix4x4.CreateTranslation(cam.Position));
        Rlgl.EnableDepthMask();
        if (!weather!.Night || weather.Sky is not (Sky.Clear or Sky.Ash)) return;
        Gfx.BeginGlow(cam);
        foreach (var s in stars) Gfx.Sprite(cam.Position + s * 700, 0.9f + s.X * 0.4f, new Color(210, 220, 255, (int)(120 + 90 * s.Z)));
        Gfx.Sprite(cam.Position + SunDir * 700, 9, new Color(236, 240, 255, 255));
        Gfx.EndGlow();
    }


    // ---- terrain quadtree --------------------------------------------------------------------------
    const double MinTile = 750; const int Cells = 24, TopLevel = 7;     // 750 m .. 96 km

    public void SetField(TerrainField f)
    {
        if (ReferenceEquals(f, field)) return;
        bool keep = field != null && f.Airport == null && field.Airport == null && f.Kind == field.Kind && f.Desert == field.Desert && f.Snow == field.Snow;
        field = f;
        if (!keep) Flush();
        if (site != f.Airport) { site = f.Airport; BuildAirport(); }
    }

    void Drop((int, long, long) k) { var m = tiles[k]; MeshBuilder.Free(ref m); tiles.Remove(k); }
    /// <summary>After a change of graphics quality.</summary>
    public void Rebuild() { Detail = 1; Flush(); if (site != null) BuildAirport(); }
    void Flush() { foreach (var k in tiles.Keys.ToArray()) Drop(k); }

    static Vector3 Mix(Vector3 a, Vector3 b, double t) => Vector3.Lerp(a, b, (float)Clamp(t, 0, 1));

    /// <summary>Broad ground colour plus the share of farmland and town; the shader adds everything finer than a tile cell.</summary>
    (Color, Vector2) Ground(double nx, double nz, double h, double slope)
    {
        double n = TerrainField.Noise(nx / 420, nz / 420), n2 = TerrainField.Noise(nx / 2100 + 5, nz / 2100);
        var (farm, urban, wood) = field!.LandUse(nx, nz);
        var biome = field.Snow ? Biome.Snow : field.Desert ? Biome.Desert : field.Plan.Biome;
        var (a, b, forest) = biome switch
        {
            Biome.Snow => (new Vector3(.82f, .86f, .91f), new Vector3(.68f, .73f, .79f), new Vector3(.40f, .46f, .47f)),
            Biome.Desert => (new(.74f, .62f, .44f), new(.60f, .48f, .33f), new(.44f, .42f, .26f)),
            Biome.Dry => (new(.52f, .46f, .27f), new(.36f, .37f, .19f), new(.20f, .25f, .11f)),
            Biome.Tropical => (new(.21f, .33f, .11f), new(.33f, .39f, .16f), new(.08f, .18f, .055f)),
            Biome.Alpine => (new(.25f, .35f, .14f), new(.35f, .39f, .20f), new(.085f, .15f, .070f)),
            Biome.Highland => (new(.50f, .42f, .28f), new(.38f, .33f, .22f), new(.30f, .30f, .17f)),
            _ => (new(.23f, .34f, .12f), new(.34f, .40f, .18f), new(.095f, .17f, .060f)),
        };
        var c = Mix(Mix(a, b, n * 0.6 + n2 * 0.4), forest, wood * 0.92);
        double baseElev = site?.Elev ?? 0;
        if (field.Kind == TerrainKind.Mountain) c = Mix(Mix(c, new(.40f, .37f, .28f), Smooth(500, 1000, h - baseElev)), new(.90f, .93f, .97f), Smooth(1050, 1600, h - baseElev + n * 350) * (1 - Smooth(0.9, 1.6, slope)));
        double flat = 1 - Smooth(0.10, 0.30, slope);
        return (ToColor(c), new Vector2((float)(farm * flat), (float)(urban * flat * Smooth(1.5, 4, h))));
    }
    static Color ToColor(Vector3 c) => new((byte)Math.Clamp(c.X * 255, 0, 255), (byte)Math.Clamp(c.Y * 255, 0, 255), (byte)Math.Clamp(c.Z * 255, 0, 255), (byte)255);

    // one grid of vertices plus a lowered copy of its rim, which hides cracks between levels; every tile shares one index buffer
    const int Side = Cells + 1, G = Cells + 3;
    readonly double[,] heights = new double[G, G];
    readonly MeshBuilder.V[] grid = new MeshBuilder.V[Side * Side + 4 * Side];
    static uint tileIndices; static int tileCount;
    static (int i, int j) Rim(int edge, int k) => edge switch { 0 => (k, 0), 1 => (k, Cells), 2 => (0, k), _ => (Cells, k) };

    static unsafe void TileIndices()
    {
        var ix = new List<ushort>();
        void T(int a, int b, int c) { ix.Add((ushort)a); ix.Add((ushort)b); ix.Add((ushort)c); }
        static int At(int i, int j) => i * Side + j;
        for (int i = 0; i < Cells; i++)
            for (int j = 0; j < Cells; j++) { T(At(i, j), At(i, j + 1), At(i + 1, j + 1)); T(At(i, j), At(i + 1, j + 1), At(i + 1, j)); }
        for (int e = 0; e < 4; e++)
            for (int k = 0; k < Cells; k++)
            {
                var (i0, j0) = Rim(e, k); var (i1, j1) = Rim(e, k + 1); int low = Side * Side + e * Side + k;
                T(At(i0, j0), At(i1, j1), low + 1); T(At(i0, j0), low + 1, low);
            }
        var a = ix.ToArray(); tileCount = a.Length;
        Rlgl.DisableVertexArray(); fixed (ushort* p = a) tileIndices = Rlgl.LoadVertexBufferElement(p, a.Length * 2, false);
    }

    Mesh BuildTile(int level, long tx, long tz)
    {
        if (tileIndices == 0) TileIndices();
        double size = MinTile * (1 << level), step = size / Cells, x0 = tx * size, z0 = tz * size;
        double ox = field!.Ox, oz = field.Oz; var h = heights;
        for (int i = 0; i < G; i++) for (int j = 0; j < G; j++) h[i, j] = field.Height(x0 + (i - 1) * step - ox, z0 + (j - 1) * step - oz);
        for (int i = 0; i <= Cells; i++)
            for (int j = 0; j <= Cells; j++)
            {
                double dx = (h[i + 2, j + 1] - h[i, j + 1]) / (2 * step), dz = (h[i + 1, j + 2] - h[i + 1, j]) / (2 * step);
                double y = h[i + 1, j + 1];
                var (col, use) = Ground(x0 + i * step, z0 + j * step, y, Math.Sqrt(dx * dx + dz * dz));
                grid[i * Side + j] = new() { P = new((float)(i * step), (float)y, (float)(j * step)), N = MeshBuilder.Pack(Vector3.Normalize(new((float)-dx, 1, (float)-dz))), C = col, T = use };
            }
        for (int e = 0; e < 4; e++)
            for (int k = 0; k < Side; k++) { var (i, j) = Rim(e, k); var v = grid[i * Side + j]; v.P.Y -= (float)step * 0.35f; grid[Side * Side + e * Side + k] = v; }
        return MeshBuilder.Create(grid, tileIndices, tileCount);
    }


    public int Built;
    bool filling; readonly System.Diagnostics.Stopwatch clock = new();
    bool Ready(int level, long tx, long tz)
    {
        if (tiles.ContainsKey((level, tx, tz))) return true;
        if (budget <= 0 || (!filling && clock.Elapsed.TotalMilliseconds > 3)) return false;                 // never hold up a frame
        budget--;
        tiles[(level, tx, tz)] = BuildTile(level, tx, tz); Built++;
        return true;
    }

    void Node(int level, long tx, long tz, double px, double pz, double alt)
    {
        double size = MinTile * (1 << level);
        double dx = Math.Max(0, Math.Abs((tx + 0.5) * size - px) - size / 2), dz = Math.Max(0, Math.Abs((tz + 0.5) * size - pz) - size / 2);
        double dist = Math.Sqrt(dx * dx + dz * dz + alt * alt);
        if (dist > Math.Min(Visibility * 2.2, 110000)) return;
        if (level > 0 && dist < size * (Gfx.Quality == 0 ? 0.65 : 0.9))
        {
            bool all = true;
            for (int k = 0; k < 4; k++) all &= Ready(level - 1, tx * 2 + (k & 1), tz * 2 + (k >> 1));
            if (all || !tiles.ContainsKey((level, tx, tz)))
            {
                for (int k = 0; k < 4; k++) Node(level - 1, tx * 2 + (k & 1), tz * 2 + (k >> 1), px, pz, alt);
                if (all) return;
            }
        }
        if (!Ready(level, tx, tz)) return;
        used.Add((level, tx, tz));
        var at = new Vector3((float)(tx * size - px), (float)(-0.25 - renderY), (float)(tz * size - pz)); float half = (float)size / 2;
        if (Seen(at + new Vector3(half, 0, half), half * 1.5f + 1600)) visible.Add(((float)dist, tiles[(level, tx, tz)], at));
    }
    double renderY;

    /// <summary>origin is the aircraft position; everything is drawn relative to it to keep float precision.</summary>
    public void DrawWorld(double ox, double oy, double oz, bool loading = false)
    {
        renderY = oy;
        double px = ox + field!.Ox, pz = oz + field.Oz, top = MinTile * (1 << TopLevel);
        double alt = Math.Max(0, oy - Math.Max(0, field.Height(ox, oz)));
        budget = loading ? 500 : 4; filling = loading; clock.Restart();
        used.Clear();
        Gfx.Set("origin", new Vector3((float)Mod(px), (float)oy, (float)Mod(pz)));
        FieldUniforms(ox, oz);
        // roughly near to far, so hidden ground is rejected before it is shaded
        if (port != null)
        {
            var w = Matrix4x4.CreateTranslation((float)-ox, (float)(site!.Elev - oy), (float)-oz);
            var (far, trees) = Gfx.Quality switch { 0 => (5500f, 1700f), 1 => (8500f, 3200f), _ => (11000f, 4200f) };
            DrawObjects(w, forward, MathF.Min(Visibility * 1.7f, far) * Detail, trees * Detail);
            Gfx.Set("bias", 3.5e-6f); Gfx.Draw(port.Runway, w, null, null, Gfx.Pavement);
            Gfx.Set("bias", 2.5e-6f); Gfx.Draw(port.SideRunways, w, null, null, Gfx.Pavement);
            Gfx.Set("bias", 1.5e-6f); Gfx.Draw(port.Ground, w, null, null, Gfx.Pavement);
            Gfx.Set("bias", 5e-6f); Gfx.Draw(port.Paint, w, null, null, Gfx.Pavement);
            Gfx.Set("bias", 0f);
        }
        long cx = (long)Math.Floor(px / top), cz = (long)Math.Floor(pz / top);
        visible.Clear();
        for (long i = cx - 1; i <= cx + 1; i++) for (long j = cz - 1; j <= cz + 1; j++) Node(TopLevel, i, j, px, pz, alt);
        visible.Sort((a, b) => a.d.CompareTo(b.d));
        foreach (var (_, m, at) in visible) Gfx.Draw(m, Matrix4x4.CreateTranslation(at), null, null, Gfx.Terrain);
        if (tiles.Count > used.Count + 160)
            foreach (var k in tiles.Keys.Where(k => !used.Contains(k)).Take(80).ToArray()) Drop(k);

    }
    readonly List<(float d, Mesh m, Vector3 at)> visible = new();
    Vector3 forward;
    /// <summary>1 is full detail. Lowered automatically when frames run long, raised again when there is headroom.</summary>
    public float Detail = 1;
    float smoothMs = 16;
    public void Pace(float dt)
    {
        smoothMs += (Math.Min(dt, 0.1f) * 1000 - smoothMs) * Math.Min(1, dt * 1.5f);
        // resolution gives way first, then distant objects; they return in the opposite order
        if (smoothMs > 21) { if (Gfx.Res > 0.7f) Gfx.Res -= dt * 0.12f; else Detail = MathF.Max(0.3f, Detail - dt * 0.12f); }
        else if (smoothMs < 18) { if (Detail < 1) Detail = MathF.Min(1, Detail + dt * 0.02f); else Gfx.Res = MathF.Min(1, Gfx.Res + dt * 0.02f); }
    }
    float coneCos = -1, coneSin;
    public void Look(Camera3D cam)
    {
        forward = Vector3.Normalize(cam.Target - cam.Position);
        float t = MathF.Tan(cam.FovY * MathF.PI / 360), aspect = Raylib.GetScreenWidth() / (float)Math.Max(1, Raylib.GetScreenHeight()), h = MathF.Atan(t * MathF.Sqrt(1 + aspect * aspect));
        coneCos = MathF.Cos(h); coneSin = MathF.Sin(h);
    }
    /// <summary>Sphere against the camera's view cone.</summary>
    bool Seen(Vector3 centre, float radius)
    {
        float along = Vector3.Dot(centre, forward), perp = MathF.Sqrt(MathF.Max(0, centre.LengthSquared() - along * along));
        return perp * coneCos - along * coneSin < radius;
    }

    void DrawObjects(Matrix4x4 w, Vector3 ahead, float far, float treeFar)
    {
        var at = w.Translation;
        if (at.Length() < far + 9000) { Gfx.Draw(port!.Buildings, w, null, null, Gfx.Building); Gfx.Draw(port.Planes, w, null, null, Gfx.Aircraft); }
        foreach (var c in port!.Chunks)
        {
            var d = c.Centre + at; d.Y = 0; float len = d.Length();
            if (len > far + 700 || (ahead != Vector3.Zero && !Seen(c.Centre + at, 900))) continue;
            Gfx.Draw(c.Houses, w, null, null, Gfx.Building);
            if (len < treeFar) Gfx.Draw(c.Trees, w, null, null, Gfx.Foliage);
        }
    }

    /// <summary>Sun shadows of the aircraft, buildings and trees around it. Returns false when there is no sun to cast them.</summary>
    public bool CastShadows(double ox, double oy, double oz, double agl, Vector3 vel, Action aircraft)
    {
        if (weather is not { Night: false, Sky: Sky.Clear or Sky.Ash or Sky.Snow } || agl > 1500) { Gfx.Set("shadowOn", 0f); return false; }
        float radius = agl < 60 ? 260 : agl < 300 ? 520 : 1100;
        var lead = vel with { Y = 0 }; if (lead.Length() > 1) lead = Vector3.Normalize(lead) * radius * 0.6f;
        // slide the box along the sun ray to the ground so both the aircraft and its shadow stay inside
        var centre = lead * (agl < 300 ? 1 : 0.8f) + (agl > 300 ? new Vector3(0, (float)-agl, 0) : Vector3.Zero);
        Gfx.ShadowPass(SunDir, centre, radius, () =>
        {
            aircraft();
            if (Gfx.Quality > 0 && port != null && site != null) DrawObjects(Matrix4x4.CreateTranslation((float)-ox, (float)(site.Elev - oy), (float)-oz), Vector3.Zero, radius * 1.6f * Detail, radius * 1.6f * Detail);
        });
        return true;
    }

    void BuildAirport()
    {
        port?.Unload(); port = null;
        if (site != null) port = new AirportBuilder(site, field!);
    }

    public void DrawLights(Camera3D cam, double ox, double oy, double oz, bool lightsOut, double time)
    {
        if (site is not { } ap || field == null) return;
        var o = new Vector3((float)-ox, (float)(ap.Elev - oy), (float)-oz);
        Vector3 At(double a, double l, double y) { var (x, z) = ap.ToWorld(a, l); return o + new Vector3((float)x, (float)y, (float)z); }
        bool dim = !(weather!.Night || weather.Sky != Sky.Clear);
        float vis = MathF.Min(Visibility * (weather.Night ? 1.6f : 1.0f), 30000);
        byte A(int a) => (byte)(dim ? a * 0.45f : a);
        double L = ap.Length, W = ap.Width;
        Gfx.BeginGlow(cam);
        if (!lightsOut)
        {
            double step = L > 1500 ? 60 : 30;
            for (double a = 0; a <= L; a += step)
                foreach (int s in new[] { -1, 1 })
                    Gfx.Lamp(At(a, s * (W / 2 + 1), 0.5), 0.5f, a > L - 600 ? new Color(255, 190, 80, (int)A(220)) : new Color(255, 244, 220, (int)A(220)), vis);
            for (int i = -9; i <= 9; i++)
            {
                Gfx.Lamp(At(-2, i * W / 19, 0.5), 0.5f, new Color(60, 255, 110, (int)A(255)), vis);
                Gfx.Lamp(At(L + 2, i * W / 19, 0.5), 0.5f, new Color(255, 50, 40, (int)A(255)), vis);
            }
            if (!dim && ap.Surface != Surface.Carrier)
            {
                for (double a = 30; a < L; a += 30) Gfx.Lamp(At(a, 0, 0.15), 0.3f, a > L - 300 ? new Color(255, 60, 50, 200) : new Color(255, 250, 235, 170), vis);
                for (double a = 60; a < Math.Min(900, L * 0.4); a += 30) foreach (int s in new[] { -1, 1 }) for (int k = 0; k < 3; k++) Gfx.Lamp(At(a, s * (9 + k * 1.6), 0.15), 0.3f, new Color(255, 250, 235, 170), vis);
            }
            if (ap.Surface is not (Surface.Carrier or Surface.ShortStrip))
            {
                for (int d = 30; d <= 780; d += 30) for (int k = -2; k <= 2; k++) Gfx.Lamp(At(-d, k * 1.4, 1.2), 0.5f, new Color(255, 246, 226, (int)A(230)), vis);
                for (int k = -8; k <= 8; k++) Gfx.Lamp(At(-300, k * 2.0, 1.2), 0.5f, new Color(255, 246, 226, (int)A(230)), vis);
                double run = time * 2 % 1 * 780;                                          // sequenced flashers
                for (int d = 330; d <= 780; d += 30) if (Math.Abs(780 - run - d) < 30) Gfx.Lamp(At(-d, 0, 1.6), 2.4f, new Color(230, 240, 255, 255), vis);
            }
        }
        foreach (var p in port!.Lamps)
        {
            bool on = p.Kind == AirportBuilder.LampKind.Beacon ? time % 1.4 < 0.8 : weather.Night || (!dim ? false : p.Kind == AirportBuilder.LampKind.Flood);
            var q = o + p.P;
            if (on && (q - cam.Position).LengthSquared() < 49e6f) Gfx.Lamp(q, p.Size, p.C, MathF.Min(vis, 9000));
        }
        // PAPI: each unit switches between red and white at its own elevation angle
        var (ca, cl) = ap.ToRunway(cam.Position.X + ox, cam.Position.Z + oz);
        double angle = Math.Atan2(cam.Position.Y + oy - ap.Elev, Math.Max(1, ap.Aim - ca)) / Deg;
        double[] set = { 0.5, 0.17, -0.17, -0.5 };                                        // nearest unit is set highest
        if (ca < ap.Aim)
            for (int i = 0; i < 4; i++)
                Gfx.Lamp(At(ap.Aim - 1, -W / 2 - 15 - i * 9, 1.0), 1.3f, angle > ap.GlideDeg + set[i] ? new Color(255, 255, 255, 255) : new Color(255, 40, 30, 255), vis * 1.3f);
        Gfx.EndGlow();
    }

    // ---- weather ------------------------------------------------------------------------------------
    public void DrawWeather(Camera3D cam, Vector3 vel, double dt, double time, double altMsl, double groundMsl, bool inAsh)
    {
        var w = weather!;
        Flash = MathF.Max(0, Flash - (float)dt * 5);
        if (w.Sky == Sky.Storm && time > nextBolt)
        {
            nextBolt = time + 3 + rng.NextDouble() * 7; boltUntil = time + 0.22; Flash = 1; boltSeed = rng.Next();
            float a = rng.NextSingle() * MathF.Tau; boltAt = cam.Position + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * (2500 + rng.NextSingle() * 3000);
        }
        if (time < boltUntil)
        {
            var br = new Random(boltSeed);
            Gfx.BeginGlow(cam);
            var p = boltAt + new Vector3(0, 1300, 0);
            for (int i = 0; i < 70; i++) { p += new Vector3((br.NextSingle() - .5f) * 60, -32, (br.NextSingle() - .5f) * 60); Gfx.Sprite(p, 26, new Color(210, 220, 255, 200)); }
            Gfx.EndGlow();
        }

        // cumulus or a low overcast: clusters of noise-eroded puffs, wrapped around the aircraft and sorted back to front
        double deck = w.Sky switch { Sky.Storm => 750, Sky.Rain => 900, Sky.Snow => 850, Sky.Fog => 0, Sky.Ash => 2900, _ => 1500 };
        if (w.Sky != Sky.Fog && !(w.Night && w.Sky == Sky.Clear))
        {
            const float cell = 15000; float y = (float)(groundMsl + deck - altMsl), t = (float)(time * 6);
            bool fair = w.Sky is Sky.Clear or Sky.Snow;
            var shade = fair ? new Vector3(.93f, .95f, .98f) : FogColor * 0.80f + new Vector3(Flash) * 0.35f;
            sprites.Clear();
            for (int i = 0; i < puffs.Length * (0.4f + 0.2f * Gfx.Quality) * (0.5f + 0.5f * Detail); i++)
            {
                var c = puffs[i];
                float x = Wrap(c.X * cell - (float)(CloudX % cell) + t, cell), z = Wrap(c.Z * cell - (float)(CloudZ % cell), cell), size = (fair ? 230 : 480) + c.W * (fair ? 420 : 700);
                var core = new Vector3(cam.Position.X + x, y + c.Y * (fair ? 700 : 220), cam.Position.Z + z);
                if (Vector3.Dot(core - cam.Position, forward) < -size * 2) continue;
                var k = new Random(i * 77 + 5);
                for (int j = 0; j < 12; j++)
                {
                    float a = k.NextSingle() * MathF.Tau, rr = MathF.Sqrt(k.NextSingle()) * size * 1.5f, up = k.NextSingle();
                    var p = core + new Vector3(MathF.Cos(a) * rr, up * size * (fair ? 0.75f : 0.3f) * (1 - rr / size / 2), MathF.Sin(a) * rr * 0.75f);
                    float r = size * (0.42f + k.NextSingle() * 0.42f), d = Vector3.Distance(p, cam.Position);
                    float fade = Math.Clamp((cell / 2 - d) / 2600, 0, 1) * Math.Clamp((d - r * 0.35f) / (r * 0.9f), 0, 1);
                    if (fade <= 0.01f) continue;
                    float haze = 1 - MathF.Exp(-MathF.Pow(d * 1.35f / Visibility, 1.4f));
                    sprites.Add((d, p, r, Col(Vector3.Lerp(shade * (0.80f + 0.22f * up), FogColor, Math.Clamp(haze + d / 26000, 0, 1)), (fair ? 0.80f : 0.62f) * fade), i * 12 + j));
                }
            }
            sprites.Sort((a, b) => b.d.CompareTo(a.d));
            Gfx.BeginGlow(cam, true, SunDir, fair ? 0.20f : 0.16f);
            foreach (var s in sprites) Gfx.Sprite(s.p, s.r, s.c, s.v);
            Gfx.EndGlow();
        }

        bool below = altMsl < groundMsl + deck + 200;
        bool rain = w.Sky is Sky.Rain or Sky.Storm && below, snow = w.Sky == Sky.Snow && below;
        if (!rain && !snow && !inAsh) return;
        var fall = (rain ? new Vector3(0, -9, 0) : new Vector3(0, -1.6f, 0)) - vel;
        const float box = 46;
        float speed = fall.Length();
        var streak = fall * (rain ? 0.018f : 0.004f);
        if (streak.Length() > 4) streak *= 4 / streak.Length();
        var tint = inAsh ? new Color(70, 60, 54, 190) : rain ? new Color(190, 204, 216, 90) : new Color(255, 255, 255, 210);
        for (int i = 0; i < drops.Length; i++)
        {
            var d = drops[i] + fall * (float)dt / box;
            drops[i] = d = new(d.X - MathF.Floor(d.X), d.Y - MathF.Floor(d.Y), d.Z - MathF.Floor(d.Z));
            var p = cam.Position + (d - new Vector3(.5f)) * box;
            if ((p - cam.Position).LengthSquared() < 9) continue;
            Raylib.DrawLine3D(p, p + streak, tint);
        }
    }
    /// <summary>Aircraft position in world metres, so clouds drift past instead of following.</summary>
    public double CloudX, CloudZ;
    static float Wrap(float v, float m) => ((v % m) + m) % m - m / 2;
    static Color Col(Vector3 c, float a) => new((byte)Math.Clamp(c.X * 255, 0, 255), (byte)Math.Clamp(c.Y * 255, 0, 255), (byte)Math.Clamp(c.Z * 255, 0, 255), (byte)Math.Clamp(a * 255, 0, 255));

    public void Dispose() { Flush(); port?.Unload(); }
}
