using System.Collections.Concurrent;
using static Landingz.Units;

namespace Landingz;

/// <summary>
/// Landingz.exe --selftest [missions|routes|finals|assist|manual|nav|trips|ground|auto|surprise|sound] [-v]
/// Flies missions headless with the autopilot; exit code is the number of failures.
/// </summary>
public static class SelfTest
{
    static int failures;
    static void Check(bool ok, string what) { if (!ok) { Interlocked.Increment(ref failures); Console.WriteLine("FAIL " + what); } }

    public static int Run(string[] args)
    {
        string only = args.Skip(1).FirstOrDefault(a => a[0] != '-') ?? "";
        bool verbose = args.Contains("-v");
        var opt = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        var lines = new ConcurrentBag<string>();
        double t0 = Native.flight_time_seconds();

        if (only == "trace") { Trace(args); return 0; }
        Data();
        var wins = new int[Missions.All.Length];
        if (only is "" or "missions")
        {
            Parallel.For(0, Missions.All.Length * Hangar.Names.Length, opt, i =>
            {
                var m = Missions.All[i / Hangar.Names.Length];
                int ac = i % Hangar.Names.Length;
                using var f = new FlightSession(ac, m);
                Fly(f, 2400);
                Report(lines, $"{(m.Training ? "T" : "N")}{m.Id:00} {m.Name,-24} {Hangar.Names[ac],-16}", f);
                if (f.Outcome == Outcome.Won) Interlocked.Increment(ref wins[i / Hangar.Names.Length]);
                else Console.WriteLine($"note {m.Key} {m.Name} / {Hangar.Names[ac]}: {f.Outcome} {f.Result}");
            });
            for (int i = 0; i < wins.Length; i++) Check(wins[i] >= 3, $"{Missions.All[i].Key} won by only {wins[i]} of 5 aircraft");
        }
        if (only is "" or "engines") Engines();
        if (only is "" or "alarms") Warnings(opt, lines);
        if (only is "" or "assist")
        {
            // a clumsy player: answers the checklist prompts, bumps the stick at random, and leaves the rest to the landing assist
            var set = Missions.All.Where(m => m.Goal == Goal.Land).ToArray(); var ok = new int[set.Length];
            Parallel.For(0, set.Length * Hangar.Names.Length, opt, i =>
            {
                var m = set[i / Hangar.Names.Length]; int ac = i % Hangar.Names.Length; var rnd = new Random(i); double next = 5, until = 0; Autopilot.Hands h = default;
                using var f = new FlightSession(ac, m) { Assist = true };
                while (f.Outcome == Outcome.Flying && f.Time < 2400)
                {
                    if (f.Time > next) { until = f.Time + 0.3 + rnd.NextDouble() * 0.7; next = until + 5 + rnd.NextDouble() * 9; h = rnd.Next(2) == 0 ? new(rnd.NextDouble() * 1.2 - 0.6, 0, 0, false, false, false) : new(0, rnd.NextDouble() * 1.6 - 0.8, 0, false, false, false); }
                    if (f.Time > until || f.S.WheelAgl < 25) h = default;
                    f.Pilot.RunChecklists(f, 1 / 30.0); f.Pilot.Help(f, 1 / 30.0, h); f.Update(1 / 30.0);
                }
                Report(lines, $"assist {m.Key,-4}{m.Name,-24} {Hangar.Names[ac],-16}", f);
                if (f.Outcome == Outcome.Won) Interlocked.Increment(ref ok[i / Hangar.Names.Length]); else Console.WriteLine($"note assist {m.Key} {m.Name} / {Hangar.Names[ac]}: {f.Outcome} {f.Result}");
            });
            for (int i = 0; i < ok.Length; i++) Check(ok[i] >= 3, $"assist {set[i].Key} won by only {ok[i]} of 5 aircraft");
            Console.WriteLine($"assist won {ok.Sum()} of {set.Length * Hangar.Names.Length} flights");
        }
        if (only is "" or "manual")
        {
            // no helper switched on: flown by hand to 300 ft, then the keys are let go with the throttle left where it was
            var set = Missions.All.Where(m => m.Goal == Goal.Land).ToArray(); var ok = new int[set.Length];
            Parallel.For(0, set.Length * Hangar.Names.Length, opt, i =>
            {
                var m = set[i / Hangar.Names.Length]; int ac = i % Hangar.Names.Length; var pilot = new Autopilot(); bool low = false;
                using var f = new FlightSession(ac, m);
                while (f.Outcome == Outcome.Flying && f.Time < 2400)
                {
                    low |= f.S.WheelAgl < 85 && f.Nav.Ils && f.Nav.PathM < 4000;
                    if (low) { f.Pilot.RunChecklists(f, 1 / 30.0); f.Pilot.Help(f, 1 / 30.0, default, true); } else pilot.Fly(f, 1 / 30.0, true);
                    f.Update(1 / 30.0);
                }
                Report(lines, $"manual {m.Key,-4}{m.Name,-24} {Hangar.Names[ac],-16}", f);
                if (f.Outcome == Outcome.Won) Interlocked.Increment(ref ok[i / Hangar.Names.Length]); else Console.WriteLine($"note manual {m.Key} {m.Name} / {Hangar.Names[ac]}: {f.Outcome} {f.Result}");
            });
            Check(ok.Sum() >= set.Length * Hangar.Names.Length * 0.85, "hand-flown landings"); Console.WriteLine($"manual won {ok.Sum()} of {set.Length * Hangar.Names.Length} flights");
            // no flare at all: straight down the glide slope into the runway is firm but survivable
            for (int ac = 0; ac < Hangar.Names.Length; ac++)
            {
                using var f = new FlightSession(ac, Missions.All.First(m => m.Key == "T2")); double held = 0;
                while (f.Outcome == Outcome.Flying && f.Time < 900)
                {
                    if (f.S.OnGround == 0 && f.S.WheelAgl > 25) { f.Pilot.Fly(f, 1 / 30.0, true); held = f.In.Pitch; }
                    else if (f.S.OnGround == 0) f.In.Pitch = (-3 - f.S.GammaDeg) * 0.26 - f.S.PitchRate * 0.16; else f.Pilot.Help(f, 1 / 30.0, default, true);
                    f.Update(1 / 30.0);
                }
                Report(lines, $"no flare {Hangar.Names[ac],-16}", f); Check(f.Outcome == Outcome.Won, $"no flare {Hangar.Names[ac]}: {f.Result}");
            }
        }
        if (only is "" or "nav") Navigation();
        if (only is "" or "trips") Trips(opt, lines);
        if (only is "" or "ground")
        {
            // taxi out and take off, then land and taxi to a stand, at every airport with taxiways, for the largest and the smallest aircraft
            var fields = AirportDatabase.All.Where(Taxiways.At).ToArray(); double worst = 0; int done = 0;
            Parallel.For(0, fields.Length * 4, opt, i =>
            {
                var ap = fields[i / 4]; int ac = i % 2 == 0 ? 1 : 4; bool outbound = i % 4 < 2; var other = AirportDatabase.Get(ap.Code == "DXB" ? "TRZ" : "DXB"); var p = Native.Profile(ac);
                using var f = new FlightSession(ac, outbound ? new Route(ap, other, p) : new Route(other, ap, p), false, i, true) { AutoPilot = true }; if (!outbound) f.PlaceOnFinal();
                double off = 0, moved = 0;
                while (f.Outcome == Outcome.Flying && f.Time < 2500 && !(outbound && f.S.WheelAgl > 200)) { Go(f, 1 / 20.0); if (f.Taxiing) { off = Math.Max(off, f.Move!.Off); moved += f.S.GsKts * Kt / 20; } }
                if (ap.Code == "LPB" && ac == 1 && outbound) return;                      // warned about in the planner: too high for a heavy A380
                string name = $"{(outbound ? "taxi out" : "taxi in")} {ap.Code} {Hangar.Names[ac]}"; Report(lines, $"{name,-34} {moved,5:0} m, {off,4:0.0} m off line", f);
                Check(outbound ? f.S.WheelAgl > 200 && f.Outcome == Outcome.Flying : f.Outcome == Outcome.Won && f.Stage == Stage.Parked, $"{name}: {f.Outcome} {f.Stage} {f.Result} at {f.Time:0} s, left {f.Move?.Left:0} m, {f.S.GsKts:0} kt");
                Check(off < 9, $"{name} strays {off:0.0} m from the line"); Check(moved > 250, name + " did not taxi");
                string all = string.Join("|", f.Radio.Log.Select(c => c.Text)); Check(all.Contains(outbound ? "cleared for take-off" : "cleared to land") && all.Contains(outbound ? "taxi to holding" : "Vacate") && (!outbound || all.Contains("push back and start approved")), name + " radio: " + all);
                Interlocked.Increment(ref done); lock (fields) worst = Math.Max(worst, off);
            });
            Console.WriteLine($"ground: {done} taxi runs at {fields.Length} airports, at most {worst:0.0} m off the line");
            Radio(lines);
        }
        if (only is "" or "auto")
        {
            // the auto-pilot option as the game runs it: inside Update, at the faster frame steps and with time compression in the cruise
            var won = 0; var n = Missions.All.Length;
            Parallel.For(0, n + 3, opt, i =>
            {
                (string d, string a)[] trips = { ("TRZ", "SIN"), ("LHR", "CDG"), ("DEL", "PBH") };
                using var f = i < n ? new FlightSession(4, Missions.All[i]) : new FlightSession(4, new Route(AirportDatabase.Get(trips[i - n].d), AirportDatabase.Get(trips[i - n].a), Native.Profile(4)), i == n, 3);
                f.AutoPilot = true;
                while (f.Outcome == Outcome.Flying && f.Time < 40000)
                    f.Update(FlightSession.Pace(f.S.WheelAgl) / 40, f.Route != null && !f.Nav.Ils && f.S.WheelAgl > 250 ? 60 : 1);
                string name = i < n ? Missions.All[i].Key : $"{trips[i - n].d}-{trips[i - n].a}";
                Report(lines, "auto " + name, f);
                if (f.Outcome == Outcome.Won) Interlocked.Increment(ref won); else Console.WriteLine($"note auto {name}: {f.Outcome} {f.Result}");
                if (i >= n) Check(f.Outcome == Outcome.Won, $"auto-pilot route {name}: {f.Outcome} {f.Result}");
            });
            Check(won >= n + 1, $"auto-pilot won {won} of {n + 3}"); Console.WriteLine($"auto-pilot won {won} of {n + 3} flights");
        }
        if (only is "" or "surprise")
        {
            // random mid-flight emergencies on world routes, auto-pilot from take-off to stop
            int won = 0; const int seeds = 24;
            Parallel.For(0, seeds, opt, i =>
            {
                int ac = i % Hangar.Names.Length;
                using var f = new FlightSession(ac, new Route(AirportDatabase.Get("TRZ"), AirportDatabase.Get("SIN"), Native.Profile(ac)), true, i) { AutoPilot = true };
                int seen = 0; bool skipped = false;
                while (f.Outcome == Outcome.Flying && f.Time < 40000)
                {
                    f.Update(FlightSession.Pace(f.S.WheelAgl) / 40); seen |= f.S.Failures;
                    if (!skipped && f.Time > 180) { skipped = true; f.PlaceOnFinal(); }                              // half the emergencies then come on final
                }
                string what = string.Join("+", Enum.GetValues<Failure>().Where(q => (seen >> (int)q & 1) != 0)) + (Enumerable.Range(0, f.Ac.Engines).Any(e => f.S.EngineAt(e) != EngineState.Running) ? " engine out" : "");
                Report(lines, $"surprise {i:00} {Hangar.Names[ac],-16} {what,-24}", f);
                if (f.Outcome == Outcome.Won) Interlocked.Increment(ref won); else Console.WriteLine($"note surprise {i} {Hangar.Names[ac]} {what}: {f.Outcome} {f.Result}");
            });
            Check(won >= seeds * 0.8, $"surprise emergencies won {won} of {seeds}"); Console.WriteLine($"surprise won {won} of {seeds} flights");
        }
        if (only is "" or "sound") foreach (var p in Sfx.Check()) Check(false, "sound " + p);
        if (only is "" or "routes")
        {
            (string, string, int)[] trips = { ("TRZ", "SIN", 4), ("LHR", "JFK", 2), ("DXB", "BOM", 1), ("DEL", "PBH", 2), ("CDG", "INN", 4), ("HND", "ANC", 0), ("SYD", "LAX", 3), ("LHR", "CDG", 3) };
            Parallel.For(0, trips.Length, opt, i =>
            {
                var (d, a, ac) = trips[i];
                using var f = new FlightSession(ac, new Route(AirportDatabase.Get(d), AirportDatabase.Get(a), Native.Profile(ac)), false, 1);
                Fly(f, 80000);
                Report(lines, $"{d}-{a} {Hangar.Names[ac],-16}", f);
                Check(f.Outcome == Outcome.Won, $"route {d}-{a}: {f.Outcome} {f.Result} leg {f.Leg} {f.DistanceToGoNm:0} NM to go");
            });
        }
        if (only is "" or "finals")
            Parallel.ForEach(AirportDatabase.All, opt, ap =>
            {
                // Lukla is 1,729 ft: losing there is correct, it only has to end cleanly
                using var f = new FlightSession(4, new Route(AirportDatabase.Get(ap.Code == "DXB" ? "TRZ" : "DXB"), ap, Native.Profile(4)), false, 1);
                f.PlaceOnFinal();
                Fly(f, 2400);
                Report(lines, $"final {ap.Code} {Hangar.Names[4],-16}", f);
                Check(ap.Code == "LUK" ? f.Outcome != Outcome.Flying : f.Outcome == Outcome.Won, $"final {ap.Code}: {f.Outcome} {f.Result}");
            });
        if (verbose) foreach (var l in lines.Order()) Console.WriteLine(l);
        Console.WriteLine($"{(failures == 0 ? "PASS" : failures + " FAILED")} in {Native.flight_time_seconds() - t0:0.0} s");
        return failures;
    }

