struct Brume { float4 pos : SV_Position; float2 uv : UV; noperspective float3 couleur : COULEUR; nointerpolation uint nappe : NAPPE; };
Texture2D Images[3] : register(t0);
Texture2D Tours_ : register(t3);
float4 main(Brume v) : SV_Target
{
    uint n = v.nappe % 3;
    float2 dx = ddx(v.uv), dy = ddy(v.uv);
    float3 t = n == 0 ? Images[0].SampleGrad(Repete, v.uv, dx, dy).rgb : n == 1 ? Images[1].SampleGrad(Repete, v.uv, dx, dy).rgb : Images[2].SampleGrad(Repete, v.uv, dx, dy).rgb;
    // Les plus hautes tours cachent les nappes éloignées ; et la console arrondit chaque nappe vers le bas.
    float visible = saturate(2 + v.nappe - Tours_.Load(int3(v.pos.xy, 0)).a);
    return float4(max(0, t * v.couleur / 128 * Forces.z - .62 / 255) * visible, 0);
}
