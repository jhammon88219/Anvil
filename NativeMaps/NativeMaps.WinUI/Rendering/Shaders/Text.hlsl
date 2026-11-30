// Shaders for label text: glyph quads in screen pixels, coloured from a signed distance field atlas.
// Compiled at runtime by TextRenderer.

cbuffer TextConstants : register(b0)
{
    // The view's size in device-independent pixels, for turning screen positions into clip space.
    float2 ViewportSize;

    // Physical pixels per device-independent pixel (1.5 at 150% display scale): edges are smoothed over one physical pixel.
    float PixelsPerDip;

    float Padding;
};

// The glyph atlas: each texel holds the distance from the glyph outline, 0.75 on the outline, higher inside.
Texture2D<float> Atlas : register(t0);
SamplerState AtlasSampler : register(s0);

struct TextInput
{
    float2 Position : POSITION;
    float2 TexCoord : TEXCOORD;
    float4 Color : COLOR0;
    float4 HaloColor : COLOR1;
    // How much the stored distance changes across one screen pixel at this text size.
    float FieldPerPixel : FIELDPERPIXEL;
    // The halo's reach in screen pixels.
    float HaloWidth : HALOWIDTH;
};

struct TextOutput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD;
    nointerpolation float4 Color : COLOR0;
    nointerpolation float4 HaloColor : COLOR1;
    nointerpolation float2 Field : FIELD;
};

static const float Edge = 0.75;

TextOutput TextVS(TextInput input)
{
    TextOutput output;
    output.Position = float4(input.Position.x / ViewportSize.x * 2 - 1, 1 - input.Position.y / ViewportSize.y * 2, 0, 1);
    output.TexCoord = input.TexCoord;
    output.Color = input.Color;
    output.HaloColor = input.HaloColor;
    output.Field = float2(input.FieldPerPixel, input.HaloWidth);
    return output;
}

// Letter where the distance is past the outline, halo in a band outside it, each faded in over about one physical
// pixel so edges are smooth at any size. Output is premultiplied alpha, letter over halo.
float4 TextPS(TextOutput input) : SV_Target
{
    float distance = Atlas.Sample(AtlasSampler, input.TexCoord);
    float fieldPerPixel = input.Field.x;
    float smoothing = 0.7 * fieldPerPixel / PixelsPerDip;

    float letter = smoothstep(Edge - smoothing, Edge + smoothing, distance) * input.Color.a;

    float haloEdge = Edge - input.Field.y * fieldPerPixel;
    float halo = input.Field.y > 0 ? smoothstep(haloEdge - smoothing, haloEdge + smoothing, distance) * input.HaloColor.a : 0;
    halo *= 1 - letter;

    return float4(input.Color.rgb * letter + input.HaloColor.rgb * halo, letter + halo);
}
