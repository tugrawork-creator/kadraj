precision highp float; precision highp int;
uniform vec2 uRes; uniform vec2 uOff; uniform int uSample; uniform float uTime;
out vec4 outColor;
#define PI 3.14159265
#ifndef BOUNCES
#define BOUNCES 4
#endif

// ---------- random numbers: an even sequence for the first dimensions, shifted per pixel ----------
uint seed, shift; int dim = 0;
const uint ALPHA[8] = uint[8](3840853289u, 3434781953u, 3071641621u, 2746893723u, 2456480014u, 2196770719u, 1964519521u, 1756823532u);
uint pcg() { uint s = seed; seed = s * 747796405u + 2891336453u; uint w = ((s >> ((s >> 28u) + 4u)) ^ s) * 277803737u; return (w >> 22u) ^ w; }
uint hash(uint x) { x ^= x >> 16u; x *= 0x7feb352du; x ^= x >> 15u; x *= 0x846ca68bu; x ^= x >> 16u; return x; }
float rnd() {
  if (dim < 8) { uint v = hash(shift + uint(dim) * 7919u) + uint(uSample) * ALPHA[dim]; dim++; return float(v >> 8u) / 16777216.; }
  return float(pcg() >> 8u) / 16777216.;
}

// ---------- shapes ----------
float D; int M;
void U(float d, int m) { if (d < D) { D = d; M = m; } }
mat2 rot(float a) { float c = cos(a), s = sin(a); return mat2(c, -s, s, c); }
float sq(float x) { return x * x; }
float smin(float a, float b, float k) { float h = max(k - abs(a - b), 0.) / k; return min(a, b) - h * h * k * .25; }
float smax(float a, float b, float k) { return -smin(-a, -b, k); }
float box(vec3 p, vec3 b, float r) { vec3 q = abs(p) - b + r; return length(max(q, 0.)) + min(max(q.x, max(q.y, q.z)), 0.) - r; }
float box2(vec2 p, vec2 b, float r) { vec2 q = abs(p) - b + r; return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - r; }
float ext(float d, float z, float h, float r) { vec2 w = vec2(d + r, abs(z) - h + r); return min(max(w.x, w.y), 0.) + length(max(w, 0.)) - r; }
float cap(vec3 p, vec3 a, vec3 b, float r) { p -= a; b -= a; return length(p - b * clamp(dot(p, b) / dot(b, b), 0., 1.)) - r; }
float cap2(vec2 p, vec2 a, vec2 b, float r) { p -= a; b -= a; return length(p - b * clamp(dot(p, b) / dot(b, b), 0., 1.)) - r; }
float taper2(vec2 p, float r1, float r2, float h) { // from (0,0) up to (0,h)
  p.x = abs(p.x); float b = (r1 - r2) / h, a = sqrt(1. - b * b), k = dot(p, vec2(-b, a));
  return k < 0. ? length(p) - r1 : k > a * h ? length(p - vec2(0, h)) - r2 : dot(p, vec2(a, b)) - r1;
}
float tri2(vec2 p, float r, float round_) { // points up, corners rounded
  r -= round_ * 2.; const float k = 1.7320508; p.x = abs(p.x) - r; p.y = p.y + r / k;
  if (p.x + k * p.y > 0.) p = vec2(p.x - k * p.y, -k * p.x - p.y) / 2.;
  p.x -= clamp(p.x, -2. * r, 0.); return -length(p) * sign(p.y) - round_;
}
float ell(vec3 p, vec3 r) { float k0 = length(p / r), k1 = length(p / (r * r)); return k0 * (k0 - 1.) / k1; }
float ringZ(vec3 p, float R, float r) { return length(vec2(length(p.xy) - R, p.z)) - r; }
float cylZ(vec3 p, float R, float h, float r) { return ext(length(p.xy) - R, p.z, h, r); }
float cylY(vec3 p, float R, float h, float r) { return ext(length(p.xz) - R, p.y, h, r); }
float arrow2(vec2 p) { // a mouse pointer, its tip at (0,0), about 1 high
  const vec2 v[7] = vec2[7](vec2(0, 0), vec2(0, -.92), vec2(.215, -.72), vec2(.35, -1.03), vec2(.51, -.96), vec2(.375, -.655), vec2(.66, -.63));
  float d = dot(p - v[0], p - v[0]), s = 1.;
  for (int i = 0, j = 6; i < 7; j = i, i++) {
    vec2 e = v[j] - v[i], w = p - v[i], b = w - e * clamp(dot(w, e) / dot(e, e), 0., 1.); d = min(d, dot(b, b));
    bvec3 c = bvec3(p.y >= v[i].y, p.y < v[j].y, e.x * w.y > e.y * w.x); if (all(c) || all(not(c))) s = -s;
  }
  return s * sqrt(d);
}
float noise(vec3 x) {
  vec3 i = floor(x), f = fract(x); f = f * f * (3. - 2. * f); uvec3 u = uvec3(ivec3(i) + 4096);
  #define N(a, b, c) (float(hash((u.x + a) * 73856093u ^ (u.y + b) * 19349663u ^ (u.z + c) * 83492791u) >> 8u) / 16777216.)
  return mix(mix(mix(N(0u,0u,0u), N(1u,0u,0u), f.x), mix(N(0u,1u,0u), N(1u,1u,0u), f.x), f.y), mix(mix(N(0u,0u,1u), N(1u,0u,1u), f.x), mix(N(0u,1u,1u), N(1u,1u,1u), f.x), f.y), f.z);
}

struct Mat { vec3 a; float coat, ro, metal, bump; vec3 em; };

//SCENE

