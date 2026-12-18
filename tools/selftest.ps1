<#
.SYNOPSIS
  Headless self-tests for CA-VAL-AIM: the coach self-test (with the .vtr replay round trip), movement and synthetic-collision checks,
  the locale (culture) tests, the bug report checks, a short smoke test of the drills with the simulated player, the 3D Rewind sidecar
  check of those runs and the Rewind insights check (flawed simulated players must show their own problem moments).
.DESCRIPTION
  Runs the same checks as CI (.github/workflows/ci.yml). Every run uses --dev with a throw-away --data-dir and an empty
  --valorant-dir, so your real settings, stats, telemetry and VALORANT config are never read or written; the script
  also fails if anything was written to the throw-away data folder.
  Build the C# assembly first:  dotnet build CaValAim\CaValAim.csproj
  Exit code: the number of failed checks (0 = all passed).
.EXAMPLE
  tools\selftest.ps1
.EXAMPLE
  tools\selftest.ps1 -Godot D:\Godot\Godot_v4.7.2-stable_mono_win64_console.exe -Modes flick,tracking
#>
param(
  # Godot .NET console executable. Default: $env:GODOT, else the editor unpacked under tools\godot\.
  [string]$Godot = $env:GODOT,
  [string]$Project = (Join-Path $PSScriptRoot "..\CaValAim"),
  # Drills for the smoke test (keys from src\Modes). Reaction Test and Sens Finder need real input and are left out.
  [string[]]$Modes = @("peek_mix", "flick", "gridshot", "spider", "tracking", "strafebots", "peek", "operator", "spray_vandal",
                       "spray_phantom", "spray_transfer", "counterstrafe", "peekduel", "siteclear", "flashmap", "deathmatch",
                       "microshot", "switch", "popup", "longtaps", "jumppeek", "jigglepeek", "postplant", "retake",
                       "anchor", "angleclear", "sound", "flashpeek:phoenix", "recon:sova", "smokeexec:omen", "mobility:jett", "chamber:headhunter",
                       "anti-mirror", "flickx:sc-cartoon-dev-ts-static-angelic", "microx:sc-cartoon-1w3ts-pasu-micro-goated",
                       "trackv:sc-cartoon-waldots", "flickx:sc-voltaic-pat-target-switch",
                       "microx:sc-voltaic-microshot-speed-medium", "trackv:sc-voltaic-thin-gauntlet-easy",
                       "reflex:sc-voltaic-reactive-clicking"),
  # Extra cultures for the locale test (the invariant culture always runs).
  [string[]]$Cultures = @("de-DE", "tr-TR"),
  [switch]$SkipSmoke,
  [int]$TimeoutSec = 300,
  # Where to keep the logs. Default: a temp folder that is deleted when every check passes.
  [string]$LogDir = ""
)
$ErrorActionPreference = "Stop"

if (-not $Godot) {
  $Godot = Get-ChildItem (Join-Path $PSScriptRoot "godot") -Recurse -Filter "Godot_v*_mono_win64_console.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Godot -or -not (Test-Path $Godot)) {
  Write-Error "Godot not found. Set `$env:GODOT to Godot_v4.x-stable_mono_win64_console.exe or unpack it under tools\godot\."
}
$Project = [System.IO.Path]::GetFullPath($Project)
if (-not (Test-Path (Join-Path $Project "project.godot"))) { Write-Error "No project.godot in $Project" }

