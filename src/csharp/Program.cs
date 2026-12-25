using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;
using static Landingz.Units;

namespace Landingz;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            Native.CheckAbi();
            if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(args);
            new Game().Run(args.Length > 1 && args[0] == "--shots" ? args[1] : null, args.Skip(2).ToArray());
            return 0;
        }
        catch (Exception e)
        {
            string log = Path.Combine(AppContext.BaseDirectory, "crash.log");
            try { File.WriteAllText(log, e.ToString()); } catch (IOException) { }
            Console.Error.WriteLine(e);
            return -1;
        }
    }
}

public sealed class Game
{
    enum Screen { Menu, Campaign, World, Hangar, Flight }

    Screen screen = Screen.Menu;
    MissionManager missions = null!;
    WorldMapNavigator world = null!;
    Hangar hangar = null!;
    string? capture;
    AircraftModel[] models = null!;
    Cockpit?[] cockpits = null!;
    Cockpit Deck(int id) => cockpits[id] ??= new Cockpit(id);
    CabinView? cabin;                              // built when first looked at, for the current flight
    CabinView Cabin(FlightSession f) => cabin ??= new CabinView(models[f.AircraftId], f.Cabin);
    /// <summary>Seconds the passengers are shown leaving before the result appears.</summary>
    static float ResultDelay(FlightSession f) => f.Stage == Stage.Parked ? 12 : 1.2f;
    Scenery scenery = null!;
    Hud hud = null!;

    Mission? mission;
    Trip? trip;
    FlightSession? flight;
    int view, warp = 1, frames;
    bool paused, showMap, showHelp, recorded, loading, quit;
    float lookYaw, lookPitch, endTimer, menuSpin;
    Vector3 chaseDir = new(0, 0, -1);
    double clock, shake, handPitch, handRoll, handYaw;
    readonly float[] fanTurns = new float[4];
    bool handBrake, gateView;                      // gateView: watch the boarding from outside until C is pressed
    Camera3D? probe; AircraftModel.Pose? posed;    // render test only

    public void Run(string? shots, string[] only)
    {
        SetTraceLogLevel(TraceLogLevel.Warning);
        SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.AlwaysRunWindow);
        InitWindow(1600, 900, Identity.Name);
        if (!IsWindowReady()) throw new InvalidOperationException("Could not open an OpenGL 3.3 window.");
        SetWindowMinSize(960, 540);
        SetExitKey(KeyboardKey.Null);
        SetTargetFPS(shots == null ? 60 : 0);
        int mon = GetCurrentMonitor();
        if (shots == null && GetMonitorWidth(mon) <= 1700) MaximizeWindow();
        missions = new MissionManager(); int q = missions.Settings.Quality;
        if (only.FirstOrDefault(o => o is "q0" or "q1" or "q2") is { } asked) { q = asked[1] - '0'; only = only.Where(o => o != asked).ToArray(); }
        Gfx.Init(q is >= 0 and <= 2 ? q : Gfx.SuggestedQuality()); Gfx.Layout();
        BeginDrawing(); ClearBackground(Theme.Back); Gfx.Text(Identity.Name, 800, 400, 60, Theme.Text, 0.5f); Gfx.Text("Building aircraft and maps", 800, 480, 24, Theme.Dim, 0.5f); EndDrawing();
        Rlgl.DisableBackfaceCulling();

        world = new WorldMapNavigator(); scenery = new Scenery(); hud = new Hud();
        models = Enumerable.Range(0, Hangar.Names.Length).Select(i => new AircraftModel(i)).ToArray();
        cockpits = new Cockpit?[Hangar.Names.Length];
        hangar = new Hangar(models);
        Gfx.WarmUp();
        Sfx.On = missions.Settings.Sound;
        if (shots == null) Sfx.Init();

        if (shots != null) Shots(shots, only);
        else
        {
            Gfx.Tidy();
            while (!WindowShouldClose() && !quit)
                if (!IsWindowMinimized()) Frame(GetFrameTime());
                else { if (flight?.Outcome == Outcome.Flying && screen == Screen.Flight) paused = true; Sfx.Silence(); PollInputEvents(); Thread.Sleep(60); }      // costs nothing in the taskbar
        }
        flight?.Dispose();
        scenery.Dispose();
        Sfx.Close();
        CloseWindow();
    }

    void Frame(float dt)
    {
        dt = Math.Min(dt, 0.1f);
        clock += dt;
        Gfx.Layout();
        if (IsKeyPressed(KeyboardKey.F11)) ToggleBorderlessWindowed();
        if (IsKeyPressed(KeyboardKey.V)) { Sfx.On = missions.Settings.Sound = !Sfx.On; missions.Save(); }
        if (screen == Screen.Flight) Simulate(dt);
        if (screen == Screen.Flight && flight != null) Sfx.Update(flight, view, clock, dt, paused || showHelp, scenery.Flash); else Sfx.Silence();
        if (flight != null && screen == Screen.Flight && frames++ % (3 - Gfx.Quality) == 0) hud.PaintDisplays(flight, clock);
        BeginDrawing();
        switch (screen)
        {
            case Screen.Menu: Menu(dt); break;
            case Screen.Campaign: Campaign(); break;
            case Screen.World:
                var wa = world.Run(hangar.Selected, clock);
                if (wa == WorldMapNavigator.Action.Back) screen = Screen.Menu;
                else if (wa == WorldMapNavigator.Action.Next) { mission = null; screen = Screen.Hangar; }
                break;
            case Screen.Hangar:
                var journey = mission == null ? world.TripFor(hangar.Selected) : null;
                var ha = hangar.Run(mission != null ? $"{(mission.Training ? "Training" : "Mission")} {mission.Id}: {mission.Name}" : $"{string.Join(" - ", journey!.Stops.Prepend(journey.Dep).Append(journey.Arr).Select(a => a.Code))}   departs {Clock.At(journey.Times[0].Off, journey.Dep, journey)}, arrives {Clock.At(journey.Times[^1].On, journey.Arr, journey)}", mission?.Site, journey, missions.Settings);
                if (hangar.OptionsChanged) missions.Save();
                if (ha == Hangar.Action.Back) screen = mission != null ? Screen.Campaign : Screen.World;
                else if (ha == Hangar.Action.Fly) { trip = journey; Start(fuel: mission == null ? hangar.Fuel.Kg : 0); }
                break;
            case Screen.Flight: DrawFlight(dt); break;
        }
        if (capture != null) { Rlgl.DrawRenderBatchActive(); var img = LoadImageFromScreen(); ImageFormat(ref img, PixelFormat.UncompressedR8G8B8); ExportImage(img, capture); UnloadImage(img); capture = null; }   // before the swap: the back buffer is undefined after it
        EndDrawing();
    }

    // ---- menus ---------------------------------------------------------------------------------
    void Menu(float dt)
    {
        menuSpin += dt * 0.12f;
        scenery.SetWeather(new Weather(Sky.Clear, VisibilityM: 30000));
        var m = models[(int)(clock / 14) % models.Length];
        var cam = new Camera3D(new Vector3(MathF.Sin(menuSpin) * 88, 14, MathF.Cos(menuSpin) * 88), new Vector3(0, 2, 0), Vector3.UnitY, 42, CameraProjection.Perspective);
        // shift the subject to the right third so the menu has clear sky behind it
        var right = Vector3.Normalize(Vector3.Cross(cam.Target - cam.Position, Vector3.UnitY));
        cam.Target -= right * 19; cam.Position -= right * 19;
        Rlgl.SetClipPlanes(1, 3000);
        Gfx.Begin3D(cam, Color.Black);
        scenery.CloudX = clock * 90; scenery.CloudZ = 0; scenery.Look(cam); Gfx.Set("shadowOn", 0f); Gfx.Set("origin", Vector3.Zero);
        scenery.ApplyLighting(cam.Position, clock); scenery.DrawSky(cam); Gfx.Set("lampOn", 0f);
        scenery.DrawWeather(cam, Vector3.Zero, dt, clock, 2600, 0, false);
        m.Draw(Matrix4x4.CreateRotationZ(MathF.Sin((float)clock * 0.4f) * 0.05f), new AircraftModel.Pose { Flex = 1.5f });
        Gfx.End3D();

        DrawRectangleGradientH(0, 0, (int)(GetScreenWidth() * 0.72f), GetScreenHeight(), new Color(12, 18, 25, 235), new Color(12, 18, 25, 0));
        Gfx.Text(Identity.Name, 96, 190, 72, Theme.Text);
        Gfx.Text("Thirty emergencies. Sixty-three airports. One runway at a time.", 98, 274, 25, Theme.Dim);
        int won = Missions.All.Count(x => missions.Stars(x) > 0);
        if (Gfx.Button("Campaign", 98, 350, 320, 62, true, true)) screen = Screen.Campaign;
        if (Gfx.Button("World routes", 98, 426, 320, 62)) screen = Screen.World;
        if (Gfx.Button("Controls", 98, 502, 320, 62)) showHelp = !showHelp;
        GraphicsButton(98, 578, 320, 62);
        if (Gfx.Button("Quit", 98, 654, 320, 62)) quit = true;
        Gfx.Text($"{won} of {Missions.All.Length} missions flown   {Missions.All.Sum(missions.Stars)} of {Missions.All.Length * 3} stars", 98, 746, 21, Theme.Dim);
        if (missions.Problem != null) Gfx.Text(missions.Problem, 98, 776, 20, Theme.Amber);
        if (showHelp) { Help(); if (IsKeyPressed(KeyboardKey.Escape)) showHelp = false; }
    }

    void GraphicsButton(float x, float y, float w, float h)
    {
        if (!Gfx.Button("Graphics: " + Gfx.QualityNames[Gfx.Quality], x, y, w, h)) return;
        Gfx.SetQuality((Gfx.Quality + 1) % 3); missions.Settings.Quality = Gfx.Quality; missions.Save();
        scenery.Rebuild(); loading = flight != null;
    }

    void Campaign()
    {
        ClearBackground(Theme.Back);
        Gfx.Text("Campaign", 48, 34, 44, Theme.Text);
        Mission? hot = null;
        void Card(Mission m, float x, float y, float w, float h)
        {
            bool open = missions.Unlocked(m), over = Gfx.Hover(x, y, w, h);
            int st = missions.Stars(m);
            Gfx.Fill(x, y, w, h, over && open ? Theme.PanelHot : Theme.Panel);
            if (st > 0) Gfx.Fill(x, y, 4, h, Theme.Green); else if (open) Gfx.Fill(x, y, 4, h, Theme.Amber);
            Gfx.Text(m.Id.ToString(), x + 18, y + 12, 28, open ? Theme.Amber : Theme.Faint);
            Gfx.Text(m.Name, x + 58, y + 11, 21, open ? Theme.Text : Theme.Dim);
            Gfx.Text(m.Site.Code + "  " + m.Site.Weather.Label, x + 58, y + 38, 17, Theme.Faint);
            Gfx.Text(open ? new string('\u2605', st) : "Locked", x + 58, y + 60, 18, open ? Theme.Amber : Theme.Faint);
            if (over) hot = m;
            if (open && Gfx.Clicked(x, y, w, h)) { mission = m; screen = Screen.Hangar; }
        }
        Gfx.Text("Training", 48, 96, 24, Theme.Dim);
        var t = Missions.All.Where(m => m.Training).ToArray();
        for (int i = 0; i < t.Length; i++) Card(t[i], 48 + i * 302, 128, 294, 88);
        Gfx.Text("Emergencies", 48, 236, 24, Theme.Dim);
        var n = Missions.All.Where(m => !m.Training).ToArray();
        for (int i = 0; i < n.Length; i++) Card(n[i], 48 + i % 5 * 302, 268 + i / 5 * 96, 294, 88);
        if (hot != null)
        {
            Gfx.Text(hot.Brief, 240, 764, 24, Theme.Text);
            Gfx.Text($"{hot.Site.Name}   runway {hot.Site.Runway}   {hot.Site.LengthFt:N0} ft   wind {Math.Sqrt(hot.Site.Weather.Headwind * hot.Site.Weather.Headwind + hot.Site.Weather.CrosswindFromRight * hot.Site.Weather.CrosswindFromRight):0} kt", 240, 798, 20, Theme.Dim);
        }
        if (Gfx.Button("Back", 48, 820, 160, 52) || IsKeyPressed(KeyboardKey.Escape)) screen = Screen.Menu;
    }

    void Help()
    {
        Gfx.Fill(560, 130, 960, 640, new Color(12, 18, 25, 245)); Gfx.Frame(560, 130, 960, 640, Theme.Edge);
        (string, string)[] keys =
        {
            ("S / Down", "Nose up"), ("W / Up", "Nose down"), ("A D / Left Right", "Roll"), ("Q  E", "Rudder and nose wheel"), (",  .", "Rudder trim"),
            ("Shift / Ctrl", "Throttle up / down"), ("F", "Flaps 0, 15, 30"), ("G", "Landing gear"), ("B", "Airbrakes"), ("R (hold)", "Thrust reversers, on the ground"), ("Space (hold)", "Wheel brakes"),
            ("1", "Pull fire handle"), ("2", "Auxiliary hydraulic pump"), ("3", "Restart engines in the air"), ("4", "Gravity gear drop"), ("5  6  7  8", "Start or stop engine 1 to 4"), ("9", "Silence an alarm"),
            ("L", "Assist landing on or off"), ("P", "Auto-pilot on or off"), ("V  K", "Sound, on-screen keys"), ("C", "Cockpit, chase, wing, cabin view"), ("T", "Answer air traffic control"), ("Right mouse", "Look around"), ("M", "Route map"), ("Enter", "At the gate: call the tug"), ("N", "World routes: fly the route"), ("X", "World routes: time to x480"), ("Esc / F11", "Pause / full screen"),
        };
        Gfx.Text("Controls", 590, 152, 32, Theme.Text);
        for (int i = 0; i < keys.Length; i++)
        {
            float x = 590 + i / 14 * 470, y = 192 + i % 14 * 32;
            Gfx.Text(keys[i].Item1, x, y, 20, Theme.Amber); Gfx.Text(keys[i].Item2, x + 165, y, 20, Theme.Text);
        }
        Gfx.Text("Assist landing flies the approach, flares and brakes whenever you let go of the keys.", 590, 646, 22, Theme.Text);
        Gfx.Text("PAPI: two red and two white is on the glideslope. More red means too low.", 590, 678, 20, Theme.Dim);
        Gfx.Text("Assist off: fly to 300 ft, then let go. The last part, the flare and the braking are automatic.", 590, 706, 20, Theme.Dim);
    }

    // ---- flight ----------------------------------------------------------------------------------
    readonly FuelEntry nextFuel = new();            // for the leg after this one
    /// <param name="leg">Leg of the trip on world routes.</param>
    /// <param name="fuel">Fuel to load in kg; the planned amount when left out.</param>
    /// <param name="depart">Actual departure in minutes of UTC; the planned time when left out.</param>
    void Start(int leg = 0, double? depart = null, double fuel = 0)
    {
        flight?.Dispose(); cabin?.Unload(); cabin = null;
        if (mission == null) trip ??= world.TripFor(hangar.Selected);
        flight = mission != null
            ? new FlightSession(hangar.Selected, mission)
            : new FlightSession(hangar.Selected, trip!.Legs[leg], world.Emergency, Environment.TickCount, true, fuel) { Trip = trip, TripLeg = leg, DepartUtc = depart ?? trip.Times[leg].Off };
        if (flight.Trip is { Legs.Length: > 1 } t) flight.Say($"Leg {leg + 1} of {t.Legs.Length}: {flight.Destination.Name}" + (flight.MoreLegs && t.Auto[leg] ? ", an extra landing because of the range" : ""), Tone.Info);
        flight.Assist = missions.Settings.Assist; flight.AutoPilot = missions.Settings.AutoPilot; handPitch = handRoll = handYaw = 0; handBrake = false;
        view = 0; gateView = true; warp = 1; paused = showMap = showHelp = recorded = false; lookYaw = lookPitch = endTimer = 0; shake = 0;
        double h = flight.S.HeadingDeg * Deg; chaseDir = new((float)Math.Sin(h), 0, (float)-Math.Cos(h));
        loading = true;
        screen = Screen.Flight;
    }

    static double Axis(KeyboardKey a, KeyboardKey a2, KeyboardKey b, KeyboardKey b2) =>
        (IsKeyDown(b) || IsKeyDown(b2) ? 1 : 0) - (IsKeyDown(a) || IsKeyDown(a2) ? 1 : 0);
    static double Ease(double v, double target, double dt) { double most = (target == 0 || v * target < 0 ? 5 : 2.6) * dt; return v + Clamp(target - v, -most, most); }      // letting go or pressing the other way is quicker

    /// <summary>
    /// Real speed looks slow from high up, so the flight runs faster there and eases to real time for the flare.
    /// </summary>
    double TimeRate(FlightSession f)
    {
        if (!missions.Settings.FastPace || warp > 1) return 1;
        double high = FlightSession.Pace(f.S.WheelAgl);
        if (f.Stage != Stage.Flying) return 1.5;
        return f.AtDeparture ? Math.Max(1.3, high) : f.S.OnGround != 0 ? 1 : high;
    }

    void SetAutoPilot(FlightSession f, bool on, bool remember = true)
    {
        f.AutoPilot = on; f.RouteHold = false; warp = 1; f.Pilot.Reset(); handBrake = f.In.Airbrake != 0;
        if (remember) { missions.Settings.AutoPilot = on; missions.Save(); }
        if (!on) Sfx.Play(Alarms.Airbus(f) ? Sfx.Fx.Cavalry : Sfx.Fx.Siren);
        f.Say(on ? "Auto-pilot on" : "Auto-pilot off. You have control", on ? Tone.Good : Tone.Info);
    }
    void SetAssist(FlightSession f, bool on)
    {
        f.Assist = missions.Settings.Assist = on; missions.Save(); if (!f.AutoPilot) f.Pilot.Reset();
        f.Say(on ? "Assist landing on" : "Assist landing off", Tone.Info);
    }

    void Simulate(float dt)
    {
        scenery.Pace(dt);
        var f = flight!;
        if (IsKeyPressed(KeyboardKey.H)) showHelp = !showHelp;
        if (IsKeyPressed(KeyboardKey.Escape)) { if (showHelp) showHelp = false; else if (f.Outcome == Outcome.Flying) paused = !paused; else Leave(); }
        if (f == flight && f.Outcome != Outcome.Flying)
        {
            endTimer += dt;
            if (f.Stage == Stage.Parked && endTimer < ResultDelay(f) && IsKeyPressed(KeyboardKey.Enter)) { endTimer = ResultDelay(f); return; }
            if (!recorded) { recorded = true; shake = f.Outcome == Outcome.Lost ? 1 : 0; if (mission != null && f.Outcome == Outcome.Won) missions.Record(mission, f.StarsEarned); }
            return;
        }
        if (paused || showHelp || screen != Screen.Flight) return;

        ref var u = ref f.In;
        double pitch = Axis(KeyboardKey.W, KeyboardKey.Up, KeyboardKey.S, KeyboardKey.Down), roll = Axis(KeyboardKey.A, KeyboardKey.Left, KeyboardKey.D, KeyboardKey.Right), yaw = Axis(KeyboardKey.Q, KeyboardKey.Q, KeyboardKey.E, KeyboardKey.E);
        if (IsKeyPressed(KeyboardKey.L)) SetAssist(f, !f.Assist);
        if (IsKeyPressed(KeyboardKey.P)) SetAutoPilot(f, !f.AutoPilot);
        if (IsKeyPressed(KeyboardKey.K)) { missions.Settings.KeyPanel = !missions.Settings.KeyPanel; missions.Save(); }
        double throttleKeys = 0; bool trimKeys = IsKeyDown(KeyboardKey.Period) || IsKeyDown(KeyboardKey.Comma);
        bool mine = !f.AutoPilot || f.Taxiing;                                                        // the auto-pilot never taxis
        handPitch = Ease(handPitch, pitch, dt); handRoll = Ease(handRoll, roll, dt); handYaw = Ease(handYaw, yaw, f.Taxiing ? dt * 0.7 : dt);
        if (f.AutoPilot && !mine && (pitch != 0 || roll != 0)) SetAutoPilot(f, false, false);                 // this flight only; the saved option stays
        double rate = TimeRate(f), step = dt * rate; double soft = Math.Min(1, 1.7 / rate);
        if (f.RouteHold && (pitch != 0 || roll != 0)) { f.RouteHold = false; warp = 1; f.Say("Route hold off", Tone.Caution); }
        if (!f.RouteHold && mine)
        {
            u.Pitch = handPitch * soft; u.Roll = handRoll * soft;      // the faster pace must not make the aircraft twitchy
            double th = throttleKeys = (IsKeyDown(KeyboardKey.LeftShift) || IsKeyDown(KeyboardKey.RightShift) ? 1 : 0) - (IsKeyDown(KeyboardKey.LeftControl) || IsKeyDown(KeyboardKey.RightControl) ? 1 : 0);
            u.Throttle = Clamp(u.Throttle + th * 0.42 * dt, 0, 1);
        }
        if (mine)
        {
            u.Yaw = handYaw;
            u.RudderTrim = Clamp(u.RudderTrim + ((IsKeyDown(KeyboardKey.Period) ? 1 : 0) - (IsKeyDown(KeyboardKey.Comma) ? 1 : 0)) * 0.35 * dt, -1, 1);
            u.Reversers = IsKeyDown(KeyboardKey.R) ? 1 : 0; u.WheelBrake = IsKeyDown(KeyboardKey.Space) ? 1 : 0;
            if (IsKeyPressed(KeyboardKey.F)) { Sfx.Play(Sfx.Fx.Click); u.FlapsNotch = (u.FlapsNotch + 1) % 3; f.Say($"Flaps {u.FlapsNotch * 15}\u00B0", Tone.Info); }
            if (IsKeyPressed(KeyboardKey.G) && f.S.OnGround == 0) { Sfx.Play(Sfx.Fx.Click); u.GearDown ^= 1; f.Say(u.GearDown != 0 ? "Gear down" : "Gear up", Tone.Info); }
            if (IsKeyPressed(KeyboardKey.B)) handBrake = !handBrake;
            u.Airbrake = handBrake ? 1 : 0;
        }
        if (IsKeyPressed(KeyboardKey.One)) f.Checklist(ChecklistItem.FireHandle);
        if (IsKeyPressed(KeyboardKey.Two)) f.Checklist(ChecklistItem.AuxHydraulics);
        if (IsKeyPressed(KeyboardKey.Three)) f.Checklist(ChecklistItem.EngineRestart);
        if (IsKeyPressed(KeyboardKey.Four)) f.Checklist(ChecklistItem.GravityGear);
        for (int i = 0; i < f.Ac.Engines; i++) if (IsKeyPressed(KeyboardKey.Five + i)) f.Engine(i, f.S.EngineAt(i) is not (EngineState.Running or EngineState.Restarting or EngineState.Fire));
        if (IsKeyPressed(KeyboardKey.Nine)) f.Alarm.Silence();
        if (IsKeyPressed(KeyboardKey.C)) { if (gateView && f.Stage == Stage.Gate) view = 0; else view = (view + 1) % 4; gateView = false; lookYaw = lookPitch = 0; }
        if (IsKeyPressed(KeyboardKey.T)) f.Radio.Talk(f);
        if (f.Stage == Stage.Gate && IsKeyPressed(KeyboardKey.Enter)) f.PushBack();
        if (f.Stage == Stage.TaxiIn && IsKeyPressed(KeyboardKey.Enter)) { f.Park(); return; }
        if (IsKeyPressed(KeyboardKey.M)) showMap = !showMap;
        void Advance()
        {
            int parts = warp > 1 ? 1 : (int)Math.Ceiling(step / 0.05);           // short steps keep the helpers steady at low frame rates
            for (int k = 0; k < parts; k++)
            {
                if (!f.RouteHold && mine) f.Pilot.Help(f, step / parts, new(pitch != 0 ? handPitch * soft : 0, roll != 0 ? handRoll * soft : 0, yaw != 0 ? handYaw : 0, throttleKeys != 0, trimKeys, handBrake), !f.Assist);
                f.Update(step / parts, warp);
            }
        }
        if (f.Route != null)
        {
            bool cruise = !f.Nav.Ils && f.S.OnGround == 0 && f.S.WheelAgl > 250;
            if (IsKeyPressed(KeyboardKey.N) && cruise && !f.AutoPilot) { f.RouteHold = !f.RouteHold; f.Pilot.Reset(); if (!f.RouteHold) warp = 1; f.Say(f.RouteHold ? "Route hold on: heading, altitude and speed" : "Route hold off", Tone.Info); }
            if (IsKeyPressed(KeyboardKey.X)) { if (f.RouteHold || (f.AutoPilot && cruise)) warp = warp switch { 1 => 120, 120 => 240, 240 => 480, _ => 1 }; else f.Say(f.AutoPilot ? "Time compression works in the cruise" : "Turn on auto-pilot (P) or route hold (N) first", Tone.Caution); }
            if (f.RouteHold && f.Nav.Ils) { f.RouteHold = false; warp = 1; f.Say("Localizer captured. You have control", Tone.Caution); }
            if (f.AutoPilot && f.Nav.Ils) warp = 1;
            int failures = f.S.Failures;
            Advance();
            if (f.S.Failures != failures) warp = 1;
        }
        else Advance();
        if (IsMouseButtonDown(MouseButton.Right)) { var d = GetMouseDelta(); lookYaw = Math.Clamp(lookYaw + d.X * 0.25f, -170, 170); lookPitch = Math.Clamp(lookPitch - d.Y * 0.25f, -60, 60); }
        else if (view == 0) { lookYaw *= MathF.Exp(-dt * 5); lookPitch *= MathF.Exp(-dt * 5); }
    }

    void Leave() { screen = mission != null ? Screen.Campaign : Screen.World; }

    void DrawFlight(float dt)
    {
        var f = flight!;
        ref var s = ref f.S;
        var ac = f.Ac; var model = models[f.AircraftId];
        var att = new Quaternion((float)s.Qx, (float)s.Qy, (float)s.Qz, (float)s.Qw);
        var rot = Matrix4x4.CreateFromQuaternion(att);
        Vector3 Body(Vector3 v) => Vector3.Transform(v, att);
        var vel = new Vector3((float)s.Vx, (float)s.Vy, (float)s.Vz);
        scenery.SetWeather(f.Weather, f.Darkness); scenery.SetField(f.Terrain);
        bool crashed = f.Outcome == Outcome.Lost && s.Crash != Crash.None;
        bool leaving = f.Stage == Stage.Parked;
        bool boarding = f.Stage == Stage.Gate && gateView;
        int v = crashed || leaving || boarding ? 1 : view;

        // everything is drawn relative to the aircraft CG
        Camera3D cam;
        float aspect = GetScreenWidth() / (float)Math.Max(1, GetScreenHeight());
        var eye = new Vector3(-0.53f, (float)(ac.EyeHeight - ac.GearHeight), -(float)ac.EyeForward);
        double rumble = (s.OnGround != 0 ? s.GsKts * 0.00006 : 0) + (s.StallWarning != 0 ? 0.012 : 0) + f.Weather.Turbulence * 0.0012 + shake * 0.02;
        float pace = (float)Clamp((s.GsKts - 40) / 190, 0, 1.25);                        // 0 at taxi speed, 1 around 230 kt
        rumble += pace * 0.0016 * (1 + 3 * Math.Exp(-Math.Max(0, s.WheelAgl) / 40));
        var jitter = new Vector3((float)(Math.Sin(clock * 61) * rumble), (float)(Math.Sin(clock * 83 + 1) * rumble), 0);
        if (leaving || boarding)
        {   // from the apron: the jet bridge side after the flight, the fuel truck side before it
            float gear = (float)ac.GearHeight, door = model.DoorZ, left = leaving ? -1 : 1; var p = new Vector3(left * (model.FuseW / 2 + (leaving ? 26 : 30)), (leaving ? 8f : 13f) - gear, door + (leaving ? 14 : 19));
            var turn = Matrix4x4.CreateRotationY(-lookYaw * MathF.PI / 180);
            cam = new Camera3D(Body(Vector3.Transform(p, turn)), Body(new Vector3(left * (model.FuseW / 2 + (leaving ? 4 : 1)), 5f - gear, door - (leaving ? 2 : -1))), Vector3.UnitY, 50, CameraProjection.Perspective);
        }
        else if (v == 3)
        {
            var p = Cabin(f).Eye; var look = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI - lookYaw * MathF.PI / 180) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (lookPitch - 11) * MathF.PI / 180);
            cam = new Camera3D(Body(p + jitter), Body(p + jitter + Vector3.Transform(new Vector3(0, 0, -1), look)), Body(Vector3.UnitY), 62, CameraProjection.Perspective);
        }
        else if (v == 0)
        {
            var spec = Deck(f.AircraftId).Spec;
            float yaw = -lookYaw * MathF.PI / 180, pit = (lookPitch - spec.LookDown) * MathF.PI / 180;
            var look = Vector3.Transform(new Vector3(0, 0, -1), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pit));
            float fovy = 2 * MathF.Atan(MathF.Tan((spec.Fov + 8 * pace) * MathF.PI / 360) / MathF.Max(aspect, 1.2f)) * 180 / MathF.PI;
            var p = Body(eye);
            cam = new Camera3D(p + Body(jitter), p + Body(look + jitter), Body(Vector3.UnitY), fovy, CameraProjection.Perspective);
        }
        else if (v == 1)
        {
            float speed = vel.Length();
            var want = speed > 12 ? Vector3.Normalize(vel) : Body(new Vector3(0, 0, -1));
            chaseDir = Vector3.Normalize(Vector3.Lerp(chaseDir, want, 1 - MathF.Exp(-dt * 4f)));
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -lookYaw * MathF.PI / 180);
            var flatDir = Vector3.Normalize(new Vector3(chaseDir.X, chaseDir.Y * 0.6f, chaseDir.Z));
            var back = Vector3.Transform(-flatDir, turn);
            float L = (float)ac.Length;
            var p = back * L * (0.92f - 0.04f * pace) + new Vector3(0, L * (0.29f + lookPitch * -0.012f), 0);
            float ground = (float)(f.Env.GroundElev - s.Y) + 3;
            if (p.Y < ground) p.Y = ground;
            var lean = Vector3.Normalize(Vector3.UnitY + Body(Vector3.UnitY) * 0.28f);          // bank a little with the aircraft
            cam = new Camera3D(p + jitter * 10, new Vector3(0, L * 0.10f, 0) + flatDir * L * 0.5f, lean, 60 + 10 * pace, CameraProjection.Perspective);
        }
        else
        {
            // cabin window ahead of the wing root, looking back over the engines and wingtip
            var p = new Vector3(-model.FuseW / 2 - 0.7f, model.CentreY + 1.3f, model.EnginePos(model.Ac.Engines - 2).Z - 7f);
            var look = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (-lookYaw + 122) * MathF.PI / 180) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (lookPitch - 7) * MathF.PI / 180);
            cam = new Camera3D(Body(p + jitter), Body(p + Vector3.Transform(new Vector3(0, 0, -1), look)), Body(Vector3.UnitY), 62 + 6 * pace, CameraProjection.Perspective);
        }

        if (probe is { } fixedCam) cam = fixedCam;
        float flexNow = (float)(Clamp(s.GLoad, 0, 2.5) * (s.OnGround != 0 ? 0.3 : 1) * (f.AircraftId switch { 4 => 2.6, 2 => 2.1, 3 => 1.7, _ => 1.3 }));
        AircraftModel.Pose pose;
        unsafe
        {
            double v2 = Math.Pow(s.GsKts * Kt, 2), coast = f.Stage == Stage.Parked ? Math.Exp(-endTimer / 7) : 1;
            pose = new AircraftModel.Pose
            {
                Flaps = (float)s.FlapsDeg, Spoilers = (float)s.SpoilerPos, Aileron = (float)s.Aileron, Elevator = (float)(s.Elevator / 0.55), Rudder = (float)s.Rudder, Steer = s.OnGround != 0 ? (float)(f.In.Yaw * 50 / (1 + v2 / 64)) : 0,
                Gear = (float)s.GearPos, MainComp = (float)s.Strut[1], NoseComp = (float)s.Strut[0], Flex = flexNow, Ias = (float)s.IasKts
            };
            if (!paused) for (int i = 0; i < ac.Engines; i++) fanTurns[i] = (float)((fanTurns[i] + dt * 2.7 * (1 - Math.Exp(-s.N1[i] * coast / 14))) % 1);          // never faster than the eye can follow at 60 pictures a second
        }
        if (posed is { } still) pose = still;
        scenery.CastShadows(s.X, s.Y, s.Z, s.WheelAgl, vel, () => model.Draw(rot, pose));
        pose.Fans = fanTurns;
        Rlgl.SetClipPlanes(2.0, 130000);
        Gfx.Begin3D(cam, Color.Black);
        scenery.Look(cam);
        scenery.ApplyLighting(cam.Position, clock);
        bool lamps = (scenery.NightAmount > 0.3f || f.Weather.Visibility < 5000) && s.GearPos > 0.5;
        Gfx.Set("lampOn", lamps ? 1f : 0f); Gfx.Set("lampPos", Body(new Vector3(0, -2, -(float)ac.EyeForward - 2))); Gfx.Set("lampDir", Body(Vector3.Normalize(new Vector3(0, -0.10f, -1))));
        if (v == 0)                                                            // first: it hides half the picture, so the ground behind it costs nothing
        {
            float cabin = f.S.Has(Failure.Electrical) ? 0.55f : 1;
            Gfx.Set("ambient", scenery.NightAmount > 0.9f ? new Vector3(.17f, .16f, .15f) : new Vector3(.42f, .43f, .45f));
            Deck(f.AircraftId).Draw(Matrix4x4.CreateTranslation(eye) * rot, f.In, hud.Displays.Texture, cabin);
            scenery.ApplyLighting(cam.Position, clock);
        }
        else if (v == 3)
        {
            Gfx.Set("ambient", new Vector3(.80f, .78f, .74f)); Gfx.Set("emissive", 0.22f); Gfx.Set("squash", 1f); Gfx.Set("fogDensity", 0f);
            Cabin(f).Draw(rot, f, paused ? 0 : dt); Gfx.Set("squash", 0f); Gfx.Set("emissive", 0f); scenery.ApplyLighting(cam.Position, clock);
        }
        else model.Draw(rot, pose);
        GateCrew.Draw(f, model, rot, endTimer);
        scenery.CloudX = s.X; scenery.CloudZ = s.Z;
        scenery.DrawSky(cam);
        scenery.DrawWorld(s.X, s.Y, s.Z, loading);
        if (loading) { loading = false; Gfx.Tidy(); }
        scenery.DrawLights(cam, s.X, s.Y, s.Z, s.Has(Failure.RunwayLights), clock);
        TaxiLights(f, cam);
        DrawRings(f, cam);

        AircraftLights(f, model, cam, v, crashed, Body, flexNow);
        scenery.DrawWeather(cam, f.Outcome == Outcome.Flying && !paused ? vel : Vector3.Zero, paused ? 0 : dt, clock, s.Y, f.Env.GroundElev, s.InAsh != 0);
        Gfx.End3D();
        shake = Math.Max(0, shake - dt);

        hud.Overlay(f, cam, v, warp, f.In.WheelBrake != 0, clock, missions.Settings.KeyPanel);
        Hud.Alerts(f, clock, !paused && !showHelp && !showMap);
        Hud.Engines(f, clock, !paused && !showHelp && !showMap, missions.Settings.KeyPanel);
        if (showMap) world.DrawTactical(f);
        if (showHelp) Help();
        if (f.Outcome != Outcome.Flying) Results(f);
        else if (paused)
        {
            DrawRectangle(0, 0, GetScreenWidth(), GetScreenHeight(), new Color(8, 12, 17, 150));
            Gfx.Text("Paused", 800, 190, 60, Theme.Text, 0.5f);
            if (Gfx.Button("Resume", 620, 280, 360, 56, true, true)) paused = false;
            if (Gfx.Button("Restart", 620, 346, 360, 56)) { Start(f.TripLeg, f.Trip == null ? null : f.DepartUtc, f.FuelOrdered); return; }
            bool assist = f.Assist, auto = f.AutoPilot, fast = missions.Settings.FastPace, sound = Sfx.On;
            if (Gfx.Toggle("Assist landing", "Lands for you when you let go", 620, 412, 360, 60, ref assist)) SetAssist(f, assist);
            if (Gfx.Toggle("Auto-pilot", "Flies for you. Taxiing stays yours", 620, 482, 360, 60, ref auto)) SetAutoPilot(f, auto);
            if (Gfx.Toggle("Fast flight", "Off runs at true speed", 620, 552, 360, 60, ref fast)) { missions.Settings.FastPace = fast; missions.Save(); }
            if (Gfx.Toggle("Sound", "Engines, warnings and callouts", 620, 622, 360, 60, ref sound)) { Sfx.On = missions.Settings.Sound = sound; missions.Save(); }
            GraphicsButton(620, 692, 360, 56);
            if (Gfx.Button("Leave flight", 620, 758, 360, 56)) Leave();
        }
    }

    /// <summary>Green lights along the taxi route, red ones across it while the runway is not cleared.</summary>
    void TaxiLights(FlightSession f, Camera3D cam)
    {
        if (!f.Taxiing) return;
        var m = f.Move!; Vector3 At(double a, double l) { var (x, z) = m.Ap.ToWorld(a, l); return new((float)(x - f.S.X), (float)(m.Ap.Elev + 0.35 - f.S.Y), (float)(z - f.S.Z)); }
        int hold = f.Stage == Stage.TaxiOut && !f.Radio.TakeoffCleared ? (int)(m.HoldAt / TaxiPath.Step) + 5 : int.MaxValue, end = Math.Min(Math.Min(m.Points.Length, hold), m.Index + 150);
        Gfx.BeginGlow(cam);
        for (int i = (m.Index / 4 + 1) * 4; i < end; i += 4) { var p = At(m.Points[i].a, m.Points[i].l); Gfx.Sprite(p, Math.Max(0.6f, (p - cam.Position).Length() * 0.022f), new Color(60, 255, 120, 255)); }
        if (hold < m.Points.Length && hold - m.Index < 200)
            for (int i = -5; i <= 5; i++) { double h = m.HeadingAt(hold) * Deg; Gfx.Sprite(At(m.Points[hold].a - Math.Sin(h) * i * 2.2, m.Points[hold].l + Math.Cos(h) * i * 2.2), 0.7f, new Color(255, 40, 30, 255)); }
        Gfx.EndGlow();
    }

    static void DrawRings(FlightSession f, Camera3D cam)
    {
        if (f.Rings.Length == 0) return;
        double h = f.Destination.HeadingDeg * Deg; var side = new Vector3((float)Math.Cos(h), 0, (float)Math.Sin(h));
        bool next = true;
        Gfx.BeginGlow(cam);
        foreach (var r in f.Rings)
        {
            var c = new Vector3((float)(r.X - f.S.X), (float)(r.Y - f.S.Y), (float)(r.Z - f.S.Z));
            var col = r.Passed ? new Color(74, 222, 128, 60) : r.Missed ? new Color(255, 82, 72, 60) : next ? new Color(255, 176, 46, 255) : new Color(72, 209, 236, 130);
            if (!r.Passed && !r.Missed) next = false;
            for (int i = 0; i < 72; i++) { float a = i * MathF.Tau / 72; Gfx.Sprite(c + (side * MathF.Cos(a) + Vector3.UnitY * MathF.Sin(a)) * (float)FlightSession.RingRadius * 0.96f, 6, col); }
        }
        Gfx.EndGlow();
    }

    void AircraftLights(FlightSession f, AircraftModel m, Camera3D cam, int v, bool crashed, Func<Vector3, Vector3> body, float flex)
    {
        Gfx.BeginGlow(cam);
        float half = m.Tip.X;
        if (v != 0)
        {
            float y = m.Tip.Y + flex * half * half / 900, z = m.Tip.Z;          // the shader bends the wing the same way
            Gfx.Sprite(body(new(-half, y, z)), 0.8f, new Color(255, 40, 30, 230)); Gfx.Sprite(body(new(half, y, z)), 0.8f, new Color(40, 255, 90, 230));
            if (clock % 1.1 < 0.07) { Gfx.Sprite(body(new(-half, y, z + 1)), 1.9f, new Color(255, 255, 255, 170)); Gfx.Sprite(body(new(half, y, z + 1)), 1.9f, new Color(255, 255, 255, 170)); }
            if ((clock + 0.5) % 1.1 < 0.12) Gfx.Sprite(body(new(0, m.CentreY + m.FuseH / 2 + 0.6f, 2)), 2.2f, new Color(255, 50, 40, 255));
        }
        var rnd = new Random((int)(clock * 30));
        for (int i = 0; i < f.Ac.Engines; i++)
            if (f.S.EngineAt(i) == EngineState.Fire && v != 0)
                for (int k = 0; k < 16; k++) Gfx.Sprite(body(m.EnginePos(i) + new Vector3(rnd.NextSingle() - .5f, rnd.NextSingle() * 1.2f, 2 + k * 0.8f + rnd.NextSingle())), 2.4f - k * 0.1f, new Color(255, 150 - k * 6, 40, 170));
        if (crashed)
            for (int k = 0; k < 60; k++) { float g = rnd.NextSingle(); Gfx.Sprite(new Vector3((rnd.NextSingle() - .5f) * 34, g * 26 * Math.Min(1, endTimer), (rnd.NextSingle() - .5f) * 34), 9 * (1.2f - g), new Color(255, (int)(170 - g * 110), 40, 150)); }
        Gfx.EndGlow();
    }

    void Results(FlightSession f)
    {
        if (endTimer < ResultDelay(f)) { if (f.Stage == Stage.Parked) { Gfx.Fill(520, 800, 560, 50, new Color(10, 16, 21, 205)); Gfx.Text($"{f.Cabin.Count} passengers are leaving.  Enter: continue", 800, 813, 24, Theme.Text, 0.5f); } return; }
        bool won = f.Outcome == Outcome.Won;
        Gfx.Fill(500, 230, 600, 440, new Color(12, 18, 25, 240)); Gfx.Fill(500, 230, 600, 5, won ? Theme.Green : Theme.Red);
        Gfx.Text(won ? f.Rings.Length > 0 ? "Training complete" : f.MoreLegs ? $"Arrived at {f.Destination.Code}" : f.Trip is { Legs.Length: > 1, Round: true } ? "Round trip complete" : f.Route != null ? $"Arrived at {f.Destination.Code}" : "Landed" : "Flight lost", 800, 256, 48, Theme.Text, 0.5f);
        Gfx.Text(f.Result, 800, 316, 23, won ? Theme.Green : Theme.Red, 0.5f);
        if (won) for (int i = 0; i < 3; i++) DrawPoly(Gfx.P(730 + i * 70, 380), 5, 25 * Gfx.S, -90, i < f.StarsEarned ? Theme.Amber : new Color(48, 62, 73, 255));
        ref var s = ref f.S;
        if (s.Touchdowns > 0)
        {
            float y = 416;
            void Row(string a, string b) { Gfx.Text(a, 560, y, 21, Theme.Dim); Gfx.Text(b, 1040, y, 21, Theme.Text, 1); y += f.Trip != null ? 23 : 27; }
            if (f.Trip is { } t)
            {
                var leg = t.Legs[f.TripLeg]; string off = Clock.At(f.DepartUtc, leg.Dep, t);
                Row("Times", won ? $"{leg.Dep.Code} {off}, {leg.Arr.Code} {Clock.At(f.ClockUtc, leg.Arr, t)}, {Clock.Against(f.ClockUtc, t.Times[f.TripLeg].On)}" : $"{leg.Dep.Code} {off}");
            }
            Row("Touchdown rate", $"{s.TdFpm:0} fpm"); Row("Peak load", $"{s.TdG:0.0} g"); Row("Past the threshold", $"{s.TdAlong / Ft:N0} ft"); Row("Off the centreline", $"{Math.Abs(s.TdLateral):0.0} m"); if (f.Rings.Length == 0) Row("Passengers", $"{f.Cabin.Count} aboard, {f.Cabin.Average:0}% comfort");
        }
        if (won && f.MoreLegs)
        {
            var on = f.Trip!.Legs[f.TripLeg + 1]; double off = Math.Max(f.Trip.Times[f.TripLeg + 1].Off, Math.Ceiling((f.ClockUtc + Trip.TurnMin) / 5) * 5); double left = 10 + ResultDelay(f) - endTimer;                        // the auto-pilot carries on by itself
            Gfx.Fill(500, 670, 600, 40, new Color(12, 18, 25, 240));
            Gfx.Text($"Leg {f.TripLeg + 2} of {f.Trip.Legs.Length}: {on.Dep.Code} to {on.Arr.Code}, {on.DistanceNm:N0} NM, departs {Clock.At(off, on.Dep, f.Trip)}", 800, 548, 21, Theme.Cyan, 0.5f);
            nextFuel.For($"{f.TripLeg} {f.DepartUtc} {f.GetHashCode()}", on, f.Ac, f.S.Fuel); nextFuel.Draw(560, 578, on.Arr.Code);
            if (Gfx.Button(f.AutoPilot ? $"Continue ({Math.Max(1, Math.Ceiling(left)):0})" : "Continue", 530, 650, 355, 48, true, true) || IsKeyPressed(KeyboardKey.Enter) || (f.AutoPilot && left <= 0)) { Start(f.TripLeg + 1, off, nextFuel.Kg); return; }
            if (Gfx.Button("Leave", 900, 650, 170, 48)) Leave();
            return;
        }
        bool next = won && mission != null && NextMission() != null;
        if (Gfx.Button("Fly again", 530, 590, 170, 52, true, !next)) { if (won || f.Trip == null) Start(fuel: f.TripLeg == 0 ? f.FuelOrdered : 0); else Start(f.TripLeg, f.DepartUtc, f.FuelOrdered); return; }
        if (Gfx.Button("Leave", 715, 590, 170, 52)) Leave();
        if (next && (Gfx.Button("Next mission", 900, 590, 170, 52, true, true) || IsKeyPressed(KeyboardKey.Enter))) { mission = NextMission(); screen = Screen.Hangar; }
    }

    Mission? NextMission() => Missions.All.FirstOrDefault(m => m.Training == mission!.Training && m.Id == mission.Id + 1);

    // ---- render smoke test: --shots <folder> ---------------------------------------------------------
    /// <summary>Renders every screen and a set of flight situations to PNG files. Optional name filters limit the run.</summary>
    void Shots(string dir, string[] only)
    {
        Directory.CreateDirectory(dir);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        void Choose(params string[] codes) { world.Plan.Clear(); world.Plan.AddRange(codes.Select(AirportDatabase.Get)); world.Round = codes.Length > 2; }
        bool Want(string name) => only.Length == 0 || only.Any(name.Contains);
        void Snap(string name) { if (Want(name)) for (int i = 0; i < 3; i++) { if (i == 2) capture = Path.Combine(dir, name + ".png"); Frame(1 / 60f); } }
        void Cost(string name)
        {
            var ms = new double[60]; var me = System.Diagnostics.Process.GetCurrentProcess(); double cpu0 = me.TotalProcessorTime.TotalMilliseconds;
            for (int i = 0; i < ms.Length; i++) { double t = watch.Elapsed.TotalMilliseconds; Frame(1 / 60f); ms[i] = watch.Elapsed.TotalMilliseconds - t; }
            me.Refresh();
            Array.Sort(ms); Console.WriteLine($"{name,-18} median {ms[30],5:0.0}  95% {ms[57],5:0.0}  worst {ms[59],6:0.0} ms  own CPU {(me.TotalProcessorTime.TotalMilliseconds - cpu0) / 60:0.0} ms  private {me.PrivateMemorySize64 >> 20} MB");
        }
        void Settle() { double h = flight!.S.HeadingDeg * Deg; chaseDir = new((float)Math.Sin(h), 0, (float)-Math.Cos(h)); }
        void Fly(string key, int ac, double pathM, int v, string name)
        {
            if (!Want(name)) return;
            mission = Missions.All.First(m => m.Key == key); hangar.Selected = ac; Start(); view = v;
            var f = flight!;
            while (f.Outcome == Outcome.Flying && f.Nav.PathM > pathM && f.Time < 900) { f.Pilot.Fly(f, 1 / 30.0, true); f.Update(1 / 30.0); }
            Settle(); Snap(name); Cost(name);
        }
        void Field(string code, double pathM, string name, int ac = 4)
        {
            if (!Want(name)) return;
            mission = null; hangar.Selected = ac;
            var dep = AirportDatabase.All.First(a => a.Code != code); var arr = AirportDatabase.All.First(a => a.Code == code);
            flight?.Dispose(); flight = new FlightSession(ac, new Route(dep, arr, Native.Profile(ac)), false, 3); var f = flight;
            view = 1; screen = Screen.Flight; loading = true; recorded = false; endTimer = 0; f.PlaceOnFinal();
            while (f.Outcome == Outcome.Flying && f.Nav.PathM > pathM && f.Time < 900) { f.Pilot.Fly(f, 1 / 30.0, true); f.Update(1 / 30.0); }
            Settle(); Snap(name); Cost(name);
        }
        screen = Screen.Menu; Snap("01_menu"); screen = Screen.Campaign; Snap("02_campaign"); screen = Screen.World; Snap("03_world");
        mission = Missions.All[1];
        for (int i = 0; i < 5; i++) { hangar.Selected = i; screen = Screen.Hangar; Snap($"04_hangar_{i}"); }
        for (int i = 0; i < 5; i++) Fly("T2", i, 1500, 0, $"05_cockpit_{i}");
        Fly("T2", 0, 60, 0, "06_threshold_747"); Fly("T2", 4, 300, 1, "07_chase_787"); Fly("T2", 1, 1500, 2, "08_wing_a380"); Fly("T1", 2, 20000, 1, "09_rings");
        Fly("N3", 3, 5800, 0, "10_night"); Fly("N1", 0, 12000, 1, "11_fire"); Fly("N11", 2, 5200, 1, "12_valley"); Fly("N12", 4, 1200, 0, "13_ice"); Fly("N15", 3, 4000, 1, "14_storm");
        Fly("N16", 4, 1500, 1, "15_island"); Fly("N20", 2, 150, 0, "16_fog"); Fly("N21", 3, 700, 0, "17_carrier"); Fly("N24", 1, 45000, 1, "18_ash"); Fly("N25", 4, 1500, 1, "19_final"); Fly("N2", 3, -500, 1, "20_ground");
        if (Want("21_map")) { Fly("T4", 0, 900, 0, "21_map"); showMap = true; Snap("21_map"); showMap = false; }
        foreach (var a in AirportDatabase.All) Field(a.Code, a.Length < 1000 ? 700 : 1900, "30_" + a.Code);
        foreach (var a in AirportDatabase.All)
        {
            string name = "31_" + a.Code; if (!Want(name)) continue;
            only = only.Append("tmp_").ToArray(); Field(a.Code, 60, "tmp_" + a.Code); only = only[..^1];
            var plan = Layout.Of(a); double at = a.Length * plan.TermAt; var st = flight!.S;
            Vector3 P(double al, double la, double y) { var (x, z) = a.ToWorld(al, la); return new((float)(x - st.X), (float)(a.Elev + y - st.Y), (float)(z - st.Z)); }
            double k = a.Length < 700 ? 0.25 : 1;
            probe = new Camera3D(P(at - 620 * k, plan.Side * -60 * k, 130 * k), P(at, plan.Side * (plan.TermFace - 40), 0), Vector3.UnitY, 55, CameraProjection.Perspective); Snap(name); probe = null;
        }
        if (Want("60_"))
        {   // chosen stops, clock times, fast time
            mission = null; trip = null; hangar.Selected = 4; Choose("TRZ", "LAX"); world.lon = 150; world.lat = 25; screen = Screen.World; Snap("60_none");
            Choose("TRZ", "SAN", "LAX"); world.DepartAt = 13 * 60 + 30; Snap("60_san"); world.flat = true; Snap("60_flat"); world.flat = false; screen = Screen.Hangar; Snap("60_hangar");
            trip = world.TripFor(4)!; Start(); var q = flight!; void To(Func<bool> stop) { while (!stop() && q.Outcome == Outcome.Flying && q.Time < 90000) { if (!q.AutoPilot || q.Taxiing) q.Pilot.Fly(q, 1 / 20.0, true); q.Update(1 / 20.0); } Settle(); }
            Snap("60_out"); To(() => q.Site == null && q.S.Y > 9000); q.AutoPilot = true; view = 1; Snap("60_cruise");
            foreach (int k in new[] { 120, 240, 480 }) { warp = k; double t0 = q.Time; int n = 0; Cost("60_x" + k); while (q.Time < t0 + 3000 * k / 120 && n++ < 600) Frame(1 / 60f); Snap("60_x" + k); Console.WriteLine($"x{k}: leg point {q.Leg}, {Clock.Here(q)}, dark {q.Darkness:0.00}"); }
            warp = 1; To(() => q.Darkness is > 0.45 and < 0.55 || q.Nav.Ils); Snap("60_dusk"); To(() => q.Nav.Ils && q.Nav.PathM < 6000); Snap("60_final"); To(() => q.Outcome != Outcome.Flying); recorded = true; endTimer = 14; Snap("60_result");
            trip = world.TripFor(4)!; int last = trip.Legs.Length - 1; Start(last); q = flight!; q.PlaceOnFinal(); q.DepartUtc = trip.Times[last].On - 6 - q.Time / 60; view = 0; To(() => q.Nav.PathM < 3000); Snap("60_lax"); To(() => q.Outcome != Outcome.Flying); recorded = true; endTimer = 14; Snap("60_lax_result");
        }
        for (int ac = 0; ac < 5; ac++)
        {   // every moving surface, from behind and from the front
            if (!Want($"52_{ac}")) continue;
            mission = null; trip = null; hangar.Selected = ac; Choose("LAX", "SIN"); Start(); flight!.Dispose(); flight = new FlightSession(ac, new Route(AirportDatabase.Get("LAX"), AirportDatabase.Get("SIN"), Native.Profile(ac)), false, 3); var m = models[ac]; float g = (float)m.Ac.GearHeight, half = m.Tip.X;
            var at = new AircraftModel.Pose { Gear = 1, NoseComp = 0.35f, MainComp = 0.35f, Flex = 0.6f }; var body = Matrix4x4.CreateFromQuaternion(new Quaternion((float)flight.S.Qx, (float)flight.S.Qy, (float)flight.S.Qz, (float)flight.S.Qw)); showHelp = false; gateView = false; view = 1;
            void Look(string name, Vector3 from, Vector3 to, AircraftModel.Pose q, float fov = 40) { posed = q; probe = new Camera3D(Vector3.Transform(from, body), Vector3.Transform(to, body), Vector3.UnitY, fov, CameraProjection.Perspective); Snap($"52_{ac}{name}"); }
            var land = at with { Flaps = 30, Spoilers = 1, Rudder = 0.9f, Elevator = 0.7f, Aileron = 0.8f, Steer = 35 }; Vector3 back = new(half * 0.75f, 13 - g, m.TailZ + 6), wing = new(half * 0.33f, 4 - g, 6);
            Look("a", back, wing, at); Look("b", back, wing, at with { Flaps = 15 }); Look("c", back, wing, at with { Flaps = 30 }); Look("d", back, wing, land);
            Look("e", new(half * 0.55f, 15 - g, m.TailZ + 22), new(0, 9 - g, m.TailZ - 6), land); Look("f", new(half * 0.5f, 5 - g, m.NoseZ - 14), new(half * 0.32f, 4 - g, -4), land, 45); Look("g", new(-17, 1.2f - g, m.NoseZ + 2), new(0, 1.5f - g, -3), at with { Gear = 0.55f }, 60); Look("i", new(half * 0.42f, 10 - g, 17), new(half * 0.36f, 5 - g, 3), land with { Aileron = 0 }, 60); Look("h", new(m.EnginePos(m.Ac.Engines / 2).X + 3, 3.6f - g, m.EnginePos(m.Ac.Engines / 2).Z - 9), m.EnginePos(m.Ac.Engines / 2), at);
            posed = null; probe = null;
        }
        if (Want("53_"))
        {   // alarms on screen
            void Alarm(string key, int ac, int v, string name, Func<FlightSession, bool> stop, Action<FlightSession>? hand = null)
            {
                mission = Missions.All.First(m => m.Key == key); hangar.Selected = ac; Start(); view = v; var q = flight!;
                while (q.Outcome == Outcome.Flying && q.Time < 900 && !stop(q)) { q.Pilot.Fly(q, 1 / 30.0, false); hand?.Invoke(q); q.Update(1 / 30.0); }
                Settle(); Snap(name);
            }
            Alarm("N1", 0, 0, "53_fire", q => q.Alarm.Warning); Alarm("N15", 4, 1, "53_shear", q => q.Alarm.Call == "shear"); Alarm("T2", 2, 0, "53_pull", q => q.Alarm.Call == "pull", q => { if (q.S.WheelAgl < 420) q.In.Pitch = -1; });
            Alarm("N22", 1, 1, "53_many", q => q.Alarm.List.Count > 1 && q.Alarm.Caution);
        }
        if (Want("51_keys"))
        {   // the real keys, from the gate to a stop on the taxiway
            unsafe void Hold(KeyboardKey k, double seconds) { AutomationEvent e = default; e.Params[0] = (int)k; e.Type = 2; PlayAutomationEvent(e); for (double t = 0; t < seconds; t += 1 / 60.0) Frame(1 / 60f); e.Type = 1; PlayAutomationEvent(e); Frame(1 / 60f); }
            void Must(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) Environment.ExitCode = 1; }
            foreach (bool auto in new[] { false, true })
            {
                Choose("LHR", "DXB"); mission = null; trip = null; hangar.Selected = 0; Start(); var q = flight!; q.AutoPilot = false; while (q.Boarded < 1) q.Update(0.05);
                Hold(KeyboardKey.Enter, 0.1); Must(q.Stage == Stage.Pushback, "Enter calls the tug"); while (q.NoStart != null) q.Update(0.05);
                bool All(EngineState e) { for (int i = 0; i < 4; i++) if (q.S.EngineAt(i) != e) return false; return true; }
                for (int i = 0; i < 4; i++) Hold(KeyboardKey.Five + i, 0.1); Must(All(EngineState.Restarting), "5 to 8 start the engines"); Snap("51_start"); while (q.Stage == Stage.Pushback || All(EngineState.Restarting)) q.Update(0.05); for (int i = 0; i < 200; i++) q.Update(0.05); Must(All(EngineState.Running), "all four run");
                q.AutoPilot = auto; Settle();
                Hold(KeyboardKey.Null, 3); Must(q.S.GsKts < 4 && q.In.Throttle == 0, $"nothing taxis by itself, auto-pilot {auto}: {q.S.GsKts:0.0} kt");
                Hold(KeyboardKey.LeftShift, 0.9); Must(q.In.Throttle > 0.3, $"Shift adds power: {q.In.Throttle:0.00}"); Hold(KeyboardKey.Null, 5); Must(q.S.GsKts > 5, $"it rolls: {q.S.GsKts:0.0} kt");
                double h = q.S.HeadingDeg; Hold(KeyboardKey.E, 1.5); double right = AngleDiff(q.S.HeadingDeg, h); Hold(KeyboardKey.Null, 1); Must(right > 3, $"E turns right: {right:0.0} deg"); h = q.S.HeadingDeg; Hold(KeyboardKey.Q, 3); right = AngleDiff(q.S.HeadingDeg, h); Must(right < -3, $"Q turns left: {right:0.0} deg");
                Hold(KeyboardKey.LeftControl, 1.2); Hold(KeyboardKey.Space, 6); Must(q.In.Throttle == 0 && q.S.GsKts < 1, $"Ctrl and Space stop it: {q.S.GsKts:0.0} kt"); Snap("51_keys");
                for (int i = 0; i < 4; i++) Hold(KeyboardKey.Five + i, 0.1); Must(All(EngineState.Off), "5 to 8 stop them again");
                q.Trigger(Failure.FuelLeak, 900); Hold(KeyboardKey.Null, 0.2); Must(q.Alarm.Caution, "a fuel leak lights the caution"); Hold(KeyboardKey.Nine, 0.1); Must(!q.Alarm.Caution && q.Alarm.List.Count == 1, "9 silences it, the message stays");
            }
        }
        if (Want("50_"))
        {   // taxi, radio, passengers
            Choose("LHR", "DXB"); mission = null; trip = null; hangar.Selected = 4; Start(); var q = flight!;
            void To(Func<bool> stop) { while (!stop() && q.Outcome == Outcome.Flying && q.Time < 60000) { q.Pilot.Fly(q, 1 / 20.0, true); q.Update(1 / 20.0); } Settle(); }
            To(() => q.StageTime > 12); Snap("50_board"); gateView = false; view = 1; lookYaw = 120; Snap("50_board2"); lookYaw = -100; Snap("50_board3"); lookYaw = 0; view = 0; Snap("50_gate0"); view = 3; Snap("50_gate3"); Cost("50_cabin");
            view = 1; To(() => q.Stage == Stage.Pushback && q.StageTime > 20); Snap("50_push"); To(() => q.Stage == Stage.TaxiOut && q.StageTime > 3); Snap("50_tug");
            To(() => q.Move!.Index > 60); view = 0; Snap("50_taxi0"); view = 1; Snap("50_taxi1"); To(() => q.Move == null || q.Move.Index * 4 > q.Move.HoldAt - 90); view = 0; Snap("50_hold0"); view = 1; Snap("50_hold1");
            To(() => q.Stage == Stage.Flying); view = 0; Snap("50_lined0"); To(() => q.S.WheelAgl > 700); view = 3; Snap("50_cabin"); q.In.Roll = 1; for (int i = 0; i < 50; i++) { q.In.Roll = 1; q.Update(0.05); Frame(1 / 60f); } Snap("50_bank");
            hangar.Selected = 1; trip = null; Start(); q = flight!; q.PlaceOnFinal(); To(() => q.Stage == Stage.TaxiIn); view = 0; Snap("50_vacate0"); view = 1; Snap("50_vacate1"); To(() => q.Move == null || q.Move.Left < 120); view = 0; Snap("50_stand0"); view = 1; Snap("50_stand1");
            To(() => q.Stage == Stage.Parked); endTimer = 8; Snap("50_leave"); endTimer = 20; Snap("50_result");
        }
        if (Want("40_"))
        {
            mission = null; hangar.Selected = 4; Choose("SYD", "LAX"); world.lon = -165; world.lat = 0;
            screen = Screen.World; Snap("40_world"); world.flat = true; Snap("40_flat"); world.flat = false; screen = Screen.Hangar; Snap("40_hangar");
            trip = world.TripFor(4)!; Start(); var r = flight!; void Until(Func<bool> stop, float limit) { double end = r.Time + limit; while (!stop() && r.Outcome == Outcome.Flying && r.Time < end) { r.Pilot.Fly(r, 1 / 20.0, true); r.Update(1 / 20.0); } Settle(); }
            Until(() => r.S.WheelAgl > 500, 900); Snap("40_climb"); view = 1; Snap("40_climb1"); view = 0; Until(() => r.Leg == 2 && r.Nav.DmeNm < 30, 20000); Snap("40_wpt"); view = 1; Snap("40_wpt1"); view = 0; showMap = true; Snap("40_map"); showMap = false;
            Until(() => r.Nav.Ils && r.Nav.PathM < 9000, 20000); Snap("40_final"); view = 1; Snap("40_final1"); view = 0; r.Pilot.Reset();
            Until(() => r.S.WheelAgl < 80, 900); double t0 = r.Time; while (r.Nav.Ils && r.Time < t0 + 200) { r.In.Throttle = 1; r.In.GearDown = 0; r.In.FlapsNotch = 1; r.In.Pitch = Clamp((5 - r.S.GammaDeg) * 0.2 - r.S.PitchRate * 0.16, -1, 1); r.In.Roll = 0; r.Update(1 / 20.0); }
            r.Pilot.Reset(); for (int i = 0; i < 1500; i++) { r.Pilot.Fly(r, 1 / 20.0, true); r.Update(1 / 20.0); } Settle(); Snap("40_again"); view = 1; Snap("40_again1"); view = 0;
            Until(() => r.S.OnGround != 0, 3000); r.AutoPilot = false; while (r.Outcome == Outcome.Flying && r.Time < 60000) { r.Pilot.Help(r, 1 / 20.0, default, true); r.Update(1 / 20.0); if (r.S.GsKts is < 90 and > 89) Snap("40_roll"); }
            recorded = true; endTimer = 14; Snap("40_refuel"); r.AutoPilot = true; endTimer = 30; Frame(1 / 60f); Console.WriteLine($"continue: {flight!.Route!.Dep.Code}-{flight.Route.Arr.Code} leg {flight.TripLeg + 1}, {flight.S.Fuel / 1000:0.0} t, {flight.Outcome}"); Snap("40_leg2"); Console.WriteLine($"trip flight: {r.Outcome} {r.Result}");
        }
        if (Want("22_takeoff") || Want("23_enroute") || Want("25_pause"))
        {
            mission = null; hangar.Selected = 2; Start(); Snap("22_takeoff"); view = 1; Settle(); Snap("22_takeoff_chase"); Cost("22_takeoff"); view = 0;
            var r = flight!; while (r.Time < 700 && r.Outcome == Outcome.Flying) { r.Pilot.Fly(r, 1 / 30.0, true); r.Update(1 / 30.0); }
            Snap("23_enroute"); Cost("23_enroute"); showMap = true; Snap("24_route_map"); showMap = false; paused = true; Snap("25_pause"); paused = false; showHelp = true; Snap("26_help"); showHelp = false; r.AutoPilot = true; Snap("27_auto"); r.AutoPilot = false;
        }
    }
}
