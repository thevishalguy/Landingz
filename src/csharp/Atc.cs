using static Landingz.Units;

namespace Landingz;

public enum Speaker { Tower, Pilot, Cabin }
public record struct Call(string Text, Speaker From, double Time, double Watched);

/// <summary>
/// Air traffic control. The controller gives each instruction when the flight reaches it; T reads it back.
/// Left alone, the first officer answers, so nobody is ever stuck waiting.
/// </summary>
public sealed class Atc
{
    /// <summary>Simulated seconds before the first officer answers for the player.</summary>
    const double Patience = 30, Quick = 5;

    public readonly List<Call> Log = new();
    public readonly string Callsign;
    /// <summary>What T would say now, or null when nothing is waiting.</summary>
    public string? Reply { get; private set; }
    /// <summary>The hold before the runway is lifted by the take-off clearance.</summary>
    public bool TakeoffCleared { get; private set; }
    public bool Mayday { get; private set; }
    double replyAt, busyUntil, warnAt; Action? then; string last = "";
    bool push, taxi, takeoff, departure, centre, descend, approach, land, vacate, parked, missed, distress;

    public Atc(int number) => Callsign = $"Landingz {number}";

    static string Alt(double metres) { double ft = Math.Round(metres / Ft / 100) * 100; return ft >= 18000 ? $"flight level {ft / 100:000}" : $"{ft:N0} feet"; }
    static string Hdg(double d) => $"{(Math.Round(d / 5) * 5 + 359) % 360 + 1:000}";
    static string Wind(FlightSession f)
    {
        ref var s = ref f.S; double kt = Math.Sqrt(s.WindX * s.WindX + s.WindZ * s.WindZ) / Kt;
        return kt < 2 ? "wind calm" : $"wind {Hdg(Math.Atan2(-s.WindX, s.WindZ) / Deg)} at {Math.Max(3, kt):0}";
    }

    void Say(FlightSession f, string text, Speaker who) { Log.Add(new(text, who, f.Time, f.Watched)); if (Log.Count > 60) Log.RemoveAt(0); }
    public void Announce(FlightSession f, string text) => Say(f, text, Speaker.Cabin);

    void Tell(FlightSession f, string order, string reply, Action? done = null)
    {
        if (Reply != null) { then?.Invoke(); Reply = null; }                        // a newer instruction replaces the old one
        last = order; Say(f, $"{Callsign}, {order}", Speaker.Tower);
        Reply = $"{char.ToUpper(reply[0])}{reply[1..]}, {Callsign}"; then = done; replyAt = f.Time + (f.AutoPilot ? Quick : Patience); busyUntil = f.Time + 8;
    }

    /// <summary>The T key: read back what is waiting, or ask for the last instruction again.</summary>
    public void Talk(FlightSession f)
    {
        if (Reply != null) { Answer(f); return; }
        if (f.Outcome != Outcome.Flying || last.Length == 0) return;
        Say(f, $"Say again for {Callsign}", Speaker.Pilot); Say(f, $"{Callsign}, {last}", Speaker.Tower);
    }

    void Answer(FlightSession f) { Say(f, Reply!, Speaker.Pilot); Reply = null; var act = then; then = null; act?.Invoke(); }

