[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$Destination,
  [string]$SetupPath = "dist-release-2.17.0-itchio\CA-VAL-AIM-2.17.0-Setup.exe"
)
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
function RepoPath([string]$path) {
  if ([System.IO.Path]::IsPathRooted($path)) { return [System.IO.Path]::GetFullPath($path) }
  return [System.IO.Path]::GetFullPath((Join-Path $root $path))
}
$setup = RepoPath $SetupPath
$campaignVerificationPath = RepoPath 'dist-store\campaign\verification.json'
if (-not (Test-Path -LiteralPath $campaignVerificationPath -PathType Leaf)) {
  throw 'Campaign verification.json is missing; build and visually review all five videos first'
}
$campaignVerification = Get-Content -LiteralPath $campaignVerificationPath -Raw | ConvertFrom-Json
$campaignConfig = Get-Content -LiteralPath (RepoPath 'tools\media\shorts_campaign.json') -Raw | ConvertFrom-Json
if ($campaignConfig.videos.Count -ne 5 -or @($campaignVerification.videos).Count -ne 5 -or
    $campaignVerification.all_passed -ne $true -or $campaignVerification.visual_review -ne 'completed') {
  throw 'Campaign is not fully verified and visually reviewed; refusing to package stale or rejected media'
}
$campaignRequired = @()
foreach ($video in $campaignConfig.videos) {
  $result = @($campaignVerification.videos | Where-Object { $_.id -eq $video.id })
  if ($result.Count -ne 1 -or $result[0].all_passed -ne $true) {
    throw "Campaign video is not independently verified: $($video.id)"
  }
  $stem = [System.IO.Path]::GetFileNameWithoutExtension($video.filename)
  $campaignRequired += RepoPath "dist-store\campaign\$($video.filename)"
  $campaignRequired += RepoPath "dist-store\campaign\$stem.srt"
}
foreach ($name in @('campaign-plan.md', 'verification.md', 'verification.json')) {
  $campaignRequired += RepoPath "dist-store\campaign\$name"
}
$youtubeRequired = @(
  'CA-VAL-AIM-youtube-thumbnail.png',
  'CA-VAL-AIM-youtube-title.txt',
  'CA-VAL-AIM-youtube-description.txt',
  'CA-VAL-AIM-youtube-upload-guide.md',
  'CA-VAL-AIM-youtube-thumbnail-design.md'
) | ForEach-Object { RepoPath "dist-store\$_" }
$required = @(
  $setup,
  (RepoPath 'dist-store\CA-VAL-AIM-trailer.mp4'),
  (RepoPath 'dist-store\CA-VAL-AIM-cover.png'),
  (RepoPath 'dist-store\CA-VAL-AIM-itchio-publishing-guide.docx')
) + $campaignRequired + $youtubeRequired
foreach ($file in $required) {
  if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Required delivery file is missing: $file" }
}
foreach ($video in $campaignConfig.videos) {
  $result = @($campaignVerification.videos | Where-Object { $_.id -eq $video.id })[0]
  $stem = [System.IO.Path]::GetFileNameWithoutExtension($video.filename)
  $mediaPath = RepoPath "dist-store\campaign\$($video.filename)"
  $srtPath = RepoPath "dist-store\campaign\$stem.srt"
  if ([string]::IsNullOrWhiteSpace([string]$result.sha256) -or [string]::IsNullOrWhiteSpace([string]$result.srt_sha256)) {
    throw "Campaign verification lacks reviewed SHA-256 bindings: $($video.id)"
  }
  $mediaHash = (Get-FileHash -LiteralPath $mediaPath -Algorithm SHA256).Hash.ToLowerInvariant()
  $srtHash = (Get-FileHash -LiteralPath $srtPath -Algorithm SHA256).Hash.ToLowerInvariant()
  if ($mediaHash -ne ([string]$result.sha256).ToLowerInvariant() -or
      $srtHash -ne ([string]$result.srt_sha256).ToLowerInvariant()) {
    throw "Campaign media differs from the visually reviewed SHA-256 bytes: $($video.id)"
  }
}
$verificationTime = (Get-Item -LiteralPath $campaignVerificationPath).LastWriteTime
$freshnessInputs = @((RepoPath 'tools\media\shorts_campaign.json'), (RepoPath 'tools\media\shorts_build.py')) +
  @($campaignRequired | Where-Object { $_ -match '\.(mp4|srt)$' })
