"""Turns the aircraft files in "3d models" into src/csharp/models/*.bin, which are built into the exe.

    python tools/convert.py [747 a380 a350 777 787]

Body axes of the game: x right, y up, z aft, origin at the centre of gravity; the ground is at -gear height.
"""
import os, struct, sys, zlib
import numpy as np
from PIL import Image
import readers, mesh
from readers import Part

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); SRC, OUT = f'{ROOT}/3d models/', f'{ROOT}/src/csharp/models/'
KINDS = dict(body=0, gear_nose=1, gear_main=2, doors=3, flap=4, spoiler=5, spoiler_out=6, aileron=7, flaperon=8, elevator=9, rudder=10, slat=11, steer=12, gear_doors=13)

class Spec:
    """gear: height of the centre of gravity, main: main gear behind the nose, main_z: the same point in body axes (FlightPhysicsEngine.cpp).
    flaps: (x, trailing edge z, y) at both ends of each panel, then its depth there. surfaces: the same for the others, slats by their leading edge, the rudder as (y, trailing edge z). sheet: picture sizes in the atlas."""
    def __init__(s, gear, main, main_z, flaps, surfaces, tris, sheet, size=(2048, 2048)): s.gear, s.main, s.main_z, s.flaps, s.surfaces, s.tris, s.sheet, s.size = gear, main, main_z, flaps, surfaces, tris, sheet, size

SPEC = {
    '747': Spec(5.1, 34.65, 1.7, [((4.0, 37.6, 3.2), (9.6, 39.1, 3.95), 3.2, 2.6), ((12.4, 40.4, 4.3), (21.8, 45.5, 5.5), 2.5, 1.7)],
                dict(aileron=[((22.6, 45.98, 5.6), (28.6, 49.34, 6.24), 1.5, 1.15)], flaperon=[((9.9, 39.2, 4.0), (12.1, 40.25, 4.3), 2.5, 2.5)], elevator=[((2.6, 67.73, 7.58), (10.4, 69.83, 8.8), 1.9, .8)], rudder=[((9.7, 67.46), (17.3, 70.48), 3.0, 1.4)],
                     slat=[((4.6, 24.36, 3.71), (10.2, 29.63, 4.46), .9, .9), ((13.2, 32.24, 4.8), (19.4, 37.86, 5.44), .8, .7), ((22.2, 40.3, 5.69), (28.4, 45.6, 6.1), .65, .5)]), 26000,
                {'FuselageLeft': (1024, 1024), 'FuselageRight': (1024, 1024), 'WingLeft': (512, 512), 'WingRight': (512, 512), 'VertStabsLeft': (512, 512), 'VertStabsRight': (512, 512), 'Engines': (512, 512), 'LPYLON': (256, 256), 'RPYLON': (256, 256), 'Parts1': (512, 512), 'Windshield': (256, 256)}),
    'a380': Spec(5.7, 34.8, 1.8, [((4.6, 36.95, 3.3), (13.0, 39.15, 5.4), 3.4, 2.7), ((14.6, 39.8, 5.75), (25.0, 43.65, 6.9), 2.7, 2.0)],
                 dict(aileron=[((25.6, 43.85, 6.93), (36.8, 48.36, 7.77), 1.9, 1.15)], elevator=[((2.6, 67.93, 7.63), (14.2, 71.89, 8.84), 2.2, 1.0)], rudder=[((11.9, 67.53), (23.3, 72.36), 3.1, 1.5)],
                      slat=[((5.6, 21.98, 4.6), (13.0, 27.6, 5.68), .9, .9), ((16.6, 30.17, 5.97), (24.2, 35.29, 6.59), .85, .75), ((27.0, 37.26, 6.77), (38.0, 44.7, 7.48), .7, .5)]), 34000,
                 {'FUSELAGE_GAUCHE': (2048, 570), 'FUSELAGE_DROIT': (2048, 570), 'UNDER_WINGS': (512, 512), 'WINGS': (512, 512), 'NACEL_R': (300, 480), 'NACEL_L': (300, 480)}),
    'a350': Spec(4.8, 32.48, 1.5, [((3.7, 35.86, 4.3), (9.4, 36.05, 5.35), 2.9, 2.4), ((11.0, 36.5, 5.62), (22.4, 41.0, 6.88), 2.3, 1.4)],
                 dict(aileron=[((22.9, 41.2, 6.93), (29.4, 44.0, 7.54), 1.35, .9)], elevator=[((2.2, 63.98, 6.99), (8.9, 66.5, 7.68), 1.6, .75)], rudder=[((9.2, 62.78), (16.6, 66.29), 2.4, 1.1)],
                      slat=[((4.2, 24.0, 4.71), (9.0, 27.5, 5.44), .85, .85), ((12.2, 29.77, 5.93), (29.4, 42.2, 7.6), .7, .45)]), 27000, {}, (4, 4)),
    '777': Spec(4.9, 32.0, 1.6, [((3.8, 35.04, 4.15), (9.4, 35.12, 5.05), 2.8, 2.3), ((11.4, 35.6, 5.38), (23.2, 39.75, 6.85), 2.2, 1.3)],
                dict(aileron=[((23.8, 40.01, 6.92), (29.0, 42.2, 7.54), 1.3, .95)], flaperon=[((9.7, 35.2, 5.1), (11.1, 35.5, 5.34), 2.25, 2.2)], elevator=[((2.2, 60.32, 6.41), (10.0, 63.5, 7.56), 1.7, .8)], rudder=[((9.3, 59.36), (17.8, 62.71), 2.5, 1.1)],
                     slat=[((4.2, 22.15, 4.72), (8.4, 25.11, 5.21), .85, .85), ((11.6, 27.37, 5.58), (29.2, 39.87, 7.63), .7, .45)]), 99999, {'image': (1024, 1024)}, (1024, 1024)),
    '787': Spec(4.4, 31.1, 1.4, [((3.4, 34.28, 3.55), (8.9, 34.56, 4.6), 2.7, 2.2), ((10.6, 34.78, 4.88), (20.6, 38.72, 6.28), 2.1, 1.3)],
                dict(aileron=[((21.1, 38.91, 6.34), (26.8, 41.46, 7.13), 1.25, .85)], flaperon=[((9.2, 34.6, 4.65), (10.3, 34.74, 4.83), 2.15, 2.1)], elevator=[((2.2, 59.73, 6.29), (9.0, 62.2, 7.3), 1.55, .75)], rudder=[((8.4, 59.36), (15.7, 62.3), 2.3, 1.0)],
                     slat=[((4.0, 23.3, 4.3), (8.3, 26.15, 4.77), .85, .85), ((11.6, 28.5, 5.17), (27.4, 39.6, 7.24), .65, .45)]), 99999, {'image': (2048, 2048)}),
}

