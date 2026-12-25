using static Landingz.Units;

namespace Landingz;

public enum Outcome { Flying, Won, Lost }
/// <summary>Boarding at the gate, the tug, the taxi to the runway; after the rollout the taxi to a gate. Everything between is Flying.</summary>
public enum Stage { Flying, Gate, Pushback, TaxiOut, TaxiIn, Parked }
public enum Tone { Info, Good, Caution, Warning }
public record struct Message(string Text, Tone Tone, double Time);
public record struct Ring(double X, double Y, double Z, bool Passed, bool Missed);

/// <summary>One flight: owns the native engine, scenario script, navigation and the win/lose rules. No rendering.</summary>
public sealed unsafe class FlightSession : IDisposable
{
    public const double MaxTouchdownFpm = 900, MaxTouchdownG = 3.6, RingRadius = 130;
    const double RingSpacing = 2300;

    public readonly int AircraftId;
    public readonly AircraftProfile Ac;
    public readonly Mission? Mission;
    public readonly Route? Route;
    public readonly bool RandomEmergency;

    public FlightState S;
    public FlightInput In;
    public FlightEnv Env;
    public Nav Nav;
    /// <summary>Airport whose threshold is the local origin, or null while en route.</summary>
    public Airport? Site;
    public Airport Destination;
    public TerrainField Terrain;
    public double AnchorLat, AnchorLon, Lat, Lon, Time;
    public int Leg;                       // index of the active route waypoint
    public Outcome Outcome;
    public string Result = "";
    public int StarsEarned, Score;
    public readonly List<Message> Messages = new();
    public Ring[] Rings = Array.Empty<Ring>();
    public Weather Weather;
    public readonly Autopilot Pilot = new();
    public bool RouteHold, Assist, AutoPilot;
    /// <summary>Either helper is on: gentler rules apply.</summary>
    public bool Eased => Assist || AutoPilot;
    /// <summary>Touchdown limits; the landing assist also makes the rules more forgiving.</summary>
    public double LimitFpm => Eased ? 1200 : MaxTouchdownFpm;
    public double LimitG => Eased ? 4.5 : MaxTouchdownG;
    public double LimitZone => (Site ?? Destination).TouchdownZone * (Eased ? 2 : 1.5);
    public bool CanRestart => Mission is not { Training: false, Id: 6 or 25 };

    public Stage Stage { get => stage; private set { stage = value; stageAt = Time; } }
    Stage stage; double stageAt;
    /// <summary>Seconds since the stage began.</summary>
    public double StageTime => Time - stageAt;
    /// <summary>0 to 1: passengers aboard and fuel in the tanks.</summary>
    public double Boarded => Stage == Stage.Gate ? Math.Min(1, StageTime / BoardSec) : 1;
    const double BoardSec = 30, BridgeSec = 8, PushMs = 3;
    /// <summary>Fuel ordered for this leg, in kg.</summary>
    public readonly double FuelOrdered;
    TaxiPath? push; double pushed;
    /// <summary>The line to follow on the ground, while taxiing.</summary>
    public TaxiPath? Move;
    public readonly Alarms Alarm = new();
    public bool Taxiing => Stage is Stage.TaxiOut or Stage.TaxiIn;
    public readonly Atc Radio;
    public readonly Passengers Cabin;
    readonly bool taxi;

    nint handle;
    readonly Random rng;
    readonly List<FailureEvent> pending = new();
    double windX, windZ, randomAt = -1, offRunwayTime;
    double prevRingAlong = double.MinValue;
    int prevFailures;
    readonly EngineState[] prevEngines = new EngineState[4];
    bool wasOnGround, everAirborne;
    int join;                             // side of the point that leads back to the approach, 0 when not needed

    public FlightSession(int aircraft, Mission mission)
    {
        AircraftId = aircraft; Ac = Native.Profile(aircraft); Mission = mission; rng = new Random(mission.Id); Radio = new Atc(20 + mission.Id); Cabin = new Passengers(aircraft, mission.Id);
        Destination = mission.Site; Weather = Destination.Weather; Terrain = new TerrainField(Destination);
        handle = Native.flight_create(aircraft);
        AnchorAt(Destination);
        StartOnApproach(mission.StartNm, mission.StartAglFt, mission.StartKias, mission.OffsetNm, mission.FuelKg);
        foreach (var e in mission.Failures)
            pending.Add(e.Failure == Failure.EngineFail && e.Param > Ac.Engines ? e with { Param = Ac.Engines - 1 } : e);
        Light();
        if (mission.Goal == Goal.Rings) BuildRings();
        Say(mission.Tip, Tone.Info);
    }

