using static Landingz.Units;

namespace Landingz;

/// <summary>
/// Route hold for the player, and (full = true) a complete pilot that flies takeoff to full stop.
/// The self-test uses the full mode to prove every mission can be won.
/// </summary>
public sealed unsafe class Autopilot
{
    double glideSink;
    double pitchInt, thrInt = -1, lastIas = -1, accel, reaction;
    bool dirty, flare, helping;
    double stickIdle = 9, throttleIdle = 9;

    public void Reset() { pitchInt = 0; thrInt = -1; lastIas = -1; dirty = flare = false; }

    public void Fly(FlightSession f, double dt, bool full)
    {
        ref var u = ref f.In;
        ref var s = ref f.S;
        if (thrInt < 0) thrInt = u.Throttle;
        if (lastIas >= 0) accel += ((s.IasKts - lastIas) / dt - accel) * Math.Min(1, dt / 1.0);
        lastIas = s.IasKts;
        if (full && !helping) RunChecklists(f, dt);

        int alive = 0;
        for (int i = 0; i < f.Ac.Engines; i++) alive += s.EngineAt(i) is EngineState.Running or EngineState.Fire ? 1 : 0;

        if (s.OnGround != 0) { if (full) Ground(f, ref u, ref s, alive); return; }
        u.WheelBrake = 0; u.Reversers = 0; u.Yaw = 0;

        if (flare && s.WheelAgl > 60) flare = false;                                   // went around
        double vref = s.VrefKts, agl = s.WheelAgl, bank, gamma, speed;
        var nav = f.Nav;
        // rudder trim centres the slip ball
        if (agl > 25) u.RudderTrim = Clamp(u.RudderTrim + s.BetaDeg * 0.012 * dt, -1, 1);

        if (f.Rings.Length > 0) { Rings(f, ref s, out bank, out gamma); speed = 200; }
        else if (nav.Ils) Approach(f, ref u, ref s, nav, alive, full, out bank, out gamma, out speed);
        else EnRoute(f, ref u, ref s, nav, full, out bank, out gamma, out speed);

        // ---- inner loops ----
        double pe = gamma - s.GammaDeg;
        pitchInt = Clamp(pitchInt + pe * 0.05 * dt, -0.7, 0.7);
        u.Pitch = Clamp(pe * (flare ? 0.55 : 0.26) + pitchInt - s.PitchRate * (flare ? 0.12 : 0.16), -1, 1);
        if (s.AlphaDeg > 11) u.Pitch = Math.Min(u.Pitch, -0.1);
        if (flare && s.PitchDeg > 7.5) u.Pitch = Math.Min(u.Pitch, 0);                 // tail clearance
        u.Roll = Clamp((bank - s.RollDeg) * 0.09 - s.RollRate * 0.05, -1, 1);

        if (flare) { u.Throttle = Math.Max(0, u.Throttle - dt * 0.6); thrInt = 0; }
        else
        {
            double e = speed - s.IasKts;
            thrInt = Clamp(thrInt + (e * 0.012 - accel * 0.05) * dt, 0, 1);
            u.Throttle = Clamp(thrInt + e * 0.035 - accel * 0.10, 0, 1);
        }
    }

    /// <summary>What the player is doing with the controls this frame.</summary>
    public record struct Hands(double Pitch, double Roll, double Yaw, bool Throttle, bool Trim, bool Airbrake);

