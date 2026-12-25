#define FLIGHTCORE_BUILD
#include "FlightPhysicsEngine.h"

// ---------------------------------------------------------------------------------------------
// Aircraft profiles. Masses are typical landing weights; CLmax is derived from approach speed.
// ---------------------------------------------------------------------------------------------
static const AircraftProfile PROFILES[AC_COUNT] = {
    // mtow   zfw     landing  S      b     L     clA  cd0    k      Vapp Vs   thrust  yIn   yOut  q    p     clDa   lag   cnB   mu
    // gearH noseZ mainZ track eyeH   eyeF  vne  fuelCap engines fbw
    { 396890, 243000, 260000, 525.0, 64.4, 70.7, 5.0, 0.0180, 0.050, 150, 115.4, 282000, 11.7, 20.8, 3.0, 10.0, 0.045, 0.22, 0.19, 0.38,
      5.1, -26.2, 1.7, 11.0, 28.0 * FC_FT, 28.0, 400, 173000, 4, 0 },
    { 575000, 366000, 390000, 845.0, 79.8, 72.7, 5.0, 0.0170, 0.047, 145, 111.5, 330000, 14.9, 25.7, 2.6, 8.5, 0.040, 0.26, 0.15, 0.34,
      5.7, -28.1, 1.8, 14.3, 24.0 * FC_FT, 29.6, 390, 254000, 4, 1 },
    { 280000, 189000, 200000, 442.0, 64.8, 66.8, 5.2, 0.0155, 0.042, 138, 106.2, 374000, 10.5, 0.0, 4.2, 15.0, 0.062, 0.13, 0.14, 0.42,
      4.8, -26.6, 1.5, 10.6, 18.0 * FC_FT, 28.0, 385, 110500, 2, 1 },
    { 347450, 209000, 223000, 436.8, 64.8, 63.7, 5.1, 0.0165, 0.046, 140, 107.7, 489000, 9.6, 0.0, 3.3, 12.0, 0.052, 0.18, 0.15, 0.40,
      4.9, -24.6, 1.6, 11.0, 18.5 * FC_FT, 27.0, 390, 145500, 2, 0 },
    { 254000, 176000, 187000, 377.0, 60.1, 62.8, 5.3, 0.0150, 0.041, 134, 103.1, 320000, 9.7, 0.0, 4.8, 18.0, 0.070, 0.10, 0.13, 0.43,
      4.4, -24.7, 1.4, 9.8, 16.5 * FC_FT, 26.4, 385, 101500, 2, 1 },
};

const AircraftProfile& GetProfile(int id)
{
    return PROFILES[id < 0 || id >= AC_COUNT ? 0 : id];
}

static double fmax2(double a, double b) { return a > b ? a : b; }
static const double RHO0 = 1.225;
static const double IDLE = 0.04;
static const double FIRE_LIMIT_S = 110.0;    // an unextinguished fire burns through the wing
static const double RESTART_S = 8.0;         // windmilling in the air
static const double START_S = 26.0;          // from rest: the starter alone, then fuel and ignition
static const double LIGHT_OFF = 0.35;        // the part of a start before the fuel burns
static const double BATTERY_S = 420.0;

// ---------------------------------------------------------------------------------------------
// Setup
// ---------------------------------------------------------------------------------------------
void FlightPhysicsEngine::Configure(int aircraftId)
{
    ac = &GetProfile(aircraftId);
    clock.step = DT;
    clock.maxSteps = 600;                    // allows 60x time compression at 12+ fps
    env.brakeMuScale = 1.0; env.sideMu = 0.6; env.rwyLength = 3000; env.rwyWidth = 60;
    rng = 1;
}

void FlightPhysicsEngine::Init(const FlightInit& in)
{
    FlightState zero = {};
    st = zero;
    clock.accumulator = 0;
    st.fuel = in.fuel;
    st.mass = ac->zfw + in.fuel;
    st.flapsDeg = in.flapsNotch * 15.0;
    st.gearPos = in.gearDown ? 1.0 : 0.0;
    st.hydraulics = 1.0; st.battery = 1.0;
    restartable = 0; gravityDrop = 0; leakRate = 0;
    omega = v3(0, 0, 0); gust = omega; rollGust = 0;
    iPitch = iRoll = 0; airTime = in.onGround ? 0 : 10; overspeedTime = 0;
    pos = v3(in.x, in.y, in.z);

    double rho = AirDensity(in.y);
    double v = in.iasKts * FC_KT / sqrt(rho / RHO0);
    double gamma = in.gammaDeg * FC_DEG, alpha = 0, n = in.onGround ? IDLE : 0.3;
    if (!in.onGround) {
        // solve level-ish trim: lift supports weight, thrust closes the drag polar
        double q = 0.5 * rho * v * v * ac->wingArea, w = st.mass * FC_G;
        double cl0 = Aero(0, 1000).cl;
        alpha = fc_clamp((w * cos(gamma) / q - cl0) / ac->clAlpha, -0.05, 0.22);
        double thrust = q * Aero(alpha, 1000).cd + w * sin(gamma);
        n = fc_clamp(thrust / (ac->engines * ac->thrustPerEngine * pow(rho / RHO0, 0.7) * 0.95), IDLE, 1.0);
        iPitch = alpha;                      // Cm_alpha = -1, so the stabiliser cancels alpha
    }
    st.trimThrottle = (n - IDLE) / (1.0 - IDLE);
    for (int i = 0; i < ac->engines; i++) {
        engineSpin[i] = in.enginesOff ? 0 : n; st.engineState[i] = in.enginesOff ? ENG_OFF : ENG_RUNNING;
        st.n2[i] = in.enginesOff ? 0 : 62 + 40 * sqrt(n - IDLE); st.egt[i] = in.enginesOff ? 15 : 420;
    }

    double h = in.headingDeg * FC_DEG;
    vel = v3(v * cos(gamma) * sin(h), v * sin(gamma), -v * cos(gamma) * cos(h));
    thetaRef = in.onGround ? 0 : gamma + alpha;
    phiRef = 0; thetaHold = phiHold = true;
    att = quat_from_euler(h, thetaRef, 0);
    st.headingDeg = st.trackDeg = in.headingDeg;
    st.pitchDeg = thetaRef / FC_DEG;
    st.iasKts = in.iasKts; st.gLoad = 1;
    st.wheelAgl = pos.y - ac->gearHeight - env.groundElev;

    if (!in.onGround) {                      // fly with the local air mass so IAS starts right
        Vec3 wind = WindAt(pos, pos.y - env.rwyElev);
        vel = v3_add(vel, v3(wind.x, 0, wind.z));
    }
    // yaw/roll/pitch radii of gyration as fractions of span and length
    double kr = 0.30 * ac->span * 0.5, kp = 0.36 * ac->length * 0.5, ky = 0.45 * (ac->span + ac->length) * 0.25;
    inertia = v3(kp * kp, ky * ky, kr * kr);
}

