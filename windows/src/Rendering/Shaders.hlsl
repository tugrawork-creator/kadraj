// Everything Kadraj draws. Compiled when the program starts (d3dcompiler_47.dll is part of Windows), shader model 4.0.
//
// Positions are canvas pixels, origin TOP-LEFT, pixel centres at .5. Colours are linear light and premultiplied with
// their alpha: the targets are sRGB surfaces, so the card converts after blending. Kadraj for Mac blends the same way
// (Core Image works in linear sRGB).

cbuffer Constants : register(b0)
{
    float4 Canvas;     // 1 / target width, 1 / target height, canvas position of the target's first pixel
    float4 Quad;       // the rectangle to draw: left, top, right, bottom
    float4 A, B, C, D, E, F;
};

Texture2D<float4> First : register(t0);
Texture2D<float4> Second : register(t1);
SamplerState Linear : register(s0);

static const float Pi = 3.14159265;

void QuadVertex(uint id : SV_VertexID, out float4 position : SV_Position)
{
    float2 p = lerp(Quad.xy, Quad.zw, float2(id & 1, id >> 1)) - Canvas.zw;
    position = float4(p * Canvas.xy * float2(2, -2) + float2(-1, 1), 0, 1);
}

float2 At(float4 position)
{
    return position.xy + Canvas.zw;
}

float3 ToLinear(float3 c)
{
    c = saturate(c);
    return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4);
}

// ---------------------------------------------------------------------------------------------- Shapes

/// Signed distance to a rounded rectangle, pixels; negative inside.
float RoundedDistance(float2 p, float4 rect, float radius)
{
    float2 q = abs(p - (rect.xy + rect.zw) * 0.5) - (rect.zw - rect.xy) * 0.5 + radius;
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
}

float Coverage(float distance)
{
    return saturate(0.5 - distance);
}

// ---------------------------------------------------------------------------------------------- Pictures

/// A: texture position = p * A.xy + A.zw.  B.x: opacity
float4 Copy(float4 position : SV_Position) : SV_Target
{
    return First.SampleLevel(Linear, At(position) * A.xy + A.zw, 0) * B.x;
}

/// Cubic (Catmull-Rom) kernel: sharp when enlarging; stretched by the scale, it is a clean low-pass when reducing.
float Cubic(float x)
{
    x = abs(x);
    float x2 = x * x, x3 = x2 * x;
    return x < 1 ? 1.5 * x3 - 2.5 * x2 + 1 : x < 2 ? -0.5 * x3 + 2.5 * x2 - 4 * x + 2 : 0;
}

// Resampling works in two passes: first along the rows into a floating point surface, then along the columns. It mixes
// the stored sRGB values, not linear light, as Core Image does: dark text on white keeps its weight that way.
//
// Rows     A: source columns per canvas pixel, source column of canvas x = 0, kernel scale, number of taps
//          B: first and last usable source column, source row of the target's first row
//          C: 1 / chroma width, 1 / chroma height, the last chroma position that is picture
//          D, E: YCbCr matrix, see ColorMatrix; E.z: makes 10 bit values in 16 the same as 8 bit ones
//          F: quarter turns to the right that make it upright (+ 4: then mirrored), stored width and height, 1 = HLG, 2 = PQ
float3 ToSrgb(float3 c)
{
    c = saturate(c);
    return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1 / 2.4) - 0.055;
}

/// HDR (BT.2020) as an ordinary picture: white paper (203 nits) stays nearly white, what is brighter is squeezed in above it.
float3 FromHdr(float3 c)
{
    float3 light;
    if (F.w < 1.5)
    {
        light = c <= 0.5 ? c * c / 3 : (exp((c - 0.55991073) / 0.17883277) + 0.28466892) / 12;
        light *= pow(max(dot(light, float3(0.2627, 0.6780, 0.0593)), 0.000001), 0.2) * (1000 / 203.0);
    }
    else
    {
        float3 p = pow(c, 1 / 78.84375);
        light = pow(max(p - 0.8359375, 0) / (18.8515625 - 18.6875 * p), 1 / 0.1593017578125) * (10000 / 203.0);
    }
    light = max(0, float3(dot(light, float3(1.6605, -0.5876, -0.0728)), dot(light, float3(-0.1246, 1.1329, -0.0083)),
                          dot(light, float3(-0.0182, -0.1006, 1.1187))));
    float peak = max(light.r, max(light.g, light.b));
    if (peak > 0.7) light *= (1 - 0.3 * exp((0.7 - peak) / 0.3)) / peak;
    return ToSrgb(light);
}