    /// <summary>
    /// Landing assist. With hands off it follows the approach, holds speed, flares, steers and brakes.
    /// A key press takes that control back at once; the assist fades in again after release.
    /// </summary>
    /// <param name="basic">The help that is always there: only the last 300 ft, the flare, and steering and braking on the runway.</param>
    public void Help(FlightSession f, double dt, Hands h, bool basic = false)
    {
        ref var u = ref f.In; ref var s = ref f.S;
        stickIdle = h.Pitch != 0 || h.Roll != 0 ? 0 : stickIdle + dt; throttleIdle = h.Throttle ? 0 : throttleIdle + dt;
        bool ground = s.OnGround != 0, takeoff = ground && f.AtDeparture;
        var hand = u; hand.Pitch = h.Pitch; hand.Roll = h.Roll; hand.Yaw = h.Yaw; hand.Airbrake = h.Airbrake ? 1 : 0;
        Steering = false;
        if (f.Stage != Stage.Flying || f.Rings.Length > 0 || (!ground && !f.Nav.Ils)) { u = hand; return; }
        if (basic && (takeoff || (ground ? s.Touchdowns == 0 || hand.Throttle > 0.5 : s.WheelAgl > 90 || f.Nav.PathM > 4000))) { u = hand; pitchInt = 0; return; }
        helping = true; Fly(f, dt, true); helping = false;
        if (takeoff) { double yaw = h.Yaw != 0 ? h.Yaw : u.Yaw; u = hand; u.Yaw = yaw; return; }   // the take-off itself is the player's
        Steering = true;
        if (basic)       // speed, flaps and gear stay with the player
        {
            u.GearDown = hand.GearDown; u.FlapsNotch = hand.FlapsNotch; u.RudderTrim = hand.RudderTrim;
            if (!ground) { u.Airbrake = hand.Airbrake; if (!flare || throttleIdle < 0.6) { u.Throttle = hand.Throttle; thrInt = u.Throttle; } }
        }
        double w = Clamp((stickIdle - 0.3) / 0.9, 0, 1);
        if (w < 0.05) pitchInt = 0;
        u.Pitch = Lerp(h.Pitch, u.Pitch, w); u.Roll = Lerp(h.Roll, u.Roll, w);
        if (h.Yaw != 0) u.Yaw = h.Yaw;
        if (h.Trim) u.RudderTrim = hand.RudderTrim;
        if (throttleIdle < 4 && !flare && !ground) { u.Throttle = hand.Throttle; thrInt = u.Throttle; }
        u.Airbrake |= hand.Airbrake; u.WheelBrake |= hand.WheelBrake; u.Reversers |= hand.Reversers;
        if (u.GearDown > hand.GearDown) f.Say("Assist: gear down", Tone.Info);
        if (u.FlapsNotch > hand.FlapsNotch) f.Say($"Assist: flaps {u.FlapsNotch * 15}\u00B0", Tone.Info);
    }
    /// <summary>True while the assist is flying whatever the player leaves alone.</summary>
    public bool Steering { get; private set; }

    /// <summary>Track and climb angle that lead along the route or back to the approach path, for the guidance ring.</summary>
    public static (double track, double gamma) Guide(FlightSession f)
    {
        var ap = f.Destination; var nav = f.Nav; double agl = f.S.WheelAgl;
        if (!nav.Ils) return (nav.BearingDeg, Clamp((nav.TargetAltM - f.S.Y) * 0.012, -4, 5));
        double intercept = Clamp(Math.Atan2(nav.XtkM, agl < 150 ? 700 : 1500) / Deg, -35, 35);
        double gamma = agl < 11 ? -0.5 : -ap.GlideDeg + Clamp(-nav.GsErrorM * 0.055, -3.5, ap.GlideDeg);
        return (nav.CourseDeg - intercept, gamma);
    }

    static double BankFor(double wantTrack, ref FlightState s, double max) =>
        Clamp(AngleDiff(wantTrack, s.TrackDeg) * 1.4, -max, max);

    void Rings(FlightSession f, ref FlightState s, out double bank, out double gamma)
    {
        bank = 0; gamma = 0;
        foreach (var r in f.Rings)
        {
            if (r.Passed || r.Missed) continue;
            double dx = r.X - s.X, dz = r.Z - s.Z, d = Math.Sqrt(dx * dx + dz * dz);
            bank = BankFor(Wrap360(Math.Atan2(dx, -dz) / Deg), ref s, 25);
            gamma = Clamp(Math.Atan2(r.Y - s.Y, d) / Deg * 1.3, -8, 8);
            return;
        }
    }

