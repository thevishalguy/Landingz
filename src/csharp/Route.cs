using static Landingz.Units;

namespace Landingz;

public record Waypoint(string Name, double Lat, double Lon, double AltFt);

/// <summary>Great-circle flight plan DEP -> WPT1..n -> IAF -> ARR.</summary>
public sealed class Route
{
    public const double FinalNm = 12;
    /// <summary>Mountain fields need a longer straight-in so the descent starts outside the high ground.</summary>
    public static double IafNm(Airport a) => a.Terrain == TerrainKind.Mountain ? 20 : 12;
    /// <summary>Sideways room for a turn onto final.</summary>
    public const double JoinNm = 2.4;
    public const double PlanKts = 480;
    const double CruiseKts = PlanKts, ReserveKg = 7500;

    public readonly Airport Dep, Arr;
    public readonly Waypoint[] Points;
    public readonly double DistanceNm, Minutes, FuelKg, CruiseFt;
    public readonly bool FuelLimited;
    public readonly string[] Warnings;

    public Route(Airport dep, Airport arr, AircraftProfile ac)
    {
        Dep = dep; Arr = arr;
        DistanceNm = Native.flight_geo_distance_nm(dep.Lat, dep.Lon, arr.Lat, arr.Lon);
        double high = Math.Max(dep.ElevFt, arr.ElevFt);
        CruiseFt = Math.Round(Clamp(high + 4000 + DistanceNm * 70, high + 5000, Math.Max(36000, high + 5000)) / 1000) * 1000;
        Minutes = MinutesFor(DistanceNm);

        var (need, room) = Fuel(ac, DistanceNm);
        FuelLimited = need > room;
        FuelKg = Math.Min(need, room);

        var (iafLat, iafLon) = FixOnApproach(arr, IafNm(arr));
        // arriving from behind the runway: join from the side so there is room for the turn onto final
        double inbound = Native.flight_geo_bearing(iafLat, iafLon, dep.Lat, dep.Lon) + 180;
        double turn = AngleDiff(arr.HeadingDeg - arr.BendDeg, inbound);
        if (Math.Abs(turn) > 100 && arr.Terrain != TerrainKind.Mountain) (iafLat, iafLon) = FixOnApproach(arr, IafNm(arr), turn > 0 ? JoinNm : -JoinNm);
        double legNm = Native.flight_geo_distance_nm(dep.Lat, dep.Lon, iafLat, iafLon);
        double brg = Native.flight_geo_bearing(dep.Lat, dep.Lon, iafLat, iafLon);
        int n = DistanceNm < 1200 ? 2 : DistanceNm < 4500 ? 3 : 4;
        var pts = new List<Waypoint> { new(dep.Code, dep.Lat, dep.Lon, dep.ElevFt) };
        for (int i = 1; i <= n; i++)
        {
            Native.flight_geo_destination(dep.Lat, dep.Lon, brg, legNm * i / (n + 1), out double la, out double lo);
            pts.Add(new("WPT" + i, la, lo, CruiseFt));
        }
        pts.Add(new("IAF", iafLat, iafLon, arr.ElevFt + (arr.Terrain == TerrainKind.Mountain ? 7900 : 3000)));
        pts.Add(new(arr.Code, arr.Lat, arr.Lon, arr.ElevFt));
        Points = pts.ToArray();

        var w = new List<string>();
        if (AirportDatabase.LengthWarning(ac, dep) is { } d) w.Add("Departure: " + d);
        if (AirportDatabase.LengthWarning(ac, arr) is { } a) w.Add("Arrival: " + a);
        if (FuelLimited) w.Add("No airport on the way can break up this route; tanks filled to the limit");
        Warnings = w.ToArray();
    }

    static double MinutesFor(double nm) => nm / CruiseKts * 60 + 18;

    /// <summary>Fuel wanted for a leg including the reserve, and the most this aircraft can take off with (Breguet: weight / (L/D) * SFC over the flight).</summary>
    static (double need, double room) Fuel(AircraftProfile ac, double nm) =>
        ((ac.Zfw + ReserveKg) * (Math.Exp(MinutesFor(nm) * 60 * 9.81 * 1.55e-5 / 15.5) - 1) + 3000 + ReserveKg, Math.Min(ac.FuelCapacity, ac.Mtow - ac.Zfw));
    /// <summary>Longest leg with the reserve still in the tanks.</summary>
    public static double RangeNm(AircraftProfile ac)
    {
        double room = Math.Min(ac.FuelCapacity, ac.Mtow - ac.Zfw);
        return (Math.Log((room - 3000 - ReserveKg) / (ac.Zfw + ReserveKg) + 1) / (60 * 9.81 * 1.55e-5 / 15.5) - 18) / 60 * CruiseKts;
    }