def moved(parts, m, t):
    """m: 3x3 with rows = game axes."""
    for q in parts: q.p = (q.p + np.array(t)) @ np.array(m, float).T
    return parts

def gear_pieces(parts, test):
    """Splits joined pieces that pass test(lo, hi) out of the parts."""
    p = np.concatenate([q.p for q in parts]); lab = mesh.pieces(p, 2e-3); n = lab.max() + 1; lo = np.full((n, 3), 1e9); hi = -lo
    np.minimum.at(lo, lab, p.min(1)); np.maximum.at(hi, lab, p.max(1)); yes = np.array([test(a, b) for a, b in zip(lo, hi)])[lab]; o = 0; rest, out = [], []
    for q in parts:
        s = yes[o:o + len(q.p)]; o += len(q.p)
        for keep, bag in ((~s, rest), (s, out)):
            if keep.any(): bag.append(Part(q.name, q.p[keep], q.uv[keep], q.color, q.image))
    return rest, out

def a350():
    P = readers.glb(SRC + 'airbus-a350/source/untitled.glb'); s = .02528; moved(P, np.diag([-s, s, -s]), (-4786.8, 0, 164.64))
    # SketchUp stores every face twice, once per side: keep the outer side
    p = np.concatenate([q.p for q in P]); part = np.repeat(np.arange(len(P)), [len(q.p) for q in P]); lab = mesh.pieces(p, 2e-3)
    c = np.array([p[lab == i].reshape(-1, 3).mean(0) for i in range(lab.max() + 1)])[lab]; big = np.bincount(lab)[lab] > 5000
    mid = p.mean(1); c[big] = np.c_[0 * mid[big, 0], 0 * mid[big, 0] + 5.2, mid[big, 2]]; n = np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]); n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-12
    score = (n * (mid - c)).sum(1) - 100 * (part == 10); key = np.sort(mesh.weld(p.reshape(-1, 3), 2e-3)[1].reshape(-1, 3), 1); _, g = np.unique(key, axis=0, return_inverse=True)
    o = np.lexsort((-score, g.ravel())); keep = np.zeros(len(p), bool); keep[o[np.r_[True, np.diff(g.ravel()[o]) != 0]]] = True
    for i, q in enumerate(P): k = keep[part == i]; q.p, q.uv = q.p[k], q.uv[k]
    P = [q for q in P if len(q.p)]
    return gear_pieces(P, lambda lo, hi: lo[1] < 1.6 and max(abs(lo[0]), abs(hi[0])) < 6.5 and hi[1] < 4.9)

