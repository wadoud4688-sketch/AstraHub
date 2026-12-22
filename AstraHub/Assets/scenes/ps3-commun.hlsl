// La vague du menu de la PlayStation 3 : une nappe déformée par la même formule que la console. Valeurs données par Core/Ps3Stage.cs.
// Unités de la console : œil à l'origine, regard vers -z.
cbuffer Vague : register(b1)
{
    float4 Nappe;             // x : temps de la houle, y : hauteur, z : profondeur, w : élargissement (écrans très larges)
    float4 Pose[3];           // rotation et place de la nappe
    float4 Ecran;             // de l'œil à l'image : x et y à l'échelle, puis décalage
    float4 Eclat;             // x : éclat, y : liseré, z : ouverture de la scène (0 à 1), w : temps (s)
}

// Houle qui grandit vers la droite, bosse qui voyage, torsion d'un bord à l'autre ; la droite de la nappe vient vers l'œil.
float3 Onde(float u, float v, float t)
{
    float e = exp(2 * u - 1), droite = .24 * (1 + (e - 1) / (e + 1)), bosse = u - .8333 * (sin(.1 * t) + .2);
    float y = droite * (sin(2 * t) + 3) * sin(7.85 * u - 2.5 * t - 1.25) + .5 * sin(.25 * t) + exp(-50 * bosse * bosse) + .125 * sin(t - 6.28 * v);
    float4 p = float4(18.17 * u, Nappe.y * (y - .47), Nappe.z * (v + (1.3 * u + .2) * u - .15), 1);
    return float3(dot(Pose[0], p) * Nappe.w, dot(Pose[1], p), dot(Pose[2], p));
}
// Direction perpendiculaire à la nappe (dérivées exactes de la formule).
float3 Face(float u, float v, float t)
{
    float g = tanh(u - .5), bosse = u - .8333 * (sin(.1 * t) + .2), vague = 7.85 * u - 2.5 * t - 1.25, force = .24 * (sin(2 * t) + 3);
    float du = force * ((1 - g * g) * sin(vague) + (1 + g) * 7.85 * cos(vague)) - 100 * bosse * exp(-50 * bosse * bosse), dv = -.785 * cos(t - 6.28 * v);
    float3 a = float3(18.17, Nappe.y * du, Nappe.z * (2.6 * u + .2)), b = float3(0, Nappe.y * dv, Nappe.z), n = cross(a, b);
    n.x /= Nappe.w;
    return normalize(float3(dot(Pose[0].xyz, n), dot(Pose[1].xyz, n), dot(Pose[2].xyz, n)));
}
float4 Position(float3 p) { return float4(p.x * Ecran.x - p.z * Ecran.z, p.y * Ecran.y - p.z * Ecran.w, -p.z * .5, -p.z); }
float Hasard(float2 p) { p = frac(p * float2(.1031, .1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }
