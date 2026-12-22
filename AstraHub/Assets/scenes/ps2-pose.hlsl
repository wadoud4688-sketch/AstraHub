// Le mur flou devient l'image affichée (teintée de violet) et les deux images que le verre va déformer.
struct Trois { float4 image : SV_Target0; float4 fond : SV_Target1; float4 travail : SV_Target2; };
Trois main(float4 pos : SV_Position)
{
    float4 c = float4(Image.SampleLevel(Bord, pos.xy * Taille.zw, 0).rgb, 1);
    Trois o;
    o.image = c * float4(float3(55, 40, 60) / 128, 1);
    o.fond = o.travail = c;
    return o;
}