def cut(parts, test): return [Part(q.name, q.p[k], q.uv[k], q.color, q.image) for q in parts for k in [test(q.p.mean(1))] if k.any()]
def near(g, nose): return cut(g, lambda c: (c[:, 2] < 10) == nose)

def legs():
    """The A350's landing gear: (nose leg, left main leg, one wheel of it), wheels standing on y = 0, main leg centred on x = z = 0."""
    g = a350()[1]; nose, main = near(g, True), cut(g, lambda c: (c[:, 2] > 10) & (c[:, 0] > 0)); moved(nose, np.eye(3), (0, 0, -4.645)); moved(main, np.eye(3), (-5.225, 0, -32.48)); return nose, main

def shift(parts, x=0, z=0, s=1, mirror=False, y=1):
    out = [Part(q.name, q.p * [-s if mirror else s, s * y, s] + [x, 0, z], q.uv, q.color, q.image) for q in parts]
    return out

def pair(leg, x, z, s=1, y=1): return shift(leg, x, z, s, y=y) + shift(leg, -x, z, s, True, y)

def six(leg):
    """A bogie with a third axle."""
    wheels = cut(leg, lambda c: (c[:, 1] < 1.5) & (c[:, 2] > .15) & (np.abs(c[:, 0]) > .3))
    return shift(leg, z=-.94) + shift(wheels, z=.94)

def split(parts, name): a = [q for q in parts if name(q)]; return [q for q in parts if not name(q)], a

def load(which):
    """Parts by group; nose at z = 0, ground at y = 0, metres. Main gear distance behind the nose is SPEC['main']."""
    if which == 'a350': body, g = a350(); f, m = near(g, True), near(g, False); return dict(body=body, gear_nose=f, gear_main=m)
    if which == '747':
        d = SRC + 'air-force-one-boeing-747-vc-25ab/'; P = readers.blend(d + 'source/USAF747.blend', d + 'textures'); k = 64.4 / 15.64
        moved(P, [[-k, 0, 0], [0, 0, k], [0, k, 0]], (0, 7.97, 1.0)); P, doors = split(P, lambda q: q.name.startswith(('CoversClosed', 'CoversFrontClosed')))
        P, nose = split(P, lambda q: q.name.startswith(('LGFront', 'CoversFrontOpen'))); P, main = split(P, lambda q: q.name.startswith(('LGBack', 'CoverOpen')))
        nose, a = split(nose, lambda q: 'Open' in q.name); main, b = split(main, lambda q: 'Open' in q.name)
        return dict(body=[q for q in P if 'Glass' not in q.name], gear_nose=nose, gear_main=main, doors=doors, gear_doors=a + b)
    if which == '787':
        P = readers.glb(SRC + 'boeing-787-9/source/Boeing 787-9.glb'); P = [P[i] for i in (0, 2, 4, 5, 10, 11, 14, 15, 16, 17, 18, 19, 20, 21)]
        for q in P: q.color = (1, 1, 1, 1)
        moved(P, np.diag([-1, 1, -1]), (0, 5.35, -28.25)); body, _ = gear_pieces(P, lambda lo, hi: lo[1] > 2.2 and hi[1] < 3.1 and max(abs(lo[0]), abs(hi[0])) < 2.2 and 29 < lo[2] < 33)
        nose, main = legs(); return dict(body=body, gear_nose=shift(nose, z=5.3, s=.95), gear_main=pair(main, 4.9, 31.1, .96))
    if which == '777':
        P = readers.glb(SRC + 'emirates-boeing-777-200/source/Emirates Boeing 777-200.glb'); P = [P[i] for i in (4, 7, 8, 9, 10, 13, 16)]; k = 64.8 / 65.39
        for q in P: q.color = (1, 1, 1, 1)
        moved(P, np.diag([-k, k, -k]), (0, 5.2, -31.9)); nose, main = legs(); return dict(body=P, gear_nose=shift(nose, z=6.1), gear_main=pair(six(main), 5.49, 32.0, .97))
    if which == 'a380':
        P = readers.obj(SRC + 'a380/source/0e7ef9ae8a05407ca6b295c1e80ff263.zip'); k = .001; P = [q for q in P if q.name.split('|')[1] not in ('B4', 'B1', 'WELDING', 'SCREEN')]
        moved(P, [[0, 0, -k], [0, k, 0], [k * 72.7 / 79, 0, 0]], (-4152.6, 5200, 0)); nose, main = legs()
        return dict(body=P, gear_nose=shift(nose, z=5.2, s=1.05), gear_main=pair(main, 6.1, 33.2, 1) + pair(six(main), 2.75, 36.4, 1))