float3 VideoTexel(int column, int row)
{
    // From the upright picture to the stored one
    int turn = (int)F.x, width = (int)F.y, height = (int)F.z;
    if (turn >= 4)
    {
        turn -= 4;
        column = (turn == 1 || turn == 3 ? height : width) - 1 - column;
    }
    int2 at = int2(column, row);
    if (turn == 1) at = int2(row, height - 1 - column);
    else if (turn == 2) at = int2(width - 1 - column, height - 1 - row);
    else if (turn == 3) at = int2(width - 1 - row, column);
    column = at.x;
    row = at.y;
    float luma = First.Load(int3(column, row, 0)).r * E.z;
    // Chroma samples sit on every second luma column and between two luma rows (MPEG-2 / H.264 "left" siting).
    // Behind the picture come the rows that only fill up the last block. Their colour must not get in.
    float2 uv = min(float2(column * 0.5 + 0.5, row * 0.5 + 0.25), C.zw) * C.xy;
    float2 c = Second.SampleLevel(Linear, uv, 0).rg * E.z - 128.0 / 255;
    luma = luma * D.x + D.y;
    float3 rgb = saturate(float3(luma + D.z * c.y, luma + E.x * c.x + E.y * c.y, luma + D.w * c.x));
    [branch] if (F.w > 0) rgb = FromHdr(rgb);
    return rgb;
}

float4 RowsVideo(float4 position : SV_Position) : SV_Target
{
    float source = At(position).x * A.x + A.y;
    int first = (int)ceil(source - 2 * A.z - 0.5), row = (int)position.y + (int)B.z;
    float4 sum = 0;
    [loop] for (int i = 0; i < (int)A.w; i++)
    {
        float weight = Cubic((first + i + 0.5 - source) / A.z);
        sum += float4(VideoTexel(clamp(first + i, (int)B.x, (int)B.y), row), 1) * weight;
    }
    return float4(sum.rgb / sum.a, 1);
}

float4 RowsPicture(float4 position : SV_Position) : SV_Target
{
    float source = At(position).x * A.x + A.y;
    int first = (int)ceil(source - 2 * A.z - 0.5), row = (int)position.y + (int)B.z;
    float4 sum = 0;
    [loop] for (int i = 0; i < (int)A.w; i++)
    {
        float weight = Cubic((first + i + 0.5 - source) / A.z);
        sum += float4(First.Load(int3(clamp(first + i, (int)B.x, (int)B.y), row, 0)).rgb, 1) * weight;
    }
    return float4(sum.rgb / sum.a, 1);
}

// Columns  A: source rows per canvas pixel, source row of canvas y = 0, kernel scale, number of taps (rows of the surface)
//          B: first and last usable row, canvas x of the surface's first column
//          C: rounded rectangle that stays visible      D: its radius, opacity
float4 MixedColumns(float2 p)
{
    float source = p.y * A.x + A.y;
    int first = (int)ceil(source - 2 * A.z - 0.5), column = (int)floor(p.x - B.z);
    float4 sum = 0;
    [loop] for (int i = 0; i < (int)A.w; i++)
    {
        float weight = Cubic((first + i + 0.5 - source) / A.z);
        sum += float4(First.Load(int3(column, clamp(first + i, (int)B.x, (int)B.y), 0)).rgb, 1) * weight;
    }
    return float4(ToLinear(sum.rgb / sum.a), Coverage(RoundedDistance(p, C, D.x)) * D.y);
}

float4 Columns(float4 position : SV_Position) : SV_Target
{
    float4 c = MixedColumns(At(position));
    return float4(c.rgb * c.a, c.a);
}

/// The same, E: how much of the colours is gone, how much of the light stays (0 ... 1), how much more of what is bright goes
float4 FadedColumns(float4 position : SV_Position) : SV_Target
{
    float4 c = MixedColumns(At(position));
    c.rgb = lerp(c.rgb, dot(c.rgb, float3(0.2126, 0.7152, 0.0722)), E.x) * E.y;
    c.rgb /= 1 + E.z * max(c.r, max(c.g, c.b));
    return float4(c.rgb * c.a, c.a);
}

