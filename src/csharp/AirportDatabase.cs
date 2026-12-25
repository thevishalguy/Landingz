using static Landingz.Units;

namespace Landingz;

public enum Surface { Asphalt, Icy, ShortStrip, Carrier }
public enum TerrainKind { Plains, Hills, Coastal, Island, Mountain, Ocean }
public enum Sky { Clear, Rain, Storm, Fog, Snow, Ash }

/// <summary>Wind is stored relative to the landing runway so scenarios read naturally.</summary>
public record Weather(Sky Sky, bool Night = false, double Headwind = 5, double CrosswindFromRight = 0,
                      double Turbulence = 0.4, double VisibilityM = 0)
{
    public double Visibility => VisibilityM > 0 ? VisibilityM : Sky switch
    {
        Sky.Rain => 12000, Sky.Storm => 7000, Sky.Fog => 900, Sky.Snow => 6000, Sky.Ash => 14000, _ => 60000
    };
    public string Label => (Night ? "Night, " : "") + Sky.ToString().ToLowerInvariant();
}

public record Airport(string Code, string Name, double Lat, double Lon, double ElevFt, double HeadingDeg,
                      double LengthFt, Surface Surface, TerrainKind Terrain, Weather Weather,
                      double GlideDeg = 3.0, double BendDeg = 0, double BendNm = 3.2, int Painted = 0)
{
    public double Elev => ElevFt * Ft;
    public double Length => LengthFt * Ft;
    public double Width => Surface switch { Surface.Carrier => 76, Surface.ShortStrip => 45, _ => 60 };
    public int RunwayNumber => Painted > 0 ? Painted : (int)Math.Round(HeadingDeg / 10.0 + 35) % 36 + 1;     // painted from the compass, which can differ from true north
    public string Runway => $"{RunwayNumber:00}";
    /// <summary>Hours ahead of UTC, standard time.</summary>
    public double UtcOffset => AirportDatabase.Zones.TryGetValue(Code, out double h) ? h : Math.Round(Lon / 15);
    /// <summary>Glideslope aiming point past the threshold; short fields aim earlier.</summary>
    public double Aim => Surface == Surface.Carrier ? 75 : Math.Min(300, Length * 0.13);
    /// <summary>End of the legal touchdown zone, measured from the threshold.</summary>
    public double TouchdownZone => Surface == Surface.Carrier ? 230 : Clamp(Length * 0.4, 150, 1200);
    public double BrakeMuScale => Surface == Surface.Icy ? 0.32 : Weather.Sky is Sky.Rain or Sky.Storm ? 0.72 : 1.0;
    public double SideMu => Surface == Surface.Icy ? 0.18 : Weather.Sky is Sky.Rain or Sky.Storm ? 0.42 : 0.6;

    public (double x, double z) ToWorld(double along, double lateral)
    {
        double h = HeadingDeg * Deg, s = Math.Sin(h), c = Math.Cos(h);
        return (along * s + lateral * c, -along * c + lateral * s);
    }
    public (double along, double lateral) ToRunway(double x, double z)
    {
        double h = HeadingDeg * Deg, s = Math.Sin(h), c = Math.Cos(h);
        return (x * s - z * c, x * c + z * s);
    }
}

public static class AirportDatabase
{
    static readonly Weather Fair = new(Sky.Clear);

