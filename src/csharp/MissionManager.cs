using System.Text.Json;
using System.Text.Json.Serialization;
using static Landingz.Units;

namespace Landingz;

public enum Goal { Land, Rings }

/// <summary>Fires when the aircraft is AtNm from the threshold, or AfterSec into the flight (whichever is set).</summary>
public record FailureEvent(Failure Failure, double Param = 0, double AtNm = 0, double AfterSec = 0);

public record Mission(int Id, bool Training, string Name, string Brief, Airport Site, double StartNm, double StartAglFt,
                      FailureEvent[] Failures, double StartKias = 0, double OffsetNm = 0, double ShearAltFt = 0,
                      double ShearKts = 0, double MicroburstMs = 0, double AshBaseFt = 0, double FuelKg = 14000,
                      string Tip = "", Goal Goal = Goal.Land)
{
    public string Key => (Training ? "T" : "N") + Id;
}

public static class Missions
{
    static Airport At(string code, Weather w, Surface? s = null) =>
        AirportDatabase.Get(code) with { Weather = w, Surface = s ?? AirportDatabase.Get(code).Surface };

    static Airport Strip(string code, string name, double lat, double lon, double elevFt, double hdg, double lenFt,
                         Surface s, TerrainKind t, Weather w, double gs = 3, double bend = 0) =>
        new(code, name, lat, lon, elevFt, hdg, lenFt, s, t, w, gs, bend);

    static readonly FailureEvent[] None = Array.Empty<FailureEvent>();
    static FailureEvent[] F(params FailureEvent[] e) => e;

