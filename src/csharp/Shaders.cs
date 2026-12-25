namespace Landingz;

/// <summary>GLSL sources. One lit shader with a material mode, one sky shader, and the cloud and lamp sprites.</summary>
static class Shaders
{
    /// <summary>Specialises a source for one surface kind.</summary>
    public static string With(string src, int mode, int lite) => src.Replace("#version 330", $"#version 330\n#define mode {mode}\n#define lite {lite}");

    // shared by sky, fog and reflections so the horizon always matches
    const string SkyFn = @"
uniform vec3 sunDir; uniform vec3 sunCol; uniform vec3 fogCol; uniform vec3 zenith; uniform vec3 sunGlow;
vec3 skyCol(vec3 d) {
  float y = max(d.y, 0.0);
  vec3 c = mix(fogCol, zenith, 1.0 - exp(-y * 3.4));
  float s = max(dot(d, sunDir), 0.0);
  return c + sunGlow * (pow(s, 5.0) * 0.10 + pow(s, 40.0) * 0.16);
}
vec3 grade(vec3 c) {                                                 // soft shoulder, a little contrast, slightly muted colour
  c *= 1.10; c = mix(c, 1.0 - 0.32 * exp((0.68 - c) / 0.32), step(0.68, c));
  c = mix(c, c * c * (3.0 - 2.0 * c), 0.14);
  return mix(vec3(dot(c, vec3(0.30, 0.59, 0.11))), c, 0.90);
}
";

    public const string Vs = @"#version 330
in vec3 vertexPosition; in vec2 vertexTexCoord; in vec3 vertexNormal; in vec4 vertexColor;
uniform mat4 mvp; uniform mat4 matModel; uniform mat4 lightVP;
uniform float flex; uniform float bias; uniform float squash;
out vec3 wpos; out vec3 nrm; out vec2 uv; out vec4 vcol; out vec4 lpos; out vec3 obj; out float hgt;
void main() {
  vec3 p = vertexPosition;
  float t = abs(p.x) / 30.0;
  p.y += flex * t * t;
  hgt = p.y;
  if (mode == 1) p.y = max(p.y, 0.0);
  obj = vertexPosition;
  wpos = (matModel * vec4(p, 1.0)).xyz; nrm = mat3(matModel) * vertexNormal; uv = vertexTexCoord; vcol = vertexColor;
  lpos = lightVP * vec4(wpos, 1.0);
  gl_Position = mvp * vec4(p, 1.0);
  if (squash > 0.5) gl_Position.z = -gl_Position.w + 0.02 * (2.002 * gl_Position.w - 0.1001); // cockpit: own 0.05-50 m range, always in front of the world
  gl_Position.z -= bias * gl_Position.w;
}";

