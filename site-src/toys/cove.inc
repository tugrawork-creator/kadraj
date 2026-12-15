// a paper backdrop in one colour, like in a photo studio
const vec3 SUN = normalize(vec3(-.55, .86, .62)); const float SUNSIZE = .13; const vec3 SUNCOL = vec3(1., .93, .84) * 1.5;
#ifndef EYE
#define EYE 0, 3.1, 12.2
#endif
#ifndef AIM
#define AIM 0, 1.6, 0
#endif
#ifndef CAMF
#define CAMF .42
#endif
#ifndef PAPER
#define PAPER hex(DCEBFF)
#endif
float S(float a, float b, float t) { t = clamp((t - a) / (b - a), 0., 1.); return t * t * t * (t * (t * 6. - 15.) + 10.); }
float bump(float t, float at, float w) { float x = abs(t - at) / w; return x < 1. ? .5 + .5 * cos(PI * x) : 0.; }
vec3 env(vec3 d) { return mix(PAPER * .55, vec3(.92, .95, 1.) * .66, smoothstep(-.2, .7, d.y)); }
vec4 back(vec2 uv, vec3 d) { return vec4(PAPER, 1); }
float haze(vec3 p, float t) { return 0.; }
vec3 hazeColour(vec2 uv, vec3 d) { return PAPER; }
void camera(out vec3 ro, out vec3 ta, out float fov) { ro = vec3(EYE); ta = vec3(AIM); fov = CAMF; }
float cove(vec3 p) { float f = p.y, w = p.z + 5.2; return smin(f, w, 5.5); }
void coveMat(vec3 p, inout Mat k) { k.coat = 0.; k.bump = .25; k.a = PAPER * (1. + .05 * (noise(p * 60.) - .5)); }
