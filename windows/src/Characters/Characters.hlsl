// The characters that speak for somebody who does not want to be seen. Their bodies are triangles (SolidMesh), their faces
// are drawn here, onto the front of the head: so eyes and mouths are sharp at every size and can take any shape.
//
// The world: x to the right of the viewer, y up, z towards the viewer; a head is about one unit wide. Colours are linear
// light. Shader model 4.0, like everything in Shaders.hlsl.

cbuffer Figure : register(b1)
{
    float4 Bones[24];     // three rows for each bone: from the place at rest to the place in the world
    float4 Lens;          // the pixel that the eye looks at, pixels per unit at z = 0 times Eye.z
    float4 Eye;           // where the eye is
    float4 Size;          // 1 / width, 1 / height of the surface, nearest and farthest distance
    float4 Colors[16];    // colour and gloss of every stuff
    float4 Lamp;          // the light of the headphones, and how bright it is
    float4 Edge;          // colour of the light from behind, how strong it is
    float4 Lids;          // left and right eye: how far open (1 = as usual), how much they smile; how far they are torn open
    float4 Look;          // gaze (x, y), size of the pupils
    float4 Voice;         // mouth: open, wide (-1 ... 1), teeth, smile
    float4 EyePlace;      // x, y, radii
    float4 EyeShape;      // tilt, pupil: radii, how much of the eye's white is seen
    float4 MouthPlace;    // y, half width, height of the bow in the middle, how far it opens at most
    float4 EarFrom, EarTo; // the hollow of an ear: place and radius at its root and its tip
    float4 Card;          // the rectangle that cuts the body off, pixels
    float4 CardMore;      // its radius; how high above it the head may look out
    float4 HeadBall;      // what throws a shadow onto the body: place, radius
    float4 LeftBall, RightBall;
};

static const uint Skin = 0, Ear = 1, Nose = 2, Cloth = 3, Cord = 4, Shell = 5, Cushion = 6, Light = 7, Paw = 8, Teeth = 9,
    Iris = 10, Inside = 11, Tongue = 12, Pale = 13, Dark = 14, Print = 15;

struct Corner
{
    float4 place : PLACE;       // and how open it lies
    float4 normal : NORMAL;     // and which part it belongs to
};

struct Spot
{
    float4 position : SV_Position;
    centroid float3 rest : REST;
    centroid float3 world : WORLD;
    centroid float3 normal : NORMAL;
    centroid float open : OPEN;
    nointerpolation uint stuff : STUFF;
    nointerpolation float4 color : COLORS;
};

Spot FigureVertex(Corner c)
{
    Spot s;
    uint part = (uint)(c.normal.w + 0.5), bone = part % 8 * 3;
    s.stuff = part / 8;
    s.color = Colors[s.stuff];
    float4 p = float4(c.place.xyz, 1);
    // The chin goes down with the mouth.
    if (s.stuff == Skin && bone == 3) p.y -= Voice.x * MouthPlace.w * 0.42 * smoothstep(MouthPlace.x + 0.02, MouthPlace.x - 0.14, p.y) * smoothstep(-0.05, 0.3, p.z);
    s.rest = c.place.xyz;
    s.world = float3(dot(Bones[bone], p), dot(Bones[bone + 1], p), dot(Bones[bone + 2], p));
    s.normal = float3(dot(Bones[bone].xyz, c.normal.xyz), dot(Bones[bone + 1].xyz, c.normal.xyz), dot(Bones[bone + 2].xyz, c.normal.xyz));
    s.open = c.place.w;
    float3 to = s.world - Eye.xyz;
    float far = -to.z;
    float2 at = Lens.xy * far + to.xy * float2(Lens.z, -Lens.z);
    s.position = float4(at.x * Size.x * 2 - far, far - at.y * Size.y * 2, (far - Size.z) * Size.w / (Size.w - Size.z), far);
    return s;
}

// ---------------------------------------------------------------------------------------------- Shapes on the face

/// 1 inside, 0 outside, and a pixel's width in between.
float Mask(float distance, float pixel)
{
    return saturate(0.5 - distance / pixel);
}

float Oval(float2 p, float2 r)
{
    float k = length(p / r), g = length(p / (r * r));
    return k * (k - 1) / max(g, 0.0001);
}

float Stroke(float2 p, float2 from, float2 to, float thick, float thin)
{
    float2 q = p - from, along = to - from;
    float t = saturate(dot(q, along) / dot(along, along));
    return length(q - along * t) - lerp(thick, thin, t);
}

