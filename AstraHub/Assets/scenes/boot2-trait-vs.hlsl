// Traînée d'une lueur : une ligne large d'un pixel de la console (plus haut que large), adoucie.
struct Trait { float4 pos : SV_Position; noperspective float2 cote : COTE; float3 couleur : COULEUR; };
static const float3 Teintes[4] = { float3(16, 64, 0), float3(64, 16, 32), float3(64, 0, 0), float3(32, 16, 64) };
Trait main(uint id : SV_VertexID)
{
    uint i = id / 2, debut = Premier.x * 65;
    float4 a = Traces[debut + i];
    float2 sens = (Traces[debut + min(i + 1, 64)].xy - Traces[debut + max(i, 1) - 1].xy) / Vue.xy;
    sens = length(sens) > 1e-3 ? normalize(sens) : float2(1, 0);
    float2 n = float2(-sens.y, sens.x);
    float large = .5 * length(n / Vue.xy), cote = id & 1 ? 1 : -1;
    Trait o;
    o.pos = Position(a.xy + n * cote * (large + .5) * Vue.xy);
    o.cote = float2(cote * (large + .5), large);
    o.couleur = Teintes[Premier.x] / 255 * a.z;
    return o;
}
