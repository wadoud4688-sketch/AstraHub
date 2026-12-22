struct Mur { float4 pos : SV_Position; float2 uv : UV; noperspective float3 couleur : COULEUR; };
float4 main(Mur v) : SV_Target { return float4(saturate(Image.Sample(Repete, v.uv).rgb * v.couleur), 1); }