    void EnRoute(FlightSession f, ref FlightInput u, ref FlightState s, Nav nav, bool full, out double bank, out double gamma, out double speed)
    {
        double altFt = s.Y / Ft, agl = s.WheelAgl;
        double course = Wrap360(nav.BearingDeg);
        bool leaving = f.AtDeparture && f.Leg == 1;
        bool straight = leaving && agl < (f.Route!.Dep.Terrain == TerrainKind.Mountain ? 2400 : 450);
        bank = straight ? BankFor(f.Route!.Dep.HeadingDeg, ref s, 15) : BankFor(course, ref s, 25);

        speed = altFt < 10000 ? 245 : altFt > 28000 ? 265 : 285;
        double toGo = f.DistanceToGoNm;
        if (toGo < 30 && !leaving) speed = Math.Min(speed, 215);
        if (agl < 450) speed = s.VrefKts + 35;
        // with an engine out, drift down to an altitude the others can hold at a healthy speed
        int alive = 0; for (int i = 0; i < f.Ac.Engines; i++) alive += s.EngineAt(i) is EngineState.Running or EngineState.Fire ? 1 : 0;
        bool weak = alive < f.Ac.Engines;
        double target = weak ? Math.Min(nav.TargetAltM, Math.Max(34000.0 * alive / f.Ac.Engines, 9000) * Ft) : nav.TargetAltM;
        double err = target - s.Y;
        double climb = Clamp(7 + (s.IasKts - speed) * 0.25, weak && agl > 450 ? -1.5 : 0.8, 11);
        gamma = Clamp(err * 0.012, -4.5, climb);
        if (full || f.RouteHold)
        {
            if (agl > 60) u.GearDown = 0;
            if (s.IasKts > s.VrefKts + 55 && agl > 300) u.FlapsNotch = 0;
            u.Airbrake = err < -250 && s.IasKts > speed + 12 ? 1 : 0;
        }
    }

    void Approach(FlightSession f, ref FlightInput u, ref FlightState s, Nav nav, int alive, bool full,
                  out double bank, out double gamma, out double speed)
    {
        var ap = f.Destination;
        double agl = s.Y - f.Ac.GearHeight - ap.Elev, nm = nav.PathM / Nm, vref = s.VrefKts;
        double maxBank = agl < 30 ? 6 : agl < 120 ? 14 : 27;
        double intercept = Clamp(Math.Atan2(nav.XtkM, agl < 150 ? 700 : 1500) / Deg, -35, 35);
        bank = BankFor(nav.CourseDeg - intercept, ref s, maxBank);

        double vapp = vref + 5 + Math.Min(10, f.Weather.Turbulence * 3.5);
        if (f.Env.ShearDeltaMs > 0 && agl > f.Env.ShearAltM * 0.7) vapp += 18;
        if (f.Env.MbStrength > 0) vapp += 14;
        speed = nm > 9 ? Math.Max(210, vref + 45) : nm > 6 ? Math.Max(vref + 25, 175) : vapp;
        if (f.Mission is { FuelKg: < 10000 } && nm > 5) speed = 235;
        if (ap.BendDeg != 0) speed = Math.Min(speed, vref + 15);

        bool gliding = alive == 0;
        for (int i = 0; i < f.Ac.Engines; i++) if (s.EngineAt(i) == EngineState.Restarting) gliding = true;

        if (gliding) Glide(f, ref u, ref s, nav, agl, vref, full, out gamma);
        else
        {
            double cap = ap.GlideDeg;
            gamma = -ap.GlideDeg + Clamp(-nav.GsErrorM * 0.055, -3.5, cap);
            if (full)
            {
                if (nm < 10 && s.IasKts < 235) u.FlapsNotch = Math.Max(u.FlapsNotch, 1);
                if (nm < 6.2) u.GearDown = 1;
                if (nm < 5.5 && s.IasKts < 200) u.FlapsNotch = 2;
                u.Airbrake = agl > 200 && (nav.GsErrorM > 90 || s.IasKts > speed + 20) ? 1 : 0;
            }
        }

        // flare
        double sink = Math.Max(400, s.GsKts * Kt * Math.Sin(ap.GlideDeg * Deg) / Ft * 60);
        if (gliding) { if (!flare) glideSink = Math.Max(sink, -s.VsFpm); sink = glideSink; }          // dead stick comes down steeper than the glide slope
        double start = ap.Surface == Surface.Carrier ? 9 : Clamp(14 * Math.Pow(sink / 720, 1.4), 12, 30) + (gliding ? 8 : 0) + (f.Ac.PitchRateDeg < 3.5 ? 2 : 0);
        if (full && agl < start && (gliding || nav.PathM < 1200))
        {
            flare = true;
            double vs = ap.Surface == Surface.Carrier ? 380 : 110 + agl * (sink - 110) / start;   // fpm
            gamma = -Math.Atan(vs * Ft / 60 / Math.Max(s.GsKts * Kt, 30)) / Deg;
            if (agl < 7 && nav.PathM < 200)                                            // take out part of the crab
                u.Yaw = Clamp(AngleDiff(ap.HeadingDeg, s.HeadingDeg) * 0.07, -0.8, 0.8);
        }
    }

