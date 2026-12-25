using System.Numerics;
using Raylib_cs;
using static Landingz.Units;

namespace Landingz;

/// <summary>The fuel for one leg, typed or stepped in tons.</summary>
public sealed class FuelEntry
{
    string text = "", key = ""; double least, room, planned;
    /// <summary>Fuel to load in kg, always within what is aboard and what the aircraft can carry.</summary>
    public double Kg { get; private set; }

    /// <param name="aboard">Fuel already in the tanks, in kg.</param>
    public void For(string id, Route leg, AircraftProfile ac, double aboard = 0)
    {
        if (key == id) return;
        key = id; room = Math.Min(ac.FuelCapacity, ac.Mtow - ac.Zfw); least = Math.Clamp(aboard, 1000, room); planned = Math.Max(least, leg.FuelKg); Set(planned);
    }
    void Set(double kg) { Kg = Clamp(kg, least, room); text = (Kg / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }
    public void Type(char c)
    {
        if (c == '\b') { if (text.Length > 0) text = text[..^1]; }
        else if (text.Length < 5 && (char.IsAsciiDigit(c) || (c == '.' && !text.Contains('.')))) text += c;
        Kg = Clamp(double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t) ? t * 1000 : 0, least, room);
    }
    public string? Note(string to) => text.Length == 0 || Math.Abs(Kg / 1000 - (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t) ? t : 0)) > 0.06 ? $"Between {least / 1000:0.0} and {room / 1000:0.0} t fits: {Kg / 1000:0.0} t will be loaded"
        : Kg < planned - 60 ? $"{to} needs {planned / 1000:0.0} t with reserve: you may run dry" : null;

    /// <summary>The box takes the number keys while it is on screen.</summary>
    public void Draw(float x, float y, string to)
    {
        for (int c; (c = Raylib.GetCharPressed()) != 0;) Type((char)c);
        if (Raylib.IsKeyPressed(KeyboardKey.Backspace) || Raylib.IsKeyPressedRepeat(KeyboardKey.Backspace)) Type('\b');
        Gfx.Text($"Fuel to {to} (tons)", x, y + 9, 20, Theme.Dim);
        if (Gfx.Button("-", x + 178, y, 36, 38)) Set(Kg - 1000);
        Gfx.Fill(x + 220, y, 104, 38, new Color(16, 24, 31, 255)); Gfx.Frame(x + 220, y, 104, 38, Theme.Amber); Gfx.Text(text + (Raylib.GetTime() % 1 < 0.5 ? "|" : ""), x + 232, y + 7, 25, Theme.Text);
        if (Gfx.Button("+", x + 330, y, 36, 38)) Set(Kg + 1000);
        if (Gfx.Button("Planned", x + 376, y, 96, 38)) Set(planned);
        string? note = Note(to); Gfx.Text(note ?? $"Planned {planned / 1000:0.0} t, tanks take {room / 1000:0.0} t", x, y + 46, 18, note != null ? Theme.Amber : Theme.Faint);
    }
}

/// <summary>Aircraft selection: rotating model, comparison bars and runway warnings.</summary>
public sealed class Hangar
{
    public static readonly string[] Names = { "Boeing 747-400", "Airbus A380-800", "Airbus A350-900", "Boeing 777-200LR", "Boeing 787-9" };
    static readonly string[] Lines =
    {
        "Queen of the Skies. Heavy, fast over the threshold, steady in a crosswind.",
        "Superjumbo. The most inertia and the longest stop in the fleet.",
        "Fly-by-wire twin. Quick to answer and hard to stall.",
        "Two enormous engines. Losing one swings the nose hard.",
        "Light composite twin. The slowest approach and the fastest roll.",
    };
    public static readonly string[] CockpitLines =
    {
        "Upper-deck view, brown and tan, control yoke", "Six-pane panorama, sidestick", "Black-mask windscreen, 85\u00B0 view, sidestick",
        "Long nose ahead of the gear, control yoke", "Four tall panes, twin head-up combiners"
    };

    public int Selected;
    /// <summary>Fuel for the first leg of a trip.</summary>
    public readonly FuelEntry Fuel = new();
    readonly AircraftModel[] models;
    readonly Mesh floor;
    float spin = 0.7f;

