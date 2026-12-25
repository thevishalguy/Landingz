using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Raylib_cs;

namespace Landingz;

/// <summary>One aircraft type, drawn from the file tools/convert.py makes out of the supplied 3D model. Body axes: nose -Z, up +Y, origin at the centre of gravity.</summary>
public sealed unsafe class AircraftModel
{
    static readonly string[] Files = { "747", "a380", "a350", "777", "787" };
    static readonly float[] Doors = { 8.6f, 5.9f, 6.3f, 6.4f, 6.6f };                      // first left door behind the nose

    enum Kind { Body, NoseGear, MainGear, Doors, Flap, Spoiler, OuterSpoiler, Aileron, Flaperon, Elevator, Rudder, Slat, Steer, OpenDoors }
    // engine centre right of the nose axis and above the ground, spinner tip and fan behind the nose, fan radius; outer engines after inner ones
    static readonly (float x, float y, float tip, float fan, float r)[][] Inlets =
    {
        new[] { (11.27f, 2.41f, 26.35f, 26.68f, 1.22f), (19.74f, 3.37f, 34.41f, 34.74f, 1.22f) }, new[] { (14.64f, 3.15f, 24.0f, 24.62f, 1.40f), (25.45f, 4.12f, 31.07f, 31.68f, 1.40f) },
        new[] { (10.11f, 3.19f, 22.19f, 23.15f, 1.50f) }, new[] { (9.67f, 3.10f, 21.16f, 21.70f, 1.66f) }, new[] { (9.80f, 2.89f, 22.37f, 22.80f, 1.40f) }
    };
    record struct Piece(Kind Kind, Vector3 At, Vector3 Axis, Mesh Mesh);
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Point { public short X, Y, Z; public ushort U, V; public sbyte Nx, Ny, Nz; public Color C; public byte Pad; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Header { public int Magic; public float NoseZ, TailZ, CentreY, FuseW, FuseH; public Vector3 Tip; public int Width, Height, Mips, Pieces; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Entry { public int Kind; public Vector3 At, Axis; public int Points, Tris; }

    public readonly int Id;
    public readonly AircraftProfile Ac;
    readonly Header head;
    Piece[]? pieces;
    Texture2D skin;
    Mesh[] fans = Array.Empty<Mesh>();

    public float NoseZ => head.NoseZ;
    public float TailZ => head.TailZ;
    public float CentreY => head.CentreY;
    public float FuseW => head.FuseW;
    public float FuseH => head.FuseH;
    public Vector3 Tip => head.Tip;                                 // right wing tip
    public float DoorZ => NoseZ + Doors[Id];

    public AircraftModel(int id)
    {
        Id = id; Ac = Native.Profile(id);
        using var s = Open(); head = Read<Header>(s);
        if (head.Magic != 0x31305A4C) throw new InvalidDataException($"The model of the {Hangar.Names[id]} is damaged.");
    }

    Stream Open() => new ZLibStream(typeof(AircraftModel).Assembly.GetManifestResourceStream(Files[Id] + ".bin") ?? throw new InvalidDataException($"The model of the {Hangar.Names[Id]} is missing."), CompressionMode.Decompress);
    static T Read<T>(Stream s) where T : unmanaged { T v; s.ReadExactly(new Span<byte>(&v, sizeof(T))); return v; }
    static T[] Read<T>(Stream s, int n) where T : unmanaged { var v = new T[n]; s.ReadExactly(MemoryMarshal.AsBytes(v.AsSpan())); return v; }

    /// <summary>Uploaded the first time this aircraft is shown.</summary>
    Piece[] Build()
    {
        using var s = Open(); Read<Header>(s); var list = Read<Entry>(s, head.Pieces); int size = 0;
        for (int i = 0; i < head.Mips; i++) size += Math.Max(4, head.Width >> i) * Math.Max(4, head.Height >> i) / 2;
        fixed (byte* p = Read<byte>(s, size)) skin = Raylib.LoadTextureFromImage(new Image { Data = p, Width = head.Width, Height = head.Height, Mipmaps = head.Mips, Format = PixelFormat.CompressedDxt1Rgb });
        Raylib.SetTextureFilter(skin, TextureFilter.Anisotropic4X);
        fans = Inlets[Id].Select(q => Fan(q.fan - q.tip, q.r)).ToArray();
        return list.Select(e =>
        {
            var v = Array.ConvertAll(Read<Point>(s, e.Points), q => new MeshBuilder.V { P = new Vector3(q.X, q.Y, q.Z) * (45f / 32767), N = MeshBuilder.Pack(new Vector3(q.Nx, q.Ny, q.Nz) / 120f), C = q.C, T = new Vector2(q.U, q.V) / 65535f });
            uint ebo; fixed (ushort* q = Read<ushort>(s, e.Tris * 3)) ebo = Rlgl.LoadVertexBufferElement(q, e.Tris * 6, false);
            return new Piece((Kind)e.Kind, e.At, e.Axis, MeshBuilder.Create(v, ebo, e.Tris * 3, true));
        }).ToArray();
    }

    /// <summary>Fan and spinner around the engine axis, spinner tip at the origin. The white mark shows that it turns.</summary>
    static Mesh Fan(float depth, float r)
    {
        const int n = 24; float hub = r * 0.32f; var b = new MeshBuilder { Paint = new Color(24, 25, 28, 255) };
        b.Lathe(new(0, 0, depth), new[] { (0f, r), (0.02f, 0.01f) }, 32);
        for (int i = 0; i < n; i++)
        {
            Vector3 At(float rad, float turn, float z) { float a = (i + turn) * MathF.Tau / n; return new(MathF.Cos(a) * rad, MathF.Sin(a) * rad, z); }
            b.Paint = new Color(104, 108, 114, 255); float back = depth - 0.03f;
            for (int k = 0; k < 3; k++) { float p = k / 3f, q = (k + 1) / 3f; b.Quad(At(Single.Lerp(hub, r, p), 0.5f * p, back - 0.16f), At(Single.Lerp(hub, r, q), 0.5f * q, back - 0.16f + 0.05f * q), At(Single.Lerp(hub, r, q), 0.5f * q + 0.62f, back), At(Single.Lerp(hub, r, p), 0.5f * p + 0.62f, back)); }
        }
        b.Paint = new Color(58, 61, 66, 255); b.Lathe(new(0, 0, -0.06f), new[] { (0f, 0.02f), (0.08f, hub * 0.42f), (depth * 0.5f, hub * 0.85f), (depth, hub * 1.05f) }, 20);
        b.Paint = new Color(236, 238, 240, 255);
        for (int i = 0; i < 9; i++)
        {
            Vector3 On(float t, float w) { float a = t * 4.2f, z = -0.06f + 0.08f + t * (depth * 0.5f - 0.08f), rad = Single.Lerp(hub * 0.42f, hub * 0.85f, t) + w * 0.07f; return new(MathF.Cos(a) * rad, MathF.Sin(a) * rad, z - 0.03f); }
            b.Quad(On(i / 9f, 0), On((i + 1) / 9f, 0), On((i + 1) / 9f, 1), On(i / 9f, 1));
        }
        return b.Upload();
    }

    /// <summary>Front of engine i.</summary>
    public Vector3 EnginePos(int i)
    {
        bool outer = Ac.Engines == 4 && i is 0 or 3; float x = (float)(outer ? Ac.EngineArmOuter : Ac.EngineArmInner) * (i < Ac.Engines / 2 ? -1 : 1);
        var (y, back) = Id switch { 0 => outer ? (3.4f, 33.1f) : (2.4f, 25.1f), 1 => outer ? (4.2f, 30.5f) : (3.2f, 23.4f), 2 => (2.4f, 21.9f), 3 => (3.1f, 21.2f), _ => (2.8f, 22.3f) };
        return new Vector3(x, y - (float)Ac.GearHeight, NoseZ + back);
    }

    /// <summary>Positions of everything that moves. Flaps and Steer in degrees; Aileron, Elevator and Rudder from -1 to 1 (right, nose up, right); the rest 0 to 1 or metres. Fans: turns of each fan, null leaves them out.</summary>
    public struct Pose { public float Flaps, Spoilers, Aileron, Elevator, Rudder, Steer, Gear, NoseComp, MainComp, Flex, Ias; public float[]? Fans; }

    public void Draw(Matrix4x4 world, Pose p, Color? tint = null)
    {
        pieces ??= Build();
        const float Deg = MathF.PI / 180;
        // flaps first run aft with little deflection, then turn down; slats lead, so the wing is ready before the flaps
        float turn = p.Flaps < 15 ? p.Flaps * 0.8f : 12 + (p.Flaps - 15) * 1.4f, run = MathF.Min(1, p.Flaps / 22), slat = p.Flaps < 15 ? p.Flaps / 15 * 0.75f : 0.75f + (p.Flaps - 15) / 60;
        float low = p.Flaps > 2 ? 1 : 1 - (float)Units.Smooth(240, 270, p.Ias), droop = Id == 0 ? 0 : MathF.Min(1, p.Flaps / 15);          // outer ailerons lock at speed; the newer types droop theirs with the flaps
        float fold = (1 - p.Gear) * 88 * Deg; var nose = pieces.First(q => q.Kind == Kind.NoseGear);
        static Matrix4x4 About(Vector3 at, Vector3 axis, float angle, Vector3 slide = default) => Matrix4x4.CreateTranslation(-at) * Matrix4x4.CreateFromAxisAngle(axis, angle) * Matrix4x4.CreateTranslation(at + slide);
        foreach (var q in pieces)
        {
            float side = MathF.Sign(q.At.X), outer = MathF.Abs(q.At.X) > 10 ? 0.72f : 1, up = p.Spoilers * 60 + (q.Kind == Kind.OuterSpoiler ? MathF.Max(0, side * p.Aileron - 0.15f) * 30 : 0);
            bool gear = q.Kind is Kind.NoseGear or Kind.MainGear or Kind.Steer or Kind.OpenDoors;
            if (gear ? p.Gear <= 0.02f : q.Kind == Kind.Doors ? p.Gear > 0.02f : q.Kind is Kind.Spoiler or Kind.OuterSpoiler && up < 0.5f) continue;
            Gfx.Set("flex", gear || q.Kind == Kind.Doors ? 0 : p.Flex);
            Gfx.Draw(q.Mesh, q.Kind switch
            {
                Kind.NoseGear => About(q.At, q.Axis, fold, new(0, p.NoseComp, 0)), Kind.MainGear => About(q.At, q.Axis, fold, new(0, p.MainComp, 0)),
                Kind.Steer => About(q.At, q.Axis, -p.Steer * Deg) * About(nose.At, nose.Axis, fold, new(0, p.NoseComp, 0)),
                Kind.Flap => About(q.At, q.Axis, turn * Deg, new Vector3(0, -0.10f, 1.25f) * run * outer), Kind.Slat => About(q.At, q.Axis, -slat * 24 * Deg, new Vector3(0, -0.20f, -0.40f) * slat * outer),
                Kind.Spoiler or Kind.OuterSpoiler => About(q.At, q.Axis, -MathF.Min(up, 60) * Deg),
                Kind.Aileron => About(q.At, q.Axis, (droop * 8 - side * p.Aileron * 20 * low) * Deg), Kind.Flaperon => About(q.At, q.Axis, ((Id == 0 ? 0 : turn * 0.7f) - side * p.Aileron * 14) * Deg),
                Kind.Elevator => About(q.At, q.Axis, -p.Elevator * 24 * Deg), Kind.Rudder => About(q.At, q.Axis, p.Rudder * 28 * Deg), _ => Matrix4x4.Identity
            } * world, tint, skin, Gfx.Aircraft);
        }
        Gfx.Set("flex", 0f);
        if (p.Fans == null) return;
        for (int i = 0; i < Ac.Engines; i++)
        {
            bool outside = Ac.Engines == 4 && i is 0 or 3; int k = outside ? 1 : 0, side = i < Ac.Engines / 2 ? -1 : 1; var e = Inlets[Id][k]; float bend = e.x / 30;
            Gfx.Draw(fans[k], Matrix4x4.CreateRotationZ(-p.Fans[i] * MathF.Tau) * Matrix4x4.CreateTranslation(side * e.x, e.y - (float)Ac.GearHeight + p.Flex * bend * bend, NoseZ + e.tip) * world, tint);
        }
    }
}
