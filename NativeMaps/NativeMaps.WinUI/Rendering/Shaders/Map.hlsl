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

    // The view's size in device-independent pixels, for icons that stand upright on the screen.
    float2 ViewportSize;

    // 1 for icons upright on the screen, 0 for icons lying on the map. Unused by everything else.
    float IconOnScreen;

    float Padding;

    // A hatched fill's pattern: where this tile's corner falls in the pattern (map pixels at the whole zoom level below
    // the view's, modulo the repeat), the repeat in those pixels, the line width in screen pixels, which lines
    // (HatchLines: 1 "/", 2 "\", 4 dashed "/"), and how much the pattern is stretched with the ground (1 to 2; see
    // HatchZoom in Core). Unused by everything else.
    float2 PatternOrigin;
    float PatternTile;
    float PatternWidth;
    float PatternLines;
    float PatternStretch;
    float2 Padding2;

    // A dashed line's pattern: alternating dash and gap lengths in line widths (the first DashCount of them), starting
    // with a dash. DashCount 0 is a solid line.
    float4 Dashes;
    float DashCount;
    float3 Padding3;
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
    // How far along the line the point is, in tile units, for dashes.
    float Distance : DISTANCE;
};

struct LineOutput
{
    float4 Position : SV_Position;
    // How far along the line, in pixels.
    float Along : ALONG;
};

float4 FillVS(FillInput input) : SV_Position
{
    return mul(float4(input.Position, 0, 1), TileToClip);
}

LineOutput LineVS(LineInput input)
{
    // Widen the line on the ground, by its pixel width converted to tile units. The line is then exactly its style
    // width at the center of the view at every zoom, and like the rest of a tilted map it narrows with distance and
    // lies flat on the ground, instead of standing up like a ribbon facing the camera.
    float2 position = input.Position + input.Extrusion * (HalfWidth * TileUnitsPerPixel);
    LineOutput output;
    output.Position = mul(float4(position, 0, 1), TileToClip);
    output.Along = input.Distance / TileUnitsPerPixel;
    return output;
}

// A dashed line: the colour where the pattern has a dash, nothing in its gaps, each dash's ends smoothed over about a
// pixel. The pattern is in line widths, so it keeps its shape as the line widens.
float4 LineDashPS(LineOutput input) : SV_Target
{
    float width = max(HalfWidth * 2, 0.0001);
    float t = input.Along / width;
    float lengths[4] = { Dashes.x, Dashes.y, Dashes.z, Dashes.w };
    int count = (int)(DashCount + 0.5);
    float total = 0;
    for (int i = 0; i < count; i++)
        total += lengths[i];
    total = max(total, 0.0001);
    float p = t - floor(t / total) * total;
    float h = max(fwidth(t), 0.0001) * 0.5;
    float ink = 0;
    float start = 0;
    for (int j = 0; j < count; j++)
    {
        float end = start + lengths[j];
        if ((j & 1) == 0)
        {
            // This dash, and its copy one pattern on (so a dash ending at the pattern's end joins the next start smoothly).
            ink = max(ink, smoothstep(start - h, start + h, p) * (1 - smoothstep(end - h, end + h, p)));
            ink = max(ink, smoothstep(start - h, start + h, p + total) * (1 - smoothstep(end - h, end + h, p + total)));
        }
        start = end;
    }
    float alpha = Color.a * ink;
    return float4(Color.rgb * alpha, alpha);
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
    // Blended premultiplied, so a see-through fill (a ring alone) fades its inner edge cleanly instead of darkening it.
    float4 fill = float4(Color.rgb * Color.a, Color.a);
    float4 color = fill;
    if (StrokeWidth > 0)
    {
        float inner = 1 - smoothstep(Radius - smoothing * 0.5, Radius + smoothing * 0.5, distance);
        color = lerp(float4(StrokeColor.rgb * StrokeColor.a, StrokeColor.a), fill, inner);
    }
    return color * outer;
}

struct IconInput
{
    float2 Position : POSITION;
    // The corner's place in pixels from the point, already shifted and turned (see PlacedIconVertex in Core).
    float2 Offset : OFFSET;
    float4 Color : COLOR;
};

struct IconOutput
{
    float4 Position : SV_Position;
    float4 Color : COLOR;
};

// An icon corner: on the map, its offset is laid on the ground (north up) like a line's width; on the screen, the point
// is projected first and the offset added in screen pixels, so the icon stands upright and keeps its size at any tilt.
IconOutput IconVS(IconInput input)
{
    IconOutput output;
    if (IconOnScreen > 0.5)
    {
        float4 anchor = mul(float4(input.Position, 0, 1), TileToClip);
        anchor.xy += float2(input.Offset.x, -input.Offset.y) * 2 / ViewportSize * anchor.w;
        output.Position = anchor;
    }
    else
    {
        output.Position = mul(float4(input.Position + input.Offset * TileUnitsPerPixel, 0, 1), TileToClip);
    }
    // Color.a holds the layer's opacity.
    output.Color = float4(input.Color.rgb * input.Color.a, input.Color.a) * Color.a;
    return output;
}