    static (double, double) FixOnApproach(Airport ap, double nm, double lateralNm = 0)
    {
        var (a, l) = Nav.PointOnPath(ap, nm * Nm);
        var (x, z) = ap.ToWorld(a, l + lateralNm * Nm);
        return Geo(ap.Lat, ap.Lon, x, z);
    }

    /// <summary>
    /// Guidance for a position on the route. Moves <paramref name="leg"/> on when a waypoint is reached or left behind;
    /// null once the last fix is passed and the approach takes over.
    /// </summary>
    public Nav? Track(ref int leg, double lat, double lon)
    {
        int last = Points.Length - 1;
        for (; leg < last; leg++)
        {
            var from = Points[leg - 1]; var to = Points[leg];
            double d = Native.flight_geo_distance_nm(lat, lon, to.Lat, to.Lon), brg = Native.flight_geo_bearing(lat, lon, to.Lat, to.Lon);
            // cross-track from the great circle through the leg, measured at the active waypoint
            double off = AngleDiff(Native.flight_geo_bearing(to.Lat, to.Lon, from.Lat, from.Lon), Native.flight_geo_bearing(to.Lat, to.Lon, lat, lon));
            bool iaf = leg == last - 1;
            if (d < (iaf ? 1.8 : 1.0) || (Math.Abs(off) > 90 && (d < 25 || !iaf))) continue;       // reached, or already abeam
            double xtk = Math.Asin(Math.Sin(d * Nm / 6371008.8) * Math.Sin(off * Deg)) * 6371008.8;
            return new Nav { Mode = "GPS", Waypoint = to.Name, DmeNm = d, BearingDeg = brg, XtkM = xtk, CourseDeg = Wrap360(brg + off), TargetAltM = AltitudeAt(lat, lon) };
        }
        return null;
    }

    /// <summary>Climb to cruise, then a 3-degree descent that levels at the IAF altitude.</summary>
    double AltitudeAt(double lat, double lon)
    {
        var iaf = Points[^2];
        return Math.Min(CruiseFt, iaf.AltFt + Math.Max(0, Native.flight_geo_distance_nm(lat, lon, iaf.Lat, iaf.Lon) - 4) * 300) * Ft;
    }

    /// <summary>Distance left along the route, not in a straight line.</summary>
    public double ToGoNm(int leg, double lat, double lon)
    {
        double sum = Native.flight_geo_distance_nm(lat, lon, Points[leg].Lat, Points[leg].Lon);
        for (; leg < Points.Length - 1; leg++) sum += Native.flight_geo_distance_nm(Points[leg].Lat, Points[leg].Lon, Points[leg + 1].Lat, Points[leg + 1].Lon);
        return sum;
    }

    /// <summary>Local east/south metres around an anchor to latitude/longitude.</summary>
    public static (double lat, double lon) Geo(double lat0, double lon0, double x, double z)
    {
        Native.flight_geo_destination(lat0, lon0, Wrap360(Math.Atan2(x, -z) / Deg), Math.Sqrt(x * x + z * z) / Nm, out double la, out double lo);
        return (la, lo);
    }
    /// <summary>Latitude/longitude to local east/south metres around an anchor.</summary>
    public static (double x, double z) Local(double lat0, double lon0, double lat, double lon)
    {
        double d = Native.flight_geo_distance_nm(lat0, lon0, lat, lon) * Nm, b = Native.flight_geo_bearing(lat0, lon0, lat, lon) * Deg;
        return (d * Math.Sin(b), -d * Math.Cos(b));
    }
}

/// <summary>What the HSI, flight director and autopilot need to know about the active leg.</summary>
public struct Nav
{
    public string Mode, Waypoint;
    public double DmeNm, CourseDeg, XtkM, BearingDeg;     // xtk: + right of course
    public double PathM;                                  // approach: metres to threshold along the path
    public double GsErrorM, LocDots, GsDots;              // + right of course / + above path
    public bool Ils;
    public double TargetAltM;

    /// <summary>Runway coordinates of a point the given distance before the threshold along the approach path.</summary>
    public static (double along, double lateral) PointOnPath(Airport ap, double s)
    {
        double bend = ap.BendDeg == 0 ? double.MaxValue : ap.BendNm * Units.Nm;
        if (s <= bend) return (-s, 0);
        double b = ap.BendDeg * Deg, r = s - bend;
        return (-bend - r * Math.Cos(b), r * Math.Sin(b));
    }

