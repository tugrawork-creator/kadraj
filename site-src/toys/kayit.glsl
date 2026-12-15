#include cove
void pose(float t, out vec3 tip, out vec2 look) {
  float go = S(.04, .26, t) - S(.80, .98, t), in_ = S(.34, .52, t) - S(.72, .90, t); ZOOM = 1. + .3 * in_; PRESS = bump(t, .29, .035);
  tip = mix(vec3(.74, -.52, .5), vec3(.30, -.14, .40), go); tip.z -= .07 * PRESS; look = mix(vec2(.18, .02), vec2(-.42, .30), go);
}
void scene(vec3 p) {
  U(cove(p), GROUND); vec3 tip; vec2 look; pose(uTime, tip, look);
  vec3 q = p - vec3(-.28, 0, -.15); q.xz *= rot(-.32); monitor(q, tip, look);
  q = p - vec3(1.75, 0, 1.0); q.xz *= rot(-.3); mic(q);
}
void other(int m, vec3 p, inout vec3 n, inout Mat k) { coveMat(p, k); }
