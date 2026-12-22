// Verre d'un dé : l'image de derrière, déformée et teintée, puis un reflet masqué par deux reliefs décalés en sens contraire.
struct Face { float4 pos : SV_Position; nointerpolation uint rang : RANG; };
Texture2D Image : register(t0);
Texture2D Reflet : register(t1);
Texture2D Relief : register(t2);
float Croix(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }
float4 main(Face v) : SV_Target
{
    uint f = v.rang;
    float2 p = v.pos.xy;
    float dans = 1e6;
    [unroll] for (uint i = 0; i < 4; i++) { float4 e = Faces[f + 8 + i]; dans = min(dans, dot(e.xy, p) + e.z); }
    clip(dans + .5);
    // Deux triangles, comme la console : la couleur est celle de leur dernier sommet.
    float4 a = Faces[f], b = Faces[f + 1], c = Faces[f + 2], d = Faces[f + 3];
    bool second = Croix(p - b.xy, c.xy - b.xy) * Croix(a.xy - b.xy, c.xy - b.xy) < 0;
    float4 s = second ? d : a, ts = second ? Faces[f + 7] : Faces[f + 4], tb = Faces[f + 5], tc = Faces[f + 6];
    float aire = Croix(b.xy - s.xy, c.xy - s.xy);
    aire = abs(aire) < 1e-3 ? 1e-3 : aire;
    float wb = Croix(p - s.xy, c.xy - s.xy) / aire, wc = Croix(b.xy - s.xy, p - s.xy) / aire, ws = 1 - wb - wc;
    float2 image = ws * ts.xy + wb * tb.xy + wc * tc.xy;
    float3 q = float3(ws * s.z, wb * b.z, wc * c.z);
    q /= q.x + q.y + q.z;
    float2 reflet = q.x * ts.zw + q.y * tb.zw + q.z * tc.zw, uv = q.x * (second ? 1 : 0) + float2(q.y, q.z);
    float tranche = second ? d.w : c.w;
    bool avant = Premier.y != 0;
    float3 verre = float3(112, 112, 127);
    float3 teinte = min(128, floor((verre + 32 * tranche) * (avant ? 240 : 122) / 128)), eclat = floor(verre * (.24 * tranche + .2) * (avant ? 64 : 42) / 128);
    float biais = avant ? .0075 : .00375;
    float masque = Relief.Sample(Bord, uv + float2(-biais, biais)).g + Relief.Sample(Bord, uv + float2(biais, -biais)).r;
    float3 fond = saturate(Image.SampleLevel(Bord, (image - Vue.zw) / Vue.xy * Taille.zw, 0).rgb);
    return float4(saturate(fond * teinte / 128 + Reflet.Sample(Bord, reflet).rgb * eclat / 128 * masque * 255 / 128), saturate(dans + .5));
}
