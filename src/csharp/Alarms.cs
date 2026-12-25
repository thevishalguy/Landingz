using static Landingz.Units;

namespace Landingz;

/// <summary>The warning computers. They list what is wrong, light the master lights and choose the one danger to call out; sounds and displays only read the result.</summary>
public sealed class Alarms
{
    public List<(string Text, bool Red)> List { get; private set; } = new();
    List<(string Text, bool Red)> before = new();
    /// <summary>The master lights: on from a new message until the pilot presses them or the cause is gone.</summary>
    public bool Warning { get; private set; }
    public bool Caution { get; private set; }
    /// <summary>Cautions raised so far; each one sounds once.</summary>
    public int Chimes { get; private set; }
    /// <summary>Stall, windshear, ground proximity and speed: the most urgent one is spoken and shown large.</summary>
    public string? Call { get; private set; }

    public static readonly Dictionary<string, (string Text, bool Red)> Calls = new()
    {
        ["stall"] = ("STALL", true), ["shear"] = ("WINDSHEAR", true), ["pull"] = ("PULL UP", true), ["terrain"] = ("TERRAIN", true), ["low"] = ("TOO LOW, TERRAIN", true), ["gear"] = ("TOO LOW, GEAR", true), ["flaps"] = ("TOO LOW, FLAPS", true),
        ["sink"] = ("SINK RATE", false), ["dont"] = ("DON'T SINK", false), ["bank"] = ("BANK ANGLE", false), ["glide"] = ("GLIDE SLOPE", false), ["speed"] = ("SPEED LOW", false)
    };

    public static bool Airbus(FlightSession f) => !Cockpit.Specs[f.AircraftId].Yoke;
    public void Silence() => Warning = Caution = false;

    bool fire, locked;                                     // locked: overspeed and configuration sound until they are put right
    /// <summary>The continuous sound: Boeing rings a bell for fire and wails for the rest, Airbus repeats one chime and has a cricket for the stall.</summary>
    public Sfx.Fx? Horn(bool airbus) => airbus && Call == "stall" ? Sfx.Fx.Cricket : !Warning && !locked ? null : airbus ? Sfx.Fx.Chimes : fire && Warning ? Sfx.Fx.Bell : Sfx.Fx.Siren;

    double agl, peak, closure, calmX, calmZ, since, hold; string? next; bool started;