// ---------------------------------------------------------------------------------------------
// Atmosphere and wind
// ---------------------------------------------------------------------------------------------
double FlightPhysicsEngine::AirDensity(double h) const
{
    h = fc_clamp(h, -100.0, 20000.0);
    if (h <= 11000.0) return RHO0 * pow(1.0 - 2.25577e-5 * h, 4.2559);
    return 0.36391 * exp(-(h - 11000.0) / 6341.6);
}

double FlightPhysicsEngine::Noise()
{
    rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
    return (double)rng / 2147483648.0 - 1.0;
}

Vec3 FlightPhysicsEngine::WindAt(Vec3 p, double agl)
{
    if (agl < 0) agl = 0;
    // boundary-layer power law referenced to 10 m, capped aloft
    double prof = fc_clamp(pow((agl + 1.0) / 11.0, 0.14), 0.7, 1.6);
    double from = env.windFromDeg * FC_DEG;
    Vec3 w = v3(-sin(from) * env.windMs * prof, 0, cos(from) * env.windMs * prof);

    if (env.shearDeltaMs != 0) {             // headwind lost while descending through the layer
        double t = 1.0 - fc_smoothstep(env.shearAltM * 0.75, env.shearAltM * 1.25, agl);
        double r = env.rwyHeadingDeg * FC_DEG;
        w = v3_add(w, v3_scale(v3(sin(r), 0, -cos(r)), env.shearDeltaMs * t));
    }
    if (env.mbStrength > 0) {                // simplified Oseguera-Bowles stagnation-point downburst
        double dx = p.x - env.mbX, dz = p.z - env.mbZ;
        double r = sqrt(dx * dx + dz * dz) + 1e-6, rr = r / env.mbRadius;
        double outflow = env.mbStrength * rr * exp(0.5 * (1.0 - rr * rr))
                       * exp(-agl / 450.0) * fc_clamp(agl / 25.0, 0.3, 1.0);
        double down = 0.7 * env.mbStrength * exp(-rr * rr) * fc_clamp(agl / 300.0, 0.0, 1.0);
        w = v3_add(w, v3(outflow * dx / r, -down, outflow * dz / r));
    }
    return w;
}

// ---------------------------------------------------------------------------------------------
// Aerodynamics
// ---------------------------------------------------------------------------------------------
FlightPhysicsEngine::Coeffs FlightPhysicsEngine::Aero(double alpha, double agl) const
{
    Coeffs c;
    double f = st.flapsDeg / 30.0;
    double vs = ac->stallKts * FC_KT;
    double clMaxLand = 2.0 * ac->landingMass * FC_G / (RHO0 * ac->wingArea * vs * vs);
    double flapPart = f < 0.5 ? f * 1.2 : 0.6 + (f - 0.5) * 0.8;   // the first notch gives most lift
    c.clMax = clMaxLand - 1.0 * (1.0 - flapPart);
    double cl0 = 0.25 + 0.80 * flapPart;
    c.alphaStall = (c.clMax - cl0) / ac->clAlpha;

    c.cl = cl0 + ac->clAlpha * alpha;
    if (alpha > c.alphaStall)                // post-stall lift break
        c.cl = c.clMax - fc_clamp((alpha - c.alphaStall) * 6.0, 0.0, 0.55 * c.clMax);
    if (c.cl < -1.0) c.cl = -1.0;

    double hb = fc_clamp(agl / ac->span, 0.05, 2.0);
    double ground = (16.0 * hb) * (16.0 * hb) / (1.0 + (16.0 * hb) * (16.0 * hb)); // induced drag factor
    double liftGain = 1.0 + 0.06 * exp(-hb * 5.0);
    c.cl *= liftGain;
    c.cl *= 1.0 - (st.onGround ? 0.75 : 0.255) * st.spoilerPos;

    int dead = 0;
    for (int i = 0; i < ac->engines; i++) dead += engineSpin[i] < IDLE * 0.5;
    c.cd = ac->cd0 + ac->inducedK * c.cl * c.cl * ground
         + 0.055 * f * f + 0.012 * f
         + 0.020 * st.gearPos
         + (st.onGround ? 0.085 : 0.100) * st.spoilerPos
         + 0.0012 * dead;
    if (alpha > c.alphaStall) c.cd += (alpha - c.alphaStall) * 1.2;
    return c;
}