    /// <summary>--selftest trace N6 0 : prints one autopilot flight every few seconds.</summary>
    static void Trace(string[] args)
    {
        int ac = int.Parse(args[3]);
        using var f = args[2].Contains('-')
            ? new FlightSession(ac, new Route(AirportDatabase.Get(args[2][..3]), AirportDatabase.Get(args[2][4..]), Native.Profile(ac)), false, 1)
            : new FlightSession(ac, Missions.All.First(m => m.Key == args[2]));
        double every = args.Length > 4 ? double.Parse(args[4]) : 5, next = 0;
        while (f.Outcome == Outcome.Flying && f.Time < 20000)
        {
            f.Pilot.Fly(f, 1 / 30.0, true);
            f.Update(1 / 30.0);
            if (f.Time < next && f.Outcome == Outcome.Flying) continue;
            next = f.Time + every;
            ref var s = ref f.S;
            Console.WriteLine($"{f.Time,6:0.0} path={f.Nav.PathM,6:0} xtk={f.Nav.XtkM,6:0.0} gsE={f.Nav.GsErrorM,6:0.0} agl={s.WheelAgl,6:0.0} ias={s.IasKts,5:0.0} vs={s.VsFpm,6:0} hdg={s.HeadingDeg,5:0.0} trk={s.TrackDeg,5:0.0} pit={s.PitchDeg,5:0.0} rol={s.RollDeg,5:0.0} aoa={s.AlphaDeg,4:0.0} bet={s.BetaDeg,5:0.0} thr={f.In.Throttle:0.00} stick={f.In.Pitch,5:0.00} flp={s.FlapsDeg:0} gear={s.GearPos:0.0} spl={s.SpoilerPos:0.0} g={s.GLoad:0.00} leg={f.Leg}");
        }
        Console.WriteLine($"{f.Outcome} {f.Result}");
    }