float Stick(float3 p, float4 from, float4 to)
{
    float3 q = p - from.xyz, along = to.xyz - from.xyz;
    float t = saturate(dot(q, along) / dot(along, along));
    return length(q - along * t) - lerp(from.w, to.w, t);
}

float2 Turned(float2 p, float angle)
{
    float s, c;
    sincos(angle, s, c);
    return float2(c * p.x + s * p.y, c * p.y - s * p.x);
}

struct Stuff
{
    float3 color, glow;
    float gloss, fuzz;
};

/// One eye. The iris fills it, as with animals; white is seen only where EyeShape.w says so.
void PaintEye(inout Stuff s, inout float3 n, float2 p, float pixel)
{
    float side = p.x < 0 ? -1 : 1, open = side < 0 ? Lids.x : Lids.y, smile = Lids.z;
    float2 r = EyePlace.zw * (1 + 0.16 * Lids.w);
    float2 q = Turned(float2(p.x * side - EyePlace.x, p.y - EyePlace.y), EyeShape.x);
    float2 u = q / r;
    float reach = Oval(q, r);
    if (reach > 0.09) return;

    // It lies a little deeper than the skin around it, and the lids go around the ball.
    float skin = Mask(-reach, pixel), seen = saturate((lerp(-0.90, 1.04, open) - lerp(-1.02, 0.79, smile)) / 1.1);
    float close = saturate(1 - reach / 0.045);
    s.color *= 1 - 0.26 * close * close * skin * seen;
    // A closed lid goes over into the skin.
    float far = length(u);
    n = normalize(n + float3(u.x * side, u.y, 0) * lerp(0.75 * smoothstep(1.0, 0.45, far), 0.55, seen) * (1 - skin) * saturate(far));

    float bow = sqrt(max(1 - u.x * u.x, 0.0));
    float up = lerp(-bow + 0.10, bow + 0.04, open), low = lerp(-bow - 0.02, bow * 0.95 - 0.16, smile);
    float inside = max(reach, max(u.y - up, low - u.y) * r.y);

    // The eyeball
    float2 g = float2(Look.x * side, Look.y) * float2(0.26, 0.20);
    float2 b = u - g;
    float ring = length(b * float2(1, 0.95));
    float3 iris = Colors[Iris].rgb * lerp(0.45, 1.75, saturate(0.42 - b.y * 0.62));
    iris *= lerp(1, 0.30, smoothstep(0.62, 1.05, length(u)));
    float white = EyeShape.w;
    float3 ball = lerp(iris, float3(0.86, 0.87, 0.90), white * smoothstep(-0.03, 0.03, ring - 0.72));
    float pupil = Oval(b, EyeShape.yz * Look.z);
    ball = lerp(ball, float3(0.004, 0.004, 0.007), saturate(0.5 - pupil / max(pixel / r.x, 0.05)));
    // Light that goes through the eye and comes out on the other side
    ball += Colors[Iris].rgb * 0.9 * saturate(1 - length((u - float2(0.10, -0.52)) / float2(0.52, 0.30))) * (1 - white * 0.7);
    ball *= lerp(0.42, 1, saturate((up - u.y) * 1.9));
    float shine = Mask(Oval(q - float2(-0.30 * side, 0.38) * r, r.x * float2(0.25, 0.29)), pixel);
    shine = max(shine, 0.75 * Mask(Oval(q - float2(0.32 * side, -0.36) * r, r.x * float2(0.11, 0.12)), pixel));
    shine *= saturate((up - u.y) * 5) * saturate((u.y - low) * 5);

    float in_ = Mask(inside, pixel) * saturate((up - low) * 8);
    s.color = lerp(s.color, ball, in_);
    s.glow = lerp(s.glow, float3(1, 1, 1) * shine * 0.95, in_);
    s.gloss = lerp(s.gloss, 0.0, in_);
    s.fuzz *= 1 - in_;

    // The upper lid has a dark edge, thicker outside, which ends in a point on both sides.
    float edge = abs(u.y - lerp(up, low, saturate((low - up + 0.12) * 4))) * r.y / sqrt(1 + 2.2 * u.x * u.x * (1 - seen));
    float thick = lerp(0.006, 0.0125, saturate(u.x * 0.5 + 0.5)) * lerp(1.5, 1, seen) * sqrt(saturate((1.03 - abs(u.x)) * 3.5));
    float line_ = Mask(edge - thick, pixel) * step(abs(u.x), 1.03);
    s.color = lerp(s.color, Colors[Dark].rgb * 0.22, line_);
    s.glow *= 1 - line_;
}