foreach ($file in $freshnessInputs) {
  if ((Get-Item -LiteralPath $file).LastWriteTime -gt $verificationTime) {
    throw "Campaign output changed after verification and must be rebuilt/reviewed: $file"
  }
}
$gallery = Get-ChildItem -LiteralPath (RepoPath 'docs\screenshots\v2.17') -Filter '*.jpg' -File | Sort-Object Name
if ($gallery.Count -ne 12) { throw "Expected 12 gallery JPEGs, found $($gallery.Count)" }
foreach ($image in $gallery) {
  if ($image.Length -lt 10000 -or $image.Length -gt 400000) { throw "Unexpected gallery JPEG size: $($image.Name)" }
}
$dest = [System.IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $dest) {
  $existing = @(Get-ChildItem -LiteralPath $dest -Force -ErrorAction SilentlyContinue)
  if ($existing.Count -ne 0) { throw "Destination must be empty so rejected media cannot survive: $dest" }
}
$galleryDest = Join-Path $dest 'Gallery'
$campaignDest = Join-Path $dest 'Campaign'
New-Item -ItemType Directory -Force $dest, $galleryDest, $campaignDest | Out-Null
$files = @{
  $setup = (Join-Path $dest 'CA-VAL-AIM-2.17.0-Setup.exe')
  (RepoPath 'dist-store\CA-VAL-AIM-trailer.mp4') = (Join-Path $dest 'CA-VAL-AIM-trailer.mp4')
  (RepoPath 'dist-store\CA-VAL-AIM-cover.png') = (Join-Path $dest 'CA-VAL-AIM-cover.png')
  (RepoPath 'dist-store\CA-VAL-AIM-itchio-publishing-guide.docx') = (Join-Path $dest 'CA-VAL-AIM-itchio-publishing-guide.docx')
  (RepoPath 'dist-store\subtitles_af_heart.srt') = (Join-Path $dest 'CA-VAL-AIM-trailer.en.srt')
}
foreach ($source in $files.Keys) {
  if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Delivery source is missing: $source" }
  Copy-Item -LiteralPath $source -Destination $files[$source] -Force
}
foreach ($source in $youtubeRequired) {
  Copy-Item -LiteralPath $source -Destination (Join-Path $dest ([System.IO.Path]::GetFileName($source))) -Force
}
foreach ($image in $gallery) { Copy-Item -LiteralPath $image.FullName -Destination (Join-Path $galleryDest $image.Name) -Force }
foreach ($source in $campaignRequired) {
  Copy-Item -LiteralPath $source -Destination (Join-Path $campaignDest ([System.IO.Path]::GetFileName($source))) -Force
}
$contents = @'
CA-VAL-AIM 2.17.0 — itch.io delivery folder

CA-VAL-AIM-2.17.0-Setup.exe       Windows installer
CA-VAL-AIM-trailer.mp4            64.45 s, 1920x1080, 60 fps, English narration and subtitles
CA-VAL-AIM-trailer.en.srt         Optional English subtitle sidecar
CA-VAL-AIM-cover.png              630x500 itch.io cover
Gallery\                         12 real 1280x720 JPEG screenshots
Campaign\                       Five verified 20 s MP4s, English SRTs, campaign plan and verification reports
CA-VAL-AIM-itchio-publishing-guide.docx  Paste-ready store fields and publishing checklist
CA-VAL-AIM-youtube-thumbnail.png    1280x720 YouTube thumbnail with the approved real flick
CA-VAL-AIM-youtube-description.txt  Title, overview, links, chapters and hashtags
CA-VAL-AIM-youtube-upload-guide.md  Upload checklist and tags (manual action only)
SHA256SUMS.txt                    SHA-256 for every delivered file except this checksum list itself

Start in Draft. Do not publish until the final build, media, links and fields have been reviewed.
Support: ca.next.project@gmail.com (never send passwords or API keys).
'@
[System.IO.File]::WriteAllText((Join-Path $dest 'CONTENTS.txt'), $contents, [System.Text.UTF8Encoding]::new($false))
$sumPath = Join-Path $dest 'SHA256SUMS.txt'
if (Test-Path -LiteralPath $sumPath) { Remove-Item -LiteralPath $sumPath -Force }
$delivered = Get-ChildItem -LiteralPath $dest -Recurse -File | Sort-Object FullName
$lines = foreach ($file in $delivered) {
  $relative = $file.FullName.Substring($dest.Length).TrimStart('\').Replace('\', '/')
  $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
  "$hash  $relative"
}
[System.IO.File]::WriteAllLines($sumPath, $lines, [System.Text.UTF8Encoding]::new($false))
foreach ($line in [System.IO.File]::ReadAllLines($sumPath)) {
  $expected = $line.Substring(0, 64)
  $relative = $line.Substring(66).Replace('/', '\')
  $actual = (Get-FileHash -LiteralPath (Join-Path $dest $relative) -Algorithm SHA256).Hash.ToLowerInvariant()
  if ($actual -ne $expected) { throw "Checksum verification failed: $relative" }
}
$forbidden = Get-ChildItem -LiteralPath $dest -Recurse -File | Where-Object {
  $_.Extension -eq '.gguf' -or $_.Name.EndsWith('.part') -or $_.FullName.Contains('\local-ai\')
}
if ($forbidden) { throw "Optional local AI payloads must not be in the delivery: $($forbidden[0].FullName)" }
Write-Host "itch.io folder ready: $dest"
Write-Host "Files: $($delivered.Count + 1) including SHA256SUMS.txt; checksums verified. No upload or publish action was performed."
