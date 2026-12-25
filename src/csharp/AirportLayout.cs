namespace Landingz;

public enum Terminal { Small, Linear, Piers, Satellites, Crescent }
public enum Biome { Temperate, Tropical, Dry, Desert, Alpine, Highland, Snow }

/// <summary>Another runway of the same airport, in the frame of the runway the game lands on: metres past our threshold,
/// metres right of our centreline, and degrees clockwise from our heading.</summary>
public record Strip(double Along, double Lateral, double Turn, double Length, double Width, string Near, string Far);

/// <summary>
/// Ground plan of one airport. Runway counts, spacing, crossing angles, terminal side and nearby water follow the real
/// airports in simplified form; individual buildings are not surveyed.
/// Side is -1 when the terminals are left of the landing direction, +1 when they are right.
/// </summary>
public record Layout(int Side, Terminal Style, int Gates, Biome Biome)
{
    public Strip[] Strips = Array.Empty<Strip>();
    /// <summary>Terminal position: fraction of our runway length, and metres from our centreline to the terminal face.</summary>
    public double TermAt = 0.5, TermFace = 420;
    public double TowerH = 60;
    /// <summary>Open water beyond these distances from the centreline or the far end; 0 means none.</summary>
    public double SeaLeft, SeaRight, SeaFar;
    /// <summary>Width of the water on the right before land returns; 0 means open sea.</summary>
    public double RightStrait;
    public double Relief = 1, Urban = 0.5;
    public double ParcelX = 256, ParcelZ = 128;     // typical field size; powers of two so the pattern repeats cleanly
    public bool Taxiway = true, Docks, RoadCrossing;

    /// <summary>Rectangle that must be level: every runway, plus the terminal area.</summary>
    public (double a0, double a1, double l0, double l1) Extent(double length)
    {
        double a0 = 0, a1 = length, l0 = -60, l1 = 60;
        void Add(double a, double l) { a0 = Math.Min(a0, a); a1 = Math.Max(a1, a); l0 = Math.Min(l0, l); l1 = Math.Max(l1, l); }
        foreach (var s in Strips)
        {
            double t = s.Turn * Units.Deg;
            Add(s.Along, s.Lateral); Add(s.Along + Math.Cos(t) * s.Length, s.Lateral + Math.Sin(t) * s.Length);
        }
        double depth = Style == Terminal.Small ? 90 : 210;
        Add(length * TermAt, Side * (TermFace + depth));
        return (a0 - 60, a1 + 60, l0 - 60, l1 + 60);
    }

