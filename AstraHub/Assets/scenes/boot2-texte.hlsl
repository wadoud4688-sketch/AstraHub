struct Texte { float4 pos : SV_Position; float2 uv : UV; };
Texture2D Mots : register(t0);
float4 main(Texte v) : SV_Target { float4 t = Mots.SampleLevel(Bord, v.uv, 0); return float4(t.rgb, saturate(t.a * 255 / 128) * Forces.x); }
