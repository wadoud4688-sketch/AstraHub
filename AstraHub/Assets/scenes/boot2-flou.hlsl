Texture2D Image : register(t0);
float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 uv = pos.xy * Taille.zw, pas = asfloat(Premier.xy) * Taille.zw;   // un écart-type
    float3 c = 0;
    float poids = 0;
    [unroll] for (int i = -5; i <= 5; i++)
    {
        float x = i * .5, p = exp(-x * x / 2);
        c += Image.SampleLevel(Bord, uv + pas * x, 0).rgb * p;
        poids += p;
    }
    return float4(c / poids, 1);
}
