// Traînée d'une orbe : une bande de deux sommets par point.
struct Trait { float4 pos : SV_Position; noperspective float cote : COTE; float age : AGE; };
Trait main(uint id : SV_VertexID)
{
    uint i = id / 2, debut = Premier.x * 97;
    float4 a = Traces[debut + i];
    float2 sens = Traces[debut + min(i + 1, 96)].xy - Traces[debut + max(i, 1) - 1].xy;
    sens = length(sens) > 1e-3 ? normalize(sens) : float2(1, 0);
    float large = .65 / Vue.x + .5, cote = id & 1 ? 1 : -1;   // demi-largeur, plus un demi-pixel de lissage
    Trait o;
    o.pos = Position(a.xy + float2(-sens.y, sens.x) * cote * large);
    o.cote = cote * large;
    o.age = a.w;
    return o;
}