double FlightPhysicsEngine::EngineArm(int i) const
{
    if (ac->engines == 2) return i == 0 ? -ac->engineArmInner : ac->engineArmInner;
    const double arm[4] = { -ac->engineArmOuter, -ac->engineArmInner, ac->engineArmInner, ac->engineArmOuter };
    return arm[i];
}

// ---------------------------------------------------------------------------------------------
// Systems and failures
// ---------------------------------------------------------------------------------------------
void FlightPhysicsEngine::Trigger(int f, double param)
{
    if (f < 0 || f >= FAIL_COUNT) return;
    int e = (int)param;
    st.failures |= 1 << f;
    switch (f) {
    case FAIL_ENGINE_FIRE:
        if (e >= 0 && e < ac->engines && st.engineState[e] == ENG_RUNNING) {
            st.engineState[e] = ENG_FIRE; st.fireSeconds[e] = 0.01;
        }
        break;
    case FAIL_ENGINE_FAIL:
        if (e >= 0 && e < ac->engines) st.engineState[e] = ENG_FAILED;
        break;
    case FAIL_FLAMEOUT_ALL:
        for (int i = 0; i < ac->engines; i++)
            if (st.engineState[i] == ENG_RUNNING) st.engineState[i] = ENG_FLAMEOUT;
        restartable = param != 0;
        break;
    case FAIL_FUEL_LEAK:  leakRate = param > 1 ? st.fuel / param : 0; break;
    case FAIL_LIGHTNING:  st.rebootSeconds = param; break;
    case FAIL_ASYM_FLAPS:
    case FAIL_TRIM_RUNAWAY:
        thetaHold = phiHold = false; break;
    }
}

int FlightPhysicsEngine::Checklist(int item)
{
    int result = CHKR_NOT_NEEDED;
    switch (item) {
    case CHK_FIRE_HANDLE:
        for (int i = 0; i < ac->engines; i++)
            if (st.engineState[i] == ENG_FIRE) {
                st.engineState[i] = ENG_SHUTDOWN; st.fireSeconds[i] = 0; result = CHKR_DONE;
            }
        break;
    case CHK_AUX_HYD:
        if (!st.auxHyd && (Failed(FAIL_HYDRAULIC_LEAK) || Failed(FAIL_RUDDER_HARDOVER) || Failed(FAIL_ASYM_FLAPS))) {
            st.auxHyd = 1; result = CHKR_DONE;
        }
        break;
    case CHK_RESTART:
        for (int i = 0; i < ac->engines; i++)
            if (st.engineState[i] == ENG_FLAMEOUT) {
                int r = Engine(i, true);
                if (r == CHKR_STARTED || result == CHKR_NOT_NEEDED) result = r;
            }
        break;
    case CHK_GRAVITY_GEAR:
        if (st.gearPos < 1.0 && !gravityDrop) { gravityDrop = 1; result = CHKR_STARTED; }
        break;
    }
    return result;
}

int FlightPhysicsEngine::Engine(int i, bool start)
{
    if (i < 0 || i >= ac->engines) return CHKR_NOT_NEEDED;
    int& e = st.engineState[i];
    if (start) {
        if (e == ENG_RUNNING || e == ENG_FIRE || e == ENG_RESTARTING) return CHKR_NOT_NEEDED;
        if (e == ENG_FAILED || e == ENG_SHUTDOWN || st.fuel <= 0 || st.inAsh) return CHKR_FAILED;
        if (e == ENG_FLAMEOUT && (!restartable || st.iasKts < 130)) return CHKR_FAILED;
        e = ENG_RESTARTING; st.restartSeconds[i] = startLength[i] = st.onGround ? START_S : RESTART_S + 2.0 * i;
        return CHKR_STARTED;
    }
    if (e == ENG_FIRE) { e = ENG_SHUTDOWN; st.fireSeconds[i] = 0; return CHKR_DONE; }     // cutting the fuel of a burning engine is the fire drill
    if (e != ENG_RUNNING && e != ENG_RESTARTING) return CHKR_NOT_NEEDED;
    e = ENG_OFF; st.restartSeconds[i] = 0;
    return CHKR_DONE;
}

void FlightPhysicsEngine::Tow(const FlightInit& at, const FlightInput& in, double frameDt)
{
    pos = v3(at.x, at.y, at.z); vel = omega = v3(0, 0, 0); att = quat_from_euler(at.headingDeg * FC_DEG, 0, 0);
    st.headingDeg = st.trackDeg = at.headingDeg; st.onGround = 1; st.wheelAgl = pos.y - ac->gearHeight - env.groundElev;
    for (int i = 0; i < 3; i++) st.strut[i] = 0.35;
    if (at.fuel >= 0) st.fuel = at.fuel;
    for (int n = fixed_step_advance(&clock, frameDt); n > 0; n--) UpdateSystems(in);
}