    public FlightSession(int aircraft, Route route, bool randomEmergency, int seed, bool taxi = false, double fuelKg = 0)
    {
        FuelOrdered = fuelKg > 0 ? fuelKg : route.FuelKg;
        AircraftId = aircraft; Ac = Native.Profile(aircraft); Route = route; RandomEmergency = randomEmergency; rng = new Random(seed); Radio = new Atc(20 + rng.Next(79)); Cabin = new Passengers(aircraft, rng.Next(1000));
        this.taxi = taxi;
        departUtc = Clock.Utc(12 * 60, route.Dep);
        Destination = route.Arr; Weather = route.Dep.Weather; Terrain = new TerrainField(route.Dep);
        handle = Native.flight_create(aircraft);
        AnchorAt(route.Dep);
        Leg = 1;
        var (x, z) = route.Dep.ToWorld(Math.Min(60, route.Dep.Length * 0.1), 0); double facing = route.Dep.HeadingDeg;
        if (taxi && Taxiways.At(route.Dep)) { var way = new Taxiways(route.Dep); Stage = Stage.Gate; push = way.Push(Ac); Move = way.Out(Ac); }
        int flaps = push != null ? 0 : 1;                  // at the gate everything is still off and the flaps are in
        In = new FlightInput { FlapsNotch = flaps, GearDown = 1 };
        SetEnv(true);
        Native.flight_init(handle, new FlightInit { X = x, Y = route.Dep.Elev + Ac.GearHeight, Z = z, HeadingDeg = facing, Fuel = FuelOrdered, FlapsNotch = flaps, GearDown = 1, OnGround = 1, EnginesOff = 1 - flaps }, out S);
        S.OnGround = 1;                                    // the engine only finds out on its first step
        if (push != null) Place(0);
        wasOnGround = true;
        if (randomEmergency) randomAt = (Stage == Stage.Gate ? 400 : 90) + rng.NextDouble() * 180;
        Light();
        UpdateNav();
        if (Stage != Stage.Gate) Say($"Cleared for takeoff runway {route.Dep.Runway}. Full throttle, rotate at {RotateKts:0} kt", Tone.Info);
        Say("Once airborne: N holds the route, X speeds up time", Tone.Info);
    }

    /// <summary>Until the tug lets go the aircraft is placed, not flown: the main wheels run along the push line and the body follows them.</summary>
    void Place(double dt)
    {
        int i = Math.Min((int)(pushed / TaxiPath.Step), push!.Points.Length - 2); double t = pushed / TaxiPath.Step - i, h0 = push.HeadingAt(i);
        double turn = h0 + AngleDiff(push.HeadingAt(i + 1), h0) * Clamp(t, 0, 1) + 180;
        var (p, q) = (push.Points[i], push.Points[i + 1]);
        var (x, z) = push.Ap.ToWorld(p.a + (q.a - p.a) * t + Math.Cos(turn * Deg) * Ac.MainGearZ, p.l + (q.l - p.l) * t + Math.Sin(turn * Deg) * Ac.MainGearZ);
        double left = Math.Min(FuelOrdered, 6000);
        Native.flight_tow(handle, new FlightInit { X = x, Y = Route!.Dep.Elev + Ac.GearHeight, Z = z, HeadingDeg = Wrap360(push.Ap.HeadingDeg + turn), Fuel = Stage == Stage.Gate ? left + (FuelOrdered - left) * Boarded : -1 }, In, dt, out S);
    }

    /// <summary>Why no engine can be started now, or null.</summary>
    public string? NoStart => Stage == Stage.Gate ? "Start the engines during the pushback" : Stage == Stage.Pushback && StageTime < BridgeSec ? "Wait until the jet bridge is clear" : Chocked ? "The flight is over: leave the engines off" : null;
    int cut = -1; double cutAt;

