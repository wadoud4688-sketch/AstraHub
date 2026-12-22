// Lumière de la nappe selon l'angle de vue : liseré quand elle est vue par la tranche, reflet quand elle est vue à 60 degrés.
struct Point { float4 pos : SV_Position; float2 uv : UV; float3 p : PLACE; };
float4 main(Point o) : SV_Target
{
    float vue = abs(dot(Face(o.uv.x, o.uv.y, Nappe.x), normalize(o.p)));
    float corps = .02 + .25 * pow(saturate(1 - abs(2 * vue - 1)), 1.7) + .74 * exp(-771.6 * (vue - .5) * (vue - .5));
    float lisere = smoothstep(.012, .047, vue) * exp(-38 * max(0, vue - .047));
    return float4((Eclat.x * corps + Eclat.y * lisere).xxx, 1);
}
