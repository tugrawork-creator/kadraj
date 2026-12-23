#include cove
// letters fly at a stream, and the shield in front of it lets none of them through; the film begins with the hit
float shield2(vec2 p) { // 2 wide, its tip at (0, -1.5), its upper edge at 1.1
  p.x = abs(p.x); float d = p.y > 0. ? p.x - 1. : length(vec2(p.x + .625, p.y)) - 1.625; return smax(d, p.y - 1.1 - .1 * cos(p.x * 1.9), .34);
}
float bow(vec2 p, float r, float half_) { vec2 sc = vec2(sin(half_), cos(half_)); p = vec2(abs(p.y), p.x); return sc.y * p.x > sc.x * p.y ? length(p - sc * r) : abs(length(p) - r); } // around the x axis
void shield(vec3 p) {
  if (length(p) > 2.2) { D = min(D, length(p) - 1.85); return; }
  float d = shield2(p.xy); U(ext(d, p.z, .17, .09) * .9, CREAM); U(ext(d + .2, p.z - .13, .1, .05) * .9, BLUE);
  U(ext(tri2(turn(p.xy - vec2(.05, .08)), .5, .12), p.z - .26, .12, .06), WHITE);
}
void letter(vec3 p, int seal) { // 1.3 x .9, its middle at 0
  if (length(p) > 1.3) { D = min(D, length(p) - .85); return; }
  float o = box2(p.xy, vec2(.65, .45), .07); U(ext(o, p.z, .05, .03), WHITE);
  vec2 q = vec2(abs(p.x), p.y); U(ext(max(cap2(q, vec2(.6, .38), vec2(0, -.06), .022), o + .02), p.z - .045, .025, .012), GREY);
  U(cylZ(p - vec3(0, -.05, .06), .12, .045, .025), seal);
}
void antenna(vec3 p, float t) { // its foot at 0, 2.7 high
  if (length(p - vec3(0, 1.6, 0)) > 2.4) { D = min(D, length(p - vec3(0, 1.6, 0)) - 2.); return; }
  U(cylY(p - vec3(0, .08, 0), .52, .08, .05), CREAM); vec3 q = p; q.x = abs(q.x);
  U(cap(q, vec3(.3, .1, 0), vec3(.05, 2.2, 0), .06), INK); U(cap(q, vec3(0, .85, 0), vec3(.21, .85, 0), .045), INK); U(cap(q, vec3(0, 1.45, 0), vec3(.13, 1.45, 0), .045), INK);
  U(length(p - vec3(0, 2.4, 0)) - .235, RED);
  for (int i = 0; i < 2; i++) { float r = .52 + .3 * float(i) + .035 * bump(fract(t * 2. + .84 - .14 * float(i)), .5, .3); U(ext(bow(q.xy - vec2(0, 2.4), r, .62) - .062, p.z, .062, .05), i == 0 ? WHITE : CREAM); }
}
void scene(vec3 p) {
  U(cove(p), GROUND); float t = fract(uTime + 26. / 96.), hit = bump(t, .30, .09) * step(.24, t);
  vec3 q = p - vec3(-.42, 1.62, 0); q.y += 1.5; q.yz *= rot(.05 + .07 * hit); q.y -= 1.5; q.xz *= rot(-.22); shield(q);
  q = p - vec3(1.62, 0, -.9); antenna(q, t);
  q = p - vec3(1.22, .52, 1.35); q.xz *= rot(.12); q.yz *= rot(.6); gamepadS(q, .69, 0.);
  // it comes from the left, turns away and goes back in a wide arc
  float in_ = S(-.12, .60, t) * 2., out_ = clamp((t - .27) / .46, 0., 1.);
  vec3 from = vec3(-4.6, 3.3, 3.2), at = vec3(-.92, 2.10, .62), to = vec3(-5.2, .6, 2.6);
  vec3 c = t < .27 ? mix(from, at, sq(t / .27) * .35 + t / .27 * .65) : mix(at, to, out_) + vec3(0, 1.9 * out_ * (1. - out_) * 2., 0);
  q = p - c; float w = t < .27 ? (1. - t / .27) : -out_ * 2.6; q.xy *= rot(.18 + w * .8); q.yz *= rot(-w * .7); q.xz *= rot(-.45); letter(q, RED);
  q = p - vec3(-1.68, .43, 1.05); q.xy *= rot(-.10); q.yz *= rot(-.32); q.xz *= rot(-.35); letter(q, ORANGE);
  q = p - vec3(-.72, .075, 2.15); q.xz *= rot(.30); q.yz *= rot(1.5708); letter(q, VIOLET);
}
void other(int m, vec3 p, inout vec3 n, inout Mat k) { coveMat(p, k); }