$work = Join-Path ([System.IO.Path]::GetTempPath()) ("vt-selftest-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
$data = Join-Path $work "data"        # --data-dir: must stay empty (dev runs never write data)
$noVal = Join-Path $work "valorant"   # --valorant-dir: empty, i.e. "VALORANT not installed"
$empty = Join-Path $work "empty"      # nothing to analyse
$tel = Join-Path $work "telemetry"    # --telemetry-out of the smoke runs
$keepLogs = $LogDir -ne ""
if (-not $keepLogs) { $LogDir = Join-Path $work "logs" }
foreach ($d in @($data, $noVal, $empty, $tel, $LogDir)) { New-Item -ItemType Directory -Force $d | Out-Null }
$LogDir = (Resolve-Path $LogDir).Path

$failures = New-Object System.Collections.Generic.List[string]
$sandbox = @("--dev", "--data-dir", $data, "--valorant-dir", $noVal)

function Format-Arg([string]$a) {
  if ($a -eq "") { return '""' }
  if ($a -notmatch '[\s"]') { return $a }
  return '"' + (($a -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"'
}

# Runs Godot, waits (killing only its own process tree on timeout) and returns the exit code and combined output.
function Invoke-Godot([string]$Label, [string[]]$GodotArgs) {
  # One Godot at a time on this PC (shared with gshot.ps1 / godot-run.ps1: several Godot instances at once froze the PC).
  $slot = New-Object System.Threading.Mutex($false, "Global\CaValAimSlot")
  try { [void]$slot.WaitOne() } catch [System.Threading.AbandonedMutexException] { }
  try { return Invoke-GodotUnlocked $Label $GodotArgs }
  finally { try { $slot.ReleaseMutex() } catch { }; $slot.Dispose() }
}

function Invoke-GodotUnlocked([string]$Label, [string[]]$GodotArgs) {
  $psi = New-Object System.Diagnostics.ProcessStartInfo
  $psi.FileName = $Godot
  $psi.Arguments = ($GodotArgs | ForEach-Object { Format-Arg $_ }) -join " "
  $psi.UseShellExecute = $false
  $psi.CreateNoWindow = $true
  $psi.RedirectStandardOutput = $true
  $psi.RedirectStandardError = $true
  $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
  $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
  $p = [System.Diagnostics.Process]::Start($psi)
  $out = $p.StandardOutput.ReadToEndAsync()
  $err = $p.StandardError.ReadToEndAsync()
  # The expanded catalogs exercise hundreds of sessions; keep a bounded, longer budget for these two sweeps.
  $runTimeout = if ($Label -in @("preview-check", "reaction-games-check", "routine-playback-check")) { [Math]::Max($TimeoutSec, 1200) } else { $TimeoutSec }
  $timedOut = -not $p.WaitForExit($runTimeout * 1000)
  if ($timedOut) { & taskkill.exe /PID $p.Id /T /F 2>&1 | Out-Null; $p.WaitForExit() }
  $p.WaitForExit()
  $text = $out.Result + $err.Result
  $log = Join-Path $LogDir (($Label -replace '[:\/*?"<>|]', '-') + ".log")   # agent drill keys contain ':'
  [System.IO.File]::WriteAllText($log, "> $($psi.FileName) $($psi.Arguments)`r`n`r`n$text", (New-Object System.Text.UTF8Encoding $false))
  return [pscustomobject]@{ Code = $(if ($timedOut) { -1 } else { $p.ExitCode }); Text = $text; Log = $log; TimedOut = $timedOut }
}

function Report([string]$Name, [bool]$Ok, [string]$Why, $Run) {
  if ($Ok) { Write-Host "[PASS] $Name"; return }
  Write-Host "[FAIL] $Name - $Why"
  if ($Run) {
    Write-Host "       log: $($Run.Log)"
    ($Run.Text -split "`r?`n" | Select-Object -Last 30) | ForEach-Object { Write-Host "       | $_" }
  }
  $script:failures.Add($Name)
}

function Get-Exceptions([string]$Text) {
  return @($Text -split "`r?`n" | Where-Object { $_ -match 'Exception|Unhandled|SCRIPT ERROR' })
}

Write-Host "Godot:   $Godot"
Write-Host "Project: $Project"
Write-Host "Work:    $work"
Write-Host ""

# ---- 1. Coach self-test: synthetic cases for the coach's rules and the sens advice guardrails ----
$r = Invoke-Godot "coach-selftest" (@("--headless", "--path", $Project, "--") + $sandbox + @("--coach-analyze", $empty, "--coach-selftest"))
$lines = $r.Text -split "`r?`n"
$pass = @($lines | Where-Object { $_ -match '^\s+PASS ' }).Count
$fail = @($lines | Where-Object { $_ -match '^\s+FAIL ' })
$why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($r.Text -notmatch '##### SELF-TEST') { "no SELF-TEST output" } `
       elseif ($fail.Count -gt 0) { "$($fail.Count) case(s) failed: " + ($fail -join "; ").Trim() } elseif ($pass -lt 1) { "no PASS lines" } else { "" }
Report "coach self-test ($pass cases)" ($why -eq "") $why $r

# Optional local AI: tiny offline HTTP/process fixtures, including first download, cancellation and server lifecycle.
# Keep this separate from the aggregate coach checks so a hang or failure always has its own timeout and exit status.
$r = Invoke-Godot "local-model-check" (@("--headless", "--path", $Project, "--") + $sandbox + @("--local-model-check"))
$lines = $r.Text -split "`r?`n"
$pass = @($lines | Where-Object { $_ -match '^\s+PASS local models:' }).Count
$fail = @($lines | Where-Object { $_ -match '^\s+FAIL local models:' })
$why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($fail.Count -gt 0) { "$($fail.Count) case(s) failed" } `
       elseif ($pass -lt 1) { "no local-model PASS lines" } else { "" }
Report "local AI offline fixtures ($pass cases)" ($why -eq "") $why $r

# New 2D games use their own deterministic test driver (never enabled outside --dev).
$gameKinds = @("flash", "audio", "peripheral", "inhibition", "parity", "memory", "rules", "aimpop", "aimsearch", "aimmoving", "chimp", "schulte")
$gameKeys = foreach ($kind in $gameKinds) { foreach ($level in 0..4) { "reactgame:$kind-$level" } }
$r = Invoke-Godot "reaction-games-check" (@("--headless", "--fixed-fps", "60", "--path", $Project, "--") + $sandbox +
    @("--preview-check", "--preview-check-only", ($gameKeys -join ","), "--preview-check-secs", "20", "--reaction-games-autoplay"))
$completed = @($r.Text -split "`r?`n" | Where-Object { $_ -match '^\[reaction-games\] .*: 16 completed, 0 errors,' })
$why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($completed.Count -ne 60) { "$($completed.Count)/60 complete clean rounds" } `
    elseif ($r.Text -notmatch 'RESULT: PASS') { "no passing sweep result" } else { "" }
Report "60 reaction games (16 trials each)" ($why -eq "") $why $r

# Real routine transitions, including every repetition, final callback and saved completion marker.
$r = Invoke-Godot "routine-playback-check" (@("--headless", "--fixed-fps", "120", "--path", $Project, "--") + $sandbox +
    @("--routine-playback-check", "--routine-minutes", "0.01"))
$why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($r.Text -notmatch '\[routine-playback\] RESULT: PASS') { "no passing playback result" } else { "" }
Report "all playable routines advance and complete" ($why -eq "") $why $r

# Movement physics: acceleration, braking, jumping, landing, step-up/down and synthetic-wall collision.
# This battery is deterministic and does not need the optional extracted map set.
$r = Invoke-Godot "movement-check" (@("--headless", "--fixed-fps", "120", "--path", $Project, "--") + $sandbox +
    @("--mode", "counterstrafe", "--movecheck"))
$res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[movecheck\] RESULT:' } | Select-Object -Last 1)
$fails = @($r.Text -split "`r?`n" | Where-Object { $_ -match '\[movecheck\] FAIL' })
$ex = Get-Exceptions $r.Text
$why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res) " + (($fails | Select-Object -First 2) -join "; ") } `
    elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } elseif ($res -notmatch 'RESULT: PASS') { "no PASS result" } else { "" }
$detail = if ($res -match 'RESULT: PASS \((\d+) passed') { " ($($Matches[1]) checks)" } else { "" }
Report "movement and synthetic collision$detail" ($why -eq "") $why $r

# ---- 2. Locale tests: parsers and number formatting in the invariant culture and comma-decimal cultures ----
foreach ($c in @("") + $Cultures) {
  $cArgs = if ($c) { @("--culture", $c) } else { @() }
  $name = if ($c) { $c } else { "invariant" }
  $r = Invoke-Godot "culture-$name" (@("--headless", "--path", $Project, "--") + $sandbox + $cArgs + @("--culture-test"))
  $res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[culture-test\] RESULT:' } | Select-Object -Last 1)
  $why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res)" } elseif ($res -notmatch 'RESULT: PASS') { "no PASS result" } else { "" }
  Report "culture test: $name" ($why -eq "") $why $r
}

# ---- 2b. Sensitivity converter: real screen controls, reverse conversion, osu!, custom yaw, Siege and APPLY ----
$r = Invoke-Godot "converter-ui-check" (@("--headless", "--quit-after", "30", "--path", $Project, "--") + $sandbox +
    @("--screen", "converter", "--converter-check"))
$res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[converter-check\] RESULT:' } | Select-Object -Last 1)
$ex = Get-Exceptions $r.Text
$why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
    elseif ($res -notmatch 'RESULT: PASS') { "no PASS result" } else { "" }
Report "sensitivity converter UI" ($why -eq "") $why $r

# APPLY must really save and reload the trainer's settings. This separate sandbox opts into writes and starts with
# unrelated values that must survive; the normal dev sandbox above still proves that APPLY writes nothing by default.
$persistData = Join-Path $work "converter-persist-data"
$persistValorant = Join-Path $work "converter-persist-valorant"
foreach ($d in @($persistData, $persistValorant)) { New-Item -ItemType Directory -Force $d | Out-Null }
Set-Content -LiteralPath (Join-Path $persistData "settings.json") -NoNewline -Encoding utf8 -Value `
  '{"Language":"es","Volume":0.37,"Dpi":400,"SensOverride":0.1,"UseSensOverride":false,"CheckUpdates":false,"LastSeenVersion":"2.14.0"}'
$r = Invoke-Godot "converter-ui-persistence" (@("--headless", "--quit-after", "30", "--path", $Project, "--") +
    @("--dev", "--data-dir", $persistData, "--valorant-dir", $persistValorant, "--write-data") +
    @("--screen", "converter", "--converter-check"))
$res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[converter-check\] RESULT:' } | Select-Object -Last 1)
$ex = Get-Exceptions $r.Text
$savedSens = try { Get-Content (Join-Path $persistData "settings.json") -Raw | ConvertFrom-Json } catch { $null }
$valorantWritten = @(Get-ChildItem $persistValorant -Recurse -Force -ErrorAction SilentlyContinue)
$why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
    elseif ($res -notmatch 'RESULT: PASS \(14 passed, 0 failed\)') { "no 14-check PASS result" } `
    elseif ($null -eq $savedSens -or -not $savedSens.UseSensOverride -or $savedSens.Dpi -ne 800 -or
        [math]::Abs($savedSens.SensOverride - .629) -gt .00001) { "the applied CUSTOM sensitivity was not persisted" } `
    elseif ($savedSens.Language -ne "es" -or [math]::Abs($savedSens.Volume - .37) -gt .00001 -or $savedSens.CheckUpdates) {
        "an unrelated trainer setting changed"
    } elseif ($valorantWritten.Count -ne 0) { "the VALORANT directory was written" } else { "" }
Report "sensitivity converter persistence (throw-away data)" ($why -eq "") $why $r

# ---- 2c. Guided preparation: real buttons, pause/skip/restart, completion and every source link ----
$r = Invoke-Godot "preparation-ui-check" (@("--headless", "--quit-after", "30", "--path", $Project, "--") + $sandbox +
    @("--screen", "preparation", "--preparation-check"))
$res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[preparation-check\] RESULT:' } | Select-Object -Last 1)
$ex = Get-Exceptions $r.Text
$why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
    elseif ($res -notmatch 'RESULT: PASS \(8 passed, 0 failed\)') { "no 8-check PASS result" } else { "" }
Report "guided hands and mental preparation UI" ($why -eq "") $why $r

# AI Coach: a validated result becomes a real timed playlist (never a network call in this fixture).
$r = Invoke-Godot "aicoach-ui-check" (@("--headless", "--fixed-fps", "60", "--path", $Project, "--") + $sandbox +
    @("--screen", "aicoach", "--fakecoach", "full", "--aicoach-check"))
$res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[aicoach-check\] RESULT:' } | Select-Object -Last 1)
$ex = Get-Exceptions $r.Text
$why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
    elseif ($res -notmatch 'RESULT: PASS \(\d+ checks\)') { "no PASS result" } else { "" }
Report "AI Coach screen creates a timed playlist without duplicating it" ($why -eq "") $why $r

# ---- 3. Bug report: redaction, JSON shape and size limits; then a dry run from the panel (dev runs never send) ----
$r = Invoke-Godot "bugreport-test" (@("--headless", "--path", $Project, "--") + $sandbox + @("--bugreport-test"))
$res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[bugreport-test\] RESULT:' } | Select-Object -Last 1)
$fail = @($r.Text -split "`r?`n" | Where-Object { $_ -match '\[bugreport-test\] FAIL ' })
$why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res) " + ($fail -join "; ") } elseif ($res -notmatch 'RESULT: PASS') { "no PASS result" } else { "" }
Report "bug report test" ($why -eq "") $why $r
$r = Invoke-Godot "bugreport-dryrun" (@("--headless", "--fixed-fps", "120", "--quit-after", "600", "--path", $Project, "--") + $sandbox +
                                      @("--screen", "bugreport", "--bugreport-demo", "--bugreport-answer", "send"))
$lines = $r.Text -split "`r?`n"
$at = [array]::FindIndex($lines, [Predicate[string]]{ param($l) $l -match '\[bug-report\] dev dry run, not sent' })
$body = if ($at -ge 0 -and $at + 1 -lt $lines.Count) { try { $lines[$at + 1] | ConvertFrom-Json } catch { $null } } else { $null }
$ex = Get-Exceptions $r.Text
$why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } elseif ($at -lt 0) { "no dry-run output" } `
       elseif ($null -eq $body -or $body.schema -ne 1 -or -not $body.report.title -or $null -eq $body.app.ram_gb) { "the printed JSON doesn't match the contract" } else { "" }
Report "bug report dry run (nothing sent)" ($why -eq "") $why $r

# ---- 3b. Drill previews: every drill's live demo (menu + agent drills) plays a few seconds, nothing is saved ----
$r = Invoke-Godot "preview-check" (@("--headless", "--fixed-fps", "60", "--path", $Project, "--") + $sandbox + @("--preview-check", "--preview-check-secs", "6"))
$res = ($r.Text -split "`r?`n" | Where-Object { $_ -match '\[preview-check\] RESULT:' } | Select-Object -Last 1)
$ex = Get-Exceptions $r.Text
$why = if ($r.Code -ne 0) { "exit code $($r.Code) ($res)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } elseif ($res -notmatch 'RESULT: PASS') { "no PASS result" } else { "" }
$detail = if ($res -match '\((.+)\)') { " ($($Matches[1]))" } else { "" }
Report "drill previews$detail" ($why -eq "") $why $r

# Angle Clear must drive the preview player out of cover and into real engagements, not merely spawn and time out.
$r = Invoke-Godot "angleclear-preview-check" (@("--headless", "--fixed-fps", "60", "--path", $Project, "--") + $sandbox +
    @("--map", "ascent", "--preview-check", "--preview-check-only", "angleclear", "--preview-check-secs", "12"))
$angleLine = $r.Text -split "`r?`n" | Where-Object { $_ -match '^\[preview-check\] ok\s+angleclear:' } | Select-Object -Last 1
$angleShots = if ($angleLine -match '(\d+) shots') { [int]$Matches[1] } else { 0 }
$ex = Get-Exceptions $r.Text
$why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
    elseif (-not $angleLine) { "no successful Angle Clear preview line" } elseif ($angleShots -lt 1) { "the preview never reached a defender or fired" } `
    elseif ($r.Text -notmatch '\[preview-check\] RESULT: PASS') { "no passing sweep result" } else { "" }
Report "Angle Clear preview reaches defenders and fires ($angleShots shots)" ($why -eq "") $why $r

# ---- 4. Smoke test: each drill runs 5 s with the simulated player, then its telemetry must load in the coach ----
if (-not $SkipSmoke) {
  foreach ($m in $Modes) {
    # 3 s countdown + 5 s run = 8 s = 960 fixed frames; quit after 1500 frames (12.5 s of game time).
    $r = Invoke-Godot "smoke-$m" (@("--headless", "--fixed-fps", "120", "--quit-after", "1500", "--path", $Project, "--") + $sandbox +
                                  @("--mode", $m, "--simaim", "good", "--duration", "5", "--telemetry-out", $tel))
    $safe = $m -replace '[:\/*?"<>|]', '-'   # telemetry file names replace ':' (agent drills) with '-'
    $vtt = @(Get-ChildItem $tel -Filter "*_$safe.vtt" -ErrorAction SilentlyContinue)
    $ex = Get-Exceptions $r.Text
    $why = if ($r.TimedOut) { "timed out after $TimeoutSec s" } elseif ($r.Code -ne 0) { "exit code $($r.Code)" } `
           elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } elseif ($vtt.Count -eq 0) { "no telemetry written (the run didn't finish)" } else { "" }
    Report "smoke: $m" ($why -eq "") $why $r
  }
  $r = Invoke-Godot "coach-analyze-smoke" (@("--headless", "--path", $Project, "--") + $sandbox + @("--coach-analyze", $tel, "--brief", "--insights"))
  $analysed = @($r.Text -split "`r?`n" | Where-Object { $_ -match '^=== .*\.vtt\s+mode=' }).Count
  $files = @(Get-ChildItem $tel -Filter "*.vtt").Count
  $ex = Get-Exceptions $r.Text
  $why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($r.Text -match 'unreadable') { "a telemetry file was unreadable" } `
         elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } elseif ($analysed -ne $files) { "analysed $analysed of $files runs" } else { "" }
  Report "coach analysis of $files smoke runs" ($why -eq "") $why $r

  # 3D Rewind sidecars (.vtr) of the smoke runs: present for every 3D drill, 60 Hz player track, one PlayerShot per shot,
  # BotDie >= kills, monotonic time, < 0.5 MB per 120 s.
  $r = Invoke-Godot "replay-check-smoke" (@("--headless", "--path", $Project, "--") + $sandbox + @("--coach-analyze", $tel, "--brief", "--replay-check"))
  $rl = @($r.Text -split "`r?`n" | Where-Object { $_ -match '^\s+replay-check: (PASS|FAIL|SKIP)' })
  $rf = @($rl | Where-Object { $_ -match 'replay-check: FAIL' })
  $vtr = @(Get-ChildItem $tel -Filter "*.vtr").Count
  $ex = Get-Exceptions $r.Text
  $why = if ($r.Code -ne 0) { "exit code $($r.Code)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
         elseif ($rl.Count -ne $files) { "checked $($rl.Count) of $files runs" } elseif ($rf.Count -gt 0) { "$($rf.Count) run(s) failed: " + ($rf -join "; ").Trim() } else { "" }
  Report "3D Rewind sidecars of $files smoke runs ($vtr .vtr)" ($why -eq "") $why $r
}

# ---- 4b. Rewind insights: each flawed simulated player must produce many moments of its own problem, the good one few ----
if (-not $SkipSmoke) {
  $insRuns = @(
    @{ Mode = "flick"; Sim = "good" }, @{ Mode = "flick"; Sim = "overshoot"; Code = "OVERFLICK" }, @{ Mode = "flick"; Sim = "premature"; Code = "PREMATURE" },
    @{ Mode = "flick"; Sim = "hesitate"; Code = "HESITATE" }, @{ Mode = "peek"; Sim = "good" }, @{ Mode = "peek"; Sim = "lowxhair"; Code = "XHAIR_LOW" }
  )
  $counts = @{}
  foreach ($x in $insRuns) {
    $key = "$($x.Mode)-$($x.Sim)"
    $dir = Join-Path $work "insights\$key"
    New-Item -ItemType Directory -Force $dir | Out-Null
    # Peek targets spend part of each round behind cover: 16 s can produce fewer than three valid encounters.
    # Keep the same minimum evidence/rate assertions, use a longer sample and compare the same initial random seed.
    $seconds = if ($x.Mode -eq "peek") { "40" } else { "16" }
    $frames = if ($x.Mode -eq "peek") { "6000" } else { "2900" }
    $fixture = if ($x.Mode -eq "peek") { @("--seed", "20261110") } else { @() }
    $r = Invoke-Godot "insights-run-$key" (@("--headless", "--fixed-fps", "120", "--quit-after", $frames, "--path", $Project, "--") + $sandbox +
                                           @("--mode", $x.Mode, "--simaim", $x.Sim, "--duration", $seconds, "--telemetry-out", $dir) + $fixture)
    $a = Invoke-Godot "insights-analyze-$key" (@("--headless", "--path", $Project, "--") + $sandbox + @("--coach-analyze", $dir, "--brief", "--insights"))
    $c = @{}
    $line = ($a.Text -split "`r?`n" | Where-Object { $_ -match '^\s+moment-counts:' } | Select-Object -First 1)
    if ($line) { foreach ($m in [regex]::Matches($line, '([A-Z_]+)=(\d+)')) { $c[$m.Groups[1].Value] = [int]$m.Groups[2].Value } }
    $trials = if ($a.Text -match 'insights \(\d+ ms\): trials=(\d+)') { [int]$Matches[1] } else { 0 }
    $c["_trials"] = [math]::Max(1, $trials)
    $counts[$key] = $c
    $ttk = ($a.Text -split "`r?`n" | Where-Object { $_ -match '^\s+ttk: n=(\d+).* sum=([\d.]+) total=([\d.]+)' } | Select-Object -First 1)
    $ex = Get-Exceptions ($r.Text + $a.Text)
    $why = if ($r.Code -ne 0 -or $a.Code -ne 0) { "exit code $($r.Code)/$($a.Code)" } elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
           elseif (-not $line) { "no insights output" } else { "" }
    if ($why -eq "" -and $x.Mode -eq "flick") {
      # The time-to-hit split: every engagement's timestamps in order (appear ≤ onset ≤ flick end ≤ on target ≤ hit), and
      # the sum of the part medians near the median total (medians of a mixed sample needn't add up exactly: ±40%).
      if ($ttk -match 'ttk: n=(\d+).* sum=([\d.]+) total=([\d.]+) trials=(\d+) unordered=(\d+)') {
        $sum = [double]$Matches[2]; $tot = [double]$Matches[3]
        if ([int]$Matches[1] -lt 5) { $why = "too few hits for the ttk split: $($ttk.Trim())" }
        elseif ([int]$Matches[5] -gt 0) { $why = "ttk split out of order in $($Matches[5]) engagements: $($ttk.Trim())" }
        elseif ([math]::Abs($sum - $tot) -gt 0.4 * $tot) { $why = "ttk split far from the total: $($ttk.Trim())" }
      } else { $why = "no ttk breakdown" }
    }
    if ($why -eq "" -and $x.Code) {
      # Per engagement: the flaw shows in at least 40% of them, and at most half as often for the good player.
      $g = $counts["$($x.Mode)-good"]
      $n = [int]$c[$x.Code]; $good = [int]$g[$x.Code]
      $rate = $n / $c["_trials"]; $goodRate = $good / $g["_trials"]
      if ($n -lt 3 -or $rate -lt 0.4 -or $goodRate -gt 0.5 * $rate) { $why = "$($x.Code): $n moments in $($c["_trials"]) engagements vs $good in $($g["_trials"]) for the good player" }
    }
    $detail = if ($x.Code) { " ($($x.Code)=$([int]$c[$x.Code]), good=$([int]$counts["$($x.Mode)-good"][$x.Code]))" } else { "" }
    Report "insights: $key$detail" ($why -eq "") $why $a
  }
}

# ---- 4c. Keybinds: every bound action must reach the session as real input (movement, fire, reload and the
# 1 / 2 / 3 weapon slots, whose magazines must survive a round trip). The test quits with its failure count. ----
function Test-Keybinds([string]$Label, [string]$Name, [string[]]$ModeArgs, [switch]$ExpectSlots) {
  $r = Invoke-Godot "keybind-$Label" (@("--headless", "--fixed-fps", "120", "--quit-after", "9000", "--path", $Project, "--") + $sandbox + $ModeArgs)
  $lines = $r.Text -split "`r?`n"
  $res = ($lines | Where-Object { $_ -match '\[keybind-test\] RESULT: ' } | Select-Object -First 1)
  $fails = @($lines | Where-Object { $_ -match '\[keybind-test\] FAIL' })
  $slots = @($lines | Where-Object { $_ -match '\[keybind-test\] PASS .* draws the big gun' })
  $ex = Get-Exceptions $r.Text
  $why = if ($r.TimedOut) { "timed out after $TimeoutSec s" } elseif (-not $res) { "no RESULT line" } `
         elseif ($r.Code -ne 0) { "$($fails.Count) failed: " + (($fails | Select-Object -First 2) -join "; ") } `
         elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } `
         elseif ($ExpectSlots -and $slots.Count -eq 0) { "the 1 / 2 / 3 weapon slots were skipped" } else { "" }
  $detail = if ($res -match 'RESULT: PASS \((\d+) passed') { " ($($Matches[1]) checks)" } else { "" }
  Report "keybinds: $Name$detail" ($why -eq "") $why $r
}

