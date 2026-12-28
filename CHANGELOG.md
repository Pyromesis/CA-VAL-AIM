# Changelog

## [Unreleased]

## [2.22.1] - 2026-12-27

### Changed

- **The menu/pause weapon selector now answers Sí/No**: "No" plays weaponless (bullets 100% where the crosshair points, like a plain aim trainer); "Sí" plays with the VALORANT weapons — the drill's own gun ("Sí" with each drill's own weapon underneath) or any gun from the arsenal, cycled with the arrows or picked in the full picker. Turning weapons off keeps your gun pick, and stepping back to "Sí" restores it.

## [2.22.0] - 2026-12-27

### Added

- **Optional VALORANT weapons (Settings → Drills → "VALORANT weapons", on by default)**: turn them OFF and every drill plays weaponless, like a plain aim trainer — no gun model in hand, and bullets go 100% where the crosshair points (no spread, recoil, zoom, movement/landing error or reloads). Damage stays rifle-like, so each drill's shots-to-kill don't change. ON keeps the VALORANT arsenal exactly as before, including the global weapon picker and the 1/2/3 weapon slots.

## [2.21.6] - 2026-12-18

### Added

- **Two new reaction games: Chimp test and Number table** (five levels and 16 trials each). In the Chimp test the numbered tiles hide after the memorisation beat and you click them in ascending order from memory; in Number table you search the numbers in ascending order on a shuffled grid against the clock. The reaction library grows to 60 games (35 without aiming, 25 with aiming).

### Changed

- **Drill previews now play at readable human-pro pace**: reaction, flick travel and the settle before clicking follow a pro's timing, scaled per drill and tier, instead of near-instant snaps. Deadline-driven previews only speed up as much as the expiring heads require.

### Fixed

- **Previews no longer let heads expire in the multi-target expiry drills** (Pasu micro, vox target switch/click, VT MPspeedTS): the demo works a strict earliest-deadline queue, deals with a head that drifts in front of the committed one, never spends a bullet on the wrong head, and only tightens its tap interval under deadline pressure.
- **Peek, corner-duel, jump-peek and jiggle-peek previews no longer lose the duel or let the bot escape**: the demo pre-aims the held angle, brakes before exposing itself, and the demonstration bots read the bait at the pace the preview shows.

## [2.21.5] - 2026-12-17

### Added

- **Options → Video → "Show FPS + ms"**: an optional, persisted on-screen readout of the frame rate and frame time (ms) in the top-right corner during drills. VALORANT's own FPS counter setting keeps working independently.

### Changed

- **Drill previews now play like a flawless pro in every demoable exercise**: the simulated player uses the optimal technique for each drill family (flicks, micro-adjustments, tracking, sprays, transfers, bot peeks), compensates weapon recoil recovery while aiming, works targets oldest-first when they expire, and never fires a bait or moving shot. Hold-fire drills are reported as such with their time on target.

### Fixed

- **FPS drops on restarting, free play and tasks**: the menu is no longer held at 60 FPS when the player has not set a cap (only a paused drill and the results screen idle at 60), the background throttle now follows all window focus/minimise notifications, and the frame-rate cap is applied after the new session actually owns the screen instead of racing with the drill restart. Viewmodels and environments are also reused between drills instead of being rebuilt.
- **"Técnica: línea a la altura de la cabeza" is strictly horizontal** in both the drill and its preview (all heads at the same height).
- **Preview targets no longer expire or go unhit** in the micro/reflex/arsenal/jigglepeek/expiry drills: the demo commits to a flick, validates clicks against the still-alive head, and places reflex targets only where they are visible from a peek.
- **The desktop shortcut carries the app icon**: the installer now creates the desktop shortcut by default and sets the app's logo explicitly as the icon on every shortcut it creates.

## [2.21.4] - 2026-12-13

### Fixed