void FlightPhysicsEngine::UpdateSystems(const FlightInput& in)
{
    bool leak = Failed(FAIL_HYDRAULIC_LEAK);
    double hydTarget = leak ? (st.auxHyd ? 0.8 : 0.25) : 1.0;
    st.hydraulics = fc_approach(st.hydraulics, hydTarget, DT * 0.1);

    // flaps, gear, spoilers
    double flapTarget = 15.0 * fc_clamp(in.flapsNotch, 0, 2);
    st.flapsDeg = fc_approach(st.flapsDeg, flapTarget, DT * (leak && !st.auxHyd ? 0.45 : 1.5));
    bool wantGear = in.gearDown || gravityDrop;
    if (st.onGround) wantGear = true;
    if (gravityDrop)                  st.gearPos = fc_approach(st.gearPos, 1.0, DT / 12.0);
    else if (!Failed(FAIL_GEAR_JAM))  st.gearPos = fc_approach(st.gearPos, wantGear ? 1.0 : 0.0, DT / 7.0 * (0.4 + 0.6 * st.hydraulics));
    bool lift_dump = in.airbrake || (st.strut[1] > 0.02 && st.strut[2] > 0.02 && in.throttle < 0.15 && st.gsKts > 30);
    st.spoilerPos = fc_approach(st.spoilerPos, !lift_dump ? 0.0 : st.onGround ? 1.0 : 0.55, DT * (st.onGround ? 0.9 : 0.35));   // the panels open fully only on the ground
    st.reverserPos = fc_approach(st.reverserPos, in.reversers && st.onGround ? 1.0 : 0.0, DT * 0.7);

    // engines
    if (st.fuel <= 0)
        for (int i = 0; i < ac->engines; i++)
            if (st.engineState[i] == ENG_RUNNING) st.engineState[i] = ENG_FLAMEOUT;
    st.inAsh = env.ashBaseM > 0 && pos.y > env.ashBaseM;
    double burn = 0;
    for (int i = 0; i < ac->engines; i++) {
        double target = IDLE + (1.0 - IDLE) * fc_clamp(in.throttle, 0, 1), start = 0;
        if (st.reverserPos > 0.5) target = 0.85;
        switch (st.engineState[i]) {
        case ENG_FIRE:
            target *= 0.6;
            st.fireSeconds[i] += DT;
            if (st.fireSeconds[i] > FIRE_LIMIT_S) Crash(CRASH_FIRE);
            break;
        case ENG_RESTARTING:
            st.restartSeconds[i] -= DT;
            start = fc_clamp(1.0 - st.restartSeconds[i] / startLength[i], 0, 1);
            target = start < LIGHT_OFF ? 0.18 * start / LIGHT_OFF : 0.18 + 0.82 * pow((start - LIGHT_OFF) / (1 - LIGHT_OFF), 1.6);   // of idle
            engineSpin[i] = target *= IDLE;
            if (st.restartSeconds[i] <= 0) { st.engineState[i] = ENG_RUNNING; st.restartSeconds[i] = 0; }
            if (st.inAsh || st.fuel <= 0) st.engineState[i] = ENG_FLAMEOUT;
            break;
        case ENG_RUNNING: break;
        default: target = 0;
        }
        double tau = target > engineSpin[i] ? 3.2 - 2.0 * engineSpin[i] : 1.6;   // slow spool-up from idle
        engineSpin[i] += (target - engineSpin[i]) * DT / tau;
        bool turning = st.engineState[i] == ENG_RUNNING || st.engineState[i] == ENG_FIRE, lit = turning || start > LIGHT_OFF;
        double flow = !lit ? 0 : (turning ? engineSpin[i] : IDLE * 0.6) * ac->thrustPerEngine * pow(AirDensity(pos.y) / RHO0, 0.7)
              * (1.0 - 0.28 * fc_clamp(st.tasKts * FC_KT / 300.0, 0, 1)) * 1.55e-5;    // SFC on net thrust
        burn += flow; st.fuelFlow[i] = flow * 3600;

        // what the gauges show: without fuel the rotors run down slowly, or windmill in the airstream
        double n1 = 22.0 * fc_clamp(engineSpin[i] / IDLE, 0, 1) + 82.0 * sqrt(fc_clamp(engineSpin[i] - IDLE, 0, 1));
        double wind = st.onGround ? 0 : st.iasKts * (st.engineState[i] == ENG_FAILED ? 0.02 : 0.08);
        st.n1[i] = turning ? n1 : fmax2(n1, st.n1[i] + (wind - st.n1[i]) * DT / 7.0);
        if (st.n1[i] < 0.05) st.n1[i] = 0;
        double n2 = turning ? 62.0 + 40.0 * sqrt(fc_clamp(engineSpin[i] - IDLE, 0, 1)) : start > 0 ? (start < LIGHT_OFF ? 25.0 * start / LIGHT_OFF : 25.0 + 37.0 * (start - LIGHT_OFF) / (1 - LIGHT_OFF)) : wind * 0.8;
        st.n2[i] = fmax2(0, st.n2[i] + (n2 - st.n2[i]) * DT / (turning || start > 0 ? 0.6 : 5.0));
        double hot = turning ? 400.0 + 480.0 * engineSpin[i] : lit ? 580.0 - 160.0 * start : 15.0;          // a start runs hotter than idle
        st.egt[i] += (hot - st.egt[i]) * DT / (lit ? 2.5 : 45.0);
    }
    st.fuel -= (burn + leakRate) * DT;
    if (st.fuel < 0) st.fuel = 0;
    st.mass = ac->zfw + st.fuel;

    if (Failed(FAIL_ELECTRICAL)) st.battery = fc_approach(st.battery, 0, DT / BATTERY_S);
    if (st.rebootSeconds > 0) st.rebootSeconds = fc_approach(st.rebootSeconds, 0, DT);
}