    /// <summary>The start and fuel cut-off switches of one engine, counted from 0.</summary>
    public void Engine(int i, bool start)
    {
        if (Outcome != Outcome.Flying || i < 0 || i >= Ac.Engines) return;
        var was = S.EngineAt(i); string name = $"Engine {i + 1}";
        if (start && NoStart is { } why) { Say(why, Tone.Caution); return; }
        if (!start && was == EngineState.Running && (S.OnGround == 0 || S.GsKts > 60) && !(cut == i && Watched - cutAt < 5))      // a slip of the hand must not cost an engine
        { cut = i; cutAt = Watched; Say($"{name} is needed now. Press again to shut it down", Tone.Warning); return; }
        cut = -1;
        switch ((ChecklistResult)Native.flight_engine(handle, i, start ? 1 : 0))
        {
            case ChecklistResult.Started: Say(name + " starting", Tone.Info); break;
            case ChecklistResult.Done: Say(was == EngineState.Fire ? $"Fire out, engine {i + 1} shut down" : name + " shut down", was == EngineState.Fire ? Tone.Good : Tone.Info); break;
            case ChecklistResult.Failed:
                Say(name + (was is EngineState.Failed or EngineState.Shutdown ? " is damaged and cannot be started" : S.Fuel <= 0 ? ": no fuel" : S.InAsh != 0 ? ": still in ash" : S.IasKts < 130 ? ": too slow for a restart, need 130 kt" : ": no ignition"), Tone.Warning); break;
            default: Say(name + (was == EngineState.Restarting ? " is already starting" : start ? " is already running" : " is already stopped"), Tone.Info); break;
        }
    }

    /// <summary>Standing at the gate after the flight. It ends when the engines have been stopped.</summary>
    public bool Chocked { get; private set; }
    bool Quiet { get { for (int i = 0; i < Ac.Engines; i++) if (S.EngineAt(i) is EngineState.Running or EngineState.Restarting or EngineState.Fire || S.N1[i] > 6) return false; return true; } }

    /// <summary>Calls the tug once everyone is aboard and the tanks are filled.</summary>
    public void PushBack()
    {
        if (Stage != Stage.Gate) return;
        if (Boarded < 1) { Say("Still boarding and refuelling", Tone.Caution); return; }
        Native.flight_set_fuel(handle, FuelOrdered); Stage = Stage.Pushback; Say("Pushing back. Start the engines", Tone.Info);
    }

    void AtGate(double dt)
    {
        if (Stage == Stage.Gate && AutoPilot && Boarded >= 1) PushBack();
        double end = (push!.Points.Length - 2) * TaxiPath.Step + 0.01;
        if (Stage == Stage.Pushback && StageTime > BridgeSec) pushed = Math.Min(end, pushed + dt * Math.Min(PushMs, Math.Min(0.3 + (StageTime - BridgeSec) * 0.5, 0.3 + (end - pushed) * 0.4)));
        Place(dt); In.Throttle = 0;                          // nothing the player holds may shoot off once the tug lets go
        if (Stage == Stage.Pushback && end - pushed < 0.05) { Stage = Stage.TaxiOut; Say($"Tug clear. You taxi now: Q and E steer", Tone.Good); }
    }

    public double RotateKts => Ac.StallKts * 1.22 * Math.Sqrt(S.Mass / Ac.LandingMass);
    public double DistanceToGoNm => Site == Destination && (Route == null || Leg == Route.Points.Length - 1) ? Nav.Ils ? Nav.DmeNm : Nav.PathM / Nm : Route!.ToGoNm(Leg, Lat, Lon);
    /// <summary>Time to the destination at the present ground speed, or cruise speed when that is still to come.</summary>
    public double MinutesToGo => S.GsKts > 60 ? DistanceToGoNm / Math.Max(S.GsKts, DistanceToGoNm > 150 ? 440 : Math.Min(300, 140 + DistanceToGoNm * 4)) * 60 : 0;      // a slow climb-out does not last
    /// <summary>Seconds as the player sees them, without the fast time of fast time; messages fade by it.</summary>
    public double Watched { get; private set; }
    double departUtc;
    /// <summary>When this leg left the gate, in minutes of UTC. It sets the clock, and with it day and night.</summary>
    public double DepartUtc { get => departUtc; set { departUtc = value; Light(); } }
    public double ClockUtc => departUtc + Time / 60;
    /// <summary>Expected time at the gate at the destination.</summary>
    public double EtaUtc => Outcome == Outcome.Won ? ClockUtc : Stage == Stage.TaxiIn ? ClockUtc + Move!.Left / 480 : AtDeparture && S.GsKts < 100 ? ClockUtc + Route!.Minutes + (Stage == Stage.Flying ? 3 : 9)
        : DistanceToGoNm < 150 ? ClockUtc + MinutesToGo + 3 : ClockUtc + DistanceToGoNm / Route.PlanKts * 60 + 9 + 8 * Math.Max(0, 1 - S.Y / (Route!.CruiseFt * Ft));      // the rest of the climb, the descent and the taxi are slower
    /// <summary>0 by day, 1 at night.</summary>
    public double Darkness { get; private set; }

