struct Texte { float4 pos : SV_Position; float2 uv : UV; };
static const float2 Coins[6] = { float2(0, 0), float2(1, 0), float2(0, 1), float2(1, 0), float2(0, 1), float2(1, 1) };
Texte main(uint id : SV_VertexID)
{
    float2 c = Coins[id % 6];
    float moitie = id / 6;
    Texte o;
    o.pos = Position(float2(120 + 206 * moitie + 255.5 * c.x, 120 + 17.5 * c.y));
    o.uv = float2(lerp(.5, 256, c.x), lerp(1.5, 31, c.y) + 32 * moitie) / 256;
    return o;
}
