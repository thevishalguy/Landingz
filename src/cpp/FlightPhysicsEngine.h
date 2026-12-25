// FlightPhysicsEngine.h - 6-DOF flight model, wind field, landing gear and failure state machine.
#pragma once
#include "FlightBridge.h"

const AircraftProfile& GetProfile(int id);

class FlightPhysicsEngine {
public:
    void Configure(int aircraftId);
    void SetEnv(const FlightEnv& e) { if (e.seed != env.seed) rng = (unsigned)e.seed | 1u; env = e; }
    void Init(const FlightInit& init);
    void Advance(const FlightInput& in, double frameDt);
    // new local frame: earlier touchdowns (e.g. a hop on takeoff) no longer count
    void SetPosition(double x, double y, double z) { pos = v3(x, y, z); st.touchdowns = 0; st.tdFpm = st.tdG = 0; }
    void SetFuel(double kg) { st.fuel = kg; }
    void Trigger(int failure, double param);
    int  Checklist(int item);
    int  Engine(int i, bool start);
    void Tow(const FlightInit& at, const FlightInput& in, double frameDt);
    void WriteState(FlightState& out);

private:
    static constexpr double DT = 1.0 / 120.0;
    struct Coeffs { double cl, cd, clMax, alphaStall; };

    void   Step(const FlightInput& in);
    void   UpdateSystems(const FlightInput& in);
    Vec3   WindAt(Vec3 p, double agl);
    Coeffs Aero(double alpha, double agl) const;
    double SurfaceElev(double x, double z) const;
    double AirDensity(double altM) const;
    double RudderTravel() const;
    double EngineArm(int i) const;             // + right of centreline
    void   GearForces(const FlightInput& in, Vec3& force, Vec3& torqueWorld);
    void   CheckStructure();
    void   Crash(int reason) { if (!st.crash) st.crash = reason; }
    bool   Failed(int f) const { return (st.failures >> f) & 1; }
    double Noise();                            // -1..1

    const AircraftProfile* ac;
    FlightEnv   env;
    FlightState st;
    FixedStep   clock;

    Vec3 pos, vel, omega, inertia;             // omega and inertia in body axes
    Quat att;
    Vec3 gust;
    double rollGust, thetaRef, phiRef, iPitch, iRoll;
    bool   thetaHold, phiHold;
    double airTime, overspeedTime, leakRate, engineSpin[4], startLength[4];
    int    restartable, gravityDrop;
    unsigned rng;
};