    public void Update(FlightSession f)
    {
        if (f.Rings.Length > 0 || f.Outcome != Outcome.Flying) return;
        if (Reply != null && f.Time > replyAt) Answer(f);
        ref var s = ref f.S; var nav = f.Nav; string rwy = f.Destination.Runway; bool air = s.OnGround == 0;

        // an emergency goes before everything else
        if (!distress && Trouble(f) is { } what)
        {
            distress = true; if (Reply != null) Answer(f);
            Reply = $"Mayday, mayday, mayday, {Callsign}, {what}"; replyAt = f.Time + (f.AutoPilot ? Quick : Patience);
            then = () =>
            {
                Mayday = true;
                string order = $"roger mayday. Runway {rwy} at {f.Destination.Name.Split(',')[0]} is yours, {Wind(f)}. Fire crews are standing by";
                last = order; Say(f, $"{Callsign}, {order}", Speaker.Tower); busyUntil = f.Time + 10;
            };
            return;
        }
        if (f.Time < busyUntil) return;

        if (f.Stage == Stage.Gate) return;
        if (f.Stage == Stage.Pushback) { if (!push) { push = true; Tell(f, $"ground, push back and start approved, runway {f.Route!.Dep.Runway} in use", "push back and start approved"); } return; }
        if (f.Stage == Stage.TaxiOut)
        {
            string dep = f.Route!.Dep.Runway;
            if (!taxi) { taxi = true; Tell(f, $"ground, taxi to holding point runway {dep} via {Taxiways.Name}", $"taxi to runway {dep} via {Taxiways.Name}"); }
            else if (!takeoff && f.Move!.Index * TaxiPath.Step > f.Move.HoldAt - 130) { takeoff = true; Tell(f, $"{Wind(f)}, runway {dep}, cleared for take-off", $"cleared for take-off runway {dep}", () => TakeoffCleared = true); }
            return;
        }
        if (f.Stage == Stage.TaxiIn)
        {
            if (!vacate) { vacate = true; Tell(f, $"welcome to {f.Destination.Name.Split(',')[0]}. Vacate when able, taxi to the gate via {Taxiways.Name}", $"vacating, to the gate via {Taxiways.Name}"); }
            else if (!parked && f.Move!.Left < 40) { parked = true; Tell(f, "gate in sight, shut down approved. Good day", "shutting down, good day"); }
            return;
        }
        if (!air)
        {
            if (f.AtDeparture && !takeoff && s.Touchdowns == 0) { takeoff = TakeoffCleared = true; Tell(f, $"{Wind(f)}, runway {f.Route!.Dep.Runway}, cleared for take-off", $"cleared for take-off runway {f.Route.Dep.Runway}"); }
            return;
        }
        if (f.Route is { } r && !nav.Ils)
        {
            if (!departure && s.WheelAgl > 450 && f.AtDeparture) { departure = true; Tell(f, $"radar contact. Climb to {Alt(r.CruiseFt * Ft)}, direct {nav.Waypoint}", $"climbing to {Alt(r.CruiseFt * Ft)}, direct {nav.Waypoint}"); return; }
            if (!centre && departure && f.Site == null && s.Y > r.CruiseFt * Ft - 400) { centre = true; Tell(f, $"maintain {Alt(r.CruiseFt * Ft)}, cleared to {f.Destination.Name.Split(',')[0]} as filed", $"maintaining {Alt(r.CruiseFt * Ft)}"); return; }
            if (!descend && f.Leg > 1 && nav.TargetAltM < r.CruiseFt * Ft - 200) { descend = true; Tell(f, $"descend to {Alt(r.Points[^2].AltFt * Ft)}, expect runway {rwy}", $"descending to {Alt(r.Points[^2].AltFt * Ft)}, runway {rwy}"); return; }
        }
        if (nav.Waypoint == "JOIN") { if (!missed) { missed = true; approach = land = false; Tell(f, $"go around, climb {Alt(nav.TargetAltM)}, then heading {Hdg(nav.BearingDeg)} for another approach", $"going around, climbing {Alt(nav.TargetAltM)}"); } }
        else if (nav.Ils)
        {
            missed = false;
            if (!approach && nav.PathM > 6 * Nm) { approach = true; Tell(f, $"cleared approach runway {rwy}, {Wind(f)}", $"cleared approach runway {rwy}"); return; }
            if (!land && nav.PathM < 5 * Nm && s.WheelAgl > 60) { land = approach = true; Tell(f, $"{Wind(f)}, runway {rwy}, cleared to land", $"cleared to land runway {rwy}"); return; }
        }
        // flown by hand and well off: a vector
        if (!f.AutoPilot && !f.RouteHold && !nav.Ils && f.Time > warnAt && s.WheelAgl > 600)
        {
            double turn = AngleDiff(nav.BearingDeg, s.TrackDeg), up = nav.TargetAltM - s.Y;
            if (Math.Abs(turn) > 40) { warnAt = f.Time + 60; Tell(f, $"turn {(turn < 0 ? "left" : "right")} heading {Hdg(nav.BearingDeg)}", $"{(turn < 0 ? "left" : "right")} heading {Hdg(nav.BearingDeg)}"); }
            else if (Math.Abs(up) > 900 && s.VsFpm * Math.Sign(up) < 200) { warnAt = f.Time + 60; Tell(f, $"{(up > 0 ? "climb" : "descend")} {Alt(nav.TargetAltM)}", $"{(up > 0 ? "climbing" : "descending")} {Alt(nav.TargetAltM)}"); }
        }
    }

    static string? Trouble(FlightSession f)
    {
        ref var s = ref f.S; int down = 0; bool fire = false;
        for (int i = 0; i < f.Ac.Engines; i++) { var e = s.EngineAt(i); fire |= e == EngineState.Fire; down += e == EngineState.Running || (s.OnGround != 0 && e is EngineState.Off or EngineState.Restarting) ? 0 : 1; }
        return fire ? "engine fire" : down == f.Ac.Engines ? "all engines out" : down > 0 ? "engine failure" : s.Has(Failure.RudderHardover) || s.Has(Failure.HydraulicLeak) || s.Has(Failure.AsymFlaps) ? "flight control problem"
            : s.Has(Failure.GearJam) ? "landing gear problem" : s.Has(Failure.Electrical) ? "electrical failure" : s.Has(Failure.FuelLeak) ? "losing fuel" : s.Has(Failure.TrimRunaway) ? "pitch trim problem" : s.Has(Failure.Instruments) ? "instrument failure" : null;
    }

    /// <summary>Wording for the synthetic voice: runways, headings and flight levels digit by digit.</summary>
    public static string Spoken(string t) => System.Text.RegularExpressions.Regex.Replace(t, @"(?<!\d|\d,)\d{2,3}(?!\d|,\d)", m => string.Join(' ', m.Value.Select(c => c == '9' ? "niner" : Digits[c - '0'])));
    static readonly string[] Digits = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "niner" };
}
