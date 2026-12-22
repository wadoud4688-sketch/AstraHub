// L'horloge du menu de la PlayStation 2, dessinée passe par passe comme la console. Positions calculées par Core/Ps2Stage.cs.
// Unités : « pixel » de l'image en cours ; « console » : 640 x 480 pixels carrés, œil au centre, focale ci-dessous.
cbuffer Scene : register(b1)
{
    float4 Vue;      // pixel -> console : xy * pixel + zw
    float4 Taille;   // largeur et hauteur de l'image, puis leurs inverses
    float4 Onde;     // x : temps de l'ondulation du mur (s), y : ouverture de la scène (0 à 1)
}
cbuffer Prismes : register(b2)
{
    float4 Corps[12 * 6];     // milieu, relief ; axe, coupure ; e1 ; e2 ; teinte sous la coupure ; teinte au-dessus
    float4 Faces[168 * 12];   // 6 bords ; 3 x 2 sommets ; normale et distance du plan ; normale de lumière et code ; lumière
}
cbuffer Traits : register(b3)
{
    float4 Traces[7 * 97];    // pixel, profondeur, âge (0 à 1)
    float4 Halos[7];          // pixel, demi-largeur et demi-hauteur de la lueur
}
cbuffer Depart : register(b4) { uint4 Premier; }   // x : première face ou orbe, y : 1 pour les faces arrière

Texture2D Image : register(t0);
Texture2D Relief : register(t1);
Texture2D Creux : register(t2);
Texture2D Reflet : register(t3);
SamplerState Bord : register(s0);     // lissé, sans répétition
SamplerState Repete : register(s1);   // lissé, répété

static const float2 Focale = float2(512, 518.92), Milieu = float2(320, 240);

float2 Projeter(float3 p) { return Milieu + Focale * p.xy / p.z; }
float4 Position(float2 pixel) { return float4(pixel * Taille.zw * float2(2, -2) + float2(-1, 1), 0, 1); }
float2 Pixel(float2 console) { return (console - Vue.zw) / Vue.xy; }

struct Face { float4 pos : SV_Position; nointerpolation uint rang : RANG; };

struct Point
{
    float3 p, m, q;      // position, normale de lumière, position depuis le milieu du prisme
    uint prisme, genre;  // genre : 0 bout, 1 côté, 2 biseau
    float dans, haut;    // part du pixel couverte ; hauteur le long de l'axe
    float2 relief;
    float3 couleur;      // comme la console : 128 laisse l'image telle quelle
};

Point Lire(Face v)
{
    Point o;
    uint f = v.rang * 12;
    float dans = 1e6;
    [unroll] for (uint i = 0; i < 6; i++) { float3 e = Faces[f + i].xyz; dans = min(dans, dot(e.xy, v.pos.xy) + e.z); }
    o.dans = saturate(dans + .5);
    float4 plan4 = Faces[f + 9], m = Faces[f + 10];
    float3 rayon = float3((v.pos.xy * Vue.xy + Vue.zw - Milieu) / Focale, 1);
    o.p = rayon * (plan4.w / dot(plan4.xyz, rayon));
    o.m = m.xyz;
    uint code = (uint)m.w;
    o.prisme = code & 15;
    o.genre = code >> 4 & 3;
    uint cote = code >> 6;
    float4 milieu = Corps[o.prisme * 6], axe = Corps[o.prisme * 6 + 1], bas = Corps[o.prisme * 6 + 4], haut = Corps[o.prisme * 6 + 5];
    o.q = o.p - milieu.xyz;
    o.haut = dot(o.q, axe.xyz);
    float2 plat = float2(dot(o.q, Corps[o.prisme * 6 + 2].xyz), dot(o.q, Corps[o.prisme * 6 + 3].xyz));
    float a = (cote * 60 + 120) * .01745329, base = milieu.w + .2 * cote;
    if (o.genre == 0) o.relief = plat / 3327 + milieu.w;
    else o.relief = base + float2(.2 * (dot(plat, float2(cos(a), sin(a))) / 1331 + .5), o.genre == 1 ? (o.haut + 8940) / 5119 : 0);
    // Lumière : la même sur les trois couleurs, d'autant plus forte que la face est vue de biais.
    float lumiere = Faces[f + 11].x;
    o.couleur = min(255, lerp(bas.xyz, haut.xyz, saturate((o.haut - axe.w) / max(fwidth(o.haut), 1e-3) + .5)) + lumiere) / 128;
    return o;
}

// Où le verre va chercher ce qu'il laisse voir : k.x le long de la normale, k.y vers l'extérieur, k.z resserrement autour de k.w.
float2 Refraction(Point o, float4 k)
{
    float2 c = Projeter(o.p + k.x * o.m + k.y * o.q), pivot = float2(k.w, 240);
    return Pixel(pivot + (c - pivot) * (1 - k.z)) * Taille.zw;
}