    /// <summary>True where the approach path cannot be joined from: past the runway, or far off to the side of it.</summary>
    public readonly bool Lost(Airport ap) => PathM < -ap.Length || Math.Abs(XtkM) > 2500 + 1.1 * Math.Max(0, PathM);

    /// <summary>Leads back round to a point beside the start of the approach. Low down it first climbs straight ahead.</summary>
    public static Nav Join(Airport ap, double x, double z, double wheelMsl, int side)
    {
        double nm = Route.IafNm(ap); var (a, l) = PointOnPath(ap, nm * Units.Nm);
        var (tx, tz) = ap.ToWorld(a, l + side * Route.JoinNm * Units.Nm);
        double d = Math.Sqrt((tx - x) * (tx - x) + (tz - z) * (tz - z)), brg = Wrap360(Math.Atan2(tx - x, -(tz - z)) / Deg);
        bool low = wheelMsl - ap.Elev < (ap.Terrain == TerrainKind.Mountain ? 2400 : 250);
        return new Nav
        {
            Mode = "GPS", Waypoint = "JOIN", DmeNm = d / Units.Nm, BearingDeg = low ? ap.HeadingDeg : brg, CourseDeg = low ? ap.HeadingDeg : brg, PathM = d + nm * Units.Nm,
            TargetAltM = ap.Elev + (ap.Terrain == TerrainKind.Mountain ? 7900 : 3000) * Ft
        };
    }

    public static Nav Approach(Airport ap, double x, double z, double wheelMsl)
    {
        var (a, l) = ap.ToRunway(x, z);
        var n = new Nav { Mode = "ILS", Waypoint = ap.Code, Ils = true, PathM = -a, XtkM = l, CourseDeg = ap.HeadingDeg };
        if (ap.BendDeg != 0)
        {
            double b = ap.BendDeg * Deg, f = ap.BendNm * Units.Nm, ra = a + f;
            double ua = Math.Cos(b), ul = -Math.Sin(b);              // travel direction of the bent leg
            double toGo = -(ra * ua + l * ul);
            double lead = 1500 * Math.Tan(b / 2);                     // start the turn early
            if (toGo > lead)
            {
                n.PathM = f + toGo; n.XtkM = ra * -ul + l * ua;
                n.CourseDeg = Wrap360(ap.HeadingDeg - ap.BendDeg);
                n.Mode = "LNAV"; n.Waypoint = "FAF";
            }
        }
        double dist = Math.Max(n.PathM + ap.Aim, 1);
        n.TargetAltM = ap.Elev + dist * Math.Tan(ap.GlideDeg * Deg);
        n.GsErrorM = wheelMsl - n.TargetAltM;
        n.LocDots = Clamp(Math.Atan2(n.XtkM, n.PathM + ap.Length) / Deg / 1.25, -2.5, 2.5);
        n.GsDots = Clamp((Math.Atan2(wheelMsl - ap.Elev, dist) / Deg - ap.GlideDeg) / 0.35, -2.5, 2.5);
        var (tx, tz) = ap.ToWorld(0, 0);
        n.DmeNm = Math.Sqrt((tx - x) * (tx - x) + (tz - z) * (tz - z)) / Units.Nm;
        n.BearingDeg = Wrap360(Math.Atan2(tx - x, -(tz - z)) / Deg);
        return n;
    }
}

/// <summary>A journey through the chosen airports, back to the first one on a round trip. A leg beyond the range of the aircraft gets an extra landing.</summary>
public sealed class Trip
{
    /// <summary>What one more landing may cost in extra distance.</summary>
    const double StopCostNm = 250;

    public readonly Airport Dep, Arr;
    public readonly Route[] Legs;
    public readonly double DistanceNm, Minutes;
    public readonly string[] Warnings;
    /// <summary>Every landing on the way, in order.</summary>
    public readonly Airport[] Stops;
    /// <summary>True for each stop the player did not ask for, put in because the leg would be beyond range.</summary>
    public readonly bool[] Auto;
    public bool Round => Dep == Arr;
    public Airport[] Added => Stops.Where((_, i) => Auto[i]).ToArray();
    /// <summary>Planned times off and onto the stand for each leg, in minutes of UTC.</summary>
    public readonly (double Off, double On)[] Times;
    /// <summary>Minutes at the gate between two legs, and taxiing at both ends of a leg.</summary>
    public const double TurnMin = 45, TaxiMin = 8;
    /// <summary>Airports a player can choose for one trip, the first included.</summary>
    public const int MaxPicks = 8;