// ---------------------------------------------------------------------------------------------
// Landing gear: spring-damper struts and a friction-ellipse tyre
// ---------------------------------------------------------------------------------------------
double FlightPhysicsEngine::SurfaceElev(double x, double z) const
{
    double h = env.rwyHeadingDeg * FC_DEG;
    double along = x * sin(h) - z * cos(h), lat = x * cos(h) + z * sin(h);
    if (along >= 0 && along <= env.rwyLength && fabs(lat) <= env.rwyWidth * 0.5) return env.rwyElev;
    return env.groundElev;
}

void FlightPhysicsEngine::GearForces(const FlightInput& in, Vec3& force, Vec3& torque)
{
    const double staticComp = 0.35;          // m of strut travel when standing
    double span = ac->mainGearZ - ac->noseGearZ;
    double noseShare = ac->mainGearZ / span;
    bool wasAirborne = !st.onGround;
    int contacts = 0;
    double lowest = 1e9, normalSum = 0;

    for (int i = 0; i < 3; i++) {
        Vec3 local = i == 0 ? v3(0, 0, ac->noseGearZ)
                            : v3((i == 1 ? -0.5 : 0.5) * ac->mainGearTrack, 0, ac->mainGearZ);
        local.y = -(ac->gearHeight + staticComp) * (0.45 + 0.55 * st.gearPos);
        Vec3 arm = quat_rotate(att, local);
        Vec3 wheel = v3_add(pos, arm);
        double surf = SurfaceElev(wheel.x, wheel.z);
        double comp = surf - wheel.y;
        if (-comp < lowest) lowest = -comp;
        if (comp <= 0) { st.strut[i] = 0; continue; }
        if (comp > 2.5) { Crash(CRASH_TERRAIN); continue; }
        if (st.gearPos < 0.95) { Crash(CRASH_BELLY); continue; }

        Vec3 v = v3_add(vel, quat_rotate(att, v3_cross(omega, local)));
        double share = (i == 0 ? noseShare : 0.5 * (1.0 - noseShare)) * ac->landingMass;
        if (i == 0) share *= 1.8;               // nose strut is stiffer than its static share, for braking pitch
        double k = share * FC_G / staticComp, c = 2.0 * 0.55 * sqrt(k * share);
        double n = k * comp - c * v.y;
        if (comp > 1.0) n += k * 6.0 * (comp - 1.0);   // bump stop
        if (n < 0) n = 0;
        st.strut[i] = comp;
        contacts++;
        normalSum += n;

        // tyre axes: heading of the body projected on the ground, nose wheel steered
        double steer = i == 0 ? in.yaw * 50.0 * FC_DEG / (1.0 + v3_dot(vel, vel) / 64.0) : 0.0;
        Vec3 fwd = quat_rotate(att, v3(sin(steer), 0, -cos(steer)));
        double fl = sqrt(fwd.x * fwd.x + fwd.z * fwd.z) + 1e-9;
        fwd = v3(fwd.x / fl, 0, fwd.z / fl);
        Vec3 right = v3(-fwd.z, 0, fwd.x);
        double vf = v3_dot(v, fwd), vr = v3_dot(v, right);

        double mu = 0.015;
        if (i > 0 && in.wheelBrake) mu += ac->brakeMu * env.brakeMuScale * (0.4 + 0.6 * st.hydraulics);
        double fx = -mu * n * tanh(vf / 0.4);
        double fy = -env.sideMu * n * tanh(vr / (0.4 + 0.05 * fabs(vf)));
        double lim = (env.sideMu > mu ? env.sideMu : mu) * n, mag = sqrt(fx * fx + fy * fy);
        if (mag > lim) { fx *= lim / mag; fy *= lim / mag; }

        Vec3 f = v3_add(v3(0, n, 0), v3_add(v3_scale(fwd, fx), v3_scale(right, fy)));
        force = v3_add(force, f);
        torque = v3_add(torque, v3_cross(arm, f));
    }

    st.wheelAgl = lowest;
    st.onGround = contacts > 0;
    if (contacts) {
        double g = normalSum / (st.mass * FC_G);
        double h = env.rwyHeadingDeg * FC_DEG;
        if (wasAirborne && airTime > 0.4) {
            double fpm = vel.y / FC_FT * 60.0;
            if (st.touchdowns == 0) {
                st.tdAlong = pos.x * sin(h) - pos.z * cos(h);
                st.tdLateral = pos.x * cos(h) + pos.z * sin(h);
                double crab = st.headingDeg - env.rwyHeadingDeg;
                st.tdCrabDeg = crab - 360.0 * (crab > 180) + 360.0 * (crab < -180);
                st.tdBankDeg = st.rollDeg;
                st.tdFpm = fpm;
            }
            if (fpm < st.tdFpm) st.tdFpm = fpm;
            st.touchdowns++;
            if (fpm < -1500) Crash(CRASH_HARD_LANDING);
        }
        if (st.touchdowns && g > st.tdG) st.tdG = g;
        airTime = 0;

        // arrestor cables occupy the first 200 m of the carrier landing area
        double along = pos.x * sin(h) - pos.z * cos(h);
        if (env.arrestor && !st.arrested && st.strut[1] > 0 && st.strut[2] > 0 && along > 30 && along < 230)
            st.arrested = 1;
        double speed = sqrt(vel.x * vel.x + vel.z * vel.z);
        if (st.arrested && speed > 0.05) {
            double pull = 1.45 * FC_G * st.mass * tanh(speed / 1.5);
            force = v3_add(force, v3(-pull * vel.x / speed, 0, -pull * vel.z / speed));
        }
    } else {
        airTime += DT;
    }
}

