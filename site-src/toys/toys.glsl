// The toys. Every function adds itself to D/M with U(). Materials:
#define GROUND 0
#define CREAM 1
#define INK 2
#define RED 3
#define BLUE 4
#define WHITE 5
#define ORANGE 6
#define VIOLET 7
#define MINT 8
#define YELLOW 9
#define METAL 10
#define STRIP 11
#define PINK 12
#define PEACH 13
#define CLOUD 14
#define TREE 15
#define LED 16
#define GREY 17
#define NIGHT 18
#define DUSK 19
#define GLASS 20
#define TREE2 21
#define SKYSCREEN 22
#define BLUE2 23

// ---------- the film strip: it stands on its edge and meanders along x ----------
float FEED = 0.;
#ifndef PICS
#define PICS 6.
#endif
#ifndef SA
#define SA .62
#define SK 1.15
#define SP .4
#endif
#define SH 1.02
#define PITCH .2
float stripF(float x) { return SA * sin(SK * x + SP); }
float stripS(float x) { // length along the strip, good to a few percent
  float m = SA * SK, c = sqrt(1. + m * m * .5) * (1. - m * m * m * m / (64. * sq(1. + m * m * .5))); float e = (m * m * .25) / sqrt(1. + m * m * .5);
  return c * x + e * sin(2. * (SK * x + SP)) / (2. * SK);
}
float film2(vec2 q) { // q.x along, q.y across from the middle: the holes
  float h = abs(q.y) - (SH * .5 - .105), s = (fract(q.x / PITCH) - .5) * PITCH;
  return box2(vec2(s, h), vec2(.052, .042), .016);
}
void strip(vec3 p, float x0, float x1) { // stands on y = 0
  float b = max(max(x0 - p.x, p.x - x1), max(p.y - SH, -p.y)); b = max(b, abs(p.z) - SA); if (b > .3) { D = min(D, b); return; }
  float f = stripF(p.x), g = SA * SK * cos(SK * p.x + SP), k = 1. / sqrt(1. + g * g), d = (p.z - f) * k;
  vec2 q = vec2(stripS(p.x) - FEED, p.y - SH * .5);
  float e = max(abs(q.y) - SH * .5, max(x0 - p.x, p.x - x1)); e = max(e, -film2(q));
  U(ext(e, d, .026, .008) * .9, STRIP);
}
void flatStrip(vec3 p, float n) { // a straight piece, n pictures long, in the xy plane around its middle
  float e = box2(p.xy, vec2(n * PITCH * 2., SH * .5), .01); if (e > .4 || abs(p.z) > .5) { D = min(D, max(e, abs(p.z) - .1)); return; }
  e = max(e, -film2(p.xy)); U(ext(e, p.z, .026, .008) * .95, STRIP + 100);
}
vec2 turn(vec2 p) { return vec2(-p.y, p.x); }
// small pictures on the film: sun, hills, play, a face, a chart
vec3 picture(vec2 q, float i) {
  int n = int(mod(i, PICS)); float y = q.y; vec3 c;
  if (n == 0) { c = mix(hex(FFC46B), hex(FF7A59), smoothstep(-.3, .3, y)); if (length(q - vec2(.04, .05)) < .11) c = hex(FFF3D6); if (y < -.12 + .05 * sin(q.x * 9. + 1.)) c = hex(6B3FD4); }
  else if (n == 1) { c = hex(2F7BFF); if (tri2(turn(q), .13, .03) < 0.) c = hex(FFFFFF); }
  else if (n == 2) { c = hex(10B98A); if (length(q - vec2(0, .08)) < .095) c = hex(FFE1C4); if (length((q - vec2(0, -.24)) / vec2(1.25, 1.)) < .18) c = hex(FFFFFF); }
  else if (n == 3) { c = hex(FF5E4D); if (box2(q, vec2(.095), .02) < 0.) c = hex(FFFFFF); }
  else if (n == 4) { c = hex(8B5CF6); if (abs(q.x) < .13 && y < -.2 + .33 * fract(sin(floor(q.x * 15. + .5) * 12.9) * 43.7) && fract(q.x * 15. + .5) > .25) c = hex(FFD84D); }
  else { c = mix(hex(BFE5FF), hex(5FA8FF), smoothstep(-.3, .3, y)); if (y < -.08 + .1 * abs(fract(q.x * 3.2) - .5) * 2.) c = hex(0E7C66); if (length(q - vec2(-.1, .14)) < .05) c = hex(FFFFFF); }
  return c;
}
vec3 filmColour(vec2 q) {
  float w = PITCH * 4., i = floor(q.x / w), x = (fract(q.x / w) - .5) * w;
  return box2(vec2(x, q.y), vec2(w * .5 - .045, SH * .5 - .185), .035) < 0. ? picture(vec2(x, q.y), i) : hex(221B2C);
}

