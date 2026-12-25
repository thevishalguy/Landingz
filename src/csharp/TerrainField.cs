using static Landingz.Units;

namespace Landingz;

/// <summary>Deterministic height field shared by the physics session and the renderer. Sea level is 0.</summary>
public sealed class TerrainField
{
    public readonly TerrainKind Kind;
    public readonly Airport? Airport;
    public readonly bool Desert, Snow;
    /// <summary>Noise-space offset, so en-route frames can be re-anchored without the ground jumping.</summary>
    public readonly double Ox, Oz;
    const double SeaBed = -30;
    readonly double latSin, latCos;       // bent approach leg direction
    public readonly Layout Plan;
    readonly (double a0, double a1, double l0, double l1) flat;

    public TerrainField(Airport ap)
    {
        Airport = ap; Kind = ap.Terrain; Plan = Layout.Of(ap); flat = Plan.Extent(ap.Length);
        Ox = (ap.Code[0] * 7919 + ap.Code[1] * 104 + ap.Code[2]) * 13.0; Oz = Ox * 0.37;
        Desert = WorldData.IsDesert(ap.Lat, ap.Lon);
        Snow = ap.Surface == Surface.Icy;
        latSin = Math.Sin(ap.BendDeg * Deg); latCos = Math.Cos(ap.BendDeg * Deg);
    }

    static readonly Layout EnRoute = new(-1, Terminal.Small, 0, Biome.Temperate) { Urban = 0.35 };

    /// <summary>En-route ground: rolling land or open ocean depending on the coastline data.</summary>
    public TerrainField(double lat, double lon, double ox, double oz)
    {
        Plan = EnRoute;
        Kind = WorldData.IsLand(lat, lon) ? TerrainKind.Hills : TerrainKind.Ocean;
        Desert = WorldData.IsDesert(lat, lon); Snow = Math.Abs(lat) > 62;
        Ox = ox; Oz = oz;
    }

    static double Hash(int x, int z)
    {
        uint h = (uint)(x * 374761393 + z * 668265263);
        h = (h ^ h >> 13) * 1274126177;
        return (h ^ h >> 16) / 4294967295.0;
    }

    public static double Noise(double x, double z)
    {
        double fx = Math.Floor(x), fz = Math.Floor(z);
        int ix = (int)fx, iz = (int)fz;
        double tx = x - fx, tz = z - fz;
        tx = tx * tx * (3 - 2 * tx); tz = tz * tz * (3 - 2 * tz);
        return Lerp(Lerp(Hash(ix, iz), Hash(ix + 1, iz), tx), Lerp(Hash(ix, iz + 1), Hash(ix + 1, iz + 1), tx), tz);
    }

    static double Fbm(double x, double z, int octaves)
    {
        double sum = 0, amp = 0.5;
        for (int i = 0; i < octaves; i++, x = x * 2.03 + 17, z = z * 2.03 + 31, amp *= 0.5) sum += amp * Noise(x, z);
        return sum;
    }

