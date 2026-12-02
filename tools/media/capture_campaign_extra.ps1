param([string[]]$Only = @())
$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$clips = Join-Path $root 'dist-store\clips'
$scratch = Join-Path $root '.tmp-selftest\campaign-extra-capture'
New-Item -ItemType Directory -Force $clips, $scratch | Out-Null
dotnet build (Join-Path $root 'CaValAim\CaValAim.csproj')
if ($LASTEXITCODE -ne 0) { throw 'Campaign capture build failed' }
$scenarios = @(
  @{ Id = '21_menu_drills'; Args = @('--menu-search', 'flick') },
  @{ Id = '22_map_picker'; Args = @('--map-picker') },
  @{ Id = '23_sensitivity_compare'; Args = @('--sens-compare', '0.190') }
)
Remove-Item Env:\NVIDIA_API_KEY -ErrorAction SilentlyContinue
foreach ($scenario in $scenarios) {
  $id = $scenario.Id
  if ($Only.Count -gt 0 -and $Only -notcontains $id) { continue }
  $data = Join-Path $scratch "$id-data"
  $valorant = Join-Path $scratch "$id-valorant"
  $output = Join-Path $clips "$id.avi"
  $log = Join-Path $scratch "$id.log"
  New-Item -ItemType Directory -Force $data, $valorant | Out-Null
  $arguments = @('--path', (Join-Path $root 'CaValAim'), '--fixed-fps', '60', '--write-movie', $output, '--quit-after', '240', '--',
    '--dev', '--data-dir', $data, '--valorant-dir', $valorant, '--window', '1920x1080',
    '--no-transitions', '--showcase') + $scenario.Args
  Write-Output "[$id] capturing 240 frames from the current source"
  & (Join-Path $root 'tools\godot-run.ps1') -Seconds 180 -Log $log -GodotArgs $arguments
  if (-not (Test-Path $output) -or (Get-Item $output).Length -lt 100000) { throw "Capture failed: $id" }
  $captureLog = Get-Content $log -Raw -ErrorAction SilentlyContinue
  if ($captureLog -notmatch '\[CA-VAL-AIM\] CA-VAL-AIM 2\.17\.0' -or $captureLog -notmatch 'Movie Maker mode enabled') {
    throw "Capture did not run the CA-VAL-AIM project: $id"
  }
  $errors = Get-Content "$log.err" -Raw -ErrorAction SilentlyContinue
  if ($errors -match 'ERROR|Exception') { throw "Capture logged an error: $id`n$errors" }
}
Write-Output 'Extra campaign captures finished; all data was disposable and no provider was called.'