// ---------- monitor with a window, a pointer and the camera on top; stands on y = 0 ----------
void pointer(vec3 p, float s) { p /= s; float a = arrow2(p.xy); U(ext(a - .075, p.z, .07, .03) * s * .92, WHITE); U(ext(a, p.z - .05, .07, .025) * s * .92, INK); }
void webcam(vec3 p, vec2 look) { // its middle at 0
  if (length(p) > .85) { D = min(D, length(p) - .6); return; }
  U(length(p) - .34, CREAM); U(cap(p, vec3(0, -.3, 0), vec3(0, -.5, 0), .09), INK); U(cylY(p - vec3(0, -.5, 0), .24, .05, .03), INK);
  p.xz *= rot(look.x); p.yz *= rot(look.y);
  U(cylZ(p - vec3(0, 0, .27), .235, .1, .04), INK); U(ringZ(p - vec3(0, 0, .37), .165, .022), BLUE2); U(ell(p - vec3(0, 0, .33), vec3(.135, .135, .075)), GLASS);
  U(length(p - vec3(.2, .23, .2)) - .032, LED);
}
float ZOOM = 1., PRESS = 0.;
void monitor(vec3 p, vec3 tip, vec2 look) { // body 2.9 x 2, its foot at 0
  float b = box(p - vec3(0, 1.75, 0), vec3(1.65, 1.9, .95), 0.); if (b > .3) { D = min(D, b); return; }
  vec3 q = p - vec3(0, 1.5, 0); q.yz *= rot(-.06);
  float d = box(q, vec3(1.45, 1.02, .24), .17); float in2 = box2(q.xy, vec2(1.24, .81), .1);
  d = smax(d, -ext(in2, q.z - .3, .13, .02), .03); U(d, CREAM);
  if (in2 < .02) U(abs(q.z - .1) - .075, SKYSCREEN);
  U(cap(p, vec3(0, .12, -.05), vec3(0, .6, -.05), .16), CREAM); U(cylY(p - vec3(0, .075, 0), .62, .075, .05), CREAM);
  vec3 w = q - vec3(-.06, -.02, .235); float D0 = D; int M0 = M; D = 1e9; w = (w - vec3(.3, -.17, 0)) / ZOOM + vec3(.3, -.17, 0); float o = box2(w.xy, vec2(.86, .54), .08); // the window
  U(ext(o, w.z, .05, .03), WHITE);
  if (o < .05) {
    for (int i = 0; i < 3; i++) U((length((w - vec3(-.73 + .13 * float(i), .42, .05)) * vec3(1, 1, 1.4)) - .042) * .7, i == 0 ? RED : i == 1 ? YELLOW : MINT);
    U(box(w - vec3(-.42, -.02, .05), vec3(.33, .24, .035), .04), VIOLET); U(ext(tri2(turn(w.xy - vec2(-.44, -.02)), .12, .03), w.z - .085, .03, .012), WHITE);
    U(box(w - vec3(.36, .15, .05), vec3(.34, .05, .03), .03), GREY); U(box(w - vec3(.27, 0., .05), vec3(.25, .05, .03), .03), GREY); U(box(w - vec3(.3, -.17, .05 - PRESS * .025), vec3(.28, .07, .035), .04), BLUE);
    U(box(w - vec3(0, -.39, .05), vec3(.75, .035, .03), .02), GREY); U(box(w - vec3(-.3, -.39, .055), vec3(.45, .035, .035), .02), RED);
  }
  D *= ZOOM; if (D0 < D) { D = D0; M = M0; }
  vec3 a = q - tip; if (length(a - vec3(.3, -.4, 0)) < 1.1) { a.xy *= rot(.08); a.xz *= rot(-.25); pointer(a, .74); } else D = min(D, length(a - vec3(.3, -.4, 0)) - .8);
  webcam(p - vec3(.92, 2.93, 0), look);
}

