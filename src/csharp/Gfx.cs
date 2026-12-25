using System.Numerics;
using System.Runtime.InteropServices;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Landingz;

/// <summary>Collects coloured triangles and uploads them as one static mesh.</summary>
public sealed unsafe class MeshBuilder
{
    /// <summary>28 bytes: position, packed normal, colour, texture coordinate.</summary>
    public struct V { public Vector3 P; public uint N; public Color C; public Vector2 T; }
    readonly List<V> verts = new();
    readonly List<int> idx = new();
    public Color Paint = Color.White;
    public int Count => idx.Count;

    /// <summary>Applied to everything added while set.</summary>
    public Matrix4x4? Xf;

    public void Vert(Vector3 p, Vector3 n, Color c, Vector2 t = default)
    {
        if (Xf is { } m) { p = Vector3.Transform(p, m); n = Vector3.TransformNormal(n, m); }
        uint k = Pack(n);
        var near = CollectionsMarshal.AsSpan(verts);                       // neighbours in a quad or tube repeat within a few vertices
        for (int i = near.Length - 1; i >= Math.Max(0, near.Length - 6); i--)
        {
            ref var q = ref near[i];
            if (q.N == k && q.P == p && q.T == t && q.C.R == c.R && q.C.G == c.G && q.C.B == c.B && q.C.A == c.A) { idx.Add(i); return; }
        }
        idx.Add(verts.Count); verts.Add(new V { P = p, N = k, C = c, T = t });
    }

    /// <summary>Signed 10-bit components.</summary>
    public static uint Pack(Vector3 n)
    {
        static uint B(float v) => (uint)(int)MathF.Round(Math.Clamp(v, -1, 1) * 511) & 1023;
        return B(n.X) | B(n.Y) << 10 | B(n.Z) << 20;
    }

