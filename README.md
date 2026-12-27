# Anvil

**A weather workstation for Windows.** Anvil decodes raw NEXRAD Level II radar, live or from the
archive, and draws it on its own GPU-rendered map with warnings, watches, outlooks and storm reports on top.
It is open source and in active development.

**Not for operational use.** Rely on official NWS products for any safety-of-life decision.

## Replay past storms

<img width="100%" alt="PastCast replaying the 24 May 2011 El Reno-Piedmont, Oklahoma storms on KTLX reflectivity at 4:14 PM, with tornado and severe thunderstorm warning outlines, storm report dots, and the list of map layers on the left" src="media/hero-el-reno-2011.png" />

The El Reno-Piedmont EF5 storm of May 24, 2011, with the warnings in effect at 4:14 PM and the day's storm
reports. PastCast plays back archived radar from the 1990s on. Scrub the loop and the warnings follow it, then
add watches, storm cells, damage surveys or the SPC outlook from that day.

## See four products at once

<img width="100%" alt="Four panes of the same KTLX scan of the 20 May 2013 Moore, Oklahoma tornado: storm-relative velocity, correlation coefficient, reflectivity and velocity, each with the Inspector reading the value at the same point" src="media/quad-moore-2013.png" />

One scan of the Moore tornado on May 20, 2013. The Inspector reads the same spot in every pane: 68 dBZ with a
correlation of just 0.51, the mark of debris in the air. Anvil decodes the raw radar data itself, with no
pre-made images, and draws seven products. Velocity is dealiased, and storm motion is worked out from the scan.

## Watch it live

<img width="100%" alt="NowCast and ForeCast open on either side of a live KLGX loop, showing a band of rain off the Washington coast with the SPC Day 1 outlook's general thunderstorm area shaded over western Washington" src="media/nowcast-live-KLGX.png" />

Rain moving onto the Washington coast, seen live from KLGX. NowCast, on the left, holds the live layers: radar,
warnings, watches, storm reports, storm cells, tropical alerts and mesoscale discussions. ForeCast, on the right,
adds the SPC outlooks. Drag a layer to change what draws on top, and set how solid each one is.

## Keep track of warnings

<img width="100%" alt="The NowCast pane with nine warning cards: tornado, severe, flash flood, marine, extreme wind, hurricane, tropical storm, snow squall and dust, all at zero on a quiet day" src="media/warning-card-demo.png" />

A quiet day, so every card reads zero. There is one card for each of nine warning types, from tornado to dust
storm. When warnings are out, a card counts them, lists the states, and steps through them one by one on the map.

## Find a storm to replay

<img width="100%" alt="The Anvil Atlas on its Past events page, listing tornado events by year with Moore, Oklahoma selected and its time on the ground, replay window, radar and source shown" src="media/atlas-past-events.png" />

The Atlas comes with more than 20 tornadoes, hurricanes and derechos, each with its key time, its radar and the
source behind it. Press **Play in PastCast** to load one. A second page covers the radar sites,
with their status, recent uptime and message history.

## Also in Anvil

The map is drawn by NativeMaps, a C# and Direct3D renderer written for Anvil. It runs from an offline file that
Anvil downloads for the areas you pick, or online with a map key. You can isolate one state or the lower 48, search
for places, measure with range rings and a ruler, and choose a light or dark theme. HRRR future radar is in the app
too, but it is still being worked on.

## For the nerds

