sampler2D Screen : register(s0);
float Time   : register(c0);
float Aspect : register(c1);
float Suck   : register(c2); // how far the wallpaper has been pulled in
float Hole   : register(c3); // radius of the black hole
float Glow   : register(c4);
float Flash  : register(c5);
float Twist  : register(c6);
float Light  : register(c7);

float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

float Noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
}

float3 Space(float2 p)
{
    float2 g = p * 45;
    float h = Hash(floor(g));
    float star = step(0.97, h) * smoothstep(0.16, 0.0, length(frac(g) - 0.5));
    return float3(0.004, 0.005, 0.014) + star * float3(0.75, 0.82, 1.0);
}

// The wallpaper: bent by gravity around the hole, and pulled in at the very end.
float4 Background(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Aspect, 1);
    float r = max(length(p), 0.0001);
    float angle = atan2(p.y, p.x);
    float bent = max(r - Hole * Hole * 1.3 / r, 0);

    float3 picture = 0;
    float inside = 0;
    for (int i = 0; i < 8; i++)
    {
        float back = 1 - i * 0.012;
        float s = Suck * back;
        float r0 = sqrt(bent * bent + s * s);
        float a0 = angle + Twist * back * exp(-r * 2.4);
        float2 q;
        sincos(a0, q.y, q.x);
        float2 at = q * r0 / float2(Aspect, 1);
        float hit = step(max(abs(at.x), abs(at.y)), 0.5);
        picture += tex2Dlod(Screen, float4(at + 0.5, 0, 0)).rgb * hit;
        inside += hit;
    }
    picture /= 8;
    inside /= 8;

    float x = r / max(Hole, 0.0001);
    float3 color = picture + Space(p * (1 + 1 / (x * x + 0.2))) * (1 - inside);
    float near = Glow * exp(-(x - 1) * 0.9);
    color *= lerp(float3(1, 1, 1), float3(0.55, 0.28, 0.14), saturate(near));
    return float4(saturate(color * Light), 1);
}

// The hole, its ring and its disc, drawn over the flying objects. Low alpha means added light.
float4 Overlay(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * float2(Aspect, 1);
    float r = max(length(p), 0.0001);
    float hole = max(Hole, 0.0001);
    float x = r / hole;

    float2 d = float2(p.x * 0.94 + p.y * 0.34, p.y * 0.94 - p.x * 0.34);
    d.y *= 3.8;
    float xd = length(d) / hole;
    float turn = atan2(d.y, d.x) - Time * 7 / (xd + 0.6);
    float2 around;
    sincos(turn, around.y, around.x);
    float streaks = Noise(around * 3.5 + xd * 3) * 0.65 + Noise(around * 9 + xd * 8) * 0.35;
    float band = smoothstep(1.35, 1.8, xd) * (1 - smoothstep(2.2, 4.8, xd));
    float side = 0.65 + 0.35 * d.x / (length(d) + 0.0001);
    float3 gas = lerp(float3(1.0, 0.36, 0.08), float3(1.0, 0.92, 0.78), saturate((3.2 - xd) * 0.55));
    float strength = band * (0.35 + 1.5 * streaks) * side * Glow;
    gas *= strength * 1.5;

    float3 color = float3(1.0, 0.42, 0.12) * Glow * exp(-(x - 1) * 0.9) * 0.35;
    color += gas * step(d.y, 0);
    float outside = smoothstep(0.96, 1.04, x);
    color *= outside;
    float ring = (x - 1.1) / 0.075;
    color += float3(1.0, 0.86, 0.66) * exp(-ring * ring) * Glow * 1.2;
    color += gas * step(0, d.y);
    color += float3(0.85, 0.92, 1.0) * Flash * (exp(-r * 5) * 1.6 + exp(-abs(p.y) * 90) * exp(-abs(p.x) * 2.5));

    float solid = max(1 - outside, saturate(strength) * 0.55) * step(0.0005, Hole);
    return float4(saturate(color * Light), saturate(solid));
}