/// The mouth: closed it is a line with a bow in the middle; it opens downwards.
void PaintMouth(inout Stuff s, float2 p, float pixel, float fangs)
{
    float wide = MouthPlace.y * lerp(0.62, 1.22, Voice.y * 0.5 + 0.5), open = Voice.x * MouthPlace.w;
    float u = p.x / wide, a = abs(u);
    float bow = 2 * a - 1;
    // Open, and above all round, the bow gets flat.
    float flat_ = saturate(1 - 0.75 * smoothstep(0.05, 0.6, Voice.x)) * lerp(1, 0.25, saturate(-Voice.y) * saturate(Voice.x * 4));
    if (a > 1.5) return;
    float round_ = sqrt(max(1 - u * u, 0));
    float up = MouthPlace.x - MouthPlace.z * (1 - bow * bow) * flat_ + Voice.w * 0.045 * a * a + open * 0.22 * (round_ - 0.35) * saturate(-Voice.y);
    float low = up - open * lerp(pow(round_, 0.75), round_ * 1.1, saturate(-Voice.y));
    float slope = 1 / sqrt(1 + 4 * open * open * u * u / (wide * wide));

    float inside = Mask(max(p.y - up, (low - p.y) * slope), pixel) * step(a, 1) * saturate(open / 0.012);
    if (inside > 0)
    {
        float deep = saturate((up - p.y) / max(open, 0.001));
        float3 c = Colors[Inside].rgb * lerp(0.35, 1.0, deep);
        // The tongue comes up when the mouth is wide.
        float2 t = p - float2(0, up - open * 1.02);
        float tongue = Oval(t, float2(wide * 0.66, open * lerp(0.42, 0.55, saturate(Voice.y))));
        c = lerp(c, Colors[Tongue].rgb * lerp(0.75, 1.1, saturate(-tongue / 0.03)), Mask(tongue, pixel));
        // Teeth: a row for s and f, two fangs always
        float row = max(up - 0.026 - 0.012 * Voice.z - p.y, abs(p.x) - wide * 0.72);
        c = lerp(c, Colors[Teeth].rgb * 0.92, Mask(row, pixel) * saturate(Voice.z * 2));
        float2 f = float2(abs(p.x) - wide * 0.56, up - p.y);
        float fang = max(abs(f.x) - 0.0155 * (1 - f.y / 0.034), f.y - 0.032);
        c = lerp(c, Colors[Teeth].rgb, Mask(fang * 0.8, pixel) * fangs * smoothstep(0.022, 0.055, open));
        s.color = lerp(s.color, c, inside);
        s.gloss = lerp(s.gloss, 0.35, inside);
        s.fuzz *= 1 - inside;
    }
    // The lower lip, and where the teeth meet
    float lip = min(abs((low - p.y) * slope) - 0.0042, lerp(1, abs(p.y - lerp(up, low, 0.55)) - 0.0028, step(0.5, Voice.z)));
    s.color = lerp(s.color, Colors[Dark].rgb * 0.30, Mask(lip, pixel) * step(a, 1) * smoothstep(0.012, 0.03, open) * 0.75);
    // The line itself; at its ends it goes a little into the cheeks.
    float edge = abs(p.y - up) / sqrt(1 + pow(4 * MouthPlace.z * flat_ / wide * bow, 2)) * step(a, 1);
    float ends = length(p - float2(sign(p.x) * wide, MouthPlace.x + Voice.w * 0.045));
    float line_ = (a > 1 ? ends : edge) - 0.0085;
    s.color = lerp(s.color, Colors[Dark].rgb * 0.30, Mask(line_, pixel) * 0.92);
}

// ---------------------------------------------------------------------------------------------- The figures

