struct Tour { float4 pos : SV_Position; float2 uv : UV; noperspective float couleur : COULEUR; float loin : LOIN; };
Texture2D Mur : register(t0);
// Alpha : combien des six nappes de brume passent derrière ce point, plus un (l'image vide vaut un).
float4 main(Tour v) : SV_Target
{
    return float4(saturate(Mur.SampleBias(Repete, v.uv, -.7).rgb * v.couleur / 128), 1 + clamp(ceil((134 - v.loin) / 5), 0, 6));
}