    // mode: 0 plain, 1 terrain and water, 2 pavement and paint, 3 buildings, 4 aircraft, 5 foliage
    public const string Fs = @"#version 330
in vec3 wpos; in vec3 nrm; in vec2 uv; in vec4 vcol; in vec4 lpos; in vec3 obj; in float hgt;
uniform sampler2D texture0; uniform vec4 colDiffuse; uniform sampler2D detail; uniform sampler2D waves; uniform sampler2D shadowMap;
uniform vec3 ambient; uniform vec3 camPos; uniform vec3 origin;
uniform float fogDensity; uniform float night; uniform float emissive; uniform float wet; uniform float time; uniform float shadowOn; uniform float depthPass;
uniform vec3 lampPos; uniform vec3 lampDir; uniform float lampOn;
uniform vec4 field; uniform vec4 fieldBox; uniform vec4 land;   // field: threshold xz, runway direction. land: parcel size, dryness, snow
out vec4 finalColor;
" + SkyFn + @"
#if mode == 5
#define CUT discard
#else
#define CUT
#endif
float hash(vec2 p) { vec3 q = fract(vec3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return fract((q.x + q.y) * q.z); }
float sunlight(float nl) {
  if (shadowOn < 0.5) return 1.0;
  vec3 q = lpos.xyz / lpos.w * 0.5 + 0.5;
  vec2 e = abs(q.xy - 0.5) * 2.0;
  float edge = max(e.x, e.y);
  if (edge > 0.98 || q.z > 1.0) return 1.0;
  float b = mix(0.0011, 0.00022, nl) * (mode == 4 ? 2.6 : 1.0), size = float(textureSize(shadowMap, 0).x), s = 0.0, a = hash(gl_FragCoord.xy) * 6.283;
  vec2 r = vec2(cos(a), sin(a)) * 1.3 / size; b *= 2048.0 / size;
  s += step(q.z - b, texture(shadowMap, q.xy + r).r); s += step(q.z - b, texture(shadowMap, q.xy - r).r);
  if (lite == 1) return mix(s * 0.5, 1.0, smoothstep(0.85, 0.98, edge));
  s += step(q.z - b, texture(shadowMap, q.xy + vec2(-r.y, r.x)).r); s += step(q.z - b, texture(shadowMap, q.xy + vec2(r.y, -r.x)).r);
  return mix(s * 0.25, 1.0, smoothstep(0.85, 0.98, edge));
}
float band(float d, float w, float px) { return 1.0 - smoothstep(w - px * 0.5, w + px * 0.5 + 0.01, d); }

void main() {
  vec3 n = normalize(nrm);
  vec3 base, extra = vec3(0.0);
  float alpha = 1.0, gloss = 0.0, spec = 0.12, power = 48.0;
  vec3 toCam = camPos - wpos; float dist = length(toCam); vec3 view = toCam / max(dist, 0.001);

  if (mode == 5) {                                                   // cross-quad trees cut out of noise
    vec2 q = vec2(uv.x - 0.5, uv.y);
    vec4 ns = texture(detail, uv * 0.45 + vcol.rg * 7.0);
    bool keep; float shade = 1.0;
    if (vcol.a > 0.85) {
      float d = length(vec2(q.x / 0.47, (q.y - 0.62) / 0.39)) + (ns.r - 0.5) * 0.9 + (ns.b - 0.5) * 0.35;
      keep = d < 0.93 || (abs(q.x) < 0.028 && q.y < 0.45); shade = 0.50 + 0.62 * smoothstep(0.15, 0.95, q.y + q.x * 0.25) + (ns.b - 0.5) * 0.5;
    } else if (vcol.a > 0.5) {
      float tier = fract(q.y * 7.0), w = (1.0 - q.y) * 0.44 * (1.12 - 0.5 * tier) + (ns.b - 0.5) * 0.06;
      keep = (abs(q.x) < w && q.y > 0.08) || (abs(q.x) < 0.022 && q.y < 0.2); shade = 0.55 + 0.35 * (1.0 - tier) + q.y * 0.3;
    } else {
      vec2 c = vec2(q.x, q.y - 0.80); float ang = atan(c.y, c.x), rr = length(c * vec2(1.0, 1.35));
      keep = (rr < 0.17 + 0.24 * abs(cos(ang * 4.5 + vcol.r * 3.0)) && c.y > -0.22) || (abs(q.x + 0.03 * sin(q.y * 3.0)) < 0.016 && q.y < 0.82); shade = 0.6 + q.y * 0.45;
    }
    if (!keep) CUT;
    base = vcol.rgb * shade * 0.80; n = normalize(vec3(n.x * 0.4 + q.x, 0.9, n.z * 0.4)); spec = 0.0;
    if (depthPass > 0.5) { finalColor = vec4(1.0); return; }
  }
  if (depthPass > 0.5) { finalColor = vec4(1.0); return; }
  float cone = 0.0;

  if (mode == 1) {
    vec2 g = wpos.xz + origin.xz;
    float px = max(length(dFdx(g)), length(dFdy(g)));
    vec4 d1 = texture(detail, g / 8.0), d2 = texture(detail, g / 64.0), d3 = texture(detail, g / 1024.0);
    if (hgt < 0.0) {                                                 // sea
      vec2 w1 = texture(waves, g / 32.0 + time * vec2(0.021, 0.013)).xy - 0.5, w2 = texture(waves, g / 256.0 - time * vec2(0.006, 0.009)).xy - 0.5, w3 = lite == 1 ? vec2(0.0) : texture(waves, g / 2048.0 + time * 0.0012).xy - 0.5;
      vec2 w = w1 * 0.55 * exp(-dist / 900.0) + w2 * 0.42 * exp(-dist / 7000.0) + w3 * 0.30;
      n = normalize(vec3(w.x, 1.0, w.y));
      float f = 0.03 + 0.72 * pow(1.0 - max(dot(n, view), 0.0), 5.0);
      vec3 r = reflect(-view, n); r.y = abs(r.y);
      vec3 deep = mix(vec3(0.020, 0.105, 0.155), vec3(0.028, 0.085, 0.120), d3.r), shoal = mix(vec3(0.16, 0.38, 0.36), vec3(0.24, 0.31, 0.26), land.w);
      vec3 body = mix(shoal, deep, smoothstep(0.0, -15.0, hgt + (d3.r - 0.5) * 4.0)) * (ambient * 1.1 + sunCol * 0.5);
      float glint = pow(max(dot(r, sunDir), 0.0), 220.0) * 1.6 + pow(max(dot(r, sunDir), 0.0), 24.0) * 0.10;
      vec3 c = mix(body, skyCol(r) * 0.92, f) + sunCol * glint;
      float foam = smoothstep(-1.5, -0.1, hgt + (d1.r + d2.r - 1.0) * 1.8 + sin(time * 0.7 + d2.g * 9.0) * 0.35) + smoothstep(0.30, 0.42, length(w1)) * 0.25 * exp(-dist / 1200.0);
      c = mix(c, (ambient + sunCol * 0.7) * vec3(0.92, 0.95, 0.96), clamp(foam, 0.0, 0.75));
      float fg = exp(-pow(dist * fogDensity, 1.4));
      finalColor = vec4(grade(mix(skyCol(normalize(vec3(-view.x, 0.015, -view.z))), c, fg)), 1.0);
      return;
    }
    base = vcol.rgb;
    float farm = uv.x, town = uv.y, veg = 1.0 - land.w;
    // airfield frame: mown grass inside the fence, a perimeter road around it
    vec2 rel = wpos.xz - field.xy; vec2 al = vec2(dot(rel, vec2(field.z, -field.w)), dot(rel, vec2(field.w, field.z)));
    vec2 bx = max(fieldBox.xz - al, al - fieldBox.yw); float out_ = max(bx.x, bx.y);
    float inside = 1.0 - smoothstep(-2.0, 2.0, out_);
    farm *= 1.0 - inside; town *= 1.0 - inside;

    vec2 cs = land.xy; vec2 q = g / cs; vec2 cell = mod(floor(q), 256.0), f = fract(q);
    if (hash(cell + 9.0) > 0.55) { q.y *= 2.0; cell.y += 300.0 * floor(fract(g.y / cs.y) * 2.0); f.y = fract(q.y); }
    float h = hash(cell), aa = clamp(1.4 - px / 40.0, 0.0, 1.0);
    vec3 crop = h < 0.30 ? vec3(0.235, 0.330, 0.105) : h < 0.52 ? vec3(0.330, 0.395, 0.150) : h < 0.68 ? vec3(0.520, 0.455, 0.225) : h < 0.80 ? vec3(0.345, 0.255, 0.165) : vec3(0.180, 0.275, 0.110);
    crop = mix(crop, vec3(0.50, 0.42, 0.25) * (0.75 + 0.5 * h), land.z * 0.7);
    vec2 dir = hash(cell + 4.0) > 0.5 ? vec2(1.0, 0.0) : vec2(0.0, 1.0);
    if (lite == 0) crop *= 1.0 + 0.10 * sin(dot(g, dir) * 2.1) * clamp(1.0 - px * 1.2, 0.0, 1.0) + 0.05 * sin(dot(g, dir) * 0.26) * clamp(1.0 - px / 9.0, 0.0, 1.0);
    vec2 ed = min(f, 1.0 - f) * vec2(cs.x, cs.y * (q.y != g.y / cs.y ? 0.5 : 1.0)); float edge = min(ed.x, ed.y);
    crop = mix(crop, vec3(0.13, 0.19, 0.075), band(edge + (d1.r - 0.5) * 3.0, 3.0, px) * 0.85 * aa);
    base = mix(base, crop, clamp(farm, 0.0, 1.0) * veg);

    // town: blocks 128 x 64 m, streets between them, gardens and roofs implied at distance
    vec2 s = abs(fract(g / vec2(128.0, 64.0) + 0.5) - 0.5) * vec2(128.0, 64.0); float street = min(s.x, s.y);
    vec2 lot = floor(g / 16.0); float lh = hash(mod(lot, 4096.0));
    vec3 yard = mix(base * 0.95, lh > 0.5 ? vec3(0.42, 0.40, 0.37) : vec3(0.50, 0.44, 0.38), (lh > 0.72 ? 0.55 : 0.22) + 0.25 * smoothstep(1500.0, 5000.0, dist));
    vec3 tar = vec3(0.225, 0.225, 0.230);
    float sf = clamp(1.3 - px / 14.0, 0.0, 1.0);
    yard = mix(yard, vec3(0.50, 0.49, 0.47), band(street, 5.6, px) * sf); yard = mix(yard, tar, band(street, 4.0, px) * sf);
    yard = mix(yard, vec3(0.75), band(street, 0.10, px) * step(0.5, fract((s.x < s.y ? g.y : g.x) / 8.0)) * clamp(1.0 - px * 2.0, 0.0, 1.0) * 0.8);
    base = mix(base, yard, clamp(town, 0.0, 1.0));

    // country roads every 2 km, and the airfield perimeter road
    vec2 rd2 = abs(fract(g / 2048.0 + 0.27) - 0.5) * 2048.0; float bend = (d3.r - 0.5) * 90.0; float road = min(abs(rd2.x + bend), abs(rd2.y + bend));
    float rk = band(road, 4.6, px) * clamp(1.5 - px / 9.0, 0.0, 1.0) * (1.0 - inside) * step(0.4, land.x / 64.0);
    base = mix(base, tar * 1.12, rk); base = mix(base, vec3(0.80), band(road, 0.13, px) * rk * step(0.45, fract((abs(rd2.x + bend) < abs(rd2.y + bend) ? g.y : g.x) / 12.0)) * clamp(1.0 - px * 1.5, 0.0, 1.0));
    base = mix(base, tar * 1.2, band(abs(out_ + 14.0), 2.8, px) * clamp(1.4 - px / 6.0, 0.0, 1.0));

    if (inside > 0.0) {
      vec3 grass = mix(vec3(0.255, 0.335, 0.130), vec3(0.47, 0.42, 0.24), land.z);
      grass = mix(grass, vec3(0.80, 0.84, 0.88), land.w);
      grass *= 1.0 + 0.055 * sign(sin(al.y * 0.2094)) * clamp(1.0 - px / 8.0, 0.0, 1.0) * veg;
      base = mix(base, mix(grass, vcol.rgb, land.z > 0.95 ? 0.9 : 0.25), inside);
    }
    // close grain, tufts and broad mottling
    float k1 = clamp(1.0 - dist / 700.0, 0.0, 1.0), k2 = clamp(1.0 - dist / 6000.0, 0.0, 1.0);
    base *= 1.0 + ((d1.g - 0.5) * 0.55 + (d1.b - 0.5) * 0.55) * k1 + (d2.r - 0.5) * 0.55 * k2 + (d3.a - 0.5) * 0.45;
    float rock = smoothstep(0.90, 0.72, n.y + (d2.r - 0.5) * 0.12);
    vec3 stone = mix(vec3(0.47, 0.44, 0.40), vec3(0.62, 0.59, 0.54), d2.b) * (0.8 + 0.4 * d1.r);
    base = mix(base, stone, rock);
    vec2 bump = (texture(waves, g / 128.0).xy - 0.5) * 0.50 * k2 + (lite == 1 ? vec2(0.0) : (texture(waves, g / 1024.0).xy - 0.5) * 0.35);
    n = normalize(n + vec3(bump.x, 0.0, bump.y) * (0.45 + rock));
    base = mix(base, vec3(0.70, 0.64, 0.47) * (0.85 + 0.3 * d1.g), (1.0 - smoothstep(0.6, 3.0, hgt + (d2.r - 0.5) * 2.0)) * veg * (1.0 - town));
    base *= 1.0 - wet * 0.22; spec = 0.02;
    if (night > 0.6 && town > 0.02) {                                // street lamps and lit yards seen from the air
      vec2 lp = vec2(fract(g.x / 32.0) - 0.5, fract(g.y / 32.0) - 0.5) * 32.0; float on = min(s.x, s.y) < 7.0 ? 1.0 : 0.0;
      float pool = exp(-dot(lp, lp) / (18.0 + px * px * 2.0)) / (1.0 + px * 0.10);
      float spark = step(0.80, hash(mod(floor(g / 32.0), 4096.0))) * exp(-dot(lp, lp) / (6.0 + px * px * 3.0)) * 0.9;
      extra += town * (vec3(1.0, 0.66, 0.30) * (pool * on * 2.2 + 0.055) + vec3(1.0, 0.84, 0.60) * (step(0.82, lh) * 0.12 + spark * 0.6));
    }
  }
  else if (mode == 2) {                                              // uv: metres along and across the pavement
    base = vcol.rgb;
    float px = max(length(dFdx(uv)), length(dFdy(uv)));
    vec4 a = texture(detail, uv / 3.0), b = texture(detail, uv / vec2(48.0, 14.0)), c = texture(detail, uv / 160.0);
    float near = clamp(1.0 - dist / 500.0, 0.0, 1.0);
    if (vcol.a > 0.25 && vcol.a < 0.4) {                             // dock water
      vec2 w = texture(waves, uv / 24.0 + time * 0.02).xy - 0.5; n = normalize(vec3(w.x * 0.4, 1.0, w.y * 0.4));
      float f = 0.04 + 0.6 * pow(1.0 - max(dot(n, view), 0.0), 5.0); vec3 r = reflect(-view, n); r.y = abs(r.y);
      base = vec3(0.05, 0.11, 0.12); extra = skyCol(r) * f + sunCol * pow(max(dot(r, sunDir), 0.0), 200.0);
    } else if (vcol.a > 0.5 && vcol.a < 0.7) {                       // paint, worn where tyres roll
      base *= 0.86 + 0.20 * a.g; alpha = clamp(1.05 - smoothstep(0.56, 0.80, b.r * 0.6 + a.r * 0.45) * 0.75, 0.0, 1.0);
      if (px > 1.5) alpha = 0.85;
    } else {
      base *= 1.0 + (a.g - 0.5) * 0.45 * near + ((b.r - 0.5) * 0.26 + (c.r - 0.5) * 0.24) * (vcol.a > 0.9 ? 1.0 : 0.45);
      float j = vcol.a > 0.9 ? 15.0 : 7.5; vec2 jt = abs(fract(uv / j + 0.5) - 0.5) * j;
      base *= 1.0 - (vcol.a > 0.9 ? 0.10 : 0.26) * band(min(jt.x, jt.y), 0.06, px) * clamp(1.0 - px * 1.2, 0.0, 1.0);
      if (vcol.a > 0.9) base *= 1.0 - 0.30 * smoothstep(0.70, 0.74, texture(detail, uv / 23.0).r) * near;     // sealed cracks and patches
    }
    if (wet > 0.05 && vcol.a > 0.5) {
      float pud = smoothstep(0.42, 0.62, c.r * 0.6 + b.a * 0.5) * wet;
      vec2 w = (texture(waves, uv / 5.0 + time * 0.15).xy - 0.5) * 0.10; vec3 wn = normalize(vec3(w.x, 1.0, w.y)); vec3 r = reflect(-view, wn); r.y = abs(r.y);
      float f = (0.05 + 0.85 * pow(1.0 - max(dot(wn, view), 0.0), 4.0)) * mix(0.35 * wet, 1.0, pud);
      base *= 1.0 - 0.38 * wet; extra += skyCol(r) * f * 0.75;
    }
    spec = 0.05;
  }
  else if (mode == 3) {                                              // uv: metres along the wall and above its foot
    base = vcol.rgb;
    float px = max(length(dFdx(uv)), length(dFdy(uv))), wall = step(abs(n.y), 0.5);
    float grime = texture(detail, uv / 14.0).r; base *= 0.86 + 0.28 * grime;
    vec3 r = reflect(-view, n); vec3 mirror = r.y > 0.0 ? skyCol(r) : fogCol * 0.35;
    float fr = 0.22 + 0.6 * pow(1.0 - max(dot(n, view), 0.0), 4.0);
    if (vcol.a < 0.95 && wall > 0.5) {
      vec2 bay = vcol.a < 0.55 ? vec2(3.2, 3.6) : vcol.a < 0.65 ? vec2(4.2, 3.0) : vcol.a < 0.75 ? vec2(2.4, 4.0) : vec2(1.1, 60.0);
      vec2 f = fract(uv / bay), e = px / bay * 0.7; vec2 lo = vcol.a < 0.55 ? vec2(0.14, 0.26) : vcol.a < 0.65 ? vec2(0.36, 0.34) : vec2(0.04, 0.05), hi = vcol.a < 0.55 ? vec2(0.86, 0.80) : vcol.a < 0.65 ? vec2(0.66, 0.74) : vec2(0.96, 0.93);
      float win = smoothstep(lo.x - e.x, lo.x + e.x, f.x) * (1.0 - smoothstep(hi.x - e.x, hi.x + e.x, f.x)) * smoothstep(lo.y - e.y, lo.y + e.y, f.y) * (1.0 - smoothstep(hi.y - e.y, hi.y + e.y, f.y));
      win = mix(win, (hi.x - lo.x) * (hi.y - lo.y), clamp(max(e.x, e.y) * 1.6 - 0.4, 0.0, 1.0));
      if (vcol.a > 0.75) { base *= 0.90 + 0.14 * smoothstep(0.3, 0.7, abs(f.x * 2.0 - 1.0)) ; win = 0.0; }
      vec2 id = floor(uv / bay); float lit = hash(id + floor(vcol.rg * 97.0));
      base = mix(base, vec3(0.055, 0.075, 0.095), win); extra += mirror * fr * win * (1.0 - 0.6 * night);
      float glow = (vcol.a > 0.65 && vcol.a < 0.75) ? 0.75 : step(vcol.a < 0.55 ? 0.62 : 0.55, lit);
      extra += win * night * glow * mix(vec3(1.0, 0.78, 0.46), vec3(0.85, 0.92, 1.0), step(0.9, lit)) * 0.75;
      gloss = win;
    } else base *= 1.0 - wet * 0.2;
    spec = 0.05 + gloss * 0.5;
  }
  else if (mode == 4) {                                              // painted metal
    base = vcol.rgb * colDiffuse.rgb * texture(texture0, uv).rgb;
    float px = max(length(dFdx(obj)), length(dFdy(obj)));
    float seam = band(abs(fract(obj.z / 2.4) - 0.5) * 2.4, 0.012, px) * clamp(1.0 - px * 14.0, 0.0, 1.0);
    base *= (1.0 - 0.28 * seam) * (0.95 + 0.09 * texture(detail, obj.xz / 9.0).r);
    vec3 r = reflect(-view, n); vec3 mirror = r.y > 0.0 ? skyCol(r) : mix(fogCol, vec3(0.16, 0.18, 0.13), clamp(-r.y * 4.0, 0.0, 1.0)) * (1.0 - 0.85 * night);
    float f = 0.055 + 0.60 * pow(1.0 - max(dot(n, view), 0.0), 5.0);
    if (dot(base, vec3(1.0)) < 0.45) f = 0.14 + 0.6 * pow(1.0 - max(dot(n, view), 0.0), 4.0);
    extra = mirror * f; spec = 0.65; power = 160.0;
  }
  else if (mode == 0) {
    vec4 tex = texture(texture0, uv) * colDiffuse; base = tex.rgb * vcol.rgb; alpha = tex.a;
  }

  if (dot(n, view) < 0.0 && mode != 5 && mode != 1) n = -n;
  float nl = max(dot(n, sunDir), 0.0);
  float sh = mode == 0 ? 1.0 : sunlight(nl);
  vec3 light = ambient * (0.72 + 0.28 * n.y) + sunCol * nl * sh;
  vec3 hv = normalize(sunDir + view);
  vec3 c = base * light + sunCol * sh * pow(max(dot(n, hv), 0.0), power) * spec + extra;
  if (lampOn > 0.0) {
    vec3 d = wpos - lampPos; float ld = length(d); d /= max(ld, 0.01);
    cone = smoothstep(0.93, 0.985, dot(d, lampDir));
    c += base * cone * lampOn * 1.8 / (1.0 + ld * ld / 60000.0);
  }
  if (mode != 1 && mode != 2 && mode != 3 && mode != 5 && vcol.a < 0.25) c = mix(c, base, night);
  if (mode == 1 || mode == 2 || mode == 3 || mode == 5) {
    float f = exp(-pow(dist * fogDensity, 1.4));
    c = mix(skyCol(normalize(vec3(-view.x, 0.015, -view.z))), c, f);
    finalColor = vec4(grade(c), alpha);
  } else {
    float f = exp(-pow(dist * fogDensity, 1.4));
    finalColor = vec4(mix(grade(mix(fogCol, c, f)), base, emissive), alpha);
  }
}";

    public const string SkyFs = @"#version 330
in vec3 wpos; in vec2 uv; in vec4 vcol; uniform vec3 camPos; uniform sampler2D detail; uniform float time; uniform float cover; uniform float gloom; uniform vec2 drift; uniform float night;
out vec4 finalColor;
" + SkyFn + @"
void main() {
  vec3 d = normalize(wpos - camPos);
  vec3 c = skyCol(d);
  float s = max(dot(d, sunDir), 0.0);
  float y = max(d.y, 0.0);
  vec2 p = d.xz / (y + 0.10);
  float a = texture(detail, p * 0.055 + drift).r * 0.55 + texture(detail, p * 0.17 + drift * 1.7).a * 0.30 + (lite == 1 ? 0.075 : texture(detail, p * 0.45 + drift * 2.3).r * 0.15);
  float k = smoothstep(1.0 - cover, 1.35 - cover, a + 0.30) * smoothstep(0.015, 0.20, y);
  vec3 lit = mix(fogCol * 1.10 + sunGlow * (0.10 + 0.5 * pow(s, 8.0)), mix(fogCol, zenith, 0.35), gloom * a);
  c = mix(c, lit, k * mix(0.55, 0.92, gloom));
  c += sunGlow * (1.0 - gloom) * (smoothstep(0.99985, 0.99996, s) * 6.0 + pow(s, 900.0) * 0.8) * (1.0 - k * 0.7);
  finalColor = vec4(grade(c), 1.0);
}";

    public const string GlowVs = @"#version 330
in vec3 vertexPosition; in vec2 vertexTexCoord; in vec4 vertexColor; uniform mat4 mvp;
out vec2 uv; out vec4 col;
void main() { uv = vertexTexCoord; col = vertexColor; gl_Position = mvp * vec4(vertexPosition, 1.0); gl_Position.z -= 0.00004 * gl_Position.w; }";
    public const string GlowFs = @"#version 330
in vec2 uv; in vec4 col; out vec4 finalColor;
void main() { float d = length(uv * 2.0 - 1.0); float a = clamp(1.0 - d, 0.0, 1.0); finalColor = vec4(col.rgb, col.a * min(1.0, a * a * 1.2 + smoothstep(0.62, 0.40, d))); }";

    // enlarges the 3D picture and smooths stair-stepped edges along their direction (the FXAA idea)
    public const string PostFs = @"#version 330
in vec2 fragTexCoord; out vec4 finalColor; uniform sampler2D texture0; uniform vec2 texel; uniform vec2 limit;
vec3 at(vec2 p) { return texture(texture0, clamp(p, texel * 0.5, limit)).rgb; }
float lum(vec3 c) { return dot(c, vec3(0.30, 0.59, 0.11)); }
void main() {
  vec2 p = fragTexCoord; vec3 m = at(p);
  float a = lum(at(p + texel * vec2(-1, -1))), b = lum(at(p + texel * vec2(1, -1))), c = lum(at(p + texel * vec2(-1, 1))), d = lum(at(p + texel)), e = lum(m);
  float lo = min(e, min(min(a, b), min(c, d))), hi = max(e, max(max(a, b), max(c, d)));
  if (hi - lo < max(0.04, hi * 0.11)) { finalColor = vec4(m, 1.0); return; }
  vec2 dir = vec2((c + d) - (a + b), (a + c) - (b + d));
  dir = clamp(dir / (min(abs(dir.x), abs(dir.y)) + max((a + b + c + d) * 0.03, 0.008)), -6.0, 6.0) * texel;
  vec3 n = 0.5 * (at(p - dir / 6.0) + at(p + dir / 6.0)), w = n * 0.5 + 0.25 * (at(p - dir * 0.5) + at(p + dir * 0.5));
  float l = lum(w);
  finalColor = vec4(l < lo || l > hi ? n : w, 1.0);
}";

    // cloud and smoke: noise-eroded ball, brighter towards the sun. Whole numbers in uv pick a different piece of noise.
    public const string PuffFs = @"#version 330
in vec2 uv; in vec4 col; out vec4 finalColor; uniform sampler2D texture0; uniform vec3 sunView; uniform float contrast;
void main() {
  vec2 id = floor(uv / 2.0), q = (uv - id * 2.0) * 2.0 - 1.0;
  float r = length(q);
  vec2 t = q * 0.17 + id * vec2(0.137, 0.271);
  float n = texture(texture0, t).r * 0.65 + texture(texture0, t * 2.7).a * 0.35;
  float body = smoothstep(1.0, 0.25, r + (n - 0.5) * 1.15) * smoothstep(1.0, 0.82, r);
  vec3 nn = vec3(q, sqrt(max(0.0, 1.0 - r * r)));
  float lit = clamp(0.5 + 0.5 * dot(normalize(nn + vec3((n - 0.5) * 1.4)), sunView), 0.0, 1.0);
  finalColor = vec4(col.rgb * mix(1.0 - contrast, 1.0 + contrast * 0.35, lit), col.a * body);
}";
}
