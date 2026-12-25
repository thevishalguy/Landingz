"""Readers for the aircraft source files. Each returns a list of Part: triangles with corner positions, texture coordinates and a material."""
import io, json, struct, zipfile
import numpy as np
from PIL import Image

class Part:
    linear = False                                               # colour given in linear light (glTF)
    def __init__(s, name, p, uv, color=(1, 1, 1, 1), image=None):
        s.name, s.p, s.uv, s.color, s.image = name, np.asarray(p, float).reshape(-1, 3, 3), np.asarray(uv, float).reshape(-1, 3, 2), color, image

def glb(path):
    d = open(path, 'rb').read(); n = struct.unpack_from('<I', d, 12)[0]; g = json.loads(d[20:20 + n]); base = 28 + n
    kinds = {5120: 'i1', 5121: 'u1', 5122: '<i2', 5123: '<u2', 5125: '<u4', 5126: '<f4'}; width = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4}
    def acc(i):
        a = g['accessors'][i]; v = g['bufferViews'][a['bufferView']]; t = np.dtype(kinds[a['componentType']]); w = width[a['type']]
        o = base + v.get('byteOffset', 0) + a.get('byteOffset', 0); st = v.get('byteStride', t.itemsize * w)
        raw = np.lib.stride_tricks.as_strided(np.frombuffer(d, 'u1', count=st * (a['count'] - 1) + t.itemsize * w, offset=o), (a['count'], t.itemsize * w), (st, 1))
        return np.ascontiguousarray(raw).view(t).reshape(a['count'], w)
    images = []
    for im in g.get('images', []):
        v = g['bufferViews'][im['bufferView']]; o = base + v.get('byteOffset', 0); images.append(Image.open(io.BytesIO(d[o:o + v['byteLength']])).convert('RGB'))
    out = []
    def local(n):
        if 'matrix' in n: return np.array(n['matrix'], float).reshape(4, 4).T
        m = np.eye(4); x, y, z, w = n.get('rotation', (0, 0, 0, 1)); s = n.get('scale', (1, 1, 1))
        m[:3, :3] = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]) * s
        m[:3, 3] = n.get('translation', (0, 0, 0)); return m
    def walk(i, m):
        n = g['nodes'][i]; m = m @ local(n)
        for pr in g['meshes'][n['mesh']]['primitives'] if 'mesh' in n else []:
            p = acc(pr['attributes']['POSITION']); ix = acc(pr['indices']).ravel() if 'indices' in pr else np.arange(len(p))
            uv = acc(pr['attributes']['TEXCOORD_0']) if 'TEXCOORD_0' in pr['attributes'] else np.zeros((len(p), 2))
            mat = g['materials'][pr['material']] if 'material' in pr else {}; q = mat.get('pbrMetallicRoughness', {}); im = None
            if 'baseColorTexture' in q: im = images[g['textures'][q['baseColorTexture']['index']]['source']]
            w = (np.c_[p, np.ones(len(p))] @ m.T)[:, :3]
            out.append(Part(n.get('name', '') + '|' + mat.get('name', ''), w[ix], uv[ix], tuple(q.get('baseColorFactor', (1, 1, 1, 1))), im))
        for c in n.get('children', []): walk(c, m)
    for r in g['scenes'][g.get('scene', 0)]['nodes']: walk(r, np.eye(4))
    return out

def obj(path):
    """An .obj inside a zip, with its .mtl and pictures."""
    z = zipfile.ZipFile(path); names = {n.split('/')[-1].lower(): n for n in z.namelist()}
    mats, cur = {}, None
    for line in z.read(next(n for n in z.namelist() if n.lower().endswith('.mtl'))).decode('latin1').splitlines():
        t = line.split(None, 1)
        if len(t) < 2: continue
        if t[0] == 'newmtl': cur = mats[t[1].strip()] = dict(kd=(1, 1, 1), d=1.0, im=None)
        elif t[0] == 'Kd': cur['kd'] = tuple(map(float, t[1].split()[:3]))
        elif t[0] == 'd': cur['d'] = float(t[1].split()[0])
        elif t[0] == 'map_Kd':
            f = t[1].strip().replace('\\', '/').split('/')[-1].lower()
            if f in names: cur['im'] = Image.open(io.BytesIO(z.read(names[f]))).convert('RGB')
    v, vt, groups, name, mat, bag = [], [], {}, '', '', None
    for line in io.TextIOWrapper(z.open(next(n for n in z.namelist() if n.lower().endswith('.obj'))), 'latin1'):
        k = line[:2]
        if k == 'v ': v.append(line.split()[1:4])
        elif k == 'vt': vt.append(line.split()[1:3])
        elif k == 'f ':
            c = [q.split('/') for q in line.split()[1:]]
            c = [(int(q[0]) - 1 if q[0][0] != '-' else len(v) + int(q[0]), int(q[1]) - 1 if len(q) > 1 and q[1] else -1) for q in c]
            if bag is None: bag = groups.setdefault((name, mat), [])
            for i in range(1, len(c) - 1): bag += (c[0], c[i], c[i + 1])
        elif k in ('g ', 'o '): name = line[2:].strip(); bag = None
        elif line.startswith('usemtl'): mat = line[7:].strip(); bag = None
    v = np.array(v, float); vt = np.array(vt + [[0, 0]], float); out = []
    for (n, m), f in groups.items():
        f = np.array(f); q = mats.get(m, dict(kd=(.7, .7, .7), d=1, im=None)); uv = vt[f[:, 1]].copy(); uv[:, 1] = 1 - uv[:, 1]
        out.append(Part(n + '|' + m, v[f[:, 0]], uv, (*q['kd'], q['d']), q['im']))
    return out

