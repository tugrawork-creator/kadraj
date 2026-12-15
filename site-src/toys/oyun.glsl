#include cove
// the last 30 seconds, back again
float arc2(vec2 p, float mid, float half_, float r) { p *= rot(mid); p.x = abs(p.x); vec2 sc = vec2(sin(half_), cos(half_)); return sc.y * p.x > sc.x * p.y ? length(p - sc * r) : abs(length(p) - r); } // opens away from "mid" (0 = up)
void again(vec3 p, float turn_) {
  if (length(p) > 2.1) { D = min(D, length(p) - 1.75); return; }
  vec3 q = p; q.x = -q.x; q.xy *= rot(turn_); float d = arc2(q.xy, PI * .97, PI * .88, 1.2) - .15; U(ext(d, q.z, .15, .09), WHITE);
  vec2 h = q.xy - vec2(.06, 1.2); h = -vec2(h.y, -h.x); U(ext(tri2(vec2(h.x, h.y + .02), .44, .09), q.z, .15, .09), WHITE);
  vec2 n = p.xy + vec2(.36, 0); float t = min(arc2(n - vec2(0, .205), PI * .22, PI * .72, .2), arc2(n - vec2(0, -.215), PI * .78, PI * .74, .215)) - .085; // 3
  n = p.xy - vec2(.36, 0); n.y -= clamp(n.y, -.19, .19); t = min(t, abs(length(n) - .235) - .085); U(ext(t, p.z, .12, .06), WHITE);
}
void scene(vec3 p) {
  U(cove(p), GROUND); float t = uTime, press = bump(t, .14, .09), spin = S(.16, .74, t);
  vec3 q = p - vec3(0, 2.72 + .05 * press, -1.5); q.yz *= rot(-.04); again(q, -spin * 2. * PI);
  q = p - vec3(0, .76 - .05 * press, 1.05); q.yz *= rot(.6); gamepadS(q, 1.16, press * 1.6);
  FEED = -S(.16, .80, t) * PITCH * 24.; strip(p - vec3(0, 0, -.9), -6., 6.); // the film runs back
}
void other(int m, vec3 p, inout vec3 n, inout Mat k) { coveMat(p, k); }