    /// <summary>One frame with a driver for the taxi, which the auto-pilot leaves to the player.</summary>
    static void Go(FlightSession f, double dt, int warp = 1) { if (f.Taxiing) f.Pilot.Fly(f, dt, true); f.Update(dt, warp); }

    static void Fly(FlightSession f, double limit)
    {
        while (f.Outcome == Outcome.Flying && f.Time < limit)
        {
            f.Pilot.Fly(f, 1 / 30.0, true);
            f.Update(1 / 30.0);
        }
        if (f.Outcome == Outcome.Flying) f.Result = $"timed out: alt {f.S.Y / Ft:0} ias {f.S.IasKts:0} path {f.Nav.PathM:0} gs {f.S.GsKts:0}";
    }

    /// <summary>A ghost follows the guidance over every airport pair, with a sideways push, and must end lined up with the runway.</summary>
    static void Navigation()
    {
        var all = AirportDatabase.All; var ac = Native.Profile(4); int pairs = 0;
        Parallel.ForEach(all.SelectMany(d => all.Where(a => a != d).Select(a => (d, a))), p =>
        {
            var r = new Route(p.d, p.a, ac); string name = p.d.Code + "-" + p.a.Code; Interlocked.Increment(ref pairs);
            double lat = p.d.Lat, lon = p.d.Lon, flown = 0, worst = 0, lastAlt = 0; int leg = 1, guard = 0; bool pushed = false;
            while (r.Track(ref leg, lat, lon) is { } n)
            {
                if (++guard > 30000) { Check(false, $"nav {name} never arrives, leg {leg}"); return; }
                if (!pushed && r.DistanceNm > 300 && flown > r.DistanceNm * 0.4) { pushed = true; Native.flight_geo_destination(lat, lon, n.CourseDeg + 90, 12, out lat, out lon); var q = r.Track(ref leg, lat, lon); Check(q is { } k && Math.Abs(k.XtkM / Nm - 12) < 0.6, $"nav {name} 12 NM right of course reads {q?.XtkM / Nm:0.0}"); continue; }
                if (!pushed) worst = Math.Max(worst, Math.Abs(n.XtkM) / Nm);
                Check(double.IsFinite(n.BearingDeg + n.CourseDeg + n.XtkM + n.TargetAltM), "nav numbers " + name);
                double step = Math.Min(n.DmeNm > 40 ? 10 : 0.4, n.DmeNm); lastAlt = n.TargetAltM;
                Native.flight_geo_destination(lat, lon, n.BearingDeg, step, out lat, out lon); flown += step;
            }
            Check(worst < 1.2, $"nav {name} drifts {worst:0.0} NM off course on autopilot guidance");
            Check(leg == r.Points.Length - 1, $"nav {name} ends on leg {leg}");
            Check(flown < r.DistanceNm + 2 * Route.IafNm(p.a) + 20, $"nav {name} flies {flown:0} NM for {r.DistanceNm:0}");
            Check(Math.Abs(lastAlt / Ft - r.Points[^2].AltFt) < 200, $"nav {name} reaches the approach at {lastAlt / Ft:0} ft");
            var (x, z) = Route.Local(p.a.Lat, p.a.Lon, lat, lon); var end = Nav.Approach(p.a, x, z, p.a.Elev + 900);
            Check(end.Ils && !end.Lost(p.a) && end.PathM / Nm > 8, $"nav {name} hands over {end.PathM / Nm:0.0} NM out, {end.XtkM / Nm:0.0} NM off");
            Check(r.ToGoNm(1, p.d.Lat, p.d.Lon) >= r.DistanceNm - 1, "nav distance to go " + name);
        });
        Console.WriteLine($"nav followed {pairs} routes");
        // a missed approach leads back to the runway
        foreach (var (code, id) in new[] { ("LHR", 4), ("SIN", 0), ("INN", 2), ("PBH", 4), ("HKG", 1) })
        {
            using var f = new FlightSession(id, new Route(AirportDatabase.Get("DXB"), AirportDatabase.Get(code), Native.Profile(id)), false, 1) { AutoPilot = true }; f.PlaceOnFinal();
            bool away = false, back = false; double t = 0;
            while (f.Outcome == Outcome.Flying && f.Time < 3000)
            {
                if (!away && f.S.WheelAgl < 120) { away = true; f.AutoPilot = false; t = f.Time; }
                if (away && !back && !f.AutoPilot)     // hold straight ahead with power until past the runway, then hand back
                {
                    f.In.Throttle = 0.9; f.In.GearDown = 0; f.In.FlapsNotch = 1; f.In.Pitch = Clamp((5 - f.S.GammaDeg) * 0.2 - f.S.PitchRate * 0.16, -1, 1); f.In.Roll = Clamp(-f.S.RollDeg * 0.09 - f.S.RollRate * 0.05, -1, 1);
                    if (!f.Nav.Ils) { back = true; f.Pilot.Reset(); f.AutoPilot = true; }
                }
                f.Update(1 / 30.0);
            }
            Check(back && f.Outcome == Outcome.Won, $"missed approach {code}: {f.Outcome} {f.Result} {(back ? "" : "no guidance back")} path {f.Nav.PathM / Nm:0.0} xtk {f.Nav.XtkM:0}");
        }
    }