def clip(a, plane):
    """Cuts triangles (n,3,5: position and texture) with a plane (normal, offset). Returns (kept where normal*p > offset, the rest)."""
    d = a[:, :, :3] @ plane[:3] - plane[3]; n = (d > 0).sum(1); yes, no = [a[n == 3]], [a[n == 0]]
    for k in (1, 2):
        s, e = a[n == k], d[n == k]
        if not len(s): continue
        lone = ((e > 0) == (k == 1)).argmax(1); i = (lone[:, None] + np.arange(3)) % 3; r = np.arange(len(s))[:, None]; s, e = s[r, i], e[r, i]
        cuts = [s[:, 0] + (s[:, j] - s[:, 0]) * (e[:, 0] / (e[:, 0] - e[:, j]))[:, None] for j in (1, 2)]
        tip = np.stack([s[:, 0], *cuts], 1); rest = np.concatenate([np.stack([cuts[0], s[:, 1], s[:, 2]], 1), np.stack([cuts[0], s[:, 2], cuts[1]], 1)])
        (yes if k == 1 else no).append(tip); (no if k == 1 else yes).append(rest)
    return np.concatenate(yes), np.concatenate(no)

def carve(body, a, b, da, db, up=1, thick=1.4):
    """Cuts a control surface out of the body: from station a to b (x, y, z of its free edge), da and db deep; negative depths take a leading edge.
    up: axis across the skin, 1 for wings and tailplanes, 0 for the fin. Returns (pieces, frame) with the frame that the closing walls need."""
    ax = 1 - up; side = 1 if b[ax] > a[ax] else -1; s0, s1 = a[ax] * side, b[ax] * side; run = s1 - s0; k = (b[2] - db - a[2] + da) / run; z0 = a[2] - da; way = np.sign(da); reach = max(abs(da), abs(db))
    across = np.zeros(3); across[ax] = side; planes = [np.r_[across, s0], np.r_[-across, -s1], np.array([*(-k * way * across + [0, 0, way]), way * (z0 - k * s0)])]; out = []
    for q in body:
        c = q.p; s = c[:, :, ax] * side; m = c.mean(1); u = s.mean(1) - s0; edge = a[2] + u * (b[2] - a[2]) / run; far = c[:, :, 2].max(1) - edge if way > 0 else edge - c[:, :, 2].min(1)
        sel = (s.max(1) > s0) & (s.min(1) < s1) & (np.abs(m[:, up] - a[up] - u * (b[up] - a[up]) / run) < thick) & (far > -reach - 3) & (way * (m[:, 2] - edge) < 3)
        if not sel.any(): continue
        w = np.concatenate([c[sel], q.uv[sel]], 2); rest = []
        for pl in planes: w, no = clip(w, pl); rest.append(no)
        if len(w): out.append(Part(q.name, w[:, :, :3], w[:, :, 3:], q.color, q.image))
        r = np.concatenate([np.concatenate([c[~sel], q.uv[~sel]], 2), *rest]); q.p, q.uv = r[:, :, :3], r[:, :, 3:]
    return out, (ax, up, side, s0, s1, z0, k, way)

def outline(parts, frame, value, along, stations):
    """Lowest and highest skin where a cut plane meets the pieces. value: distance of points to that plane; along: the coordinate that the stations count."""
    p = np.concatenate([q.p for q in parts]); on = np.abs(value(p)) < 1e-4; t = p[:, :, frame[1]]; s = along(p); lo, hi = np.full(len(stations), np.nan), np.full(len(stations), np.nan)
    A, B = [np.concatenate([v[:, i][on[:, i] & on[:, (i + 1) % 3]] for i in range(3)]) for v in (s, t)], [np.concatenate([v[:, (i + 1) % 3][on[:, i] & on[:, (i + 1) % 3]] for i in range(3)]) for v in (s, t)]
    for i, x in enumerate(stations):
        hit = (np.minimum(A[0], B[0]) <= x) & (np.maximum(A[0], B[0]) >= x) & (np.abs(A[0] - B[0]) > 1e-9)
        if hit.any(): f = (x - A[0][hit]) / (B[0][hit] - A[0][hit]); v = A[1][hit] + f * (B[1][hit] - A[1][hit]); lo[i], hi[i] = v.min(), v.max()
    good = ~np.isnan(lo)
    if not good.any(): return None
    return np.interp(stations, stations[good], lo[good]), np.interp(stations, stations[good], hi[good])

