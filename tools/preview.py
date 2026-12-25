"""Quick flat-shaded pictures of a list of parts, for checking a conversion. Painter's algorithm, colours sampled at triangle centres."""
import numpy as np
from PIL import Image, ImageDraw

def colours(part):
    c = np.tile(np.array(part.color[:3]) * 255, (len(part.p), 1))
    if part.image is not None:
        a = np.asarray(part.image); uv = part.uv.mean(1) % 1
        c = a[np.minimum((uv[:, 1] * a.shape[0]).astype(int), a.shape[0] - 1), np.minimum((uv[:, 0] * a.shape[1]).astype(int), a.shape[1] - 1), :3].astype(float)
    return c

def draw(parts, path, right, up, size=(1000, 560), tint=None):
    """right, up: view axes in model space."""
    r, u = np.array(right, float), np.array(up, float); r /= np.linalg.norm(r); u -= r * (u @ r); u /= np.linalg.norm(u); f = np.cross(u, r)   # f points into the picture
    P = np.concatenate([q.p for q in parts]); C = np.concatenate([tint[i] * np.ones((len(q.p), 1)) if tint else colours(q) for i, q in enumerate(parts)])
    n = np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0]); n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-12
    C = C * (0.45 + 0.55 * np.abs(n @ (0.5 * u - 0.6 * f + 0.3 * r)))[:, None]
    X, Y, Z = P @ r, P @ u, (P @ f).mean(1); k = min(size[0] / np.ptp(X), size[1] / np.ptp(Y)) * 0.95
    X = (X - (X.max() + X.min()) / 2) * k + size[0] / 2; Y = size[1] / 2 - (Y - (Y.max() + Y.min()) / 2) * k
    im = Image.new('RGB', size, (120, 160, 200)); d = ImageDraw.Draw(im)
    for i in np.argsort(-Z): d.polygon([(X[i, j], Y[i, j]) for j in range(3)], fill=tuple(C[i].clip(0, 255).astype(int)))
    im.save(path)