// The same two passes for masks: the plain average of what a cell covers, in linear light.
float4 AverageRows(float4 position : SV_Position) : SV_Target
{
    float source = At(position).x * A.x + A.y;
    int first = (int)ceil(source - 2 * A.z - 0.5), row = (int)position.y + (int)B.z;
    float4 sum = 0;
    [loop] for (int i = 0; i < (int)A.w; i++)
    {
        float weight = saturate(0.5 * A.x + 0.5 - abs(first + i + 0.5 - source));
        if (weight > 0) sum += float4(ToLinear(VideoTexel(clamp(first + i, (int)B.x, (int)B.y), row)), 1) * weight;
    }
    return float4(sum.rgb / sum.a, 1);
}

float4 AverageColumns(float4 position : SV_Position) : SV_Target
{
    float2 p = At(position);
    float source = p.y * A.x + A.y;
    int first = (int)ceil(source - 2 * A.z - 0.5), column = (int)floor(p.x - B.z);
    float4 sum = 0;
    [loop] for (int i = 0; i < (int)A.w; i++)
    {
        float weight = saturate(0.5 * A.x + 0.5 - abs(first + i + 0.5 - source));
        if (weight > 0) sum += float4(First.Load(int3(column, clamp(first + i, (int)B.x, (int)B.y), 0)).rgb, 1) * weight;
    }
    return float4(sum.rgb / sum.a, 1);
}

/// A place between the centres of cells (First), whose last column and row are given: cubic B-spline, soft, without the grid.
float3 Between(float2 cell, float2 last)
{
    float3 color = 0;
    float2 base = floor(cell - 0.5), f = cell - 0.5 - base, g = 1 - f;
    float4 wx = float4(g.x * g.x * g.x, 4 - 3 * f.x * f.x * (2 - f.x), 4 - 3 * g.x * g.x * (2 - g.x), f.x * f.x * f.x) / 6;
    float4 wy = float4(g.y * g.y * g.y, 4 - 3 * f.y * f.y * (2 - f.y), 4 - 3 * g.y * g.y * (2 - g.y), f.y * f.y * f.y) / 6;
    for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
            color += First.Load(int3(clamp(base + float2(x - 1, y - 1), 0, last), 0)).rgb * wx[x] * wy[y];
    return color;
}

/// The few cells of a masked area, enlarged.  A: cell position = p * A.xy + A.zw  B: last column and row, 1 = smooth
/// C: the area  D: the screen, whose corners stay round  E: their radius
float4 Cells(float4 position : SV_Position) : SV_Target
{
    float2 p = At(position), cell = p * A.xy + A.zw;
    float3 color = 0;
    if (B.z < 0.5) color = First.Load(int3(clamp(floor(cell), 0, B.xy), 0)).rgb;
    else color = Between(cell, B.xy);
    float alpha = min(Coverage(RoundedDistance(p, C, 0)), Coverage(RoundedDistance(p, D, E.x)));
    return float4(color * alpha, alpha);
}

// What a stream must not show (ShieldPainter). The planes of an NV12 picture are drawn into one after the other. A mask that is
// half as wide and high as the picture says what is hidden; those points are never read.

/// The mask itself, and an empty one.  A.x: 1 = hidden
float4 HiddenPlace(float4 position : SV_Position) : SV_Target
{
    return A.x;
}

/// The mean of what may be seen in each cell, and how much of the cell that is.
/// First: the plane  Second: the mask  A: size of a cell in points of the plane, points of the plane for one of the mask
float4 SeenCells(float4 position : SV_Position) : SV_Target
{
    const int Few = 12;
    float2 corner = floor(position.xy) * A.xy;
    float3 sum = 0;
    [loop] for (int y = 0; y < Few; y++)
        [loop] for (int x = 0; x < Few; x++)
        {
            int2 at = (int2)(corner + (float2(x, y) + 0.5) / Few * A.xy);
            if (Second.Load(int3(at / (int)A.z, 0)).r < 0.5) sum += float3(First.Load(int3(at, 0)).rg, 1);
        }
    return sum.z > 0 ? float4(sum.xy / sum.z, 0, sum.z / (Few * Few)) : 0;
}

