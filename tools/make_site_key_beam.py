"""Draws the beam that turns on the loaded radar site's key while a new frame is due.

Writes Anvil.App/Assets/SiteKeyBeam.png: a 120 degree wedge pointing up, strongest at its leading (clockwise) edge and
fading to nothing behind it. A picture because XAML has no brush that fades round a circle. Shown at 37 px
(Controls/Composites/MapSiteKeyFrameSweep.xaml), drawn at four times that so it stays sharp on high-scale displays.

Run from the repo root: py -3 tools/make_site_key_beam.py   (no packages needed)
"""

import math
import pathlib
import struct
import zlib

SIZE = 148                # 37 px at 400%
COLOR = (0x2F, 0x8F, 0xFF)  # the same blue as the wash in MapSiteKeyFrameSweep.xaml
STRONGEST = 0.62
SPREAD = 120              # degrees
SAMPLES = 4               # each way, per pixel


def strength(x, y):
    """The beam's opacity at a point, from the centre, y down."""
    if math.hypot(x, y) > SIZE / 2 - 1:
        return 0.0
    behind = -math.degrees(math.atan2(x, -y)) % 360  # degrees counter-clockwise from straight up
    return STRONGEST * (1 - behind / SPREAD) if behind < SPREAD else 0.0


def main():
    rows = bytearray()
    for row in range(SIZE):
        rows.append(0)  # no PNG filter
        for column in range(SIZE):
            total = 0.0
            for j in range(SAMPLES):
                for i in range(SAMPLES):
                    total += strength(column + (i + 0.5) / SAMPLES - SIZE / 2, row + (j + 0.5) / SAMPLES - SIZE / 2)
            rows += bytes((*COLOR, round(255 * total / SAMPLES ** 2)))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 6, 0, 0, 0))
           + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b""))
    out = pathlib.Path(__file__).parent.parent / "Anvil.App" / "Assets" / "SiteKeyBeam.png"
    out.write_bytes(png)
    print(f"{out}: {len(png)} bytes")


main()
