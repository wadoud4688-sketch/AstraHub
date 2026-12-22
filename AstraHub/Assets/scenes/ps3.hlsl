// PlayStation 3 : la couleur du mois, la vague et ses poussières (dessinées par Core/Ps3Stage.cs), assombries sous les textes.
#ifdef ALLUMAGE
cbuffer Vague : register(b1) { float4 Inutile[2], Contraste, Points[361], Lampe, Portee, Marche; }
Texture2D Noms : register(t2);
#else
cbuffer Vague : register(b1) { float4 Inutile[2], Contraste; }
#endif
Texture2D Lumiere : register(t0);
Texture2D Couleur : register(t1);
SamplerState Lisse : register(s0);

// Agrandissement doux (courbes, et non droites) : la couleur du mois ne fait que 64 x 32 points.
float3 Douce(float2 u)
{
    float2 t = float2(64, 32), p = u * t - .5, f = frac(p), i = p - f + .5;
    float2 g = 1 - f, a = g * g * g / 6, b = 2.0 / 3 - f * f * (2 - f) / 2, c = 2.0 / 3 - g * g * (2 - g) / 2, d = f * f * f / 6;
    float2 ab = a + b, cd = c + d, s = (i - 1 + b / ab) / t, e = (i + 1 + d / cd) / t;
    return (Couleur.SampleLevel(Lisse, s, 0).rgb * ab.x + Couleur.SampleLevel(Lisse, float2(e.x, s.y), 0).rgb * cd.x) * ab.y
         + (Couleur.SampleLevel(Lisse, float2(s.x, e.y), 0).rgb * ab.x + Couleur.SampleLevel(Lisse, e, 0).rgb * cd.x) * cd.y;
}

// Contraste de la console, réglé selon l'heure.
float3 Ton(float3 c) { c = Contraste.x * max(0, c - .0625); return .806 * c * (1 + Contraste.y * c) / (1 + c); }

float Clair(float3 c) { return dot(pow(saturate(c), 2.2), float3(.2126, .7152, .0722)); }

// Le fond du menu, assombri sous les textes.
float3 Menu(float3 fond, float3 nu, float3 vague, float2 p)
{
    // Les textes blancs restent lisibles les mois clairs : la couleur garde sa teinte, mais pas toute sa clarté, sauf en douceur derrière la boîte.
    float textes = 1 - smoothstep(520, 1700, p.x) * smoothstep(0, 460, p.y) * (1 - smoothstep(520, 1000, p.y));
    float3 c = Voile(saturate(nu), p);
    c *= min(1, pow(abs(lerp(.36, .14, textes) / max(Clair(c), 1e-4)), 1 / 2.2));
    c += Voile(Ton(fond + vague) - nu, p) * (1 - pow(1 - Etat.y, 3)) * lerp(1, .6, textes);
    return c * min(1, pow(abs(lerp(1.2, .3, textes) * lerp(1, .58, smoothstep(920, 1000, p.y)) / max(Clair(c), 1e-4)), 1 / 2.2));
}

#ifdef ALLUMAGE
// Une des trois images du nom de la console, éclairée par la lampe qui passe devant elle : la formule et les réglages de la console.
float Nom(float dessin, float2 lieu)
{
    float loin = length(Lampe.xy - lieu), v = 16 / (dot(lieu, lieu) + 16);
    float lumiere = Lampe.z * .243137 * dessin + .7 * pow(max(2 * v - 1, 1e-4), 40);
    return saturate(lumiere / max(Portee.x + Portee.y * loin + Portee.z * loin * loin, 1e-4)) * dessin;
}
#endif

float4 main(float4 pixel : SV_Position) : SV_Target
{
    float2 au = pixel.xy + float2(0, Etat.z), taille;
    Lumiere.GetDimensions(taille.x, taille.y);
    float2 p = pixel.xy * Cadre.xy + Cadre.zw, u = au / taille;
    float3 lueur = 0;
    [unroll] for (int l = 2; l < 7; l++) lueur += Lumiere.SampleLevel(Lisse, u, l).rgb;
    float3 fond = Douce(u), nu = Ton(fond), vague = Lumiere.Load(int3(au, 0)).rgb + lueur * .01;
#ifdef ALLUMAGE
    // Le fond sort du noir après la vague ; l'image rejoint celle du menu quand le nom s'efface.
    float3 bas = lerp(.0625, fond, Marche.x);
    float3 c = lerp(saturate(nu) * Marche.x + Ton(bas + vague * Marche.y) - Ton(bas), Menu(fond, nu, vague, p), Marche.z);
    float2 lieu = float2(p.x - 960, 540 - p.y) / 270;   // l'image se tient à 4 unités de l'œil
    float3 noms = Noms.SampleLevel(Lisse, (lieu - float2(1.85, 0)) / float2(2.56, -1.28) + .5, 0).rgb;
    c = lerp(saturate(c), 1, Nom(noms.r, lieu) * Marche.w);
    c = lerp(c, 1, Nom(noms.g, lieu) * Portee.w);
    c = lerp(c, 1, Nom(noms.b, lieu) * Lampe.w);
    return float4(saturate(c + (h(p + frac(Etat.x)) - .5) * .008 * saturate(Etat.y * 4)), 1);
#else
    float3 c = Menu(fond, nu, vague, p);
    return float4(saturate(c * smoothstep(0, .35, Etat.y) + (h(p + frac(Etat.x)) - .5) * .008), 1);
#endif
}