// ---------- scissors, blades down; the pivot at 0, a = half the opening ----------
#ifndef HANDLE
#define HANDLE YELLOW
#endif
void half_(vec3 p, int m) {
  float d = taper2(vec2(p.x + .02, -p.y), .17, .045, 1.5); U(ext(max(d, -(p.x + .16)), p.z, .05, .02), METAL);
  float h = cap2(p.xy, vec2(0, .05), vec2(.16, .62), .12); U(ext(h, p.z, .1, .06), m); vec3 q = p - vec3(.34, 1.05, 0); q.xy *= rot(-.35); q.y *= .84; U(ringZ(q, .36, .115) * .86, m);
}
void scissors(vec3 p, float a) {
  if (length(p - vec3(0, 0, 0)) > 2.2) { D = min(D, length(p) - 1.85); return; }
  vec3 q = p; q.xy *= rot(a); q.z -= .105; half_(q, HANDLE); q = p; q.x = -q.x; q.xy *= rot(a); q.z += .105; half_(q, HANDLE);
  U(cylZ(p, .1, .22, .04), CREAM);
}

// ---------- a speech bubble on a stick; its middle at 0 ----------
void bubble(vec3 p, vec3 dots) {
  float b = box(p, vec3(1.15, .95, .3), 0.); if (b > .35) { D = min(D, b); return; }
  float d = box2(p.xy, vec2(1., .58), .34); vec2 t = p.xy - vec2(-.42, -.62); t *= rot(.5); d = smin(d, taper2(vec2(t.x, t.y + .28), .03, .2, .3), .12);
  U(ext(d, p.z, .2, .12), ORANGE);
  for (int i = 0; i < 3; i++) U((length((p - vec3(-.42 + .42 * float(i), .02 + dots[i], .2)) * vec3(1, 1, 1.25)) - .135) * .78, WHITE);
}

// ---------- phone, upright: a face above, the game below; its middle at 0 ----------
float T = 1.;
#ifndef PHONEC
#define PHONEC MINT
#endif
void phone(vec3 p) {
  float b = box(p, mix(vec3(1.45, 1.45, .4), vec3(.85, 1.45, .4), step(.999, T)), 0.); if (b > .3) { D = min(D, b); return; }
  vec3 r = p; r.xy *= rot((1. - T) * -1.5708); float o = box2(r.xy, vec2(.74, 1.36), .2); U(ext(o, p.z, .13, .06), PHONEC); U(box(r - vec3(.745, .42, 0), vec3(.035, .2, .05), .02), PHONEC);
  float s = box2(r.xy, vec2(.64, 1.25), .13); if (s < .06) {
    float u = smoothstep(.15, .95, T), ring = length(p.xy - vec2(.86, -.3)) - .25, top = max(s, mix(ring, .16 - p.y, u)), low = max(s, mix(-ring + .03, p.y - .11, u));
    U(ext(top, p.z - .12, .03, .01), SKYSCREEN); U(ext(low, p.z - .12, .03, .01), DUSK);
    vec3 k = p; p = (p - mix(vec3(.86, -.3, 0.), vec3(0, .68, 0), u)) / mix(.52, 1., u) + vec3(0, .68, 0); float D0 = D; int M0 = M; D = 1e9; top /= mix(.52, 1., u); p.z = k.z;
    U(max(ell(p - vec3(0, .78, .15), vec3(.255, .28, .15)), top), PEACH); U(max(ell(p - vec3(0, .1, .13), vec3(.5, .42, .17)), top), YELLOW); // the face
    U(max(ell(p - vec3(0, .93, .14), vec3(.285, .2, .13)), .8 - p.y + .55 * abs(p.x)), INK);
    for (int i = 0; i < 2; i++) U(length(p - vec3(i == 0 ? -.085 : .085, .79, .285)) - .028, INK);
    vec2 e = p.xy - vec2(0, .72); U(max(length(vec2(length(e) - .085, p.z - .268)) - .016, e.y + .015), INK);
    D *= mix(.5, 1., u); if (D0 < D) { D = D0; M = M0; } p = k; p.y -= .3 * (1. - u);
    float h1 = p.y + .62 - .17 * sin(p.x * 4.2 + .6), h2 = p.y + .9 - .1 * sin(p.x * 5.5 + 2.2); // the game
    U(ext(max(low, h1 * .75), p.z - .15, .05, .02), VIOLET); U(ext(max(low, h2 * .8), p.z - .18, .06, .02), NIGHT); U((length((p - vec3(.28, -.18, .15)) * vec3(1, 1, 1.6)) - .12) * .6, YELLOW);
    vec2 c = p.xy - vec2(-.12, -.36); U(ext(max(min(abs(length(c) - .15) - .018, max(min(abs(c.x), abs(c.y)) - .016, abs(length(c) - .15) - .075)), low), p.z - .22, .03, .01), WHITE);
  }
}