- **Free-play sensitivity search actually adapts now**: restarting a free-play session reused the previous run's live coach, whose already-counted evidence IDs blocked every new attempt, so the search stayed at zero evidence forever. The coach is now recreated on each restart (verified: the candidate moves and persists, e.g. 0.30 → 0.246).
- **A custom enemy colour now colours the target body too**: choosing white (or any custom colour) no longer leaves a dark ball with a coloured rim — the sphere takes the chosen colour, while the preset colours keep the dark VALORANT look.
- **The found sensitivity is no longer forced into the Sens Finder / Crosshair Finder**, which run their own search and must start from your real sensitivity.
- **Lock-In no longer starts an empty routine in OTHER GAMES mode** when every step of the preset is filtered out (e.g. a deathmatch-only day): it returns to the menu instead.
- **The menu's "last exercise" label in OTHER GAMES mode** shows the correct localized drill name instead of the raw key for VALORANT-only drills.
- **Site/Angle Clear previews no longer freeze with repeated errors** if the background navigation build fails (e.g. a missing map collision file): the failure is logged once and the simulated player simply stays at the spawn.

## [2.21.3] - 2026-12-12

### Added

- **Routines are available in OTHER GAMES mode too**: the Routines shortcut and Lock-In button are no longer hidden there; the routine library, routine playback and Lock-In plans are filtered to generic aim steps (tactical/peek/spray/deathmatch steps are skipped), so routines work the same in both game modes.

### Changed