GREY, DARK = (.62, .64, .66, 1), (.10, .10, .11, 1)
def sheet3(rows, color):
    """Quads between neighbouring rows of points."""
    r = np.asarray(rows, float); a, b, c, d = r[:-1, :-1], r[:-1, 1:], r[1:, 1:], r[1:, :-1]; p = np.concatenate([np.stack([a, b, c], 2).reshape(-1, 3, 3), np.stack([a, c, d], 2).reshape(-1, 3, 3)]); return Part('fill', p, np.zeros((len(p), 3, 2)), color)

def close(parts, frame, body, nose):
    """Walls for the hole in the body and for the surface, whose rounded nose reaches that far into the hole. Returns the hinge line: both ends, at mid thickness."""
    ax, up, side, s0, s1, z0, k, way = frame; at = lambda s, t, z: np.stack([s * side if i == ax else t if i == up else z for i in range(3)], -1); hinge = lambda s: z0 + (s - s0) * k
    st = np.linspace(s0 + .004, s1 - .004, max(4, int((s1 - s0) / 1.2) + 1)); lo, hi = outline(parts, frame, lambda p: p[:, :, 2] - hinge(p[:, :, ax] * side), lambda p: p[:, :, ax] * side, st); z = hinge(st); mid, h = (lo + hi) / 2, (hi - lo) / 2
    front, flap = [], []
    front.append(sheet3([at(st, lo, z), at(st, hi, z)], DARK)); ring = [(1, 0), (.86, .45), (.5, .85), (0, 1), (-.5, .85), (-.86, .45), (-1, 0)]
    flap.append(sheet3([at(st, mid + h * .985 * u, z - way * nose * v) for u, v in ring], GREY))
    for s in (s0, s1):                                           # both ends, and the end of the nose
        z1 = np.concatenate([q.p for q in parts]); near = np.abs(z1[:, :, ax] * side - s) < 1e-4
        if near.any():
            e = z1[near][:, 2]; zs = np.linspace(hinge(s), e.max() if way > 0 else e.min(), 7)[:-1]; r = outline(parts, frame, lambda p: p[:, :, ax] * side - s, lambda p: p[:, :, 2], np.sort(zs))
            if r: zs = np.sort(zs); w = [at(np.full(len(zs), s), v, zs) for v in r]; front.append(sheet3(w, DARK)); flap.append(sheet3(w, GREY))
        i = 0 if s == s0 else -1; rim = at(np.full(len(ring), s), np.array([mid[i] + h[i] * .985 * u for u, _ in ring]), np.array([z[i] - way * nose * v for _, v in ring])); flap.append(sheet3([rim, np.tile(at(s, mid[i], z[i]), (len(ring), 1))], GREY))
    if nose < .6 and way > 0: front = front[:1]                   # plain hinges open no ends worth closing
    body.extend(front); parts.extend(flap); return at(st[0], mid[0], z[0]), at(st[-1], mid[-1], z[-1])

def strips(body, frame, depth, gap=.05):
    """Spoiler panels: the upper skin in front of the flap hinge, about two metres wide each."""
    ax, up, side, s0, s1, z0, k, way = frame; n = max(1, round((s1 - s0 - .6) / 2)); cuts = np.linspace(s0 + .3, s1 - .3, n + 1); out = []
    for q in body:
        c = q.p; s = c[:, :, 0] * side; z = c[:, :, 2]; h = z0 + (s.mean(1) - s0) * k; nm = np.cross(c[:, 1] - c[:, 0], c[:, 2] - c[:, 0]); nm /= np.linalg.norm(nm, axis=1, keepdims=True) + 1e-12
        sel = (s.max(1) > s0) & (s.min(1) < s1) & (np.abs(nm[:, 1]) > .8) & (z.max(1) > h - depth - 3) & (z.min(1) < h + 3) & (q.name != 'fill')
        if not sel.any(): continue
        w = np.concatenate([c[sel], q.uv[sel]], 2)
        for pl in (np.array([-k * side, 0, 1, z0 - depth - k * s0]), np.array([k * side, 0, -1, -(z0 - .02) + k * s0])): w = clip(w, pl)[0]
        for a, b in zip(cuts, cuts[1:]):
            v = w
            for pl in (np.array([side, 0, 0, a + gap / 2]), np.array([-side, 0, 0, -b + gap / 2])): v = clip(v, pl)[0]
            if len(v): out.append((q, v))
    if not out: return []
    top = np.concatenate([v[:, :, :3] for _, v in out]); xs = np.linspace(s0, s1, 9); mid = []           # the upper of the two skins: above the middle of what was found nearby
    for x in xs: near = top[np.abs(top[:, :, 0].mean(1) * side - x) < 1.6][:, :, 1]; mid.append((near.min() + near.max()) / 2 if len(near) else np.nan)
    mid = np.array(mid); good = ~np.isnan(mid); keep = []
    for q, v in out:
        m = v[:, :, :3].mean(1); v = v[m[:, 1] > np.interp(m[:, 0] * side, xs[good], mid[good])] + [0, .03, 0, 0, 0]
        if len(v): keep.append(Part(q.name, v[:, :, :3], v[:, :, 3:], q.color, q.image))
    return keep