void PaintCat(inout Stuff s, inout float3 n, float3 p, float pixel)
{
    float2 m = float2(abs(p.x), p.y);
    float pale = min(Oval(p.xy - float2(0, -0.235), float2(0.225, 0.150)), Stroke(p.xy, float2(0, -0.14), float2(0, 0.10), 0.075, 0.012));
    s.color = lerp(s.color, Colors[Pale].rgb, Mask(pale, max(pixel, 0.022)));
    float dark = Stroke(p.xy, float2(0, 0.42), float2(0, 0.265), 0.034, 0.010);
    dark = min(dark, Stroke(m, float2(0.125, 0.42), float2(0.095, 0.285), 0.030, 0.009));
    dark = min(dark, Stroke(m, float2(0.56, -0.02), float2(0.43, -0.055), 0.024, 0.008));
    dark = min(dark, Stroke(m, float2(0.55, -0.12), float2(0.42, -0.135), 0.022, 0.008));
    s.color = lerp(s.color, Colors[Dark].rgb, Mask(dark, max(pixel, 0.012)));
    // Blush
    float blush = saturate(1 - length((m - float2(0.33, -0.165)) / float2(0.10, 0.062)));
    s.color = lerp(s.color, Colors[Nose].rgb, blush * 0.45);
    float lip = Stroke(p.xy, float2(0, -0.135), float2(0, MouthPlace.x), 0.0075, 0.0075);
    s.color = lerp(s.color, Colors[Dark].rgb * 0.30, Mask(lip, pixel) * 0.85);
    PaintMouth(s, p.xy, pixel, 1);
    PaintEye(s, n, p.xy, pixel);
}

// ---------------------------------------------------------------------------------------------- Light

static const float3 KeyFrom = float3(-0.488, 0.650, 0.583), FillFrom = float3(0.822, 0.103, 0.560);

float BallShadow(float3 at, float3 to, float4 ball)
{
    float3 o = at - ball.xyz;
    float b = dot(o, to), h = b * b - dot(o, o) + ball.w * ball.w;
    float near = sqrt(max(0, ball.w * ball.w - h)) - ball.w, t = -b - sqrt(max(h, 0));
    return t < 0 ? 1 : smoothstep(0, 1, 0.5 + 4.5 * near / max(t, 0.001) + 0.5 * step(0.00001, near));
}

/// What a shiny surface sees: a dark studio with a large window at the upper left, a strip at the right and a bright floor.
float3 Studio(float3 r, float blur)
{
    float2 at = r.xy / (1.05 + r.z);
    float2 q = abs(at - float2(-0.42, 0.50)) - float2(0.20, 0.17);
    float window = saturate(0.5 - (length(max(q, 0)) + min(max(q.x, q.y), 0) - 0.05) / (0.05 + blur));
    q = abs(at - float2(0.74, 0.12)) - float2(0.035, 0.42);
    float strip = saturate(0.5 - (length(max(q, 0)) + min(max(q.x, q.y), 0) - 0.03) / (0.05 + blur));
    float3 room = lerp(float3(0.10, 0.09, 0.11), float3(0.30, 0.34, 0.42), saturate(r.y * 0.5 + 0.5));
    return room + float3(1.0, 0.97, 0.92) * 5.0 * window + Edge.rgb * 2.6 * strip;
}

float3 Lit(Stuff s, Spot v, float3 n, float3 to)
{
    float up = n.y * 0.5 + 0.5, open = saturate(v.open);
    float3 room = lerp(float3(0.34, 0.27, 0.29), float3(0.60, 0.68, 0.84), up);
    // Light that bounces between bright surfaces: the brighter they are, the less a corner darkens.
    float3 k = saturate(s.color);
    float3 around = max(open.xxx, ((open * (2.0404 * k - 0.3324) + (-4.7951 * k + 0.6417)) * open + (2.7552 * k + 0.6903)) * open);
    float3 light = room * around * 0.80;

    float shade = smoothstep(0.05, 0.60, open);
    if (v.stuff == Paw && v.rest.z < 0.35) shade *= 0.30;
    else if (v.stuff == Cloth || v.stuff == Cord || v.stuff == Paw) shade *= BallShadow(v.world, KeyFrom, HeadBall);
    float key = saturate((dot(n, KeyFrom) + 0.28) / 1.28);
    // Where light turns into shadow skin and fur are warmer: some of it goes through them.
    light += float3(1.00, 0.945, 0.87) * 1.70 * pow(key.xxx, float3(1.45, 1.70, 1.85)) * shade;
    light += float3(0.50, 0.58, 0.85) * 0.26 * saturate(dot(n, FillFrom) * 0.65 + 0.35) * around;
    float3 color = s.color * light;

    float facing = saturate(dot(n, to)), edge = 1 - facing;
    // Soft hairs catch the light at the edge.
    color += s.color * s.fuzz * edge * edge * edge * (0.55 + 0.9 * up) * open;
    float behind = saturate(dot(n, normalize(float3(0.80, 0.25, -0.35))) * 0.9 + 0.15);
    color += Edge.rgb * Edge.w * (v.stuff == Cloth ? 0.55 : 1) * pow(edge, 2.2) * behind * open;
    color += float3(0.9, 0.95, 1.0) * 0.22 * pow(edge, 3) * saturate(dot(n, normalize(float3(-0.75, 0.45, -0.35)))) * open;

    if (s.gloss > 0)
    {
        float mirror = s.gloss * (0.04 + 0.96 * pow(edge, 5)) + 0.0;
        color += Studio(reflect(-to, n), (1 - s.gloss) * 0.9) * mirror * open * lerp(0.35, 1, s.gloss);
    }
    return color + s.glow;
}

