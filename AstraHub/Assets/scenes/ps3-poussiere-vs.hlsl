// Poussières : petits disques qui naissent sur le ruban (Core/Ps3Stage.cs dit où et quand), s'en écartent, tournent sur eux-mêmes et accrochent la lumière un instant.
cbuffer Naissances : register(b2) { float4 Nes[2400]; }   // lieu, et heure (s, sur 1024)
struct Grain { float4 pos : SV_Position; float2 uv : UV; float3 p : PLACE; nointerpolation float3 n : NORMALE; nointerpolation float2 vie : VIE; };
Grain main(uint id : SV_VertexID)
{
    uint i = id / 6, k = id % 6;
    float2 coin = float2(k == 1 || k == 2 || k == 4, k == 2 || k == 4 || k == 5) * 2 - 1;
    float duree = 5.85 * (1 + .49 * (2 * Hasard(float2(i, 5.3)) - 1)), age = saturate(frac((Eclat.w - Nes[i].w) / 1024) * 1024 / duree), n = floor(Nes[i].w * 8) % 997;
    float4 q = float4(Hasard(float2(i, n)), Hasard(float2(n, i + .5)), Hasard(float2(i + .3, n)), Hasard(float2(i, n + .7)));
    float3 sens = float3(q.z - .5, q.w < .174 ? -.6 : .6, q.x + q.y - 1), axe = normalize(float3(q.x - .5, q.y - .5, q.z - .5) + .001), flotte = sin(Eclat.w * (.3 + .4 * q.xyz) + q.yzw * 6.28);
    float3 p = Nes[i].xyz + sens * (.35 * (1 - exp(-4 * age)) + .25 * q.z) + .11 * flotte;
    float a = q.w * 6.28 + Eclat.w * (.8 + 1.9 * q.z), ca = cos(a), sa = sin(a);
    float3 e1 = normalize(cross(axe, float3(.31, .84, .44))), e2 = cross(axe, e1), droit = e2 * ca + axe * sa;
    float loin = length(p), flou = pow(saturate((6.12 - loin) / 1.32), 2.47);
    Grain o;
    o.p = p;
    o.n = cross(e1, droit);
    o.uv = coin;
    o.pos = Position(p + (e1 * coin.x + droit * coin.y) * .5 * lerp(.0465, .0772, flou));
    float vie = saturate(5 * min(age, 1 - age));
    o.vie = float2(Contraste.z * vie * vie * (3 - 2 * vie) / (1 + 6.24 * flou), flou);
    return o;
}