def panels(body, spec):
    """All moving surfaces: [(kind, hinge point, hinge axis, parts)]. Axes point right for wings and tailplanes and up for the rudder."""
    out = []
    def add(kind, a, b, da, db, nose, up=1, thick=1.4):
        parts, frame = carve(body, a, b, da, db, up, thick); assert parts, f'no {kind} at {a}'
        p, q = close(parts, frame, body, nose); d = (q - p) / np.linalg.norm(q - p); at = p - [0, 0, .85 * nose if kind == 'flap' else 0]; out.append((kind, at, d * np.sign(d[1 - up]), parts)); return frame, p, d      # flaps turn about their hidden nose
    for i, (a, b, da, db) in enumerate(spec.flaps):
        for side in (1, -1):
            f, p, d = add('flap', (side * a[0], a[2], a[1]), (side * b[0], b[2], b[1]), da, db, 1.5 if i == 0 else 1.15); bag = strips(body, f, 1.5)
            if bag: k = f[6]; at = p + [0, .2, -1.5]; out.append(('spoiler_out' if i else 'spoiler', at, d * np.sign(d[0]), bag))
    for kind, rows in spec.surfaces.items():
        for a, b, da, db in rows:
            if kind == 'rudder': add(kind, (0, a[0], a[1]), (0, b[0], b[1]), da, db, .3, 0, 1.0); continue
            for side in (1, -1): add(kind, (side * a[0], a[2], a[1]), (side * b[0], b[2], b[1]), *((-da, -db, .45 * da) if kind == 'slat' else (da, db, .22)), thick=1.1)
    return out

def legs_apart(g, which):
    """Every gear leg with the hinge it folds about: the nose leg swings forward, wing legs inboard, the 747's body legs forward and the A380's aft."""
    out = []
    def leg(kind, parts, axis): p = np.concatenate([q.p for q in parts]).reshape(-1, 3); top = p[p[:, 1] > p[:, 1].max() - .5].mean(0); out.append((kind, top, np.array(axis, float), parts))
    rest, wheels = gear_pieces(g.pop('gear_nose'), lambda lo, hi: hi[1] < 1.4); leg('gear_nose', rest, (1, 0, 0)); p = np.concatenate([q.p for q in wheels]).reshape(-1, 3); out.append(('steer', (p.min(0) + p.max(0)) / 2, np.array([0, 1., 0]), wheels))
    main = g.pop('gear_main'); limit = {'747': 2.7, 'a380': 4.4}.get(which, 0)
    for side in (1, -1):
        leg('gear_main', cut(main, lambda c: c[:, 0] * side > limit), (0, 0, -side))
        if limit: leg('gear_main', cut(main, lambda c: (c[:, 0] * side > 0) & (c[:, 0] * side <= limit)), (1 if which == '747' else -1, 0, 0))
    return out

def atlas(parts, spec):
    """Packs the pictures into one sheet; returns it with a function from (image, uv) to sheet coordinates."""
    W, H = spec.size; sheet = Image.new('RGB', (W, H), 'white'); used = {}
    for q in parts:
        if q.image is not None: used.setdefault(id(q.image), (q.image, q.name.split('|')))
    if W < 64 or not used: return sheet, None, (.5, .5)
    if 'image' in spec.sheet:                                 # already one sheet: a small white corner for painted parts
        im = next(iter(used.values()))[0].resize((W, H), Image.LANCZOS); im.paste('white', (W - 8, H - 8, W, H)); return im, {id(q[0]): (0, 0, W, H) for q in used.values()}, ((W - 4) / W, (H - 4) / H)
    def want(name): return next((v for k, v in spec.sheet.items() if any(k == n.split('.')[0] for n in name)), None)
    items = sorted(((want(n) or tuple(max(16, int(v * min(1, 160 / max(im.size)))) for v in im.size), i, im) for i, (im, n) in used.items()), key=lambda t: (-t[0][1], -t[0][0])); place = {}; g = 4
    free = [(0, 0, W, H)]                                       # rectangles, cut by each picture
    for (w, h), i, im in [((40, 40), None, None)] + items:
        full = w >= W; bw, bh = (w if full else w + 2 * g), h + 2 * g; fit = [f for f in free if f[2] >= bw and f[3] >= bh]
        while not fit: w, h = int(w * .9), int(h * .9); bw, bh = w + 2 * g, h + 2 * g; fit = [f for f in free if f[2] >= bw and f[3] >= bh]
        f = min(fit, key=lambda f: (f[2] * f[3] if im else -f[0] - f[1])); free.remove(f); x, y = f[0], f[1]
        a, b = (f[0] + bw, f[1], f[2] - bw, bh), (f[0], f[1] + bh, f[2], f[3] - bh)
        if f[2] - bw > f[3] - bh: a, b = (f[0] + bw, f[1], f[2] - bw, f[3]), (f[0], f[1] + bh, bw, f[3] - bh)
        free += [q for q in (a, b) if q[2] > 8 and q[3] > 8]
        if im is None: white = ((x + bw / 2) / W, (y + bh / 2) / H); continue
        px = np.asarray(im.resize((w, h), Image.LANCZOS)); gx = 0 if full else g; sheet.paste(Image.fromarray(np.pad(px, ((g, g), (gx, gx), (0, 0)), 'edge')), (x, y)); place[i] = (x + gx, y + g, w, h)
    return sheet, place, white