float RoundedDistance(float2 p, float4 rect, float radius)
{
    float2 q = abs(p - (rect.xy + rect.zw) * 0.5) - (rect.zw - rect.xy) * 0.5 + radius;
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
}

float4 Finish(Stuff s, Spot v, float3 n, float3 to)
{
    float3 c = Lit(s, v, n, to);
    // What is too bright keeps its colour.
    float peak = max(c.r, max(c.g, c.b));
    if (peak > 0.65) c *= (1 - 0.35 * exp((0.65 - peak) / 0.35)) / peak;
    float alpha = 1;
    // The card cuts off the body, but not what lies on its edge, and the head looks out at the top.
    if ((v.stuff != Paw || v.rest.z < 0.35) && CardMore.w > 0)
        alpha = saturate(0.5 - RoundedDistance(v.position.xy, Card - float4(0, CardMore.y, 0, 0), CardMore.x));
    return float4(c, 1) * alpha;
}

Stuff Plain(Spot v)
{
    Stuff s;
    s.color = v.color.rgb;
    s.gloss = v.color.a;
    s.glow = 0;
    s.fuzz = v.stuff == Shell || v.stuff == Light || v.stuff == Nose ? 0 : 0.5;
    if (v.stuff == Light) s.glow = Lamp.rgb * Lamp.w;
    return s;
}

/// The emblem on the chest: the corners of a frame and a dot, like Kadraj's own.
void PaintChest(inout Stuff s, float3 p, float pixel)
{
    if (p.z < 0) return;
    float2 q = p.xy - float2(0, -0.985), a = abs(q);
    float2 box = a - 0.082;
    float frame = abs(length(max(box + 0.03, 0)) + min(max(box.x + 0.03, box.y + 0.03), 0) - 0.03) - 0.010;
    frame = max(frame, 0.040 - min(a.x, a.y));
    float mark = Mask(frame, pixel);
    s.color = lerp(s.color, Colors[Print].rgb, mark * 0.92);
    float dot_ = Mask(length(q) - 0.026, pixel);
    s.color = lerp(s.color, float3(0.95, 0.06, 0.08), dot_);
    s.glow += float3(0.9, 0.05, 0.07) * dot_ * 0.35;
}

float4 Cat(Spot v) : SV_Target
{
    float3 n = normalize(v.normal), to = normalize(Eye.xyz - v.world);
    Stuff s = Plain(v);
    float pixel = max(length(fwidth(v.rest.xy)) * 0.75, 0.0005);
    if (v.stuff == Skin && v.rest.z > 0) PaintCat(s, n, v.rest, pixel);
    if (v.stuff == Cloth) PaintChest(s, v.rest, pixel);
    // White on the chest, and at the toes
    if (v.stuff == Paw) s.color = lerp(s.color, Colors[Pale].rgb, v.rest.z < 0.35 ? smoothstep(0.19, 0.09, abs(v.rest.x)) : smoothstep(0.62, 0.72, v.rest.z + (v.rest.y + 1.20) * -0.5));
    if (v.stuff == Pale) s.fuzz = 0;
    if (v.stuff == Ear)
    {
        float hollow = Stick(float3(abs(v.rest.x), v.rest.yz), EarFrom, EarTo);
        s.color = lerp(s.color, Colors[Nose].rgb * 0.9, saturate(0.5 - (hollow - 0.012) / 0.02) * step(0, v.rest.z + 0.02));
    }
    return Finish(s, v, n, to);
}