    public void Tri(Vector3 a, Vector3 b, Vector3 c)
    {
        var n = Vector3.Cross(b - a, c - a);
        n = n.LengthSquared() > 1e-14f ? Vector3.Normalize(n) : Vector3.UnitY;
        Vert(a, n, Paint); Vert(b, n, Paint); Vert(c, n, Paint);
    }
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }

    /// <summary>Textured quad: a = top-left, clockwise.</summary>
    public void Screen(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0, float u1)
    {
        var n = Vector3.Normalize(Vector3.Cross(b - a, d - a));
        Vector2 ta = new(u0, 1), tb = new(u1, 1), tc = new(u1, 0), td = new(u0, 0);   // render textures are bottom-up
        Vert(a, n, Paint, ta); Vert(b, n, Paint, tb); Vert(c, n, Paint, tc);
        Vert(a, n, Paint, ta); Vert(c, n, Paint, tc); Vert(d, n, Paint, td);
    }

    public void Box(Vector3 c, Vector3 size) => Box(c, size, Quaternion.Identity);
    public void Box(Vector3 c, Vector3 size, Quaternion q)
    {
        var h = size / 2;
        Vector3 P(float x, float y, float z) => c + Vector3.Transform(new Vector3(x * h.X, y * h.Y, z * h.Z), q);
        Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1)); Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1));
        Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1)); Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1));
        Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1)); Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1));
    }

    /// <summary>Surface of revolution along Z through (z, radius) stations.</summary>
    public void Lathe(Vector3 origin, (float z, float r)[] prof, int sides = 20)
    {
        for (int i = 0; i + 1 < prof.Length; i++)
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * MathF.Tau / sides, a1 = (s + 1) * MathF.Tau / sides;
                float slope = (prof[i].r - prof[i + 1].r) / MathF.Max(MathF.Abs(prof[i + 1].z - prof[i].z), 1e-3f);
                Vector3 P(int k, float a) => origin + new Vector3(MathF.Cos(a) * prof[k].r, MathF.Sin(a) * prof[k].r, prof[k].z);
                Vector3 N(float a) => Vector3.Normalize(new Vector3(MathF.Cos(a), MathF.Sin(a), slope));
                Vector3 n0 = N(a0), n1 = N(a1);
                Vert(P(i, a0), n0, Paint); Vert(P(i + 1, a0), n0, Paint); Vert(P(i + 1, a1), n1, Paint);
                Vert(P(i, a0), n0, Paint); Vert(P(i + 1, a1), n1, Paint); Vert(P(i, a1), n1, Paint);
            }
    }

    public void Rod(Vector3 a, Vector3 b, float r, int sides = 8)
    {
        var d = Vector3.Normalize(b - a);
        var u = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
        var v = Vector3.Cross(d, u);
        for (int s = 0; s < sides; s++)
        {
            float a0 = s * MathF.Tau / sides, a1 = (s + 1) * MathF.Tau / sides;
            Vector3 n0 = u * MathF.Cos(a0) + v * MathF.Sin(a0), n1 = u * MathF.Cos(a1) + v * MathF.Sin(a1);
            Vert(a + n0 * r, n0, Paint); Vert(b + n0 * r, n0, Paint); Vert(b + n1 * r, n1, Paint);
            Vert(a + n0 * r, n0, Paint); Vert(b + n1 * r, n1, Paint); Vert(a + n1 * r, n1, Paint);
        }
    }

    public Mesh Upload()
    {
        int n = idx.Count;
        if (n == 0) return default;
        var v = CollectionsMarshal.AsSpan(verts); var ix = CollectionsMarshal.AsSpan(idx);
        if (v.Length > 65535)                                                // too many for 16-bit indices
        {
            var flat = new V[n]; for (int i = 0; i < n; i++) flat[i] = v[ix[i]];
            return Create(flat, 0, n);
        }
        var small = new ushort[n]; for (int i = 0; i < n; i++) small[i] = (ushort)ix[i];
        uint ebo; fixed (ushort* p = small) ebo = Rlgl.LoadVertexBufferElement(p, n * 2, false);
        return Create(v, ebo, n, true);
    }

    /// <summary>Raylib only tests this pointer to choose an indexed draw; the indices themselves live on the graphics side.</summary>
    static readonly ushort* Indexed = (ushort*)MemAlloc(4);

    /// <summary>Uploads without keeping a second copy in main memory. A shared index buffer (own = false) outlives the mesh.</summary>
    public static Mesh Create(ReadOnlySpan<V> v, uint ebo, int count, bool own = false)
    {
        var m = new Mesh { VertexCount = v.Length, TriangleCount = count / 3, VaoId = Rlgl.LoadVertexArray(), VboId = (uint*)MemAlloc(16 * sizeof(uint)) };
        Rlgl.EnableVertexArray(m.VaoId);
        fixed (V* p = v) m.VboId[0] = Rlgl.LoadVertexBuffer(p, v.Length * sizeof(V), false);
        const int Float = 0x1406, Byte = 0x1401, Packed = 0x8D9F;             // GL_FLOAT, GL_UNSIGNED_BYTE, GL_INT_2_10_10_10_REV
        void At(uint slot, int size, int type, bool unit, int offset) { Rlgl.SetVertexAttribute(slot, size, type, unit, sizeof(V), offset); Rlgl.EnableVertexAttribute(slot); }
        At(0, 3, Float, false, 0); At(2, 4, Packed, true, 12); At(3, 4, Byte, true, 16); At(1, 2, Float, false, 20);
        if (ebo != 0) { Rlgl.EnableVertexBufferElement(ebo); m.Indices = Indexed; if (own) m.VboId[1] = ebo; }
        Rlgl.DisableVertexArray();
        return m;
    }

    public static void Free(ref Mesh m)
    {
        if (m.VaoId == 0) return;
        m.Indices = null; UnloadMesh(m); m = default;
    }
}


/// <summary>Shared shaders, lit mesh drawing, glow sprites and scaled 2D text.</summary>
public static unsafe class Gfx
{
    static readonly Shader[] lit = new Shader[6];     // one program per surface kind: far cheaper on integrated graphics than branching
    static Shader sky, glow, puff, post;
    static int postTexel, postLimit;
    static readonly Dictionary<string, int[]> loc = new();
    static int puffSun, puffContrast;
    static Material mat;
    static Texture2D white, detail, waves, shadow;
    static uint shadowFbo;
    static int ShadowSize => Quality == 2 ? 2048 : 1024;
    /// <summary>0 low, 1 medium, 2 high.</summary>
    public static int Quality { get; private set; } = 1;
    public static readonly string[] QualityNames = { "Low", "Medium", "High" };
    /// <summary>Small or old PCs start on low, everything else on medium.</summary>
    public static int SuggestedQuality() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes < 6L << 30 || Environment.ProcessorCount <= 4 ? 0 : 1;
    public static Font Font;
    public static float S = 1;                     // 2D scale: layouts are authored on a 1600x900 canvas
    public static float Ox, Oy;                    // canvas letterbox offset
    public const int W = 1600, H = 900;
    public const int Plain = 0, Terrain = 1, Pavement = 2, Building = 3, Aircraft = 4, Foliage = 5;

    /// <summary>Loads the shaders and shadow map for a quality level; can be called again at any time.</summary>
    public static void SetQuality(int q)
    {
        foreach (var s in all) UnloadShader(s);
        if (shadowFbo != 0) { Rlgl.UnloadFramebuffer(shadowFbo); Rlgl.UnloadTexture(shadow.Id); }
        Quality = q; Res = 1; int lite = q == 0 ? 1 : 0;
        for (int i = 0; i < lit.Length; i++) lit[i] = LoadShaderFromMemory(Shaders.With(Shaders.Vs, i, lite), Shaders.With(Shaders.Fs, i, lite));
        sky = LoadShaderFromMemory(Shaders.With(Shaders.Vs, 0, lite), Shaders.With(Shaders.SkyFs, 0, lite));
        if (lit.Append(sky).Append(glow).Append(puff).Append(post).Any(s => s.Id == Rlgl.GetShaderIdDefault()))
            throw new InvalidOperationException("The graphics driver rejected the OpenGL 3.3 shaders.");
        foreach (var s in all = lit.Append(sky).ToArray())
        {
            s.Locs[(int)ShaderLocationIndex.MatrixModel] = GetShaderLocation(s, "matModel");
            s.Locs[(int)ShaderLocationIndex.MapMetalness] = GetShaderLocation(s, "detail");
            s.Locs[(int)ShaderLocationIndex.MapNormal] = GetShaderLocation(s, "waves");
            s.Locs[(int)ShaderLocationIndex.MapRoughness] = GetShaderLocation(s, "shadowMap");
        }
        foreach (var n in new[] { "flex", "bias", "squash", "sunDir", "sunCol", "sunGlow", "ambient", "fogCol", "zenith", "camPos", "origin", "fogDensity", "night", "emissive", "wet", "time",
                                      "lampPos", "lampDir", "lampOn", "field", "fieldBox", "land", "lightVP", "shadowOn", "depthPass", "cover", "gloom", "drift" })
            loc[n] = all.Select(s => GetShaderLocation(s, n)).ToArray();
        shadowFbo = Rlgl.LoadFramebuffer();
        shadow = new Texture2D { Id = Rlgl.LoadTextureDepth(ShadowSize, ShadowSize, false), Width = ShadowSize, Height = ShadowSize, Mipmaps = 1 };
        Rlgl.FramebufferAttach(shadowFbo, shadow.Id, FramebufferAttachType.Depth, FramebufferAttachTextureType.Texture2D, 0);
        shadowsWork = Rlgl.FramebufferComplete(shadowFbo);
        Rlgl.DisableFramebuffer();
        last.Clear();
        foreach (var n in new[] { "lampOn", "flex", "bias", "squash", "emissive", "wet", "shadowOn", "depthPass", "night" }) Set(n, 0f);
        Studio();
    }