    public static readonly Mission[] All =
    {
        // ---- training ------------------------------------------------------------------------
        new(1, true, "First Flight", "Fly through six rings using pitch, roll and throttle.",
            At("TRZ", new(Sky.Clear, Headwind: 0, Turbulence: 0)), 12, 3000, None, 200, Goal: Goal.Rings,
            Tip: "S/Down raises the nose, W/Up lowers it. A/D roll. Release the keys and the aircraft holds attitude."),
        new(2, true, "ILS Approach", "Calm-air approach. Keep the PAPI at two red, two white.",
            At("SIN", new(Sky.Clear, Headwind: 0, Turbulence: 0)), 6, 0, None,
            Tip: "F for flaps, G for gear. At 40 ft raise the nose gently and close the throttle."),
        new(3, true, "Energy Management", "You are high and fast. Use airbrakes, flaps and gear to get down and slow.",
            At("DXB", new(Sky.Clear, Headwind: 5, Turbulence: 0.2)), 14, 7500, None, 290,
            Tip: "B extends airbrakes. Get below 180 kt before full flaps, and retract the brakes before the flare."),
        new(4, true, "Crosswind", "15 knots from the right. Crab into the wind, then align with the rudder.",
            At("LHR", new(Sky.Clear, Headwind: 4, CrosswindFromRight: 15, Turbulence: 0.6)), 7, 0, None,
            Tip: "Let the nose point into wind. Just before touchdown press Q to swing it onto the centreline."),
        new(5, true, "Single Engine", "The right engine has failed. Balance the yaw with rudder trim.",
            At("JFK", new(Sky.Clear, Headwind: 8, Turbulence: 0.3)), 8, 0, F(new FailureEvent(Failure.EngineFail, 99, AfterSec: 2)),
            Tip: ", and . trim the rudder. Trim until the slip ball is centred, then fly a normal approach."),

        // ---- normal 1-5 ----------------------------------------------------------------------
        new(1, false, "Fire on Two", "Engine fire on approach. Pull the fire handle before it burns through the wing.",
            At("TRZ", new(Sky.Clear, Headwind: 6)), 9, 0, F(new FailureEvent(Failure.EngineFire, 0, AfterSec: 8)), Tip: "1 pulls the fire handle."),
        new(2, false, "Gale at Heathrow", "24 knots straight across the runway, with gusts.",
            At("LHR", new(Sky.Rain, Headwind: 6, CrosswindFromRight: -24, Turbulence: 1.3)), 7, 0, None, Tip: "Expect about ten degrees of crab."),
        new(3, false, "Lights Out", "Night approach. The runway lights fail inside three miles.",
            At("HND", new(Sky.Clear, Night: true, Headwind: 6)), 8, 0, F(new FailureEvent(Failure.RunwayLights, AtNm: 3)), Tip: "The localizer still works. Landing lights pick up the markings late."),
        new(4, false, "Bird Strike", "Birds take out an engine at low altitude.",
            At("SYD", new(Sky.Clear, Headwind: 8)), 6, 0, F(new FailureEvent(Failure.EngineFail, 0, AtNm: 3)), Tip: "Rudder first, then power."),
        new(5, false, "Slow Flaps", "Hydraulic leak. Flaps crawl and the controls are heavy.",
            At("LAX", new(Sky.Clear, Headwind: 6)), 10, 0, F(new FailureEvent(Failure.HydraulicLeak, AfterSec: 5)), Tip: "2 starts the auxiliary pump. Select flaps early."),

        // ---- normal 6-10 ---------------------------------------------------------------------
        new(6, false, "Dead Stick", "All engines have flamed out and will not restart. One chance.",
            At("CDG", new(Sky.Clear, Headwind: 4, Turbulence: 0.2)), 10, 5200, F(new FailureEvent(Failure.FlameoutAll, 0, AfterSec: 1)), 230, Tip: "Stay clean for as long as you can. Gear and full flaps are your brakes."),
        new(7, false, "Stuck Gear", "The landing gear will not extend hydraulically.",
            At("GRU", new(Sky.Clear, Headwind: 6)), 9, 0, F(new FailureEvent(Failure.GearJam, AfterSec: 1)), Tip: "4 releases the gear by gravity. It needs 12 seconds."),
        new(8, false, "Hardover", "The rudder is jammed hard to the right.",
            At("CDG", new(Sky.Clear, Headwind: 5)), 10, 0, F(new FailureEvent(Failure.RudderHardover, AfterSec: 6)), Tip: "2 for the standby pump cuts the deflection. Hold left rudder against the rest."),
        new(9, false, "Shear", "The headwind collapses at 600 feet.",
            At("DXB", new(Sky.Clear, Headwind: 28, Turbulence: 1.2)), 7, 0, None, ShearAltFt: 600, ShearKts: 26, Tip: "Carry extra speed and be ready with full power."),
        new(10, false, "Leaking Tanks", "Fuel is pouring out. Land before the tanks run dry.",
            At("BOM", new(Sky.Clear, Headwind: 6)), 11, 0, F(new FailureEvent(Failure.FuelLeak, 420, AfterSec: 1)), 240, FuelKg: 9000, Tip: "Stay fast until six miles. No go-arounds."),

        // ---- normal 11-15 --------------------------------------------------------------------
        new(11, false, "Valley Turn", "Follow the valley and roll out onto a short final between the ridges.",
            At("PBH", new(Sky.Clear, Headwind: 5, Turbulence: 0.6)), 9, 0, None, Tip: "Slow down before the turn. Start the bank as the course changes."),
        new(12, false, "Black Ice", "Braking action is poor. Use reversers early.",
            Strip("ICE", "Northern Field", 66, -38, 60, 70, 8800, Surface.Icy, TerrainKind.Hills, new(Sky.Snow, Headwind: 6, Turbulence: 0.6)), 7, 0, None, Tip: "Touch down early. Hold R for reversers as soon as the mains are down."),
        new(13, false, "Glass Dark", "Primary flight displays have failed. Fly the PAPI.",
            At("KEF", new(Sky.Clear, Headwind: 10), Surface.Asphalt), 7, 0, F(new FailureEvent(Failure.Instruments, AfterSec: 6)), Tip: "Two red, two white. The standby airspeed and altitude still work."),
        new(14, false, "Loose Cargo", "The load has shifted aft. The nose wants to rise.",
            At("DEL", new(Sky.Clear, Headwind: 5)), 8, 0, F(new FailureEvent(Failure.TrimRunaway, AfterSec: 6)), Tip: "Hold forward pressure with W all the way down. Ease it off to flare."),
        new(15, false, "Microburst", "A thunderstorm cell is dumping air onto the approach path.",
            At("JNB", new(Sky.Storm, Headwind: 8, Turbulence: 1.8)), 8, 0, None, MicroburstMs: 11, Tip: "A sudden headwind means a downdraft is next. Do not cut the power."),

        // ---- normal 16-20 --------------------------------------------------------------------
        new(16, false, "Postage Stamp", "A short island strip with water at both ends.",
            Strip("ISL", "Coral Strip", 17, -62, 16, 100, 5400, Surface.ShortStrip, TerrainKind.Island, new(Sky.Clear, Headwind: 12, Turbulence: 0.6)), 7, 0, None, Tip: "Aim for the first markings. Brakes, reversers and spoilers together."),
        new(17, false, "On Battery", "Total generator failure. The battery lasts seven minutes.",
            At("HKG", new(Sky.Clear, Night: true, Headwind: 6)), 10, 0, F(new FailureEvent(Failure.Electrical, AfterSec: 6)), Tip: "The navigation display is shed. The standby instruments stay alive."),
        new(18, false, "Split Flaps", "One flap jams part-way. The aircraft wants to roll right.",
            At("LAX", new(Sky.Clear, Headwind: 6)), 8, 0, F(new FailureEvent(Failure.AsymFlaps, AfterSec: 3)), Tip: "2 reduces the split. Hold opposite roll and keep the speed up."),
        new(19, false, "Thin Air", "13,325 feet above the sea. True airspeed is far higher than indicated.",
            At("LPB", new(Sky.Clear, Headwind: 4, Turbulence: 0.6)), 8, 0, None, Tip: "Engines respond weakly here. Expect a long landing roll."),
        new(20, false, "Category III", "Fog down to the ground. Fly the needles.",
            At("SFO", new(Sky.Fog, Headwind: 2, Turbulence: 0.1, VisibilityM: 260)), 7, 0, None, Tip: "Trust the ILS. Watch the radio altitude and start the flare at 40 ft."),

        // ---- normal 21-25 --------------------------------------------------------------------
        new(21, false, "Trap", "The only deck in range is a carrier. Catch a wire.",
            Strip("CVN", "Floating Deck", 20, -150, 66, 10, 1150, Surface.Carrier, TerrainKind.Ocean, new(Sky.Clear, Headwind: 24, Turbulence: 0.3), 3.5), 6, 0, None, Tip: "Do not flare much. Put the wheels down in the first third of the deck."),
        new(22, false, "Cascade", "Engine fire, then hydraulics, in a crosswind.",
            At("HKG", new(Sky.Rain, Headwind: 6, CrosswindFromRight: 16, Turbulence: 1.2)), 10, 0,
            F(new FailureEvent(Failure.EngineFire, 0, AfterSec: 8), new FailureEvent(Failure.HydraulicLeak, AfterSec: 25)), Tip: "1, then 2. Then fly."),
        new(23, false, "Struck", "Lightning reboots the avionics in the middle of a storm.",
            At("SIN", new(Sky.Storm, Headwind: 10, CrosswindFromRight: 8, Turbulence: 1.8)), 9, 0, F(new FailureEvent(Failure.Lightning, 45, AfterSec: 15)), Tip: "Hold attitude while the screens come back."),
        new(24, false, "Ash", "Every engine has choked on volcanic ash. Glide clear, then restart.",
            At("KEF", new(Sky.Ash, Headwind: 6, Turbulence: 0.6), Surface.Asphalt), 30, 11500, F(new FailureEvent(Failure.FlameoutAll, 1, AfterSec: 1)), 260, AshBaseFt: 9000, Tip: "Restarts fail inside the cloud. Descend below 9,000 ft, then press 3."),
        new(25, false, "The Impossible Landing", "No engines. Night. Storm. A short, icy runway.",
            Strip("IMP", "Last Chance Field", 58, -30, 40, 200, 7400, Surface.Icy, TerrainKind.Island, new(Sky.Storm, Night: true, Headwind: 22, CrosswindFromRight: 6, Turbulence: 1.2, VisibilityM: 9000)), 9, 5300,
            F(new FailureEvent(Failure.FlameoutAll, 0, AfterSec: 1)), 225, Tip: "No reversers without engines. Touch down early, spoilers up, stand on the brakes."),
    };
}