void FlightPhysicsEngine::CheckStructure()
{
    double g = st.gearPos;
    // wingtips, tail and nose/belly points in body axes (engine pods sit on the wing line)
    const Vec3 pts[4] = {
        v3(-ac->span * 0.5, 0.8, 4.0), v3(ac->span * 0.5, 0.8, 4.0),
        v3(0, 0.3, ac->length * 0.44), v3(0, -ac->gearHeight * 0.55, -ac->length * 0.40)
    };
    const int why[4] = { CRASH_WING_STRIKE, CRASH_WING_STRIKE, CRASH_TAIL_STRIKE, CRASH_TERRAIN };
    for (int i = 0; i < 4; i++) {
        Vec3 p = v3_add(pos, quat_rotate(att, pts[i]));
        if (p.y < SurfaceElev(p.x, p.z)) Crash(g < 0.95 && i == 3 ? CRASH_BELLY : why[i]);
    }
    overspeedTime = st.iasKts > ac->vneKts ? overspeedTime + DT : 0;
    if (overspeedTime > 3.0 || st.iasKts > ac->vneKts * 1.1) Crash(CRASH_OVERSPEED);
    if (!st.onGround && st.gLoad > 3.75) Crash(CRASH_OVER_G);
}

/// A control jack follows its order with a lag and never faster than its rate, in full deflections per second.
static void Drive(double& at, double order, double lag, double rate)
{
    at += fc_clamp((order - at) * lag, -rate * (1.0 / 120.0), rate * (1.0 / 120.0));
}

/// The rudder limiter: full travel up to 165 kt, less as the air loads grow.
double FlightPhysicsEngine::RudderTravel() const
{
    double v = 165.0 / (st.iasKts > 165.0 ? st.iasKts : 165.0);
    return v * v;
}

