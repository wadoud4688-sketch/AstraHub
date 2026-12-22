// Fonds animés des menus de console, dessinés par AstraHub. Les scènes PS2 et PS3 utilisent les couleurs et textures
// du BIOS et du firmware de l'utilisateur s'il en a ; aucun fichier de console n'est fourni.
// Compilés en pixel shader 4.0 par compiler.py, avec le compilateur livré avec Windows (d3dcompiler_47.dll).
// Coordonnées : « p » est toujours en pixels de la scène 1920 x 1080, dans les deux fenêtres (Core/SceneWindow.cs).
float4 Etat : register(c0);   // x : temps (s), y : arrivée dans le menu (0 à 1), z : première ligne de cette fenêtre, w : clarté (fin d'un démarrage)
float4 Cadre : register(c1);  // passage de la fenêtre à la scène : p = pixel * xy + zw

float h(float2 p) { p = frac(p * float2(.1031, .1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }
float n(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(h(i), h(i + float2(1, 0)), f.x), lerp(h(i + float2(0, 1)), h(i + float2(1, 1)), f.x), f.y);
}
float fbm(float2 p)
{
    float a = .5, s = 0;
    [loop] for (int i = 0; i < 4; i++) { s += a * n(p); p = p * 2.03 + 17; a *= .5; }
    return s;
}
// Assombri à gauche (textes), en haut (onglets) et en bas (aide des boutons), comme le mode canapé habituel.
float3 Voile(float3 c, float2 p)
{
    float2 u = saturate(p / float2(1920, 1080));
    float side = u.x < .5 ? lerp(.5, .12, u.x * 2) : lerp(.12, 0, saturate((u.x - .5) * 5));
    float down = u.y < .22 ? lerp(.28, 0, u.y / .22) : lerp(0, .45, saturate((u.y - .72) / .28));
    return c * (1 - side) * (1 - down);
}