// ---------- gamepad: its middle at 0, its face towards +z ----------
#ifndef PAD
#define PAD BLUE
#endif
#ifndef MICC
#define MICC PINK
#endif
void gamepad(vec3 p, float press);
void gamepadS(vec3 p, float s, float press) { float d = D; int m = M; D = 1e9; gamepad(p / s, press); float e = D * s; if (e < d) { D = e; } else { D = d; M = m; } }
void gamepad(vec3 p, float press) {
  float b = box(p - vec3(0, -.1, 0), vec3(1.45, .95, .5), 0.); if (b > .35) { D = min(D, b); return; }
  vec2 q = vec2(abs(p.x), p.y); float d = box2(q, vec2(.95, .46), .36); d = smin(d, cap2(q, vec2(.82, -.05), vec2(1.02, -.6), .31), .3);
  d = smax(d, -(length(q - vec2(0, -1.22)) - .78), .2); U(ext(d, p.z, .3, .22), PAD);
  vec3 c = p - vec3(-.72, .12, .31); float x = min(box2(c.xy, vec2(.24, .085), .03), box2(c.xy, vec2(.085, .24), .03)); U(ext(x, c.z, .075, .03), INK);
  c = p - vec3(.72, .12, .3); for (int i = 0; i < 4; i++) { vec2 o = i == 0 ? vec2(0, .165) : i == 1 ? vec2(.165, 0) : i == 2 ? vec2(0, -.165) : vec2(-.165, 0); U(cylZ(c - vec3(o, .01), .085, .075, .03), i == 0 ? YELLOW : i == 1 ? RED : i == 2 ? MINT : BLUE); }
  for (int i = 0; i < 2; i++) { vec3 s = p - vec3(i == 0 ? -.34 : .34, -.22, .3); U(cylZ(s, .17, .06, .03), INK); U(cap(s, vec3(0), vec3(.01, .02, .16), .075), INK); U(cylZ(s - vec3(.01, .02, .2), .14, .05, .04), INK); }
  U(cylZ(p - vec3(0, .17, .33 - press * .05), .19, .085, .04), RED); U(ringZ(p - vec3(0, .17, .325), .235, .03), WHITE);
  for (int i = 0; i < 2; i++) U(box(p - vec3(i == 0 ? -.68 : .68, .47, -.02), vec3(.27, .1, .15), .07), INK);
}

// ---------- microphone, its foot at 0 ----------
void mic(vec3 p) {
  float b = box(p - vec3(0, .95, 0), vec3(.6, 1.1, .6), 0.); if (b > .3) { D = min(D, b); return; }
  U(cylY(p - vec3(0, .06, 0), .42, .06, .04), INK); U(cap(p, vec3(0, .1, 0), vec3(0, .62, 0), .055), INK);
  vec3 q = p - vec3(0, 1.3, 0); q.xy *= rot(-.16); float d = cap(q, vec3(0, -.22, 0), vec3(0, .3, 0), .33);
  float g = d + .011 * step(.06, q.y) * max(smoothstep(.34, .5, abs(fract(q.y * 10.) - .5)), smoothstep(.36, .5, abs(fract(atan(q.x, q.z) * 2.6) - .5))); U(g, q.y > .03 ? CREAM : MICC); U(length(vec2(length(q.xz) - .335, q.y - .02)) - .05, RED);
  q = p - vec3(0, 1.3, 0); U(max(abs(length(q.xy - vec2(0, -.05)) - .47) - .05, max(abs(q.z) - .07, q.y + .02)) * .9, INK);
}

