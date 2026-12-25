using static Landingz.Units;

namespace Landingz;

/// <summary>The people in the back: how many are aboard and how the flight feels to them, plus the cabin announcements.</summary>
public sealed class Passengers
{
    static readonly int[] Seats = { 416, 525, 325, 317, 290 };
    public readonly int Capacity, Count;
    /// <summary>100 is relaxed, 0 is panic.</summary>
    public double Comfort { get; private set; } = 100;
    /// <summary>Average over the flight, for the result.</summary>
    public double Average => time < 1 ? 100 : sum / time;
    public string Mood => Comfort > 85 ? "relaxed" : Comfort > 65 ? "calm" : Comfort > 40 ? "uneasy" : Comfort > 20 ? "frightened" : "panicking";
    public bool Brace { get; private set; }

    double sum, time, g = 1; int touched; bool welcome, seats, signsOff, descent, stay, leave;

    public Passengers(int aircraft, int seed) { Capacity = Seats[aircraft]; Count = (int)(Capacity * (0.72 + new Random(seed * 7 + aircraft).NextDouble() * 0.26)); }

    public void Update(FlightSession f, double dt)
    {
        ref var s = ref f.S; bool air = s.OnGround == 0; double worry = 0;
        if (air)
        {
            g += (s.GLoad - g) * Math.Min(1, dt / 0.4);                             // a single jolt is not a manoeuvre
            worry = Math.Max(0, Math.Abs(s.RollDeg) - 30) * 0.25 + Math.Max(0, Math.Abs(g - 1) - 0.3) * 14 + Math.Max(0, -s.VsFpm - 2800) / 700 + (s.StallWarning != 0 ? 6 : 0);
        }
        bool trouble = f.Radio.Mayday; double ceiling = trouble ? 62 : 100;
        Comfort = Clamp(worry > 0 ? Comfort - worry * dt : Comfort + Clamp(ceiling - Comfort, -1.2, 0.35) * dt, 0, 100);
        if (s.Touchdowns > touched && everUp) { touched = s.Touchdowns; Comfort = Math.Max(0, Comfort - Clamp((-s.TdFpm - 300) / 12, 0, 45)); if (touched == 1 && s.TdFpm > -220) f.Radio.Announce(f, "The passengers applaud the landing"); }
        everUp |= air && s.WheelAgl > 30;
        sum += Comfort * dt; time += dt;
        Brace = trouble && air && s.WheelAgl < 200 && f.Nav.Ils;
        if (f.Rings.Length > 0) return;

        void Once(ref bool said, bool now, string text) { if (said || !now) return; said = true; f.Radio.Announce(f, text); }
        Once(ref welcome, f.Stage is Stage.Gate or Stage.Pushback && f.Boarded > 0.97, $"Boarding complete, {Count} passengers. Welcome aboard");
        Once(ref seats, f.AtDeparture && (f.Stage == Stage.Flying || f.Radio.TakeoffCleared) && !everUp, "Cabin crew, seats for take-off");
        Once(ref signsOff, f.Route != null && air && s.Y > 3500 && !trouble, "The seat belt signs are off");
        Once(ref descent, f.Route != null && f.Leg > 1 && air && f.DistanceToGoNm < 60, "We are descending. Please fasten your seat belts");
        if (Brace && !braced) { braced = true; f.Radio.Announce(f, "Brace, brace, brace"); }
        Once(ref stay, f.Stage == Stage.TaxiIn, $"Welcome to {f.Destination.Name.Split(',')[0]}. Please stay seated until we stop");
        Once(ref leave, f.Stage == Stage.Parked, "Doors open. Thank you for flying with us");
    }
    bool everUp, braced;
}
