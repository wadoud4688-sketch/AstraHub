// Une tour : cinq faces de deux triangles. Le bout éloigné est noir.
struct Tour { float4 pos : SV_Position; float2 uv : UV; noperspective float couleur : COULEUR; float loin : LOIN; };
static const float3 Coins[20] =
{
    float3(1, -1, -1), float3(-1, -1, -1), float3(1, 1, -1), float3(-1, 1, -1),
    float3(1, -1, -1), float3(1, -1, 1), float3(-1, -1, -1), float3(-1, -1, 1),
    float3(1, 1, 1), float3(1, 1, -1), float3(-1, 1, 1), float3(-1, 1, -1),
    float3(1, -1, 1), float3(1, 1, 1), float3(1, -1, -1), float3(1, 1, -1),
    float3(-1, -1, -1), float3(-1, 1, -1), float3(-1, -1, 1), float3(-1, 1, 1)
};
static const float3 Dehors[5] = { float3(0, 0, -1), float3(0, -1, 0), float3(0, 1, 0), float3(1, 0, 0), float3(-1, 0, 0) };
static const uint Ordre[6] = { 0, 1, 2, 1, 2, 3 };
Tour main(uint id : SV_VertexID)
{
    uint tour = id / 30, face = id % 30 / 6, k = Ordre[id % 6];
    float4 a = Boites[tour * 2], b = Boites[tour * 2 + 1];
    float s, c;
    sincos(b.x * 1.5707963 + b.y * Camera.w, s, c);
    float3 coin = Coins[face * 4 + k], n = Dehors[face], l = coin * float3(2, 2, a.w);
    float3 p = a.xyz + float3(c * l.x - s * l.y, s * l.x + c * l.y, l.z);
    n = float3(c * n.x - s * n.y, s * n.x + c * n.y, n.z);
    // Trois lumières et un fond ; la console garde les 8 derniers bits : une face trop claire repart de zéro.
    float lumiere = .4 + max(0, -n.z) + .8 * .70710678 * abs(n.x + n.y);
    float couleur = coin.z > 0 ? 0 : fmod(floor(b.z * (face == 0 ? 1 : .8) * lumiere), 256);
    Tour o;
    o.pos = dot(p - float3(0, 0, Camera.x), n) < 0 ? Projeter(p) : float4(0, 0, 0, 0);   // face tournée de l'autre côté
    o.uv = b.w + float2(k & 1, k >> 1);
    o.couleur = couleur;
    o.loin = p.z;
    return o;
}