    /// <summary>World routes follow the clock; missions keep the light they were written for.</summary>
    void Light()
    {
        if (Route == null) { Darkness = Weather.Night ? 1 : 0; return; }
        Darkness = Clock.Darkness(ClockUtc, Lon);
        if (Weather.Night != Darkness > 0.5) Weather = Weather with { Night = Darkness > 0.5 };
    }

    /// <summary>The journey this flight is one leg of.</summary>
    public Trip? Trip;
    public int TripLeg;
    public bool MoreLegs => Trip != null && TripLeg < Trip.Legs.Length - 1;
    /// <summary>Still at the airport the route starts from.</summary>
    public bool AtDeparture => Route != null && Site == Route.Dep;

    public void Say(string text, Tone tone)
    {
        if (text.Length == 0) return;
        Messages.Add(new(text, tone, Watched));
        if (Messages.Count > 40) Messages.RemoveAt(0);
    }

    // ---- setup -------------------------------------------------------------------------------
    void AnchorAt(Airport ap) { Site = ap; AnchorLat = Lat = ap.Lat; AnchorLon = Lon = ap.Lon; }

    void StartOnApproach(double nm, double aglFt, double kias, double offsetNm, double fuel)
    {
        var ap = Destination;
        var (a, l) = Nav.PointOnPath(ap, nm * Nm);
        var (x, z) = ap.ToWorld(a, l + offsetNm * Nm);
        double wheel = aglFt > 0 ? ap.Elev + aglFt * Ft : ap.Elev + (nm * Nm + ap.Aim) * Math.Tan(ap.GlideDeg * Deg) - 25;
        double course = Nav.Approach(ap, x, z, wheel).CourseDeg;
        double vref = Ac.ApproachKts * Math.Sqrt((Ac.Zfw + fuel) / Ac.LandingMass);
        if (kias <= 0) kias = nm > 7 ? Math.Max(vref + 30, 185) : vref + 25;
        int notch = kias < vref + 45 ? 1 : 0;
        In = new FlightInput { FlapsNotch = notch };
        SetEnv(true);
        Native.flight_init(handle, new FlightInit
        {
            X = x, Y = wheel + Ac.GearHeight, Z = z, HeadingDeg = course, GammaDeg = 0, IasKts = kias, Fuel = fuel, FlapsNotch = notch
        }, out S);
        In.Throttle = S.TrimThrottle;
        wasOnGround = false; everAirborne = true;
        UpdateNav();
    }

    void BuildRings()
    {
        double[] lat = { 0, 250, 650, 700, 250, -250 }, up = { 0, 60, 140, 60, -60, -140 };
        double a0 = -Mission!.StartNm * Nm, y0 = S.Y;
        Rings = new Ring[lat.Length];
        for (int i = 0; i < lat.Length; i++)
        {
            var (x, z) = Destination.ToWorld(a0 + RingSpacing * (i + 1), lat[i]);
            Rings[i] = new Ring(x, y0 + up[i], z, false, false);
        }
    }

    /// <summary>Test and screenshot helper, not reachable by the player: puts a route flight on a 12 NM final.</summary>
    internal void PlaceOnFinal()
    {
        if (Route == null || Outcome != Outcome.Flying || (Site == Destination && Nav.DmeNm < Route.FinalNm + 0.5)) return;
        double fuel = Math.Min(S.Fuel, 15000);
        int hadFailures = S.Failures;
        AnchorAt(Destination); departUtc = Clock.Utc(12 * 60, Destination) - Time / 60; Weather = Destination.Weather; Terrain = new TerrainField(Destination);
        Leg = Route!.Points.Length - 1; Stage = Stage.Flying; Move = null; push = null;
        StartOnApproach(Route.FinalNm, 0, 0, 0, Math.Max(fuel, 6000));
        prevFailures = 0; Array.Clear(prevEngines); RouteHold = false; Pilot.Reset();
        if (RandomEmergency && (randomAt > 0 || hadFailures != 0)) randomAt = Time + 15 + rng.NextDouble() * 40;
        Light();
        Say($"12 NM final, runway {Destination.Runway} at {Destination.Name}", Tone.Info);
    }

    /// <summary>How much faster than real time the game runs at a height: quick in the open, true speed for the flare.</summary>
    public static double Pace(double agl) => 1 + 0.5 * Smooth(35, 160, agl);

