struct Grain { float4 pos : SV_Position; float2 uv : UV; float3 p : PLACE; nointerpolation float3 n : NORMALE; nointerpolation float2 vie : VIE; };
float4 main(Grain g) : SV_Target
{
    float3 lampe = normalize(float3(4.16, 2.63, -7.6) - g.p), oeil = normalize(-g.p);
    float eclair = 74.74 * pow(abs(dot(g.n, normalize(lampe + oeil))), 35.3);
    float3 nacre = .75 + .25 * cos(6.28 * (abs(dot(g.n, oeil)) * 1.4 + float3(0, .33, .67)));   // reflets de nacre
    float3 c = 1 - exp(-.0390458 * (8 * abs(dot(g.n, lampe)) + eclair * nacre));
    float face = 1 - pow(1 - saturate(abs(dot(g.n, oeil))), 1.333);
    return float4(c * face * g.vie.x * (1 - smoothstep(lerp(.7, .1, g.vie.y), 1, length(g.uv))), 1);
}