if (-not $SkipSmoke) {
  Test-Keybinds "flick" "flick" @("--mode", "flick", "--keybind-test") -ExpectSlots
  Test-Keybinds "deathmatch" "deathmatch" @("--mode", "deathmatch", "--keybind-test") -ExpectSlots
  # A pistol in hand (the menu's weapon picker): 1 still draws the big rifle and 2 the drill's own pistol.
  $settingsFile = Join-Path $data "settings.json"
  Set-Content -LiteralPath $settingsFile -Value '{"WeaponOverride":0,"CheckUpdates":false}' -NoNewline -Encoding utf8
  Test-Keybinds "peek-pistol" "peek with a pistol in hand" @("--mode", "peek", "--keybind-test") -ExpectSlots
  Remove-Item -LiteralPath $settingsFile -Force -ErrorAction SilentlyContinue
}

# ---- 4b. A dev run must not rewrite an existing settings.json (startup Reimport used to save before read-only) ----
$settingsFile = Join-Path $data "settings.json"
Set-Content -LiteralPath $settingsFile -Value '{"Language":"es","CheckUpdates":false}' -NoNewline -Encoding utf8
$before = (Get-FileHash $settingsFile).Hash
$r = Invoke-Godot "dev-readonly-settings" (@("--headless", "--quit-after", "90", "--path", $Project, "--") + $sandbox)
$after = (Get-FileHash $settingsFile).Hash
$lang = ($r.Text -split "`r?`n" | Where-Object { $_ -match '; language (\w+);' } | Select-Object -First 1)
Report "dev run kept settings.json and read its language" ($before -eq $after -and $lang -match 'language es') `
  ("settings changed: $($before -ne $after); $lang") $r
Remove-Item -LiteralPath $settingsFile -Force -ErrorAction SilentlyContinue

# ---- 4d. The update offer: KEEP PLAYING closes the modal (the download itself stays on; --update-test fakes the release) ----
$r = Invoke-Godot "update-offer-keep" (@("--headless", "--quit-after", "400", "--path", $Project, "--") + $sandbox +
                                  @("--update-test", "9.9.9", "--update-offer-answer", "keep"))
$lines = $r.Text -split "`r?`n"
$kept = @($lines | Where-Object { $_ -match 'Updates: 9\.9\.9 offered, KEEP PLAYING' }).Count -gt 0
$now = @($lines | Where-Object { $_ -match 'Updates: 9\.9\.9 offered, UPDATE NOW' }).Count -gt 0
$ex = Get-Exceptions $r.Text
$why = if ($r.TimedOut) { "timed out after $TimeoutSec s" } elseif ($r.Code -ne 0) { "exit code $($r.Code)" } `
       elseif ($ex.Count -gt 0) { "exception: $($ex[0].Trim())" } elseif (-not $kept) { "KEEP PLAYING didn't close the offer" } `
       elseif ($now) { "the offer also answered UPDATE NOW" } else { "" }
Report "update offer: KEEP PLAYING" ($why -eq "") $why $r

# ---- 5. Dev runs must never write user data ----
$written = @(Get-ChildItem $data -Recurse -File -ErrorAction SilentlyContinue)
Report "dev runs wrote no data" ($written.Count -eq 0) ("wrote: " + (($written | ForEach-Object { $_.FullName.Substring($data.Length) }) -join ", ")) $null

Write-Host ""
if ($failures.Count -eq 0) {
  Write-Host "All checks passed."
  if ($keepLogs) { Write-Host "Logs: $LogDir" }
  Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
} else {
  Write-Host "$($failures.Count) check(s) failed: $($failures -join ', ')"
  Write-Host "Logs: $LogDir"
}
exit $failures.Count
