using static Landingz.Units;

namespace Landingz;

/// <summary>Where the taxiways, stands and exits of an airport are. The builder paves them and the flight follows them, both in runway axes.</summary>
public sealed class Taxiways
{
    readonly Airport ap; readonly Layout plan; readonly double L, W; readonly int side;
    /// <summary>Distances from our centreline: the parallel taxiway, a second one (0 when there is none), and the near edge of the apron.</summary>
    public readonly double Inner, Main, Second, ApronFrom;
    /// <summary>Middle and half length of the terminal along the runway.</summary>
    public readonly double Mid, Half;
    /// <summary>Halls of a terminal with piers or crescents.</summary>
    public readonly int Halls;
    /// <summary>Front of the building at our gates, from the centreline.</summary>
    public readonly double GateFace;
    /// <summary>Taxiway name used by the tower.</summary>
    public const string Name = "Alpha";

    public Taxiways(Airport ap)
    {
        this.ap = ap; plan = Layout.Of(ap); L = ap.Length; W = ap.Width; side = plan.Side;
        double face = plan.TermFace; Mid = L * plan.TermAt;
        Half = plan.Style == Terminal.Small ? Math.Min(L * 0.2, 45 + plan.Gates * 26) : Math.Min(L * 0.32, 60 + plan.Gates * 21);
        Halls = plan.Style == Terminal.Piers ? Math.Max(2, (int)(2 * Half / 215)) : Math.Max(1, (int)(Half / 230));
        GateFace = face + plan.Style switch { Terminal.Satellites => 26, Terminal.Piers => 6, Terminal.Crescent => -1, _ => 0 };
        // outside the closest parallel runway on the terminal side
        Inner = plan.Strips.Where(s => Math.Abs(s.Turn) < 10 && s.Lateral * side > 0 && Math.Abs(s.Lateral) < face).Select(s => Math.Abs(s.Lateral)).DefaultIfEmpty(0).Max();
        Main = Inner > 0 ? Inner + 150 : Math.Min(178, face * 0.55); Second = face - Main > 330 ? Main + 84 : 0;
        ApronFrom = Math.Max((Second > 0 ? Second : Main) + 32, face - 150);
    }

    /// <summary>Airports without a parallel taxiway are flown runway to runway.</summary>
    public static bool At(Airport ap) => Layout.Of(ap).Taxiway && ap.Length > 1500 && ap.Surface != Surface.Carrier;

    /// <summary>The two gates kept free for the player, one towards each end of the terminal, always at the head of a hall.</summary>
    public double[] Gates { get { double k = plan.Style is Terminal.Piers or Terminal.Crescent ? 1 - 1.0 / Halls : 0.9; return new[] { Mid - Half * k, Mid + Half * k }.Distinct().ToArray(); } }
    public IEnumerable<double> Links => Gates.Concat(new[] { Mid - Half * 0.35, Mid + Half * 0.35 });
    public double[] SquareExits => new[] { 12, L * 0.33, L - 12 };
    public double[] FastExits => new[] { L * 0.42, L * 0.58, L * 0.72 };
    public (double a, double l)[] FastExit(double a) => new[] { (a, side * W * 0.3), (a + 60, side * W * 0.9), (a + Math.Min(260, Main * 1.5), side * Main) };
    /// <summary>Holding point, measured from the centreline.</summary>
    public double HoldLat => W / 2 + 60;
    /// <summary>Where the pushback ends: a lane behind the gates, or the taxiway itself when the apron is shallow.</summary>
    double Lane => plan.TermFace - Main < 260 ? Main : ApronFrom + 24;
    const double Swing = 85;
    /// <summary>The nose wheel stops this far from the building.</summary>
    public const double NoseGap = 14;

    /// <summary>Centre of gravity of an aircraft at a gate, nose to the building, and its heading from the runway's.</summary>
    public (double a, double l, double turn) Stand(double gate, AircraftProfile ac) => (gate, side * (GateFace - NoseGap + ac.NoseGearZ), side * 90);
    double WheelStop(AircraftProfile ac) => side * (GateFace - NoseGap + ac.NoseGearZ - ac.MainGearZ);

    /// <summary>The way the tug pushes the main wheels: straight back, then round until the nose points along the lane.</summary>
    public TaxiPath Push(AircraftProfile ac) => new(ap, new[] { (Gates[0], WheelStop(ac)), (Gates[0], side * Lane), (Gates[0] + Swing, side * Lane) }) { Gate = Gates[0] };

