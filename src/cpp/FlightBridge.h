// FlightBridge.h - C ABI between FlightCore.dll and the C# application.
// Struct layouts are mirrored field-for-field in src/csharp/Native.cs; flight_abi_check() guards drift.
#pragma once
#include "../c/math_platform.h"

#ifdef FLIGHTCORE_BUILD
#define FC_API extern "C" __declspec(dllexport)
#else
#define FC_API extern "C" __declspec(dllimport)
#endif

enum AircraftId { AC_B744 = 0, AC_A388, AC_A359, AC_B77W, AC_B788, AC_COUNT };

enum EngineState { ENG_RUNNING = 0, ENG_FIRE, ENG_FAILED, ENG_FLAMEOUT, ENG_RESTARTING, ENG_SHUTDOWN, ENG_OFF };   // SHUTDOWN: fire handle pulled, OFF: fuel cut by the crew

// Failure ids double as bit positions in FlightState::failures.
enum Failure {
    FAIL_ENGINE_FIRE = 0,   // param = engine index
    FAIL_ENGINE_FAIL,       // param = engine index, not restartable
    FAIL_FLAMEOUT_ALL,      // param != 0 : restartable
    FAIL_HYDRAULIC_LEAK,    // slow surfaces/flaps until aux pump
    FAIL_GEAR_JAM,          // needs gravity drop
    FAIL_RUDDER_HARDOVER,   // aux pump reduces it
    FAIL_TRIM_RUNAWAY,      // cargo shift / nose-up trim
    FAIL_ASYM_FLAPS,        // roll bias once flaps are out
    FAIL_ELECTRICAL,        // battery backup countdown
    FAIL_INSTRUMENTS,       // primary displays blank
    FAIL_FUEL_LEAK,         // param = seconds until tanks are dry
    FAIL_LIGHTNING,         // avionics reboot for param seconds
    FAIL_RWY_LIGHTS,        // handled by the renderer
    FAIL_COUNT
};

enum CrashReason {
    CRASH_NONE = 0, CRASH_TERRAIN, CRASH_WING_STRIKE, CRASH_TAIL_STRIKE, CRASH_BELLY,
    CRASH_HARD_LANDING, CRASH_OVERSPEED, CRASH_FIRE, CRASH_OVER_G
};

enum ChecklistItem { CHK_FIRE_HANDLE = 1, CHK_AUX_HYD, CHK_RESTART, CHK_GRAVITY_GEAR };
enum ChecklistResult { CHKR_NOT_NEEDED = 0, CHKR_DONE, CHKR_STARTED, CHKR_FAILED };

struct AircraftProfile {
    double mtow, zfw, landingMass;          // kg
    double wingArea, span, length;          // m^2, m, m
    double clAlpha, cd0, inducedK;
    double approachKts, stallKts;           // at landingMass, full flaps
    double thrustPerEngine;                 // N
    double engineArmInner, engineArmOuter;  // m from centreline (outer = 0 for twins)
    double pitchRateDeg, rollRateDeg;       // commanded max rate
    double rollPower, controlLag;           // aileron effectiveness, actuator time constant (s)
    double yawStability;                    // Cn_beta, crosswind weathervane stiffness
    double brakeMu;                         // max dry braking coefficient
    double gearHeight;                      // CG above wheel bottoms when standing
    double noseGearZ, mainGearZ, mainGearTrack;
    double eyeHeight, eyeForward;           // m above tarmac when standing, m ahead of CG
    double vneKts;
    double fuelCapacity;                    // kg
    int engines, flyByWire;
};

struct FlightInput {
    double pitch, roll, yaw;                // -1..1  (+ nose up, + right, + nose right)
    double throttle, rudderTrim;            // 0..1, -1..1
    int reversers, flapsNotch;              // notch 0,1,2 = 0/15/30 deg
    int gearDown, airbrake;
    int wheelBrake, pad;
};

struct FlightEnv {
    double windFromDeg, windMs, turbulenceMs;
    double shearAltM, shearDeltaMs;         // below shearAlt (AGL) the headwind drops by this much
    double mbX, mbZ, mbRadius, mbStrength;  // microburst
    double rwyHeadingDeg, rwyLength, rwyWidth, rwyElev; // threshold is the world origin
    double brakeMuScale, sideMu;            // dry 1.0/0.6, icy ~0.28/0.16
    double groundElev;                      // terrain below the aircraft (off-runway)
    double ashBaseM;                        // ash cloud above this MSL altitude, 0 = none
    int arrestor, seed;
};

struct FlightInit {
    double x, y, z;                         // CG position, y is MSL
    double headingDeg, gammaDeg, iasKts;
    double fuel;
    int flapsNotch, gearDown;
    int onGround, enginesOff;
};

struct FlightState {
    double x, y, z, vx, vy, vz;
    double qw, qx, qy, qz;
    double headingDeg, pitchDeg, rollDeg, trackDeg, gammaDeg;
    double iasKts, tasKts, gsKts, vsFpm, wheelAgl;   // wheelAgl: metres, lowest wheel to surface
    double alphaDeg, betaDeg, gLoad;
    double n1[4], n2[4], egt[4], fuelFlow[4];           // %, %, deg C, kg/h
    double fireSeconds[4], restartSeconds[4];
    double fuel, mass, vrefKts, vstallKts;
    double flapsDeg, gearPos, spoilerPos, reverserPos;
    double hydraulics, battery, rebootSeconds, trimThrottle;
    double windX, windY, windZ;
    double strut[3];                        // nose, left, right compression, m
    double tdFpm, tdG, tdAlong, tdLateral, tdCrabDeg, tdBankDeg; // first touchdown (Fpm/G: worst)
    double pitchRate, rollRate, elevator, aileron, rudder;
    int engineState[4];
    int failures, crash;
    int onGround, touchdowns;
    int stallWarning, inAsh;
    int auxHyd, arrested;
};

FC_API int    flight_abi_check(int* sizes);  // profile, input, env, init, state
FC_API int    flight_get_aircraft(int id, AircraftProfile* out);
FC_API void*  flight_create(int aircraftId);
FC_API void   flight_destroy(void* h);
FC_API void   flight_set_env(void* h, const FlightEnv* env);
FC_API void   flight_init(void* h, const FlightInit* init, FlightState* out);
FC_API void   flight_step(void* h, const FlightInput* in, double frameDt, FlightState* out);
FC_API void   flight_set_position(void* h, double x, double y, double z);
FC_API void   flight_set_fuel(void* h, double kg);
FC_API void   flight_trigger_failure(void* h, int failure, double param);
FC_API int    flight_checklist(void* h, int item);
FC_API int    flight_engine(void* h, int engine, int start);      // the start and fuel cut-off switches, answers with a ChecklistResult
FC_API void   flight_tow(void* h, const FlightInit* at, const FlightInput* in, double frameDt, FlightState* out);  // placed on the ground; fuel < 0 leaves the tanks alone

FC_API double flight_geo_distance_nm(double lat1, double lon1, double lat2, double lon2);
FC_API double flight_geo_bearing(double lat1, double lon1, double lat2, double lon2);
FC_API void   flight_geo_destination(double lat, double lon, double bearing, double distNm, double* lat2, double* lon2);
FC_API double flight_time_seconds(void);
