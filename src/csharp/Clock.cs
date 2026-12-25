using static Landingz.Units;

namespace Landingz;

/// <summary>Times of day. Everything is kept in minutes of UTC, counted from midnight of the day the journey starts, and shown in local time.</summary>
public static class Clock
{
    public static double Utc(double localMinutes, Airport at) => localMinutes - at.UtcOffset * 60;
    public static double Local(double utc, Airport at) => utc + at.UtcOffset * 60;
    static double Day(double minutes) => Math.Floor(Math.Round(minutes) / 1440);

    static string Text(double local) { int m = (int)(((long)Math.Round(local) % 1440 + 1440) % 1440); return $"{m / 60:00}:{m % 60:00}"; }
    /// <summary>Local time at an airport, with +1 or -1 when the calendar day there differs from the day of departure.</summary>
    public static string At(double utc, Airport at, Trip trip)
    {
        double days = Day(Local(utc, at)) - Day(Local(trip.Times[0].Off, trip.Dep));
        return Text(Local(utc, at)) + (days == 0 ? "" : $" {days:+0;-0}");
    }
    /// <summary>Time now: that of the departure airport until the destination is near, so it never seems to run backwards on the way.</summary>
    public static string Here(FlightSession f) => Text(Local(f.ClockUtc, f.Site == f.Destination ? f.Destination : f.Route!.Dep));

    /// <summary>0 by day, 1 by night, in between at dawn and dusk; follows the sun, not the time zone.</summary>
    public static double Darkness(double utc, double lon)
    {
        double h = ((utc / 60 + lon / 15) % 24 + 24) % 24;
        return h < 12 ? 1 - Smooth(5.4, 6.6, h) : Smooth(17.4, 18.6, h);
    }

    /// <summary>"on time", "12 min early" or "1 h 05 late".</summary>
    public static string Against(double actual, double planned)
    {
        int d = (int)Math.Round(actual - planned), n = Math.Abs(d);
        return n <= 10 ? "on time" : (n < 60 ? $"{n} min" : $"{n / 60} h {n % 60:00}") + (d > 0 ? " late" : " early");
    }
}