    static double SegDist(double px, double py, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay, t = Clamp(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy), 0, 1);
        return Math.Sqrt(Math.Pow(px - ax - t * dx, 2) + Math.Pow(py - ay - t * dy, 2));
    }

    /// <summary>Share of farmland, town and woodland at a point; drives ground colour, houses and trees alike.</summary>
    public (double farm, double urban, double wood) LandUse(double nx, double nz)
    {
        if (Kind == TerrainKind.Ocean) return default;
        double u = 0.65 * Noise(nx / 3800 + 3, nz / 3800) + 0.35 * Noise(nx / 1100, nz / 1100 + 7);
        double cut = 0.95 - 0.72 * Plan.Urban;
        double urban = Smooth(cut - 0.05, cut + 0.05, u);
        double wood = Smooth(0.56, 0.64, 0.7 * Noise(nx / 1700 + 9, nz / 1400) + 0.3 * Noise(nx / 420, nz / 420 + 5)) * (1 - urban);
        double farm = Plan.Biome is Biome.Desert or Biome.Snow or Biome.Highland || Desert || Snow ? 0 : (1 - urban) * (1 - wood) * Smooth(0.36, 0.44, Noise(nx / 2600 + 21, nz / 2600) - (Plan.ParcelX < 100 ? 0.14 : 0));
        if (Desert || Plan.Biome == Biome.Desert) wood *= 0.15;
        return (farm, urban, wood);
    }

    double Wobble(double nx, double nz) => (Fbm(nx / 1400, nz / 1400, 3) - 0.44) * 420;

    public double Height(double x, double z)
    {
        double nx = x + Ox, nz = z + Oz, h = Land(x, z, nx, nz);
        if (Airport is not { } ap || (Plan.SeaLeft == 0 && Plan.SeaRight == 0 && Plan.SeaFar == 0)) return h;
        var (a, l) = ap.ToRunway(x, z);
        double w = Math.Max(0, Wobble(nx, nz)), sea = 0;                     // the coast only ever moves away from the airfield
        if (Plan.SeaLeft > 0) sea = Math.Max(sea, Smooth(0, 90, -l - Plan.SeaLeft - w));
        if (Plan.SeaRight > 0) sea = Math.Max(sea, Smooth(0, 90, l - Plan.SeaRight - w) * (Plan.RightStrait > 0 ? 1 - Smooth(0, 200, l - Plan.SeaRight - Plan.RightStrait - w) : 1));
        if (Plan.SeaFar > 0) sea = Math.Max(sea, Smooth(0, 90, a - ap.Length - Plan.SeaFar - w));
        return Lerp(h, SeaBed, sea);
    }

    double Land(double x, double z, double nx, double nz)
    {
        if (Airport is not { } ap)
            return Kind == TerrainKind.Ocean ? SeaBed : 60 + 500 * Fbm(nx / 9000, nz / 9000, 5);

        var (a, l) = ap.ToRunway(x, z);
        double len = ap.Length;
        // distance to the protected corridor: approach legs, runway, departure path
        double bend = ap.BendDeg == 0 ? 30000 : ap.BendNm * Nm;
        double d = SegDist(a, l, -bend, 0, len + 26000, 0);
        if (ap.BendDeg != 0) d = Math.Min(d, SegDist(a, l, -bend, 0, -bend - 26000 * latCos, 26000 * latSin));
        double strip = Math.Max(0, Math.Max(-a, a - len));
        double nearRunway = Math.Sqrt(strip * strip + l * l);
        double e = ap.Elev;
        // every runway and the terminal area share one level
        double da = Math.Max(0, Math.Max(flat.a0 - a, a - flat.a1)), dl = Math.Max(0, Math.Max(flat.l0 - l, l - flat.l1)), field = Math.Sqrt(da * da + dl * dl);
        d = Math.Min(d, field + 300);

        switch (ap.Terrain)
        {
            case TerrainKind.Ocean:
                return SeaBed;
            case TerrainKind.Plains:
                return Math.Max(Math.Min(e, 4.5), e + Smooth(500, 5000, d) * (Fbm(nx / 5000, nz / 5000, 4) - 0.35) * 110);      // lowland stays above the sea
            case TerrainKind.Hills:
                return e + Smooth(500, 6000, d) * (Fbm(nx / 5500, nz / 5500, 5) - 0.25) * 550;
            case TerrainKind.Coastal:
            {
                double shore = -280 + (Fbm(nx / 2500, nz / 2500, 3) - 0.45) * 900 * Smooth(100, 1500, dl);
                double land = e + Smooth(600, 7000, d) * Fbm(nx / 6000, nz / 6000, 5) * 420 * Plan.Relief;
                return Lerp(SeaBed, land, Smooth(shore - 60, shore + 40, a));
            }
            case TerrainKind.Island:
            {
                double r = 420 + (Fbm(nx / 1500, nz / 1500, 3) - 0.3) * 1500 * Smooth(200, 900, Math.Abs(l));
                double hill = Smooth(450, 1300, l) * (1 - Smooth(1900, 3600, nearRunway)) * (120 + 420 * Fbm(nx / 1100, nz / 1100, 4));
                return Lerp(e + hill, SeaBed, Smooth(r, r + 80, Math.Max(strip * 1.8, l > 0 ? nearRunway * 0.30 : nearRunway)));
            }
            default:
            {
                double ridge = 1 - Math.Abs(2 * Fbm(nx / 7000, nz / 7000, 5) - 0.95);
                double wall = Smooth(700, 4200, d) * (1 - 0.88 * Smooth(13000, 22000, nearRunway));   // the range fades before the IAF
                return e + wall * (450 + 1900 * ridge * ridge) + Smooth(350, 900, d) * 40 * Noise(nx / 300, nz / 300);
            }
        }
    }
}
