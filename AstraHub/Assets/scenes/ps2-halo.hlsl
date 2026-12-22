// Une orbe : sa lueur bleue et son cœur blanc.
struct Halo { float4 pos : SV_Position; float2 uv : UV; };
struct Deux { float4 image : SV_Target0; float4 fond : SV_Target1; };
Deux main(Halo v)
{
    float2 au = (v.uv - .5) * 6.655 + .5;
    float lueur = Image.Sample(Bord, v.uv).r, coeur = Relief.Sample(Bord, au).r * all(saturate(au) == au);
    float3 bleu = float3(96, 195, 255) / 255 * lueur;
    Deux d;
    d.image = float4(bleu * 60 / 128 + coeur, 1);
    d.fond = float4(bleu + coeur, 1);
    return d;
}