class Blend:
    """Just enough of the .blend format: blocks, the structure table and pointers."""
    size = {'char': 1, 'uchar': 1, 'short': 2, 'ushort': 2, 'int': 4, 'float': 4, 'double': 8, 'int64_t': 8, 'uint64_t': 8, 'int8_t': 1}
    fmt = {'char': 'b', 'uchar': 'B', 'short': 'h', 'ushort': 'H', 'int': 'i', 'float': 'f', 'double': 'd', 'int64_t': 'q', 'uint64_t': 'Q', 'int8_t': 'b'}
    def __init__(s, path):
        s.d = d = open(path, 'rb').read()
        if d[:9] != b'BLENDER-v': raise ValueError('needs an uncompressed 64-bit little-endian .blend')
        o, s.at, s.all, s.codes = 12, {}, {}, {}
        while o < len(d):
            code, n, old, sdna, count = struct.unpack_from('<4siQii', d, o); code = code.strip(b'\0').decode(); o += 24
            s.at[old] = (o, n, sdna, count); s.all.setdefault(old, []).append((o, n, sdna)); s.codes.setdefault(code, []).append((o, n, sdna, count, old))
            if code == 'DNA1': s.dna(o)
            if code == 'ENDB': break
            o += n
        s.at.pop(0, None)
    def dna(s, o):
        d = s.d; o += 8
        def strings(o):
            n = struct.unpack_from('<i', d, o)[0]; o += 4; r = []
            for _ in range(n): e = d.index(b'\0', o); r.append(d[o:e].decode()); o = e + 1
            return r, (o + 3) & ~3
        names, o = strings(o); types, o = strings(o + 4); o += 4
        lens = struct.unpack_from(f'<{len(types)}H', d, o); o = (o + 2 * len(types) + 3) & ~3; o += 4
        n = struct.unpack_from('<i', d, o)[0]; o += 4; s.structs = []; s.byname = {}
        for i in range(n):
            t, k = struct.unpack_from('<HH', d, o); o += 4; off, fields = 0, {}
            for _ in range(k):
                ft, fn = struct.unpack_from('<HH', d, o); o += 4; nm = names[fn]; dims = [int(q[:-1]) for q in nm.split('[')[1:]]; c = int(np.prod(dims)) if dims else 1
                ptr = nm[0] in '*('; fields[nm.split('[')[0].strip('*()')] = (off, 'ptr' if ptr else types[ft], dims); off += (8 if ptr else lens[ft]) * c
            s.structs.append((types[t], fields)); s.byname[types[t]] = (fields, lens[t])
    def get(s, o, struct_name, path):
        """Value of a.b.c at file offset o; a pointer, number, array, text, or the offset of an embedded struct."""
        for k in path.split('.'):
            off, t, dims = s.byname[struct_name][0][k]; o += off
            if t == 'ptr': return struct.unpack_from('<Q', s.d, o)[0]
            if t in s.fmt:
                if t == 'char' and dims: return s.d[o:o + dims[0]].split(b'\0')[0].decode('utf8', 'replace')
                n = int(np.prod(dims)) if dims else 1; v = struct.unpack_from(f'<{n}{s.fmt[t]}', s.d, o); return np.array(v).reshape(dims) if dims else v[0]
            struct_name = t
        return o

