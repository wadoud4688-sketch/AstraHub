// Six nappes de brume : une grille de 16 x 16 cases face à la caméra, éclairée autour d'un point.
struct Brume { float4 pos : SV_Position; float2 uv : UV; noperspective float3 couleur : COULEUR; nointerpolation uint nappe : NAPPE; };
static const uint2 Ordre[6] = { uint2(0, 0), uint2(1, 0), uint2(0, 1), uint2(1, 0), uint2(0, 1), uint2(1, 1) };
Brume main(uint id : SV_VertexID, uint nappe : SV_InstanceID)
{
    uint2 ij = uint2(id / 6 % 16, id / 96) + Ordre[id % 6];
    float2 xy = ij * 6.0 - 48;
    float v = clamp((72.125 - 4 * length(xy - float2(-8.1, -3))) * 96 / 72.125, 0, 127);
    Brume o;
    o.pos = Projeter(float3(xy + float2(2, 0), 134 - 5.0 * nappe));
    o.uv = ij * .5 - float2(frac(Instant.x * (14.0 - nappe) * .0001 * (nappe + 1) * .5), 0);
    o.couleur = floor(float3(v / 4, 2 * v / 5, v));
    o.nappe = nappe;
    return o;
}
