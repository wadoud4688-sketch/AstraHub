// Un seul triangle, plus grand que la fenêtre : chaque pixel est dessiné par la scène.
float4 main(uint i : SV_VertexID) : SV_Position { return float4(i == 1 ? 3 : -1, i == 2 ? -3 : 1, 0, 1); }
