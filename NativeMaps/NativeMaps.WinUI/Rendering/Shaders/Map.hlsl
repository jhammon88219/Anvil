// Shaders for drawing map tiles: filled polygons and pixel-width lines, each in one solid colour, and round dots with
// an optional ring. Compiled at runtime by MapRenderer (Direct3D's shader compiler ships with Windows).

// Set before every draw: where the tile sits on screen, and the style layer's colour and width.
cbuffer DrawConstants : register(b0)
{
    // Tile coordinates (0..4096 across the tile) to clip space (-1..1 across the view, y up).
    // row_major matches System.Numerics.Matrix4x4's memory layout, so the matrix is uploaded as-is.
    row_major float4x4 TileToClip;

    // The layer colour, straight alpha (opacity already folded into A).
    float4 Color;

    // Half the line width in device-independent pixels. Unused by fills and dots.
    float HalfWidth;

    // How many tile units one pixel spans at the view's center, for this tile's zoom.
    float TileUnitsPerPixel;

    // A dot's radius and ring width in device-independent pixels. Unused by fills and lines.
    float Radius;
    float StrokeWidth;

    // The dot's ring colour, straight alpha (opacity already folded into A).
    float4 StrokeColor;
};

struct FillInput
{
    float2 Position : POSITION;
};

struct LineInput
{
    float2 Position : POSITION;
    // Which way, and how far, to push this vertex off the line's centre (see LineVertex in Core).
    float2 Extrusion : EXTRUSION;
};

float4 FillVS(FillInput input) : SV_Position
{
    return mul(float4(input.Position, 0, 1), TileToClip);
}

float4 LineVS(LineInput input) : SV_Position
{
    // Widen the line on the ground, by its pixel width converted to tile units. The line is then exactly its style
    // width at the center of the view at every zoom, and like the rest of a tilted map it narrows with distance and
    // lies flat on the ground, instead of standing up like a ribbon facing the camera.
    float2 position = input.Position + input.Extrusion * (HalfWidth * TileUnitsPerPixel);
    return mul(float4(position, 0, 1), TileToClip);
}

// Premultiplied alpha out, to match the blend state (source * 1 + destination * (1 - source alpha)).
float4 ColorPS(float4 position : SV_Position) : SV_Target
{
    return float4(Color.rgb * Color.a, Color.a);
}

struct CircleInput
{
    float2 Position : POSITION;
    // Which corner of the dot's square this is: each of x and y is -1 or 1 (see CircleVertex in Core).
    float2 Corner : CORNER;
};

struct CircleOutput
{
    float4 Position : SV_Position;
    // Where this corner is from the dot's centre, in pixels. Interpolated, so each pixel knows its distance.
    float2 Offset : OFFSET;
};

CircleOutput CircleVS(CircleInput input)
{
    // A pixel more than the dot reaches, so the smoothed edge is not cut off by the square.
    float reach = Radius + StrokeWidth + 1;
    float2 position = input.Position + input.Corner * (reach * TileUnitsPerPixel);
    CircleOutput output;
    output.Position = mul(float4(position, 0, 1), TileToClip);
    output.Offset = input.Corner * reach;
    return output;
}

// The round dot inside its square: the fill colour out to Radius, the ring colour from there to Radius + StrokeWidth,
// nothing beyond. Each edge is smoothed over about one pixel.
float4 CirclePS(CircleOutput input) : SV_Target
{
    float distance = length(input.Offset);
    float smoothing = max(fwidth(distance), 0.0001);
    float outer = 1 - smoothstep(Radius + StrokeWidth - smoothing * 0.5, Radius + StrokeWidth + smoothing * 0.5, distance);
    float4 color = Color;
    if (StrokeWidth > 0)
    {
        float inner = 1 - smoothstep(Radius - smoothing * 0.5, Radius + smoothing * 0.5, distance);
        color = lerp(StrokeColor, Color, inner);
    }
    float alpha = color.a * outer;
    return float4(color.rgb * alpha, alpha);
}