    // ---- per-frame update --------------------------------------------------------------------
    public void Update(double dt, int warp = 1)
    {
        Watched += dt;
        double left = dt * warp; int failures = S.Failures;
        while (left > 1e-9 && Outcome == Outcome.Flying)
        {
            double slice = Math.Min(left, warp > 1 ? 0.05 : left);
            left -= slice;
            Time += slice;
            if (AutoPilot && Stage == Stage.Flying) Pilot.Fly(this, slice, true);             // taxiing is always done by hand
            else if (RouteHold) Pilot.Fly(this, slice, false);
            if (!AutoPilot) Protect();
            RunScript();
            SetEnv(false, slice);
            if (Chocked) { In.WheelBrake = 1; In.Throttle = In.Yaw = 0; In.Reversers = 0; }
            if (Stage is Stage.Gate or Stage.Pushback) AtGate(slice); else Native.flight_step(handle, In, slice, out S);
            (Lat, Lon) = Route.Geo(AnchorLat, AnchorLon, S.X, S.Z);
            if (Route != null) Reanchor();
            UpdateNav();
            Announce();
            Alarm.Update(this, slice);
            if (Taxiing && Move != null && Site is { } here) { var (a, l) = here.ToRunway(S.X, S.Z); double h = AngleDiff(S.HeadingDeg, here.HeadingDeg) * Deg; Move.Follow(a - Math.Cos(h) * Ac.MainGearZ, l - Math.Sin(h) * Ac.MainGearZ); }
            Judge(slice);
            Radio.Update(this); Cabin.Update(this, slice); Light();
            if (warp > 1 && (Nav.Ils || S.Failures != failures)) break;                          // back to normal speed at once
        }
    }

    /// <summary>Near the ground the controls stop short of a tail or wingtip strike.</summary>
    void Protect()
    {
        if (S.WheelAgl > 15) return;
        In.Pitch = Math.Min(In.Pitch, Clamp((8.2 - S.PitchDeg) * 0.4 - S.PitchRate * 0.12, -0.4, 1));
        if (Math.Abs(S.RollDeg) > 5) In.Roll = S.RollDeg > 0 ? Math.Min(In.Roll, -0.2) : Math.Max(In.Roll, 0.2);
    }

    void SetEnv(bool immediate, double dt = 0)
    {
        var ap = Site ?? Destination;
        double kt = Math.Sqrt(Weather.Headwind * Weather.Headwind + Weather.CrosswindFromRight * Weather.CrosswindFromRight);
        double from = (ap.HeadingDeg + Math.Atan2(Weather.CrosswindFromRight, Weather.Headwind) / Deg) * Deg;
        double tx = Math.Sin(from) * kt * Kt, tz = Math.Cos(from) * kt * Kt;
        double k = immediate ? 1 : Math.Min(1, dt / 20);      // blend between regions
        windX += (tx - windX) * k; windZ += (tz - windZ) * k;

        Env.WindMs = Math.Sqrt(windX * windX + windZ * windZ);
        Env.WindFromDeg = Wrap360(Math.Atan2(windX, windZ) / Deg);
        Env.TurbulenceMs = Weather.Turbulence * 0.6;          // smoother than the forecast, so the aircraft is easier to hold
        Env.RwyHeadingDeg = ap.HeadingDeg; Env.RwyElev = ap.Elev;
        Env.RwyLength = Site == null ? 0 : ap.Length; Env.RwyWidth = ap.Width;
        Env.BrakeMuScale = Taxiing ? 1 : ap.BrakeMuScale; Env.SideMu = Taxiing ? 0.6 : ap.SideMu;      // taxiways are gritted
        Env.Arrestor = ap.Surface == Surface.Carrier ? 1 : 0;
        Env.GroundElev = Math.Max(0, Terrain.Height(S.X, S.Z));
        Env.Seed = 1 + (Mission?.Id ?? 7);
        if (Mission is { } m)
        {
            Env.ShearAltM = m.ShearAltFt * Ft; Env.ShearDeltaMs = m.ShearKts * Kt;
            Env.AshBaseM = m.AshBaseFt * Ft;
            Env.MbStrength = m.MicroburstMs; Env.MbRadius = 1100;
            (Env.MbX, Env.MbZ) = ap.ToWorld(-3600, 150);
        }
        Native.flight_set_env(handle, Env);
    }