    /// <summary>Dead stick: hold best-glide speed clean, then trade the surplus with drag once the field is made.</summary>
    void Glide(FlightSession f, ref FlightInput u, ref FlightState s, Nav nav, double agl, double vref, bool full, out double gamma)
    {
        double v = s.GsKts * Kt, dist = nav.PathM + f.Destination.Aim + 60;
        double vt = (vref + 12) * Kt;
        double energy = agl + (v * v - vt * vt) / (2 * 9.81), wind = 1 + 0.6 * (Clamp(s.IasKts / Math.Max(s.GsKts, 60), 1, 1.4) - 1);   // a headwind steepens every glide angle
        if (energy > Math.Max(dist, 1) * Math.Tan(6.4 * wind * Deg) && nav.PathM < 14000 || agl < 150) dirty = true;
        if (full) u.Airbrake = 0;
        if (!dirty) { gamma = Clamp(-3.6 + (vref + 35 - s.IasKts) * -0.14, -9, 1); return; }
        gamma = -Math.Atan2(agl, Math.Max(dist, 50)) / Deg;
        gamma = Math.Max(gamma, -11);
        if (!full) return;
        u.GearDown = 1;
        if (s.IasKts < 240) u.FlapsNotch = Math.Max(u.FlapsNotch, 1);
        if (s.IasKts < 205 && s.IasKts > vref + 10 && (agl < 60 || energy > dist * Math.Tan(7.6 * wind * Deg))) u.FlapsNotch = 2;
        u.Airbrake = agl > 30 && s.IasKts > vref + 28 ? 1 : 0;
    }

    /// <summary>Safe speed on the taxi line, m/s: slower for bends, nothing at the holding point and the gate. Only advice for the player.</summary>
    public static double TaxiSpeed(FlightSession f)
    {
        var m = f.Move!; double v = f.S.GsKts * Kt, bend = m.Bend(24 + v * 5), want = bend > 25 ? 4.2 : bend > 8 ? 6 : 13;
        if (f.Stage == Stage.TaxiIn && m.Left < 90) want = Math.Min(want, 5);
        double stop = m.Left; if (f.Stage == Stage.TaxiOut && !f.Radio.TakeoffCleared) stop = Math.Min(stop, m.HoldAt - m.Index * TaxiPath.Step);
        else if (f.Stage == Stage.TaxiOut) stop = 999;                                          // straight on into the take-off run
        return Math.Min(want, stop < 3 ? 0 : Math.Sqrt(2 * 0.7 * (stop - 2)));
    }

    /// <summary>Steering that would bring the main wheels onto the line, -1 left to 1 right.</summary>
    public static double TaxiSteer(FlightSession f)
    {
        var m = f.Move!; ref var s = ref f.S; var (a, l) = m.Ap.ToRunway(s.X, s.Z);
        double h = AngleDiff(s.HeadingDeg, m.Ap.HeadingDeg) * Deg, v = s.GsKts * Kt, wheelbase = f.Ac.MainGearZ - f.Ac.NoseGearZ;
        double ga = a - Math.Cos(h) * f.Ac.MainGearZ, gl = l - Math.Sin(h) * f.Ac.MainGearZ;       // the main wheels follow the line
        var (ta, tl) = m.Ahead(wheelbase * 0.75 + v * 1.4); double dx = ta - ga, dy = tl - gl, d = Math.Max(8, Math.Sqrt(dx * dx + dy * dy));
        double off = AngleDiff(Math.Atan2(dy, dx) / Deg, h / Deg) * Deg;
        double steer = Math.Atan(wheelbase * 2 * Math.Sin(off) / d) / Deg;
        return Clamp(steer / (50 / (1 + v * v / 64)), -1, 1);
    }

