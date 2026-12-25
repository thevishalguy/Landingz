using System.Runtime.InteropServices;

namespace Landingz;

// Mirrors src/cpp/FlightBridge.h field for field; Native.CheckAbi() catches any drift at startup.
public enum EngineState { Running, Fire, Failed, Flameout, Restarting, Shutdown, Off }

public enum Failure
{
    EngineFire, EngineFail, FlameoutAll, HydraulicLeak, GearJam, RudderHardover, TrimRunaway,
    AsymFlaps, Electrical, Instruments, FuelLeak, Lightning, RunwayLights
}

public enum Crash { None, Terrain, WingStrike, TailStrike, Belly, HardLanding, Overspeed, Fire, OverG }
public enum ChecklistItem { FireHandle = 1, AuxHydraulics, EngineRestart, GravityGear }
public enum ChecklistResult { NotNeeded, Done, Started, Failed }

[StructLayout(LayoutKind.Sequential)]
public struct AircraftProfile
{
    public double Mtow, Zfw, LandingMass, WingArea, Span, Length, ClAlpha, Cd0, InducedK, ApproachKts, StallKts;
    public double ThrustPerEngine, EngineArmInner, EngineArmOuter, PitchRateDeg, RollRateDeg, RollPower, ControlLag;
    public double YawStability, BrakeMu, GearHeight, NoseGearZ, MainGearZ, MainGearTrack, EyeHeight, EyeForward;
    public double VneKts, FuelCapacity;
    public int Engines, FlyByWire;
}

[StructLayout(LayoutKind.Sequential)]
public struct FlightInput
{
    public double Pitch, Roll, Yaw, Throttle, RudderTrim;
    public int Reversers, FlapsNotch, GearDown, Airbrake, WheelBrake, Pad;
}

[StructLayout(LayoutKind.Sequential)]
public struct FlightEnv
{
    public double WindFromDeg, WindMs, TurbulenceMs, ShearAltM, ShearDeltaMs;
    public double MbX, MbZ, MbRadius, MbStrength;
    public double RwyHeadingDeg, RwyLength, RwyWidth, RwyElev, BrakeMuScale, SideMu, GroundElev, AshBaseM;
    public int Arrestor, Seed;
}

[StructLayout(LayoutKind.Sequential)]
public struct FlightInit
{
    public double X, Y, Z, HeadingDeg, GammaDeg, IasKts, Fuel;
    public int FlapsNotch, GearDown, OnGround, EnginesOff;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct FlightState
{
    public double X, Y, Z, Vx, Vy, Vz, Qw, Qx, Qy, Qz;
    public double HeadingDeg, PitchDeg, RollDeg, TrackDeg, GammaDeg;
    public double IasKts, TasKts, GsKts, VsFpm, WheelAgl, AlphaDeg, BetaDeg, GLoad;
    public fixed double N1[4];
    public fixed double N2[4];
    public fixed double Egt[4];
    public fixed double FuelFlow[4];
    public fixed double FireSeconds[4];
    public fixed double RestartSeconds[4];
    public double Fuel, Mass, VrefKts, VstallKts, FlapsDeg, GearPos, SpoilerPos, ReverserPos;
    public double Hydraulics, Battery, RebootSeconds, TrimThrottle, WindX, WindY, WindZ;
    public fixed double Strut[3];
    public double TdFpm, TdG, TdAlong, TdLateral, TdCrabDeg, TdBankDeg;
    public double PitchRate, RollRate, Elevator, Aileron, Rudder;
    public fixed int Engine[4];
    public int Failures, CrashCode, OnGround, Touchdowns, StallWarning, InAsh, AuxHyd, Arrested;

    public readonly bool Has(Failure f) => (Failures >> (int)f & 1) != 0;
    public readonly EngineState EngineAt(int i) => (EngineState)Engine[i];
    public readonly Crash Crash => (Crash)CrashCode;
}

public static unsafe partial class Native
{
    const string Dll = "FlightCore";

    [LibraryImport(Dll)] private static partial int flight_abi_check(int* sizes);
    [LibraryImport(Dll)] private static partial int flight_get_aircraft(int id, out AircraftProfile p);
    [LibraryImport(Dll)] public static partial nint flight_create(int aircraftId);
    [LibraryImport(Dll)] public static partial void flight_destroy(nint h);
    [LibraryImport(Dll)] public static partial void flight_set_env(nint h, in FlightEnv env);
    [LibraryImport(Dll)] public static partial void flight_init(nint h, in FlightInit init, out FlightState s);
    [LibraryImport(Dll)] public static partial void flight_step(nint h, in FlightInput input, double dt, out FlightState s);
    [LibraryImport(Dll)] public static partial void flight_set_position(nint h, double x, double y, double z);
    [LibraryImport(Dll)] public static partial void flight_set_fuel(nint h, double kg);
    [LibraryImport(Dll)] public static partial void flight_trigger_failure(nint h, int failure, double param);
    [LibraryImport(Dll)] public static partial int flight_checklist(nint h, int item);
    [LibraryImport(Dll)] public static partial int flight_engine(nint h, int engine, int start);
    [LibraryImport(Dll)] public static partial void flight_tow(nint h, in FlightInit at, in FlightInput input, double dt, out FlightState s);
    [LibraryImport(Dll)] public static partial double flight_geo_distance_nm(double lat1, double lon1, double lat2, double lon2);
    [LibraryImport(Dll)] public static partial double flight_geo_bearing(double lat1, double lon1, double lat2, double lon2);
    [LibraryImport(Dll)] public static partial void flight_geo_destination(double lat, double lon, double brg, double nm, out double lat2, out double lon2);
    [LibraryImport(Dll)] public static partial double flight_time_seconds();

    public static void CheckAbi()
    {
        int* s = stackalloc int[5];
        flight_abi_check(s);
        int[] mine = { sizeof(AircraftProfile), sizeof(FlightInput), sizeof(FlightEnv), sizeof(FlightInit), sizeof(FlightState) };
        for (int i = 0; i < 5; i++)
            if (s[i] != mine[i]) throw new InvalidOperationException($"FlightCore.dll struct {i} is {s[i]} bytes, expected {mine[i]}");
    }

    public static AircraftProfile Profile(int id)
    {
        if (flight_get_aircraft(id, out var p) == 0) throw new ArgumentOutOfRangeException(nameof(id));
        return p;
    }
}

public static class Units
{
    public const double Ft = 0.3048, Kt = 0.514444, Nm = 1852.0, Deg = Math.PI / 180.0;
    public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    public static double Smooth(double lo, double hi, double v)
    {
        double t = Clamp((v - lo) / (hi - lo), 0, 1);
        return t * t * (3 - 2 * t);
    }
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
    /// <summary>Signed smallest angle from b to a, degrees in -180..180.</summary>
    public static double AngleDiff(double a, double b)
    {
        double d = (a - b) % 360;
        return d > 180 ? d - 360 : d < -180 ? d + 360 : d;
    }
    public static double Wrap360(double a) => (a % 360 + 360) % 360;
}