    void Reanchor()
    {
        double dDep = Native.flight_geo_distance_nm(Lat, Lon, Route!.Dep.Lat, Route.Dep.Lon);
        double dArr = Native.flight_geo_distance_nm(Lat, Lon, Route.Arr.Lat, Route.Arr.Lon);
        Airport? want = dArr < 40 && dArr < dDep ? Route.Arr : dDep < 40 ? Route.Dep : null;
        bool far = Site == null && S.X * S.X + S.Z * S.Z > Math.Pow(20 * Nm, 2);
        if (want == Site && !far) return;

        double oldX = S.X, oldZ = S.Z;
        if (want != null)
        {
            Site = want; AnchorLat = want.Lat; AnchorLon = want.Lon;
            Terrain = new TerrainField(want);
            Weather = want.Weather;
        }
        else
        {
            Site = null; AnchorLat = Lat; AnchorLon = Lon;
            Terrain = new TerrainField(Lat, Lon, Terrain.Ox + oldX, Terrain.Oz + oldZ);
            Weather = new Weather(Sky.Clear, Weather.Night, 12, 0, 0.3);
        }
        var (x, z) = Route.Local(AnchorLat, AnchorLon, Lat, Lon);
        S.X = x; S.Z = z;
        Native.flight_set_position(handle, x, S.Y, z);
    }

    void UpdateNav()
    {
        double wheel = S.Y - Ac.GearHeight;
        if (Route == null) { Nav = OnApproach(wheel); return; }

        int was = Leg, last = Route.Points.Length - 1;
        var track = Route.Track(ref Leg, Lat, Lon);
        if (Leg != was) Say(Leg == last ? $"Approach to runway {Destination.Runway}" : $"Next waypoint {Route.Points[Leg].Name}", Tone.Info);
        if (track is { } t) { Nav = t; return; }
        if (Site == Destination) { Nav = OnApproach(wheel); return; }
        double brg = Native.flight_geo_bearing(Lat, Lon, Destination.Lat, Destination.Lon);
        Nav = new Nav { Mode = "GPS", Waypoint = Destination.Code, DmeNm = DistanceToGoNm, BearingDeg = brg, CourseDeg = brg, TargetAltM = Math.Max(S.Y, Route.Points[^2].AltFt * Ft) };
    }

    /// <summary>Final approach, or the way back round to it after a missed approach.</summary>
    Nav OnApproach(double wheel)
    {
        var ap = Destination; var n = Nav.Approach(ap, S.X, S.Z, wheel);
        bool powered = false; for (int i = 0; i < Ac.Engines; i++) powered |= S.EngineAt(i) is EngineState.Running or EngineState.Fire;
        if (Rings.Length > 0 || S.OnGround != 0 || !powered || !everAirborne) { join = 0; return n; }
        if (join == 0 && n.Lost(ap))
        {
            join = n.XtkM < 0 ? -1 : 1;
            Say(n.PathM < 0 ? "Missed the approach. Follow the guidance round for another try" : "Too far off to join from here. Follow the guidance round", Tone.Caution);
        }
        if (join == 0) return n;
        var j = Nav.Join(ap, S.X, S.Z, wheel, join);
        if (j.DmeNm > 1.8) return j;
        join = 0; Say($"Approach to runway {ap.Runway}", Tone.Info);
        return n;
    }