    public static void Init(int quality)
    {
        glow = LoadShaderFromMemory(Shaders.GlowVs, Shaders.GlowFs); puff = LoadShaderFromMemory(Shaders.GlowVs, Shaders.PuffFs); post = LoadShaderFromMemory(null, Shaders.PostFs);
        postTexel = GetShaderLocation(post, "texel"); postLimit = GetShaderLocation(post, "limit");
        SetQuality(quality);
        puffSun = GetShaderLocation(puff, "sunView"); puffContrast = GetShaderLocation(puff, "contrast");
        (detail, waves) = NoiseTextures();
        mat = LoadMaterialDefault();
        white = mat.Maps[(int)MaterialMapIndex.Albedo].Texture;
        mat.Maps[(int)MaterialMapIndex.Metalness].Texture = detail;
        mat.Maps[(int)MaterialMapIndex.Normal].Texture = waves;


        int[] cps = Enumerable.Range(32, 95).Append(0xB0).Append(0x2605).ToArray();
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        string? file = new[] { "bahnschrift.ttf", "segoeui.ttf", "arial.ttf" }.Select(f => Path.Combine(dir, f)).FirstOrDefault(File.Exists);
        Font = file != null ? LoadFontEx(file, 56, cps, cps.Length) : GetFontDefault();
        SetTextureFilter(Font.Texture, TextureFilter.Bilinear);
    }

    /// <summary>Drivers compile shaders on first use, so use each one behind the loading text.</summary>
    public static void WarmUp()
    {
        var cube = GenMeshCube(1, 1, 1); var cam = new Camera3D(new(0, 0, 5), Vector3.Zero, Vector3.UnitY, 50, CameraProjection.Perspective);
        for (int pass = 0; pass < 3; pass++)
        {
            BeginDrawing(); ClearBackground(Theme.Back); BeginMode3D(cam);
            for (int m = 0; m < lit.Length; m++) Draw(cube, Matrix4x4.CreateScale(0.01f), null, null, m);
            BeginGlow(cam); Sprite(Vector3.Zero, 0.01f, Color.White); EndGlow(); BeginGlow(cam, true, Vector3.UnitY); Sprite(Vector3.Zero, 0.01f, Color.White); EndGlow();
            EndMode3D(); ClearBackground(Theme.Back); Text(Identity.Name, 800, 400, 60, Theme.Text, 0.5f); Text("Building aircraft and maps", 800, 480, 24, Theme.Dim, 0.5f); EndDrawing();
        }
        UnloadMesh(cube);
    }

    /// <summary>Neutral sky for menus that do not render the world.</summary>
    public static void Studio()
    {
        Set("zenith", new Vector3(.10f, .14f, .19f)); Set("sunGlow", Vector3.Zero); Set("shadowOn", 0f); Set("wet", 0f);
    }

