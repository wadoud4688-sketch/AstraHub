// PlayStation 2 : brume bleue et noire, anneau de prismes de verre autour de la boîte, sphères lumineuses en orbite.
static const float2 Centre = float2(1476, 417);
static float2 cs1, cs2;   // cosinus et sinus des deux inclinaisons, calculés une fois par pixel
float3 Tourne(float3 p)
{
    p = float3(p.x * cs1.x + p.z * cs1.y, p.y, -p.x * cs1.y + p.z * cs1.x);
    return float3(p.x, p.y * cs2.x - p.z * cs2.y, p.y * cs2.y + p.z * cs2.x);
}
float3 Projette(float3 p) { float k = 1500 / (1500 + p.z); return float3(Centre + p.xy * k, k); }

float4 main(float4 pixel : SV_Position) : SV_Target
{
    float t = Etat.x, boot = Etat.y, e = 1 - pow(1 - boot, 3);
    float2 p = pixel.xy * Cadre.xy + Cadre.zw;
    float a1 = .42 * sin(t * .21), a2 = .30 + .22 * sin(t * .17 + 1);
    cs1 = float2(cos(a1), sin(a1)); cs2 = float2(cos(a2), sin(a2));
    float r = length((p - Centre) / float2(1000, 640));
    float f = fbm(p * .0021 + float2(t * .035, -t * .02)), g = fbm(p * .0045 - float2(t * .05, t * .012) + f * 2);
    float3 c = float3(.002, .006, .022) + float3(.012, .075, .36) * exp(-r * 1.75) * (.35 + 1.25 * f)
             + float3(.02, .10, .42) * g * g * g * exp(-r * 1.2) * 1.35
             + float3(.05, .24, .85) * exp(-r * r * 9) * .42 * e
             + float3(.03, .15, .60) * smoothstep(.42, .86, g * .55 + f * .6) * exp(-r * 1.05) * .95;
    float haut = smoothstep(30, 230, p.y);   // les prismes s'effacent derrière l'heure
    float loin = 1500 + (1 - 1500) * e;
    [loop] for (int i = 0; i < 12; i++)
    {
        float a = i * .5235988 + t * .16 + (1 - e) * 3, sa, ca;
        sincos(a, sa, ca);
        float3 d3 = float3(ca, sa, 0), A = Projette(Tourne(d3 * (358 + loin * .6))), B = Projette(Tourne(d3 * (522 + loin)));
        float2 ab = B.xy - A.xy; float L = length(ab); float2 dir = ab / L, q = p - A.xy;
        float x = dot(q, dir), y = dot(q, float2(-dir.y, dir.x)), w = 25 * lerp(A.z, B.z, .5);
        float o = max(max(-x, x - L), abs(y) - w);
        [branch] if (o > 170) continue;   // trop loin pour éclairer ce pixel
        c += float3(.03, .13, .45) * exp(-max(o, 0) / 26) * .34 * e * haut;
        float dedans = smoothstep(1.2, -1.2, o) * haut;
        float arete = sin(t * .6 + i * 1.9) * .62 * w, face = smoothstep(-1.5, 1.5, y - arete);
        float bord = smoothstep(5, 0, abs(o)) * .9 + smoothstep(3, 0, abs(y - arete)) * .6;
        float k = saturate(x / L), li = .16 + .34 * face + .38 * k * k;
        float eclat = pow(.5 + .5 * sin(x * .02 - t * 1.1 + i), 10) * .5;
        float3 verre = lerp(float3(.04, .15, .50), float3(.50, .76, 1), li)
                     + float3(.8, .92, 1) * (bord * .55 + eclat + smoothstep(4, 0, abs(y + w * .55)) * .28);
        c = lerp(c, c * .35 + verre * .62, dedans * .8 * e);
    }
    [loop] for (int j = 0; j < 7; j++)
    {
        float3 col = j == 0 ? float3(1, .42, .36) : j == 1 ? float3(.45, 1, .6) : j == 2 ? float3(1, .86, .42) : float3(.52, .76, 1);
        // Milieu de la traînée : loin d'elle, rien à calculer (84 sphères par pixel sinon).
        float m = t * (.62 + .05 * j) - 5.5 * .028 + j * .8976;
        float3 M = Projette(Tourne(float3(cos(m) * (300 + 16 * j), sin(m + j) * (250 + 20 * j), sin(m + j * 1.7) * 330) * (4 - 3 * e)));
        [branch] if (length(p - M.xy) > (240 + 70 * (4 - 3 * e)) * M.z) continue;
        [loop] for (int k2 = 0; k2 < 12; k2++)
        {
            float s = t * (.62 + .05 * j) - k2 * .028 + j * .8976;
            float3 b = float3(cos(s) * (300 + 16 * j), sin(s + j) * (250 + 20 * j), sin(s + j * 1.7) * 330);
            float3 P = Projette(Tourne(b * (4 - 3 * e)));
            float z = length(p - P.xy) / P.z, w2 = 1 - k2 / 12.0;
            c += col * (k2 == 0 ? exp(-z * z / 70) * 1.25 + exp(-z / 34) * .30 : exp(-z * z / (46 * w2 + 8)) * .24 * w2 * w2) * e;
        }
    }
    c = Voile(c * smoothstep(0, .35, boot), p) + (h(p + frac(t)) - .5) * .012;
    return float4(saturate(c), 1);
}
