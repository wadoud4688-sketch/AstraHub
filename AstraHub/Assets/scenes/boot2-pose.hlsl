// Les tours et ce qui reste des images d'avant, que la console garde à demi-largeur : la traînée s'étale un peu de côté.
// Chaque passe de la console arrondit vers le bas : au total, la traînée perd trois à quatre niveaux sur 255.
Texture2D Tours_ : register(t0);
Texture2D Avant : register(t1);
struct Deux { float4 image : SV_Target0; float4 trace : SV_Target1; };
Deux main(float4 pos : SV_Position)
{
    float2 uv = pos.xy * Taille.zw, pas = float2(.95 / Vue.x * Instant.y * Taille.z, 0);
    float3 reste = (Avant.SampleLevel(Bord, uv - pas, 0).rgb + Avant.SampleLevel(Bord, uv + pas, 0).rgb) / 2;
    Deux d;
    d.image = d.trace = float4(lerp(max(0, Tours_.Load(int3(pos.xy, 0)).rgb - 3.6 / 255), reste, Forces.w), 1);
    return d;
}
