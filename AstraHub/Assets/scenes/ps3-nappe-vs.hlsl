struct Point { float4 pos : SV_Position; float2 uv : UV; float3 p : PLACE; };
Point main(uint id : SV_VertexID)
{
    static const uint Colonnes = 320, Rangees = 32;
    uint c = id / 6, k = id % 6;
    float2 coin = float2(k == 1 || k == 2 || k == 4, k == 2 || k == 4 || k == 5);
    Point o;
    o.uv = (float2(c % Colonnes, c / Colonnes) + coin) / float2(Colonnes, Rangees);
    o.p = Onde(o.uv.x, o.uv.y, Nappe.x);
    o.pos = Position(o.p);
    return o;
}
