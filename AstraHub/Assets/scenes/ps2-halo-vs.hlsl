struct Halo { float4 pos : SV_Position; float2 uv : UV; };
Halo main(uint id : SV_VertexID)
{
    float2 coin = float2(id & 1, id >> 1);
    float4 a = Halos[Premier.x];
    Halo o;
    o.pos = Position(a.xy + (coin * 2 - 1) * a.zw);
    o.uv = coin;
    return o;
}