    /// <summary>Fuel stops: every pair for every aircraft is split into legs in range, and the hard ones are flown.</summary>
    static void Trips(ParallelOptions opt, ConcurrentBag<string> lines)
    {
        var all = AirportDatabase.All; int split = 0, most = 0, tried = 0; var refuel = new HashSet<(int ac, string code)>();
        for (int ac = 0; ac < Hangar.Names.Length; ac++)
        {
            var p = Native.Profile(ac); double range = Route.RangeNm(p);
            Check(!new Route(all[0], all[1], p).FuelLimited, "short route in range");
            foreach (var d in all) foreach (var a in all)
            {
                if (a == d || (Array.IndexOf(all, d) * 7 + Array.IndexOf(all, a)) % 5 != ac) continue;         // a fifth of the pairs for each aircraft
                var t = new Trip(d, a, p); tried++; string name = $"trip {Hangar.Names[ac]} {d.Code}-{a.Code} via {string.Join(",", t.Stops.Select(q => q.Code))}";
                double direct = new Route(d, a, p).DistanceNm;
                Check(t.Legs[0].Dep == d && t.Legs[^1].Arr == a && t.Legs.Zip(t.Legs.Skip(1)).All(q => q.First.Arr == q.Second.Dep), name + " is not a chain");
                Check(t.Legs.All(l => !l.FuelLimited), name + " has a leg beyond range"); Check(direct >= range || t.Legs.Length == 1, name + " stops without need");
                Check(t.Stops.All(s => Trip.CanRefuel(p, s)), name + " stops at an unsuitable field");
                if (t.DistanceNm > direct * 1.6) Console.WriteLine($"note {name}: {t.DistanceNm:0} NM for {direct:0}");
                if (t.Legs.Length > 1) split++; most = Math.Max(most, t.Legs.Length); foreach (var s in t.Stops) refuel.Add((ac, s.Code));
            }
            foreach (var (d, a) in new[] { ("SYD", "LAX"), ("LHR", "SYD"), ("GRU", "HND"), ("TRZ", "JFK") })
                lines.Add($"plan {Hangar.Names[ac],-16} range {range:0}  {d} {string.Join(" ", new Trip(AirportDatabase.Get(d), AirportDatabase.Get(a), p).Stops.Select(q => q.Code))} {a}");
        }
        // stops the player picked: all kept, in order, each leg in range, and the timetable runs forward
        var get = AirportDatabase.Get; var rnd = new Random(4); int kept = 0;
        for (int k = 0; k < 4000; k++)
        {
            int ac = k % Hangar.Names.Length; var p = Native.Profile(ac); var pick = all.OrderBy(_ => rnd.Next()).Take(2 + rnd.Next(4)).ToArray(); if (k == 0) pick = new[] { get("TRZ"), get("SAN"), get("LAX") };
            double leave = rnd.Next(48) * 30; var t = new Trip(pick[0], pick[^1], p, pick[1..^1], leave); string name = $"picked {Hangar.Names[ac]} {string.Join("-", pick.Select(q => q.Code))}";
            Check(t.Stops.Where((_, i) => !t.Auto[i]).SequenceEqual(pick[1..^1]), name + " keeps the stops in order"); Check(t.Legs.All(l => !l.FuelLimited), name + " has a leg beyond range");
            Check(t.Times.All(q => q.On > q.Off + 20) && t.Times.Zip(t.Times.Skip(1)).All(q => q.Second.Off == q.First.On + Trip.TurnMin) && Math.Abs(Clock.Local(t.Times[0].Off, pick[0]) - leave) < 1e-6, name + " timetable"); kept++;
            if (k == 0) Console.WriteLine($"trips: TRZ-SAN-LAX flies {string.Join(" ", t.Legs.Select((l, i) => $"{l.Dep.Code} {Clock.At(t.Times[i].Off, l.Dep, t)} - {l.Arr.Code} {Clock.At(t.Times[i].On, l.Arr, t)},"))} {t.DistanceNm:0} NM");
        }
        // round trips: back where they began, every airport visited once and in order
        for (int k = 0; k < 400; k++)
        {
            var p = Native.Profile(k % 5); var pick = all.OrderBy(_ => rnd.Next()).Take(2 + rnd.Next(Trip.MaxPicks - 1)).ToArray(); var t = new Trip(pick[0], pick[0], p, pick[1..]); string name = $"round {Hangar.Names[k % 5]} {string.Join("-", pick.Select(q => q.Code))}";
            Check(t.Round && t.Legs[0].Dep == pick[0] && t.Legs[^1].Arr == pick[0] && t.Stops.Where((_, i) => !t.Auto[i]).SequenceEqual(pick[1..]), name + " order"); Check(t.Legs.All(l => !l.FuelLimited && l.Dep != l.Arr), name + " legs");
        }
        // fuel entry: typing, limits, warnings, and the flight really carries it
        {
            var p = Native.Profile(4); var leg = new Route(get("TRZ"), get("SIN"), p); var fuel = new FuelEntry(); fuel.For("a", leg, p); double room = Math.Min(p.FuelCapacity, p.Mtow - p.Zfw);
            Check(Math.Abs(fuel.Kg - leg.FuelKg) < 1 && fuel.Note("SIN") == null, $"fuel starts at the plan {fuel.Kg:0}"); void Keys(string t) { for (int i = 0; i < 6; i++) fuel.Type('\b'); foreach (char c in t) fuel.Type(c); }
            Keys("55.5"); Check(fuel.Kg == 55500 && fuel.Note("SIN") == null, $"typed fuel {fuel.Kg}"); Keys("9999"); Check(fuel.Kg == room && fuel.Note("SIN") != null, "too much fuel is cut to what fits"); Keys(""); Check(fuel.Kg == 1000 && fuel.Note("SIN") != null, "an empty box");
            Keys("x-8.."); Check(fuel.Kg == 8000 && fuel.Note("SIN")!.Contains("run dry"), "odd characters are ignored, too little fuel is pointed out"); fuel.For("b", leg, p, 40000); Keys("5"); Check(fuel.Kg == 40000, "fuel aboard stays aboard");
            using var f = new FlightSession(4, leg, false, 1, true, 55500); double before = f.S.Fuel; while (f.Stage == Stage.Gate && f.Time < 100) { f.Update(0.1); f.PushBack(); } Check(before < 7000 && Math.Abs(f.S.Fuel - 55500) < 1, $"the truck fills {before:0} to {f.S.Fuel:0}");
        }
        Console.WriteLine($"trips: {kept} journeys with chosen stops planned");
        var noon = new Trip(get("SIN"), get("LAX"), Native.Profile(0), null, 12 * 60);
        Check(Clock.At(noon.Times[0].Off, get("SIN"), noon) == "12:00" && Clock.At(Clock.Utc(12 * 60, get("SIN")) + 60, get("HND"), noon) == "14:00" && Clock.At(noon.Times[0].Off, get("HNL"), noon) == "18:00 -1", "local times: " + Clock.At(noon.Times[0].Off, get("HNL"), noon));
        Check(Clock.Darkness(0, 0) == 1 && Clock.Darkness(720, 0) == 0 && Clock.Darkness(720, 180) == 1 && Clock.Against(5, 0) == "on time" && Clock.Against(75, 0) == "1 h 15 late" && Clock.Against(-20, 0) == "20 min early", "clock");
        Check(all.All(a => AirportDatabase.Zones.ContainsKey(a.Code)), "every airport has a time zone");
        foreach (var (warp, ac, d, a) in new[] { (120, 4, "SAN", "LAX"), (240, 0, "TRZ", "SIN"), (480, 4, "TRZ", "HND"), (480, 1, "LHR", "HKG"), (120, 3, "SIN", "SYD") })
        {   // a whole flight in fast time, as the game runs it: 1/30 s frames, back to normal speed on the approach
            var t = new Trip(get(d), get(a), Native.Profile(ac)); double est = 0;
            using var f = new FlightSession(ac, t.Legs[0], false, 3, true) { AutoPilot = true, Trip = t, DepartUtc = t.Times[0].Off }; int frames = 0; var watch = System.Diagnostics.Stopwatch.StartNew(); double slow = 0;
            while (f.Outcome == Outcome.Flying && frames++ < 200000) { if (f.S.OnGround == 0 && f.EtaUtc is var e) est = Math.Max(est, Math.Abs(e - t.Times[0].On)); bool fast = !f.Nav.Ils && f.S.OnGround == 0 && f.S.WheelAgl > 250; double began = watch.Elapsed.TotalMilliseconds; Go(f, fast ? 1 / 30.0 : 0.05, fast ? warp : 1); if (fast) slow = Math.Max(slow, watch.Elapsed.TotalMilliseconds - began); }
            Check(f.Outcome == Outcome.Won && f.Stage == Stage.Parked && Math.Abs(f.ClockUtc - t.Times[0].On) < 25 && est < 30 && f.S.Fuel > 3000, $"x{warp} {t.Dep.Code}-{t.Arr.Code}: {f.Outcome} {f.Result}, {Clock.Against(f.ClockUtc, t.Times[0].On)}");
            Console.WriteLine($"trips: x{warp} {t.Dep.Code}-{t.Arr.Code} in {frames} frames, {Clock.Against(f.ClockUtc, t.Times[0].On)}, estimate never more than {est:0} min off plan, fuel left {f.S.Fuel / 1000:0.0} t, slowest fast frame {slow:0} ms");
        }
        Console.WriteLine($"trips: {split} of {tried} need an extra landing, at most {most} legs");
        // the full length of two journeys with stops, and a take-off with full tanks from every airport used as a stop
        var jobs = new List<(int ac, Trip t, int leg, bool whole)>();
        foreach (var (ac, d, a) in new[] { (4, "SYD", "LAX"), (2, "TRZ", "JFK"), (4, "AKL", "IPC") }) { var t = new Trip(AirportDatabase.Get(d), AirportDatabase.Get(a), Native.Profile(ac)); for (int i = 0; i < t.Legs.Length; i++) jobs.Add((ac, t, i, true)); }
        foreach (var (ac, code) in refuel)
        {
            var here = AirportDatabase.Get(code); var p = Native.Profile(ac);
            var far = all.Where(q => q != here && Native.flight_geo_distance_nm(here.Lat, here.Lon, q.Lat, q.Lon) < Route.RangeNm(p)).MaxBy(q => Native.flight_geo_distance_nm(here.Lat, here.Lon, q.Lat, q.Lon))!;
            jobs.Add((ac, new Trip(here, far, p), 0, false));
        }
        Parallel.ForEach(jobs, opt, j =>
        {
            var r = j.t.Legs[j.leg]; string name = $"{Hangar.Names[j.ac]} {r.Dep.Code}-{r.Arr.Code}";
            using var f = new FlightSession(j.ac, r, false, 1) { AutoPilot = true, Trip = j.t, TripLeg = j.leg };
            while (f.Outcome == Outcome.Flying && f.Time < (j.whole ? 60000 : 150)) f.Update(1 / 20.0);
            if (j.whole) { Report(lines, $"leg {name,-28} fuel left {f.S.Fuel / 1000:0.0} t", f); double late = f.Time / 60 + 6 - r.Minutes - Trip.TaxiMin; Check(Math.Abs(late) < 30, $"leg {name} is {late:0} min off its timetable"); Check(f.Outcome == Outcome.Won && f.S.Fuel > 2000, $"leg {name}: {f.Outcome} {f.Result} fuel {f.S.Fuel:0}"); }
            else Check(f.Outcome == Outcome.Flying && f.S.WheelAgl > 200, $"full-tank take-off {name}: {f.Outcome} {f.Result} at {f.S.WheelAgl:0} m");
        });
    }

