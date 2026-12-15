#include cove
#define CX .72
#define PIECE (PITCH * 12.)
#define GAP .2
// The film comes from the left; what is cut off travels on to the right as a clip of its own.
void scene(vec3 p) {
  U(cove(p), GROUND); float t = uTime, e = S(.36, .92, t), k0 = .86;
  FEED = e * PIECE; strip(p, -6., CX - .02 + e * PIECE * k0);
  float go = S(.22, .80, t); for (int i = 0; i < 2; i++) { float a = CX + .02 + (float(i) + go) * (PIECE * k0 + GAP); FEED = (float(i) + go) * (PIECE + GAP / k0); strip(p, a, a + PIECE * k0 - .04); }
  vec3 q = p - vec3(CX, 1.80, stripF(CX)); q.xz *= rot(.12); float snip = bump(t, .18, .07); scissors(q, mix(.34, .035, snip));
  float h = fract(t * 2.); q = p - vec3(-1.5, 2.95, -1.15); q.xz *= rot(.14); vec3 dots = .12 * vec3(bump(h, .2, .13), bump(h, .34, .13), bump(h, .48, .13)); bubble(q, dots);
  U(cap(p, vec3(-1.3, 0, -1.25), vec3(-1.3, 2.45, -1.25), .065), CREAM);
}
void other(int m, vec3 p, inout vec3 n, inout Mat k) { coveMat(p, k); }
