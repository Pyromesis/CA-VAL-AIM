# Contributing to CA-VAL-AIM

Thanks for helping with CA-VAL-AIM! Bug reports, drill ideas, tuning data and code are welcome through GitHub or `ca.next.project@gmail.com` (never include passwords or API keys).

## Project rules

1. **Never touch the game.** CA-VAL-AIM reads VALORANT's config files (`%LOCALAPPDATA%\VALORANT\Saved\Config`)
   read-only. It never reads or writes VALORANT's memory, never injects anything, never automates or simulates input for
   the game and never interacts with the VALORANT process.
2. **Keep the repository free of Riot assets.** Do not commit extracted map geometry, minimaps, art, models, textures,
   sounds or other Riot IP. The release packages include an optional `maps/` folder with extracted map data for
   interoperability; that folder is git-ignored and is not part of the source repository. See `NOTICE` and
   `CaValAim/CREDITS.md`.
3. **Dev runs never write user data.** Anything started with `--dev` must not write settings, stats or telemetry to the
   player's data folder (`%APPDATA%\CA-VAL-AIM`). Tests that need saving use `--dev --data-dir <temp folder>
   --write-data`.
4. **Nothing leaves the PC on its own** except the optional update check/download from this project's GitHub Releases.
   There is no analytics, telemetry upload, in-app bug relay or Discord integration. Explicit external links, email,
   local-model downloads and opt-in AI analysis are separate user actions. Hosted AI may send the documented aggregate
   request to the selected NVIDIA/OpenAI/xAI/Anthropic/Google endpoint, never raw frames, replays, account data or
   VALORANT configuration. UI-entered keys have independent per-user DPAPI ciphertexts; environment fallbacks are
   session-only and keys never belong in source or logs. Local GGUF/runtime downloads are explicit, hash-verified and
   must stay in the git-ignored, release-excluded `local-ai` folder.
5. **Stay compatible.** Settings and stats files from older versions must keep loading. If that is impossible, it is a
   MAJOR version.

## Prerequisites

- **Windows 10 or 11, 64-bit.**
- **Godot 4.7.2 .NET** from <https://godotengine.org/download/archive/4.7.2-stable/>. Unzip it into `tools\godot\` or set
  the `GODOT` environment variable to the `..._console.exe`.
- **.NET 8 SDK** (or newer): <https://dotnet.microsoft.com/download/dotnet/8.0>.
- Optional local AI payloads are never prerequisites and must never enter Git or release staging. The release script rejects `*.gguf`, `*.part` and `local-ai` content.
- For release builds only: the Godot 4.7.2 .NET **export templates** and **Inno Setup 6**
  (<https://jrsoftware.org/isdl.php>, or unpacked into `tools\innosetup\`).

## Build, run and export

From the repository root in PowerShell:

```powershell
dotnet build CaValAim\CaValAim.csproj           # compile the C# code
& $env:GODOT --headless --path CaValAim --import  # first time and after adding assets
& $env:GODOT --path CaValAim -- --dev             # run it (windowed, never saves anything)
& $env:GODOT -e --path CaValAim                   # or open the editor
```

Godot's own options go **before** `--`; CA-VAL-AIM's options go **after** it:

```powershell
& $env:GODOT --path CaValAim -- --dev --mode flick --tier 2
```

Useful dev flags:

| Flag | What it does |
|---|---|
| `--dev` | Dev mode: no writes to the real data folder, extra tools and debug output. |
| `--data-dir <dir>` | Uses this folder instead of `%APPDATA%\CA-VAL-AIM` (add `--write-data` to save). |
| `--lang es` | Spanish UI for this run. |
| `--map <name>` | Starts a map directly (dev). |
| `--rifle vandal\|phantom` | Selects the primary rifle for this run. |
| `--maps-dir <dir>` | Also looks for `maps/<key>/` (and the minimaps) in `<dir>`: test a freshly built map set (`tools/mapgen`). |
| `--print-licenses <file>` | Writes the third-party notices and exits. |

Run `tools\selftest.ps1` for the automated checks. The test tools and dev flags are documented in
[`CaValAim/docs/`](CaValAim/docs/).

## Project layout

```
CaValAim/         the Godot project
  src/Main.cs            app root: settings, VALORANT import, screen switching
  src/Core/              app info, paths, updates, logging, boot
  src/Game/              movement, collision, weapons, replay
  src/Maps/              map data and blockouts
  src/UI/                menu, settings, coach, HUD, dialogs
  assets/                CC0 art, audio and the 13 minimaps
  docs/                  design notes and specifications
