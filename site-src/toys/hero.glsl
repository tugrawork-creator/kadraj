// The film set: record, edit, share. One strip of film goes through all three.
const vec3 SUN = normalize(vec3(-.62, .72, .62)); const float SUNSIZE = .11; const vec3 SUNCOL = vec3(1., .86, .68) * 2.35;
#ifndef PAL
#define PAL 1
#endif
#if PAL == 1
#define GA hex(5A3DAA)
#define GB hex(9A7BE8)
#define GC hex(3B2479)
#elif PAL == 2
#define GA hex(0E6E66)
#define GB hex(3DB59C)
#define GC hex(0A4B4A)
#elif PAL == 3
#define GA hex(EE5A3E)
#define GB hex(FF9472)
#define GC hex(C93C24)
#else
#define GA hex(2A55C8)
#define GB hex(6C96FF)
#define GC hex(17317F)
#endif
vec3 env(vec3 d) { return mix(vec3(1.0, .78, .66) * .62, vec3(.60, .72, 1.) * .95, smoothstep(-.05, .75, d.y)); }
#if PAL == 3
vec3 skyc(float y) { vec3 c = mix(hex(FFF1DC), hex(CFE9FF), smoothstep(.0, .3, y)); return mix(c, hex(6FB6FF), smoothstep(.25, .9, y)); }
#else
vec3 skyc(float y) { vec3 c = mix(hex(FFE0B8), hex(FFB9A6), smoothstep(.0, .22, y)); c = mix(c, hex(C9A3F0), smoothstep(.16, .42, y)); return mix(c, hex(7FA2FF), smoothstep(.36, .85, y)); }
#endif
vec4 back(vec2 uv, vec3 d) { return vec4(skyc(d.y * 2.1 + .02), 1); }
float haze(vec3 p, float t) { return M == RED ? .16 : M == CREAM && p.z < -12. ? .2 : .42 * smoothstep(15., 34., t); }
vec3 hazeColour(vec2 uv, vec3 d) { return skyc(.1); }
#ifndef EYE
#define EYE 0, 3.15, 14.2
#endif
#ifndef AIM
#define AIM 0, .95, 0
#endif
#ifndef CAMF
#define CAMF .555
#endif
void camera(out vec3 ro, out vec3 ta, out float fov) { ro = vec3(EYE); ta = vec3(AIM); fov = CAMF; }

float hills(vec3 p) {
  float g = p.y + .012 * sin(p.x * 1.3) * sin(p.z * 1.1);
  if (p.z < 1.) {
    g = smin(g, ell(p - vec3(-8.6, -1.6, -8.5), vec3(6.8, 4.3, 4.6)), 1.1); g = smin(g, ell(p - vec3(7.6, -1.9, -9.5), vec3(7.6, 5.1, 4.8)), 1.1);
    g = smin(g, ell(p - vec3(-.6, -2.2, -13.), vec3(6.4, 5.3, 4.)), 1.); g = smin(g, ell(p - vec3(-17., -2., -15.), vec3(8., 7., 5.)), 1.); g = smin(g, ell(p - vec3(17., -2., -16.), vec3(8., 7.4, 5.)), 1.);
  }
  return g;
}
vec3 turnY(vec3 p, float a) { p.xz *= rot(a); return p; }
void scene(vec3 p) {
  U(hills(p), GROUND);
  U(length(p - vec3(2.9, 3.05, -15.5)) - 2.35, RED); U(length(vec2(length(p.xy - vec2(2.9, 3.05)) - 2.95, p.z + 15.5)) - .24, CREAM); // the sun is the record button
  strip(p, -3.2, .22); strip(p, .92, 4.2);
  reel(turnY(p - vec3(-7.15, 1.04, -1.3), .42) / 1.04, .3); stopBlock(turnY(p - vec3(-6.0, .34, .35), .35), .8, RED); recBlock(p - vec3(6.75, .35, .55), .76, YELLOW); pauseBlock(turnY(p - vec3(7.5, .5, -.75), -.4), 1.08, BLUE); playBlock(turnY(p - vec3(6.35, .40, -1.35), -.5), .86, PINK);
  vec3 q = p - vec3(-4.35, 0, -.35); q.xz *= rot(-.3); monitor(q, vec3(.34, -.16, .62), vec2(-.35, .12));
  q = p - vec3(.56, 1.78, stripF(.56)); q.xy *= rot(.1); scissors(q, .24);
  q = p - vec3(1.02, .032, .95); q.yz *= rot(1.5708); q.xy *= rot(.42); flatStrip(q, 1.);
  q = p - vec3(-1.35, 3.0, -1.5); q.xz *= rot(-.16); q.xy *= rot(-.04); bubble(q, vec3(0)); U(cap(p, vec3(-1.35, 0, -1.6), vec3(-1.35, 2.5, -1.6), .065), CREAM);
  q = p - vec3(4.75, 1.39, -.25); q.xz *= rot(.3); phone(q);
  q = p - vec3(2.7, .54, 1.45); q.xz *= rot(.22); q.yz *= rot(.66); gamepadS(q, .8, 0.);
  q = p - vec3(-2.05, 0, 1.3); q.xz *= rot(.3); mic(q);
  playTree(p - vec3(-7.3, 1.25, -5.6), 1.15, TREE); playTree(p - vec3(-6.1, .72, -4.9), .8, TREE2); playTree(p - vec3(-9.0, 2.15, -7.), 1.35, TREE);
  playTree(p - vec3(6.6, .75, -5.2), .95, TREE2); playTree(p - vec3(7.9, 1.55, -5.9), 1.3, TREE); playTree(p - vec3(9.6, 2.3, -7.6), 1.2, TREE); playTree(p - vec3(-3.4, 2.65, -11.), 1.1, TREE); playTree(p - vec3(-1.9, 3.0, -11.5), .85, TREE2);
  cloud(p - vec3(-6.4, 5.5, -10.), 1.3); cloud(p - vec3(9.0, 6.1, -11.), 1.2); cloud(p - vec3(-1.6, 6.5, -13.), .95); cloud(p - vec3(-12.4, 6.4, -13.), 1.1);
}
void other(int m, vec3 p, inout vec3 n, inout Mat k) {
  if (m == GROUND) {
    k.coat = 0.; k.bump = .5; float g = noise(p * 46.) - .5, h = smoothstep(-.4, 3.2, p.y);
    k.a = mix(GA, GB, h); k.a = mix(k.a, GC, .55 * smoothstep(2.4, 6.5, p.z)); k.a *= 1. + .26 * g;
  }
  else if (m == STRIP + 100) { vec3 q = p - vec3(1.02, .032, .95); q.yz *= rot(1.5708); q.xy *= rot(.42); k.a = filmColour(vec2(q.x + PITCH * 2., q.y)); k.ro = .3; }
}