    // ---- procedural textures: tileable fractal noise and the slopes of a wave field ------------------
    static (Texture2D, Texture2D) NoiseTextures()
    {
        const int N = 512;
        static float Fbm(float x, float y, int cells, int octaves, int seed)
        {
            float sum = 0, amp = 0.5f, tot = 0;
            for (int o = 0; o < octaves; o++, cells *= 2, amp *= 0.55f)
            {
                float fx = x * cells, fy = y * cells; int ix = (int)fx, iy = (int)fy; float tx = fx - ix, ty = fy - iy;
                tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
                float R(int a, int b)
                {
                    uint h = (uint)((a % cells) * 374761393 + (b % cells) * 668265263 + (seed + o) * 1442695041);
                    h = (h ^ h >> 13) * 1274126177; return (h ^ h >> 16) / 4294967295f;
                }
                sum += amp * ((R(ix, iy) * (1 - tx) + R(ix + 1, iy) * tx) * (1 - ty) + (R(ix, iy + 1) * (1 - tx) + R(ix + 1, iy + 1) * tx) * ty); tot += amp;
            }
            return sum / tot;
        }
        var a = new Color[N * N]; var b = new Color[N * N]; var wave = new float[N * N];
        static byte B(float v) => (byte)Math.Clamp(v * 255, 0, 255);
        static float Stretch(float v) => Math.Clamp((v - 0.5f) * 1.7f + 0.5f, 0, 1);
        Parallel.For(0, N, y =>
        {
            for (int x = 0; x < N; x++)
            {
                float u = x / (float)N, v = y / (float)N;
                float clump = 1 - MathF.Abs(2 * Fbm(u, v, 24, 3, 40) - 1);
                a[y * N + x] = new Color(B(Stretch(Fbm(u, v, 5, 6, 1))), B(Fbm(u, v, 128, 2, 20)), B(Stretch(clump * clump)), B(Stretch(Fbm(u, v, 9, 5, 60))));
                wave[y * N + x] = 1 - MathF.Abs(2 * Fbm(u, v, 10, 5, 80) - 1);
            }
        });
        Parallel.For(0, N, y =>
        {
            for (int x = 0; x < N; x++)
            {
                float dx = wave[y * N + (x + 1) % N] - wave[y * N + (x + N - 1) % N], dy = wave[(y + 1) % N * N + x] - wave[(y + N - 1) % N * N + x];
                b[y * N + x] = new Color(B(0.5f + dx * 4), B(0.5f + dy * 4), B(wave[y * N + x]), (byte)255);
            }
        });
        static Texture2D Load(Color[] px)
        {
            fixed (Color* p = px)
            {
                var t = LoadTextureFromImage(new Image { Data = p, Width = N, Height = N, Mipmaps = 1, Format = PixelFormat.UncompressedR8G8B8A8 });
                GenTextureMipmaps(ref t); SetTextureFilter(t, TextureFilter.Anisotropic4X); SetTextureWrap(t, TextureWrap.Repeat);
                return t;
            }
        }
        return (Load(a), Load(b));
    }

    static Shader[] all = Array.Empty<Shader>();
    static readonly Dictionary<string, Vector4> last = new();
    static void Each<T>(string name, T v, Vector4 key, ShaderUniformDataType type) where T : unmanaged
    {
        if (last.TryGetValue(name, out var was) && was == key) return;       // most values repeat every frame
        last[name] = key;
        var at = loc[name];
        for (int i = 0; i < all.Length; i++) if (at[i] >= 0) SetShaderValue(all[i], at[i], v, type);
    }
    public static void Set(string name, float v) => Each(name, v, new Vector4(v, 0, 0, 0), ShaderUniformDataType.Float);
    public static void Set(string name, Vector2 v) => Each(name, v, new Vector4(v, 0, 0), ShaderUniformDataType.Vec2);
    public static void Set(string name, Vector3 v) => Each(name, v, new Vector4(v, 0), ShaderUniformDataType.Vec3);
    public static void Set(string name, Vector4 v) => Each(name, v, v, ShaderUniformDataType.Vec4);