    public Hangar(AircraftModel[] models)
    {
        this.models = models;
        var b = new MeshBuilder();
        for (int i = 0; i < 48; i++)
        {
            float a0 = i * MathF.Tau / 48, a1 = (i + 1) * MathF.Tau / 48;
            Vector3 P(float a, float r) => new(MathF.Cos(a) * r, 0, MathF.Sin(a) * r);
            b.Paint = new Color(48, 58, 68, 255); b.Tri(Vector3.Zero, P(a0, 46), P(a1, 46));
            b.Paint = i % 4 == 0 ? new Color(255, 176, 46, 255) : new Color(70, 84, 96, 255); b.Quad(P(a0, 46), P(a1, 46), P(a1, 47), P(a0, 47));
            b.Paint = new Color(30, 38, 46, 255); b.Quad(P(a0, 47), P(a1, 47), P(a1, 400), P(a0, 400));
        }
        floor = b.Upload();
    }

    public enum Action { None, Back, Fly }

    public bool OptionsChanged { get; private set; }

    public Action Run(string heading, Airport? landing, Trip? trip, SaveData options)
    {
        if (Raylib.IsKeyPressed(KeyboardKey.Down)) Selected = (Selected + 1) % Names.Length;
        if (Raylib.IsKeyPressed(KeyboardKey.Up)) Selected = (Selected + Names.Length - 1) % Names.Length;
        if (Raylib.IsMouseButtonDown(MouseButton.Left) && Gfx.Hover(440, 100, 700, 620)) spin += Raylib.GetMouseDelta().X * 0.006f;
        else spin += Raylib.GetFrameTime() * 0.22f;

        var m = models[Selected]; var ac = m.Ac;
        float dist = 72 + (float)ac.Length * 1.05f;
        var cam = new Camera3D(new Vector3(0, 24, dist), new Vector3(0, 3.5f, 0), Vector3.UnitY, 38, CameraProjection.Perspective);
        Rlgl.SetClipPlanes(1, 2000);
        Gfx.Begin3D(cam, new Color(18, 25, 32, 255));
        Gfx.Set("sunDir", Vector3.Normalize(new Vector3(0.45f, 0.8f, 0.6f))); Gfx.Set("sunCol", new Vector3(.95f, .90f, .82f)); Gfx.Set("ambient", new Vector3(.36f, .41f, .48f));
        Gfx.Studio();
        Gfx.Set("fogCol", new Vector3(18, 25, 32) / 255f); Gfx.Set("fogDensity", 1 / 210f); Gfx.Set("camPos", cam.Position); Gfx.Set("night", 0f); Gfx.Set("lampOn", 0f);
        Gfx.Draw(floor, Matrix4x4.Identity);
        float zMid = (m.NoseZ + m.TailZ) / 2;
        var world = Matrix4x4.CreateTranslation(0, (float)ac.GearHeight, -zMid) * Matrix4x4.CreateRotationY(spin);
        m.Draw(world, new AircraftModel.Pose { Gear = 1, MainComp = 0.35f, NoseComp = 0.35f, Flaps = 0 });
        Gfx.End3D();

        Gfx.Text("Hangar", 48, 34, 44, Theme.Text); Gfx.Text(heading, 48, 84, 22, Theme.Dim);
        for (int i = 0; i < Names.Length; i++)
        {
            float y = 150 + i * 74;
            bool sel = i == Selected;
            Gfx.Fill(48, y, 360, 64, sel ? Theme.PanelHot : Theme.Panel);
            if (sel) Gfx.Fill(48, y, 5, 64, Theme.Amber);
            Gfx.Text(Names[i], 70, y + 9, 26, sel ? Theme.Text : Theme.Dim);
            Gfx.Text($"{models[i].Ac.Engines} engines   {models[i].Ac.ApproachKts:0} kt approach", 70, y + 38, 17, Theme.Faint);
            if (Gfx.Clicked(48, y, 360, 64)) Selected = i;
        }

        const float px = 1170;
        Gfx.Fill(px, 150, 382, 526, Theme.Panel);
        Gfx.Text(Names[Selected], px + 20, 166, 30, Theme.Text);
        Wrap(Lines[Selected], px + 20, 204, 342, 19, Theme.Dim);
        float by = 268;
        void Bar(string label, string value, double v, double max)
        {
            Gfx.Text(label, px + 20, by, 18, Theme.Dim); Gfx.Text(value, px + 362, by, 18, Theme.Text, 1);
            Gfx.Fill(px + 20, by + 24, 342, 7, new Color(16, 24, 31, 255)); Gfx.Fill(px + 20, by + 24, (float)(342 * Clamp(v / max, 0.03, 1)), 7, Theme.Amber);
            by += 44;
        }
        Bar("Max takeoff weight", $"{ac.Mtow / 1000:0} t", ac.Mtow, 575000);
        Bar("Stall speed, full flaps", $"{ac.StallKts:0} kt", ac.StallKts - 80, 40);
        Bar("Approach speed", $"{ac.ApproachKts:0} kt", ac.ApproachKts - 110, 45);
        Bar("Agility", $"{ac.RollRateDeg:0}\u00B0/s roll", ac.RollRateDeg, 18);
        Bar("Braking", $"{ac.BrakeMu * 9.81:0.0} m/s2", ac.BrakeMu - 0.25, 0.2);
        Bar("Engines", $"{ac.Engines} x {ac.ThrustPerEngine / 1000:0} kN", ac.Engines, 4);
        Bar("Cockpit eye height", $"{ac.EyeHeight / Ft:0.0} ft", ac.EyeHeight, 28 * Ft);
        Gfx.Text("Cockpit", px + 20, by + 4, 18, Theme.Dim); Wrap(CockpitLines[Selected], px + 20, by + 26, 342, 18, Theme.Text);

        if (trip != null)
        {
            var leg = trip.Legs[0]; Fuel.For($"{leg.Dep.Code} {leg.Arr.Code} {Selected}", leg, ac);
            Gfx.Fill(48, 540, 500, 84, Theme.Panel); Fuel.Draw(62, 550, leg.Arr.Code);
        }
        float wy = 700;
        var warn = trip?.Warnings ?? (landing != null && AirportDatabase.LengthWarning(ac, landing) is { } w ? new[] { w } : Array.Empty<string>());
        if (trip != null && trip.Added is { Length: > 0 } added) { Gfx.Fill(440, wy, 1112, 32, new Color(16, 60, 74, 220)); Gfx.Text($"Range {Route.RangeNm(ac):N0} NM: this aircraft also has to land at {Trip.List(added.Select(a => a.Name.Split(',')[0]))}.", 456, wy + 6, 19, Theme.Cyan); wy += 38; }
        foreach (var t in warn) { Gfx.Fill(440, wy, 1112, 32, new Color(84, 52, 16, 220)); Gfx.Text(t + ". You can still try it.", 456, wy + 6, 19, Theme.Amber); wy += 38; }

        bool assist = options.Assist, auto = options.AutoPilot;
        OptionsChanged = Gfx.Toggle("Assist landing", "Flies, flares and brakes when you let go", 440, 816, 410, 60, ref assist) | Gfx.Toggle("Auto-pilot", "Flies all but the taxi. Bank to take over", 866, 816, 430, 60, ref auto);
        options.Assist = assist; options.AutoPilot = auto;

        if (Gfx.Button("Back", 48, 820, 160, 52) || Raylib.IsKeyPressed(KeyboardKey.Escape)) return Action.Back;
        if (Gfx.Button("Fly", 1312, 820, 240, 52, true, true) || Raylib.IsKeyPressed(KeyboardKey.Enter)) return Action.Fly;
        return Action.None;
    }

    public static float Wrap(string text, float x, float y, float w, float size, Color c)
    {
        string line = "";
        foreach (var word in text.Split(' '))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (Gfx.Measure(next, size) > w && line.Length > 0) { Gfx.Text(line, x, y, size, c); y += size * 1.3f; line = word; }
            else line = next;
        }
        Gfx.Text(line, x, y, size, c);
        return y + size * 1.3f;
    }
}