    // ---- scripted failures and checklist -------------------------------------------------------
    void RunScript()
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var e = pending[i];
            if ((e.AfterSec > 0 && Time >= e.AfterSec) || (e.AtNm > 0 && Nav.PathM <= e.AtNm * Nm))
            {
                Trigger(e.Failure, e.Param);
                pending.RemoveAt(i);
            }
        }
        if (randomAt > 0 && Time >= randomAt && S.WheelAgl > 300)
        {
            randomAt = -1;
            (Failure f, double p)[] pool =
            {
                (Failure.EngineFire, rng.Next(Ac.Engines)), (Failure.EngineFail, rng.Next(Ac.Engines)), (Failure.FlameoutAll, 1),
                (Failure.HydraulicLeak, 0), (Failure.GearJam, 0), (Failure.TrimRunaway, 0), (Failure.Electrical, 0),
                (Failure.Instruments, 0), (Failure.Lightning, 40), (Failure.RudderHardover, 0)
            };
            var (fail, param) = pool[rng.Next(pool.Length)];
            Trigger(fail, param);
        }
    }

    public void Trigger(Failure f, double param) => Native.flight_trigger_failure(handle, (int)f, param);

    public void Checklist(ChecklistItem item)
    {
        var r = (ChecklistResult)Native.flight_checklist(handle, (int)item);
        string name = item switch
        {
            ChecklistItem.FireHandle => "Fire handle", ChecklistItem.AuxHydraulics => "Auxiliary hydraulic pump",
            ChecklistItem.EngineRestart => "Engine restart", _ => "Gravity gear drop"
        };
        Say(r switch
        {
            ChecklistResult.Done => item == ChecklistItem.FireHandle ? "Fire out, engine shut down" : name + " on",
            ChecklistResult.Started => name + " started",
            ChecklistResult.Failed => S.InAsh != 0 ? "Restart failed: still in ash" : S.IasKts < 130 ? "Restart failed: need 130 kt" : "Restart failed: no ignition",
            _ => name + ": not needed"
        }, r == ChecklistResult.Failed ? Tone.Warning : r == ChecklistResult.NotNeeded ? Tone.Info : Tone.Good);
    }

    static readonly string[] FailureText =
    {
        "", "", "ALL ENGINES FLAMED OUT", "HYDRAULIC LEAK  [2] aux pump", "GEAR JAMMED  [4] gravity drop",
        "RUDDER HARDOVER  [2] standby pump", "PITCH TRIM RUNAWAY  hold nose down", "FLAP ASYMMETRY  [2] aux pump",
        "GENERATORS LOST  on battery", "PRIMARY DISPLAYS FAILED", "FUEL LEAK", "LIGHTNING STRIKE  avionics rebooting", "RUNWAY LIGHTS OUT"
    };

    void Announce()
    {
        int fresh = S.Failures & ~prevFailures;
        for (int i = 0; i < FailureText.Length; i++)
            if ((fresh >> i & 1) != 0) Say(FailureText[i], Tone.Warning);
        prevFailures = S.Failures;
        for (int i = 0; i < Ac.Engines; i++)
        {
            var e = S.EngineAt(i);
            if (e == prevEngines[i]) continue;
            if (e == EngineState.Fire) Say($"ENGINE {i + 1} FIRE  [1] fire handle", Tone.Warning);
            else if (e == EngineState.Failed) Say($"ENGINE {i + 1} FAILED", Tone.Warning);
            else if (e == EngineState.Flameout && S.Fuel <= 0) Say($"ENGINE {i + 1} out of fuel", Tone.Warning);
            else if (e == EngineState.Running) Say($"Engine {i + 1} running", Tone.Good);
            prevEngines[i] = e;
        }
    }

    // ---- rules ---------------------------------------------------------------------------------
    void Lose(string why) { if (Outcome == Outcome.Flying) { Outcome = Outcome.Lost; Result = why; } }

    void Judge(double dt)
    {
        if (S.Crash != Crash.None)
        {
            Lose(S.Crash switch
            {
                Crash.WingStrike => "Wingtip struck the ground", Crash.TailStrike => "Tail strike",
                Crash.Belly => "Touched down without the gear locked", Crash.HardLanding => $"Landing gear collapsed at {S.TdFpm:0} fpm",
                Crash.Overspeed => $"Airframe broke up above Vne ({Ac.VneKts:0} kt)", Crash.Fire => "Engine fire burned through the wing",
                Crash.OverG => "Structural load limit exceeded", _ => Env.GroundElev <= 0.01 ? "Hit the water" : "Hit terrain"
            });
            return;
        }
        if (Rings.Length > 0) { JudgeRings(); return; }
        if (Stage is Stage.Gate or Stage.Pushback) return;

        if (Stage == Stage.TaxiOut)
        {
            var (a, l) = Site!.ToRunway(S.X, S.Z);
            if (a > 0 && Math.Abs(l) < 12 && Math.Abs(AngleDiff(S.HeadingDeg, Site.HeadingDeg)) < 5) { Stage = Stage.Flying; Move = null; Pilot.Reset(); Say($"Lined up on runway {Site.Runway}. Full throttle, rotate at {RotateKts:0} kt", Tone.Good); }
            else if (S.GsKts > 70 || S.WheelAgl > 3) Lose("Took off before reaching the runway");
            return;
        }
        if (Stage == Stage.TaxiIn)
        {
            if (!Chocked && (Move!.Left < 8 && S.GsKts < 1 || Move.Left < 1 && Move.Off < 12))                              // on the stop line: the chocks go in
            {
                if (S.GsKts < 12) { Chocked = true; Say("On the stand. Stop the engines", Tone.Good); } else Lose("Ran into the terminal");
            }
            if (Chocked && Quiet) Park();
            return;
        }
        bool ground = S.OnGround != 0;
        if (!ground) everAirborne = true;
        var ap = Site;
        if (ground && ap != null)
        {
            var (a, l) = ap.ToRunway(S.X, S.Z);
            bool off = a < (Eased ? -150 : -60) || a > ap.Length || Math.Abs(l) > ap.Width / 2 + (Eased ? 10 : 5);
            offRunwayTime = off ? offRunwayTime + dt : 0;
            if (off && a > ap.Length) Lose("Ran off the end of the runway");
            else if (off && a < 0) Lose("Landed short of the runway");
            else if (offRunwayTime > 3) Lose("Left the side of the runway");
        }
        else if (ground) Lose("Landed away from an airport");

        if (ground && !wasOnGround && S.Touchdowns == 1 && ap == Destination)
            Say($"Touchdown {S.TdFpm:0} fpm", S.TdFpm > -LimitFpm ? Tone.Good : Tone.Warning);
        wasOnGround = ground;

        if (Outcome != Outcome.Flying || !ground || !everAirborne || S.Touchdowns == 0 || ap != Destination || S.GsKts > (taxi && Taxiways.At(ap!) ? 25 : 1)) return;
        if (S.TdFpm < -LimitFpm) Lose($"Touchdown too hard: {S.TdFpm:0} fpm, limit -{LimitFpm:0}");
        else if (S.TdG > LimitG) Lose($"Touchdown load {S.TdG:0.0} g, limit {LimitG:0.0} g");
        else if (S.TdAlong > LimitZone) Lose($"Touched down {S.TdAlong / Ft:0} ft in, beyond the {LimitZone / Ft:0} ft touchdown zone");
        else
        {
            double pts = 100 - Math.Abs(S.TdLateral) * 1.2 - Math.Max(0, -S.TdFpm - 240) / 12
                       - 15 * Math.Max(0, S.TdAlong - ap.Aim * 1.8) / ap.TouchdownZone;
            landedScore = (int)Clamp(pts, 10, 100);
            if (S.GsKts > 1)
            {
                var (a, l) = ap!.ToRunway(S.X, S.Z);
                Move = new Taxiways(ap).In(a, l, 150, Ac);
                if (Move == null && S.GsKts > 1) return;                                          // no exit left: stop here
                In.Reversers = In.WheelBrake = In.Airbrake = 0; In.Throttle = In.Yaw = 0;              // whatever helper braked, the player starts with clean controls
                Stage = Stage.TaxiIn; Say("Down safely. Taxi to the gate: Q and E steer", Tone.Good); return;
            }
            Win(landedScore, "Stopped on the runway");
        }
    }

    int landedScore;
    /// <summary>Ends a flight that is already down: at the gate, or earlier when the player has seen enough taxiing.</summary>
    public void Park()
    {
        if (Stage != Stage.TaxiIn || Outcome != Outcome.Flying) return;
        if (Chocked && !Quiet) { for (int i = 0; i < Ac.Engines; i++) if (S.EngineAt(i) is EngineState.Running or EngineState.Restarting) Engine(i, false); return; }
        bool stand = Chocked; if (stand) { Stage = Stage.Parked; Cabin.Update(this, 0.01); }
        Win(landedScore, stand ? "Parked at the gate" : "Landed safely");
    }

    void Win(int score, string text)
    {
        Outcome = Outcome.Won; Result = text; Score = score;
        StarsEarned = score >= 85 ? 3 : score >= 60 ? 2 : 1;
    }

    void JudgeRings()
    {
        var (a, _) = Destination.ToRunway(S.X, S.Z);
        double from = prevRingAlong == double.MinValue ? a : prevRingAlong;
        prevRingAlong = a;
        for (int i = 0; i < Rings.Length; i++)
        {
            ref var r = ref Rings[i];
            var (ra, _) = Destination.ToRunway(r.X, r.Z);
            if (r.Passed || r.Missed || ra < from || ra > a) continue;
            double d = Math.Sqrt(Math.Pow(S.X - r.X, 2) + Math.Pow(S.Y - r.Y, 2) + Math.Pow(S.Z - r.Z, 2));
            if (d < RingRadius) { r.Passed = true; Say($"Ring {i + 1} of {Rings.Length}", Tone.Good); }
            else { r.Missed = true; Say($"Missed ring {i + 1}", Tone.Caution); }
        }
        int missed = Rings.Count(r => r.Missed), passed = Rings.Count(r => r.Passed);
        if (missed > 2) Lose("Missed more than two rings");
        else if (missed + passed == Rings.Length) Win(missed == 0 ? 100 : missed == 1 ? 75 : 40, $"{passed} of {Rings.Length} rings");
    }

    public void Dispose()
    {
        if (handle != 0) Native.flight_destroy(handle);
        handle = 0;
    }
}
