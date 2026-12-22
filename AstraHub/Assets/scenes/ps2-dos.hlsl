// Faces arrière d'un prisme : la scène vue à travers le verre, avec le relief de sa matière.
float4 main(Face v) : SV_Target
{
    Point o = Lire(v);
    float4 k = o.genre == 0 ? float4(-789, -.0395, .0317, 285) : float4(-1002.5, -.0255, .0373, 289);
    float3 c = saturate(Image.SampleLevel(Bord, Refraction(o, k), 0).rgb * o.couleur);
    c = saturate(c - Relief.Sample(Repete, o.relief).r / 16) + Relief.Sample(Repete, o.relief - .008).r / 16;
    return float4(c, o.dans);
}