// ---------------------------------------------------------------------------------------------
// One 120 Hz step
// ---------------------------------------------------------------------------------------------
void FlightPhysicsEngine::Step(const FlightInput& in)
{
    UpdateSystems(in);

    double rho = AirDensity(pos.y);
    double agl = st.wheelAgl;

    // filtered turbulence (first-order Gauss-Markov, ~2 s correlation)
    double turb = env.turbulenceMs * (agl < 5 ? 0.3 : 1.0);
    double a = DT / 2.0, drive = turb * sqrt(6.0 * a);
    gust = v3_add(v3_scale(gust, 1.0 - a), v3(drive * Noise(), 0.6 * drive * Noise(), drive * Noise()));
    rollGust += -rollGust * DT / 0.7 + env.turbulenceMs * 0.0006 * sqrt(DT / 0.7 * 6.0) * Noise();
    Vec3 wind = v3_add(WindAt(pos, agl), gust);
    st.windX = wind.x; st.windY = wind.y; st.windZ = wind.z;

    Vec3 va = quat_rotate_inv(att, v3_sub(vel, wind));
    double V = v3_len(va);
    if (V < 0.5) V = 0.5;
    double alpha = V > 5 ? atan2(-va.y, fabs(va.z) + 1e-6) : 0;
    double beta = V > 5 ? asin(fc_clamp(va.x / V, -1, 1)) : 0;
    double qS = 0.5 * rho * V * V * ac->wingArea;
    Coeffs c = Aero(alpha, agl);

    st.iasKts = V * sqrt(rho / RHO0) / FC_KT;
    st.tasKts = V / FC_KT;
    st.alphaDeg = alpha / FC_DEG; st.betaDeg = beta / FC_DEG;
    st.stallWarning = !st.onGround && alpha > c.alphaStall - 0.035;
    st.vstallKts = sqrt(2.0 * st.mass * FC_G / (RHO0 * ac->wingArea * c.clMax)) / FC_KT;
    st.vrefKts = ac->approachKts * sqrt(st.mass / ac->landingMass);

    // ---- control laws ------------------------------------------------------------------------
    double hd, th, ph;
    quat_to_euler(att, &hd, &th, &ph);
    double p = -omega.z, q = omega.x, r = -omega.y;          // roll right, pitch up, yaw right
    double thetaDot = q * cos(ph) - r * sin(ph);
    double auth = 0.25 + 0.75 * st.hydraulics;
    double lag = DT / (ac->controlLag / auth);

    bool trimFail = Failed(FAIL_TRIM_RUNAWAY);
    double qCmd = in.pitch * ac->pitchRateDeg * FC_DEG;
    if (fabs(in.pitch) > 0.04 || trimFail || st.onGround) thetaHold = false;
    else {
        if (!thetaHold) { thetaHold = true; thetaRef = th + thetaDot * 0.5; }
        qCmd = fc_clamp(0.9 * (thetaRef - th), -0.03, 0.03);
    }
    if (ac->flyByWire && alpha > c.alphaStall - 0.05 && qCmd > 0 && !st.onGround)
        qCmd *= fc_clamp((c.alphaStall - 0.015 - alpha) / 0.035, -0.5, 1.0);   // alpha protection
    double qErr = qCmd - thetaDot;
    if (!trimFail && !(st.onGround && in.pitch == 0)) iPitch = fc_clamp(iPitch + qErr * 1.6 * DT, -0.45, 0.45);
    double elev = fc_clamp(qErr * 7.0, -0.55, 0.55);
    if (st.onGround) iPitch *= 1.0 - 0.5 * DT;
    if (st.onGround) elev = in.pitch * 0.55 - (st.strut[1] > 0 ? 0.25 * thetaDot : 0);
    Drive(st.elevator, elev, lag, 1.1);      // hydraulic jacks: 25 deg of elevator in half a second

    bool rollBias = Failed(FAIL_ASYM_FLAPS) && st.flapsDeg > 1;
    double pCmd = in.roll * ac->rollRateDeg * FC_DEG;
    if (fabs(in.roll) > 0.04 || rollBias || st.onGround) phiHold = false;
    else {
        if (!phiHold) {
            phiHold = true; phiRef = ph + p * 0.4;
            if (fabs(phiRef) < 3.0 * FC_DEG) phiRef = 0;      // snap to wings level
        }
        phiRef = fc_clamp(phiRef, -35 * FC_DEG, 35 * FC_DEG);
        pCmd = fc_clamp(1.0 * (phiRef - ph), -0.1, 0.1);
    }
    double pErr = pCmd - p;
    if (rollBias || st.onGround) iRoll *= 1.0 - DT; else iRoll = fc_clamp(iRoll + pErr * 1.5 * DT, -0.5, 0.5);
    double ail = fc_clamp(pErr * 6.0 + pCmd * 2.5 + iRoll, -1, 1);
    if (st.onGround) ail = in.roll;
    Drive(st.aileron, ail, lag, 2.4);

    double rud = fc_clamp(in.yaw + in.rudderTrim * 0.6, -1, 1);
    if (Failed(FAIL_RUDDER_HARDOVER)) rud = fc_clamp((st.auxHyd ? 0.18 : 0.50) + 0.35 * in.yaw, -1, 1);
    Drive(st.rudder, rud * RudderTravel(), lag, 1.4);

    // ---- aerodynamic forces and moments --------------------------------------------------------
    Vec3 vhat = v3_scale(va, 1.0 / V);
    Vec3 liftDir = v3_cross(v3(1, 0, 0), vhat);
    double ll = v3_len(liftDir);
    liftDir = ll > 1e-6 ? v3_scale(liftDir, 1.0 / ll) : v3(0, 1, 0);
    Vec3 fb = v3_add(v3_scale(liftDir, qS * c.cl), v3_scale(vhat, -qS * (c.cd + 0.25 * beta * beta)));
    fb.x += -qS * 0.85 * beta;

    double b = ac->span, cbar = ac->wingArea / b;
    double cm = -1.0 * alpha + iPitch + st.elevator - 24.0 * q * cbar / (2 * V);
    if (trimFail) cm += 0.14;                 // aft CG / runaway stabiliser
    if (alpha > c.alphaStall) cm -= 1.2 * (alpha - c.alphaStall);
    double wobble = alpha > c.alphaStall ? 0.02 * Noise() : 0;
    double cn = ac->yawStability * beta - 0.32 * r * b / (2 * V) + 0.055 * st.rudder;
    double cl = -0.05 * beta - 0.45 * p * b / (2 * V) + 0.04 * r * b / (2 * V)
              + ac->rollPower * st.aileron + rollGust + wobble;
    if (rollBias) cl += (st.auxHyd ? 0.35 : 0.55) * ac->rollPower * (st.flapsDeg / 30.0);
    Vec3 mb = v3(qS * cbar * cm, -qS * b * cn, -qS * b * cl);

    // ---- thrust --------------------------------------------------------------------------------
    double sigma = pow(rho / RHO0, 0.7), ram = 1.0 - 0.28 * fc_clamp(V / 300.0, 0, 1);
    double rev = 1.0 - 1.45 * st.reverserPos;                // full reverse = -45 % of forward thrust
    for (int i = 0; i < ac->engines; i++) {
        double t = engineSpin[i] * ac->thrustPerEngine * sigma * ram * rev;
        fb.z -= t;
        mb.y += t * EngineArm(i);                            // right engine pushes the nose left
        mb.x += t * 0.8;                                     // underslung pods pitch up
    }

    Vec3 force = quat_rotate(att, fb);
    st.gLoad += (quat_rotate_inv(att, force).y / (st.mass * FC_G) - st.gLoad) * DT / 0.1;
    Vec3 tw = v3(0, 0, 0), gear = v3(0, 0, 0);
    GearForces(in, gear, tw);
    if (st.onGround) st.gLoad += gear.y / (st.mass * FC_G) * DT / 0.1;
    force = v3_add(force, gear);
    mb = v3_add(mb, quat_rotate_inv(att, tw));

    // ---- integrate (semi-implicit Euler with gyroscopic coupling) -------------------------------
    vel = v3_add(vel, v3_scale(v3_add(v3_scale(force, 1.0 / st.mass), v3(0, -FC_G, 0)), DT));
    if (st.onGround && in.wheelBrake && in.throttle < 0.3 && vel.x * vel.x + vel.z * vel.z < 0.0025) vel.x = vel.z = 0;     // locked wheels stand still, the tyre model alone would creep
    Vec3 I = v3_scale(inertia, st.mass);
    Vec3 H = v3(I.x * omega.x, I.y * omega.y, I.z * omega.z);
    Vec3 net = v3_sub(mb, v3_cross(omega, H));
    omega = v3_add(omega, v3(net.x / I.x * DT, net.y / I.y * DT, net.z / I.z * DT));
    omega = v3(fc_clamp(omega.x, -2, 2), fc_clamp(omega.y, -2, 2), fc_clamp(omega.z, -2, 2));
    att = quat_integrate(att, omega, DT);
    pos = v3_add(pos, v3_scale(vel, DT));

    double h2, t2, r2;
    quat_to_euler(att, &h2, &t2, &r2);
    st.headingDeg = h2 / FC_DEG; st.pitchDeg = t2 / FC_DEG; st.rollDeg = r2 / FC_DEG;
    st.pitchRate = q / FC_DEG; st.rollRate = p / FC_DEG;
    double gs = sqrt(vel.x * vel.x + vel.z * vel.z);
    st.gsKts = gs / FC_KT;
    st.vsFpm = vel.y / FC_FT * 60.0;
    st.gammaDeg = gs > 1 ? atan2(vel.y, gs) / FC_DEG : 0;
    if (gs > 1) { double t = atan2(vel.x, -vel.z) / FC_DEG; st.trackDeg = t < 0 ? t + 360 : t; }
    else st.trackDeg = st.headingDeg;
    CheckStructure();
}