    /// <summary>From the end of the pushback to a lined-up position on the runway.</summary>
    public TaxiPath Out(AircraftProfile ac)
    {
        double a = Gates[0]; var way = new List<(double, double)> { (a + Swing, side * Lane) };
        if (Lane != Main) { way.Add((a, side * Lane)); way.Add((a, side * Main)); }
        way.AddRange(new[] { (12.0, side * Main), (12.0, 0.0), (190.0, 0.0) });
        var p = new TaxiPath(ap, way.ToArray()) { Gate = a };
        p.HoldAt = p.Points.TakeWhile(q => !(q.a < 40 && Math.Abs(q.l) < HoldLat - ac.NoseGearZ + 12)).Count() * TaxiPath.Step;
        return p;
    }

    /// <summary>Shortest way from a rollout at this point to a gate, or null when the end of the runway is too close.</summary>
    public TaxiPath? In(double from, double lateral, double room, AircraftProfile ac)
    {
        TaxiPath? best = null;
        void Try(params (double a, double l)[] p) { var t = new TaxiPath(ap, p) { Gate = p[^1].a }; if (best == null || t.Length < best.Length) best = t; }
        foreach (double link in Gates)
        {
            foreach (double a in SquareExits)
                if (a > from + room && Math.Abs(link - a) > 130) Try((from, lateral), (Math.Min(from + 60, a - 40), 0), (a, 0), (a, side * Main), (link, side * Main), (link, WheelStop(ac)));
            foreach (double a in FastExits)
            {
                var x = FastExit(a);
                if (a > from + room && link > x[2].a + 130) Try((from, lateral), (Math.Min(from + 60, a - 40), 0), (a, 0), x[1], x[2], (link, side * Main), (link, WheelStop(ac)));
            }
        }
        return best;
    }
}

/// <summary>A taxi route as evenly spaced points with rounded corners, in runway axes.</summary>
public sealed class TaxiPath
{
    public const double Step = 4;
    public readonly Airport Ap;
    public readonly (double a, double l)[] Points;
    /// <summary>Distance along the path of the holding point; the aircraft waits there until cleared.</summary>
    public double HoldAt = double.MaxValue;
    public int Index;
    /// <summary>Position along the runway of the gate this path leaves from or leads to.</summary>
    public double Gate;
    public double Length => Points.Length * Step;
    public double Left => (Points.Length - 1 - Index) * Step;
    /// <summary>Metres between the aircraft and the line.</summary>
    public double Off;

    public TaxiPath(Airport ap, (double a, double l)[] corners)
    {
        Ap = ap; var fine = new List<(double a, double l)> { corners[0] };
        for (int i = 1; i < corners.Length; i++)
        {
            var (p, c) = (corners[i - 1], corners[i]);
            if (i == corners.Length - 1) { fine.Add(c); break; }
            var n = corners[i + 1];
            double d0 = Dist(p, c), d1 = Dist(c, n), cut = Math.Min(42, Math.Min(d0, d1) * 0.49);
            var e = Mix(c, p, cut / d0); var o = Mix(c, n, cut / d1);
            for (int k = 0; k <= 10; k++) { double t = k / 10.0; fine.Add(Mix(Mix(e, c, t), Mix(c, o, t), t)); }
        }
        var pts = new List<(double a, double l)> { fine[0] }; double need = Step;
        for (int i = 1; i < fine.Count; i++)
        {
            var at = fine[i - 1]; double d = Dist(at, fine[i]);
            while (d >= need) { at = Mix(at, fine[i], need / d); pts.Add(at); d = Dist(at, fine[i]); need = Step; }
            need -= d;
        }
        pts.Add(fine[^1]); Points = pts.ToArray();
    }
    static double Dist((double a, double l) p, (double a, double l) q) => Math.Sqrt((p.a - q.a) * (p.a - q.a) + (p.l - q.l) * (p.l - q.l));
    static (double a, double l) Mix((double a, double l) p, (double a, double l) q, double t) => (p.a + (q.a - p.a) * t, p.l + (q.l - p.l) * t);

    /// <summary>Moves the index to the point nearest the main wheels, never far backwards.</summary>
    public void Follow(double a, double l)
    {
        int best = Index; double d = double.MaxValue;
        for (int i = Math.Max(0, Index - 5); i < Math.Min(Points.Length, Index + 40); i++) { double q = Dist(Points[i], (a, l)); if (q < d) { d = q; best = i; } }
        Index = best; Off = d;
    }
    public (double a, double l) Ahead(double metres) => Points[Math.Min(Points.Length - 1, Index + (int)Math.Round(metres / Step))];
    public double HeadingAt(int i) { i = Math.Clamp(i, 0, Points.Length - 3); return Math.Atan2(Points[i + 1].l - Points[i].l, Points[i + 1].a - Points[i].a) / Deg; }
    /// <summary>Sharpest turn, in degrees per 20 m, over the next stretch.</summary>
    public double Bend(double metres)
    {
        double b = 0; for (int i = Index; i < Index + metres / Step && i + 6 < Points.Length; i++) b = Math.Max(b, Math.Abs(AngleDiff(HeadingAt(i + 5), HeadingAt(i)))); return b;
    }
}
