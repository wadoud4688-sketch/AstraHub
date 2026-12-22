// Une face : un polygone de 4 ou 6 sommets, en 4 triangles (les sommets en trop sont confondus).
Face main(uint id : SV_VertexID)
{
    Face o;
    uint coin = id % 3, s = coin == 0 ? 0 : id % 12 / 3 + coin;
    o.rang = Premier.x + id / 12;
    float4 a = Faces[o.rang * 12 + 6 + s / 2];
    o.pos = Position(s & 1 ? a.zw : a.xy);
    return o;
}
