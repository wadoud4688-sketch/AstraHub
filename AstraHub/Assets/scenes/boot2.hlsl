// Démarrage de la PlayStation 2 : l'image dessinée par Core/Ps2BootStage.cs, assombrie à la fin de la plongée.
Texture2D Image : register(t0);
float4 main(float4 pixel : SV_Position) : SV_Target
{
    float2 p = pixel.xy * Cadre.xy + Cadre.zw;
    float3 c = saturate(Image.Load(int3(pixel.xy + float2(0, Etat.z), 0)).rgb) * Etat.w;
    return float4(saturate(c + (h(p + frac(Etat.x)) - .5) * .006 * step(.001, Etat.w)), 1);
}
