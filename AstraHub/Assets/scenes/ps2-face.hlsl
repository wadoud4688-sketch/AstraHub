// Faces avant d'un prisme : ses faces arrière vues à travers. Dans l'image affichée, et sans teinte dans celle que verront les prismes plus proches.
struct Deux { float4 image : SV_Target0; float4 fond : SV_Target1; };

Deux main(Face v)
{
    Point o = Lire(v);
    float4 k = o.genre == 0 ? float4(-916, -.0248, .0161, 262) : float4(-989, -.0237, .0145, 248);
    float3 c = Image.SampleLevel(Bord, Refraction(o, k), 0).rgb;
    Deux d;
    d.image = float4(saturate(c * o.couleur), o.dans);
    d.fond = float4(saturate(c * 255 / 128), o.dans);
    return d;
}
