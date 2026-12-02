$ErrorActionPreference = "Stop"
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\.."))
$out = Join-Path $root "docs\screenshots\v2.17"
New-Item -ItemType Directory -Force $out | Out-Null
$ffmpeg = Join-Path $root "tools\media\ffmpeg-full\ffmpeg-9.1-essentials_build\bin"
$env:PATH = $ffmpeg + ";" + $env:PATH
$look = "C:\Users\berna\.config\opencode\skills\ffmpeg-skill\scripts\look.py"
$frames = @(
  @{ Clip = "02_intro"; At = 4.0; Name = "01-menu" },
  @{ Clip = "03_drills"; At = 5.5; Name = "02-gridshot" },
  @{ Clip = "04_maps"; At = 5.0; Name = "03-deathmatch" },
  @{ Clip = "04b_angleclear"; At = 3.0; Name = "04-angleclear" },
  @{ Clip = "05_mechanics"; At = 2.0; Name = "05-mechanics" },
  @{ Clip = "06_coach"; At = 2.5; Name = "06-coach" },
  @{ Clip = "07_ai"; At = 2.5; Name = "07-ai-coach" },
  @{ Clip = "07b_playlist"; At = 2.0; Name = "08-playlist" },
  @{ Clip = "08_sensitivity"; At = 2.0; Name = "09-sensitivity" },
  @{ Clip = "09_rewind"; At = 3.0; Name = "10-rewind" },
  @{ Clip = "08b_settings_ai"; At = 2.0; Name = "11-settings-ai" },
  @{ Clip = "09b_results"; At = 9.0; Name = "12-results" }
)
foreach ($frame in $frames) {
  $input = Join-Path $root "dist-store\clips\$($frame.Clip).avi"
  $output = Join-Path $out "$($frame.Name).jpg"
  & python $look $input --at $frame.At --no-timecode -o $output --overwrite
  if (-not (Test-Path $output)) { throw "Could not export $($frame.Name)" }
  $bytes = (Get-Item $output).Length
  if ($bytes -lt 10000 -or $bytes -gt 400000) { throw "Unexpected JPEG size for $($frame.Name): $bytes" }
  Write-Output "$($frame.Name).jpg · $bytes bytes"
}
