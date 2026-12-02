param(
  [string]$OutDir = "dist-store\audio",
  [string]$Voice = "Microsoft Zira Desktop",
  [int]$Rate = 0,
  [int]$MusicSeed = 42
)
$ErrorActionPreference = "Stop"
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\.."))
$out = [System.IO.Path]::GetFullPath((Join-Path $root $OutDir))
$linesOut = Join-Path $out "lines"
New-Item -ItemType Directory -Force $linesOut | Out-Null
$lines = Get-Content (Join-Path $PSScriptRoot "voice-lines.json") -Raw | ConvertFrom-Json
$speak = "C:\Users\berna\.config\opencode\skills\local-text-to-speech\scripts\Speak.ps1"
for ($i = 0; $i -lt $lines.Count; $i++) {
  $file = Join-Path $linesOut ("{0:00}_{1}.wav" -f ($i + 1), $lines[$i].id)
  & $speak -Text $lines[$i].text -Output $file -Voice $Voice -Rate $Rate
  if (-not (Test-Path $file) -or (Get-Item $file).Length -lt 1000) { throw "Voice rendering failed for $($lines[$i].id)" }
}
$python = "C:\Users\berna\.config\opencode\tools\audio-python\Scripts\python.exe"
$music = "C:\Users\berna\.config\opencode\skills\local-music\scripts\generate_music.py"
& $python $music --output (Join-Path $out "music.wav") --style cinematic --bpm 96 --seconds 90 --seed $MusicSeed
if ($LASTEXITCODE -ne 0) { throw "Music rendering failed" }
Write-Output "Audio written to $out"
