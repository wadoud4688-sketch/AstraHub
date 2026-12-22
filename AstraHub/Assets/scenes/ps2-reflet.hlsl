// Reflets des faces avant : le décor que renverrait un miroir, moins le relief de la matière, puis son inverse.
float4 main(Face v) : SV_Target
{
    Point o = Lire(v);
    float3 vue = normalize(o.p), r = vue - 2 * dot(vue, o.m) * o.m;
    float miroir = Reflet.Sample(Repete, float2(.5, .25) * (1 + r.xy)).r * 60 / 128;
    float somme = saturate(miroir - Creux.Sample(Repete, o.relief).r * 40 / 128) + saturate(miroir - Relief.Sample(Repete, o.relief).r * 40 / 128);
    return float4(somme.xxx * 30 / 128, o.dans);
}
