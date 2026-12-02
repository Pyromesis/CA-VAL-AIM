param(
  [string[]]$Only = @(),
  [switch]$Force
)
$ErrorActionPreference = "Stop"
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\.."))
$exe = "C:\Users\berna\OneDrive\Desktop\CA-VAL-AIM-Dev\CA-VAL-AIM.exe"
if (-not (Test-Path $exe)) { throw "Desktop development build not found: $exe" }
$timeline = Get-Content (Join-Path $root "dist-store\audio\af_heart\timeline.json") -Raw | ConvertFrom-Json
$clips = Join-Path $root "dist-store\clips"
$logs = Join-Path $root "dist-store\logs"
$scratch = Join-Path $root ".tmp-selftest\trailer-capture"
foreach ($dir in @($clips, $logs, $scratch)) { New-Item -ItemType Directory -Force $dir | Out-Null }
$rewind = Get-ChildItem (Join-Path $root ".tmp-selftest\trailer-rewind") -Filter "*_flick.vtt" | Select-Object -First 1 -ExpandProperty FullName
if (-not $rewind) { throw "No Rewind telemetry was recorded" }

$scenarios = @(
  @{ Id = "01_hook"; Args = @() },
  @{ Id = "02_intro"; Args = @() },
  @{ Id = "03_drills"; Args = @("--mode", "flick", "--simaim", "good", "--duration", "8", "--tier", "2", "--map", "bind") },
  @{ Id = "04_maps"; Args = @("--mode", "deathmatch", "--simaim", "good", "--duration", "8", "--map", "ascent") },
  @{ Id = "04b_angleclear"; Args = @("--preview", "angleclear"); Frames = 240 },
  @{ Id = "05_mechanics"; Args = @("--screen", "mechanics") },
  @{ Id = "06_coach"; Args = @("--screen", "profile", "--fakecoach", "full") },
  @{ Id = "07_ai"; Args = @("--screen", "aicoach", "--fakecoach", "full", "--aicoach-demo") },
  @{ Id = "07b_playlist"; Args = @("--screen", "profile", "--fakecoach", "full", "--createplan"); Frames = 240 },
  @{ Id = "08_sensitivity"; Args = @("--screen", "senslab", "--fakecoach", "full") },
  @{ Id = "08b_settings_ai"; Args = @("--screen", "settings", "--settings-page", "Training"); Frames = 240 },
  @{ Id = "09_rewind"; Args = @("--rewind-file", $rewind, "--rewind-at", "3") },
  @{ Id = "09b_results"; Args = @("--mode", "flick", "--simaim", "good", "--duration", "5"); Frames = 600 },
  @{ Id = "10_outro"; Args = @() }
)
$report = @()
foreach ($scenario in $scenarios) {
  $id = $scenario.Id
  if ($Only.Count -gt 0 -and $Only -notcontains $id) { continue }
  $output = Join-Path $clips "$id.avi"
  if ((Test-Path $output) -and -not $Force) {
    Write-Output "[$id] already exists (use -Force to recapture)"
    continue
  }
  $section = $timeline.sections | Where-Object { $_.id -eq ($id -replace '^\d+b?_','') } | Select-Object -First 1
  $frames = if ($scenario.Frames) { [int]$scenario.Frames } elseif ($section) { [int][Math]::Ceiling(($section.end - $section.start) * 60) } else { 180 }
  $data = Join-Path $scratch "$id-data"
  $valorant = Join-Path $scratch "$id-valorant"
  New-Item -ItemType Directory -Force $data, $valorant | Out-Null
  if ($id -eq "07_ai") {
    Set-Content -LiteralPath (Join-Path $data "settings.json") -NoNewline -Encoding utf8 -Value '{"AiCoachEnabled":true}'
    $env:NVIDIA_API_KEY = "nvapi-DEMO-ONLY"
  } else {
    Remove-Item Env:\NVIDIA_API_KEY -ErrorAction SilentlyContinue
  }
  $arguments = @("--fixed-fps", "60", "--write-movie", $output, "--quit-after", "$frames", "--", "--dev",
    "--data-dir", $data, "--valorant-dir", $valorant, "--window", "1920x1080", "--no-transitions", "--showcase") + $scenario.Args
  Write-Output "[$id] capturing $frames frames"
  & (Join-Path $root "tools\godot-run.ps1") -Godot $exe -Seconds 600 -Log (Join-Path $logs "$id.log") -GodotArgs $arguments
  if (-not (Test-Path $output) -or (Get-Item $output).Length -lt 100000) { throw "Capture failed or produced no video: $id" }
  $err = Get-Content (Join-Path $logs "$id.log.err") -Raw -ErrorAction SilentlyContinue
  if ($err -match "ERROR|Exception") { throw "Capture logged an error: $id`n$err" }
  $report += [pscustomobject]@{ Id = $id; Frames = $frames; Bytes = (Get-Item $output).Length; File = $output }
}
$report | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $root "dist-store\capture-report.json") -Encoding utf8
Write-Output "Captured $($report.Count) clips to $clips"
