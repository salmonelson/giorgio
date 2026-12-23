// Każdy piksel przyjmuje kolor środka swojego bloku. Uśrednianie zapewnia rozmycie nałożone wcześniej.
// Kompilacja do Pixelate.ps: fxc /T ps_2_0 /E main /Fo Pixelate.ps Pixelate.hlsl
sampler2D input : register(s0);
float2 blocks : register(c0); // liczba bloków w poziomie i w pionie
float2 phase : register(c1);  // przesunięcie, dzięki któremu bloki są ułożone symetrycznie
float opaque : register(c2);  // 1: obraz jest nieprzezroczysty, więc przywracamy kolor brzegom (jak w Unfade.hlsl)

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 center = (floor(uv * blocks + phase) + 0.5 - phase) / blocks;
    float4 color = tex2D(input, clamp(center, 0.002, 0.998));
    float4 restored = float4(color.rgb / max(color.a, 0.004), saturate(color.a * 255));
    return lerp(color, restored, opaque);
}
