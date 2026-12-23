// Rozmycie miesza brzeg z pustką poza obrazem, więc staje się on półprzezroczysty i traci kolor.
// Dzielenie przez krycie usuwa ten udział: zostaje średnia z samych widocznych pikseli.
// Kompilacja do Unfade.ps: fxc /T ps_2_0 /E main /Fo Unfade.ps Unfade.hlsl
sampler2D input : register(s0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 color = tex2D(input, uv);
    return float4(color.rgb / max(color.a, 0.004), saturate(color.a * 255));
}
