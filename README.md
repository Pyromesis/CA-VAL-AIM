<p align="center">
  <img src="CaValAim/icon.png" width="104" alt="CA-VAL-AIM icon">
</p>

<h1 align="center">CA-VAL-AIM</h1>

<p align="center">
  <b>Aim, movement and utility trainer for VALORANT players.</b><br>
  Import your VALORANT settings, train against bots at your level,<br>
  and use the coach's feedback to plan your next round.
</p>

<p align="center">
  <a href="https://github.com/Pyromesis/CA-VAL-AIM/releases/latest"><img src="https://img.shields.io/github/v/release/Pyromesis/CA-VAL-AIM?sort=semver&amp;display_name=tag&amp;label=download&amp;style=for-the-badge" alt="Download the latest stable release"></a>
  <a href="https://github.com/Pyromesis/CA-VAL-AIM/releases"><img src="https://img.shields.io/github/downloads/Pyromesis/CA-VAL-AIM/total?style=for-the-badge" alt="Total downloads"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0--or--later-blue?style=for-the-badge" alt="License: GPL-3.0-or-later"></a>
</p>

<p align="center"><sub>Windows 10/11 · free and open source · fan-made, not affiliated with Riot Games</sub></p>

<p align="center"><sub><a href="#download">Download</a> · <a href="#screenshots">Screenshots</a> · <a href="#drills">Drills</a> · <a href="#sensitivity-and-warm-up">Sensitivity</a> · <a href="#aim-coach">Aim coach</a> · <a href="#building-from-source">Build</a> · <a href="CHANGELOG.es.md">Cambios en español</a></sub></p>

<img src="docs/screenshots/18-flicks-4k.jpg" alt="Head Flicks gameplay at 4K on Ultra quality (daylight over black walls and floor): white target ball, score/timer HUD and the optional FPS + ms readout" width="100%">

| **413 drills** | **13 maps** | **29 agents** | **8 skills** |
|:---:|:---:|:---:|:---:|
| Aim, reaction minigames, movement, utility and recoil | Real extracted geometry and minimaps | Signature, role, Lock-In and Voltaic routines | Ranked by a coach that explains the fix |

## Download

