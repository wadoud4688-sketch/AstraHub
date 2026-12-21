// PlayStation 2 : brume bleue et noire, et l'horloge de la console (positions calculées par Core/Ps2Clock.cs).
static const float2 Centre = float2(1476, 417);
float4 Tiges[24] : register(c2);    // par prisme, du plus loin au plus près : bout intérieur, bout extérieur ; demi-largeur, allumé, reste de l'heure, rang
float4 Orbes[56] : register(c26);   // par sphère, 8 points de la tête à la queue : position, échelle
float4 Zones[7] : register(c82);    // par sphère : cercle qui contient sa traînée et sa lueur

float4 main(float4 pixel : SV_Position) : SV_Target
{
    float t = Etat.x, boot = Etat.y, e = 1 - pow(1 - boot, 3);
    float2 p = pixel.xy * Cadre.xy + Cadre.zw;
    float r = length((p - Centre) / float2(1000, 640));
    float f = fbm(p * .0021 + float2(t * .035, -t * .02)), g = fbm(p * .0045 - float2(t * .05, t * .012) + f * 2);
    float3 c = float3(.002, .006, .022) + float3(.012, .075, .36) * exp(-r * 1.75) * (.35 + 1.25 * f)
             + float3(.02, .10, .42) * g * g * g * exp(-r * 1.2) * 1.35
             + float3(.05, .24, .85) * exp(-r * r * 9) * .42 * e
             + float3(.03, .15, .60) * smoothstep(.42, .86, g * .55 + f * .6) * exp(-r * 1.05) * .95;
    [loop] for (int i = 0; i < 12; i++)
    {
        float4 ab = Tiges[i * 2], etat = Tiges[i * 2 + 1];
        float2 axe = ab.zw - ab.xy, q = p - ab.xy;
        float L = max(length(axe), 1), w = etat.x, allume = etat.y; axe /= L;
        float x = dot(q, axe), y = dot(q, float2(-axe.y, axe.x));
        float o = max(max(-x, x - L), abs(y) - w);
        [branch] if (o > 170) continue;   // trop loin pour éclairer ce pixel
        float haut = max(smoothstep(20, 150, p.y), allume * .85);   // les prismes s'effacent derrière l'en-tête, sauf l'heure
        c += lerp(float3(.03, .13, .45) * .34, float3(.02, .42, .52) * .62, allume) * exp(-max(o, 0) / 26) * e * haut;
        float dedans = smoothstep(1.2, -1.2, o) * haut;
        float arete = sin(t * .6 + etat.w * 1.9) * .62 * w, face = smoothstep(-1.5, 1.5, y - arete);
        float bord = smoothstep(5, 0, abs(o)) * .9 + smoothstep(3, 0, abs(y - arete)) * .6;
        float k = saturate(x / L), li = .16 + .34 * face + .38 * k * k;
        float eclat = pow(.5 + .5 * sin(x * .02 - t * 1.1 + etat.w), 10) * .5;
        // Prisme de l'heure : le liquide clair, côté centre, est ce qui reste de l'heure.
        float plein = smoothstep(2, -2, x - L * etat.z);
        float3 liquide = lerp(float3(.01, .42, .58), float3(.50, 1, .84), plein) * (.62 + .38 * face);
        float3 verre = lerp(lerp(float3(.04, .15, .50), float3(.50, .76, 1), li), liquide * 1.25, allume)
                     + float3(.8, .92, 1) * (bord * .55 + eclat * (1 - .6 * allume) + smoothstep(4, 0, abs(y + w * .55)) * .28);
        c = lerp(c, c * .35 + verre * .62, dedans * (.8 + .15 * allume) * e);
    }
    [loop] for (int j = 0; j < 7; j++)
    {
        [branch] if (length(p - Zones[j].xy) > Zones[j].z) continue;
        float3 tete = Orbes[j * 8].xyz;
        float z = length(p - tete.xy) / tete.z, trace = 0;
        [loop] for (int s = 0; s < 7; s++)
        {
            float3 A = Orbes[j * 8 + s].xyz, B = Orbes[j * 8 + s + 1].xyz;
            float2 ab2 = B.xy - A.xy, v = p - A.xy;
            float u = saturate(dot(v, ab2) / max(dot(ab2, ab2), .01)), reste = 1 - (s + u) / 7;
            float d = length(v - ab2 * u) / lerp(A.z, B.z, u);
            trace = max(trace, exp(-d * d / (34 * reste + 5)) * reste * reste);
        }
        c += (float3(.86, .95, 1) * exp(-z * z / 80) * 1.35 + float3(.42, .68, 1) * exp(-z / 32) * .34 + float3(.36, .62, 1) * trace * .62) * e;
    }
    c = Voile(c * smoothstep(0, .35, boot), p) + (h(p + frac(t)) - .5) * .012;
    return float4(saturate(c), 1);
}