/// Gives every cell a colour: its own, or that of the others, the near ones most.
/// First: SeenCells  Second: the colours of the picture before  A: columns, rows, how much of the colours before stays, 0 = brightness, 1 = colour
float4 FilledCells(float4 position : SV_Position) : SV_Target
{
    float4 before = Second.Load(int3(position.xy, 0));
    float3 sum = 0;
    [loop] for (int y = 0; y < (int)A.y; y++)
        [loop] for (int x = 0; x < (int)A.x; x++)
        {
            float4 cell = First.Load(int3(x, y, 0));
            float2 away = float2(x, y) + 0.5 - position.xy;
            float near = dot(away, away) + 0.3;
            sum += float3(cell.rg, 1) * cell.a / (near * near);
        }
    // Nothing can be seen: what there was, or a dark gray at the very beginning.
    if (sum.z <= 0) return before.a > 0 ? before : float4(A.w < 0.5 ? 0.16 : 128 / 255.0, 128 / 255.0, 0, 1);
    return float4(lerp(sum.xy / sum.z, before.rg, before.a > 0 ? A.z : 0), 0, 1);
}

/// The same as Between with four looks instead of sixteen: the card mixes two neighbours on its own.
float2 Haze(float2 cell, float2 size)
{
    float2 base = floor(cell - 0.5), f = cell - 0.5 - base, g = 1 - f;
    float2 second = (4 - 3 * f * f * (2 - f)) / 6, last = f * f * f / 6;
    float2 near = g * g * g / 6 + second, far = 1 - near;
    float2 one = (base - 0.5 + second / near) / size, two = (base + 1.5 + last / far) / size;
    return (First.SampleLevel(Linear, one, 0).rg * near.x + First.SampleLevel(Linear, float2(two.x, one.y), 0).rg * far.x) * near.y
         + (First.SampleLevel(Linear, float2(one.x, two.y), 0).rg * near.x + First.SampleLevel(Linear, two, 0).rg * far.x) * far.y;
}

/// A cover, on one plane: a darker haze of the colours around, with stripes that say that this is meant, and a fine line at its edge.
/// First: FilledCells  Second: the mask  A: cell = p * A.xy, last column and row  B: points of the plane for one of the mask, 0 = brightness, 1 = colour, last point of the mask
float4 Hidden(float4 position : SV_Position) : SV_Target
{
    float2 color = Haze(position.xy * A.xy, A.zw + 1);
    if (B.y > 0.5) return float4(128 / 255.0 + (color - 128 / 255.0) * 0.8, 0, 1);
    int2 at = (int2)position.xy / (int)B.x, last = (int2)B.zw;
    float around = min(min(Second.Load(int3(max(at.x - 1, 0), at.y, 0)).r, Second.Load(int3(min(at.x + 1, last.x), at.y, 0)).r),
                       min(Second.Load(int3(at.x, max(at.y - 1, 0), 0)).r, Second.Load(int3(at.x, min(at.y + 1, last.y), 0)).r));
    float light = (color.r - 16 / 255.0) * 0.7;
    light += frac((position.x + position.y) / 36) < 0.5 ? 0.012 : 0;
    if (around < 0.5) light = light + 0.10;
    return float4(16 / 255.0 + clamp(light, 0, 219 / 255.0), 0, 0, 1);
}

/// The mean of each tile of a plane, and in alpha whether it is to be blurred.
/// First: the plane  Second: white where a tile is to be blurred  A: size of a tile in points of the plane, last point of the plane
float4 TileCells(float4 position : SV_Position) : SV_Target
{
    const int Few = 8;
    float2 corner = floor(position.xy) * A.xy, sum = 0;
    [loop] for (int y = 0; y < Few; y++)
        [loop] for (int x = 0; x < Few; x++)
            sum += First.Load(int3(min(corner + (float2(x, y) + 0.5) / Few * A.xy, A.zw), 0)).rg;
    return float4(sum / (Few * Few), 0, Second.Load(int3(position.xy, 0)).r);
}

/// Lies over the tiles that nobody has read: nothing of them is left but the means of the tiles, softly mixed, and it fades away
/// in the ones beside them. One plane.
/// First: TileCells  Second: the mask of the covers, which stay as they are  A: cell = p * A.xy, columns, rows  B: points of the plane for one of the mask, 1 = there is a mask, last point of it
float4 Unread(float4 position : SV_Position) : SV_Target
{
    float2 cell = position.xy * A.xy;
    float much = saturate(First.SampleLevel(Linear, cell / A.zw, 0).a * 4);
    if (B.y > 0.5 && Second.Load(int3(min((int2)position.xy / (int)B.x, (int2)B.zw), 0)).r > 0.5) much = 0;
    return float4(Haze(cell, A.zw), 0, 1) * much;
}