installer/               Inno Setup script
tools/                   build, test and release scripts
maps/                    optional extracted geometry (release only, git-ignored)
```

## Release process

Releases are built on Windows and published manually:

1. Set the version in `CaValAim/project.godot` (`application/config/version`) and add a `CHANGELOG.md` section.
2. Build and test the C# code, then export the Windows .NET build.
3. Stage the exported app (`-Stage app` writes `LICENSE.txt`, `NOTICE.txt` and `THIRD-PARTY-NOTICES.txt` beside it)
   and copy the full `maps/` folder next to it.
4. Build `CA-VAL-AIM-<version>-Setup.exe` with Inno Setup (`tools\build-release.ps1 -SkipPortable`).
5. Generate `SHA256SUMS.txt` and publish a GitHub Release with the installer and the checksums, then push the tag.

**Every release ships all 13 maps**, and the tooling enforces it: `tools\build-release.ps1` checks the map set (13
folders with `collision.json` and their GLBs, at least 1 GB) before it starts, copies it into the installer's staging
folder, verifies the copy and aborts if anything is missing (`-AllowNoMaps` exists for local experiments only).
`installer\CA-VAL-AIM.iss` refuses to compile without `maps\`, so a map-less installer cannot be produced by accident.

The set is 2.3 GB, git-ignored, and kept as `maps.zip` in the **current release** (2.3 GB of folders,
752 MB zipped, `maps/<key>/` at the archive root). The Release workflow downloads and unpacks it when the checkout has
no `dist-maps\maps`, so a tag push builds the full installer; if the download or the 13-map check fails the job stops
and nothing is published. When the map set changes, rebuild the archive and replace the asset:

```powershell
tar.exe -a -c -f dist-maps\maps.zip -C dist-maps maps
gh release upload v2.17.0 dist-maps\maps.zip --clobber
```

Since 1.17.0 releases publish **only the installer**: no `-Portable.zip`. `build-release.ps1` without `-SkipPortable`
still builds one for local use, and the in-app updater still handles portable copies (it swaps the running exe in
place, keeping its file name). A portable copy only updates
itself if a release carries a `-Portable.zip`; otherwise it shows the update and opens the release page.

**Names.** The product name in the app, the installer and the exe's version resource is
**CA-VAL-AIM**, and the executable is `CA-VAL-AIM.exe` (`CA-VAL-AIM.pck` next to it). Internal names follow it:

- **The C# namespace and assembly are `CaValAim`**, the project is `CaValAim/CaValAim.csproj`, and the exported data
  folder is `data_CaValAim_windows_x86_64` (the export names it after the assembly).
- **The data folders move to `%APPDATA%\CA-VAL-AIM`** (settings, stats, telemetry) and
  `%APPDATA%\Godot\app_userdata\CA-VAL-AIM` (logs, shader cache; `config/custom_user_dir_name` in `project.godot`).
- **The installer's AppId GUID never changes** (that is what makes Setup an upgrade instead of a second copy); the
  script is `installer/CA-VAL-AIM.iss`.
- **Release files use the `CA-VAL-AIM-<version>-...` prefix** (`UpdateAssets.ReleasePrefix` in
  `src/Core/UpdateCheck.cs`, `$AssetPrefix` in `tools/build-release.ps1`, `AssetPrefix` in `installer/CA-VAL-AIM.iss`).
  The GitHub repository is `Pyromesis/CA-VAL-AIM`; release downloads use that path.

## Code signing

This project is not code-signed. Windows SmartScreen may warn about new downloads; publish SHA-256 checksums in
`SHA256SUMS.txt` so players can verify their download. Do not enable the upstream SignPath configuration unless you
operate your own signing project.

## License and attribution

By contributing, you agree that your changes are licensed under the GNU GPL v3 or later, like the rest of the project.
See `LICENSE` and `NOTICE`. Do not remove the original copyright notice or the GPL terms: this project is a modified
version of **ValTrainer** (<https://github.com/idoraz1/ValTrainer>), copyright (C) 2026 ValTrainer contributors, also
GPL-3.0-or-later, and those notices are required by the license. Keep the full corresponding source public: every
binary release must come with the source of the same version.
