# RADAR ENGINE V2 answer key: V1's own velocity (radar-decode.js), run under Node.js on the radar corpus, for
# Anvil.Tests RadarV2VelocityTests. See README.md beside this file.
#
#   powershell -File Archive\RadarEngineV1\tools\radar-v2-key\make-key.ps1 [-Work <folder>] [-Synthetic <file.V06>]
#
# V1's files are COPIED to the work folder and one export line is appended to the COPY (harness-export.js); the repo's
# radar-decode.js is never touched. Point ANVIL_V1_VELOCITY_KEYS at <work>\out and run the tests to compare gate by gate.
param(
    [string]$Work = (Join-Path $env:TEMP 'anvil-radar-v2-key'),
    [string]$Synthetic = ''
)
$ErrorActionPreference = 'Stop'
# Archived 2026-12-04 with V1 itself: V1's page files now sit in Archive\RadarEngineV1 (two up), the corpus in the repo.
$v1 = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')
$node = (Get-Command node -ErrorAction SilentlyContinue).Source
if (-not $node) { $node = 'C:\Program Files\nodejs\node.exe' }
if (-not (Test-Path $node)) { throw 'Node.js is not installed (nodejs.org, the LTS installer).' }

$map = Join-Path $v1 'Anvil.App\Assets\Map'
New-Item -ItemType Directory -Force (Join-Path $Work 'js'), (Join-Path $Work 'vendor'), (Join-Path $Work 'out') | Out-Null
Copy-Item (Join-Path $map 'js\*.js') (Join-Path $Work 'js') -Force
Copy-Item (Join-Path $map 'vendor\*.js') (Join-Path $Work 'vendor') -Force
Add-Content -Path (Join-Path $Work 'js\radar-decode.js') -Value (Get-Content (Join-Path $PSScriptRoot 'harness-export.js') -Raw) -Encoding utf8
Copy-Item (Join-Path $PSScriptRoot '*.mjs') $Work -Force

$corpus = Join-Path $repo 'Anvil.App\Assets\RadarCorpus'
Push-Location $Work
try {
    Get-ChildItem (Join-Path $corpus '*.V06') | ForEach-Object { & $node run.mjs out $_.FullName }
    # Seeded: a frame seeded from the other frame of its site (radar.js _loopSeedProfile).
    & $node run.mjs out (Join-Path $corpus 'KBUF_20260720_140342.V06') (Join-Path $corpus 'KBUF_20260720_134625.V06')
    & $node run.mjs out (Join-Path $corpus 'KCYS_20261010_213103_p2_213328.V06') (Join-Path $corpus 'KCYS_20261010_212604.V06')
    # SRV at a fixed storm motion (15 m/s toward 230 deg), as RadarV2VelocityTests' SRV cases.
    foreach ($f in 'KMLB_20260905_200222', 'KCYS_20261010_212604', 'KGRB_20260720_153535') {
        & $node srv.mjs out (Join-Path $corpus "$f.V06") 15 230
    }
    # KDP on every corpus file, as RadarV2KdpTests.
    Get-ChildItem (Join-Path $corpus '*.V06') | ForEach-Object { & $node kdp.mjs out $_.FullName }
    # The synthetic dual-PRF file the tests write when ANVIL_V1_SYNTHETIC_OUT names a folder.
    if ($Synthetic) { & $node run.mjs out $Synthetic }
    # Storm motion (cutover phase 1): every corpus file alone, the two-file sites together, and any whole volume's tilt
    # set copied into <work>\vwp\<label>\ (a base .V06 plus its _eNNN tilts, as EnsureVwpTiltsAsync hands them over).
    Get-ChildItem (Join-Path $corpus '*.V06') | ForEach-Object { & $node vwp.mjs out $_.BaseName $_.FullName }
    & $node vwp.mjs out KBUF_pair (Join-Path $corpus 'KBUF_20260720_134625.V06') (Join-Path $corpus 'KBUF_20260720_140342.V06')
    $vwp = Join-Path $Work 'vwp'
    if (Test-Path $vwp) {
        Get-ChildItem $vwp -Directory | ForEach-Object {
            $set = Get-ChildItem (Join-Path $_.FullName '*.V06') | Sort-Object Name | ForEach-Object FullName
            & $node vwp.mjs out $_.Name @set
        }
    }
    & $node bunkers.mjs
}
finally { Pop-Location }
Get-ChildItem (Join-Path $Work 'out\*.bin') | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name }