/// Gaussian blur along one axis.  A: step between taps (texture), sigma in taps, number of taps to each side
float4 Blur(float4 position : SV_Position) : SV_Target
{
    float2 uv = position.xy * Canvas.xy;
    float4 sum = First.SampleLevel(Linear, uv, 0);
    float total = 1;
    [loop] for (int i = 1; i <= (int)A.w; i++)
    {
        float weight = exp(-0.5 * i * i / (A.z * A.z));
        sum += (First.SampleLevel(Linear, uv + A.xy * i, 0) + First.SampleLevel(Linear, uv - A.xy * i, 0)) * weight;
        total += 2 * weight;
    }
    return sum / total;
}

// ---------------------------------------------------------------------------------------------- Plain shapes

/// A: rounded rectangle.  B: radius, width of a frame (0 = filled)  C: colour
float4 Fill(float4 position : SV_Position) : SV_Target
{
    float2 p = At(position);
    float alpha = Coverage(RoundedDistance(p, A, B.x));
    if (B.y > 0) alpha *= 1 - Coverage(RoundedDistance(p, A + float4(B.yy, -B.yy), max(0, B.x - B.y)));
    return float4(C.rgb, 1) * C.a * alpha;
}

/// What a character looks out of: two colours, and light around its head.
/// A: rounded rectangle.  B: radius, opacity  C, D: colours at the top and at the bottom
float4 Backdrop(float4 position : SV_Position) : SV_Target
{
    float2 p = At(position), u = (p - A.xy) / (A.zw - A.xy);
    float alpha = Coverage(RoundedDistance(p, A, B.x)) * B.y;
    float3 c = lerp(C.rgb, D.rgb, smoothstep(0, 1, u.y));
    float glow = saturate(1 - length((p - lerp(A.xy, A.zw, float2(0.5, 0.40))) / (A.w - A.y)) / 0.62);
    c += (C.rgb * 0.55 + 0.05) * glow * glow;
    // A little grain, always the same: otherwise so soft a run of colours shows steps.
    c *= 1 + (frac(52.9829189 * frac(dot(floor(p), float2(0.06711056, 0.00583715)))) - 0.5) * 0.018;
    return float4(c, 1) * alpha;
}

/// How much of the picture there is around p.  level: 0 looks at the picture itself, 1 at a copy half as large, and so on
float Silhouette(float2 p, float level)
{
    // What the edge of the video has cut off goes on beyond it.
    return First.SampleLevel(Linear, min(p * A.xy + A.zw, B.xy - A.xy * (1.5 * exp2(level) - 1)), level).a;
}

/// Whether there can be anything of the picture within a distance. In a copy that is small enough four looks tell: each of its
/// points is the average of many.
bool IsNear(float2 p, float distance)
{
    float level = ceil(log2(distance)), aside = distance * 0.5;
    return Silhouette(p + float2(-aside, -aside), level) + Silhouette(p + float2(aside, -aside), level)
        + Silhouette(p + float2(-aside, aside), level) + Silhouette(p + float2(aside, aside), level) > 0;
}

/// Whether a circle around p meets the silhouette
float Meets(float2 p, float radius)
{
    float2 to;
    float most = 0;
    // So many looks that no tip lies between two of them
    int around = clamp(ceil(radius * 3.5), 12, 96);
    [loop] for (int i = 0; i < around; i++)
    {
        sincos(i * 2 * Pi / around, to.y, to.x);
        most = max(most, Silhouette(p + to * radius, 0));
    }
    return saturate(most * 4 - 1);
}

