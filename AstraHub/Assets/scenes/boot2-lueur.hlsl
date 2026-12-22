struct Lueur { float4 pos : SV_Position; float2 uv : UV; nointerpolation float3 couleur : COULEUR; };
Texture2D Eclat : register(t0);
float4 main(Lueur v) : SV_Target { return float4(v.couleur * Eclat.Sample(Bord, v.uv).a * 255 / 128, 0); }
