// Corps presque transparent, et liseré clair là où le ruban est vu par la tranche.
struct Point { float4 pos : SV_Position; float3 l : LUMIERE; };
float4 main(Point o) : SV_Target
{
    float lisere = smoothstep(.029, .0567, o.l.x) * min(1, exp(37.7 * (.0635 - o.l.x)));
    return float4(((Eclat.y * lisere + .249 * Eclat.x) * o.l.y * o.l.z).xxx, 1);
}