/// Behind a picture that has an outline of its own: a soft shadow, and a line around it.
/// A: texture position = p * A.xy + A.zw.  B: where the picture ends in the texture, width of the line, sigma of the shadow
/// C: colour of the line  D: how far down the shadow falls, its opacity
float4 Halo(float4 position : SV_Position) : SV_Target
{
    float2 p = At(position), above = p - float2(0, D.x), to;
    float shade = 0, ring = 0;
    // Nobody sees what is behind it.
    if (Silhouette(p, 0) > 0.997) return 0;
    if (D.y > 0 && IsNear(above, B.w * 2.3))
    {
        // The copy it looks at is a little soft itself. That makes up for the few looks, and for a part of sigma.
        const int Few = 12;
        float sum = 0, level = log2(B.w);
        for (int i = 0; i < Few; i++)
        {
            float u = (i + 0.5) / Few, weight = exp(-2.645 * u);
            sincos(i * 2.39996323, to.y, to.x);
            shade += Silhouette(above + to * (B.w * 2 * sqrt(u)), level) * weight;
            sum += weight;
        }
        shade *= D.y / sum;
    }
    if (B.z > 0 && IsNear(p, B.z + 1))
    {
        // Without a hole inside, and smooth outside
        float outside = Meets(p, B.z + 0.25);
        ring = max(Meets(p, B.z / 3), Meets(p, B.z * 2 / 3));
        if (ring < 1 && outside > 0) ring = max(ring, (outside + Meets(p, B.z - 0.125) + Meets(p, B.z - 0.5)) / 3);
        ring *= C.a;
    }
    return float4(C.rgb * ring, ring + shade * (1 - ring));
}

float2 Erf(float2 x)
{
    float2 s = sign(x), a = abs(x);
    float2 r = 1 + (0.278393 + (0.230389 + 0.078108 * (a * a)) * a) * a;
    r *= r;
    return s - s / (r * r);
}

/// The blurred shadow of a rounded rectangle, exactly along x and summed up along y.
/// A: rounded rectangle.  B: radius, sigma, opacity
float4 Shadow(float4 position : SV_Position) : SV_Target
{
    float2 size = (A.zw - A.xy) * 0.5, p = At(position) - (A.xy + A.zw) * 0.5;
    float radius = B.x, sigma = B.y, value = 0;
    float low = p.y - size.y, high = p.y + size.y;
    float from = clamp(-3 * sigma, low, high), to = clamp(3 * sigma, low, high);
    const int Steps = 12;
    float height = (to - from) / Steps;
    for (int i = 0; i < Steps; i++)
    {
        float y = from + height * (i + 0.5);
        float inset = min(size.y - radius - abs(p.y - y), 0);
        float reach = size.x - radius + sqrt(max(0, radius * radius - inset * inset));
        float2 edges = 0.5 + 0.5 * Erf((p.x + float2(-reach, reach)) * (0.70710678 / sigma));
        value += (edges.y - edges.x) * exp(-y * y / (2 * sigma * sigma)) / (sqrt(2 * Pi) * sigma) * height;
    }
    return float4(0, 0, 0, saturate(value) * B.z);
}

/// Click ripple: a ring over a disc.  A: centre, radius, ring width  B: opacity of the disc and the ring  C: colour
/// E: the rounded rectangle that it does not leave  F: its radius
float4 Ripple(float4 position : SV_Position) : SV_Target
{
    const float Edge = 1.2;
    float d = distance(At(position), A.xy), inner = max(0, A.z - A.w);
    float disc = 1 - saturate((d - max(0, A.z - Edge)) / Edge);
    float hole = 1 - saturate((d - max(0, inner - Edge)) / max(inner - max(0, inner - Edge), 0.01));
    float ring = disc * B.y * (1 - hole);
    float alpha = (ring + disc * B.x * (1 - ring)) * Coverage(RoundedDistance(At(position), E, F.x));
    return float4(C.rgb * alpha, alpha);
}

// The arrow in units of its height, tip at (0, 0).
static const int Corners = 7;
static const float2 Arrow[Corners] =
{
    float2(0.000, 0.000), float2(0.000, 0.795), float2(0.198, 0.618), float2(0.322, 0.905),
    float2(0.452, 0.850), float2(0.330, 0.572), float2(0.585, 0.572)
};

float ArrowDistance(float2 p)
{
    float d = dot(p, p), side = 1;
    for (int i = 0, j = Corners - 1; i < Corners; j = i, i++)
    {
        float2 e = Arrow[j] - Arrow[i], w = p - Arrow[i];
        float2 b = w - e * saturate(dot(w, e) / dot(e, e));
        d = min(d, dot(b, b));
        bool3 crossing = bool3(p.y >= Arrow[i].y, p.y < Arrow[j].y, e.x * w.y > e.y * w.x);
        if (all(crossing) || !any(crossing)) side = -side;
    }
    return side * sqrt(d);
}