def blend(path, folder):
    b = Blend(path); d, g = b.d, b.get; out = []; pics = {}; mats = {}
    def image(name):
        if name not in pics:
            try: pics[name] = Image.open(f'{folder}/{name}').convert('RGB')
            except FileNotFoundError: pics[name] = None
        return pics[name]
    for o, n, _, _, old in b.codes['MA']:                                       # first picture in the node tree
        im, tree = None, g(o, 'Material', 'nodetree'); node = g(b.at[tree][0], 'bNodeTree', 'nodes.first') if tree in b.at else 0
        while node in b.at:
            q = b.at[node][0]
            if g(q, 'bNode', 'idname') == 'ShaderNodeTexImage' and g(q, 'bNode', 'id') in b.at and im is None:
                f = g(b.at[g(q, 'bNode', 'id')][0], 'Image', 'name' if 'name' in b.byname['Image'][0] else 'filepath').replace('\\', '/').split('/')[-1]; im = f
            node = g(q, 'bNode', 'next')
        mats[old] = (g(o, 'Material', 'id.name')[2:], [g(o, 'Material', k) for k in 'rgb'], im)
    def layers(o, which):
        base = g(o, 'Mesh', which); p, n = g(base, 'CustomData', 'layers'), g(base, 'CustomData', 'totlayer'); w = b.byname['CustomDataLayer'][1]
        for i in range(n if p in b.at else 0):
            q = b.at[p][0] + i * w; yield g(q, 'CustomDataLayer', 'type'), g(q, 'CustomDataLayer', 'name'), g(q, 'CustomDataLayer', 'data')
    def arr(ptr, dtype, kind=None):
        """Mesh arrays sit right after their mesh, and Blender reuses freed addresses, so the block is chosen by place and structure too."""
        o, n = next((x[:2] for x in b.all[ptr] if x[0] > start and (kind is None or b.structs[x[2]][0] == kind)), b.at[ptr][:2]); dt = np.dtype(dtype); return np.frombuffer(d, dt, n // dt.itemsize, o)
    for o, *_ in b.codes['OB']:
        me = g(o, 'Object', 'data')
        start = b.at.get(me, (0,))[0]
        if g(o, 'Object', 'type') != 1 or me not in b.at: continue
        m = np.array(g(o, 'Object', 'object_to_world' if 'object_to_world' in b.byname['Object'][0] else 'obmat')).reshape(4, 4); q = b.at[me][0]; name = g(o, 'Object', 'id.name')[2:]
        v = lv = uv = None
        for t, nm, p in layers(q, 'vdata'):
            if p in b.at and t == 0: v = arr(p, [('co', '<f4', 3), ('x', 'V', b.byname['MVert'][1] - 12)], 'MVert')['co']
            elif p in b.at and nm == 'position': v = arr(p, '<f4').reshape(-1, 3)
        for t, nm, p in layers(q, 'ldata'):
            if p not in b.at: continue
            if t == 26: lv = arr(p, '<i4', 'MLoop').reshape(-1, 2)[:, 0]
            elif nm == '.corner_vert': lv = arr(p, '<i4')
            elif t == 16 and uv is None: uv = arr(p, [('uv', '<f4', 2), ('f', '<i4')], 'MLoopUV')['uv']
            elif t == 49 and uv is None: uv = arr(p, '<f4').reshape(-1, 2)
        poly = next((arr(p, [('start', '<i4'), ('n', '<i4'), ('mat', '<i2'), ('x', 'V2')], 'MPoly') for t, nm, p in layers(q, 'pdata') if t == 25 and p in b.at), None)
        if v is None or lv is None or poly is None: print('no geometry in', name, [x[:2] for w in ('vdata', 'ldata', 'pdata') for x in layers(q, w)]); continue
        world = (np.c_[v, np.ones(len(v))] @ m)[:, :3]; uv = np.zeros((len(lv), 2)) if uv is None else uv
        own, shared = g(o, 'Object', 'mat'), g(q, 'Mesh', 'mat'); slots = arr(shared, '<u8') if shared in b.at else []
        if own in b.at and g(o, 'Object', 'totcol'): slots = [a or (slots[i] if i < len(slots) else 0) for i, a in enumerate(arr(own, '<u8'))]
        for k in np.unique(poly['mat']):
            c = np.array([(st, st + i, st + i + 1) for st, n in poly[['start', 'n']][poly['mat'] == k].tolist() for i in range(1, n - 1)]).ravel()
            mn, rgb, pic = mats.get(int(slots[k]) if k < len(slots) else 0, ('', [.7] * 3, None)); t = uv[c].copy(); t[:, 1] = 1 - t[:, 1]
            out.append(Part(name + '|' + mn + '|' + str(pic), world[lv[c]], t, (*rgb, 1), image(pic) if pic else None))
    return out
