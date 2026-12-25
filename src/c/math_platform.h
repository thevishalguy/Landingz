/* math_platform.h - C math, geodesy, fixed-timestep and timing primitives.
 *
 * Axes (world and body share the convention, right-handed, Y up):
 *   world: +X east, +Y up, +Z south      body: +X right wing, +Y up, -Z nose
 */
#ifndef MATH_PLATFORM_H
#define MATH_PLATFORM_H

#ifdef FC_NO_WINSDK
/* cl.exe without a Windows SDK has no CRT headers: declare the few ucrtbase functions we use. */
#ifdef __cplusplus
extern "C" {
#endif
double __cdecl sin(double);  double __cdecl cos(double);   double __cdecl tan(double);
double __cdecl asin(double); double __cdecl acos(double);  double __cdecl atan2(double, double);
double __cdecl sqrt(double); double __cdecl pow(double, double); double __cdecl exp(double);
double __cdecl fabs(double); double __cdecl fmod(double, double); double __cdecl tanh(double);
void*  __cdecl calloc(unsigned __int64, unsigned __int64);
void   __cdecl free(void*);
#ifdef __cplusplus
}
#endif
#else
#include <math.h>
#include <stdlib.h>
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define FC_PI      3.14159265358979323846
#define FC_DEG     (FC_PI / 180.0)
#define FC_G       9.80665
#define FC_KT      0.514444          /* m/s per knot */
#define FC_FT      0.3048            /* m per foot */
#define FC_NM      1852.0            /* m per nautical mile */
#define FC_EARTH_R 6371008.8         /* WGS84 mean radius (2a+b)/3 */

typedef struct Vec3 { double x, y, z; } Vec3;
typedef struct Quat { double w, x, y, z; } Quat;

Vec3   v3(double x, double y, double z);
Vec3   v3_add(Vec3 a, Vec3 b);
Vec3   v3_sub(Vec3 a, Vec3 b);
Vec3   v3_scale(Vec3 a, double s);
Vec3   v3_cross(Vec3 a, Vec3 b);
double v3_dot(Vec3 a, Vec3 b);
double v3_len(Vec3 a);
double fc_clamp(double v, double lo, double hi);
/* moves v toward target by at most maxDelta */
double fc_approach(double v, double target, double maxDelta);
double fc_smoothstep(double lo, double hi, double v);

Quat   quat_mul(Quat a, Quat b);
Quat   quat_normalize(Quat q);
Vec3   quat_rotate(Quat q, Vec3 v);       /* body -> world */
Vec3   quat_rotate_inv(Quat q, Vec3 v);   /* world -> body */
Quat   quat_integrate(Quat q, Vec3 bodyRate, double dt);
/* heading clockwise from north, pitch nose-up, roll right-wing-down; radians */
Quat   quat_from_euler(double heading, double pitch, double roll);
void   quat_to_euler(Quat q, double* heading, double* pitch, double* roll);

/* Great-circle geodesy; degrees in and out, metres for distance. */
double geo_distance_m(double lat1, double lon1, double lat2, double lon2);
double geo_bearing_deg(double lat1, double lon1, double lat2, double lon2);
void   geo_destination(double lat, double lon, double bearingDeg, double distM, double* outLat, double* outLon);

typedef struct FixedStep { double accumulator, step; int maxSteps; int pad; } FixedStep;
/* returns how many fixed steps to run for this frame */
int    fixed_step_advance(FixedStep* fs, double frameDt);

double platform_time_seconds(void);       /* QueryPerformanceCounter */

#ifdef __cplusplus
}
#endif
#endif
