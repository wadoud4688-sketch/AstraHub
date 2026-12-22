// La vague du menu de la PlayStation 3 : un ruban lissé entre 19 fils de 19 points (Core/Ps3Stage.cs), éclairé par la même formule que la console.
// Unités de la console : œil à l'origine, regard vers -z.
cbuffer Vague : register(b1)
{
    float4 Ecran;             // de l'œil à l'image : x et y à l'échelle, puis décalage
    float4 Eclat;             // x : éclat, y : liseré, z : force d'ensemble, w : temps (s)
    float4 Contraste;         // x : exposition, y : blanc (inverse du carré), pour la passe finale ; z : présence des poussières
    float4 Points[361];       // fils bout à bout, vus de l'œil
}

float4 Poids(float t) { float g = 1 - t; return float4(g * g * g, (3 * t - 6) * t * t + 4, ((3 - 3 * t) * t + 3) * t + 1, t * t * t) / 6; }
float4 Pentes(float t) { float g = 1 - t; return float4(-g * g, (3 * t - 4) * t, (2 - 3 * t) * t + 1, t * t) / 2; }
// Point du ruban (case, puis place dans la case), et ses deux pentes.
float3 Ruban(uint2 i, float2 t, out float3 a, out float3 b)
{
    float4 u = Poids(t.x), v = Poids(t.y), du = Pentes(t.x), dv = Pentes(t.y);
    float3 p = a = b = 0;
    [unroll] for (uint r = 0; r < 4; r++)
        [unroll] for (uint n = 0; n < 4; n++)
        {
            float3 q = Points[(i.x + r) * 19 + i.y + n].xyz;
            p += u[r] * v[n] * q; a += du[r] * v[n] * q; b += u[r] * dv[n] * q;
        }
    return p;
}
float4 Position(float3 p) { return float4(p.x * Ecran.x - p.z * Ecran.z, p.y * Ecran.y - p.z * Ecran.w, -p.z * .5, -p.z); }
float Hasard(float2 p) { p = frac(p * float2(.1031, .1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }
