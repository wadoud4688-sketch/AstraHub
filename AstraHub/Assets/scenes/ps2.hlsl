// PlayStation 2 : l'image de l'horloge et ses reflets (dessinés par Core/Ps2Stage.cs), assombris sous les textes.
Texture2D Image : register(t0);
Texture2D Reflets : register(t1);
float4 main(float4 pixel : SV_Position) : SV_Target
{
    float3 au = float3(pixel.xy + float2(0, Etat.z), 0);
    float2 p = pixel.xy * Cadre.xy + Cadre.zw;
    float3 c = (Image.Load(au).rgb + Reflets.Load(au).rgb) * smoothstep(0, .35, Etat.y);
    return float4(saturate(Voile(saturate(c), p) + (h(p + frac(Etat.x)) - .5) * .006), 1);
}