    /// <summary>One whole flight on the radio, an emergency, and what rough flying does to the passengers.</summary>
    static void Radio(ConcurrentBag<string> lines)
    {
        using (var f = new FlightSession(4, new Route(AirportDatabase.Get("LHR"), AirportDatabase.Get("CDG"), Native.Profile(4)), false, 5, true) { AutoPilot = true })
        {
            while (f.Outcome == Outcome.Flying && f.Time < 9000) Go(f, 1 / 20.0);
            foreach (var c in f.Radio.Log) lines.Add($"radio {c.Time,6:0} {c.From,-6} {c.Text}");
            string all = string.Join("|", f.Radio.Log.Select(c => c.Text)); int at = 0;
            foreach (string part in new[] { "Boarding complete", "push back and start", "taxi to holding point", "cleared for take-off", "radar contact", "descend", "cleared approach", "cleared to land", "Vacate", "shut down approved", "Doors open" }) { int k = all.IndexOf(part, at); Check(k >= 0, $"radio order: {part}"); if (k >= 0) at = k; }
            Check(f.Outcome == Outcome.Won && f.Cabin.Average > 85, $"smooth flight comfort {f.Cabin.Average:0}, {f.Outcome} {f.Result}");
        }
        // by hand: a player who only taps Q and E, the throttle and the brakes, out to the runway and in to the gate; helpers on or off make no difference
        foreach (bool helpers in new[] { false, true }) foreach (int ac in new[] { 0, 1, 2, 3, 4 }) foreach (bool outbound in new[] { true, false })
        {
            string name = $"taxi {(outbound ? "out" : "in")} by hand, helpers {helpers}, {Hangar.Names[ac]}"; var (sin, dxb) = (AirportDatabase.Get("SIN"), AirportDatabase.Get("DXB"));
            using var f = new FlightSession(ac, new Route(outbound ? sin : dxb, outbound ? dxb : sin, Native.Profile(ac)), false, ac, true) { Assist = helpers, AutoPilot = helpers };
            if (outbound) { f.PushBack(); Check(f.Stage == Stage.Gate, name + " pushed back before boarding was complete"); while (f.Stage != Stage.TaxiOut && f.Time < 300) { f.Update(0.05); f.PushBack(); Switch(f, true); } }
            else { f.PlaceOnFinal(); while (f.Stage != Stage.TaxiIn && f.Outcome == Outcome.Flying && f.Time < 1500) { if (!helpers) f.Pilot.Fly(f, 0.05, true); f.Update(0.05); } }
            f.In.Throttle = 0; f.In.WheelBrake = 0; f.In.Airbrake = 0; f.In.Reversers = 0; double off = 0, yaw = 0, from = f.Time;
            if (outbound) { for (int i = 0; i < 600; i++) { f.Pilot.Help(f, 0.05, default, !helpers); f.Update(0.05); } Check(f.In.Yaw == 0 && f.In.Throttle == 0 && f.S.GsKts < 8, $"{name}: something steers or drives without the player, {f.S.GsKts:0.0} kt"); }
            while (f.Outcome == Outcome.Flying && f.Taxiing && f.Time < from + 2400)
            {
                double want = Autopilot.TaxiSteer(f), key = Math.Abs(want - yaw) < 0.08 ? 0 : Math.Sign(want - yaw), v = f.S.GsKts * Kt, limit = Math.Min(Autopilot.TaxiSpeed(f), 9);
                if (Math.Abs(want) < 0.05) yaw += Clamp(-yaw, -0.1, 0.1); else yaw = Clamp(yaw + key * 0.05 * 1.04, -1, 1);
                f.In.WheelBrake = v > limit + 0.8 || limit < 0.3 ? 1 : 0; f.In.Throttle = Clamp(f.In.Throttle + (v < limit - 0.8 ? 0.02 : -0.04), 0, 0.3);
                f.Pilot.Help(f, 0.05, new(0, 0, yaw, true, false, false), !helpers); f.Update(0.05); off = Math.Max(off, f.Move?.Off ?? 0);
                if (f.Radio.Reply != null) f.Radio.Talk(f);
                if (f.Chocked) Switch(f, false);
            }
            Check((outbound ? f.Stage == Stage.Flying : f.Stage == Stage.Parked) && off < 12, $"{name}: {f.Stage} {f.Outcome} {f.Result} {off:0.0} m off at {f.Time:0} s, left {f.Move?.Left} gs {f.S.GsKts:0.0}"); lines.Add($"{name}: {off:0.0} m off, {f.Time - from:0} s");
        }
        using (var f = new FlightSession(4, Missions.All.First(m => m.Key == "N1")) { AutoPilot = true })
        {
            while (f.Outcome == Outcome.Flying && f.Time < 900) f.Update(1 / 20.0);
            Check(f.Radio.Log.Any(c => c.Text.StartsWith("Mayday")) && f.Radio.Mayday && f.Radio.Log.Any(c => c.Text.StartsWith("Brace")), "an engine fire is declared and answered");
        }
        using (var f = new FlightSession(4, Missions.All.First(m => m.Key == "T2")))
        {
            f.Radio.Update(f); bool waiting = false; for (int i = 0; i < 3000 && !waiting; i++) { f.Pilot.Fly(f, 0.05, true); f.Update(0.05); waiting = f.Radio.Reply != null; }
            Check(waiting, "the tower calls"); f.Radio.Talk(f); Check(f.Radio.Reply == null && f.Radio.Log[^1].From == Speaker.Pilot, "T reads the instruction back");
            for (int i = 0; i < 200; i++) { f.In.Throttle = 1; f.In.Roll = i < 60 ? 1 : 0; f.In.Pitch = 0.9; f.Update(0.05); }
            Check(f.Cabin.Comfort < 85, $"rough flying upsets the cabin ({f.Cabin.Comfort:0})");
        }
        Check(Atc.Spoken("runway 09, heading 270, 3,000 feet") == "runway zero niner, heading two seven zero, 3,000 feet", "spoken numbers: " + Atc.Spoken("runway 09, heading 270, 3,000 feet"));
    }