[**Download v2.17.0 for Windows**](https://github.com/Pyromesis/CA-VAL-AIM/releases/download/v2.17.0/CA-VAL-AIM-2.17.0-Setup.exe) · [Latest stable release](https://github.com/Pyromesis/CA-VAL-AIM/releases/latest) · [SHA-256 for v2.17.0](https://github.com/Pyromesis/CA-VAL-AIM/releases/download/v2.17.0/SHA256SUMS.txt) · [Release notes](CHANGELOG.md)

| File | What it does |
|---|---|
| `CA-VAL-AIM-<version>-Setup.exe` | Installs CA-VAL-AIM for all users in `C:\Program Files\CA-VAL-AIM` (Windows asks for administrator permission), with Start-menu shortcuts and an uninstaller. The full map set is included. |

- **About 700 MB**, mostly the extracted map geometry. Windows 10/11, 64-bit; nothing else to install (.NET is bundled).
- Verify it against the release's `SHA256SUMS.txt`. The in-app updater verifies every download the same way.
- A portable copy is not published as a release download; build one with `tools/build-release.ps1` (see [CONTRIBUTING.md](CONTRIBUTING.md)).

| System | |
|---|---|
| **OS** | Windows 10 (1607+) or Windows 11, 64-bit |
| **GPU** | Vulkan or Direct3D 12 for full graphics; older GPUs, virtual machines and remote desktop switch to OpenGL / Direct3D 11 |
| **Disk** | About 3.3 GB with the full map set |
| **VALORANT** | Optional: without it, CA-VAL-AIM uses VALORANT's defaults and you set your sensitivity in Settings |

### Updates

CA-VAL-AIM updates itself. It checks at startup and every 6 hours, downloads in the background and installs only what matches the published hash.

```mermaid
flowchart LR
    A["Startup + every 6 h"] --> B["Ask GitHub<br/>for the latest release"]
    B --> C["Download in background"]
    C --> D{"SHA-256<br/>matches?"}
    D -->|yes| E["RESTART TO UPDATE"]
    D -->|no| F["Delete and retry"]
    F -->|still failing| G["Open the release page"]
    E --> H["Installs at restart<br/>never mid-drill"]
```

- **UPDATE NOW** downloads, verifies and restarts into the new version.
- **KEEP PLAYING** lets you train while it downloads: the window closes, the strip under the header shows the progress and offers the restart, and nothing is installed until you restart.
- **SKIP THIS VERSION** hides that release's prompt. The footer's **CHECK FOR UPDATES** control does the same on demand and turns into **RESTART TO UPDATE** once the file is verified.
- Settings, stats, maps and recordings are kept. Turn automatic checks off in Settings → About and the app only goes online when you ask.

<details>
<summary><b>Names and locations</b></summary>

The product is **CA-VAL-AIM** everywhere: window, menu, installer, shortcuts, executable, settings folder and source code.

| What | Location |
|---|---|
| Release downloads | `CA-VAL-AIM-<version>-Setup.exe` |
| Settings, stats and recordings | `%APPDATA%\CA-VAL-AIM` |
| Logs and shader cache | `%APPDATA%\Godot\app_userdata\CA-VAL-AIM` |
| GitHub repository | `Pyromesis/CA-VAL-AIM` |
| Install folder | `C:\Program Files\CA-VAL-AIM`; `/CURRENTUSER` keeps a per-user copy in `%LOCALAPPDATA%\Programs`. |

</details>

## Screenshots

Select English or Spanish in Settings. Every capture below is 3840×2160 (4K) on Ultra quality; gameplay shots use daytime lighting over black walls and floor, with white targets. See the [screenshot gallery](docs/screenshots).

| | |
|---|---|
| <img src="docs/screenshots/19-countdown-4k.jpg" alt="Drill countdown over the black-walled range in daylight, instructions above a clear crosshair" width="100%"> **Countdown and HUD:** drill instructions above the crosshair, with health and shield in the lower corners and the optional FPS + ms readout up top. | <img src="docs/screenshots/24-results-4k.jpg" alt="Full-screen results with score, rank, accuracy, practice points and coaching advice" width="100%"> **Full-screen results:** your metrics, coach review and replay actions in one view. |
| <img src="docs/screenshots/27-menu-4k.jpg" alt="Main menu and drill library at 4K, with search" width="100%"> **Library search:** filter drills as you type and star the ones you want to keep. | <img src="docs/screenshots/36-favorites-4k.jpg" alt="Favorites at 4K" width="100%"> **Favorites:** saved tasks, routines and playlists together, with search. |
| <img src="docs/screenshots/28-coach-4k.jpg" alt="Aim coach at 4K" width="100%"> **Aim coach:** your estimated rank, the problems holding you back and the drill that fixes each one. | <img src="docs/screenshots/34-playbyplay-4k.jpg" alt="Play-by-play review at 4K" width="100%"> **Play-by-play:** every engagement graded on its own, with WATCH and PRACTISE. |
| <img src="docs/screenshots/35-rewind-4k.jpg" alt="Rewind at 4K" width="100%"> **Rewind:** the exact moment in 3D, with the crosshair path and the shot that followed. | <img src="docs/screenshots/37-lockin-4k.jpg" alt="Lock-In warm-up at 4K" width="100%"> **Lock-In:** the guided warm-up that checks your setup before the first match. |
| <img src="docs/screenshots/29-reaction-rules-4k.jpg" alt="Reaction minigame at 4K with an alternating even-number or diamond rule" width="100%"> **Reaction without aiming:** read the current rule and respond or hold. | <img src="docs/screenshots/30-reaction-aim-4k.jpg" alt="Aim reaction game at 4K: locate the dotted target among distractors" width="100%"> **Reaction with aiming:** find, acquire and confirm the target. |
| <img src="docs/screenshots/20-gridshot-4k.jpg" alt="Gridshot at 4K: three white balls against black walls in daylight" width="100%"> **Gridshot:** chain clicks across several heads at once. | <img src="docs/screenshots/21-tracking-4k.jpg" alt="Fast tracking at 4K: following a white ball strafing across the lane" width="100%"> **Tracking:** hold the crosshair on a moving target while it changes direction. |
| <img src="docs/screenshots/22-micro-4k.jpg" alt="Micro-adjustment drill at 4K: tiny corrections between white balls" width="100%"> **Micro-adjustments:** the smallest corrections, one clean click each. | <img src="docs/screenshots/23-peekduel-4k.jpg" alt="Peek duel at 4K: swinging a corner into a bot holding the angle" width="100%"> **Peek duels:** swing, stop, shoot first, get back behind cover. |
| <img src="docs/screenshots/31-chimp-test-4k.jpg" alt="Chimp test at 4K: numbered tiles hidden, clicking them in memorised order" width="100%"> **Chimp test:** the numbers hide — click the tiles in ascending order from memory. | <img src="docs/screenshots/32-number-table-4k.jpg" alt="Number table at 4K: searching numbers in ascending order on a shuffled grid" width="100%"> **Number table:** hunt the numbers 1, 2, 3… in order against the clock. |
| <img src="docs/screenshots/25-haven-4k.jpg" alt="Site Clear on Haven at 4K" width="100%"> **Site Clear · Haven:** real angles, real cover and bots that hold them. | <img src="docs/screenshots/26-bind-4k.jpg" alt="Site Clear on Bind at 4K" width="100%"> **Site Clear · Bind:** clear long angles before they clear you. |
| <img src="docs/screenshots/40-settings-4k.jpg" alt="Settings at 4K" width="100%"> **Settings:** display, quality, colours and controls. | <img src="docs/screenshots/39-update-4k.jpg" alt="Update window at 4K" width="100%"> **Update window:** UPDATE NOW, or KEEP PLAYING while it downloads in the background. |

## What it copies from VALORANT

It reads `%LOCALAPPDATA%\VALORANT\Saved\Config` at every start and never changes it. It only reads those files: it never touches the game process, its memory or your input.

| | |
|---|---|
| **Aim** | Sensitivity, scoped and ADS multipliers, the same math as VALORANT (0.07° per count × sens) and 103° horizontal FOV. Raw mouse input keeps your cm/360 identical. |
| **Look** | The crosshair profile, with configured geometry and separate projected-pixel movement/firing error channels, plus the enemy highlight colour. |
| **Controls** | All your keybinds (both slots; keys, mouse buttons and the wheel): movement, walk, crouch, jump, fire, alt fire, reload, plant / defuse and abilities; hold or toggle scope. |
| **Display** | Resolution, display mode, monitor, VSync and FPS cap. |

If several VALORANT accounts have played on the PC, pick one in Settings. Every value can be overridden there too.

## Drills

**413 library exercises across 11 sections**, plus the separate agent screen. This release adds 180 aim-training progressions and 60 reaction exercises (12 mechanics × 5 levels). Progressions change distance, target size, motion, timing or required contact—not just the name.

| Section | Exercises | Section | Exercises |
|---|---:|---|---:|
| Precision and braking | 88 | Precise tracking | 46 |
| Dynamic clicking | 20 | Reactive tracking | 20 |
| Fine corrections | 42 | Curved control | 20 |
| Sensitivity | 25 | Switch and confirm | 20 |
| Reaction and acquisition | 74 | Reaction minigames | 35 |
| Combat, movement and utility | 23 | | |

### Reaction games with and without aim

- **35 without aiming:** visual flashes, audio pulses, peripheral cues, shape-based inhibition, even-number decisions, memory matching and alternating rules.
- **25 with aiming:** pop-up targets, visual search among distractors, moving-target interception, the Chimp test (numbers hide; click them in memorised order) and an ascending number table.
- Every game has **five levels and 16 trials**, with random waits, early-click penalties, errors and omissions. Aim games report movement onset separately from time to hit. Pausing restarts a pending trial so pause time does not inflate the measurement.
- The coach reviews every trial, saves its timeline and can prescribe an easier level of the same game. These games have their own measurements; memory, choice, audio and aim times are not ranked against simple visual reaction norms. Practising a task does not guarantee transfer to match performance.


| Category | What is in it |
|---|---|
| **Aim** | Gridshot, Head Flicks, Spidershot, Strafe Tracking, Air Tracking, Reactive Tracking, Microshot, Target Switch, Pop-up Reflex |
| **Flick · Tracking · Micro · Reflex** | 15 drills each (60 in all): distances, sizes, speeds, timings and patterns for every aim skill |
| **VALORANT** | Strafe Bots, Peek Practice, Operator, Long-range Taps, Arsenal Range (every weapon's damage and time to kill) |
| **Recoil** | Vandal Spray, Phantom Spray, Spray Transfer |
| **Movement** | Counter-Strafe, Peek Duels, Jump Peek, Jiggle Peek |
| **Map** | Site Clear, Angle Clear (single-angle exposure and overlapping-threat tracking), Deathmatch (12-player free-for-all; Easy / Medium / Hard / Nightmare bots), Post-Plant, Retake, Site Anchor on all 13 maps |
| **Utility** | Flash Dodge (Phoenix, Breach, KAY/O, Skye, Yoru, Vyse, Gekko), Sound Lock |
| **Agents** | Signature and role drills for all 29 agents, plus an agent Lock-In |
| **Coach** | Sens Finder, Crosshair Finder |
| **Other** | Reaction Test, Reaction Lab (visual, audio, peripheral, choice and flick; per-category stats in Stats → REACTION TIMES), Lock-In |

**Playlists** chain any of these into a saved set and hand over from one drill's results to the next.

## Routines, guide and glossary

The **ROUTINES** screen adapts the VALORANT material published by **Voltaic** and **cartoon** to the drills above:

| Tab | What it has |
|---|---|
| **Routines** | 25 routines: ten measured-fault sessions, Control Foundations, five playable Voltaic/cartoon adaptations, two external Kovaak's playlists, the in-game section, three category routines and three editable 10/20/30-minute editorial sessions with matched baseline/validation and duel transfer. Every step has bilingual how-to-play and why-it-matters text, its source scenario name and the sensitivity/recoil it needs. |
| **Guide** | cartoon's aim-training guide, summarised in English and Spanish. |
| **Glossary** | 126 Voltaic aim terms with short Spanish/English definitions and a search box. |
| **Data** | An Excel-style table of every routine, step, term and your saved progress, with a four-file CSV export. |
| **Credits** | Full attribution, source links and the legal notice. |

Star tasks, routines and playlists to keep them together on the **Favorites** screen. Search the library, routines, favorites or playlist drill picker by name and description; search ignores case and accents and works with partial words. In the library, **Ctrl+F** or **/** focuses search, **Enter** opens the first visible result and **Esc** clears search before the category. Favorites are stored locally in `favorites.json`.

**FOR YOU**, pinned at the top of Routines, turns the coach profile into a recommendation with an editable-playlist action. Confirmed findings select one complete measured-fault routine: a 14-minute core plus an optional four-minute deathmatch, with matched baseline/validation blocks, progression and 1× sensitivity. If there is no confirmed finding, a new profile receives the complete guided baseline (five drills, eight runs), a partial profile prioritises missing measurements over unconfirmed tips, and an established profile keeps its short guided plan. Tips, sensitivity candidates, stale history and insufficient samples never create a corrective routine; completing one is practice, not proof of improvement.

Playable routines can be saved as normal playlists and edited like any other. The duration and saved playlist both follow the optional-exercise checkbox. The HUD shows the current task and repetition; its clock follows the actual run duration. For example, Cartoon’s three-minute tasks contain three one-minute runs before advancing. While paused, **‹ ›** jumps to the
previous or next task without saving the abandoned run. The trainer applies a source's sensitivity boost only on the
steps that ask for it, keeps it above 15 cm/360 (1.5× cap when your normal sens is already faster than 35 cm/360) and
keeps boosted runs out of your personal bests. Recoil, deathmatch and map drills always use a real magazine and camera
climb, because they simulate a match. Only the external Kovaak's playlists stay outside CA-VAL-AIM: the screen gives
you their share code.

The routines are **adaptations, not the original scenarios**, and CA-VAL-AIM is not affiliated with or endorsed by
Voltaic, cartoon, Aim Lab or Kovaak's. Original scenario names and share codes remain their authors' property; the
adapted text is GPL-3.0-or-later. Official links: [Voltaic](https://voltaic.gg/) ·
[Voltaic Discord](https://discord.gg/voltaic) · [cartoon](https://twitter.com/cartoonFPS). See
[CaValAim/CREDITS.md](CaValAim/CREDITS.md) for the complete list.

## Maps

**Ascent · Bind · Breeze · Fracture · Haven · Icebox · Lotus · Pearl · Split · Sunset · Summit · Abyss · Corrode**

The release includes the real extracted geometry and collision of **all 13 maps, complete** (every site, mid and both spawns), in the game's orientation and colours, plus the official minimaps calibrated to the 3D maps and used in the picker, the countdown briefing and the in-game minimap. Without the optional `maps/` folder the app falls back to blockouts; Breeze, Haven, Icebox and Split keep true-scale ones.

The map mechanics that matter are live too: **Lotus**' stone door turns 180° in 10 seconds from the button on either face (with its solid stone, pass-through window and grinding noise) and its A Site rope ascender lifts you to A Top; **Bind**'s Hookah window can be jumped and **Split**'s A Back wall stops bullets.

## Difficulty tiers (calibrated to ranks)

| Tier | Ranks | Bot reaction | Median time to kill you in the open |
|---|---|---|---|
| **Rookie** | Iron–Bronze | 480 ms | ≈4.4 s |
| **Regular** | Silver–Gold | 370 ms | ≈2.4 s |
| **Veteran** | Plat–Diamond | 290 ms | ≈1.4 s |
| **Elite** | Ascendant–Immortal | 225 ms | ≈0.84 s |
| **Pro** | Radiant | 180 ms | ≈0.53 s |

TTK values are the original standing-target calibration reference; movement, cover and the revised turn/acceleration model change the actual duel.

Bots react with a human-like delay, move their crosshair with Fitts' law and fire the Vandal with a per-shot hit chance against your 100 HP + 50 shield. Each exposed point has its own FOV test; sound produces a difficulty-scaled search area rather than exact wall-through knowledge. Turning, acceleration and strafes are bounded, combat movement uses safe gaps between bursts, and dynamic navigation follows Lotus' door. Target sizes, speeds and time limits scale with the tier, and personal bests are tracked per tier. **Progressive difficulty** (pause menu) raises or lowers the tier after a strong or poor run and says so on the results screen.

## Weapons and movement

| | Vandal | Phantom |
|---|---|---|
| Fire rate | 9.75 rounds/s | 11 rounds/s |
| Magazine | 25 | 30 |
| Measured spray | 9.0° climb, 5.0° sweep | 7.5° climb, 4.5° sweep |
| Extra | Spread grows; recovery starts about 0.375 s after a tap and lengthens with the spray | Damage falloff |

- **Switch rifles** in Settings, or press *Equip primary* (1) during a countdown; every rifle drill follows your choice.
- **Slots 1 / 2 / 3** draw the big weapon, the sidearm and the knife with your VALORANT binds, and each keeps its magazine.
- **Any weapon, any drill:** the **WEAPON** picker in the menu and the pause menu remembers your choice. Weapon-specific drills (Vandal / Phantom Spray, Spray Transfer, Operator, Arsenal, Chamber and Crosshair Finder) keep their own rules.
- **Movement:** running adds 6° of spread and walking 3°; you are accurate below 27.5% of run speed, which is what makes counter-strafing work. Braking matches Riot's measured Phantom stop times. Air acceleration, ability impulses and landing contact are integrated within each frame and regression-tested from 20 to 240 Hz.
- **Operator:** 2.5× scope, bolt action.

The Vandal and Phantom patterns are measured from the real sprays ([SprayTrace](https://spraytrace.fyi/patterns/valorant/vandal), [Phantom](https://spraytrace.fyi/patterns/valorant/phantom)); the rest of the arsenal is reconstructed, as Riot never published those numbers.

## Graphics and training aids

- Forward+ rendering with PBR materials and a different look per map, HDRI skies, sun shadows, AgX tonemapping, ambient occlusion and glow.
- Animated enemy agents with VALORANT-style outlines and red fresnel that walls hide, plus a first-person gloved viewmodel with recoil, sway, reload and bolt cycle. Procedural weapons include distinct open/telescoping rifle stocks, chamfered grips and magazines, satin metal/polymer finishes and a viewmodel-only rim light.
- Muzzle flash, tracers, bullet-hole decals and per-agent flash effects.
- **Guide line** (Settings → Gameplay, on by default): a dashed line to the nearest target with the flick distance in degrees (an edge arrow when it is behind you), and a floor route to the nearest enemy on map drills. Off / Line / Line + Route.
- Picks a preset for your PC on first start (Low on integrated, virtual or software GPUs); change it any time in Settings.

## Sensitivity and warm-up

- Open **Settings → Sensitivity and crosshair → Category profiles** to set sensitivity by drill category and review a general recommendation based on recorded results. When the evidence is consistent, Sens Lab puts the calculated candidate, its direction and cm/360 next to a matched A/B test button; it is applied only if it improves.
- Open **SENSITIVITY** from the main menu for a focused view of your current sens, eDPI, cm/360 and measured faults. A corrective routine appears only after sufficient evidence identifies a fault; balanced or insufficient profiles get no routine.
- Open **ACADEMY** to choose scenarios by measured fault and learn flick/braking, palm/claw/fingertip grips, safe mobility and mental resets with direct video, research and official-guide citations. Optional timed guides cover hands in 3 minutes, mental reset in 2 minutes or both in 5 minutes; Lock-In links the complete sequence. RAMP is labelled experimental and pain, numbness, reduced strength or rising tilt are reasons to stop. See the [research report](reports/Preparación%20y%20entrenamiento%20de%20aim.md).
- Open **MECHANICS** for a focused execution curriculum: counter-strafe and stopping, peek selection, crosshair placement and one-angle clearing, spray control and reaction. Each lesson links directly to its drills and credited guides; **Angle Clear** adds measurable exposure and overlapping-angle feedback on real maps.
- Open **CONVERTER** to preserve hipfire cm/360 between 12 FPS presets or a custom yaw, including the documented nonlinear PUBG and Minecraft scales and Siege's INI multiplier. osu! uses raw-input cm per screen width instead of a false 2D/rotation equivalence. Copy the result, or explicitly apply its VALORANT equivalent and DPI only to CA-VAL-AIM. See the [models and sources](docs/SENSITIVITY_CONVERTER.md).
- In an eligible drill, use **Find sensitivity** in the pause menu. It stays enabled until you turn it off. Consistently stopping short can raise the setting, and consistently going past the target can lower it. Sensitivity history and shot outcomes stay on your PC.
- Choose **Restart as warm-up** from the pause menu to practise without coaching or practice points. Choose **Restart with coach** to return to an evaluated round.
- Open **Options** from pause for the full settings menu. The Audio category offers a soft mix with separate levels for shots and hit or miss feedback.

## Aim coach

Evaluated runs record mouse input, crosshair path, shots and events to `%APPDATA%\CA-VAL-AIM\telemetry`. Free play saves each evaluated cycle. The coach uses these local records to build the following views.

**Settings → Gameplay → AI PROVIDER** selects NVIDIA Bolt, OpenAI, Grok, Anthropic Claude, Google Gemini or local AI. Hosted analysis uses your own key, stored independently and **DPAPI-encrypted for the current Windows user**; provider charges may apply and there is no automatic fallback or paid retry. It is not a chat: the model only receives aggregate metrics and local findings, then returns evidence and structured practice tasks. The local diagnosis, drill allowlists and semantic direction rules reject unsafe advice, with an offline fallback. AI is off by default and post-run requests require a measured local finding. NVIDIA development trials stay in `--dev`; production requires a key that explicitly permits it.

Optional local AI offers **Qwen2.5 0.5B, 1.5B and 7B** GGUF downloads plus a pinned llama.cpp Vulkan runtime. Model parameters, Apache 2.0 licenses, exact sizes and SHA-256 hashes are shown before an explicit download. Nothing is preinstalled, downloads can be cancelled, inference is loopback-only and the game folder must be writable; no elevation bypass or silent AppData substitution is used. See [the AI coach integration notes](CaValAim/docs/AI_COACH.md).

The **AI tab inside Aim Coach** adds an on-demand analysis of the complete aggregate profile: skill ratings, trends, findings, evidence and sensitivity. It creates up to four validated practice tasks and a real timed playlist with their exact minutes. The sensitivity value and direction must match SensAdvisor; trying a candidate opens the existing matched A/B protocol instead of changing settings directly. Requests are never automatic, stale results cannot create plans, and the local Coach remains available offline.

| | |
|---|---|
| **Rank and skills** | An estimated rank overall and for 8 skills (flicking, precision, tracking, reaction, crosshair placement, spray, movement, utility), each with a confidence level. |
| **Play-by-play** | Every engagement graded on reaction, flick, settle, click, overshoot and first shot, with a verdict, what went wrong and the drill that fixes it. **WATCH** opens it in Rewind; **PRACTISE** launches the drill. There is no play cap: long runs page through every card. |
| **Second by second** | A one-second timeline built from the real telemetry: score bars, aim error, time on target, accuracy, movement, dead time, best and worst seconds and the weakest five-second stretch, with a paged table and **WATCH** at that exact moment. |
| **Problems** | Sorted by importance, each with your numbers, why it happens, how to fix it and drills to practise. |
| **Direction and tremor** | Separates left, right, up and down flicks, flags aim tremor, under- and overshooting, and points to a drill for each. |
| **Live coach** | Background analysis stores observations for review. Task instructions appear during the opening countdown; tutorial and coaching cards stay off the active play area. |
| **Run review** | Full-screen results show the score, rank, strengths and a tip for the next attempt. Hits earn practice points and misses deduct them. A practice rank is shown when a calibrated rank is unavailable. |
| **Independent observations** | A play can retain overshoot, undershoot, corrections and delayed response together. Moving targets are excluded from static sensitivity braking judgments. |
| **Guided practice** | Instructions before each task, feedback afterward, and reproducible personal drill variants generated from diagnosis and severity. Save a plan as a playlist and reopen it later. |
| **Local neural forecasts** | Predicts next-run accuracy from comparable exercise, map, weapon, tier and sensitivity records. Requires at least 24 eligible rounds and must beat a moving average on held-out runs before a prediction is shown. Exercise prescriptions use diagnostic rules; the network is not a language model. |
| **Trends and plan** | Whether each skill is improving or dropping, plus one suggested drill per top problem. |
| **Sens Finder** | A blind A/B test of about 15 minutes (flicks, micro-adjustments and tracking), ending with a recommended VALORANT sens, eDPI and cm/360 and a button to use it in CA-VAL-AIM. VALORANT itself is never changed. |
| **Target order** | In Gridshot, checks whether you go for the target nearest your crosshair. |

The ratings need data: play Head Flicks, Strafe Tracking, Peek Practice, Counter-Strafe and Vandal Spray a few times each.

## How it works

```mermaid
flowchart LR
    V["VALORANT config<br/>sens · crosshair · keybinds"] --> A["CA-VAL-AIM<br/>same feel as the game"]
    A --> D["Drill<br/>bots at your tier"]
    D --> T["Recorded run<br/>input · shots · crosshair path"]
    T --> C["Aim coach<br/>rank · problems · fixes"]
    C --> P["Today's plan<br/>one drill per problem"]
    P --> D
```

Startup, screens, the drill library and session loop, the aim and weapon model, bots, the coach, Lock-In, agents, maps, the data files, updates and the release pipeline are documented with **20 diagrams** in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Privacy

- **Nothing is uploaded on its own.** No account, no analytics, no telemetry leaves your PC.
- Settings, stats and recordings stay in `%APPDATA%\CA-VAL-AIM`. Delete that folder to reset everything.
- Automatic network traffic is limited to the update check to `api.github.com` and an opted-in release download. Turn updates off in Settings → About. Optional AI analysis, explicit model downloads and external links only connect after your action.
- This build has no in-game bug-report relay and no Discord integration. Use the [GitHub issue tracker](https://github.com/Pyromesis/CA-VAL-AIM/issues) or email `ca.next.project@gmail.com` for bugs and suggestions. Never include passwords or API keys.
- **DONATE** in Settings → About opens `https://www.paypal.com/ncp/payment/8MEU93SCEPAGN` in your browser only after you click it. CA-VAL-AIM never initiates or processes a payment.

## Troubleshooting

- **The game won't start or the screen stays black:** open **CA-VAL-AIM (safe graphics)** from the Start menu, or run `CA-VAL-AIM.exe --rendering-method gl_compatibility`.
- In compatibility mode the **first start can freeze for up to about 30 s** while shaders compile; later starts are fast.
- **Where things are:** settings and stats in `%APPDATA%\CA-VAL-AIM`; logs in `%APPDATA%\Godot\app_userdata\CA-VAL-AIM\logs`. Settings → About opens both and copies your system info.
- A damaged settings or stats file is kept as `*.corrupt` and the app starts fresh.
- Numbers use `.` in settings, stats and exports; Spanish sentences use the decimal comma.
- Still stuck? [Open an issue](https://github.com/Pyromesis/CA-VAL-AIM/issues/new/choose) and attach `godot.log`, or email `ca.next.project@gmail.com` without API keys or passwords.

## Building from source

CA-VAL-AIM uses **Godot 4.7.2 .NET** and the **.NET 8 SDK**. [CONTRIBUTING.md](CONTRIBUTING.md) covers building, running, testing, the dev flags, the project layout and the release process.

The `maps/` folder (2.3 GB) is not tracked in Git. Every release ships all 13 extracted maps; the release workflow takes `maps.zip` from the current release. `tools/build-release.ps1` and `installer/CA-VAL-AIM.iss` stop if a map is missing, so a release can never go out without them. An install without the folder falls back to the blockout maps.

## License, credits and legal

Copyright (C) 2026 Pyromesis and contributors.

CA-VAL-AIM is free software: you can redistribute it and/or modify it under the terms of the **GNU General Public License, version 3 or (at your option) any later version** (SPDX: `GPL-3.0-or-later`). See [LICENSE](LICENSE). It is distributed in the hope that it will be useful, but without any warranty.

CA-VAL-AIM is an independent, fan-made trainer. It includes modifications derived from **ValTrainer** ([idoraz1/ValTrainer](https://github.com/idoraz1/ValTrainer)), copyright (C) 2026 ValTrainer contributors, under GPL-3.0-or-later. This is a separate project, not an official ValTrainer release or an affiliated product. The original copyright notice and GPL terms are preserved in [NOTICE](NOTICE), which the installer ships as `NOTICE.txt`; the complete modified source is this repository.

All 3D models, textures, skies and recorded sounds are CC0 (public domain), except the official VALORANT map minimaps, the optional extracted map geometry in `maps/` and the original flash audio in `assets/audio/flash/originals/` (© Riot Games, not CC0; see [CaValAim/CREDITS.md](CaValAim/CREDITS.md)). The Godot Engine and the bundled .NET runtime are MIT-licensed. CC0 and MIT are compatible with the GPL; the installer includes all notices in `THIRD-PARTY-NOTICES.txt`.

The community routines, guide summaries and glossary definitions are original paraphrases/adaptations of public documents by Voltaic and cartoon, distributed under GPL-3.0-or-later with attribution; see [CaValAim/CREDITS.md](CaValAim/CREDITS.md). They do not imply any endorsement by Voltaic, cartoon, Aim Lab or Kovaak's. CA-VAL-AIM is fan-made and is not endorsed by or affiliated with Riot Games, Voltaic, cartoon, Aim Lab or Kovaak's. VALORANT and its agent and map names are trademarks of Riot Games, Inc.; Aim Lab and Kovaak's are trademarks of their respective owners.

### Local flash audio

The `assets/audio/flash/originals` sound set uses original VALORANT Wwise events for Phoenix, Breach, KAY/O, Skye, Yoru, Vyse and Gekko/Dizzy, with source provenance and attribution in CREDITS.md. Original events take priority over synthesized fallbacks. To use separately obtained WAV clips, place them in `audio/flash/` inside the app data directory and restart the trainer. Names match cue identities, for example `phoenix_pop.wav`, `breach_pop.wav`, `kayo_pop.wav`, `skye_pop.wav`, `yoru_pop.wav` and `vyse_pop.wav`. Throw, flight and windup have separate `<agent>_throw.wav`, `<agent>_flight.wav` and `<agent>_windup.wav` slots. Gekko uses `dizzy_form.wav`, `dizzy_active.wav`, `dizzy_spit.wav`, `dizzy_incoming.wav` and `dizzy_splat.wav` (plus throw, down and bubble). `flash_ring.wav` is the shared ringing effect. Clips must be valid WAV files, up to 16 MiB and 15 seconds, with any silence before/after the cue trimmed. Each loaded clip retains its recorded duration and replaces only its matching cue; missing or rejected files keep the bundled sound. Local overrides are optional; the original sound set works without them.
