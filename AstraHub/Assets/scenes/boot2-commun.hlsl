// Le démarrage de la PlayStation 2, dessiné passe par passe comme la console. Positions calculées par Core/Ps2BootStage.cs.
// « console » : son image de 640 x 256 pixels, œil au centre. Une couleur de 128 laisse une texture telle quelle.
cbuffer Scene : register(b1)
{
    float4 Vue;      // pixel -> console : xy * pixel + zw
    float4 Taille;   // largeur et hauteur de l'image, puis leurs inverses
    float4 Camera;   // profondeur, sinus et cosinus de son inclinaison, balancement des tours inachevées
    float4 Forces;   // texte, clarté finale, brume, part gardée de l'image d'avant
    float4 Instant;  // numéro de l'image de la console ; racine du nombre d'images depuis le dessin d'avant
}
cbuffer Tours : register(b2) { float4 Boites[126 * 2]; }   // milieu, demi-longueur ; quart de tour, sens du balancement, lumière, décalage du motif
cbuffer Des : register(b3) { float4 Faces[30 * 13]; }      // 4 x (pixel, 1 / profondeur, tranche) ; 4 x (image déformée, reflet) ; 4 bords ; cadre
cbuffer Lueurs : register(b4) { float4 Eclats[32 * 2]; float4 Traces[4 * 65]; }
cbuffer Depart : register(b5) { uint4 Premier; }

SamplerState Bord : register(s0);     // lissé, sans répétition
SamplerState Repete : register(s1);   // lissé, répété

float4 Position(float2 console, float w = 1)
{
    float2 pixel = (console - Vue.zw) / Vue.xy;
    return float4((pixel * Taille.zw * float2(2, -2) + float2(-1, 1)) * w, .5 * w, w);
}
float3 Voir(float3 p) { return float3(Camera.z * p.x - Camera.y * p.y, Camera.y * p.x + Camera.z * p.y, p.z - Camera.x); }
// Point du monde -> image, avec sa profondeur : la perspective reste juste même quand la caméra traverse une tour.
float4 Projeter(float3 p)
{
    float3 v = Voir(p);
    float2 centre = (float2(320, 128) - Vue.zw) / Vue.xy, ech = float2(1024, 1024 * .526271) / Vue.xy;
    return float4((centre * v.z + ech * v.xy) * Taille.zw * float2(2, -2) + float2(-1, 1) * v.z, .5 * v.z, v.z);
}
