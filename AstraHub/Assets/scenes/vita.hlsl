// PS Vita : vagues superposées et bulles de lumière qui montent.
float4 main(float4 pixel : SV_Position) : SV_Target
{
    float t = Etat.x, e = 1 - pow(1 - Etat.y, 3);
    float2 p = pixel.xy * Cadre.xy + Cadre.zw, u = p / float2(1920, 1080);
    float3 c = lerp(float3(.07, .16, .46), float3(.10, .50, .74), u.y + .12 * sin(u.x * 3 + t * .1));
    c = lerp(c, float3(.32, .20, .62), smoothstep(.45, 1.1, u.x) * (1 - u.y) * .75);
    [loop] for (int i = 0; i < 6; i++)
    {
        float k = i, y = 190 + k * 158 + (62 - k * 4) * sin(p.x * (.0021 + k * .00022) + t * (.16 + .035 * k) + k * 1.7) + 28 * sin(p.x * .0051 - t * .2 + k) + (1 - e) * 600, d = p.y - y;
        c += lerp(float3(.38, .72, 1), float3(.45, 1, .90), k / 5) * (smoothstep(0, 2.5, d) * exp(-max(d, 0) / 170) * .135 + exp(-abs(d) / 2.4) * .10);
    }
    [loop] for (int j = 0; j < 14; j++)
    {
        float2 o = float2(1920 * h(float2(j, 1.3)) + 40 * sin(t * .3 + j), 1150 - fmod(t * (14 + 20 * h(float2(j, 5))) + 1200 * h(float2(j, 9)), 1250));
        float R = 16 + 52 * h(float2(j, 2.7)), d = length(p - o), q = d / R;
        c += float3(.85, .97, 1) * smoothstep(R, R - 2, d) * (.035 + .12 * q * q * q * q * q) * e;
    }
    c = Voile(c * smoothstep(0, .45, Etat.y), p) + (h(p + frac(t)) - .5) * .008;
    return float4(saturate(c), 1);
}