    /// <summary>The player's hand on the engine switches: starts what is off, or stops what runs.</summary>
    static void Switch(FlightSession f, bool start)
    {
        for (int i = 0; i < f.Ac.Engines; i++) if (f.S.EngineAt(i) == (start ? EngineState.Off : EngineState.Running) && (!start || f.NoStart == null)) f.Engine(i, start);
    }

    /// <summary>Normal flights stay silent, and every danger raises its own alarm.</summary>
    static void Warnings(ParallelOptions opt, ConcurrentBag<string> lines)
    {
        // what a flight raised, in order, each once
        static List<string> Listen(FlightSession f, double limit, bool assist = false)
        {
            var heard = new List<string>(); void Note(string t) { if (!heard.Contains(t)) heard.Add(t); }
            while (f.Outcome == Outcome.Flying && f.Time < limit) { if (assist) f.Pilot.Help(f, 1 / 30.0, default); else f.Pilot.Fly(f, 1 / 30.0, true); f.Update(1 / 30.0); foreach (var m in f.Alarm.List) Note(m.Text); if (f.Alarm.Call is { } c) Note(c); }
            return heard;
        }
        string[] calm = { "LHR", "SIN", "JFK", "LCY", "INN", "PBH", "SXM", "GIB", "HKG", "LAX" };
        Parallel.For(0, 5 + calm.Length, opt, i =>
        {
            using var f = i < 5 ? new FlightSession(i, new Route(AirportDatabase.Get("LHR"), AirportDatabase.Get("CDG"), Native.Profile(i)), false, 1, true) : new FlightSession(i % 5, new Route(AirportDatabase.Get("DXB"), AirportDatabase.Get(calm[i - 5]), Native.Profile(i % 5)), false, 1);
            if (i >= 5) f.PlaceOnFinal(); var heard = Listen(f, 9000);
            Check(heard.Count == 0, $"alarms on a normal flight, {(i < 5 ? "LHR-CDG" : "final " + calm[i - 5])} {Hangar.Names[f.AircraftId]}: {string.Join(", ", heard)}");
        });
        var due = new Dictionary<string, string> { ["N1"] = "ENG 1 FIRE", ["N4"] = "ENG 1 FAIL", ["N5"] = "HYD PRESS LOW", ["N6"] = "ALL ENGINES OUT", ["N7"] = "GEAR DISAGREE", ["N8"] = "RUDDER FAULT", ["N9"] = "shear", ["N10"] = "FUEL LEAK", ["N13"] = "DISPLAYS FAIL", ["N14"] = "STABILIZER",
            ["N15"] = "shear", ["N17"] = "GENERATORS OFF", ["N18"] = "FLAPS DRIVE", ["N22"] = "ENG 1 FIRE", ["N23"] = "AVIONICS RESTART", ["N24"] = "ALL ENGINES OUT", ["N25"] = "ALL ENGINES OUT", ["T5"] = " FAIL" };
        Parallel.For(0, Missions.All.Length * 5, opt, i =>
        {
            var m = Missions.All[i / 5]; using var f = new FlightSession(i % 5, m); string heard = string.Join(", ", Listen(f, 2400)), name = $"alarms {m.Key,-4}{m.Name,-24}{Hangar.Names[i % 5],-17}"; lines.Add(name + heard);
            Check(due.TryGetValue(m.Key, out var want) ? heard.Contains(want) && heard.Contains("shear") == (want == "shear") : heard == "", $"{name}: {heard}, not {want ?? "silent"}");
            if (want != null || m.Goal != Goal.Land) return;
            using var g = new FlightSession(i % 5, m) { Assist = true }; heard = string.Join(", ", Listen(g, 2400, true)); Check(heard == "", $"{name}: {heard} with the landing assist");
        });

        // each callout by itself: an aircraft on a stable final approach with one thing wrong
        foreach (int ac in new[] { 0, 2 })
        {
            using var f = new FlightSession(ac, new Route(AirportDatabase.Get("LHR"), AirportDatabase.Get("CDG"), Native.Profile(ac)), false, 1); f.PlaceOnFinal(); for (int i = 0; i < 300; i++) { f.Pilot.Fly(f, 0.05, true); f.Update(0.05); }
            var good = f.S; bool airbus = Alarms.Airbus(f); Alarms a = new();
            string? Hear(double agl, Action wrong, double seconds = 3) { a = new(); f.S = good; f.S.WheelAgl = agl * Ft; f.S.GearPos = 1; f.S.FlapsDeg = 30; f.S.VsFpm = -700; f.S.IasKts = f.S.VrefKts + 5; f.S.RollDeg = 0; wrong(); for (double t = 0; t < seconds; t += 0.05) a.Update(f, 0.05); return a.Call; }
            void Must(string? want, string? got) => Check(got == want, $"{Hangar.Names[ac]} calls {got ?? "nothing"} instead of {want ?? "nothing"}");
            Must(null, Hear(600, () => { })); Must("sink", Hear(600, () => f.S.VsFpm = -2200)); Must("pull", Hear(600, () => f.S.VsFpm = -3200)); Must("gear", Hear(400, () => f.S.GearPos = 0)); Must("flaps", Hear(200, () => f.S.FlapsDeg = 0));
            Must("bank", Hear(1500, () => f.S.RollDeg = -42)); Must("bank", Hear(70, () => f.S.RollDeg = 24)); Must("speed", Hear(1200, () => f.S.IasKts = f.S.VrefKts - 20)); Must(null, Hear(600, () => f.S.VsFpm = -2200, 0.3)); Must("stall", Hear(1500, () => { f.S.StallWarning = 1; f.S.VsFpm = -9000; }));
            Check(a.Horn(airbus) == (airbus ? Sfx.Fx.Cricket : null), "the cricket belongs to the Airbus stall warning");
            Hear(3000, () => f.S.IasKts = f.Ac.VneKts - 5); a.Silence(); a.Update(f, 0.05); Check(a.List.Contains(("OVERSPEED", true)) && a.Horn(airbus) == (airbus ? Sfx.Fx.Chimes : Sfx.Fx.Siren), "overspeed cannot be silenced"); f.S.IasKts = 250; a.Update(f, 0.05); Check(a.Horn(airbus) == null && a.List.Count == 0, "and ends with the speed");
            unsafe { Hear(3000, () => f.S.Engine[0] = (int)EngineState.Fire); } Check(a.Warning && a.Horn(airbus) == (airbus ? Sfx.Fx.Chimes : Sfx.Fx.Bell), "fire bell"); a.Silence(); a.Update(f, 0.05); Check(!a.Warning && a.Horn(airbus) == null && a.List.Count == 1, "a silenced fire stays on the list");
            unsafe { f.S.Engine[1] = (int)EngineState.Failed; } int n = a.Chimes; a.Update(f, 0.05); a.Update(f, 0.05); Check(a.Caution && a.Chimes == n + 1, "a new fault sounds once");
        }
        using (var f = new FlightSession(3, new Route(AirportDatabase.Get("LHR"), AirportDatabase.Get("CDG"), Native.Profile(3)), false, 1))
        {
            f.In.FlapsNotch = 0; f.In.Throttle = 0; for (int i = 0; i < 260; i++) f.Update(0.05); Check(f.Alarm.List.Count == 0, "standing with the flaps up is no alarm"); f.In.Throttle = 1; f.Update(0.05);
            Check(f.Alarm.Horn(false) == Sfx.Fx.Siren && f.Alarm.List.Contains(("CONFIG FLAPS", true)), "take-off power without flaps"); f.In.Throttle = 0; f.Update(0.05); Check(f.Alarm.Horn(false) == null, "and quiet again");
        }
    }

