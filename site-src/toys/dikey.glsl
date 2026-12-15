#include cove
// a video lies down, turns upright, and the face that sat in its corner comes to the top
void scene(vec3 p) {
  U(cove(p), GROUND); float t = uTime; T = S(.14, .42, t) - S(.80, 1., t); float hop = .34 * sin(PI * T);
  vec3 q = p - vec3(0, mix(.79, 1.445, T) + hop, .1); q.xz *= rot(.22); q /= 1.06; float D0 = D; int M0 = M; D = 1e9; phone(q); D *= 1.06; if (D0 < D) { D = D0; M = M0; }
  q = p - vec3(-1.9, .40, 1.15); q.xz *= rot(-.35); stopBlock(q, .95, RED);
  q = p - vec3(1.75, .45, 1.2); q.xz *= rot(-.45); playBlock(q, .95, YELLOW);
  q = p - vec3(2.35, .37, -.5); recBlock(q, .8, VIOLET); q = p - vec3(-2.3, .55, -.9); q.xz *= rot(.3); pauseBlock(q, 1.2, BLUE);
}
void other(int m, vec3 p, inout vec3 n, inout Mat k) { coveMat(p, k); }
