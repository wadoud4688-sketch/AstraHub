struct Trait { float4 pos : SV_Position; noperspective float cote : COTE; float age : AGE; };
struct Deux { float4 image : SV_Target0; float4 fond : SV_Target1; };
Deux main(Trait v)
{
    float x = saturate(1 - v.age), dans = saturate(.65 / Vue.x + .5 - abs(v.cote));
    Deux d;
    d.image = d.fond = float4(float3(48 * x * x * x * x, 98 * x * x, 128 * x) / 255 * dans, 1);
    return d;
}
