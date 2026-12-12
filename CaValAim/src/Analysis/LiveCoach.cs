using CaValAim.Core;
using CaValAim.Game;

namespace CaValAim.Analysis;

/// <summary>One live coaching cue: what is going wrong right now and the one thing to do about it.</summary>
public sealed record LiveTip(string Id, string Headline, string Action, string Evidence, bool Positive, float At);

/// <summary>
/// The coach during the run (Settings → Gameplay → Live coach). Every second it looks at the last ~12 seconds of the
/// run's own telemetry (the same frames, shots and events the after-run coach analyses) and, when a pattern is clear
/// enough, shows one short cue with the evidence and a concrete fix: shooting while moving, sprays too long for the
/// distance, crosshair placement too low / high / far from where enemies appear, overshooting or stopping short of
/// flicks, trailing a tracking target, too few headshots, anticipating the reaction signal, dying while running. A cue
/// needs enough evidence (a minimum number of shots / sightings), each kind waits ≥ 25 s before repeating and two
/// cues are ≥ 7 s apart, so it never nags. Good streaks get a short positive note. Every cue is logged in the telemetry
/// ("coach_tip") and listed on the results screen.
/// </summary>
public sealed class LiveCoach
{
    const float Window = 12f, Every = 1f, MinGap = 7f, Repeat = 25f, Show = 5.5f;

    readonly RunTelemetry tel;
    readonly bool movementDrill, staticDrill, trackingDrill, botDrill, reactionDrill;
    readonly Dictionary<string, float> lastById = new();
    int inspectedEvents;
    TelemetryEvent? latestChange;
    float nextCheck = 3f, lastTipAt = -99f, observedChangeAt = -1;
    public LiveTip? Current { get; private set; }
    /// <summary>When false the coach only feeds the live sensitivity search (flick evidence) and never emits cues:
    /// used when the sensitivity search is active but the player turned the live coach cues off.</summary>
    public bool CoachTipsEnabled { get; init; } = true;
    public LiveSensitivity.Evidence? SensitivityEvidence => flick?.Sensitivity;
    public float? SensitivitySearchSince { get; set; }
    public readonly List<LiveTip> History = new();

    static bool Es => Loc.Spanish;

    public LiveCoach(RunTelemetry telemetry, string modeKey, bool movement)
    {
        tel = telemetry;
        string b = RunAnalysis.Base(modeKey);
        movementDrill = movement;
        staticDrill = b is "flick" or "gridshot" or "spider" or "microshot" or "popup" or "switch" or "flickx" or "microx" or "reflex";
        trackingDrill = b is "tracking" or "airtrack" or "reacttrack" or "trackv";
        reactionDrill = b is "reaction" or "reactlab" or "reactgame";
        botDrill = !staticDrill && !trackingDrill && !reactionDrill && b is not ("sensfinder" or "xhairfinder" or "crosshairfinder");
    }

    /// <summary>Call every frame while the run is running.</summary>
    public void Tick(float now, bool stableSensitivity = true)
    {
        while (inspectedEvents < tel.Events.Count)
        {
            var evt = tel.Events[inspectedEvents++];
            if (evt.Kind == "sens_changed") latestChange = evt;
        }
        var changed = latestChange;
        if (changed != null && changed.T > observedChangeAt) {
            observedChangeAt = changed.T;
            Current = null; flick = null;
            nextCheck = now + 3;
        }
        if (Current != null && now - Current.At > Show) Current = null;
        // Flick evidence also polls while a sensitivity search is active in tracking/reaction drills: the
        // search must work in every exercise, and its fallback first-shot evidence covers moving targets.
        if (stableSensitivity && (staticDrill || botDrill || SensitivitySearchSince != null)) PollFlicks(now);
        if (!stableSensitivity) flick = null;
        if (!CoachTipsEnabled) return; // search-only coach: telemetry evidence, no cues
        if (now < nextCheck) return;
        nextCheck = now + Every;
        if (now - lastTipAt < MinGap) return;
        var tip = Evaluate(now);
        if (tip == null) return;
        lastById[tip.Id] = now;
        lastTipAt = now;
        Current = tip;
        History.Add(tip);
        tel.Events.Add(new TelemetryEvent(now, "coach_tip", History.Count, tip.Positive ? 1 : 0));
        if (CmdLine.Dev) Godot.GD.Print($"[livecoach] t={now:0.0} {tip.Id}: {tip.Headline} — {tip.Evidence}");
    }

