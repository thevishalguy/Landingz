"""Mesh operations used by the converter: joined pieces, smooth normals and edge-collapse simplification. numpy only."""
import numpy as np

def weld(rows, step):
    """Index of the unique row for each row, after rounding."""
    q = np.round(np.asarray(rows, float) / step).astype(np.int64); _, first, inv = np.unique(q, axis=0, return_index=True, return_inverse=True)
    return first, inv.ravel()

def pieces(p, step=1e-3):
    """Label of the joined piece each triangle (n,3,3) belongs to."""
    _, v = weld(p.reshape(-1, 3), step); t = v.reshape(-1, 3); lab = np.arange(v.max() + 1)
    while True:
        m = lab[t].min(1); new = lab.copy(); np.minimum.at(new, t.ravel(), np.repeat(m, 3)); new = new[new]
        if (new == lab).all(): break
        lab = new
    return np.unique(lab[t[:, 0]], return_inverse=True)[1].ravel()

def normals(p, crease=40, step=1e-3):
    """Corner normals: the average over neighbours at that point whose faces differ by less than the crease angle."""
    fn = np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]); area = np.linalg.norm(fn, axis=1, keepdims=True); unit = fn / np.maximum(area, 1e-12)
    _, v = weld(p.reshape(-1, 3), step); f = np.repeat(np.arange(len(p)), 3); order = np.argsort(v, kind='stable'); vs, fs = v[order], f[order]
    start = np.flatnonzero(np.r_[True, vs[1:] != vs[:-1]]); size = np.diff(np.r_[start, len(vs)]); out = np.zeros((len(v), 3)); limit = np.cos(np.radians(crease))
    for n in np.unique(size):                                    # all points shared by n corners at once
        g = fs[start[size == n][:, None] + np.arange(n)]; w = fn[g]; u = unit[g]; near = np.einsum('aik,ajk->aij', u, u) > limit
        near[:, np.arange(n), np.arange(n)] = True; out[order[start[size == n][:, None] + np.arange(n)]] = np.einsum('aij,ajk->aik', near.astype(float), w)
    out /= np.maximum(np.linalg.norm(out, axis=1, keepdims=True), 1e-12)
    return out.reshape(-1, 3, 3)

def simplify(pos, tri, keep, max_error, rounds=90):
    """Quadric edge collapse onto existing points, many independent collapses per round. pos: unique vertices, tri: (n,3) into them.
    Points on open edges (texture seams, cuts) only slide along that edge, so parts stay closed to within the error."""
    pos = np.asarray(pos, float); tri = tri[np.unique(np.sort(tri, 1), axis=0, return_index=True)[1]]; tri = tri[(tri[:, 0] != tri[:, 1]) & (tri[:, 1] != tri[:, 2]) & (tri[:, 0] != tri[:, 2])]; n = len(pos)
    def face(t): c = np.cross(pos[t[:, 1]] - pos[t[:, 0]], pos[t[:, 2]] - pos[t[:, 0]]); a = np.linalg.norm(c, axis=1); return c / np.maximum(a, 1e-14)[:, None], a
    nrm, a = face(tri); pl = np.c_[nrm, -(nrm * pos[tri[:, 0]]).sum(1)]; K = np.einsum('i,ij,ik->ijk', a, pl, pl); Q = np.zeros((n, 4, 4)); W = np.zeros(n)
    for k in range(3): np.add.at(Q, tri[:, k], K); np.add.at(W, tri[:, k], a)
    e = np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]]); s = np.sort(e, 1); _, first, c = np.unique(s[:, 0] * n + s[:, 1], return_index=True, return_counts=True); first = first[c == 1]
    a, b = e[first].T; d = pos[b] - pos[a]; m = np.cross(d, nrm[first % len(tri)]); size = np.linalg.norm(d, axis=1); m /= np.maximum(np.linalg.norm(m, axis=1), 1e-14)[:, None]
    pl = np.c_[m, -(m * pos[a]).sum(1)]; K = np.einsum('i,ij,ik->ijk', size ** 2, pl, pl)     # a wall along every open edge holds its shape
    for v in (a, b): np.add.at(Q, v, K)
    hom = np.c_[pos, np.ones(n)]
    banned = np.zeros(0, np.int64)                              # collapses that would fold the skin
    for r in range(rounds):
        if len(tri) <= keep: break
        e = np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]]); key = np.sort(e, 1); u, c = np.unique(key[:, 0] * n + key[:, 1], return_counts=True)
        a, b = u // n, u % n; fixed = np.zeros(n, bool); bad = c > 2; fixed[a[bad]] = fixed[b[bad]] = True
        one = c == 1; rim = np.bincount(a[one], minlength=n) + np.bincount(b[one], minlength=n); fixed |= rim > 2
        src, dst, one = np.r_[a, b], np.r_[b, a], np.r_[one, one]; ok = ~fixed[src] & (one | (rim[src] == 0)) & ~np.isin(src * n + dst, banned); src, dst = src[ok], dst[ok]
        if len(src) == 0: break
        cost = np.einsum('ij,ijk,ik->i', hom[dst], Q[src], hom[dst]) / np.maximum(W[src], 1e-14) + 1e-9 * ((pos[src] - pos[dst]) ** 2).sum(1)
        o = np.lexsort((cost, src)); first = np.r_[True, src[o][1:] != src[o][:-1]]; src, dst, cost = src[o][first], dst[o][first], cost[o][first]
        ok = cost < max_error ** 2; src, dst, cost = src[ok], dst[ok], cost[ok]
        if len(src) == 0: break
        lim = np.partition(cost, min(len(cost) - 1, max(50, int((len(tri) - keep) * 0.6))))[min(len(cost) - 1, max(50, int((len(tri) - keep) * 0.6)))]
        ok = cost <= lim; src, dst, cost = src[ok], dst[ok], cost[ok]
        rank = np.full(n, np.inf); rank[src] = np.argsort(np.argsort(cost, kind='stable'), kind='stable')              # the cheapest among neighbours goes first
        low = np.full(n, np.inf); np.minimum.at(low, a, rank[b]); np.minimum.at(low, b, rank[a]); go = rank[src] < low[src]; src, dst = src[go], dst[go]
        to = np.arange(n); to[src] = dst; moved = to[tri]; live = (moved[:, 0] != moved[:, 1]) & (moved[:, 1] != moved[:, 2]) & (moved[:, 0] != moved[:, 2])
        touched = (moved != tri).any(1) & live; n0, a0 = face(tri[touched]); n1, a1 = face(moved[touched]); flip = ((n0 * n1).sum(1) < 0.5) & (a0 > 1e-7) | (a1 < 1e-9)
        reject = np.zeros(n, bool); q = tri[touched][flip]; reject[q[moved[touched][flip] != q]] = True
        ok = ~reject[src]; banned = np.r_[banned, (src * n + dst)[~ok]]; src, dst = src[ok], dst[ok]
        to = np.arange(n); to[src] = dst; np.add.at(Q, dst, Q[src]); np.add.at(W, dst, W[src]); tri = to[tri]
        tri = tri[(tri[:, 0] != tri[:, 1]) & (tri[:, 1] != tri[:, 2]) & (tri[:, 0] != tri[:, 2])]
    return tri