    static readonly Dictionary<string, Layout> Known = new()
    {
        ["TRZ"] = new(-1, Terminal.Linear, 7, Biome.Tropical) { TermAt = 0.55, TermFace = 330, TowerH = 42, Urban = 0.45, ParcelX = 128, ParcelZ = 64 },
        ["SIN"] = new(-1, Terminal.Piers, 34, Biome.Tropical) { TermAt = 0.45, TermFace = 900, TowerH = 78, SeaRight = 1500, Urban = 0.6,
            Strips = new Strip[] { new(-250, -1640, 0, 4000, 60, "02L", "20R") } },
        ["DXB"] = new(1, Terminal.Linear, 26, Biome.Desert) { TermAt = 0.5, TermFace = 480, TowerH = 87, Urban = 0.75,
            Strips = new Strip[] { new(-500, -385, 0, 4350, 60, "12L", "30R") } },
        ["LHR"] = new(1, Terminal.Satellites, 36, Biome.Temperate) { TermAt = 0.45, TermFace = 760, TowerH = 87, Urban = 0.7,
            Strips = new Strip[] { new(-30, 1414, 0, 3902, 50, "27R", "09L") } },
        ["JFK"] = new(1, Terminal.Crescent, 34, Biome.Temperate) { TermAt = 0.50, TermFace = 900, TowerH = 98, SeaLeft = 520, Urban = 0.7,
            Strips = new Strip[] { new(300, 2050, 0, 3048, 60, "31R", "13L"), new(600, 2150, -90, 2560, 60, "22R", "04L") } },
        ["HND"] = new(-1, Terminal.Linear, 34, Biome.Temperate) { TermAt = 0.42, TermFace = 640, TowerH = 116, SeaRight = 560, Urban = 0.85,
            Strips = new Strip[] { new(400, -1700, 0, 3000, 60, "34L", "16R"), new(3100, -1700, 67, 1600, 60, "04", "22") } },
        ["SXM"] = new(1, Terminal.Linear, 6, Biome.Tropical) { TermAt = 0.55, TermFace = 260, TowerH = 36, SeaLeft = 420, Urban = 0.5, Taxiway = false },
        ["PBH"] = new(-1, Terminal.Small, 4, Biome.Alpine) { TermAt = 0.45, TermFace = 170, TowerH = 18, Urban = 0.12, Taxiway = false, ParcelX = 64, ParcelZ = 32 },
        ["INN"] = new(1, Terminal.Small, 6, Biome.Alpine) { TermAt = 0.45, TermFace = 260, TowerH = 34, Urban = 0.45, ParcelX = 128, ParcelZ = 64 },
        ["LCY"] = new(-1, Terminal.Linear, 8, Biome.Temperate) { TermAt = 0.35, TermFace = 175, TowerH = 50, Urban = 0.95, Taxiway = false, Docks = true },
        ["GIB"] = new(-1, Terminal.Small, 5, Biome.Dry) { TermAt = 0.35, TermFace = 190, TowerH = 28, Urban = 0.6, Taxiway = false, RoadCrossing = true },
        ["LUK"] = new(1, Terminal.Small, 3, Biome.Alpine) { TermAt = 0.86, TermFace = 70, TowerH = 9, Urban = 0.1, Taxiway = false, ParcelX = 64, ParcelZ = 32 },
        ["ANC"] = new(-1, Terminal.Piers, 22, Biome.Snow) { TermAt = 0.6, TermFace = 640, TowerH = 50, Urban = 0.35,
            Strips = new Strip[] { new(300, -213, 0, 3231, 45, "07L", "25R") } },
        ["HKG"] = new(-1, Terminal.Piers, 36, Biome.Tropical) { TermAt = 0.45, TermFace = 620, TowerH = 88, SeaRight = 480, RightStrait = 700, SeaLeft = 2100, SeaFar = 700, Relief = 2.2, Urban = 0.3,
            Strips = new Strip[] { new(100, -1525, 0, 3800, 60, "07L", "25R") } },
        ["SYD"] = new(1, Terminal.Piers, 22, Biome.Dry) { TermAt = 0.42, TermFace = 420, TowerH = 43, SeaFar = 260, Urban = 0.8,
            Strips = new Strip[] { new(1500, -1037, 0, 2438, 45, "16L", "34R"), new(1100, 500, -93, 2530, 45, "07", "25") } },
        ["LAX"] = new(1, Terminal.Piers, 40, Biome.Dry) { TermAt = 0.45, TermFace = 660, TowerH = 84, SeaFar = 900, Urban = 0.95,
            Strips = new Strip[] { new(-150, 244, 0, 3939, 45, "25R", "07L"), new(200, 1360, 0, 3318, 45, "24L", "06R"), new(300, 1575, 0, 2721, 45, "24R", "06L") } },
        ["SAN"] = new(-1, Terminal.Linear, 19, Biome.Dry) { TermAt = 0.45, TermFace = 440, TowerH = 45, SeaLeft = 1100, SeaFar = 1700, Urban = 0.95, ParcelX = 128, ParcelZ = 64 },
        ["SFO"] = new(-1, Terminal.Crescent, 32, Biome.Dry) { TermAt = 0.74, TermFace = 760, TowerH = 67, SeaRight = 420, Urban = 0.7,
            Strips = new Strip[] { new(0, -229, 0, 3469, 60, "28L", "10R"), new(1500, -1500, 90, 1950, 60, "01L", "19R"), new(1290, -1500, 90, 2150, 60, "01R", "19L") } },
        ["CDG"] = new(1, Terminal.Crescent, 36, Biome.Temperate) { TermAt = 0.5, TermFace = 640, TowerH = 80, Urban = 0.35, ParcelX = 512, ParcelZ = 256,
            Strips = new Strip[] { new(500, -380, 0, 2700, 60, "26L", "08R") } },
        ["DEL"] = new(-1, Terminal.Piers, 36, Biome.Dry) { TermAt = 0.45, TermFace = 760, TowerH = 102, Urban = 0.7,
            Strips = new Strip[] { new(-200, -1950, 0, 4430, 60, "29", "11") } },
        ["BOM"] = new(1, Terminal.Crescent, 28, Biome.Tropical) { TermAt = 0.28, TermFace = 520, TowerH = 84, Urban = 1.0,
            Strips = new Strip[] { new(1500, 1150, -130, 2871, 45, "14", "32") } },
        ["HNL"] = new(-1, Terminal.Piers, 26, Biome.Tropical) { TermAt = 0.55, TermFace = 520, TowerH = 60, SeaRight = 2400, Urban = 0.7,
            Strips = new Strip[] { new(1200, 1990, 0, 3658, 60, "08R", "26L") } },
        ["NAN"] = new(1, Terminal.Linear, 8, Biome.Tropical) { TermAt = 0.45, TermFace = 380, TowerH = 28, SeaLeft = 1100, Urban = 0.2, ParcelX = 128, ParcelZ = 64 },
        ["AKL"] = new(-1, Terminal.Linear, 18, Biome.Temperate) { TermAt = 0.55, TermFace = 560, TowerH = 40, SeaRight = 420, Urban = 0.3, ParcelX = 128, ParcelZ = 64 },
        ["IPC"] = new(-1, Terminal.Small, 3, Biome.Dry) { TermAt = 0.35, TermFace = 210, TowerH = 14, SeaFar = 300, Urban = 0.1, Taxiway = false },
        ["SCL"] = new(1, Terminal.Piers, 24, Biome.Dry) { TermAt = 0.5, TermFace = 620, TowerH = 65, Urban = 0.4,
            Strips = new Strip[] { new(-300, 1580, 0, 3800, 60, "17R", "35L") } },
        ["ASI"] = new(1, Terminal.Small, 2, Biome.Desert) { TermAt = 0.6, TermFace = 230, TowerH = 14, Urban = 0.05, Taxiway = false },
        ["GRU"] = new(-1, Terminal.Piers, 28, Biome.Tropical) { TermAt = 0.45, TermFace = 460, TowerH = 45, Urban = 0.7,
            Strips = new Strip[] { new(450, 375, 0, 3000, 45, "10R", "28L") } },
        ["JNB"] = new(1, Terminal.Piers, 28, Biome.Dry) { TermAt = 0.55, TermFace = 620, TowerH = 60, Urban = 0.6, ParcelX = 512, ParcelZ = 256,
            Strips = new Strip[] { new(600, 1900, 0, 3405, 60, "03R", "21L") } },
        ["LPB"] = new(1, Terminal.Linear, 7, Biome.Highland) { TermAt = 0.55, TermFace = 380, TowerH = 40, Urban = 0.6 },
        ["KEF"] = new(-1, Terminal.Linear, 14, Biome.Snow) { TermAt = 0.55, TermFace = 700, TowerH = 40, Urban = 0.15,
            Strips = new Strip[] { new(1900, 1250, -90, 3054, 60, "01", "19") } },
        ["MAA"] = new(1, Terminal.Linear, 16, Biome.Tropical) { TermAt = 0.45, TermFace = 420, TowerH = 48, Urban = 0.9, ParcelX = 128, ParcelZ = 64 },
        ["BLR"] = new(1, Terminal.Piers, 26, Biome.Tropical) { TermAt = 0.5, TermFace = 560, TowerH = 68, Urban = 0.3, ParcelX = 128, ParcelZ = 64,
            Strips = new Strip[] { new(200, 1760, 0, 4000, 45, "09R", "27L") } },
        ["HYD"] = new(-1, Terminal.Linear, 20, Biome.Dry) { TermAt = 0.5, TermFace = 560, TowerH = 75, Urban = 0.25 },
        ["CCU"] = new(-1, Terminal.Linear, 18, Biome.Tropical) { TermAt = 0.4, TermFace = 640, TowerH = 57, Urban = 0.85, ParcelX = 128, ParcelZ = 64,
            Strips = new Strip[] { new(200, -235, 0, 3190, 46, "01L", "19R") } },
        ["COK"] = new(-1, Terminal.Linear, 10, Biome.Tropical) { TermAt = 0.5, TermFace = 360, TowerH = 40, Urban = 0.35, ParcelX = 128, ParcelZ = 64 },
        ["CMB"] = new(1, Terminal.Linear, 12, Biome.Tropical) { TermAt = 0.45, TermFace = 380, TowerH = 40, Urban = 0.4, ParcelX = 128, ParcelZ = 64 },
        ["DOH"] = new(-1, Terminal.Crescent, 34, Biome.Desert) { TermAt = 0.5, TermFace = 760, TowerH = 85, SeaRight = 700, Urban = 0.4,
            Strips = new Strip[] { new(600, -2000, 0, 4250, 60, "34L", "16R") } },
        ["KUL"] = new(-1, Terminal.Satellites, 34, Biome.Tropical) { TermAt = 0.5, TermFace = 760, TowerH = 130, Urban = 0.2,
            Strips = new Strip[] { new(-200, -2050, 0, 4056, 60, "32L", "14R") } },
        ["BKK"] = new(-1, Terminal.Piers, 38, Biome.Tropical) { TermAt = 0.5, TermFace = 760, TowerH = 132, Urban = 0.6, ParcelX = 128, ParcelZ = 64,
            Strips = new Strip[] { new(300, -2200, 0, 3700, 60, "01L", "19R") } },
        ["CGK"] = new(-1, Terminal.Crescent, 30, Biome.Tropical) { TermAt = 0.5, TermFace = 760, TowerH = 70, Urban = 0.6, ParcelX = 128, ParcelZ = 64,
            Strips = new Strip[] { new(-200, -2400, 0, 3600, 60, "07L", "25R") } },
        ["MNL"] = new(1, Terminal.Linear, 22, Biome.Tropical) { TermAt = 0.45, TermFace = 440, TowerH = 46, Urban = 1.0, ParcelX = 128, ParcelZ = 64 },
        ["ICN"] = new(1, Terminal.Crescent, 36, Biome.Temperate) { TermAt = 0.5, TermFace = 760, TowerH = 100, SeaLeft = 900, Urban = 0.25,
            Strips = new Strip[] { new(0, -400, 0, 3750, 60, "33R", "15L") } },
        ["PEK"] = new(-1, Terminal.Satellites, 36, Biome.Temperate) { TermAt = 0.5, TermFace = 700, TowerH = 98, Urban = 0.7,
            Strips = new Strip[] { new(100, -1960, 0, 3200, 50, "36L", "18R") } },
        ["PVG"] = new(-1, Terminal.Linear, 34, Biome.Temperate) { TermAt = 0.5, TermFace = 760, TowerH = 85, SeaRight = 1200, Urban = 0.35, ParcelX = 128, ParcelZ = 64,
            Strips = new Strip[] { new(0, -2260, 0, 4000, 60, "35L", "17R") } },
        ["FRA"] = new(1, Terminal.Piers, 40, Biome.Temperate) { TermAt = 0.45, TermFace = 640, TowerH = 70, Urban = 0.6,
            Strips = new Strip[] { new(0, -518, 0, 4000, 45, "25L", "07R") } },
        ["AMS"] = new(-1, Terminal.Piers, 40, Biome.Temperate) { TermAt = 0.6, TermFace = 560, TowerH = 101, Urban = 0.5, ParcelX = 512, ParcelZ = 128 },
        ["MAD"] = new(1, Terminal.Satellites, 36, Biome.Dry) { TermAt = 0.5, TermFace = 760, TowerH = 71, Urban = 0.5, ParcelX = 512, ParcelZ = 256 },
        ["FCO"] = new(-1, Terminal.Piers, 28, Biome.Dry) { TermAt = 0.55, TermFace = 640, TowerH = 56, SeaRight = 2600, Urban = 0.35 },
        ["IST"] = new(-1, Terminal.Piers, 40, Biome.Dry) { TermAt = 0.5, TermFace = 760, TowerH = 90, Urban = 0.2,
            Strips = new Strip[] { new(200, -2100, 0, 3750, 60, "34L", "16R") } },
        ["ZRH"] = new(-1, Terminal.Piers, 22, Biome.Temperate) { TermAt = 0.4, TermFace = 520, TowerH = 60, Urban = 0.6, ParcelX = 128, ParcelZ = 128 },
        ["ATL"] = new(1, Terminal.Satellites, 40, Biome.Temperate) { TermAt = 0.5, TermFace = 760, TowerH = 121, Urban = 0.7,
            Strips = new Strip[] { new(0, -320, 0, 2743, 45, "27L", "09R") } },
        ["ORD"] = new(-1, Terminal.Piers, 40, Biome.Temperate) { TermAt = 0.5, TermFace = 660, TowerH = 79, Urban = 0.9,
            Strips = new Strip[] { new(200, -1960, 0, 3292, 60, "28C", "10C") } },
        ["DEN"] = new(1, Terminal.Satellites, 40, Biome.Dry) { TermAt = 0.5, TermFace = 760, TowerH = 100, Urban = 0.1, ParcelX = 512, ParcelZ = 512,
            Strips = new Strip[] { new(300, 2300, 0, 3658, 45, "35L", "17R") } },
        ["MIA"] = new(-1, Terminal.Piers, 36, Biome.Tropical) { TermAt = 0.5, TermFace = 460, TowerH = 100, Urban = 1.0,
            Strips = new Strip[] { new(300, -1560, 0, 3202, 60, "08R", "26L") } },
        ["YYZ"] = new(-1, Terminal.Piers, 32, Biome.Temperate) { TermAt = 0.5, TermFace = 560, TowerH = 75, Urban = 0.8 },
        ["YVR"] = new(1, Terminal.Linear, 24, Biome.Temperate) { TermAt = 0.4, TermFace = 560, TowerH = 45, SeaFar = 1200, Urban = 0.4, ParcelX = 128, ParcelZ = 128,
            Strips = new Strip[] { new(100, 1700, 0, 3030, 60, "26R", "08L") } },
        ["MEX"] = new(-1, Terminal.Linear, 26, Biome.Highland) { TermAt = 0.45, TermFace = 760, TowerH = 55, Urban = 1.0,
            Strips = new Strip[] { new(-80, -305, 0, 3952, 45, "05L", "23R") } },
        ["EZE"] = new(-1, Terminal.Linear, 18, Biome.Temperate) { TermAt = 0.45, TermFace = 460, TowerH = 109, Urban = 0.4 },
        ["CAI"] = new(1, Terminal.Linear, 24, Biome.Desert) { TermAt = 0.5, TermFace = 560, TowerH = 70, Urban = 0.6 },
        ["NBO"] = new(-1, Terminal.Linear, 14, Biome.Dry) { TermAt = 0.45, TermFace = 460, TowerH = 45, Urban = 0.35 },
        ["CPT"] = new(-1, Terminal.Linear, 16, Biome.Dry) { TermAt = 0.45, TermFace = 440, TowerH = 40, Urban = 0.7 },
        ["MEL"] = new(1, Terminal.Piers, 26, Biome.Dry) { TermAt = 0.4, TermFace = 520, TowerH = 75, Urban = 0.4, ParcelX = 512, ParcelZ = 256 },
        ["ICE"] = new(-1, Terminal.Small, 3, Biome.Snow) { TermFace = 260, TowerH = 20, Urban = 0.1 },
        ["IMP"] = new(-1, Terminal.Small, 2, Biome.Snow) { TermFace = 190, TowerH = 16, Urban = 0.05, Taxiway = false },
        ["ISL"] = new(-1, Terminal.Small, 3, Biome.Tropical) { TermFace = 150, TowerH = 14, Urban = 0.15, Taxiway = false },
    };

    public static Layout Of(Airport ap) => Known.TryGetValue(ap.Code, out var l) ? l : new(-1, Terminal.Small, 0, Biome.Temperate) { Taxiway = false };
    public static bool Has(string code) => Known.ContainsKey(code);
}