    // ---- the 3D picture: drawn at a resolution the PC can afford, smoothed and enlarged behind the sharp 2D layer --------
    static RenderTexture2D scene;
    static int viewW, viewH;
    /// <summary>Extra scale, 0.7 to 1, lowered while frames run long.</summary>
    public static float Res = 1;
    public static void Begin3D(Camera3D cam, Color clear)
    {
        int w = Math.Max(1, GetRenderWidth()), h = Math.Max(1, GetRenderHeight());
        float k = MathF.Min(1, MathF.Sqrt((Quality switch { 0 => 0.60e6f, 1 => 1.15e6f, _ => 1e9f }) / ((float)w * h)));
        int tw = Math.Max(16, (int)(w * k)), th = Math.Max(16, (int)(h * k));
        if (scene.Id == 0 || scene.Texture.Width != tw || scene.Texture.Height != th)
        {
            if (scene.Id != 0) UnloadRenderTexture(scene);
            scene = LoadRenderTexture(tw, th); SetTextureFilter(scene.Texture, TextureFilter.Bilinear); SetTextureWrap(scene.Texture, TextureWrap.Clamp);
        }
        float r = MathF.Round(Math.Clamp(Res, 0.7f, 1) * 20) / 20;
        viewW = (int)(tw * r); viewH = (int)(th * r);
        BeginTextureMode(scene); ClearBackground(clear); Rlgl.Viewport(0, 0, viewW, viewH);
        BeginMode3D(cam);
    }
    public static void End3D()
    {
        EndMode3D(); EndTextureMode();
        var size = new Vector2(scene.Texture.Width, scene.Texture.Height);
        SetShaderValue(post, postTexel, Vector2.One / size, ShaderUniformDataType.Vec2);
        SetShaderValue(post, postLimit, (new Vector2(viewW, viewH) - new Vector2(0.5f)) / size, ShaderUniformDataType.Vec2);
        BeginShaderMode(post);
        DrawTexturePro(scene.Texture, new Rectangle(0, 0, viewW, -viewH), new Rectangle(0, 0, GetScreenWidth(), GetScreenHeight()), Vector2.Zero, 0, Color.White);
        EndShaderMode();
    }

