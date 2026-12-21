// PlayStation 3 : rubans de lumière et poussières scintillantes sur un dégradé bleu.
static float t;
float Ruban(float x, float k) { return 610 + 58 * sin(x * .0021 + t * .23 + k) + 34 * sin(x * .0043 - t * .31 + k * 2.1) + 20 * sin(x * .0075 + t * .19 + k * .7); }

float4 main(float4 pixel : SV_Position) : SV_Target
{
    t = Etat.x;
    float e = 1 - pow(1 - Etat.y, 3);
    float2 p = pixel.xy * Cadre.xy + Cadre.zw, u = p / float2(1920, 1080);
    float3 c = lerp(float3(.010, .045, .15), float3(.055, .24, .52), smoothstep(0, 1.05, u.y * .8 + u.x * .25));
    c += float3(.10, .30, .52) * exp(-length((u - float2(.62, .62)) * float2(1.2, 2)) * 2.6) * .55;
    [loop] for (int i = 0; i < 5; i++)
    {
        float k = i * .36, d = p.y - Ruban(p.x, k) - (i - 2) * 20 * sin(p.x * .0016 + t * .13), th = .55 + .45 * sin(p.x * .003 - t * .27 + k * 3);
        c += float3(.62, .84, 1) * (exp(-abs(d) / 1.8) * .34 * th + (d > 0 ? exp(-d / (95 + 40 * th)) * .105 : exp(d / 26) * .06)) * e;
    }
    float pres = exp(-abs(p.y - Ruban(p.x, .7)) / 150);
    [loop] for (int l = 0; l < 2; l++)
    {
        float s = l == 0 ? 54 : 86;
        float2 g = p / s + float2(-t * (.10 + .05 * l), sin(t * .1) * .4), id = floor(g), q = frac(g);
        float r = h(id + l * 71);
        float2 o = float2(h(id + 3.1), h(id + 7.7)) * .7 + .15;
        c += float3(.8, .93, 1) * exp(-dot(q - o, q - o) * s * s / (3 + 5 * r)) * pow(.5 + .5 * sin(t * (1.2 + 2 * r) + r * 40), 3) * step(.52, r) * pres * .95 * e;
    }
    c = Voile(c * smoothstep(0, .5, Etat.y), p) + (h(p + frac(t)) - .5) * .01;
    return float4(saturate(c), 1);
}
