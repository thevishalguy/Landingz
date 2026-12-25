#include "math_platform.h"

/* Declared by hand (LARGE_INTEGER* is ABI-identical to long long*) so windows.h is not needed. */
__declspec(dllimport) int __stdcall QueryPerformanceCounter(long long* count);
__declspec(dllimport) int __stdcall QueryPerformanceFrequency(long long* freq);

#ifdef FC_NO_WINSDK
int _fltused = 0;    /* marker the compiler wants when no static CRT is linked */
#endif

Vec3 v3(double x, double y, double z) { Vec3 r; r.x = x; r.y = y; r.z = z; return r; }
Vec3 v3_add(Vec3 a, Vec3 b)     { return v3(a.x + b.x, a.y + b.y, a.z + b.z); }
Vec3 v3_sub(Vec3 a, Vec3 b)     { return v3(a.x - b.x, a.y - b.y, a.z - b.z); }
Vec3 v3_scale(Vec3 a, double s) { return v3(a.x * s, a.y * s, a.z * s); }
Vec3 v3_cross(Vec3 a, Vec3 b)
{
    return v3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
}
double v3_dot(Vec3 a, Vec3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
double v3_len(Vec3 a)         { return sqrt(v3_dot(a, a)); }

double fc_clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
double fc_approach(double v, double target, double maxDelta)
{
    return v + fc_clamp(target - v, -maxDelta, maxDelta);
}
double fc_smoothstep(double lo, double hi, double v)
{
    double t = fc_clamp((v - lo) / (hi - lo), 0.0, 1.0);
    return t * t * (3.0 - 2.0 * t);
}

Quat quat_mul(Quat a, Quat b)
{
    Quat r;
    r.w = a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z;
    r.x = a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y;
    r.y = a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x;
    r.z = a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w;
    return r;
}

Quat quat_normalize(Quat q)
{
    double n = 1.0 / sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
    q.w *= n; q.x *= n; q.y *= n; q.z *= n;
    return q;
}

Vec3 quat_rotate(Quat q, Vec3 v)
{
    Vec3 u = v3(q.x, q.y, q.z);
    Vec3 t = v3_scale(v3_cross(u, v), 2.0);
    return v3_add(v3_add(v, v3_scale(t, q.w)), v3_cross(u, t));
}

Vec3 quat_rotate_inv(Quat q, Vec3 v)
{
    q.x = -q.x; q.y = -q.y; q.z = -q.z;
    return quat_rotate(q, v);
}

Quat quat_integrate(Quat q, Vec3 w, double dt)
{
    Quat d, r;
    d.w = 0.0; d.x = w.x; d.y = w.y; d.z = w.z;
    d = quat_mul(q, d);
    r.w = q.w + 0.5 * dt * d.w; r.x = q.x + 0.5 * dt * d.x;
    r.y = q.y + 0.5 * dt * d.y; r.z = q.z + 0.5 * dt * d.z;
    return quat_normalize(r);
}

Quat quat_from_euler(double heading, double pitch, double roll)
{
    Quat y = { 0 }, p = { 0 }, r = { 0 };
    y.w = cos(-heading * 0.5); y.y = sin(-heading * 0.5);
    p.w = cos(pitch * 0.5);    p.x = sin(pitch * 0.5);
    r.w = cos(-roll * 0.5);    r.z = sin(-roll * 0.5);
    return quat_normalize(quat_mul(quat_mul(y, p), r));
}

void quat_to_euler(Quat q, double* heading, double* pitch, double* roll)
{
    Vec3 f = quat_rotate(q, v3(0, 0, -1));
    Vec3 r = quat_rotate(q, v3(1, 0, 0));
    Vec3 u = quat_rotate(q, v3(0, 1, 0));
    double h = atan2(f.x, -f.z);
    *heading = h < 0 ? h + 2.0 * FC_PI : h;
    *pitch = asin(fc_clamp(f.y, -1.0, 1.0));
    *roll = atan2(-r.y, u.y);
}

double geo_distance_m(double lat1, double lon1, double lat2, double lon2)
{
    double p1 = lat1 * FC_DEG, p2 = lat2 * FC_DEG;
    double sp = sin((p2 - p1) * 0.5), sl = sin((lon2 - lon1) * FC_DEG * 0.5);
    double a = sp * sp + cos(p1) * cos(p2) * sl * sl;
    return 2.0 * FC_EARTH_R * asin(sqrt(fc_clamp(a, 0.0, 1.0)));
}

double geo_bearing_deg(double lat1, double lon1, double lat2, double lon2)
{
    double p1 = lat1 * FC_DEG, p2 = lat2 * FC_DEG, dl = (lon2 - lon1) * FC_DEG;
    double b = atan2(sin(dl) * cos(p2), cos(p1) * sin(p2) - sin(p1) * cos(p2) * cos(dl)) / FC_DEG;
    return b < 0 ? b + 360.0 : b;
}

void geo_destination(double lat, double lon, double bearingDeg, double distM, double* outLat, double* outLon)
{
    double p = lat * FC_DEG, b = bearingDeg * FC_DEG, d = distM / FC_EARTH_R;
    double p2 = asin(fc_clamp(sin(p) * cos(d) + cos(p) * sin(d) * cos(b), -1.0, 1.0));
    double l2 = lon + atan2(sin(b) * sin(d) * cos(p), cos(d) - sin(p) * sin(p2)) / FC_DEG;
    *outLat = p2 / FC_DEG;
    *outLon = fmod(l2 + 540.0, 360.0) - 180.0;
}

int fixed_step_advance(FixedStep* fs, double frameDt)
{
    int n;
    fs->accumulator += frameDt;
    n = (int)(fs->accumulator / fs->step);
    fs->accumulator -= n * fs->step;
    return n > fs->maxSteps ? fs->maxSteps : n;   /* drop time rather than spiral */
}

double platform_time_seconds(void)
{
    static long long freq = 0;
    long long now;
    if (!freq) QueryPerformanceFrequency(&freq);
    QueryPerformanceCounter(&now);
    return (double)now / (double)freq;
}