    // ---- flick over/undershoot: the after-run analysis on a snapshot of the last FlickWindow seconds ----

    const float FlickWindow = 15f, FlickEvery = 2.5f;
    /// <param name="OverDeg">Mean overshoot of the flicks that went past (deg), <paramref name="OverPct"/> the same as a
    /// share of the flick distance, <paramref name="OverR"/> their mean target radius; <paramref name="Gain"/> the mean
    /// distance covered by the primary movement / the distance needed (all flicks).</param>
    readonly record struct FlickCounts(int Flicks, int Over, int Under, float OverDeg, float OverPct,
        float OverR, float Gain, float At, float Corrections, LiveSensitivity.Evidence? Sensitivity);
    FlickCounts? flick;
    System.Threading.Tasks.Task<FlickCounts>? flickTask;
    float nextFlickAt = 4f;
    // Trials/shots already emitted as search evidence by earlier polls (worker-only access, polls never overlap):
    // each poll emits only NEW attempts, and LiveSensitivity accumulates them until an adjustment fires.
    readonly HashSet<(int, double)> countedEvidence = new();
    float lastEvidenceAt = -99f;

    /// <summary>Collects a finished analysis and, every few seconds, starts the next one on a copy of the recent
    /// telemetry (the lists keep growing on the main thread, so the worker never touches them).</summary>
    void PollFlicks(float now)
    {
        if (flickTask is { IsCompleted: true } done)
        {
            if (done.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
            {
                var changed = latestChange;
                flick = changed == null || done.Result.At > changed.T + FlickWindow
                    || done.Result.Sensitivity is { } evidence && evidence.From > changed.T ? done.Result : null;
            }
            flickTask = null;
        }
        if (flickTask != null || now < nextFlickAt) return;
        nextFlickAt = now + FlickEvery;
        float from = now - FlickWindow;
        var change = latestChange;
        if (change != null) from = Math.Max(from, change.T + .15f);
        bool search = SensitivitySearchSince is { } since && now - since >= 5;
        float searchFrom = SensitivitySearchSince ?? 0;
        float evidenceFrom = Math.Max(from, searchFrom + .25f);
        var snap = new RunTelemetry { Mode = tel.Mode, Tier = tel.Tier, Sens = change?.B ?? tel.Sens, Dpi = tel.Dpi, Weapon = tel.Weapon, HFov = tel.HFov, ZoomSensMult = tel.ZoomSensMult };
        int fi = tel.Frames.Count - 1;
        while (fi > 0 && tel.Frames[fi - 1].T >= from) fi--;
        for (int i = Math.Max(0, fi); i < tel.Frames.Count; i++) snap.Frames.Add(tel.Frames[i]);
        int si = tel.Shots.Count;
        while (si > 0 && tel.Shots[si - 1].T >= from) si--;
        for (; si < tel.Shots.Count; si++) snap.Shots.Add(tel.Shots[si]);
        int ei = tel.Events.Count;
        while (ei > 0 && tel.Events[ei - 1].T >= from) ei--;
        for (; ei < tel.Events.Count; ei++) snap.Events.Add(tel.Events[ei]);
        float at = now;
        float evFrom = Math.Max(lastEvidenceAt, searchFrom);
        lastEvidenceAt = at;
        flickTask = System.Threading.Tasks.Task.Run(() =>
        {
            int flicks = 0, over = 0, under = 0;
            int attempts = 0, hits = 0, overMiss = 0, underMiss = 0, overPrim = 0, underPrim = 0;
            float overDeg = 0, overPct = 0, overR = 0, gain = 0, corrections = 0, biasSum = 0;
            try
            {
                if (RunAnalysis.Prepare(snap) is { } p)
                {
                    var counted = new HashSet<(int, double)>();
                    var first = search ? snap.Shots.Where(s => s.FocusId != 0).GroupBy(s => s.FocusId)
                        .ToDictionary(g => g.Key, g => g.First()) : null;
                    foreach (var (_, r) in RunAnalysis.Trials(p))
                    {
                        if (r is not { HasPrimary: true } || (!r.Bot && !RunAnalysis.StaticTargetMode(snap.Mode)) || (r.Bot && !RunAnalysis.CleanAimSample(p, r))) continue;
                        if (r.Bot && !counted.Add((r.TrialId, Math.Round(r.TeP, 1)))) continue;
                        flicks++;
                        gain += r.Gain;
                        corrections += r.Nc;
                        if (r.Over) { over++; overDeg += r.S; overPct += r.S / r.A; overR += r.R; }
                        else if (r.Under) under++;
                        // The evidence only needs the target static under a steady hand: the player's previous shot
                        // usually happens right before this flick (fast drills), so the quiet-weapon pre-window would
                        // reject essentially every attempt and the search would never adapt. Recoil recovery is not
                        // what decides over/under; the end point of the primary does.
                        if (first == null || r.Bot || r.TsP < evidenceFrom || !first.TryGetValue(r.TrialId, out var shot)
                            || Math.Abs(shot.T - r.TShot) > .001f || !shot.Accurate || shot.Speed > .25f
                            || !RunAnalysis.CleanAimSample(p, r, requireQuietWeapon: false)) continue;
                        first.Remove(r.TrialId);
                        if (!countedEvidence.Add((r.TrialId, Math.Round(r.TeP, 1)))) continue; // already emitted by an earlier poll
                        attempts++;
                        biasSum += r.S / Math.Max(0.05f, r.R);
                        // Primary ending past/short counts even when a correction then hits: that bias is
                        // exactly what the search must react to.
                        if (r.Over) overPrim++;
                        else if (r.Under) underPrim++;
                        if (shot.Hit) { hits++; continue; }
                        float along = r.Ux * shot.ErrYaw + r.Uy * shot.ErrPitch;
                        if (r.Over && along > shot.FocusRadius) overMiss++;
                        else if (r.Under && along < -shot.FocusRadius) underMiss++;
                    }
                    // Tracking fallback: no discrete first shot exists while holding fire on a moving target.
                    // The evidence is where the crosshair sits relative to the target along its travel
                    // direction (TargetVx): consistently ahead = overshooting lead, consistently behind =
                    // trailing (sens too low to keep up). Frame counts are subsampled to shot-like rates.
                    if (attempts == 0 && search && trackingDrill)
                    {
                        int fi2 = 0;
                        foreach (var f in snap.Frames)
                        {
                            if (++fi2 % 6 != 0) continue;
                            if (f.FocusId == 0 || f.FocusRadius <= 0 || MathF.Abs(f.TargetVx) < 0.5f) continue;
                            if (!countedEvidence.Add((f.FocusId, Math.Round(f.T, 1)))) continue;
                            float r = Math.Max(0.05f, f.FocusRadius);
                            float along = -MathF.Sign(f.TargetVx) * f.FocusYaw;
                            attempts++;
                            biasSum += along / r;
                            if (along > r) overMiss++;
                            else if (along < -r) underMiss++;
                        }
                    }
                    // Fallback for drills the trial path cannot count (other moving-target or movement drills):
                    // first accurate shot at each focused target, scored along the direction the crosshair had
                    // to travel when the target was first focused, while that direction is still fresh.
                    // Movement shots are inaccurate by construction and filter themselves out.
                    if (attempts == 0 && search)
                    {
                        var firstFocus = new Dictionary<int, FrameSample>();
                        foreach (var f in snap.Frames)
                            if (f.FocusId != 0 && !firstFocus.ContainsKey(f.FocusId)) firstFocus[f.FocusId] = f;
                        foreach (var shot in snap.Shots.Where(s => s.FocusId != 0 && s.Accurate && s.Speed < .25f
                                     && s.FocusRadius > 0 && s.T >= evidenceFrom)
                                 .GroupBy(s => s.FocusId).Select(g => g.First()))
                        {
                            if (!firstFocus.TryGetValue(shot.FocusId, out var f0)) continue;
                            if (shot.T - f0.T > 1.5f) continue;
                            float a = MathF.Sqrt(f0.FocusYaw * f0.FocusYaw + f0.FocusPitch * f0.FocusPitch);
                            float r = Math.Max(0.05f, shot.FocusRadius);
                            if (a < Math.Max(0.2f, 1.5f * r)) continue;
                            float along = (f0.FocusYaw * shot.ErrYaw + f0.FocusPitch * shot.ErrPitch) / a;
                            if (!countedEvidence.Add((shot.FocusId, Math.Round(shot.T, 1)))) continue;
                            attempts++;
                            biasSum += along / r;
                            if (shot.Hit) { hits++; continue; }
                            if (along > r) overMiss++;
                            else if (along < -r) underMiss++;
                        }
                    }
                }
            }
            catch { /* a partial window the analysis can't read: no cue this time */ }
            LiveSensitivity.Evidence? evidence = search
                ? new(evFrom, at, attempts, hits, overMiss, underMiss, overPrim, underPrim,
                    attempts > 0 ? biasSum / attempts : 0) : null;
            return new FlickCounts(flicks, over, under, over > 0 ? overDeg / over : 0,
                over > 0 ? 100f * overPct / over : 0, over > 0 ? overR / over : 0,
                flicks > 0 ? gain / flicks : 1f, at, flicks > 0 ? corrections / flicks : 0, evidence);
        });
    }

    bool Ready(string id, float now) => !lastById.TryGetValue(id, out var t) || now - t >= Repeat;

    LiveTip Tip(string id, float now, string hEn, string hEs, string aEn, string aEs, string eEn, string eEs, bool positive = false) =>
        new(id, Es ? hEs : hEn, Es ? aEs : aEn, Es ? eEs : eEn, positive, now);

    LiveTip? Evaluate(float now)
    {
        float from = Math.Max(now - Window, observedChangeAt >= 0 ? observedChangeAt + .15f : 0);
        int firstShot = tel.Shots.FindLastIndex(s => s.T < from) + 1;
        int firstEvent = tel.Events.FindLastIndex(e => e.T < from) + 1;
        var shots = tel.Shots.GetRange(firstShot, tel.Shots.Count - firstShot);
        var events = tel.Events.GetRange(firstEvent, tel.Events.Count - firstEvent);

        // ---- reaction tests: anticipation
        if (reactionDrill)
        {
            int early = events.Count(e => e.Kind == "early_click");
            if (early >= 2 && Ready("EARLY", now))
                return Tip("EARLY", now, "Wait for the signal", "Espera a la señal",
                    "Guessing costs more than it saves: react to what you see or hear.", "Adivinar cuesta más de lo que ahorra: reacciona a lo que ves u oyes.",
                    $"{early} early clicks in the last {Window:0} s", $"{early} clics adelantados en los últimos {Window:0} s");
            int ruleErrors = events.Count(e => e.Kind == "reaction_game_false_alarm");
            if (ruleErrors >= 2 && Ready("GAME_RULE", now))
                return Tip("GAME_RULE", now, "Read the rule first", "Lee primero la regla",
                    "Prioritize the correct decision. Withhold your response when the rule does not match.",
                    "Prioriza la decisión correcta. No pulses si la señal no cumple la regla.",
                    $"{ruleErrors} false alarms in the last {Window:0} s", $"{ruleErrors} falsas alarmas en los últimos {Window:0} s");
            var reactions = events.Where(e => e.Kind == "reaction" && e.A > 0).Select(e => e.A).ToArray();
            if (reactions.Length >= 5 && reactions.Average() > 350 && Ready("REACTION_SLOW", now))
                return Tip("REACTION_SLOW", now, "React after the signal", "Reacciona a la señal",
                    "Keep your hand ready, watch the cue and click without anticipating.",
                    "Prepara la mano, observa la señal y pulsa sin anticiparte.",
                    $"Average {reactions.Average():0} ms over {reactions.Length} visual trials",
                    $"Media de {reactions.Average():0} ms en {reactions.Length} intentos visuales");
            return null;
        }

        // ---- shooting while moving (VALORANT: accurate only below 27.5% of the run speed)
        if (movementDrill && shots.Count >= 6 && Ready("MOVING", now))
        {
            int unstable = shots.Count(s => !s.Accurate);
            int unstableMisses = shots.Count(s => !s.Accurate && !s.Hit);
            if (unstableMisses >= 3 && unstable >= shots.Count * 0.35f)
                return Tip("MOVING", now, "Let the first shot settle", "Estabiliza el primer tiro",
                    "Release the movement key and fire once the movement error closes.",
                    "Suelta la tecla de movimiento y dispara cuando se cierre el indicador de error.",
                    $"{unstableMisses} misses in {unstable} shots with movement error", $"{unstableMisses} fallos en {unstable} tiros con error de movimiento");
        }

        // ---- sprays too long for the distance (bot drills with rifles)
        if (botDrill && shots.Count >= 10 && Ready("SPRAY", now))
        {
            int late = 0, lateHits = 0, run = 0;
            for (int i = 0; i < shots.Count; i++)
            {
                run = i > 0 && shots[i].T - shots[i - 1].T < 0.16f ? run + 1 : 0;
                if (run >= 5) { late++; if (shots[i].Hit) lateHits++; }
            }
            if (late >= 6 && lateHits <= late * 0.2f)
                return Tip("SPRAY", now, "Shorter bursts", "Ráfagas más cortas",
                    "After the 5th bullet the gun climbs: fire 3–5, let it reset, fire again.",
                    "Después de la 5.ª bala el arma sube: dispara 3–5, deja que se recupere y repite.",
                    $"{lateHits} of {late} bullets after the 5th hit", $"{lateHits} de {late} balas tras la 5.ª acertaron");
        }

        // ---- crosshair placement at first sight (bot_seen: A = angle off the crosshair, B = vertical, + = too high)
        var seen = events.Where(e => e.Kind == "bot_seen").ToList();
        if (seen.Count >= 3)
        {
            float vert = seen.Average(e => e.B), off = seen.Average(e => e.A);
            if (vert < -1.6f && Ready("XLOW", now))
                return Tip("XLOW", now, "Crosshair too low", "Mira demasiado baja",
                    "Keep it at head height on the angle you expect: you won't need to flick up.",
                    "Mantenla a la altura de la cabeza en el ángulo que esperas: no tendrás que corregir hacia arriba.",
                    $"enemies appeared {-vert:0.0}° above your crosshair", $"los enemigos aparecieron {-vert:0.0}° por encima de tu mira");
            if (vert > 1.6f && Ready("XHIGH", now))
                return Tip("XHIGH", now, "Crosshair too high", "Mira demasiado alta",
                    "Lower it to head level: aiming over heads means a downward correction every time.",
                    "Bájala al nivel de la cabeza: apuntar por encima obliga a corregir hacia abajo siempre.",
                    $"enemies appeared {vert:0.0}° below your crosshair", $"los enemigos aparecieron {vert:0.0}° por debajo de tu mira");
            if (off > 14f && Ready("XFAR", now))
                return Tip("XFAR", now, "Pre-aim the angle", "Pre-apunta el ángulo",
                    "Point the crosshair at the corner an enemy will come from, not at the wall.",
                    "Pon la mira en la esquina por la que saldrá el enemigo, no en la pared.",
                    $"enemies appeared {off:0}° from your crosshair on average", $"los enemigos aparecieron a {off:0}° de tu mira de media");
        }

        // ---- overshoot / stopping short on flicks (static targets). The same measure as the after-run coach
        // (RunAnalysis: where the primary submovement of each flick ends, along the flick, relative to the target's
        // radius), computed on a snapshot of the last seconds off the main thread (see PollFlicks).
        if (Ready("FLICK", now) && flick is { } fl && now - fl.At <= FlickWindow)
        {
            int n = fl.Over + fl.Under;
            if (CmdLine.Dev && CmdLine.Has("--livecoach-debug"))
                Godot.GD.Print($"[livecoach] t={now:0} flicks {fl.Flicks} over {fl.Over} ({fl.OverDeg:0.0}°, {fl.OverPct:0}%, r {fl.OverR:0.0}°) under {fl.Under} gain {fl.Gain:0.00} (snapshot at {fl.At:0.0})");
            // The after-run coach's thresholds (Assess: OVERFLICK / UNDERFLICK), a little stricter on the smaller sample:
            // most flicks off the target end past it, by more than 1.5 target radii and 4% of the distance; or the
            // flicks cover clearly less than the distance and nearly all off-target ones stop short. Ending a little
            // short is the normal human pattern and never triggers a cue.
            float underShare = n > 0 ? fl.Under / (float)n : 0;
            if (n >= 6 && fl.Over >= n * 0.65f && fl.Over >= fl.Flicks * .25f && fl.OverDeg > fl.OverR)
                return Tip("FLICK", now, "You overshoot", "Te pasas del objetivo",
                    "Slow down the last part of the flick; let the crosshair land, then click.",
                    "Frena la última parte del flick: deja que la mira se asiente y luego dispara.",
                    $"{fl.Over} of your last {fl.Flicks} flicks went {fl.OverDeg:0.0}° past the target before correcting",
                    $"{fl.Over} de tus últimos {fl.Flicks} flicks se pasaron {fl.OverDeg:0.0}° del objetivo antes de corregir");
            if (n >= 6 && (fl.Gain < 0.85f && underShare >= 0.85f || fl.Gain < 0.75f && underShare >= 0.7f))
                return Tip("FLICK", now, "You stop short", "Te quedas corto",
                    "Commit to the flick: a full arm/wrist motion, then the small correction.",
                    "Comprométete con el flick: movimiento completo y luego la pequeña corrección.",
                    $"your flicks cover {fl.Gain * 100:0}% of the distance; {fl.Under} of the last {fl.Flicks} stopped before the target",
                    $"tus flicks recorren el {fl.Gain * 100:0}% de la distancia; {fl.Under} de los últimos {fl.Flicks} se quedaron antes del objetivo");
        }

        if (flick is { Flicks: >= 8 } measured && now - measured.At <= FlickWindow)
        {
            if (measured.Over >= measured.Flicks * .25f && measured.Under >= measured.Flicks * .25f && Ready("MIXED", now))
                return Tip("MIXED", now, "Inconsistent stopping", "Frenado irregular",
                    "Keep sensitivity fixed; land on the center at a steady pace.", "Mantén la sensibilidad; aterriza en el centro a un ritmo constante.",
                    $"{measured.Over} long and {measured.Under} short movements in {measured.Flicks} attempts",
                    $"{measured.Over} sobrepasos y {measured.Under} cortos en {measured.Flicks} intentos");
            if (measured.Corrections >= 1.5f && Ready("CORRECT", now))
                return Tip("CORRECT", now, "Too many corrections", "Demasiadas correcciones",
                    "Slow the initial movement and make one deliberate correction before firing.",
                    "Controla el primer gesto y haz una corrección deliberada antes de disparar.",
                    $"{measured.Corrections:0.0} corrections per movement across {measured.Flicks} attempts",
                    $"{measured.Corrections:0.0} correcciones por movimiento en {measured.Flicks} intentos");
        }
        if (staticDrill && RunAnalysis.StaticTargetMode(tel.Mode) && Ready("MICRO", now))
        {
            var first = shots.Where(s => s.FocusId != 0 && s.Accurate && s.Speed < .25f && s.FocusRadius > 0)
                .GroupBy(s => s.FocusId).Select(g => g.First()).ToArray();
            int outside = first.Count(s => !s.Hit && s.Err > s.FocusRadius);
            if (first.Length >= 8 && outside > first.Length * .5f)
                return Tip("MICRO", now, "Confirm before firing", "Confirma antes de disparar",
                    "Use one small correction before the click.", "Haz una corrección pequeña antes del clic.",
                    $"{outside}/{first.Length} initial shots outside the target in the last {Window:0} s",
                    $"{outside}/{first.Length} disparos iniciales fuera del objetivo en los últimos {Window:0} s");
            int direct = first.Count(s => s.Hit);
            if (first.Length >= 12 && direct >= first.Length * .85f && Ready("FIRST_OK", now))
                return Tip("FIRST_OK", now, "Clean opening shots", "Buenos primeros disparos",
                    "Keep that rhythm and aim to reach the center in one motion.",
                    "Conserva ese ritmo e intenta llegar al centro en un solo gesto.",
                    $"{direct}/{first.Length} targets hit on the first shot", $"{direct}/{first.Length} blancos acertados al primer tiro", positive: true);
        }

        // ---- tracking: distance from the target while firing
        if (trackingDrill && Ready("TRACK", now))
        {
            int firstFrame = tel.Frames.FindLastIndex(f => f.T < from) + 1;
            var fr = tel.Frames.Skip(firstFrame).Where(f => f.FocusId != 0 && f.Has(FrameFlags.Firing)).ToList();
            if (fr.Count >= 120)
            {
                float on = fr.Count(f => f.FocusErr <= f.FocusRadius) / (float)fr.Count;
                float err = fr.Average(f => f.FocusErr);
                if (on < 0.35f)
                    return Tip("TRACK", now, "Smoother tracking", "Seguimiento más suave",
                        "Match the target's speed with your arm, not quick wrist corrections; re-centre after every reversal.",
                        "Iguala la velocidad del objetivo con el brazo, sin correcciones bruscas de muñeca; re-centra tras cada cambio.",
                        $"on target {on * 100:0}% of the time, {err:0.0}° off on average", $"sobre el objetivo el {on * 100:0}% del tiempo, a {err:0.0}° de media");
                if (on > 0.62f && Ready("TRACKOK", now))
                    return Tip("TRACKOK", now, "Locked on", "Bien enganchado",
                        "Keep that rhythm.", "Mantén ese ritmo.",
                        $"on target {on * 100:0}% of the last {Window:0} s", $"sobre el objetivo el {on * 100:0}% de los últimos {Window:0} s", positive: true);
            }
        }

        // ---- headshots (bot drills)
        int hits = shots.Count(s => s.Hit);
        if (botDrill && hits >= 8 && Ready("HEAD", now))
        {
            int heads = shots.Count(s => s.Zone == 0);
            if (heads <= hits * 0.12f)
                return Tip("HEAD", now, "Aim for the head", "Apunta a la cabeza",
                    "Head level is where the first bullet goes: raise the crosshair before the duel starts.",
                    "La primera bala va donde está tu mira: súbela a la cabeza antes del duelo.",
                    $"{heads} headshots in {hits} hits", $"{heads} tiros a la cabeza en {hits} impactos");
            if (heads >= hits * 0.45f && Ready("HEADOK", now))
                return Tip("HEADOK", now, "Great headshot rate", "Gran porcentaje a la cabeza",
                    "Keep the crosshair there.", "Mantén la mira ahí.",
                    $"{heads} of {hits} hits on the head", $"{heads} de {hits} impactos en la cabeza", positive: true);
        }

        // ---- deaths while running (map / deathmatch)
        if (movementDrill && Ready("DIERUN", now))
        {
            int runningDeaths = 0, deaths = 0;
            foreach (var e in tel.Events.Where(e => e.Kind == "died" && e.T >= now - 40f))
            {
                deaths++;
                var f = tel.Frames.LastOrDefault(x => x.T <= e.T);
                if (f.Speed > 3.4f) runningDeaths++;
            }
            if (runningDeaths >= 2 && runningDeaths >= deaths * 0.6f)
                return Tip("DIERUN", now, "You die while running", "Mueres mientras corres",
                    "Walk (shift) near angles and stop before a peek: running makes you loud and inaccurate.",
                    "Camina (shift) cerca de los ángulos y párate antes de asomarte: correr te hace ruidoso e impreciso.",
                    $"{runningDeaths} of your last {deaths} deaths were at full speed", $"{runningDeaths} de tus últimas {deaths} muertes fueron a toda velocidad");
        }
        return null;
    }
}