    /// <summary>Hands memory used while loading back to Windows.</summary>
    public static void Tidy()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
    }

    /// <summary>Raylib stores matrices column-major; System.Numerics is row-vector, so transpose on the way in.</summary>
    public static void Draw(Mesh m, Matrix4x4 world, Color? tint = null, Texture2D? tex = null, int mode = Plain)
    {
        if (m.VertexCount == 0) return;
        mat.Shader = lit[mode];
        mat.Maps[(int)MaterialMapIndex.Albedo].Color = tint ?? Color.White;
        mat.Maps[(int)MaterialMapIndex.Albedo].Texture = tex ?? white;
        DrawMesh(m, mat, Matrix4x4.Transpose(world));
    }
    public static void DrawSky(Mesh dome, Matrix4x4 world)
    {
        mat.Shader = sky;
        DrawMesh(dome, mat, Matrix4x4.Transpose(world));
    }

    // ---- sun shadows: one map that follows the aircraft ---------------------------------------------
    static bool shadowsWork;
    public static void ShadowPass(Vector3 sunDir, Vector3 centre, float radius, Action draw)
    {
        if (!shadowsWork) return;
        mat.Maps[(int)MaterialMapIndex.Roughness].Texture = white;
        Set("depthPass", 1f); Set("shadowOn", 0f);
        Rlgl.DrawRenderBatchActive();
        Rlgl.EnableFramebuffer(shadowFbo); Rlgl.Viewport(0, 0, ShadowSize, ShadowSize);
        Rlgl.EnableDepthMask(); Rlgl.ClearScreenBuffers();
        Rlgl.EnableDepthTest();
        var view = Matrix4x4.CreateLookAt(centre + sunDir * 2000, centre, MathF.Abs(sunDir.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY);
        float far = 5000, near = 10;                                   // OpenGL clip space runs from -1 to 1
        var proj = new Matrix4x4(1 / radius, 0, 0, 0, 0, 1 / radius, 0, 0, 0, 0, -2 / (far - near), 0, 0, 0, -(far + near) / (far - near), 1);
        var oldV = Rlgl.GetMatrixModelview(); var oldP = Rlgl.GetMatrixProjection();
        Rlgl.SetMatrixModelView(Matrix4x4.Transpose(view)); Rlgl.SetMatrixProjection(Matrix4x4.Transpose(proj));
        draw();
        Rlgl.SetMatrixModelView(oldV); Rlgl.SetMatrixProjection(oldP);
        Rlgl.DisableFramebuffer(); Rlgl.Viewport(0, 0, GetRenderWidth(), GetRenderHeight());
        mat.Maps[(int)MaterialMapIndex.Roughness].Texture = shadow;
        for (int i = 0; i < all.Length; i++) if (loc["lightVP"][i] >= 0) SetShaderValueMatrix(all[i], loc["lightVP"][i], Matrix4x4.Transpose(view * proj));
        Set("depthPass", 0f); Set("shadowOn", 1f);
    }

    // ---- camera-facing sprites -----------------------------------------------------------------
    static Vector3 right, up, eye;
    public static void BeginGlow(Camera3D cam, bool soft = false, Vector3 sunDir = default, float contrast = 0)
    {
        var f = Vector3.Normalize(cam.Target - cam.Position);
        right = Vector3.Normalize(Vector3.Cross(f, cam.Up)); up = Vector3.Cross(right, f); eye = cam.Position;
        if (soft)
        {
            SetShaderValue(puff, puffSun, new Vector3(Vector3.Dot(sunDir, right), Vector3.Dot(sunDir, up), -Vector3.Dot(sunDir, f)), ShaderUniformDataType.Vec3);
            SetShaderValue(puff, puffContrast, contrast, ShaderUniformDataType.Float);
        }
        BeginShaderMode(soft ? puff : glow);
        BeginBlendMode(soft ? BlendMode.Alpha : BlendMode.Additive);
        Rlgl.DisableDepthMask();
        Rlgl.SetTexture(soft ? detail.Id : 0);
        Rlgl.Begin(DrawMode.Quads);
    }
    public static void Sprite(Vector3 p, float r, Color c, int variant = 0)
    {
        Rlgl.CheckRenderBatchLimit(4);
        Vector3 a = right * r, b = up * r;
        float u = variant % 64 * 2, v = variant / 64 * 2;
        Rlgl.Color4ub(c.R, c.G, c.B, c.A);
        Rlgl.TexCoord2f(u, v + 1); V(p - a + b); Rlgl.TexCoord2f(u, v); V(p - a - b);
        Rlgl.TexCoord2f(u + 1, v); V(p + a - b); Rlgl.TexCoord2f(u + 1, v + 1); V(p + a + b);
        static void V(Vector3 v) => Rlgl.Vertex3f(v.X, v.Y, v.Z);
    }
    /// <summary>A lamp that keeps a minimum on-screen size with distance.</summary>
    public static void Lamp(Vector3 p, float size, Color c, float visibility)
    {
        float d = Vector3.Distance(p, eye);
        float k = MathF.Exp(-MathF.Pow(d / visibility, 1.2f) * 1.6f);
        if (k < 0.01f) return;
        Sprite(p, MathF.Max(size, d * 0.0017f), c with { A = (byte)(c.A * k) });
    }
    public static void EndGlow()
    {
        Rlgl.End();
        Rlgl.SetTexture(0);
        Rlgl.DrawRenderBatchActive();
        Rlgl.EnableDepthMask();
        EndBlendMode();
        EndShaderMode();
    }

    // ---- 2D canvas -----------------------------------------------------------------------------
    public static void Layout()
    {
        float w = GetScreenWidth(), h = GetScreenHeight();
        S = MathF.Min(w / W, h / H); Ox = (w - W * S) / 2; Oy = (h - H * S) / 2;
    }
    public static Vector2 Mouse => new((GetMouseX() - Ox) / S, (GetMouseY() - Oy) / S);
    public static Rectangle R(float x, float y, float w, float h) => new(Ox + x * S, Oy + y * S, w * S, h * S);
    public static Vector2 P(float x, float y) => new(Ox + x * S, Oy + y * S);

    public static float Measure(string t, float size) => MeasureTextEx(Font, t, size * S, 0).X / S;
    /// <summary>align: 0 left, 0.5 centre, 1 right.</summary>
    public static void Text(string t, float x, float y, float size, Color c, float align = 0)
    {
        if (align != 0) x -= Measure(t, size) * align;
        var p = P(x, y);
        DrawTextEx(Font, t, new Vector2(MathF.Round(p.X), MathF.Round(p.Y)), size * S, 0, c);
    }
    public static void Fill(float x, float y, float w, float h, Color c) => DrawRectangleRec(R(x, y, w, h), c);
    public static void Frame(float x, float y, float w, float h, Color c, float t = 1.5f) => DrawRectangleLinesEx(R(x, y, w, h), MathF.Max(1, t * S), c);
    public static void Line(float x0, float y0, float x1, float y1, Color c, float t = 2) => DrawLineEx(P(x0, y0), P(x1, y1), MathF.Max(1, t * S), c);
    public static bool Hover(float x, float y, float w, float h)
    {
        var m = Mouse;
        return m.X >= x && m.X < x + w && m.Y >= y && m.Y < y + h;
    }
    public static bool Clicked(float x, float y, float w, float h) => Hover(x, y, w, h) && IsMouseButtonPressed(MouseButton.Left);

    public static bool Button(string label, float x, float y, float w, float h, bool enabled = true, bool primary = false)
    {
        bool hot = enabled && Hover(x, y, w, h);
        var fill = !enabled ? Theme.Panel : primary ? (hot ? Theme.AmberHot : Theme.Amber) : hot ? Theme.PanelHot : Theme.Panel;
        Fill(x, y, w, h, fill);
        if (!primary) Frame(x, y, w, h, hot ? Theme.Amber : Theme.Edge);
        Text(label, x + w / 2, y + h / 2 - h * 0.25f, h * 0.48f, !enabled ? Theme.Faint : primary ? Theme.Ink : Theme.Text, 0.5f);
        bool hit = hot && IsMouseButtonPressed(MouseButton.Left);
        if (hit) Sfx.Play(Sfx.Fx.Click);
        return hit;
    }
    /// <summary>A labelled on/off switch. Returns true when it was just changed.</summary>
    public static bool Toggle(string label, string note, float x, float y, float w, float h, ref bool on)
    {
        bool hot = Hover(x, y, w, h);
        Fill(x, y, w, h, hot ? Theme.PanelHot : Theme.Panel); Frame(x, y, w, h, hot ? Theme.Amber : Theme.Edge);
        Text(label, x + 16, y + 9, 23, Theme.Text); Text(note, x + 16, y + 36, 16, Theme.Dim);
        float sx = x + w - 68, sy = y + h / 2 - 13;
        Fill(sx, sy, 52, 26, on ? Theme.Green : new Color(48, 62, 73, 255)); Fill(on ? sx + 28 : sx + 3, sy + 3, 21, 20, on ? Theme.Ink : Theme.Dim);
        if (!hot || !IsMouseButtonPressed(MouseButton.Left)) return false;
        on = !on; Sfx.Play(Sfx.Fx.Click);
        return true;
    }
    public static Color Fade(Color c, float a) => c with { A = (byte)(c.A * Math.Clamp(a, 0, 1)) };
}

/// <summary>Night-ops flight deck palette: warm annunciator amber for actions, avionics colours only for avionics meanings.</summary>
public static class Theme
{
    public static readonly Color Ink = new(14, 20, 26, 255), Back = new(17, 25, 33, 255), Panel = new(26, 37, 47, 235), PanelHot = new(38, 54, 67, 245);
    public static readonly Color Edge = new(64, 84, 99, 255), Text = new(226, 233, 236, 255), Dim = new(152, 170, 181, 255), Faint = new(92, 109, 121, 255);
    public static readonly Color Amber = new(255, 176, 46, 255), AmberHot = new(255, 199, 97, 255);
    public static readonly Color Magenta = new(255, 84, 214, 255), Cyan = new(72, 209, 236, 255), Green = new(74, 222, 128, 255), Red = new(255, 82, 72, 255);
    public static Color Of(Tone t) => t switch { Tone.Good => Green, Tone.Caution => Amber, Tone.Warning => Red, _ => Text };
}