public sealed class SaveData
{
    /// <summary>Mission key to best star count (1-3).</summary>
    public Dictionary<string, int> Stars { get; set; } = new();
    public bool Assist { get; set; } = true;
    public bool AutoPilot { get; set; }
    public bool FastPace { get; set; } = true;
    public bool Sound { get; set; } = true;
    public bool KeyPanel { get; set; } = true;
    /// <summary>Graphics: 0 low, 1 medium, 2 high; -1 lets the game choose for this PC.</summary>
    public int Quality { get; set; } = -1;
}

/// <summary>Generated at build time, so the trimmed exe needs no reflection.</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SaveData))]
partial class SaveJson : JsonSerializerContext { }

public sealed class MissionManager
{
    readonly string Path;

    SaveData data = new();
    public string? Problem { get; private set; }

    public MissionManager(string? path = null)
    {
        Path = path ?? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Environment.ProcessPath) ?? ".", "save_data.json");
        if (!File.Exists(Path)) return;
        try { data = JsonSerializer.Deserialize(File.ReadAllText(Path), SaveJson.Default.SaveData) ?? new(); data.Stars ??= new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Problem = "save_data.json could not be read; it was kept as save_data.bad.json";
            try { File.Copy(Path, Path.Replace(".json", ".bad.json"), true); } catch (Exception) { Problem = "save_data.json could not be read"; }
        }
    }

    public SaveData Settings => data;
    public int Stars(Mission m) => data.Stars.GetValueOrDefault(m.Key);

    /// <summary>The first mission of each campaign is open; each win opens the next.</summary>
    public bool Unlocked(Mission m) =>
        m.Id == 1 || Missions.All.Any(p => p.Training == m.Training && p.Id == m.Id - 1 && Stars(p) > 0);

    public void Record(Mission m, int stars)
    {
        if (stars <= Stars(m)) return;
        data.Stars[m.Key] = stars;
        Save();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(Path + ".tmp", JsonSerializer.Serialize(data, SaveJson.Default.SaveData));
            File.Move(Path + ".tmp", Path, true);
            Problem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = "Progress could not be saved: " + e.Message; }
    }
}