    static unsafe void Engines()
    {
        var route = new Route(AirportDatabase.Get("SIN"), AirportDatabase.Get("DXB"), Native.Profile(0));
        void Run(FlightSession f, double seconds, Action? each = null) { for (double t = 0; t < seconds; t += 0.05) { each?.Invoke(); f.Update(0.05); } }
        using (var f = new FlightSession(0, route, false, 1, true))
        {
            f.Engine(0, true); Run(f, 0.1); Check(f.S.EngineAt(0) == EngineState.Off, "an engine starts at the gate");
            while (f.Stage == Stage.Gate && f.Time < 100) { f.Update(0.05); f.PushBack(); }
            while (f.NoStart != null && f.Time < 200) f.Update(0.05);
            f.Engine(1, true); Run(f, 8); Check(f.S.EngineAt(1) == EngineState.Restarting && f.S.N2[1] is > 10 and < 30 && f.S.FuelFlow[1] == 0, $"starter alone first: N2 {f.S.N2[1]:0}");
            double hot = 0; Run(f, 20, () => hot = Math.Max(hot, f.S.Egt[1])); Check(f.S.EngineAt(1) == EngineState.Running && f.S.EngineAt(0) == EngineState.Off, "only engine 2 runs after its start"); Run(f, 10);
            Check(Math.Abs(f.S.N1[1] - 22) < 1 && f.S.N1[0] == 0 && Math.Abs(f.S.N2[1] - 62) < 2 && hot > f.S.Egt[1] + 30, $"idle N1 {f.S.N1[1]:0.0} N2 {f.S.N2[1]:0} EGT {f.S.Egt[1]:0}, start peak {hot:0}");
            Check(!f.Radio.Mayday, "engines that are off at the airport are no emergency");
            f.Engine(1, false); Run(f, 3); Check(f.S.EngineAt(1) == EngineState.Off && f.S.FuelFlow[1] == 0 && f.S.N1[1] is > 8 and < 20, $"a stopped engine runs down slowly: {f.S.N1[1]:0.0}"); Run(f, 45); Check(f.S.N1[1] < 1, $"and stands still in the end: {f.S.N1[1]:0.0}");
            f.Engine(1, true); Run(f, 30); Check(f.S.EngineAt(1) == EngineState.Running, "a stopped engine starts again");
        }
        using (var f = new FlightSession(0, route, false, 1, true) { AutoPilot = true })
        {
            f.PlaceOnFinal(); Run(f, 1); f.Engine(3, false); Run(f, 0.1); Check(f.S.EngineAt(3) == EngineState.Running, "one press in flight must not stop an engine"); f.Engine(3, false); Run(f, 0.1); Check(f.S.EngineAt(3) == EngineState.Off, "the second press stops it");
            Run(f, 25); Check(f.S.N1[3] is > 7 and < 20, $"it windmills: {f.S.N1[3]:0.0}"); f.Engine(3, true); Run(f, 16); Check(f.S.EngineAt(3) == EngineState.Running, "and starts again in the air");
        }
        using (var f = new FlightSession(4, Missions.All.First(m => m.Key == "N1")))
        {
            int Burning() { for (int i = 0; i < f.Ac.Engines; i++) if (f.S.EngineAt(i) == EngineState.Fire) return i; return -1; }
            while (Burning() < 0 && f.Outcome == Outcome.Flying && f.Time < 300) { f.Pilot.Fly(f, 0.05, true); f.Update(0.05); if (Burning() >= 0) break; }
            int k = Burning(); Check(k >= 0, "the fire mission has a fire"); if (k < 0) return;
            f.Engine(k, false); Run(f, 0.1); Check(f.S.EngineAt(k) == EngineState.Shutdown, "stopping a burning engine puts the fire out"); f.Engine(k, true); Run(f, 0.1); Check(f.S.EngineAt(k) == EngineState.Shutdown, "a burnt engine cannot be started");
        }
        foreach (int ac in new[] { 0, 1, 2, 3, 4 })                        // surfaces move at the speed of their jacks
        {
            nint h = Native.flight_create(ac); FlightState s; var u = new FlightInput { Throttle = 0.6, GearDown = 0 };
            Native.flight_init(h, new FlightInit { Y = 3000, HeadingDeg = 0, IasKts = 300, Fuel = 40000 }, out s); void Go(double t) { for (double a = 0; a < t; a += 0.05) Native.flight_step(h, u, 0.05, out s); }
            u.Yaw = 1; Go(0.1); Check(s.Rudder < 0.2, $"rudder jumps: {s.Rudder:0.00}"); Go(1.5); Check(s.Rudder is > 0.1 and < 0.45, $"rudder travel at {s.IasKts:0} kt: {s.Rudder:0.00}");
            u.Yaw = 0; u.Airbrake = 1; Go(0.5); Check(s.SpoilerPos is > 0.05 and < 0.3, $"airbrakes after half a second: {s.SpoilerPos:0.00}"); Go(3); Check(Math.Abs(s.SpoilerPos - 0.55) < 0.01, $"airbrakes in flight: {s.SpoilerPos:0.00}");
            u.Airbrake = 0; u.FlapsNotch = 1; Go(4); Check(s.FlapsDeg is > 4 and < 8, $"flaps after 4 s: {s.FlapsDeg:0.0}"); Go(8); Check(Math.Abs(s.FlapsDeg - 15) < 0.1, $"flaps after 12 s: {s.FlapsDeg:0.0}"); Native.flight_destroy(h);
        }
    }

