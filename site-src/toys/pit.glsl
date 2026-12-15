// the pit under the page: hundreds of the four signs, seen from above at a slant
const vec3 SUN = normalize(vec3(-.5, .9, .5)); const float SUNSIZE = .16; const vec3 SUNCOL = vec3(1., .92, .82) * 1.9;
vec3 env(vec3 d) { return mix(vec3(.9, .62, .6) * .4, vec3(.8, .86, 1.) * .9, smoothstep(-.1, .8, d.y)); }
vec4 back(vec2 uv, vec3 d) { return vec4(hex(2A2233), 1); }
float haze(vec3 p, float t) { return 0.; }
vec3 hazeColour(vec2 uv, vec3 d) { return hex(2A2233); }
void camera(out vec3 ro, out vec3 ta, out float fov) { ro = vec3(0, 11.5, 10.5); ta = vec3(0, 0, .4); fov = .46; }
#define CELL 1.02
float h1(float n) { return fract(sin(n) * 43758.5453); }
int COL = CREAM;
int colour(float r) { return r < .2 ? RED : r < .36 ? CREAM : r < .52 ? BLUE : r < .68 ? YELLOW : r < .82 ? VIOLET : r < .92 ? MINT : PINK; }
void one(vec3 p, vec3 id) {
  float n = dot(id, vec3(17.1, 113.7, 71.3)), a = h1(n), b = h1(n + 1.7), c = h1(n + 3.1), e = h1(n + 5.3);
  p -= vec3(a - .5, b - .5, c - .5) * .3; if (length(p) > .95) { D = min(D, length(p) - .72); return; }
  p.xz *= rot(a * 6.28); p.yz *= rot((b - .5) * 2.6); p.xy *= rot(c * 6.28); int m = colour(h1(n + 9.1));
  if (e < .34) playBlock(p, 1.06, m); else if (e < .55) stopBlock(p, 1.02, m); else if (e < .8) recBlock(p, 1.1, m); else pauseBlock(p, 1.02, m);
}
void scene(vec3 p) {
  if (p.y > 1.15) { D = min(D, p.y - .95); return; } // layers: 0 on top, -1 and -2 below it
  float y = round(p.y / .74); y = clamp(y, -3., 0.);
  for (int j = -1; j <= 1; j++) { float l = y + float(j); if (l > 0. || l < -3.) continue;
    vec2 o = vec2(mod(l, 2.) * .5, mod(l, 2.) * .5) * CELL, g = floor((p.xz - o) / CELL);
    for (int k = 0; k < 4; k++) { vec2 i = g + vec2(k & 1, k >> 1), w = (i + .0) * CELL + o; one(p - vec3(w.x, l * .74, w.y), vec3(i, l)); } }
  U(p.y + 3.2, INK);
}
void other(int m, vec3 p, inout vec3 n, inout Mat k) { k.a = hex(2A2233); }
