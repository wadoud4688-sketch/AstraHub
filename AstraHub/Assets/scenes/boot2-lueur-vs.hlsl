struct Lueur { float4 pos : SV_Position; float2 uv : UV; nointerpolation float3 couleur : COULEUR; };
static const float2 Coins[6] = { float2(0, 0), float2(1, 0), float2(0, 1), float2(1, 0), float2(0, 1), float2(1, 1) };
Lueur main(uint id : SV_VertexID)
{
    float4 a = Eclats[id / 6 * 2], b = Eclats[id / 6 * 2 + 1];
    float2 uv = Coins[id % 6], c = uv * 2 - 1;
    Lueur o;
    o.pos = Position(a.xy + float2(a.z * c.x - a.w * c.y, .526271 * (a.w * c.x + a.z * c.y)));
    o.uv = uv;
    o.couleur = b.xyz;
    return o;
}