    static void Report(ConcurrentBag<string> lines, string head, FlightSession f)
    {
        ref var s = ref f.S;
        lines.Add($"{head} {f.Outcome,-6} {f.StarsEarned}* t={f.Time,6:0} td={s.TdFpm,5:0}fpm g={s.TdG:0.00} at={s.TdAlong,5:0}m lat={s.TdLateral,5:0.0} crab={s.TdCrabDeg,5:0.0} {f.Result}");
    }

    static void Data()
    {
        Native.CheckAbi();
        Check(Math.Abs(Native.flight_geo_distance_nm(40.6398, -73.7789, 51.4706, -0.4619) - 2991) < 15, "JFK-LHR great-circle distance");
        Check(Math.Abs(Native.flight_geo_bearing(0, 0, 0, 10) - 90) < 1e-9, "bearing due east");
        Native.flight_geo_destination(10, 179.5, 90, 60, out _, out double lon);
        Check(lon < -179 && lon >= -180, "destination wraps the antimeridian");
        Check(AirportDatabase.All.Length >= 20 && AirportDatabase.All.Select(a => a.Code).Distinct().Count() == AirportDatabase.All.Length, "airport codes unique");
        Check(AirportDatabase.Get("TRZ").Runway == "09" && AirportDatabase.Get("HND").Runway == "34" && AirportDatabase.Get("SIN").Runway == "02", "runway identifiers");
        Check(Missions.All.Count(m => m.Training) == 5 && Missions.All.Count(m => !m.Training) == 25, "5 + 25 missions");
        string save = Path.Combine(Path.GetTempPath(), $"el3d_{Guid.NewGuid():N}.json");
        Mission t1 = Missions.All.First(m => m.Key == "T1"), t2 = Missions.All.First(m => m.Key == "T2"), n2 = Missions.All.First(m => m.Key == "N2");
        var mm = new MissionManager(save);
        Check(mm.Unlocked(t1) && !mm.Unlocked(t2), "only the first mission starts open");
        mm.Record(t1, 3); mm.Record(t1, 1); mm = new MissionManager(save);
        Check(mm.Stars(t1) == 3 && mm.Unlocked(t2) && !mm.Unlocked(n2), "a win is saved, keeps the best stars and opens the next mission");
        File.WriteAllText(save, "{broken"); mm = new MissionManager(save);
        string bad = save.Replace(".json", ".bad.json");
        Check(mm.Problem != null && mm.Unlocked(t1) && File.Exists(bad), "a damaged save is kept aside");
        File.Delete(save); File.Delete(bad);
        foreach (var a in AirportDatabase.All.Where(a => a.Code is not "GIB" and not "SXM"))   // smaller than the coastline data
            Check(new (double, double)[] { (0, 0), (0.6, 0), (-0.6, 0), (0, 0.6), (0, -0.6) }.Any(d => WorldData.IsLand(a.Lat + d.Item1, a.Lon + d.Item2)), a.Code + " is on or beside land in the coarse coastline data");
        foreach (var d in AirportDatabase.All)
        {
            var r = new Route(d, AirportDatabase.Get(d.Code == "SIN" ? "TRZ" : "SIN"), Native.Profile(2));
            Check(r.Points.Length is >= 5 and <= 7, d.Code + " route has 3-5 intermediate waypoints");
        }
    }
}