def dxt1(im):
    """Block compression with all smaller copies: an eighth of the memory of plain pixels."""
    out = b''; levels = 0
    while True:
        w, h = im.size; a = np.asarray(im.resize((max(4, w), max(4, h))) if min(w, h) < 4 else im).astype(np.float32); H, W = a.shape[:2]
        b = a.reshape(H // 4, 4, W // 4, 4, 3).transpose(0, 2, 1, 3, 4).reshape(-1, 16, 3); m = b.mean(1, keepdims=True); c = b - m; cov = np.einsum('nij,nik->njk', c, c)
        v = np.ones((len(b), 3), np.float32)
        for _ in range(6): v = np.einsum('njk,nk->nj', cov, v); v /= np.linalg.norm(v, axis=1, keepdims=True) + 1e-9
        t = np.einsum('nij,nj->ni', c, v); lo, hi = t.min(1), t.max(1); inset = (hi - lo) / 32; e = [np.clip(m[:, 0] + v * q[:, None], 0, 255) for q in (hi - inset, lo + inset)]
        def pack(q): return (np.round(q[:, 0] / 255 * 31).astype(np.uint32) << 11) | (np.round(q[:, 1] / 255 * 63).astype(np.uint32) << 5) | np.round(q[:, 2] / 255 * 31).astype(np.uint32)
        def unpack(q): return np.stack([(q >> 11) * 255 / 31, (q >> 5 & 63) * 255 / 63, (q & 31) * 255 / 31], 1)
        p, q = pack(e[0]), pack(e[1]); p, q = np.maximum(p, q), np.minimum(p, q); A, B = unpack(p), unpack(q); pal = np.stack([A, B, (2 * A + B) / 3, (A + 2 * B) / 3], 1)
        idx = ((b[:, :, None] - pal[:, None]) ** 2).sum(3).argmin(2).astype(np.uint32); idx[p == q] = 0; bits = (idx << (2 * np.arange(16, dtype=np.uint32))).sum(1).astype(np.uint32)
        r = np.zeros(len(b), [('p', '<u2'), ('q', '<u2'), ('i', '<u4')]); r['p'], r['q'], r['i'] = p, q, bits; out += r.tobytes(); levels += 1
        if w == 1 and h == 1: return out, levels              # the chain has to reach 1 x 1, or it shows black
        im = im.resize((max(1, w // 2), max(1, h // 2)), Image.BOX)

def bake(parts, place, white, spec, share):
    """One vertex and index list for a group: simplified, with smooth normals."""
    P, U, C = [], [], []; lone = np.concatenate([q.p for q in parts]); lab = mesh.pieces(lone, 2e-3); o = 0
    lo = np.full((lab.max() + 1, 3), 1e9); hi = -lo; np.minimum.at(lo, lab, lone.min(1)); np.maximum.at(hi, lab, lone.max(1)); big = np.linalg.norm(hi - lo, axis=1)[lab] > .3; total = sum(len(q.p) for q in parts)
    for q in parts:
        k = big[o:o + len(q.p)]; o += len(q.p); p, uv = q.p[k], q.uv[k] * (q.image is not None)
        if not len(p): continue
        if share < 1:
            _, v = mesh.weld(np.c_[p.reshape(-1, 3), uv.reshape(-1, 2) * 4], 1e-3); first = np.unique(v, return_index=True)[1]; t = mesh.simplify(p.reshape(-1, 3)[first], v.reshape(-1, 3), max(60, int(len(p) * share)), .03 if len(p) < 3000 else .06)
            p, uv = p.reshape(-1, 3)[first][t], uv.reshape(-1, 2)[first][t]
        if q.image is not None and place:
            x, y, w, h = place[id(q.image)]; uv = uv - np.floor(uv.mean(1, keepdims=True) + 1e-6); uv = np.clip(uv, .001, .999) * [w / spec.size[0], h / spec.size[1]] + [x / spec.size[0], y / spec.size[1]]; col = (255, 255, 255, 255)
        else: uv = np.tile(np.array(white, float), (len(p), 3, 1)); col = tuple(int(255 * (12.92 * c if c < .0031 else 1.055 * c ** (1 / 2.4) - .055)) if q.linear else int(255 * c) for c in q.color[:3]) + (255,)
        if 'Translucent_Glass' in q.name: col = (74, 72, 62, 0)      # cabin windows: alpha 0 is lit at night
        P.append(p); U.append(uv); C.append(np.tile(np.array(col, np.uint8), (len(p) * 3, 1)))
    p, uv, col = np.concatenate(P), np.concatenate(U).reshape(-1, 2), np.concatenate(C); n = mesh.normals(p).reshape(-1, 3); p = p.reshape(-1, 3)
    v = np.zeros(len(p), [('p', '<i2', 3), ('u', '<u2', 2), ('n', 'i1', 3), ('c', 'u1', 4), ('x', 'u1')]); v['p'] = np.round(p / 45 * 32767); v['u'] = np.round(uv * 65535); v['n'] = np.round(n * 12) * 10; v['c'] = col
    un, idx = np.unique(v, return_inverse=True); assert len(un) < 65536, 'too many points for 16-bit indices'
    return un.tobytes(), idx.ravel().astype('<u2').tobytes(), len(un), len(idx.ravel()) // 3

def convert(which):
    spec = SPEC[which]; g = load(which); t = [0, -spec.gear, spec.main_z - spec.main]
    for q in sum(g.values(), []): q.linear = which == 'a350' or 'Color_' in q.name or 'Gainsboro' in q.name
    moving = panels(g['body'], spec) + legs_apart(g, which); b = np.concatenate([q.p for q in g['body']]); nose, tail = b[:, :, 2].min(), b[:, :, 2].max(); near = b.reshape(-1, 3); near = near[np.abs(near[:, 2] - nose - (tail - nose) * .62) < 3]; near = near[np.abs(near[:, 0]) < 3.7]
    top, low, half = near[:, 1].max(), near[:, 1].min(), np.abs(near[:, 0]).max(); tip = b.reshape(-1, 3)[b[:, :, 0].argmax()]
    sheet, place, white = atlas([q for v in g.values() for q in v] + [q for m in moving for q in m[3]], spec); tex, levels = dxt1(sheet); share = spec.tris / sum(len(q.p) for q in g['body']); made = []
    items = [(k, np.zeros(3), np.zeros(3), v) for k, v in g.items() if v] + moving
    for kind, at, axis, parts in items:
        drop = .35 if kind in ('gear_nose', 'gear_main', 'steer') else 0          # legs are stored hanging; the struts take up the rest on the ground
        for q in parts: q.p = q.p + t - [0, drop, 0]
        made.append((KINDS[kind], at + t - [0, drop, 0] if at.any() else at, axis, *bake(parts, place, white, spec, .6 if kind.startswith(('gear', 'steer', 'doors')) else share)))
    head = struct.pack('<4s8f4i', b'LZ01', nose + t[2], tail + t[2], (top + low) / 2 + t[1], half * 2, top - low, tip[0], tip[1] + t[1], tip[2] + t[2], *spec.size, levels, len(made))
    data = head + b''.join(struct.pack('<i6f2i', k, *at, *ax, n, m) for k, at, ax, _, _, n, m in made) + tex + b''.join(v + i for _, _, _, v, i, _, _ in made); os.makedirs(OUT, exist_ok=True); z = zlib.compress(data, 9)
    open(f'{OUT}{which}.bin', 'wb').write(z); print(which, 'nose %.2f tail %.2f centre %.2f fuselage %.2f x %.2f tip %s' % (nose + t[2], tail + t[2], (top + low) / 2 + t[1], half * 2, top - low, (tip + t).round(2)), [(k, n, m) for k, _, _, _, _, n, m in made], len(z) // 1024, 'KB', flush=True)
    return sheet

if __name__ == '__main__':
    for w in sys.argv[1:] or list(SPEC): convert(w)