float4 IconPS(IconOutput input) : SV_Target
{
    return input.Color;
}

// -- Images (ImageRenderer): a grid of one-byte codes coloured through a 256-colour palette, draped over a mesh --

// The codes, one per cell (R8_UNorm: code / 255), and the palette, 256 x 1, straight alpha.
Texture2D<float> ImageCodes : register(t0);
Texture2D<float4> ImagePalette : register(t1);

struct ImageInput
{
    // The mesh point in world coordinates (0 to 1 across the Web Mercator world): TileToClip is set for the world tile.
    float2 Position : POSITION;
    // The place in the image it shows, 0 to 1 across and down.
    float2 TexCoord : TEXCOORD;
};

struct ImageOutput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD;
};

ImageOutput ImageVS(ImageInput input)
{
    ImageOutput output;
    output.Position = mul(float4(input.Position, 0, 1), TileToClip);
    output.TexCoord = input.TexCoord;
    return output;
}

// The nearest cell's code, looked up in the palette: crisp cells, and a transparent palette entry draws nothing. Color.a
// carries the layer's opacity. Premultiplied out, as every map shader.
float4 ImagePS(ImageOutput input) : SV_Target
{
    uint width, height;
    ImageCodes.GetDimensions(width, height);
    int2 cell = clamp(int2(input.TexCoord * float2(width, height)), int2(0, 0), int2(width - 1, height - 1));
    int code = (int)(ImageCodes.Load(int3(cell, 0)) * 255 + 0.5);
    float4 color = ImagePalette.Load(int3(code, 0, 0));
    if (color.a <= 0)
        discard;
    float alpha = color.a * Color.a;
    return float4(color.rgb * alpha, alpha);
}

struct PatternOutput
{
    float4 Position : SV_Position;
    // The point in the hatch pattern, in map pixels at the whole zoom level below the view's, from a corner of the
    // pattern: continuous across tiles, so the lines run on from one tile into the next, and fixed to the ground, so they
    // stay put as the view pans and stretch with it as it zooms.
    float2 Pattern : PATTERN;
};

PatternOutput FillPatternVS(FillInput input)
{
    PatternOutput output;
    output.Position = mul(float4(input.Position, 0, 1), TileToClip);
    output.Pattern = input.Position / (TileUnitsPerPixel * PatternStretch) + PatternOrigin;
    return output;
}

// How much of a line a pixel is: full within half the width of its centre, faded over about a pixel at the edge.
float LineInk(float distance)
{
    float smoothing = max(fwidth(distance), 0.0001);
    float halfWidth = PatternWidth * 0.5;
    return 1 - smoothstep(halfWidth - smoothing * 0.5, halfWidth + smoothing * 0.5, distance);
}

// How much of the pattern with this repeat (pattern units) inks the point p. Distances are turned into screen pixels by
// pixelsPerUnit, so the lines keep their width however far the pattern is stretched.
float PatternInk(float2 p, float tile, uint lines, float pixelsPerUnit)
{
    static const float Root2 = 1.41421356;
    float2 q = p - floor(p / tile) * tile;
    float ink = 0;
    if ((lines & 1u) != 0)
    {
        float along = q.x + q.y;
        ink = max(ink, LineInk(abs(along - round(along / tile) * tile) / Root2 * pixelsPerUnit));
    }
    if ((lines & 2u) != 0)
    {
        float along = q.x - q.y;
        ink = max(ink, LineInk(abs(along - round(along / tile) * tile) / Root2 * pixelsPerUnit));
    }
    if ((lines & 4u) != 0)
    {
        // The tile's rising diagonal, in two dashes (9-41% and 59-91% of the way along it).
        float u = (q.x - q.y + tile) / (2 * tile);
        float dashed = (u >= 0.09 && u <= 0.41) || (u >= 0.59 && u <= 0.91) ? 1 : 0;
        ink = max(ink, dashed * LineInk(abs(q.x + q.y - tile) / Root2 * pixelsPerUnit));
    }
    return ink;
}

// The hatch in the layer colour, nothing between the lines (FillHatch.Inks in Core is the same pattern at a whole zoom
// level, unsmoothed). Between whole levels it stretches with the ground, and the next level's pattern (half the repeat:
// the same lines plus one half way between each pair) fades in over the upper half of the level, so the step to the
// next level changes nothing on screen (HatchZoom in Core).
float4 HatchPS(PatternOutput input) : SV_Target
{
    uint lines = (uint)(PatternLines + 0.5);
    float stretch = PatternStretch;
    float fade = smoothstep(0.5, 1.0, log2(stretch));
    float ink = PatternInk(input.Pattern, PatternTile, lines, stretch);
    if (fade > 0)
        ink = lerp(ink, PatternInk(input.Pattern, PatternTile * 0.5, lines, stretch), fade);
    float alpha = Color.a * ink;
    return float4(Color.rgb * alpha, alpha);
}