/// The cursor: white with a dark outline and a soft shadow.  A: tip, height, opacity
/// E: the rounded rectangle that it does not leave  F: its radius
float4 Cursor(float4 position : SV_Position) : SV_Target
{
    float height = A.z;
    float2 p = At(position) - A.xy;
    float outline = max(1.5, height / 15), sigma = max(1.5, height * 0.09) * 0.5, drop = max(0.75, height * 0.035);
    float fall = ArrowDistance((p - float2(0, drop)) / height) * height;
    float shadow = 0.38 * (0.5 - 0.5 * Erf((fall / (1.41421356 * sigma)).xx).x);
    float d = ArrowDistance(p / height) * height;
    float fill = Coverage(d), stroke = Coverage(abs(d) - outline * 0.5);
    float4 c = float4(0, 0, 0, shadow);
    c = float4(1, 1, 1, 1) * fill + c * (1 - fill);
    c = float4(ToLinear(float3(0.07, 0.07, 0.09)), 1) * stroke + c * (1 - stroke);
    return c * A.w * Coverage(RoundedDistance(At(position), E, F.x));
}

// ---------------------------------------------------------------------------------------------- Backgrounds

float4 Solid(float4 position : SV_Position) : SV_Target
{
    return C;
}

/// A straight gradient.  A: centre, direction  B: half length, number of colours (2 or 3)  C, D, E: colours
float4 Gradient(float4 position : SV_Position) : SV_Target
{
    float t = saturate(dot(At(position) - A.xy, A.zw) / (2 * B.x) + 0.5);
    if (B.y < 2.5) return lerp(C, D, t);
    return t < 0.5 ? lerp(C, D, t * 2) : lerp(D, E, t * 2 - 1);
}

/// A soft blob that stretches with the canvas.  A: centre (fraction of the canvas), radius  B: canvas size  C: colour
float4 Glow(float4 position : SV_Position) : SV_Target
{
    float d = saturate(distance(At(position) / B.xy, A.xy) / A.z);
    float alpha = C.a * (1 - d * d * (3 - 2 * d));
    return float4(C.rgb * alpha, alpha);
}

float Random(float2 cell)
{
    // PCG-like integer hash: the same everywhere and without visible patterns.
    uint2 v = (uint2)(int2)cell;
    v = v * 1664525u + 1013904223u;
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v = v ^ (v >> 16);
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v = v ^ (v >> 16);
    // Three values in one: their mean lies around the middle, like grain, not evenly everywhere.
    return ((v.x & 0xFFFF) + (v.x >> 16) + (v.y & 0xFFFF)) / (3 * 65535.0);
}

/// Film grain laid over the picture First.  A: size of a grain, strength
float4 Grain(float4 position : SV_Position) : SV_Target
{
    float3 c = First.SampleLevel(Linear, position.xy * Canvas.xy, 0).rgb;
    float2 g = position.xy / A.x - 0.5, cell = floor(g), f = g - cell;
    float noise = lerp(lerp(Random(cell), Random(cell + float2(1, 0)), f.x),
                       lerp(Random(cell + float2(0, 1)), Random(cell + float2(1, 1)), f.x), f.y);
    float3 overlay = c <= 0.5 ? 2 * c * noise : 1 - 2 * (1 - c) * (1 - noise);
    return float4(lerp(c, overlay, A.y), 1);
}

// ---------------------------------------------------------------------------------------------- RGB to NV12 (BT.709, limited)

// Both read the stored sRGB values, not linear light.
float Luma(float4 position : SV_Position) : SV_Target
{
    return (16 + 219 * dot(First.Load(int3(position.xy, 0)).rgb, float3(0.2126, 0.7152, 0.0722))) / 255;
}

/// Canvas: 1 / size of the chroma plane.
float2 Chroma(float4 position : SV_Position) : SV_Target
{
    // Between the luma rows, on the even luma columns: two bilinear taps make the weights 1 2 1.
    float2 size = 0.5 * Canvas.xy, luma = float2(position.x * 2 - 0.5, position.y * 2);
    float3 c = 0.5 * (First.SampleLevel(Linear, (luma - float2(0.5, 0)) * size, 0).rgb
                    + First.SampleLevel(Linear, (luma + float2(0.5, 0)) * size, 0).rgb);
    float y = dot(c, float3(0.2126, 0.7152, 0.0722));
    return (128 + 224 * float2((c.b - y) / 1.8556, (c.r - y) / 1.5748)) / 255;
}