    /// <param name="via">Airports the player wants to visit on the way, in order.</param>
    /// <param name="departLocal">Departure time in minutes after midnight at the first airport.</param>
    public Trip(Airport dep, Airport arr, AircraftProfile ac, IEnumerable<Airport>? via = null, double departLocal = 9 * 60)
    {
        Dep = dep; Arr = arr;
        var fixes = (via ?? Array.Empty<Airport>()).Where(a => a != dep && a != arr).Distinct().Prepend(dep).Append(arr).ToArray(); var path = new List<Airport> { dep };
        var auto = new List<bool>();
        for (int i = 1; i < fixes.Length; i++)
        {
            var part = Path(fixes[i - 1], fixes[i], ac, fixes.Concat(path)) ?? Path(fixes[i - 1], fixes[i], ac, Array.Empty<Airport>()) ?? new[] { fixes[i - 1], fixes[i] };      // rather not through an airport used elsewhere
            path.AddRange(part.Skip(1)); auto.AddRange(Enumerable.Repeat(true, part.Length - 2)); auto.Add(false);
        }
        Stops = path.Skip(1).SkipLast(1).ToArray(); Auto = auto.SkipLast(1).ToArray();
        Legs = path.Zip(path.Skip(1), (a, b) => new Route(a, b, ac)).ToArray();
        DistanceNm = Legs.Sum(l => l.DistanceNm); Minutes = Legs.Sum(l => l.Minutes);
        Times = new (double, double)[Legs.Length]; double at = Clock.Utc(departLocal, dep);
        for (int i = 0; i < Legs.Length; i++) { double on = Math.Ceiling((at + Legs[i].Minutes + TaxiMin) / 5) * 5; Times[i] = (at, on); at = on + TurnMin; }
        var w = new List<string>();
        if (AirportDatabase.LengthWarning(ac, dep) is { } d) w.Add("Departure: " + d);
        if (dep.ElevFt > 10000 && ac.Mtow > 500000) w.Add($"Departure: {dep.Code} is too high up for this aircraft to lift off with full tanks");
        if (AirportDatabase.LengthWarning(ac, arr) is { } a) w.Add("Arrival: " + a);
        foreach (var s in Stops)
            if (AirportDatabase.LengthWarning(ac, s) is { } b) w.Add($"Stop at {s.Code}: {b}"); else if (!CanRefuel(ac, s)) w.Add($"Stop at {s.Code}: a hard place to take off again with full tanks");
        w.AddRange(Legs.Where(l => l.FuelLimited).SelectMany(l => l.Warnings).Where(t => t.StartsWith("No airport")).Distinct());
        Warnings = w.ToArray();
    }

    /// <summary>An airport this aircraft can land at and leave again with full tanks.</summary>
    public static bool CanRefuel(AircraftProfile ac, Airport a) =>
        a.Terrain != TerrainKind.Mountain && a.ElevFt < 6000 && a.LengthFt > 7000 && AirportDatabase.LengthWarning(ac, a) == null;

    /// <summary>Shortest chain of legs that are each in range (Dijkstra over the airport list).</summary>
    static Airport[]? Path(Airport dep, Airport arr, AircraftProfile ac, IEnumerable<Airport> avoid)
    {
        double range = Route.RangeNm(ac);
        var open = AirportDatabase.All.Where(a => a == dep || a == arr || (CanRefuel(ac, a) && !avoid.Contains(a))).ToList();
        var cost = open.ToDictionary(a => a, a => a == dep ? 0 : double.MaxValue); var via = new Dictionary<Airport, Airport>();
        while (open.Count > 0)
        {
            var at = open.MinBy(a => cost[a])!; open.Remove(at);
            if (cost[at] == double.MaxValue) break;
            if (at == arr)
            {
                var path = new List<Airport> { arr };
                while (path[0] != dep) path.Insert(0, via[path[0]]);
                return path.ToArray();
            }
            foreach (var to in open)
            {
                double nm = Native.flight_geo_distance_nm(at.Lat, at.Lon, to.Lat, to.Lon), c = cost[at] + nm + StopCostNm;
                if (nm < range && c < cost[to]) { cost[to] = c; via[to] = at; }
            }
        }
        return null;
    }

    public static string List(IEnumerable<string> names) { var n = names.ToArray(); return n.Length < 2 ? string.Concat(n) : string.Join(", ", n[..^1]) + " and " + n[^1]; }
}