float map(vec3 p) { D = 1e9; M = 0; scene(p); return D; }
vec3 normal(vec3 p, float t) {
  float e = max(.0006, .0005 * t); const vec2 k = vec2(1, -1);
  return normalize(k.xyy * map(p + k.xyy * e) + k.yyx * map(p + k.yyx * e) + k.yxy * map(p + k.yxy * e) + k.xxx * map(p + k.xxx * e));
}
#ifndef STEP
#define STEP .93
#endif
#ifndef FAR
#define FAR 60.
#endif
float march(vec3 o, vec3 d, float far) {
  float t = 0.;
  for (int i = 0; i < 190; i++) { float h = map(o + d * t); if (h < .0004 * (1. + t * .6)) return t; t += h * STEP; if (t > far) return -1.; }
  return t;
}
mat3 basis(vec3 n) { float s = n.z >= 0. ? 1. : -1., a = -1. / (s + n.z), b = n.x * n.y * a; return mat3(1. + s * n.x * n.x * a, s * b, -s * n.x, b, s + n.y * n.y * a, -n.y, n); }
vec3 cone(vec3 l, float size) { float a = rnd() * 2. * PI, z = mix(1., cos(size), rnd()), r = sqrt(1. - z * z); return basis(l) * vec3(cos(a) * r, sin(a) * r, z); }
vec3 cosine(vec3 n) { float a = rnd() * 2. * PI, z = rnd(); return basis(n) * vec3(cos(a) * sqrt(z), sin(a) * sqrt(z), sqrt(1. - z)); }

void main() {
  uvec2 px = uvec2(gl_FragCoord.xy + uOff); shift = hash(px.x * 1973u + px.y * 9277u + 26699u); seed = hash(shift + uint(uSample) * 2654435769u);
  vec2 jitter = vec2(rnd(), rnd()); jitter = .5 + .5 * vec2(sign(jitter.x - .5) * (1. - sqrt(1. - abs(2. * jitter.x - 1.))), sign(jitter.y - .5) * (1. - sqrt(1. - abs(2. * jitter.y - 1.)))) * 1.35;
  vec2 uv = (2. * (vec2(px) + jitter) - uRes) / uRes.y;
  vec3 ro, ta; float fov; camera(ro, ta, fov);
  vec3 f = normalize(ta - ro), r = normalize(cross(f, vec3(0, 1, 0))), up = cross(r, f), d = normalize(f + (uv.x * r + uv.y * up) * tan(fov * .5)), o = ro;
#ifdef LENS
  { float a = rnd() * 2. * PI, q = sqrt(rnd()) * float(LENS); vec3 at = ro + d * (length(ta - ro) / dot(d, f)); o = ro + (r * cos(a) + up * sin(a)) * q; d = normalize(at - o); }
#endif
  vec3 c = vec3(0), w = vec3(1); float alpha = 1.; bool shiny = true; float gloss = 0.;
  for (int b = 0; b <= BOUNCES; b++) {
    float t = march(o, d, FAR);
    if (t < 0.) {
      if (b == 0) { vec4 g = back(uv, d); c += g.rgb; alpha = g.a; }
      else { vec3 s = env(d); if (shiny) s += SUNCOL * min(14., 3. / (SUNSIZE * SUNSIZE * 20.)) * smoothstep(cos(SUNSIZE + gloss * .9 + .05), cos(SUNSIZE * .7), dot(d, SUN)); c += w * s; }
      break;
    }
    vec3 p = o + d * t; float far = t; int m; vec3 n = normal(p, t); map(p); m = M;
#ifdef DEBUGN
    if (b == 0) { outColor = vec4(DEBUGN, 1); return; }
#endif
    Mat k = Mat(vec3(.8), 0., .3, 0., 1., vec3(0)); material(m, p, n, k);
    if (b == 0) { float h = haze(p, far); c += h * hazeColour(uv, d); w *= 1. - h; }
    c += w * k.em;
    if (k.bump > 0.) { vec3 q = p * 9.; float e = .05; float n0 = noise(q) + .5 * noise(q * 2.7); n = normalize(n - k.bump * .035 * (vec3(noise(q + vec3(e,0,0)) + .5 * noise((q + vec3(e,0,0)) * 2.7), noise(q + vec3(0,e,0)) + .5 * noise((q + vec3(0,e,0)) * 2.7), noise(q + vec3(0,0,e)) + .5 * noise((q + vec3(0,0,e)) * 2.7)) - n0) / e); }
    if (dot(n, d) > 0.) n = normalize(n - 1.02 * dot(n, d) * d);
    float fr = k.coat * (.045 + .955 * pow(1. - clamp(-dot(n, d), 0., 1.), 5.)), ps = max(k.metal, clamp(fr, 0., 1.));
    o = p + n * .0022 * (1. + t * .15);
    if (rnd() < ps) { // a reflection
      vec3 h = normalize(mix(n, cosine(n), k.ro * k.ro)); d = reflect(d, h); if (dot(d, n) < 0.) d = reflect(d, n);
      w *= k.metal > 0. ? k.a : vec3(1); shiny = true; gloss = k.ro;
    } else {
      w *= k.a; shiny = false;
      vec3 l = cone(SUN, SUNSIZE); float nl = dot(n, l), wrap = .12; nl = max(0., (nl + wrap) / (1. + wrap));
      if (dot(n, l) > -.0 && nl > 0. && march(o + l * .004, l, FAR) < 0.) c += w * SUNCOL * nl;
      d = cosine(n);
    }
    if (b > 1) { float q = clamp(max(w.x, max(w.y, w.z)), .05, 1.); if (rnd() > q) break; w /= q; }
  }
  if (any(isnan(c)) || any(isinf(c))) c = vec3(0);
  outColor = vec4(min(c, vec3(9)), alpha);
}
