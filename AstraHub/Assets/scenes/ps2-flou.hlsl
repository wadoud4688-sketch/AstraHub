// Le mur n'est jamais net : la console réduit et agrandit l'image cinq fois. Même flou ici, en deux passes (Premier.xy : direction).
float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 uv = pos.xy * Taille.zw, pas = asfloat(Premier.xy) * Taille.zw;   // un écart-type
    float3 c = 0;
    float poids = 0;
    [unroll] for (int i = -6; i <= 6; i++)
    {
        float x = i * .45, p = exp(-x * x / 2);
        c += Image.SampleLevel(Bord, uv + pas * x, 0).rgb * p;
        poids += p;
    }
    return float4(c / poids, 1);
}
