# Third-party notices

NativeMaps includes or is derived from the following third-party work. Each is used under its own licence, reproduced
or referenced below. NuGet package dependencies (Vortice.Windows, the Windows App SDK) carry their own licences in their
packages and are not repeated here.

## earcut (polygon triangulation)

`NativeMaps.Core/Tessellation/PolygonTriangulator.cs` is a C# implementation of the earcut algorithm, following
[mapbox/earcut](https://github.com/mapbox/earcut).

```
ISC License

Copyright (c) 2016, Mapbox

Permission to use, copy, modify, and/or distribute this software for any purpose with or without fee is hereby granted,
provided that the above copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND ISC DISCLAIMS ALL WARRANTIES WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL ISC BE LIABLE FOR ANY SPECIAL, DIRECT, INDIRECT, OR
CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF
CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS
SOFTWARE.
```

## Protomaps basemap style (map themes)

The layers, filters, zoom stops and colours in `NativeMaps.Core/Themes/Protomaps/` are a C# port of the Protomaps
basemap style from [protomaps/basemaps](https://github.com/protomaps/basemaps), by Protomaps LLC, used under the BSD
3-Clause License. The full licence text, with its copyright line, is the `LICENSE` file in that repository.

The map data these themes draw is from OpenStreetMap, © OpenStreetMap contributors, under the Open Database License;
apps showing it should credit OpenStreetMap on the map.

## Noto Sans (label fonts)

`NativeMaps.WinUI/Fonts/NotoSans-Regular.ttf`, `NotoSans-Medium.ttf` and `NotoSans-Italic.ttf` are from the
[Noto project](https://github.com/notofonts/latin-greek-cyrillic), Copyright 2022 The Noto Project Authors, licensed
under the SIL Open Font License, Version 1.1. The full licence text is in `NativeMaps.WinUI/Fonts/OFL.txt`.