void FlightPhysicsEngine::Advance(const FlightInput& in, double frameDt)
{
    int n = fixed_step_advance(&clock, frameDt);
    for (int i = 0; i < n && !st.crash; i++) Step(in);
}

void FlightPhysicsEngine::WriteState(FlightState& o)
{
    st.x = pos.x; st.y = pos.y; st.z = pos.z;
    st.vx = vel.x; st.vy = vel.y; st.vz = vel.z;
    st.qw = att.w; st.qx = att.x; st.qy = att.y; st.qz = att.z;
    o = st;
}

// ---------------------------------------------------------------------------------------------
// C ABI
// ---------------------------------------------------------------------------------------------
#define ENGINE(h) static_cast<FlightPhysicsEngine*>(h)

FC_API int flight_abi_check(int* s)
{
    s[0] = sizeof(AircraftProfile); s[1] = sizeof(FlightInput); s[2] = sizeof(FlightEnv);
    s[3] = sizeof(FlightInit); s[4] = sizeof(FlightState);
    return 5;
}
FC_API int flight_get_aircraft(int id, AircraftProfile* out)
{
    if (id < 0 || id >= AC_COUNT) return 0;
    *out = PROFILES[id];
    return 1;
}
FC_API void* flight_create(int id)
{
    void* h = calloc(1, sizeof(FlightPhysicsEngine));        // POD class, zero is a valid start
    if (h) ENGINE(h)->Configure(id);
    return h;
}
FC_API void flight_destroy(void* h) { free(h); }
FC_API void flight_set_env(void* h, const FlightEnv* e) { ENGINE(h)->SetEnv(*e); }
FC_API void flight_init(void* h, const FlightInit* i, FlightState* out)
{
    ENGINE(h)->Init(*i);
    ENGINE(h)->WriteState(*out);
}
FC_API void flight_step(void* h, const FlightInput* in, double dt, FlightState* out)
{
    ENGINE(h)->Advance(*in, dt);
    ENGINE(h)->WriteState(*out);
}
FC_API void flight_set_position(void* h, double x, double y, double z) { ENGINE(h)->SetPosition(x, y, z); }
FC_API void flight_set_fuel(void* h, double kg) { ENGINE(h)->SetFuel(kg); }
FC_API void flight_trigger_failure(void* h, int f, double param) { ENGINE(h)->Trigger(f, param); }
FC_API int  flight_checklist(void* h, int item) { return ENGINE(h)->Checklist(item); }
FC_API int  flight_engine(void* h, int i, int start) { return ENGINE(h)->Engine(i, start != 0); }
FC_API void flight_tow(void* h, const FlightInit* at, const FlightInput* in, double dt, FlightState* out)
{
    ENGINE(h)->Tow(*at, *in, dt);
    ENGINE(h)->WriteState(*out);
}

FC_API double flight_geo_distance_nm(double a, double b, double c, double d) { return geo_distance_m(a, b, c, d) / FC_NM; }
FC_API double flight_geo_bearing(double a, double b, double c, double d) { return geo_bearing_deg(a, b, c, d); }
FC_API void flight_geo_destination(double lat, double lon, double brg, double nm, double* la, double* lo)
{
    geo_destination(lat, lon, brg, nm * FC_NM, la, lo);
}
FC_API double flight_time_seconds(void) { return platform_time_seconds(); }