If you know what a Nyquist velocity is, this part is for you. These are the numbers the radar engine runs on. If you
disagree with one, [open an issue](https://github.com/jhammon88219/Anvil/issues).

| Step | What Anvil does |
|---|---|
| **Decoding** | Reads Level II Message 31 and the older Message 1. Gates keep the radar's own codes and native spacing, with no smoothing. |
| **Gate placement** | Range along the beam becomes distance along the ground with the standard 4/3 Earth model, then is laid out from the radar on the WGS84 ellipsoid. The radar's own height is ignored. Range rings use the same geometry. |
| **Display** | Reflectivity is drawn from 10 dBZ up. CC and ZDR are drawn at every gate the radar reported, with no quality mask. |
| **Dealiasing** | Region-based. The Nyquist interval is split into 3 bands and touching gates are grouped into regions. One weighted least-squares solve then unfolds every region together, so the answer doesn't depend on merge order. |
| **Fold anchor** | The sweep's overall fold is set by a recent wind profile from the loop, or by keeping the average fold near zero when there isn't one. |
| **Dual-PRF scans** | Where a tilt is scanned at two Nyquist velocities (VCP 112), the two cuts are compared gate by gate. They must agree within 4 m/s. |
| **KDP** | ΦDP gates need ρHV of at least 0.90 and 10 dBZ. They get a 5-gate median, a moving average and a least-squares slope over 9 gates at 40 dBZ and above, or 25 gates below that. Values past ±15°/km are dropped. |
| **Wind profile** | The NWS VAD profile when there is one. Otherwise Anvil fits its own from cuts up to 7°, using rings 10 to 60 km out that cover at least 180° of azimuth with an RMS error of 5 m/s or less. |
| **Storm motion** | The average motion of the storm cells the radar tracked, when there are at least 3 moving sightings. Otherwise, the Bunkers right-mover: the 0–6 km mean wind, 7.5 m/s to the right of the shear between 0–500 m and 5.5–6 km. Layer means are weighted by height. |

**How it checks out**

- **Velocity:** on 20 sweeps (4.35 million gates), 99.6% of gates match [Py-ART](https://github.com/ARM-DOE/pyart)'s
  region-based dealiasing. For the 2013 Moore tornado (one KTLX sweep, 20:12 UTC), both recover
  the same peak inbound radar velocity, 135 mph, in the same gate. This is what the radar beam measured toward the
  radar, not the tornado's maximum wind speed.
- **Storm motion:** Anvil's estimate was compared with how rotating storms really moved in 31 radar loops of past
  events. The typical miss was 11 kt using the radar's tracked cells and 20 kt using Bunkers, so tracked cells come first.
- **CC, ZDR and spectrum width:** gate counts, ranges and averages match Py-ART on the two volumes compared.
- **KDP:** against the NWS's own KDP product on 7 storm volumes, the correlation is 0.79 and the mean error is 0.16°/km.

**Known limits**

- Winds close to the Nyquist velocity can still unfold the wrong way.
- With no tracked cells and a wind profile too shallow for Bunkers, storm motion is only the mean wind. If the profile
  tops out below 2.5 km, there is no automatic motion at all.

The engine is in [`Anvil.Core/Models/RadarV2`](Anvil.Core/Models/RadarV2), and the Py-ART comparison scripts are in
[`tools`](tools).

## Build and run

There is no installer yet, so Anvil is built from source.

1. Install Visual Studio 2026 with the WinUI development workload, the .NET 10 SDK and the Windows 11 SDK (10.0.26100).
2. Clone this repository and open `Anvil.slnx`.
3. Set the platform to **x64** and press **F5**. Anvil is a packaged app, so running the built `.exe` directly fails.
4. Choose an online or offline map when Anvil asks. Offline maps are large downloads, and online maps need a key from
   [Protomaps](https://protomaps.com). Weather layers work without either.

Anvil targets Windows 10 version 1809 and later. Windows 11 is recommended.

## Data and credits

| Data | Source |
|---|---|
| Radar | NEXRAD Level II, and the Level III precipitation type, from Unidata's archive and real-time buckets on AWS |
| Outlooks and storm reports | [NOAA/NWS Storm Prediction Center](https://www.spc.noaa.gov/) |
| Warnings, watches and damage surveys | [National Weather Service](https://www.weather.gov/) |
| Past alerts, storm cells and live updates | [Iowa Environmental Mesonet](https://mesonet.agron.iastate.edu/) |
| Tropical and model data | National Hurricane Center, and NOAA HRRR on AWS |
| Place search | [GeoNames](https://www.geonames.org/) (CC BY 4.0) and OpenStreetMap Nominatim |
| Map | [Protomaps](https://github.com/protomaps/basemaps), © [OpenStreetMap](https://www.openstreetmap.org/copyright) contributors |

Velocity dealiasing started as a port of [Py-ART](https://github.com/ARM-DOE/pyart)'s region-based method. Anvil also uses
[Vortice](https://github.com/amerkoleci/Vortice.Windows), [Win2D](https://github.com/microsoft/Win2D),
[SharpCompress](https://github.com/adamhathcock/sharpcompress),
the [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet) and [Serilog](https://github.com/serilog/serilog).
Earlier versions drew with [MapLibre GL JS](https://maplibre.org/) and decoded with
[nexrad-level-2-data](https://github.com/netbymatt/nexrad-level-2-data). The map's own credits are in
[THIRD-PARTY-NOTICES.md](NativeMaps/THIRD-PARTY-NOTICES.md).

Anvil is independent: not affiliated with, endorsed by, or supported by NOAA, the National Weather Service or Unidata.

## Future of Anvil

There are no dates here, because Anvil is a one-person project.

**Being worked on or planned**

- Finishing HRRR future radar, then adding models that look further ahead
- Canadian radars
- A GIF maker, for saving and sharing radar loops
- A proper install through the Microsoft Store

**Crazy ideas**

- **Desktop widgets:** a small live radar, outlook or warning map for your area that sits on the desktop. It's partly
  inspired by the First Warning map that Gary England pioneered at KWTV in Oklahoma City, which put county warnings in
  the corner of the TV screen.
- **Experimental themes:** a paper-like e-ink look, all red for night vision, or green like an old radar scope.

**Open to suggestions.** If you have an idea, or want to vote for one of these,
[open an issue](https://github.com/jhammon88219/Anvil/issues).

## About and license

Anvil is self-taught work. I have no formal background in meteorology, radar engineering or software development, so
expect some non-standard choices. Corrections are welcome, especially on the meteorology and the Level II decoding.

Licensed under [AGPL-3.0](LICENSE.txt). Derivative work must be released under the same license.
