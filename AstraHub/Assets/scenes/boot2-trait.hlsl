struct Trait { float4 pos : SV_Position; noperspective float2 cote : COTE; float3 couleur : COULEUR; };
float4 main(Trait v) : SV_Target { return float4(v.couleur * saturate(v.cote.y + .5 - abs(v.cote.x)), 0); }