// ---------- the smaller things ----------
void playTree(vec3 p, float s, int m) { // a play triangle that points up, on a short trunk
  p /= s; if (length(p - vec3(0, .8, 0)) > 1.6) { D = min(D, (length(p - vec3(0, .8, 0)) - 1.2) * s); return; }
  U(ext(tri2(p.xy - vec2(0, .78), .58, .11), p.z, .19, .1) * s, m); U(cap(p, vec3(0, 0, 0), vec3(0, .5, 0), .085) * s, CREAM);
}
void cloud(vec3 p, float s) {
  p /= s; if (length(p * vec3(.6, 1, 1)) > 1.5) { D = min(D, (length(p * vec3(.6, 1, 1)) - 1.1) * s); return; }
  float d = length(p) - .55; d = smin(d, length(p - vec3(.62, -.12, .05)) - .4, .22); d = smin(d, length(p - vec3(-.6, -.14, 0)) - .38, .22); d = smin(d, length(p - vec3(1.05, -.27, 0)) - .23, .2); d = smin(d, length(p - vec3(.2, .26, -.08)) - .4, .2);
  U(smax(d, -p.y - .4, .16) * s, CLOUD);
}
void reel(vec3 p, float turn) { // a film reel in the xy plane, its middle at 0, radius 1
  if (length(p) > 1.5) { D = min(D, length(p) - 1.15); return; }
  p.xy *= rot(turn); float r = length(p.xy), d = r - 1.; float a = atan(p.y, p.x), n = 5.; a = mod(a + PI / n, 2. * PI / n) - PI / n; vec2 q = vec2(cos(a), sin(a)) * r;
  d = smax(d, -(length(q - vec2(.6, 0)) - .235), .04); d = max(d, -(r - .1)); U(ext(d, abs(p.z) - .3, .05, .03), CREAM); U(ext(max(r - .86, .2 - r), p.z, .25, .02), INK); U(ext(abs(r - .16) - .06, p.z, .38, .03), RED);
}

// the four signs of a recorder as building blocks, about 1 high, in the xy plane around 0
void playBlock(vec3 p, float s, int m) { U(ext(tri2(turn(p.xy / s), .56, .13), p.z / s, .22, .11) * s, m); }
void stopBlock(vec3 p, float s, int m) { U(box(p, vec3(.42 * s), .13 * s), m); }
void recBlock(vec3 p, float s, int m) { U(length(p) - .46 * s, m); }
void pauseBlock(vec3 p, float s, int m) { p.x = abs(p.x); U(box(p - vec3(.25 * s, 0, 0), vec3(.16, .46, .2) * s, .1 * s), m); }

void other(int m, vec3 p, inout vec3 n, inout Mat k);
void material(int m, vec3 p, inout vec3 n, inout Mat k) {
  k.bump = .8; k.coat = .5; k.ro = .42;
  if (m == CREAM) k.a = hex(F4E9D8); else if (m == INK) { k.a = hex(2A2233); k.coat = .7; }
  else if (m == RED) { k.a = hex(FF3B2B); k.coat = 1.; k.ro = .2; k.bump = .3; } else if (m == BLUE) k.a = hex(2E7BFF); else if (m == BLUE2) { k.a = hex(38A5FF); k.em = hex(38A5FF) * .5; }
  else if (m == WHITE) k.a = hex(FBF8F4); else if (m == ORANGE) k.a = hex(FF7F3F); else if (m == VIOLET) k.a = hex(7C4DFF); else if (m == MINT) k.a = hex(2BD3A0);
  else if (m == YELLOW) k.a = hex(FFC93C); else if (m == METAL) { k.a = hex(D8DCE6); k.metal = .55; k.ro = .4; k.bump = .25; }
  else if (m == PINK) k.a = hex(FF7EB6); else if (m == PEACH) { k.a = hex(FFC7A0); k.coat = .25; } else if (m == CLOUD) { k.a = hex(FFFDFB); k.coat = 0.; k.bump = 0.; }
  else if (m == TREE) k.a = hex(12A37F); else if (m == TREE2) k.a = hex(2F62E8); else if (m == LED) { k.a = hex(FF3B2B); k.em = vec3(3.2, .25, .12); } else if (m == GREY) k.a = hex(D9D6E3);
  else if (m == NIGHT) k.a = hex(2B1B5A); else if (m == DUSK) { k.a = hex(FF9A6B); k.em = hex(FF9A6B) * .12; } else if (m == SKYSCREEN) { k.a = hex(5AA7FF); k.em = hex(5AA7FF) * .16; k.ro = .25; k.bump = 0.; }
  else if (m == GLASS) { k.a = hex(120E1C); k.coat = 1.; k.ro = .06; k.bump = 0.; }
  else if (m == STRIP) { k.a = filmColour(vec2(stripS(p.x) - FEED, p.y - SH * .5)); k.ro = .3; k.coat = .55; k.bump = .15; }
  else other(m, p, n, k);
}
