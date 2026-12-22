// La lumière est calculée à chaque point du ruban, dans l'espace de l'image comme sur la console : plus il est vu de face et de près, plus il éclaire.
struct Point { float4 pos : SV_Position; float3 l : LUMIERE; };
Point main(uint id : SV_VertexID, uint ligne : SV_InstanceID)
{
    static const float3 Vue = float3(.776356, 1.380188, -1);   // champ de 71,8 degrés en 16:9
    uint2 k = uint2(ligne + (id & 1), id / 2);
    float3 a, b, p = Ruban(k / 8, float2(k % 8) * (16.0 / 127), a, b);
    float3 image = p * Vue - float3(0, 0, .2), n = cross(a * Vue, b * Vue), vers = normalize(image);
    float face = abs(dot(vers, n)), i = Eclat.z * face / length(image);
    float2 bord = min(1, min(k, 127 - k) * (10.0 / 127));
    Point o;
    o.pos = Position(p);
    o.l = float3(face / max(length(n), 1e-6) * i, i, bord.x * bord.y);
    return o;
}