    public void Update(FlightSession f, double dt)
    {
        ref var s = ref f.S; ref var u = ref f.In;
        bool air = s.OnGround == 0, rings = f.Rings.Length > 0, leaving = f.AtDeparture, final = f.Nav.Ils && !rings && !leaving; double was = agl; agl = s.WheelAgl / Ft;
        if (!started || Math.Abs(agl - was) > 400) { started = true; was = agl; closure = 0; calmX = s.WindX; calmZ = s.WindZ; }      // the first step, or the aircraft was placed somewhere else
        closure += ((was - agl) / dt * 60 - closure) * Math.Min(1, dt / 1.5); peak = air ? Math.Max(peak, agl) : 0;
        calmX += (s.WindX - calmX) * Math.Min(1, dt / 3); calmZ += (s.WindZ - calmZ) * Math.Min(1, dt / 3);
        double shear = ((s.WindX - calmX) * Math.Sin(s.TrackDeg * Deg) - (s.WindZ - calmZ) * Math.Cos(s.TrackDeg * Deg)) / 3 / 9.81 - s.WindY / Math.Max(60, s.TasKts * Kt);      // the energy the wind takes away, in g

        // ---- messages ----
        (before, List) = (List, before); List.Clear();
        void Add(bool on, string text, bool red)
        {
            if (!on) return;
            List.Add((text, red)); if (before.Contains((text, red))) return;
            if (red) Warning = true; else { Caution = true; Chimes++; }
        }
        int alive = 0; for (int i = 0; i < f.Ac.Engines; i++) if (s.EngineAt(i) is EngineState.Running or EngineState.Fire) alive++;
        fire = false; for (int i = 0; i < f.Ac.Engines; i++) if (s.EngineAt(i) == EngineState.Fire) { fire = true; Add(true, $"ENG {i + 1} FIRE", true); }
        bool roll = !air && leaving && f.Stage == Stage.Flying && u.Throttle > 0.5 && s.GsKts < 100, speed = air && s.IasKts > f.Ac.VneKts - 15, flaps = roll && s.FlapsDeg < 12, brake = roll && s.SpoilerPos > 0.05, gear = air && final && agl < 800 && s.GearPos < 0.95 && s.VsFpm < 0;
        Add(speed, "OVERSPEED", true); Add(flaps, "CONFIG FLAPS", true); Add(brake, "CONFIG SPOILERS", true); Add(gear, "CONFIG GEAR", true); locked = speed || flaps || brake || gear;
        Add(air && alive == 0, "ALL ENGINES OUT", true); Add(s.Has(Failure.TrimRunaway), "STABILIZER", true); Add(s.Has(Failure.Electrical) && s.Battery < 0.15, "BATTERY LOW", true);
        if (f.Stage is not (Stage.Gate or Stage.Pushback) && !(leaving && (air ? agl < 400 && peak < 500 : s.GsKts > 80)))           // nothing may distract from the take-off itself
        {
            for (int i = 0; i < f.Ac.Engines && alive > 0; i++)
                switch (s.EngineAt(i))
                {
                    case EngineState.Failed: Add(true, $"ENG {i + 1} FAIL", false); break;
                    case EngineState.Flameout: Add(true, $"ENG {i + 1} FLAMEOUT", false); break;
                    case EngineState.Shutdown: Add(true, $"ENG {i + 1} SHUT DOWN", false); break;
                    case EngineState.Off: Add(air || u.Throttle > 0.5, $"ENG {i + 1} OFF", false); break;
                }
            Add(s.Hydraulics < 0.95 && s.AuxHyd == 0, "HYD PRESS LOW", false); Add(s.Has(Failure.RudderHardover), "RUDDER FAULT", false); Add(s.Has(Failure.AsymFlaps), "FLAPS DRIVE", false); Add(s.Has(Failure.GearJam) && s.GearPos < 0.95, "GEAR DISAGREE", false);
            Add(s.Has(Failure.Electrical), "GENERATORS OFF", false); Add(s.Has(Failure.Instruments), "DISPLAYS FAIL", false); Add(s.RebootSeconds > 0, "AVIONICS RESTART", false);
            Add(s.Has(Failure.FuelLeak), "FUEL LEAK", false); Add(s.Fuel < 3000, "FUEL QTY LOW", false); Add(air && s.SpoilerPos > 0.05 && (agl < 800 || u.Throttle > 0.4), "SPEEDBRAKE OUT", false); Add(Call == "speed", "AIRSPEED LOW", false);
        }
        bool red = false, amber = false; foreach (var m in List) { red |= m.Red; amber |= !m.Red; }
        Warning &= red; Caution &= amber;

        // ---- callouts, most urgent first; the limits follow the ground proximity computers of real airliners ----
        double sink = -s.VsFpm - Math.Max(0, f.Destination.GlideDeg - 3) * 250, bank = agl < 130 ? 10 + Math.Max(0, agl - 30) * 0.25 : 35;             // steep approaches are set up with more room
        string? w = !air ? null : s.StallWarning != 0 ? "stall" : agl < 30 || s.Has(Failure.Electrical) ? null
            : agl < 1500 && shear > 0.105                           // the limit for windshear warnings in real aircraft
                ? "shear"
            : agl < 2450 && sink > (agl < 284 ? 1482 + (agl - 10) * 0.83 : 1710 + (agl - 284) * 2.5) ? "pull"
            : !final && !leaving && !rings && agl < 2450 && closure > 2000 + agl * 2.28 ? "terrain"
            : !final && !leaving && !rings && agl < 700 ? "low"
            : final && agl < 500 && s.GearPos < 0.95 && s.VsFpm < -200 ? "gear"
            : final && agl < 245 && s.FlapsDeg < 14 && s.VsFpm < -200 ? "flaps"
            : agl < 2450 && sink > 1000 + agl * 1.66 ? "sink"
            : leaving && agl < 1500 && peak - agl > Math.Max(20, peak * 0.1) ? "dont"
            : Math.Abs(s.RollDeg) > bank ? "bank"
            : final && agl is < 1000 and > 150 && f.Nav.GsErrorM < -45 && f.Nav.PathM is > 600 and < 9000 ? "glide"
            : s.IasKts < s.VrefKts - 12 && agl < 2500 && f.Time > 12 ? "speed" : null;
        if (w == "shear") hold = 6; hold = air ? hold - dt : 0;
        if (hold > 0 && w is not ("stall" or "pull")) w = "shear";                         // a windshear warning stays on while the aircraft flies out of it
        if (w != next) { next = w; since = 0; } else since += dt;
        if (w == null || w == "stall" || since > 0.5) Call = w;                            // a bump in the air is no reason to shout
    }
}
