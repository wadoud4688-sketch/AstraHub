// Le mur : un tunnel de 16 bandes et 29 anneaux qui ondule lentement, refermé au fond.
static const float Gris[30] = { 1.09, 1, .907, .813, .713, .62, .527, .473, .427, .333, .287, .233, .187, .187, .14, .093, .093, .047, .047, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
struct Mur { float4 pos : SV_Position; float2 uv : UV; noperspective float3 couleur : COULEUR; };

Mur main(uint id : SV_VertexID)
{
    static const uint2 Coins[6] = { uint2(0, 0), uint2(1, 0), uint2(0, 1), uint2(0, 1), uint2(1, 0), uint2(1, 1) };
    uint2 c = Coins[id % 6] + uint2(id / 6 % 16, id / 96);
    float i = (float)c.y - 1, a = (90.26 - 22.5 * c.x) * .01745329, r = c.y == 29 ? 0 : 3.0717 + .1536 * sin(.4909 * i + .4794 * Onde.x + 3.964);
    float3 axe = normalize(float3(-.1462, .0291, 1)), e1 = normalize(cross(float3(0, 1, 0), axe)), e2 = cross(axe, e1);
    float3 p = float3(-.3111, .0606, 2.146) + axe * (.639968 * i - .842047) + r * (cos(a) * e1 + sin(a) * e2);
    Mur o;
    o.pos = Position(Pixel(Projeter(p))) * p.z;
    o.pos.z = 0;
    o.uv = float2(.375 * c.x, .1875 * i + 1.7868 + frac(.06 * Onde.x));
    o.couleur = (60 + float3(150, 170, 170) * Gris[c.y] - 10 * (1 - cos(c.x * .3926991))) / 128;
    return o;
}