    public static readonly Airport[] All =
    {
        new("TRZ", "Tiruchirappalli", 10.7654, 78.7097, 288, 89, 8136, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 6, CrosswindFromRight: 4)),
        new("SIN", "Singapore Changi", 1.3502, 103.9940, 22, 23, 13123, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Rain, Headwind: 6, Turbulence: 0.8)),
        new("DXB", "Dubai International", 25.2528, 55.3644, 62, 120, 14108, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 8, VisibilityM: 25000)),
        new("LHR", "London Heathrow", 51.4706, -0.4619, 83, 270, 12799, Surface.Asphalt, TerrainKind.Plains, new(Sky.Rain, Headwind: 12, CrosswindFromRight: -6, Turbulence: 0.8)),
        new("JFK", "New York John F. Kennedy", 40.6398, -73.7789, 13, 314, 14511, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Clear, Headwind: 10, CrosswindFromRight: 7)),
        new("HND", "Tokyo Haneda", 35.5523, 139.7800, 21, 337, 11024, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Clear, Night: true, Headwind: 7)),
        new("SXM", "Princess Juliana, Sint Maarten", 18.0410, -63.1089, 13, 96, 7546, Surface.Asphalt, TerrainKind.Island, new(Sky.Clear, Headwind: 14)),
        new("PBH", "Paro Valley", 27.4032, 89.4246, 7364, 153, 7431, Surface.Asphalt, TerrainKind.Mountain, new(Sky.Clear, Headwind: 6, Turbulence: 0.8), BendDeg: 35, BendNm: 2.8),
        new("INN", "Innsbruck", 47.2602, 11.3440, 1907, 256, 6562, Surface.Asphalt, TerrainKind.Mountain, new(Sky.Clear, Headwind: 5, CrosswindFromRight: 8, Turbulence: 1.0), 3.5),
        new("LCY", "London City", 51.5053, 0.0553, 19, 273, 4948, Surface.ShortStrip, TerrainKind.Plains, new(Sky.Clear, Headwind: 10), 5.5),
        new("GIB", "Gibraltar", 36.1512, -5.3497, 15, 87, 5825, Surface.Asphalt, TerrainKind.Island, new(Sky.Clear, Headwind: 8, CrosswindFromRight: 12, Turbulence: 1.2)),
        new("LUK", "Lukla (Tenzing-Hillary)", 27.6869, 86.7297, 9334, 60, 1729, Surface.ShortStrip, TerrainKind.Mountain, new(Sky.Clear, Headwind: 4, Turbulence: 0.8), 4.5),
        new("ANC", "Anchorage Ted Stevens", 61.1743, -149.9962, 151, 73, 12400, Surface.Icy, TerrainKind.Coastal, new(Sky.Snow, Headwind: 8)),
        new("HKG", "Hong Kong", 22.3080, 113.9185, 28, 73, 12467, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Rain, Headwind: 8, CrosswindFromRight: 8, Turbulence: 1.0)),
        new("SYD", "Sydney Kingsford Smith", -33.9461, 151.1772, 21, 155, 12999, Surface.Asphalt, TerrainKind.Coastal, Fair),
        new("LAX", "Los Angeles", 33.9425, -118.4081, 125, 263, 11095, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, VisibilityM: 20000), Painted: 25),
        new("SAN", "San Diego", 32.7336, -117.1897, 17, 286, 9401, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 7, CrosswindFromRight: 2), Painted: 27),
        new("SFO", "San Francisco", 37.6189, -122.3750, 13, 298, 11870, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Fog, Headwind: 8, VisibilityM: 3500), Painted: 28),
        new("CDG", "Paris Charles de Gaulle", 49.0128, 2.5500, 392, 265, 13829, Surface.Asphalt, TerrainKind.Plains, Fair),
        new("DEL", "Delhi Indira Gandhi", 28.5665, 77.1031, 777, 284, 12500, Surface.Asphalt, TerrainKind.Plains, new(Sky.Fog, Headwind: 3, VisibilityM: 2500)),
        new("BOM", "Mumbai", 19.0887, 72.8679, 39, 270, 11302, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Rain, Headwind: 10, CrosswindFromRight: -8, Turbulence: 1.0)),
        new("GRU", "Sao Paulo Guarulhos", -23.4356, -46.4731, 2461, 95, 12139, Surface.Asphalt, TerrainKind.Hills, Fair),
        new("JNB", "Johannesburg", -26.1392, 28.2460, 5558, 34, 14495, Surface.Asphalt, TerrainKind.Hills, new(Sky.Storm, Headwind: 8, Turbulence: 1.2)),
        new("HNL", "Honolulu", 21.3245, -157.9251, 13, 80, 12312, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Clear, Headwind: 10, CrosswindFromRight: -4)),
        new("NAN", "Nadi, Fiji", -17.7554, 177.4431, 59, 23, 10739, Surface.Asphalt, TerrainKind.Coastal, Fair),
        new("AKL", "Auckland", -37.0082, 174.7850, 23, 53, 11926, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Clear, Headwind: 9, CrosswindFromRight: 4)),
        new("IPC", "Easter Island", -27.1648, -109.4219, 227, 100, 10827, Surface.Asphalt, TerrainKind.Coastal, Fair),
        new("SCL", "Santiago", -33.3930, -70.7858, 1555, 174, 12303, Surface.Asphalt, TerrainKind.Hills, Fair),
        new("ASI", "Ascension Island", -7.9696, -14.3937, 278, 134, 10019, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Clear, Headwind: 10)),
        new("LPB", "La Paz El Alto", -16.5133, -68.1923, 13325, 96, 13123, Surface.Asphalt, TerrainKind.Hills, Fair),
        new("KEF", "Reykjavik Keflavik", 63.9850, -22.6056, 171, 100, 10056, Surface.Icy, TerrainKind.Coastal, new(Sky.Snow, Headwind: 18, CrosswindFromRight: 8, Turbulence: 1.2)),
        // shortcut: Bangkok, Amsterdam and Miami lie lower than the 15 ft given here, because lower ground is drawn as beach; change it when the shader can tell them apart
        new("MAA", "Chennai", 12.9869, 80.1582, 52, 70, 12001, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 7, CrosswindFromRight: 3)),
        new("BLR", "Bengaluru Kempegowda", 13.2005, 77.6880, 3000, 91, 13123, Surface.Asphalt, TerrainKind.Hills, Fair),
        new("HYD", "Hyderabad", 17.2318, 78.4100, 2024, 91, 13976, Surface.Asphalt, TerrainKind.Hills, Fair),
        new("CCU", "Kolkata", 22.6405, 88.4480, 16, 7, 11900, Surface.Asphalt, TerrainKind.Plains, new(Sky.Rain, Headwind: 6, Turbulence: 0.8)),
        new("COK", "Kochi", 10.1518, 76.3860, 30, 89, 11155, Surface.Asphalt, TerrainKind.Plains, new(Sky.Rain, Headwind: 7)),
        new("CMB", "Colombo Bandaranaike", 7.1692, 79.8743, 30, 40, 10991, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Clear, Headwind: 8, CrosswindFromRight: -4)),
        new("DOH", "Doha Hamad", 25.2535, 51.6300, 13, 338, 15912, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Clear, Headwind: 9, VisibilityM: 25000)),
        new("KUL", "Kuala Lumpur", 2.7290, 101.7300, 69, 324, 13530, Surface.Asphalt, TerrainKind.Plains, new(Sky.Rain, Headwind: 5, Turbulence: 0.8)),
        new("BKK", "Bangkok Suvarnabhumi", 13.6575, 100.7555, 15, 13, 13123, Surface.Asphalt, TerrainKind.Plains, Fair),
        new("CGK", "Jakarta", -6.1440, 106.6400, 34, 70, 12008, Surface.Asphalt, TerrainKind.Plains, new(Sky.Rain, Headwind: 5)),
        new("MNL", "Manila", 14.5000, 121.0045, 75, 59, 12261, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 8, CrosswindFromRight: 5)),
        new("ICN", "Seoul Incheon", 37.4440, 126.4500, 23, 325, 12303, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Fog, Headwind: 4, VisibilityM: 3500), Painted: 33),
        new("PEK", "Beijing Capital", 40.0580, 116.6000, 116, 352, 12467, Surface.Asphalt, TerrainKind.Plains, Fair, Painted: 36),
        new("PVG", "Shanghai Pudong", 31.1270, 121.8170, 13, 342, 13123, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Rain, Headwind: 9), Painted: 35),
        new("FRA", "Frankfurt", 50.0451, 8.5870, 364, 250, 13123, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 8)),
        new("AMS", "Amsterdam Schiphol", 52.2890, 4.7374, 15, 58, 11483, Surface.Asphalt, TerrainKind.Plains, new(Sky.Rain, Headwind: 14, CrosswindFromRight: -7, Turbulence: 0.9)),
        new("MAD", "Madrid Barajas", 40.4557, -3.5460, 1998, 322, 13084, Surface.Asphalt, TerrainKind.Hills, Fair),
        new("FCO", "Rome Fiumicino", 41.8458, 12.2616, 15, 162, 12795, Surface.Asphalt, TerrainKind.Plains, Fair),
        new("IST", "Istanbul", 41.2560, 28.7640, 325, 354, 13451, Surface.Asphalt, TerrainKind.Hills, new(Sky.Clear, Headwind: 12, CrosswindFromRight: 6)),
        new("ZRH", "Zurich", 47.4757, 8.5358, 1416, 155, 12139, Surface.Icy, TerrainKind.Hills, new(Sky.Snow, Headwind: 5), Painted: 16),
        new("ATL", "Atlanta", 33.6347, -84.4080, 1026, 270, 12390, Surface.Asphalt, TerrainKind.Plains, Fair),
        new("ORD", "Chicago O'Hare", 41.9690, -87.8800, 672, 270, 13000, Surface.Icy, TerrainKind.Plains, new(Sky.Snow, Headwind: 14, CrosswindFromRight: 6, Turbulence: 0.9), Painted: 28),
        new("DEN", "Denver", 39.8410, -104.6970, 5431, 0, 16000, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 10, Turbulence: 1.0), Painted: 34),
        new("MIA", "Miami", 25.7870, -80.3130, 15, 87, 13016, Surface.Asphalt, TerrainKind.Plains, new(Sky.Storm, Headwind: 8, Turbulence: 1.1)),
        new("YYZ", "Toronto Pearson", 43.6880, -79.6180, 569, 227, 11120, Surface.Icy, TerrainKind.Plains, new(Sky.Snow, Headwind: 9)),
        new("YVR", "Vancouver", 49.1880, -123.1600, 14, 279, 11500, Surface.Asphalt, TerrainKind.Coastal, new(Sky.Rain, Headwind: 7), Painted: 26),
        new("MEX", "Mexico City", 19.4270, -99.0880, 7316, 58, 12966, Surface.Asphalt, TerrainKind.Hills, new(Sky.Clear, Headwind: 6, VisibilityM: 18000), Painted: 5),
        new("EZE", "Buenos Aires Ezeiza", -34.8180, -58.5540, 67, 99, 10827, Surface.Asphalt, TerrainKind.Plains, Fair, Painted: 11),
        new("CAI", "Cairo", 30.1100, 31.3900, 382, 50, 13124, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 9, VisibilityM: 22000)),
        new("NBO", "Nairobi Jomo Kenyatta", -1.3290, 36.9100, 5330, 58, 13507, Surface.Asphalt, TerrainKind.Hills, Fair),
        new("CPT", "Cape Town", -33.9790, 18.6060, 151, 345, 10502, Surface.Asphalt, TerrainKind.Hills, new(Sky.Clear, Headwind: 16, CrosswindFromRight: 7, Turbulence: 1.0), Painted: 1),
        new("MEL", "Melbourne Tullamarine", -37.6890, 144.8420, 434, 351, 12001, Surface.Asphalt, TerrainKind.Plains, new(Sky.Clear, Headwind: 10, CrosswindFromRight: 5), Painted: 34),
    };

    internal static readonly Dictionary<string, double> Zones = new()
    {
        ["TRZ"] = 5.5, ["SIN"] = 8, ["DXB"] = 4, ["LHR"] = 0, ["JFK"] = -5, ["HND"] = 9, ["SXM"] = -4, ["PBH"] = 6, ["INN"] = 1, ["LCY"] = 0, ["GIB"] = 1, ["LUK"] = 5.75, ["ANC"] = -9, ["HKG"] = 8, ["SYD"] = 10, ["LAX"] = -8,
        ["SAN"] = -8, ["SFO"] = -8, ["CDG"] = 1, ["DEL"] = 5.5, ["BOM"] = 5.5, ["GRU"] = -3, ["JNB"] = 2, ["HNL"] = -10, ["NAN"] = 12, ["AKL"] = 12, ["IPC"] = -6, ["SCL"] = -4, ["ASI"] = 0, ["LPB"] = -4, ["KEF"] = 0,
        ["MAA"] = 5.5, ["BLR"] = 5.5, ["HYD"] = 5.5, ["CCU"] = 5.5, ["COK"] = 5.5, ["CMB"] = 5.5, ["DOH"] = 3, ["KUL"] = 8, ["BKK"] = 7, ["CGK"] = 7, ["MNL"] = 8, ["ICN"] = 9, ["PEK"] = 8, ["PVG"] = 8, ["FRA"] = 1, ["AMS"] = 1, ["MAD"] = 1, ["FCO"] = 1, ["IST"] = 3, ["ZRH"] = 1, ["ATL"] = -5, ["ORD"] = -6, ["DEN"] = -7, ["MIA"] = -5, ["YYZ"] = -5, ["YVR"] = -8, ["MEX"] = -6, ["EZE"] = -3, ["CAI"] = 2, ["NBO"] = 3, ["CPT"] = 2, ["MEL"] = 10
    };

    public static Airport Get(string code) => All.First(a => a.Code == code);

    /// <summary>Heuristic landing distance (ft) for the length warning: air run plus braked roll with a 1.3 margin.</summary>
    public static double LandingDistanceFt(AircraftProfile ac, Airport ap)
    {
        // true airspeed grows as density falls
        double v = ac.ApproachKts * Kt * Math.Pow(1 - 2.25577e-5 * ap.Elev, -2.128);
        double decel = 9.81 * ac.BrakeMu * ap.BrakeMuScale * 0.75 + 1.1;
        return (ap.Aim + v * v / (2 * decel)) * 1.3 / Ft;
    }

    public static string? LengthWarning(AircraftProfile ac, Airport ap)
    {
        double need = LandingDistanceFt(ac, ap);
        return need > ap.LengthFt ? $"{ap.Code} runway is {ap.LengthFt:N0} ft; this aircraft wants about {Math.Round(need / 100) * 100:N0} ft" : null;
    }
}
