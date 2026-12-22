// Le cadre d'une face de dé ; ses bords et ses deux triangles sont calculés par pixel.
struct Face { float4 pos : SV_Position; nointerpolation uint rang : RANG; };
Face main(uint id : SV_VertexID)
{
    Face o;
    o.rang = (Premier.x + id / 6) * 13;
    float4 cadre = Faces[o.rang + 12];
    uint k = id % 6;
    float2 pixel = float2(k == 1 || k == 3 || k == 5 ? cadre.z : cadre.x, k == 2 || k == 4 || k == 5 ? cadre.w : cadre.y);
    o.pos = float4(pixel * Taille.zw * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}