    /// <summary>Drives the taxi line for the self-test and the screenshots; the game never calls it for a player.</summary>
    void Taxi(FlightSession f, ref FlightInput u, ref FlightState s)
    {
        double v = s.GsKts * Kt, want = TaxiSpeed(f);
        u.Pitch = u.Roll = u.RudderTrim = 0; u.Reversers = 0; u.Airbrake = 0; u.Yaw = TaxiSteer(f);
        u.FlapsNotch = f.Stage == Stage.TaxiIn ? 0 : 1;
        u.WheelBrake = v > want + 0.9 || (want < 0.4 && v < 2) ? 1 : 0;
        thrInt = Clamp(want < 0.4 ? 0 : 0.05 + (want - v) * 0.06, 0, 0.42); u.Throttle += Clamp(thrInt - u.Throttle, -0.05, 0.02);
    }

    static void Switches(FlightSession f, ref FlightState s)
    {
        for (int i = 0; i < f.Ac.Engines; i++) if (f.Chocked ? s.EngineAt(i) == EngineState.Running : f.NoStart == null && s.EngineAt(i) == EngineState.Off) f.Engine(i, !f.Chocked);
    }

    void Ground(FlightSession f, ref FlightInput u, ref FlightState s, int alive)
    {
        if (f.Stage == Stage.Gate && f.Boarded >= 1) f.PushBack();
        if (f.Stage != Stage.Flying) Switches(f, ref s);
        if (f.Stage is Stage.Gate or Stage.Pushback) return;
        if (f.Taxiing) { Taxi(f, ref u, ref s); return; }
        var ap = f.Site ?? f.Destination;
        var (a, l) = ap.ToRunway(s.X, s.Z);
        double head = AngleDiff(s.HeadingDeg, ap.HeadingDeg);
        u.Yaw = Clamp(-(l * 0.03 + head * 0.18), -1, 1);
        u.Roll = 0; u.RudderTrim = 0; pitchInt = 0;
        bool takeoff = f.Route != null && ap == f.Route.Dep;
        if (takeoff)
        {
            u.Throttle = 1; thrInt = 1; if (s.GsKts < 60) u.FlapsNotch = 1;
            u.Pitch = s.IasKts > f.RotateKts ? Clamp((7.5 - s.PitchDeg) * 0.15 - s.PitchRate * 0.1, -0.2, 0.6) : 0;
            return;
        }
        u.Throttle = 0; u.Pitch = 0; u.Airbrake = 1; u.WheelBrake = 1;
        u.Reversers = alive == f.Ac.Engines && s.GsKts > 25 ? 1 : 0;
    }

    public void RunChecklists(FlightSession f, double dt)
    {
        ref var s = ref f.S;
        reaction -= dt;
        if (reaction > 0) return;
        reaction = 4;                                       // human-ish response time
        bool fire = false, flameout = false;
        for (int i = 0; i < f.Ac.Engines; i++) { fire |= s.EngineAt(i) == EngineState.Fire; flameout |= s.EngineAt(i) == EngineState.Flameout; }
        if (fire) f.Checklist(ChecklistItem.FireHandle);
        if (s.AuxHyd == 0 && (s.Has(Failure.HydraulicLeak) || s.Has(Failure.RudderHardover) || s.Has(Failure.AsymFlaps))) f.Checklist(ChecklistItem.AuxHydraulics);
        if (flameout && s.InAsh == 0 && s.Fuel > 0 && f.CanRestart) f.Checklist(ChecklistItem.EngineRestart);
        if (s.Has(Failure.GearJam) && f.Nav.Ils && f.Nav.PathM < 7 * Nm && s.GearPos < 0.5) f.Checklist(ChecklistItem.GravityGear);
    }
}