- **The sensitivity search now works in every exercise, playlist step, routine step and free-play session.** Eligibility no longer excludes movement, tracking, free-play or coach-suspended (routine/warm-up) sessions — only an external sensitivity shift (routine shifter, playlist multiplier ≠ ×1, A/B comparison round) or the dedicated finders stop it, and those keep precedence. In routines the telemetry is recorded only for search evidence (cues stay off, runs still don't count as stats).

### Fixed

- **Search evidence now accumulates across polls instead of resetting every 15-second window**, so slow drills (peek pace) and short free-play cycles actually reach a conclusion; tracking drills contribute along-track lag evidence (consistently trailing the target raises the sens, leading lowers it), and other drills fall back to first-shot directional evidence.
- **Playlist ×1 tasks no longer block the search** (their SessionSens equals the plain sens, which is not an external shift).

## [2.21.2] - 2026-12-11

### Added

- **The AI coach can now propose its own sensitivity candidate.** It receives the raw landing evidence (bias in target radii, gain, over/undershoot counts) and may propose a value inside hard guardrails (±18% of current, 15–100 cm/360, direction matching the measured evidence, never against a strong local candidate). Anything accepted still has to win the matched A/B test before it can be applied; the panel shows the AI candidate next to the local coach's.

### Changed

- **Live sensitivity search converges instead of oscillating**: steps are sized by the measured landing bias, grow while evidence keeps pointing one way, and shrink permanently on every direction flip; the search band widened from ±12% to ±18% of the baseline.
- **The coach reads landing magnitude from older runs too**: the mean signed landing error is now derived from the legacy mean overshoot/undershoot degrees, so pre-bias-key recordings also feed the magnitude signal (and get properly sized recommendations).

### Fixed

- **A found sensitivity now survives closing the app.** It is re-anchored to the current baseline/DPI on resume instead of being discarded when either changed, it is persisted the moment a search starts (not only after the first adjustment), and it applies as the playing sensitivity in every drill — including sections where the search itself cannot run (tracking, movement) — instead of silently falling back to the VALORANT sensitivity. Previously found candidates also carry across sections.
- **A missing VALORANT config no longer overwrites your custom sensitivity** with its 1.0 default on startup (the import-follow logic now requires the import to actually have found VALORANT).

## [2.21.1] - 2026-12-11

### Changed

- **Games selector is now two big buttons** (the active game is a solid accent pill, the other a hairline box) instead of dim text that was almost invisible, and unselected options in every segmented selector (tiers, deathmatch…) are brighter.

### Fixed

- **Menu stutter (tirones)**: the process now requests 1 ms timer resolution so the menu's 60 FPS cap is paced precisely instead of juddering on the default 15.6 ms Windows timer; the menu's drill-mode list is built once and cached instead of instantiating ~365 modes on every visit; and the library entrance animation only animates the first rows on screen instead of ~430 at once.

## [2.21.0] - 2026-12-11

### Added

- **Games selector in the main menu (VALORANT / OTHER GAMES).** Choosing OTHER GAMES hides everything VALORANT-specific (tactical/peek/spray drills, maps, weapons, deathmatch, agents, routines) and lists only generic aim drills with no player movement (flicking, tracking, micro, reflex, reaction), for players coming from other shooters.
- **Skill rows open only their own drills.** Clicking a skill in the AIM COACH profile (Flick, Precision, Tracking, Reaction, Placement, Spray, Movement, Utility) now opens a screen listing only the exercises that train that skill, curated drills first.
- **Map lighting mood and custom wall/floor colours** (Settings → Video): Day / Dusk / Night (or the map's own) mood for every map, plus wall and floor tint pickers (white = the map's own colours) that also tint the real-map art.
- **Latency research report** (`reports/Latencia mínima en Godot Windows.md`, in Spanish): quantified input-to-photon budget and the ranked levers, from Godot/Windows/NVIDIA sources.

### Changed

- **Stats screen redesigned** in the same minimal language as Reaction times (plain backdrop, quiet links, big light title, hairline rows) and made faster to open (signal-driven hover, cached mode list, runs grouped in one pass).
- **All remaining screens share the minimal design**: flat backdrop, light titles and quiet header links instead of the red BACK button (Settings, Aim Coach, Sensitivity, Agents, Academy, Task Studio, Converter, Preparation, Guided Practice).
- **Minimum-latency presentation**: uncapped FPS at any VSync setting (Mailbox no longer capped at the refresh rate, which measured as ~1 queued frame plus judder), double-buffered swapchain (2 images), audio output latency 15 → 6 ms, telemetry recorded at the analysis-native 240 Hz instead of every uncapped frame, and AboveNormal process priority.

### Fixed

- **The sensitivity coach can now actually recommend.** Its main signal only counted overshoot vs undershoot counts, so a ~50/50 split pinned it at "keep" forever no matter how much data there was. It now also reads the average landing bias (how far past/short of centre flicks land, in target radii) from every drill family, plus an absolute-gain signal that works on previously recorded runs.
- **Every drill feeds the sensitivity analysis**: drills outside the Sensitivity category (reaction, spray, courses, gun drills) now contribute first-shot directional evidence, and all sections' runs count toward the global profile.
- **Blockout wall panel seams removed** (the vertical stripes and belt line added earlier read as defects).

## [2.20.0] - 2026-12-10

### Changed

- Bots beyond 25 m now advance their skeleton at 30 Hz instead of 45 m (off-screen bots already skip it): deathmatch process time drops a bit more in dense scenes, with no visible change.

### Fixed

- **Sensitivity search actually searches now.** Two defects kept it on the Valorant sensitivity: starting the finder left the live sensitivity on the Valorant/category fallback until the first adjustment (it now always runs on the search's own candidate while active), and the evidence only counted first-shot misses — overshooting the flick and correcting onto the target hit every shot and produced no evidence at all. Primaries ending past/short now count too, so a consistently corrected overshoot still walks the sensitivity down (verified headless: gridshot overshoot 0.25 → 0.22 bound, undershoot raises it, finder off leaves it untouched).

## [2.19.0] - 2026-12-09

### Added

- **Task Studio** (menu: TASK STUDIO): build your own practice session task by task — the full drill library grouped by category with search, per-task minutes (1–60), sensitivity multiplier and camera climb (coach default / on / off), reorder and remove, then save as a playlist or start it right away. The optional panel turns a sentence into tasks ("10 min flicks, 5 counterstrafe, sens ×1.2") through your configured AI provider (strictly validated against the local drill registry) or, with no provider, through a built-in local parser. Nothing leaves the PC until you press a button.

### Changed

- **Map collision regenerated at 0.35 m voxels** for all 13 maps: the shipped files were a strict subset of a fresh regeneration (missing collision in places, 0 stale cells), and the finer grid cuts solid over-approximation by ~20% in drill areas — diagonal walls and window edges now hug the visible art closer, with no measured frame cost.
- **Bot skeleton culling**: bots outside the camera frustum no longer advance their animation/skeleton every frame (distant visible bots advance at 30 Hz). Deathmatch process time roughly halved in profiling (~15 ms → ~10 ms median).
- All bot variants prewarm during the countdown.

### Fixed

- **Blockout crates** no longer sit up to 3 cm inside their collision box (now 6 mm), so leaning on a crate side no longer feels like an invisible edge.
- **Lotus revolving door** collision uses finer segments, protruding less past the visible disc while turning.

### Verified

- Full self-test: **698 Coach cases, local-AI fixtures, drill previews, reaction games**, routines, movement, cultures, sensitivity and input checks.
- Collision audits: shipped-vs-regenerated diff (0 stale cells on all 13 maps), reachability unchanged at 0 failures, and a sight-line audit proving every blocked authored line hits real art.
- Task Studio exercised end to end, including one live provider round-trip that validated and appended its tasks.

## [2.18.0] - 2026-12-07

### Added

- **AI review inside Rewind**: a new AI tab shows concrete, data-backed notes about this run — measured from the run's own telemetry (never a video) — plus a few practice tasks matched to what the data shows. It uses the AI provider or local model configured in Settings and is optional; without one the tab says what is missing and what to set up.

### Changed

- First-person weapons rebuilt: **Vandal/Phantom** get M-LOK-style handguard slots, layered receiver cladding with accent plates and a revised muzzle brake; the whole arsenal gets a darker satin finish pass (gunmetal, polymer, mags) and revised hands, sleeve and accents; the Ghost suppressor is reshaped.
- The 3D Rewind rebuilds the map at the configured quality instead of forcing medium quality.

### Fixed

- **Sensitivity search never adapted while enabled.** With "Find sensitivity" on, the live search never adjusted the sensitivity (it stayed on the Valorant/custom one). The live coach now also runs silently (its on-screen cues stay off if you turned them off) so the search receives evidence, and the search's first-shot evidence no longer discards virtually every attempt (the required 0.3 s of silence before the flick excluded nearly every engagement). When the search is off, the behaviour is unchanged.

### Verified

- Full self-test: **Coach cases, local-AI fixtures, drill previews, reaction games**, all playable routines, smoke runs, 3D Rewind sidecars, movement, cultures, sensitivity and input checks.
- Headless drills driven by a simulated player confirm the live sensitivity search now lowers the sens on repeated overshooting (0.33 → 0.29) and raises it on repeated undershooting (0.33 → 0.36), and does nothing when off.

## [2.17.0] - 2026-11-30

### Added

- A first-run wizard selects **English/Spanish**, the **training game** (VALORANT, CS2, Apex, Overwatch 2, Fortnite, Call of Duty, Rainbow Six Siege or another FPS) and whether to use **read-only VALORANT configuration or standard app defaults**. Existing settings do not show the wizard; both choices remain editable. Other games express training intent only and are never imported or simulated.
- A dedicated **AI tab inside Aim Coach** analyses the complete aggregate profile on demand. It returns validated evidence and up to four safe practice tasks, creates a real playlist preserving each task's minutes, and explains the local sensitivity candidate. Sensitivity changes require the existing matched A/B flow, stale results cannot create plans, and the local Coach remains the offline fallback.
- Choose **NVIDIA, OpenAI, Grok, Anthropic Claude or Google Gemini** for hosted analysis. Each provider has an independently DPAPI-encrypted key, a documented default model and provider-specific structured requests; there is no automatic fallback or paid retry.
- Optional **local AI** offers Qwen2.5 0.5B, 1.5B and 7B downloads with model parameters, Apache 2.0 licenses, exact sizes and SHA-256 hashes. A separately verified llama.cpp Vulkan runtime performs loopback-only inference. Nothing is preinstalled, downloads require an explicit action and can be cancelled, and read-only installations explain the writable-folder requirement instead of bypassing elevation.
- The main menu and Settings → About include **DONATE** (the fixed PayPal page opens only after a click; no payment is initiated by the app), and Settings also includes **EMAIL BUG** for `ca.next.project@gmail.com`. The menu's larger update button always offers **CHECK FOR UPDATES** instead of passive status text.
- The installer and release assets use **`CA-VAL-AIM-<version>-Setup.exe`**.

### Verified

- Full self-test: **691 Coach cases, 32 local-AI offline fixtures, 365 drill previews, 50 reaction games**, all playable routines, smoke runs, 3D Rewind sidecars, movement, cultures, sensitivity and input checks.
- The actual Setup installed with **13 maps, FileVersion 2.17.0.0, 32/32 installed local-AI fixtures and a clean uninstall**, all with exit code 0.
- Provider configuration is snapshotted at request initiation and overlapping local analyses are serialized. No real provider key was included or called during validation.
