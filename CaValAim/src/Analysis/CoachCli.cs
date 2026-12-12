using System.Diagnostics;
using System.Globalization;
using System.Text;
using Godot;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Modes;

namespace CaValAim.Analysis;

/// <summary>
/// Dev tool: "&lt;godot&gt; --headless --path . -- --coach-analyze &lt;dir-with-.vtt-files&gt; [--brief] [--out file]"
/// prints, per telemetry file, the coach's metrics + run review (issues, summary, strengths), then a skill profile and
/// sens advice built from all files (via a temporary StatsStore), then quits.
/// "--coach-selftest" additionally runs synthetic event-only cases (reaction / movement / flash) the simulated
/// player can't produce. "--insights" adds each run's Rewind insights (time-to-hit split, flick sectors, shots, moment
/// counts with examples); "--insights-trials" also lists every engagement's timeline. "--plays" adds the play-by-play
/// review (every engagement / spray / reaction / round judged on its own, as the play list shows it).
/// "--replay-check" checks each run's 3D Rewind sidecar (.vtr): present, 60 Hz, one PlayerShot per shot, BotDie ≥ kills,
/// monotonic time, size. "--replay-selftest" (also part of "--coach-selftest") round-trips a synthetic recording.
/// </summary>
public static class CoachCli
{
    static readonly StringBuilder Out = new();

    static void P(string s = "") { GD.Print(s); Out.AppendLine(s); }
    static bool trialDump, replayDump;
    static string F(FormattableString s) => FormattableString.Invariant(s);

    public static void Run(string[] args)
    {
        int i = Array.IndexOf(args, "--coach-analyze");
        var dir = i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : RunTelemetry.Dir;
        bool brief = args.Contains("--brief");
        bool insights = args.Contains("--insights") || args.Contains("--insights-trials");
        bool plays = args.Contains("--plays");
        bool timeline = args.Contains("--timeline") || args.Contains("--timeline-seconds");
        bool timelineSeconds = args.Contains("--timeline-seconds");
        trialDump = args.Contains("--insights-trials");
        bool replayCheck = args.Contains("--replay-check") || args.Contains("--replay-dump");
        replayDump = args.Contains("--replay-dump");
        int oi = Array.IndexOf(args, "--out");
        string? outFile = oi >= 0 && oi + 1 < args.Length ? args[oi + 1] : null;

        // --fake-sessions N: spread the files over N sessions (1 h apart) to exercise the sens advice's session guardrail.
        int fsi = Array.IndexOf(args, "--fake-sessions");
        int fakeSessions = fsi >= 0 && fsi + 1 < args.Length && int.TryParse(args[fsi + 1], out var fsn) ? Math.Max(1, fsn) : 0;
        var store = new StatsStore();
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.vtt").OrderBy(x => x).ToList() : new List<string>();
        float sens = 0; int dpi = 800;
        foreach (var f in files)
        {
            var t = RunTelemetry.Load(f);
            if (t == null) { P($"{Path.GetFileName(f)}: unreadable"); continue; }
            var sw = Stopwatch.StartNew();
            var m = Coach.Summarize(t);
            var rv = Coach.ReviewRun(t, m, t.Tier);
            sw.Stop();
            sens = t.Sens; dpi = t.Dpi;
            // contiguous blocks of files → sessions, oldest block first
            var when = fakeSessions > 0 ? t.When.AddHours(-(fakeSessions - 1 - files.IndexOf(f) * fakeSessions / files.Count) * 1.0) : t.When;
            store.Runs.Add(new RunRecord { Mode = t.Mode, When = when, Tier = t.Tier, Sens = t.Sens, Map = t.Map, Metrics = m, TelemetryFile = f });
            var all = Assess.Run(m, true, t.Tier).Issues; // every triggered rule, not just the top 3
            P(F($"=== {Path.GetFileName(f)}  mode={t.Mode} tier={t.Tier} sens={t.Sens:0.###} dpi={t.Dpi} ({SensAdvisor.Cm360(t.Sens, t.Dpi):0.0} cm/360) frames={t.Frames.Count} shots={t.Shots.Count} events={t.Events.Count} dur={t.Duration:0.0}s analysed in {sw.ElapsedMilliseconds} ms"));
            P("  triggered: " + (all.Count == 0 ? "(none)" : string.Join(", ", all.Select(x => x.D.Id + (x.Possible ? "?" : "") + "/" + x.D.Severity))));
            if (!brief)
            {
                P("  metrics: " + string.Join("  ", m.OrderBy(k => k.Key).Select(k => F($"{k.Key}={k.Value:0.###}"))));
                foreach (var d in rv.Issues) PrintDiag(d);
            }
            else P("  key: " + KeyMetrics(m));
            P("  summary: " + rv.Summary);
            foreach (var s in rv.Strengths) P("  + " + s);
            if (plays) PrintPlays(rv.Plays);
            if (timeline) PrintTimeline(rv.Plays?.Timeline, timelineSeconds);
            if (insights) PrintInsights(t);
            if (replayCheck) ReplayCheck(f, t);
        }

        if (args.Contains("--coach-selftest")) SelfTest();
        if (args.Contains("--coach-selftest") || args.Contains("--replay-selftest")) ReplaySelfTest();
        if (args.Contains("--coach-selftest") || args.Contains("--recordings-selftest")) RecordingsSelfTest();
        if (args.Contains("--coach-selftest")) FeedSelfTest();

        // --coach-stats <stats.json>: build the profile from a (copied) stats file instead, exactly as the game does
        // (stored per-run metrics; telemetry paths are looked up next to it in "telemetry\"). Read-only.
        int si = Array.IndexOf(args, "--coach-stats");
        if (si >= 0 && si + 1 < args.Length && File.Exists(args[si + 1]))
        {
            var path = args[si + 1];
            var opts = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
            store = System.Text.Json.JsonSerializer.Deserialize<StatsStore>(File.ReadAllText(path), opts) ?? new StatsStore();
            store.Runs.RemoveAll(r => r == null);
            var tdir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", "telemetry");
            foreach (var r in store.Runs)
                if (!string.IsNullOrEmpty(r.TelemetryFile)) r.TelemetryFile = Path.Combine(tdir, Path.GetFileName(r.TelemetryFile));
            var last = store.Runs.Where(r => r.Sens > 0).OrderBy(r => r.When).LastOrDefault();
            if (last != null) sens = last.Sens;
            P(F($"##### STATS {path}: {store.Runs.Count} runs, {store.Runs.Count(r => r.Metrics is { Count: > 0 })} with metrics"));
        }

        if (store.Runs.Count > 0)
        {
            var sw = Stopwatch.StartNew();
            var prof = Coach.BuildProfile(store, sens, dpi);
            sw.Stop();
            P();
            P(F($"##### PROFILE from {prof.RunsAnalyzed} runs (built in {sw.ElapsedMilliseconds} ms): overall {(prof.OverallTier < 0 ? "unrated" : $"{prof.OverallTier:0.00} {Coach.RankName(prof.OverallTier)}")}, evidence {prof.OverallConfidence:0.00}"));
            if (prof.SensLab?.Comparison is { } compared) P("  matched sens: " + compared.Describe(Loc.Spanish));
            foreach (var s in prof.Skills)
                P(F($"  {Coach.SkillName(s.Skill),-30} tier {s.Tier,5:0.00} conf {s.Confidence:0.00} n={s.Samples,-5} {s.Headline}"));
            if (args.Contains("--explain"))
            {
                // How the numbers were reached: every benchmark component and the overall's robust mean + shrinkage.
                var agg0 = Agg.Aggregate(store.Runs.Where(r => r.Metrics is { Count: > 0 } && r.Mode != "sensfinder")
                    .Select(r => (r.When, RunAnalysis.Normalize(r.Mode, r.Tier, r.Metrics!))), DateTime.Now);
                var a0 = Assess.Run(agg0, false, 1);
                foreach (var line in a0.Trace) P("  · " + line);
                P("  agg: " + KeyMetrics(agg0));
            }
            P("  problems:");
            foreach (var d in prof.Problems) PrintDiag(d);
            P("  strengths:");
            foreach (var s in prof.Strengths) P("    + " + s);
            if (prof.Sens is { } a)
                P(F($"  sens: {a.Direction} {a.CurrentSens:0.000} -> {a.RecommendedSens:0.000} ({a.CurrentCm360:0.0} -> {a.RecommendedCm360:0.0} cm/360) conf {a.Confidence:0.00}: {a.Reason}"));
            // Raw sens signals for debugging (ignores the session / cool-down guardrails).
            var agg = Agg.Aggregate(store.Runs.Select(r => (r.When, r.Metrics!)), DateTime.Now);
            var (delta, h, c, used) = SensAdvisor.Step(agg, Assess.Run(agg, false, store.Runs[^1].Tier).RefTier);
            P(F($"  sens signals: Δ={delta:0.000} H={h:0.00} c̄={c:0.00} ") + string.Join(" ", used.Select(u => F($"{u.Key}={u.H:0.00}(c{u.C:0.00})"))));
        }
        if (outFile != null) { try { File.WriteAllText(outFile, Out.ToString()); } catch (Exception e) { GD.PrintErr(e.Message); } }
    }

    static void PrintDiag(Diagnosis d)
    {
        P($"    [{d.Severity}] {d.Id} ({d.Skill}): {d.Title}");
        P($"        evidence: {d.Evidence}");
        P($"        why: {d.Why}");
        P($"        fix: {string.Join(" | ", d.Fixes)}");
        P($"        drills: {string.Join(", ", d.Drills)}");
    }

    /// <summary>"--plays": the per-play review of one run (what the play-by-play screen shows).</summary>
    static void PrintPlays(PlayAnalysis? a)
    {
        if (a == null) { P("  plays: (none)"); return; }
        P(F($"  plays: kind={a.Kind} n={a.Plays.Count} avg={a.Average:0.0} S={a.Excellent} A={a.Good} B={a.Fair} fix={a.Poor} drills={string.Join(",", a.Drills)}"));
        P("  verdict: " + a.Verdict);
        foreach (var p in a.Plays)
            P(F($"    #{p.Index:00} {p.Letter} [{p.T0,7:0.00}-{p.T1,7:0.00}s] {p.Kind,-10} {p.Title} | {p.Detail} | {p.Advice} | drills={string.Join(",", p.Drills)}"));
    }

    /// <summary>"--timeline": the second-by-second read of one run; "--timeline-seconds" also prints every second.</summary>
    static void PrintTimeline(RunTimeline? tl, bool eachSecond)
    {
        if (tl == null) { P("  timeline: (none)"); return; }
        var s = tl.Summary;
        P(F($"  timeline: {s.Seconds} s in {tl.Bucket:0.##} s buckets, scored={s.ScoredSeconds} active={s.ActiveSeconds} aim={s.AimSeconds} dead={s.DeadSeconds}"));
        P(F($"    shots={s.Shots} hits={s.Hits} hs={s.HeadshotPct * 100:0.#}% acc={s.Accuracy * 100:0.#}% ontarget={s.OnTargetPct * 100:0.#}% err={s.AimErrDeg:0.00}° moving={s.MovingShotPct * 100:0.#}%"));
        P(F($"    score avg={s.Average:0.0} sd={s.Consistency:0.0} first={s.FirstThird:0.0} last={s.LastThird:0.0} trend={s.Trend:+0.0;-0.0} best={s.BestSecond}@{s.BestScore} worst={s.WorstSecond}@{s.WorstScore}"));
        foreach (var f in tl.Findings)
            P(F($"    finding {f.Code} [{f.T0:0.00}-{f.T1:0.00}] a={f.A:0.###} b={f.B:0.###} n={f.N} tone={f.Tone} title={f.Title()}"));
        if (!eachSecond) return;
        foreach (var x in tl.Seconds)
            P(F($"    {x.Index,4} {x.T,8:0.00}s score={x.Score,3} {x.Tag,-8} frames={x.Frames,3} focus={x.FocusFrames,3} on={x.OnTargetPct * 100,5:0.#}% err={x.AimErrDeg,5:0.00}° shots={x.Shots,2} hits={x.Hits,2} spd={x.SpeedAvg:0.0} ev={x.Events,2}"));
    }


    /// <summary>"--insights": the Rewind data of one run (engagements, time-to-hit split, flick sectors, shots, moments).</summary>
    static void PrintInsights(RunTelemetry t)
    {
        var sw = Stopwatch.StartNew();
        // Not RunInsights.Build: that swallows failures (the game must never crash on them), the check must see them.
        var ins = new RunInsights { Run = t };
        try { InsightsBuilder.Fill(ins); }
        catch (Exception e) { P($"  insights Exception: {e}"); return; }
        sw.Stop();
        var tr = ins.Trials;
        P(F($"  insights ({sw.ElapsedMilliseconds} ms): trials={tr.Count} flicks={tr.Count(x => x.HasPrimary)} hits={tr.Count(x => x.Hit)} shots={ins.Shots} scatter={ins.Scatter.Count}") +
          F($" first-bullet={ins.FirstBulletAcc * 100:0.#}% ({ins.FirstHits}/{ins.FirstShots}) moving-shots={ins.MovingShotPct:0.#}%"));
        var k = ins.Ttk;
        float sum = k.ReactMs + k.FlickMs + k.SettleMs + k.ClickMs;
        // Per engagement the split is valid only if appear ≤ onset ≤ flick end ≤ on target ≤ hit (the medians above
        // needn't add up exactly: they're medians of a mixed sample).
        var full = tr.Where(x => x.Hit && !float.IsNaN(x.TOnset) && !float.IsNaN(x.TPrimEnd) && !float.IsNaN(x.TOnTarget) && !float.IsNaN(x.THit)).ToList();
        int unordered = full.Count(x => !(x.T0 <= x.TOnset + 1e-4f && x.TOnset <= x.TPrimEnd + 1e-4f && x.TPrimEnd <= x.TOnTarget + 1e-4f && x.TOnTarget <= x.THit + 1e-4f));
        P(F($"  ttk: n={k.N} react={k.ReactMs:0} flick={k.FlickMs:0} settle={k.SettleMs:0} click={k.ClickMs:0} sum={sum:0} total={k.TotalMs:0} trials={full.Count} unordered={unordered}"));
        string[] dirs = { "R", "UR", "U", "UL", "L", "DL", "D", "DR" };
        P("  sectors: " + string.Join("  ", Enumerable.Range(0, 8).Where(s => ins.SectorN[s] > 0)
            .Select(s => F($"{dirs[s]} n={ins.SectorN[s]} over={ins.SectorOver[s]} under={ins.SectorUnder[s]} gain={ins.SectorGain[s]:0.00}"))));
        var groups = ins.Moments.GroupBy(m => m.Code).OrderByDescending(g => g.Count()).ToList();
        P("  moment-counts: " + (groups.Count == 0 ? "(none)" : string.Join(" ", groups.Select(g => $"{g.Key}={g.Count()}"))));
        foreach (var g in groups)
            P($"    {g.Key}: " + string.Join(" | ", g.Take(3).Select(m => F($"[{m.T0:0.00}-{m.T1:0.00}s{(m.Trial >= 0 ? $" #{m.Trial}" : "")}] {m.Label}"))));
        if (!trialDump) return;
        for (int i = 0; i < tr.Count; i++)
        {
            var x = tr[i];
            P(F($"    #{i} id={x.Id}{(x.Bot ? " bot" : "")}{(x.Hit ? " hit" : "")} t0={x.T0:0.000} onset={x.TOnset - x.T0:+0.000} prim={x.TPrimEnd - x.T0:+0.000} on={x.TOnTarget - x.T0:+0.000} shot={x.TShot - x.T0:+0.000} hit={x.THit - x.T0:+0.000} end={x.TEnd - x.T0:+0.000}") +
              F($" A={x.AmpDeg:0.0} r={x.RadiusDeg:0.00} dir={x.DirDeg:0} gain={x.Gain:0.00}{(x.Over ? " over" : x.Under ? " under" : "")} nc={x.Corrections} first={(x.HasFirstShot ? (x.FirstHit ? "hit" : "miss") : "-")} errR={x.FirstShotErrR:0.0}"));
        }
    }

    static string KeyMetrics(Dictionary<string, float> m)
    {
        string[] keys =
        {
            "flick.n", "flick.onset_ms", "flick.gain", "flick.overshoot_share", "flick.mean_overshoot_deg", "flick.end_err_pct", "flick.nc", "flick.tc_ms",
            "flick.dwell_ms", "flick.snap_share", "flick.premature_share", "flick.eta", "flick.eta_p", "flick.end_y_deg", "flick.ttk_hit_ms", "speed.tier", "head.fsh_pct",
            "flick.dir_left_err_r", "flick.dir_right_err_r", "flick.dir_up_err_r", "flick.dir_down_err_r",
            "flick.dir_left_n", "flick.dir_right_n", "flick.dir_up_n", "flick.dir_down_n",
            "flick.tremor_r", "flick.tremor_share", "flick.end_scatter_r",
            "track.ontarget", "track.lag_deg", "track.tau_ms", "track.jitter", "track.reacq_ms", "track.overrun_deg",
            "xhair.n", "xhair.err_deg", "xhair.pitch_deg", "xhair.h_deg", "spray.n", "spray.v", "spray.h", "spray.delay_ms", "react.ms",
        };
        return string.Join(" ", keys.Where(m.ContainsKey).Select(k => F($"{k}={m[k]:0.##}")));
    }

    /// <summary>Synthetic event-only runs for the rules the simulated player can't reach.</summary>
    static void SelfTest()
    {
        P();
        P("##### SELF-TEST (synthetic events)");
        var history = Enumerable.Range(0, 96).Select(i => new RunRecord
        {
            Mode = "flick", Sens = 0.35f, Tier = 1, Shots = 40,
            Accuracy = i % 2 == 0 ? 0.35f : 0.85f,
        }).Reverse().ToArray();
        var forecast = CoachNetwork.Forecast(history, 0.35f, 1).SingleOrDefault();
        bool learns = forecast is { Accuracy: < 0.5f, ValidationRuns: 24 }
            && CoachNetwork.Forecast(history.Take(23), 0.35f, 1).Count == 0
            && CoachNetwork.Forecast(history, 0.42f, 1).Count == 0;
        P($"  {(learns ? "PASS" : "FAIL")} neural accuracy forecast (held-out prediction and sample gates)");
        var botMetrics = new Dictionary<string, float> { ["sens.n"] = 18, ["sens.over"] = 10, ["sens.under"] = 1 };
        var botFeedback = SensLab.Feedback(botMetrics, 1);
        var followUp = CoachPlan.FromRun(new RunReview { Sens = botFeedback });
        botMetrics["sens.changed"] = 1;
        bool botSens = botFeedback.Verdict == SensVerdict.Overshoot && followUp.Steps[0].Drill == "flickx:settle-confirm"
            && followUp.Steps[0].Source?.Fixes.Length > 0 && !SensLab.Feedback(botMetrics, 1).HasData;
        P($"  {(botSens ? "PASS" : "FAIL")} sensitivity evidence from bot drills generates a task and excludes mixed settings");
        var control = new RunTelemetry { Mode = "peek", Sens = 0.35f, Dpi = 800 };
        for (int i = 0; i < 60; i++)
            control.Frames.Add(new FrameSample { T = i / 60f, Yaw = i * 0.1f, FocusYaw = 5 - i * 0.1f,
                FocusId = 7, FocusRadius = 0.5f, Flags = (byte)FrameFlags.Alive });
        var motion = new RunAnalysis.TrialResult { TrialId = 7, HasPrimary = true, TsP = 0.4, TeP = 0.7, R = 0.5f };
        bool clean = RunAnalysis.CleanAimSample(new Prep(control), motion);
        var moved = control.Frames[36];
        moved.FocusYaw += 1;
        control.Frames[36] = moved;
        bool rejectsMovement = !RunAnalysis.CleanAimSample(new Prep(control), motion);
        moved.FocusYaw -= 1;
        moved.Flags |= (byte)FrameFlags.Firing;
        control.Frames[36] = moved;
        bool rejectsShot = !RunAnalysis.CleanAimSample(new Prep(control), motion);
        P($"  {(clean && rejectsMovement && rejectsShot ? "PASS" : "FAIL")} controlled aim sample rejects target movement and firing");

        var gun = new CaValAim.Game.Weapon.WeaponController(Weapons.Get(WeaponKind.Vandal)!);
        var view = new PlayerView();
        var mover = new Mover();
        var gunRng = new Random(29);
        gun.Tick(0, 1f / 120, view, mover, gunRng, true, true, false, false, false);
        gun.Ammo = gun.Reserve = 0;
        for (int i = 1; i <= 72; i++)
            gun.Tick(i / 120f, 1f / 120, view, mover, gunRng, true, false, false, false, false);
        bool settles = gun.Heat == 0 && view.RecoilPitch == 0;
        gun.ResetRecoil();
        gun.Ammo = 2;
        bool fires = gun.Tick(0, 1f / 120, view, mover, gunRng, true, true, false, false, false).Count == 1;
        P($"  {(settles && fires ? "PASS" : "FAIL")} weapon recovery with an empty magazine and reset cadence");
        var rng = new Random(7);
        float G(float mean, float sd) => mean + sd * (float)(Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble()));
        RunTelemetry Mk(string mode)
        {
            var t = new RunTelemetry { Mode = mode, Tier = 1, Sens = 0.35f, Dpi = 800, Weapon = "Vandal", When = DateTime.Now };
            for (int k = 0; k < 2400; k++) t.Frames.Add(new FrameSample { T = k / 60f, Flags = (byte)(FrameFlags.Alive | FrameFlags.Accurate) });
            return t;
        }
        void Case(string name, RunTelemetry t, params string[] expect)
        {
            var m = Coach.Summarize(t);
            var ids = Assess.Run(m, true, t.Tier).Issues.Select(x => x.D.Id).ToList();
            bool ok = expect.All(ids.Contains) && (expect.Length > 0 || ids.Count == 0);
            P($"  {(ok ? "PASS" : "FAIL")} {name}: expected [{string.Join(",", expect)}] got [{string.Join(",", ids)}]  key: {KeyMetrics(m)} " +
              string.Join(" ", m.Where(k => k.Key.StartsWith("move.") || k.Key.StartsWith("flash.")).Select(k => F($"{k.Key}={k.Value:0.#}"))));
        }
        // Reaction: slow vs good.
        var slow = Mk("reaction"); for (int k = 0; k < 12; k++) slow.Events.Add(new TelemetryEvent(k * 3, "reaction", G(345, 30)));
        Case("slow reaction", slow, "SLOW_REACT");
        var fast = Mk("reaction"); for (int k = 0; k < 12; k++) fast.Events.Add(new TelemetryEvent(k * 3, "reaction", G(215, 20)));
        Case("good reaction", fast);
        // Movement: run-and-gun + no counter-strafing vs disciplined.
        var rg = Mk("counterstrafe");
        for (int k = 0; k < 40; k++)
        {
            rg.Events.Add(new TelemetryEvent(k + 0.5f, "stop", G(112, 6), rng.NextDouble() < 0.15 ? 1 : 0));
            rg.Shots.Add(new ShotSample { T = k + 0.45f, Zone = -1, Speed = rng.NextDouble() < 0.45 ? 4.2f : 0.4f, FocusRadius = 0.6f });
        }
        Case("run-and-gun", rg, "RUN_GUN", "CLUMSY_MOVE");
        var disc = Mk("counterstrafe");
        for (int k = 0; k < 40; k++)
        {
            disc.Events.Add(new TelemetryEvent(k + 0.5f, "stop", G(100, 4), rng.NextDouble() < 0.85 ? 1 : 0));
            disc.Shots.Add(new ShotSample { T = k + 0.75f, Zone = 0, Speed = 0.3f, FocusRadius = 0.6f });
        }
        Case("disciplined movement", disc);
        // Flash: late turns vs quick.
        var fl = Mk("flashmap"); for (int k = 0; k < 10; k++) fl.Events.Add(new TelemetryEvent(k * 8, "flash", 1, G(720, 60)));
        Case("late flash turns", fl, "FLASH_SLOW");
        var ff = Mk("flashmap"); for (int k = 0; k < 10; k++) ff.Events.Add(new TelemetryEvent(k * 8, "flash", 0, G(360, 40)));
        Case("quick flash turns", ff);
        // Crosshair placement from events alone.
        var xl = Mk("peek"); for (int k = 0; k < 20; k++) { float b = G(-3.4f, 0.6f), h = G(2.0f, 0.8f); xl.Events.Add(new TelemetryEvent(k * 2, "bot_seen", MathF.Sqrt(b * b + h * h), b)); }
        Case("low crosshair", xl, "XHAIR_LOW");

        // Rewind insights: per-instance moments on the same synthetic runs; malformed runs must not throw.
        void InsCase(string name, RunTelemetry t, string code, int min, int max)
        {
            var ins = new RunInsights { Run = t };
            string err = "";
            try { InsightsBuilder.Fill(ins); } catch (Exception e) { err = e.GetType().Name + ": " + e.Message; }
            int n = ins.Moments.Count(m => m.Code == code);
            bool sorted = ins.Moments.Zip(ins.Moments.Skip(1)).All(z => z.First.T0 <= z.Second.T0);
            bool ok = err.Length == 0 && n >= min && n <= max && sorted;
            P(F($"  {(ok ? "PASS" : "FAIL")} insights {name}: {code}={n} (expected {min}–{max}), {ins.Moments.Count} moments{(sorted ? "" : " NOT SORTED")}{(err.Length > 0 ? " threw " + err : "")}"));
        }
        InsCase("slow reaction", slow, "SLOW_REACT", 9, 12);
        InsCase("good reaction", fast, "SLOW_REACT", 0, 1);
        InsCase("run-and-gun", rg, "RUN_GUN", 5, 40);
        InsCase("disciplined movement", disc, "RUN_GUN", 0, 0);
        InsCase("late flash turns", fl, "FLASH_SLOW", 10, 10);
        InsCase("quick flash turns", ff, "FLASH_SLOW", 0, 0);
        InsCase("low crosshair", xl, "XHAIR_LOW", 15, 20);
        InsCase("no frames", new RunTelemetry { Mode = "flick" }, "MISS", 0, 0);
        var bad = Mk("flick");
        for (int k = 0; k < 50; k++) bad.Frames[k] = new FrameSample { T = k % 7 == 0 ? float.NaN : k / 60f, Yaw = float.PositiveInfinity, FocusId = k % 3, FocusRadius = float.NaN };
        bad.Shots.Add(new ShotSample { T = float.NaN, Zone = -1, FocusId = 1, FocusRadius = 0 });
        bad.Shots.Add(new ShotSample { T = 1, Zone = -1, FocusId = 1, FocusRadius = 0.5f, ErrYaw = float.NaN });
        bad.Events.Add(new TelemetryEvent(float.NaN, "kill", float.NaN, 1));
        bad.Events.Add(new TelemetryEvent(2, "bot_seen", float.NaN, float.NaN));
        InsCase("corrupt run", bad, "MISS", 0, 1);

        // Sens advice guardrails on synthetic per-run metrics (refTier 2 bands: N_c 1.7, J 0.55, τ 160 ms).
        var now = DateTime.Now;
        Dictionary<string, float> Over() => new()
        {
            ["flick.n_off"] = 60, ["flick.overshoot_share"] = 0.9f, ["flick.n_hit"] = 50, ["flick.nc"] = 2.6f, ["flick.n_corr"] = 120, ["flick.corr_amp_r"] = 1.2f,
            ["track.secs"] = 70, ["track.reversals"] = 30, ["track.jitter"] = 0.85f, ["track.tau_ms"] = 150,
        };
        Dictionary<string, float> Under() => new()
        {
            ["flick.n_off"] = 60, ["flick.n_over"] = 6, ["flick.n_under"] = 54, ["flick.overshoot_share"] = 0.1f,
            ["flick.n_hit"] = 50, ["flick.nc"] = 1.0f, ["flick.n_corr"] = 50, ["flick.corr_amp_r"] = 1.2f,
            ["flick.n_small"] = 60, ["flick.n_large"] = 60, ["flick.gain_small"] = 0.98f, ["flick.gain_large"] = 0.78f,
            ["track.secs"] = 70, ["track.reversals"] = 30, ["track.jitter"] = 0.55f, ["track.tau_ms"] = 160,
        };
        Dictionary<string, float> Neutral() => new()
        {
            ["flick.n_off"] = 60, ["flick.overshoot_share"] = 0.4f, ["flick.n_hit"] = 50, ["flick.nc"] = 1.7f, ["flick.n_corr"] = 80, ["flick.corr_amp_r"] = 1.2f,
            ["track.secs"] = 70, ["track.reversals"] = 30, ["track.jitter"] = 0.55f, ["track.tau_ms"] = 160,
        };
        List<SensAdvisor.RunInfo> S(float sens, int sessions, Func<Dictionary<string, float>> mk, int startHoursAgo) =>
            Enumerable.Range(0, sessions).Select(k => new SensAdvisor.RunInfo(now.AddHours(-startHoursAgo + k * 2), sens, mk())).ToList();
        void SensCase(string name, List<SensAdvisor.RunInfo> runs, float sens, string expect, bool rises = false)
        {
            var a = SensAdvisor.Advise(runs, sens, 800, 2);
            bool boundedIncrease = !rises || (a.RecommendedSens > sens && SensitivityProfiles.Valid(a.RecommendedSens)
                && a.RecommendedSens <= sens * MathF.Exp(.18f) + .0005f && a.RecommendedCm360 is >= 20 and <= 80);
            P(F($"  {(a.Direction == expect && boundedIncrease ? "PASS" : "FAIL")} sens {name}: expected {expect} got {a.Direction} {a.CurrentSens:0.000} -> {a.RecommendedSens:0.000} ({a.CurrentCm360:0.0} -> {a.RecommendedCm360:0.0} cm): {a.Reason}"));
        }
        SensCase("consistent overshoot + many corrections + jitter, 3 sessions @50 cm", S(0.327f, 3, Over, 10), 0.327f, "lower");
        SensCase("consistent undershoot, 3 sessions (bounded increase)", S(0.225f, 3, Under, 10), 0.225f, "higher", rises: true);
        SensCase("neutral data @50 cm", S(0.327f, 3, Neutral, 10), 0.327f, "keep");
        SensCase("same signal but only one session (→ keep, leaning lower)", S(0.327f, 1, Over, 2), 0.327f, "keep");
        SensCase("neutral data @95 cm keeps sensitivity", S(0.172f, 3, Neutral, 10), 0.172f, "keep");
        SensCase("no evidence at high sensitivity keeps sensitivity", new List<SensAdvisor.RunInfo>(), 1f, "keep");
        SensCase("no data @95 cm", new List<SensAdvisor.RunInfo>(), 0.172f, "keep");
        SensCase("no data @50 cm", new List<SensAdvisor.RunInfo>(), 0.327f, "keep");
        SensCase("changed sens 2 sessions ago evaluates new evidence", S(0.25f, 3, Over, 20).Concat(S(0.327f, 2, Over, 6)).ToList(), 0.327f, "lower");
        SensComparisonCases();
        SensitivityProfileCases();
        TrainingFeedbackCases();
        var finderBlocks = new[] { 0, 1, 1, 0 }.Select(c =>
        {
            var b = new Modes.SfBlock { Cond = c, ScoredTrials = 16, ScoredHits = 14, Score = c == 0 ? .4 : -.4 };
            b.TrackLogit.AddRange(new[] { .5, .5 });
            return b;
        }).ToArray();
        bool replicated = Modes.SfStats.ReplicatedWinner(finderBlocks, 16) == 0;
        finderBlocks[3].Score = -.5;
        bool split = Modes.SfStats.ReplicatedWinner(finderBlocks, 16) == -1;
        finderBlocks[3].Score = .4;
        finderBlocks[3].ScoredHits = 7;
        bool incomplete = Modes.SfStats.ReplicatedWinner(finderBlocks, 16) == -1;
        P($"  {(replicated && split && incomplete ? "PASS" : "FAIL")} Sens Finder requires replicated and sufficiently complete blocks");
        foreach (string drill in new[] { "tracking", "flickx:coach-brake-wide", "microx:coach-micro-confirm" }) {
            var test = new UI.PracticeScreen.SensComparison(.3f, .28f, 800, 2) { Drill = drill };
            bool partialRejected = false;
            for (int i = 0; i < 4; i++) {
                float quality = test.IsCandidate(i) ? .9f : .7f;
                test.Record(i, new() { ["track.secs"] = 26, ["track.ontarget"] = quality * 100, ["micro.n"] = 20,
                    ["micro.first_hit_share"] = quality, ["shot.hits"] = 16, ["shot.misses"] = 4,
                    ["context.dpi"] = 800, ["context.weapon"] = 1, ["flick.n_hit"] = 16, ["flick.ttk_ms"] = 400 }, 800);
                if (i == 2) partialRejected = !test.Winner;
            }
            bool ok = test.Winner && Modes.ModeRegistry.Find(drill)?.Invoke().Key == drill;
            test.Record(0, new() { ["sens.changed"] = 1 }, 800);
            P($"  {(ok && partialRejected && !test.Winner ? "PASS" : "FAIL")} matched practice protocol {drill}");
        }

        // Rank calibration: rank-typical mechanics (docs/coach_spec.md "Calibration notes") must map to ordered,
        // realistic overall estimates — the median player near Gold 2, nobody pushed up by one standout skill.
        Dictionary<string, float> Arch(float speed, float endErr, float onset, float fsh, float tc, float nc, float trackT, float tau, float reacq,
            float react, float xErr, float pitch, float sv, float sh, float delay, float moving, float counter, float stop, float turn, float dodgeT) => new()
        {
            ["flick.n"] = 120, ["flick.n5"] = 120, ["speed.n"] = 120, ["speed.tier"] = speed, ["flick.end_err_pct"] = endErr, ["flick.onset_ms"] = onset,
            ["head.n_first"] = 80, ["head.n_hit"] = 60, ["head.fsh_pct"] = fsh, ["head.tc_ms"] = tc, ["head.nc"] = nc,
            ["track.secs"] = 180, ["track.reversals"] = 40, ["track.ontarget_tier"] = trackT, ["track.tau_ms"] = tau, ["track.reacq_ms"] = reacq,
            ["react.n"] = 20, ["react.ms"] = react,
            ["xhair.n"] = 60, ["xhair.nh"] = 60, ["xhair.err_deg"] = xErr, ["xhair.pitch_abs_deg"] = pitch, ["xhair.pitch_deg"] = -pitch,
            ["spray.n"] = 16, ["spray.v_abs"] = sv, ["spray.v"] = sv, ["spray.h"] = sh, ["spray.delay_ms"] = delay,
            ["move.shots"] = 80, ["move.stops"] = 60, ["move.moving_shot_pct"] = moving, ["move.counter_pct"] = counter, ["move.stop_ms"] = stop,
            ["flash.n"] = 16, ["flash.turn_n"] = 16, ["flash.turn_ms"] = turn, ["flash.dodge_tier"] = dodgeT,
        };
        var arch = new (string Name, float Lo, float Hi, Dictionary<string, float> M)[]
        {
            ("Iron", -0.5f, 0.35f, Arch(-0.3f, 23, 268, 58, 440, 1.8f, -0.3f, 235, 235, 262, 13.5f, 2.6f, 1.6f, 1.1f, 450, 27, 10, 127, 680, -0.3f)),
            ("Silver", 0.45f, 1.0f, Arch(0.75f, 17, 235, 67, 360, 1.3f, 0.7f, 200, 185, 238, 11.2f, 1.8f, 1.15f, 0.85f, 350, 13, 24, 118, 560, 0.7f)),
            ("Gold", 1.0f, 1.5f, Arch(1.25f, 13, 215, 72, 320, 1.0f, 1.25f, 185, 150, 226, 10.0f, 1.3f, 0.9f, 0.7f, 300, 8, 37, 113, 500, 1.25f)),
            ("Diamond", 1.85f, 2.45f, Arch(2.25f, 9.5f, 192, 79, 255, 0.75f, 2.2f, 155, 118, 207, 8.6f, 0.85f, 0.66f, 0.53f, 245, 3.8f, 58, 107, 415, 2.2f)),
            ("Immortal", 2.6f, 3.2f, Arch(3.2f, 6.8f, 171, 85, 205, 0.55f, 3.2f, 134, 92, 182, 7.0f, 0.5f, 0.45f, 0.4f, 190, 2, 76, 102, 338, 3.2f)),
        };
        float prev = float.NegativeInfinity;
        foreach (var (name, lo, hi, mm) in arch)
        {
            var a = Assess.Run(mm, false, 1);
            float t = a.Overall;
            bool ok = t >= lo && t <= hi && t > prev;
            prev = t;
            P(F($"  {(ok ? "PASS" : "FAIL")} calibration: typical {name} mechanics → overall {t:0.00} {Coach.RankName(t)} (raw mean {a.RawMean:0.00}, evidence {a.OverallConf:0.00}), expected {lo:0.00}–{hi:0.00}"));
        }
        RankModelCases();
        TimelineCases();
        RoutineCases();
        GameplayChecks.Run(P);
        ProviderGatewayChecks.Run(P);
        OnboardingChecks.Run(P);
        _ = LocalModelChecks.Run(P);
        _ = CultureInfo.InvariantCulture;
    }

    /// <summary>
    /// The rank model (population percentiles, band maths) and the estimate (band width, disagreement, coverage).
    /// These are the rules the player sees on the profile screen, so they are checked here.
    /// </summary>
    static void RankModelCases()
    {
        void Check(string name, bool ok) => P($"  {(ok ? "PASS" : "FAIL")} rank {name}");

        Check("every population band has positive width below 100 percent",
            RankModel.Start[0] == 0 && RankModel.Start[^1] < 100 &&
            RankModel.Start.Zip(RankModel.Start.Skip(1), (lo, hi) => hi > lo).All(ok => ok));
        var population = Enumerable.Range(0, 2000).Select(i =>
            (double)RankModel.TierOfPercentile((i + 0.5f) / 20f)).ToArray();
        double populationMean = population.Average();
        double populationSd = Math.Sqrt(population.Average(t => (t - populationMean) * (t - populationMean)));
        Check("uncertainty follows players' population weights rather than equal rank weights",
            Math.Abs(RankModel.PopulationSd - populationSd) < 0.04);

        // The percentile anchors must be reproduced exactly: b0…b4 sit at the 5th / 41st / 81st / 98.6th / 99.9th
        // percentile of ranked players.
        float[] anchors = { 5f, 41f, 81f, 98.6f, 99.9f };
        for (int i = 0; i < anchors.Length; i++)
        {
            float got = RankModel.Percentile(i);
            Check($"tier {i} is the {anchors[i]:0.#} percentile (got {got:0.0})", MathF.Abs(got - anchors[i]) < 0.15f);
        }
        // And the inverse must bring every percentile back.
        bool inverse = true;
        foreach (float pct in new[] { 1f, 10f, 30f, 50f, 70f, 90f, 99f })
            inverse &= MathF.Abs(RankModel.Percentile(RankModel.TierOfPercentile(pct)) - pct) < 0.5f;
        Check("percentile → tier → percentile round-trips", inverse);
        // The scale must be monotonic: a better player is never a worse percentile.
        bool monotonic = true;
        for (float t = -0.5f; t < 4.5f; t += 0.05f)
            monotonic &= RankModel.Percentile(t + 0.05f) >= RankModel.Percentile(t);
        Check("the percentile never goes down as the tier goes up", monotonic);
        // The population is not uniform: the same tier step covers a very different slice of the population
        // depending on where it is. Near the bottom of the scale a tier spans a third of the population; near
        // Radiant it spans a fraction of a percent.
        float spanBottom = RankModel.TierOfPercentile(40f) - RankModel.TierOfPercentile(30f);
        float spanTop = RankModel.TierOfPercentile(90f) - RankModel.TierOfPercentile(80f);
        Check($"the population density is not uniform across the scale (bottom {spanBottom:0.00} tier vs top {spanTop:0.00})",
            spanTop > spanBottom * 1.3f);
        // The median player is Gold 2, which is what the prior and the calibration expect.
        Check("the 50th percentile is Gold 2", RankModel.Name(RankModel.TierOfPercentile(50f)) == "Gold");

        // The band must widen when the skills disagree, and when less of the profile is covered.
        static RankEstimate.Result Estimate(params (Skill Sk, float Tier, float Conf)[] skills)
        {
            var map = new Dictionary<Skill, SkillRating>();
            foreach (Skill s in Enum.GetValues<Skill>())
                map[s] = new SkillRating(s, -1, 0, 0, "");
            foreach (var (sk, tier, conf) in skills)
                map[sk] = new SkillRating(sk, tier, conf, 100, "");
            return RankEstimate.Estimate(map);
        }
        var consistent = Estimate((Skill.Flicking, 2.0f, 0.9f), (Skill.Precision, 2.0f, 0.9f), (Skill.Tracking, 2.0f, 0.9f),
            (Skill.CrosshairPlacement, 2.0f, 0.9f), (Skill.Movement, 2.0f, 0.9f), (Skill.SprayControl, 2.0f, 0.9f));
        var mixed = Estimate((Skill.Flicking, 3.5f, 0.9f), (Skill.Precision, 0.4f, 0.9f), (Skill.Tracking, 2.0f, 0.9f),
            (Skill.CrosshairPlacement, 2.0f, 0.9f), (Skill.Movement, 2.0f, 0.9f));
        var partial = Estimate((Skill.Flicking, 2.0f, 0.9f), (Skill.Precision, 2.0f, 0.9f));
        Check("the band is ordered: the point estimate sits inside it",
            consistent.Low <= consistent.Tier && consistent.Tier <= consistent.High);
        Check("disagreeing skills widen the band", mixed.Spread > consistent.Spread);
        Check("an uncovered profile widens the band", partial.Spread > consistent.Spread);
        Check("the disagreement is reported", mixed.Disagreement > consistent.Disagreement);
        Check("the coverage is counted", consistent.Rated >= 4 && partial.Rated < consistent.Rated && partial.Total == consistent.Total);
        // A band that never collapses to a point: aim mechanics only partly predict rank.
        Check("the band never collapses to a point", consistent.Spread > 0.15f);
        // More samples must mean a narrower band for the same skill.
        var few = Estimate((Skill.Flicking, 2.0f, 0.2f), (Skill.Precision, 2.0f, 0.2f), (Skill.Tracking, 2.0f, 0.2f),
            (Skill.CrosshairPlacement, 2.0f, 0.2f), (Skill.Movement, 2.0f, 0.2f));
        Check("a low-confidence profile widens the band", few.Spread > consistent.Spread);
        // More evidence must pull the estimate toward the measured value (2.0) and never past it: the shrinkage
        // toward the population median weakens as the evidence grows, but the median still holds it back.
        float one = Estimate((Skill.Flicking, 2.0f, 0.9f)).Tier;
        float two = Estimate((Skill.Flicking, 2.0f, 0.9f), (Skill.Precision, 2.0f, 0.9f)).Tier;
        float five = Estimate((Skill.Flicking, 2.0f, 0.9f), (Skill.Precision, 2.0f, 0.9f), (Skill.Tracking, 2.0f, 0.9f),
            (Skill.CrosshairPlacement, 2.0f, 0.9f), (Skill.Movement, 2.0f, 0.9f)).Tier;
        Check($"more evidence moves the estimate toward the measured value ({one:0.00} → {two:0.00} → {five:0.00})",
            one < two && two < five && five < 2.0f);
        Check("the estimate never passes the measured value", five < 2.0f && one > Bench.PriorTier);
        // With no data at all there is no estimate.
        Check("no data means no estimate", float.IsNaN(Estimate().Tier));

        // The band names must be the real rank names.
        var (lo, hi) = UI.CoachRank.Band(consistent.Low, consistent.High);
        Check("the band is drawn with real rank names", lo.Contains(" ") || lo == "RADIANT");
    }

    /// <summary>
    /// Second-by-second checks: fixed 1-second buckets over a long run, every play kept (no 48-card cap), the versioned
    /// archive round trip, and corrupt input never throwing.
    /// </summary>
    static void SensComparisonCases()
    {
        var now = DateTime.Now;
        SensAdvisor.RunInfo Make(float sens, int minutes, int over, int under = 5, float ms = 200, string context = "flick|2|range") =>
            new(now.AddMinutes(minutes), sens, new Dictionary<string, float> {
                ["analysis.version"] = 2, ["context.dpi"] = 800, ["context.weapon"] = 1,
                ["flick.n_still"] = 40, ["flick.n_prim"] = 40, ["flick.n"] = 40,
                ["flick.n_over"] = over, ["flick.n_under"] = under, ["flick.n_off"] = over + under,
                ["flick.mt_ms"] = ms, ["flick.end_err_pct"] = over,
                ["flick.amp_deg"] = 15, ["flick.r_deg"] = .3f,
            }, context);
        void Check(string name, bool ok) => P($"  {(ok ? "PASS" : "FAIL")} sens comparison {name}");
        Check("small sensitivity adjustment stays distinct", !SensLab.SameSens(.24f, .239f));
        var baseline = Make(.3f, -10, 25);
        var better = Make(.27f, -1, 10);
        Check("detects fewer overshoots immediately", SensComparison.Build(new[] { baseline, better }, .27f) is { Improved: true });
        Check("rejects accuracy bought with large slowdown", SensComparison.Build(new[] { baseline, Make(.27f, -1, 10, ms: 350) }, .27f) is { Improved: false });
        Check("rejects changed difficulty", SensComparison.Build(new[] { baseline, Make(.27f, -1, 10, context: "flick|3|range") }, .27f) == null);
        var changedDpi = Make(.27f, -1, 10); changedDpi.M["context.dpi"] = 1600;
        Check("rejects changed DPI", SensComparison.Build(new[] { baseline, changedDpi }, .27f) == null);
        var mixed = Make(.27f, -1, 10); mixed.M["sens.changed"] = 1;
        Check("rejects mixed sensitivity run", SensComparison.Build(new[] { baseline, mixed }, .27f) == null);
        var tiny = Make(.27f, -1, 10); tiny.M["flick.n_still"] = 4;
        Check("rejects thin sample", SensComparison.Build(new[] { baseline, tiny }, .27f) == null);
        var shifted = Make(.27f, -1, 10); shifted.M["flick.amp_deg"] = 40;
        Check("rejects easier target distribution", SensComparison.Build(new[] { baseline, shifted }, .27f) == null);
        var balanced = Make(.3f, -1, 1, 0).M;
        Check("rare overrun is not systematic bias", SensLab.Feedback(balanced, 2).Verdict == SensVerdict.Balanced);
        var mixedM = Make(.3f, -1, 15, 15).M; Agg.Derive(mixedM);
        Check("opposite errors produce actionable diagnosis", Assess.Run(mixedM, true, 2).Issues.Any(i => i.D.Id == "MIXED_FLICK"));
        foreach (string code in new[] { "OVERFLICK", "UNDERFLICK", "MICRO_CONFIRM", "NO_MICRO", "MIXED_FLICK" }) {
            var diagnosis = new Diagnosis(code, Skill.Precision, Severity.Major, "test", "evidence", "why", new[] { "fix" }, Array.Empty<string>(), 30);
            var key = PersonalDrills.For(diagnosis);
            Check("generated task resolves for " + code, key != null && Modes.ModeRegistry.Find(key)?.Invoke().Key == key);
            Check("generated task is reproducible for " + code, key == PersonalDrills.For(diagnosis));
        }
        var range = new Dictionary<string, float> { ["flick.range_near_n"] = 30, ["flick.range_wide_n"] = 30,
            ["flick.range_near_over"] = 2, ["flick.range_wide_over"] = 15 };
        var rangeIssue = Assess.Run(range, true, 2).Issues.FirstOrDefault(i => i.D.Id == "OVER_WIDE");
        Check("angle-specific overshoots prescribe wide practice", rangeIssue != null && PersonalDrills.For(rangeIssue.D) is { } wideKey && Modes.ModeRegistry.Find(wideKey)?.Invoke().Key == wideKey);
        var subtle = Make(.3f, -1, 22, 5).M; subtle["flick.mean_overshoot_deg"] = .35f;
        subtle["flick.mean_overshoot_pct"] = 2.3f; Agg.Derive(subtle);
        Check("detects repeated small overruns below old 4 percent gate", Assess.Run(subtle, true, 2).Issues.Any(i => i.D.Id == "OVERFLICK"));
        var mid = new Dictionary<string, float>(better.M) { ["sens.changed"] = 1 };
        foreach (var (key, value) in baseline.M) mid["current." + key] = value;
        Check("mixed run uses only latest isolated segment", SensLab.Feedback(mid, 2).Flicks == 40);
        var neural = Enumerable.Range(0, 96).Select(i => {
            var sample = Make(.3f, i - 100, i % 2 == 0 ? 8 : 32).M;
            return new RunRecord { Mode = "flick", Tier = 2, Sens = .3f, When = now.AddMinutes(i-100),
                Shots = 40, Accuracy = .7f, Metrics = sample };
        }).Reverse().ToArray();
        var prediction = CoachNetwork.Forecast(neural, .3f, 2).FirstOrDefault(f => f.Metric == "overshoot");
        Check("neural overshoot learns and beats held-out baselines", prediction != null && prediction.ValidationRuns == 24
            && prediction.ValidationError < prediction.BaselineError);
        Check("neural mechanics abstains below 32 comparable runs", !CoachNetwork.Forecast(neural.Take(31), .3f, 2).Any(f => f.Metric != "accuracy"));
        foreach (var r in neural.Take(70)) r.Metrics!["context.dpi"] = 1600;
        Check("neural mechanics never pools DPI groups", !CoachNetwork.Forecast(neural, .3f, 2).Any(f => f.Metric != "accuracy" && f.ValidationRuns > 18));
    }

    static void SensitivityProfileCases()
    {
        void Check(string name, bool ok) => P($"  {(ok ? "PASS" : "FAIL")} {name}");
        var profiles = new Dictionary<string, CategorySensitivity>
        {
            ["Precision"] = new(.25f, 800, true),
            ["Tracking"] = new(.50f, 1600, true),
            ["Switching"] = new(1f, 800, false),
        };
        var combined = SensitivityProfiles.Combine(profiles, 800);
        Check("category sensitivities preserve cm/360 at a different DPI", SensitivityProfiles.Resolve(profiles, "Tracking", 800, .4f) == 1f);
        Check("category sensitivity falls back to general", SensitivityProfiles.Resolve(profiles, "Tactical", 800, .4f) == .4f);
        Check("combined sensitivity uses every explicit profile once", combined.Count == 3 && combined.Verified == 1
            && Math.Abs(combined.Value - .6300f) < .0001f && combined.Low == .25f && combined.High == 1f);
        var date = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        SensitivityTestResult Trial(string section, int dpi, int tier, float baseline, float candidate, int winner) =>
            new(Guid.NewGuid(), date, section, "fixture", tier, dpi, baseline, candidate, winner,
                new[] { false, true, true, false }
                    .Select(b => new SensitivityBlockResult(b, b == (winner > 0) ? .85f : .6f, 300, 20, 3, 23, 0, 71))
                    .ToArray());
        var precision = Trial("Precision", 800, 2, .33f, .25f, 1);
        var tracking = Trial("Tracking", 800, 2, .40f, .44f, -1);
        var weighted = SensitivityProfiles.Combine(null, 800, new[]
        {
            precision, tracking, precision with { Id = Guid.NewGuid(), WhenUtc = date.AddMinutes(-30) },
            Trial("Control", 1600, 2, .8f, 1f, 1), Trial("Dynamic", 800, 1, .5f, .6f, 1),
            Trial("Tactical", 800, 2, .5f, .6f, 0), tracking with { Blocks = tracking.Blocks[..2] },
        }, 2, date);
        Check("general evidence weighs replicated winners and rejects other DPI, tier, ties and unfinished tests",
            weighted.Count == 2 && weighted.Tests == 2 && weighted.Verified == 2
            && Math.Abs(weighted.Value - .3162f) < .0001f);
        Check("an inconclusive repeat replaces the earlier same-day result",
            SensitivityProfiles.Combine(null, 800, new[] { precision, tracking,
                tracking with { Id = Guid.NewGuid(), WhenUtc = date.AddMinutes(30), Preferred = 0 } }, 2, date).Count == 0);
        var stale = SensitivityProfiles.Combine(profiles, 800, new[]
        {
            Trial("Precision", 800, 2, .25f, .70f, 1) with { WhenUtc = date.AddDays(-720) }
        }, 2, date);
        Check("stale test does not shift the general profile", stale.Value == combined.Value && stale.Tests == 0);
        foreach (string section in Modes.TrainingCatalog.Sections.Where(SensitivityProfiles.Supports))
        {
            string? key = UI.PracticeScreen.Representative(section);
            Check($"category A/B representative for {section}", key != null &&
                Modes.ModeRegistry.Find(key)?.Invoke() is { } mode && mode.Key == key && SensitivityProfiles.For(mode) == section);
            if (key == null) continue;
            var test = new UI.PracticeScreen.SensComparison(.3f, .28f, 800, 2, section) { Drill = key };
            for (int i = 0; i < 4; i++)
            {
                float quality = test.IsCandidate(i) ? .9f : .7f;
                test.Record(i, new()
                {
                    ["context.dpi"] = 800, ["context.weapon"] = 1,
                    ["track.secs"] = 28, ["track.ontarget"] = quality * 100,
                    ["shot.n"] = 20, ["shot.hits"] = quality * 20, ["shot.misses"] = (1 - quality) * 20,
                    ["micro.n"] = 20, ["micro.first_hit_share"] = quality,
                    ["flick.n_hit"] = 14, ["flick.ttk_ms"] = 400,
                }, 800, new RunRecord { Accuracy = quality, Kills = 12 });
            }
            Check($"category A/B measures repeated gain for {section}", test.Winner);
        }
        var mixedSearch = new LiveSensitivity(.30f, 0);
        Check("live sensitivity ignores mixed or mostly successful windows",
            !mixedSearch.TryAdjust(new(1, 9, 12, 5, 3, 4), 9)
            && !mixedSearch.TryAdjust(new(1, 10, 24, 20, 4, 0), 10));
        var search = new LiveSensitivity(.30f, 0);
        Check("live sensitivity raises after clean short misses",
            search.TryAdjust(new(1, 12, 12, 4, 0, 8), 12) && search.Candidate > search.Baseline);
        float raised = search.Candidate;
        Check("live sensitivity waits for fresh evidence before reversing",
            !search.TryAdjust(new(1, 13, 12, 4, 8, 0), 13)
            && search.TryAdjust(new(13, 22, 12, 4, 8, 0), 22) && search.Candidate < raised && search.Candidate > search.Baseline);
        for (int i = 0; i < 12; i++)
            search.TryAdjust(new(search.Since + .5f, search.Since + 9, 12, 4, 0, 8), search.Since + 9);
        Check("live sensitivity bounds drift and stops on request", search.Candidate <= .35401f && search.Candidate >= .3539f);
        search.Stop();
        Check("ended search ignores further evidence", !search.TryAdjust(new(200, 220, 10, 0, 10, 0), 220));
        var saved = new SensitivitySearchValue(.3f, .32f, 800);
        Check("persistent sensitivity resumes re-anchored to the current baseline and DPI",
            saved.TryResume(.3f, 800, out float rSame) && rSame == .32f
            && saved.TryResume(.31f, 800, out float rBase) && rBase == .32f
            && saved.TryResume(.3f, 1600, out float rDpi) && MathF.Abs(rDpi - .246f) < .001f
            && saved.TryResume(.9f, 800, out float rFar) && MathF.Abs(rFar - .738f) < .001f
            && new LiveSensitivity(saved.Baseline, 0, saved.Candidate).Candidate == .32f);
        var primSearch = new LiveSensitivity(.30f, 0);
        Check("live sensitivity lowers after corrected overshoots (primary evidence)",
            primSearch.TryAdjust(new(1, 9, 15, 13, 1, 1, 6, 1), 9) && primSearch.Candidate < primSearch.Baseline);
        var primMixed = new LiveSensitivity(.30f, 0);
        Check("live sensitivity ignores mixed primaries",
            !primMixed.TryAdjust(new(1, 9, 15, 13, 1, 1, 3, 3), 9));
        var slowSearch = new LiveSensitivity(.30f, 0);
        Check("live sensitivity accumulates slow evidence across polls",
            !slowSearch.TryAdjust(new(1, 9, 3, 1, 0, 2), 9)
            && slowSearch.TryAdjust(new(9, 18, 3, 1, 0, 2), 18) && slowSearch.Candidate > .30f);
        var magSearch = new LiveSensitivity(.30f, 0);
        Check("live sensitivity steps by measured bias magnitude",
            magSearch.TryAdjust(new(1, 9, 12, 4, 8, 0, 0, 0, 1.5f), 9) && magSearch.Candidate <= .30f * .95f);
        var flipSearch = new LiveSensitivity(.30f, 0);
        flipSearch.TryAdjust(new(1, 9, 12, 4, 0, 8), 9);
        float up1 = flipSearch.Candidate;
        flipSearch.TryAdjust(new(flipSearch.Since + .5f, flipSearch.Since + 9, 12, 4, 8, 0), flipSearch.Since + 9);
        float down1 = flipSearch.Candidate;
        flipSearch.TryAdjust(new(flipSearch.Since + .5f, flipSearch.Since + 9, 12, 4, 0, 8), flipSearch.Since + 9);
        Check("live sensitivity shrinks steps after flips (converges, no permanent oscillation)",
            up1 > .30f && down1 < up1 && flipSearch.Candidate > down1 && up1 - .30f > flipSearch.Candidate - down1);
    }

    static void TrainingFeedbackCases()
    {
        void Check(string name, bool ok) => P($"  {(ok ? "PASS" : "FAIL")} {name}");
        var t = new RunTelemetry { Mode = "flick", Sens = .3f };
        t.Shots.Add(new ShotSample { Zone = 0, Sensitivity = .3f, Accurate = true, T = 1 });
        var counter = new TrainingFeedbackCounter(false);
        counter.Update(t);
        t.Events.Add(new TelemetryEvent(1.5f, "sens_changed", .3f, .4f));
        t.Shots.Add(new ShotSample { Zone = -1, Sensitivity = .4f, Accurate = true, T = 2 });
        counter.Update(t);
        counter.Update(t);
        var f = counter.Snapshot();
        Check("round points count each bullet once and penalize the sensitivity at the time of the miss",
            f is { Earned: 10, Lost: 5, Score: 5 } && counter.PointsAt(.3f) == 10 && counter.PointsAt(.4f) == -5);
        var review = Coach.CompleteReview(t, new RunReview(), f);
        Check("coach describes the success and error and gives a next step on thin samples",
            review.Strengths.Count > 0 && review.Issues.Count > 0 && review.NextTip.Length > 0 && f.PracticeRank() == 0);
        var reaction = new RunTelemetry { Mode = "reactgame:aimpop-1" };
        reaction.Events.Add(new TelemetryEvent(1, "early_click"));
        reaction.Events.Add(new TelemetryEvent(1, "reaction_game_trial", 0));
        reaction.Events.Add(new TelemetryEvent(2, "reaction_game_trial", 1));
        var r = TrainingFeedbackCounter.Read(reaction);
        Check("reaction trial counts anticipation only once", r is { Successes: 1, Errors: 1, Score: 5 });
        Check("fallback practice rank increases with an adequate strong sample",
            (f with { Successes = 24, Errors = 1 }).PracticeRank() == 4 && (f with { Successes = 2, Errors = 13 }).PracticeRank() == 0);
    }

    static void TimelineCases()
    {
        var t = new RunTelemetry
        {
            Mode = "flick", Tier = 1, Sens = 0.35f, Dpi = 800, Weapon = "Vandal",
            When = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local), Duration = 600,
        };
        for (int i = 0; i < 36000; i++)
        {
            float time = i / 60f;
            var f = new FrameSample
            {
                T = time, Yaw = i * 0.01f, Speed = time % 3 > 1 ? 2.5f : 0.2f,
                Flags = (byte)FrameFlags.Accurate,
            };
            if (i % 60 < 30)
            {
                f.FocusId = 1;
                f.FocusYaw = 0.15f;
                f.FocusPitch = -0.10f;
                f.FocusRadius = 0.6f;
            }
            t.Frames.Add(f);
        }
        for (int k = 0; k < 60; k++)
            t.Shots.Add(new ShotSample
            {
                T = k * 9 + 2, Zone = k % 4 == 0 ? (sbyte)-1 : (sbyte)(k % 3 == 0 ? 0 : 1),
                Speed = k % 5 == 0 ? 3f : 0.2f, FocusRadius = 0.6f, ErrYaw = 0.1f, ErrPitch = 0.1f,
            });
        var tl = RunTimeline.Build(t);
        bool seconds = tl.Seconds.Count == 600 && tl.Summary.Seconds == 600;
        bool sums = tl.Summary.Shots == 60 && tl.Summary.Hits == 45;
        bool scored = tl.Seconds.Any(x => x.Score > 0) && tl.Seconds.Any(x => x.OnTargetPct >= 0.99f);
        P($"  {(seconds && sums && scored ? "PASS" : "FAIL")} timeline: {tl.Seconds.Count} seconds (expected 600), " +
          $"{tl.Summary.Shots} shots (60), {tl.Summary.Hits} hits (45), avg {tl.Summary.Average:0.0}, findings {tl.Findings.Count}");

        // No play cap: 60 separate kills must produce 60 cards, and the timeline covers the whole run.
        var many = new RunTelemetry
        {
            Mode = "flick", Tier = 1, Sens = 0.35f, Dpi = 800,
            When = new DateTime(2026, 1, 3, 3, 4, 5, DateTimeKind.Local), Duration = 130,
        };
        for (int k = 0; k < 60; k++) many.Events.Add(new TelemetryEvent(1 + k * 2, "kill", 320, k % 3 == 0 ? 1 : 0));
        var pa = PlayByPlay.Analyze(many);
        bool cap = pa.Plays.Count == 60;
        bool cover = pa.Timeline is { Seconds.Count: 130 };
        P($"  {(cap && cover ? "PASS" : "FAIL")} play cap: {pa.Plays.Count} plays (expected 60), timeline {pa.Timeline?.Seconds.Count} s (expected 130)");

        // Versioned archive: every second and every play survives a write/read cycle.
        string dir = Path.Combine(Path.GetTempPath(), "caval-timeline-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var review = new RunReview { Summary = "synthetic archive check", Plays = pa };
            t.SensSection = "Precision";
            t.Comparison = new SensitivityTrial(Guid.NewGuid(), 2, true, 71, t.SensSection);
            t.Shots.Add(new ShotSample { T = 590, Sensitivity = .352f, Zone = -1 });
            var telemetry = RunTelemetry.Load(t.Save(dir));
            string? path = CoachArchive.Save(t, review, null, dir, keep: 2);
            var back = path == null ? null : CoachArchive.Load(path);
            bool round = back != null && back.Schema == CoachArchive.CurrentSchema
                && back.Review.Plays?.Timeline?.Seconds.Count == 130
                && back.Review.Plays.Plays.Count == 60
                && back.Review.Plays.Plays[0].Title == pa.Plays[0].Title
                && back.Run.Comparison == t.Comparison && telemetry?.Comparison == t.Comparison
                && back.Run.SensSection == t.SensSection && telemetry?.SensSection == t.SensSection
                && telemetry?.Shots.Last().Sensitivity == .352f
                && back.Review.Summary == review.Summary;
            P($"  {(round ? "PASS" : "FAIL")} coach archive: {(path == null ? "not written" : $"{new FileInfo(path).Length / 1024} KB, schema {back?.Schema}")}, " +
              $"{back?.Review.Plays?.Timeline?.Seconds.Count ?? 0} seconds, {back?.Review.Plays?.Plays.Count ?? 0} plays");
            if (path != null) { try { File.Delete(path); } catch { } }
        }
        catch (Exception e) { P("  FAIL coach archive: " + e.Message); }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // Corrupt input: an empty run and NaNs must produce an empty timeline, never throw.
        var bad = new RunTelemetry { Mode = "flick", Duration = float.NaN };
        bad.Frames.Add(new FrameSample { T = float.NaN, FocusId = 1, FocusRadius = float.NaN, FocusYaw = float.PositiveInfinity });
        bad.Shots.Add(new ShotSample { T = float.NaN });
        bad.Events.Add(new TelemetryEvent(float.NaN, "kill"));
        var safe = RunTimeline.Build(bad);
        P($"  {(!safe.HasData ? "PASS" : "FAIL")} timeline corrupt run: {safe.Seconds.Count} seconds, hasData={safe.HasData}");

        // Anti-Mirroring: the same frame fields the game records (A/D input vs the target's lateral speed) must produce
        // the per-second strafe split, the mirroring / antimirror finding, the strafe.* metrics and the coach diagnosis.
        RunTelemetry StrafeRun(float targetDir)
        {
            var run = new RunTelemetry
            {
                Mode = "anti-mirror", Tier = 1, Sens = 0.35f, Dpi = 800, Weapon = "Vandal",
                When = new DateTime(2026, 1, 4, 3, 4, 5, DateTimeKind.Local), Duration = 30,
            };
            for (int i = 0; i < 1800; i++)
                run.Frames.Add(new FrameSample
                {
                    T = i / 60f, Yaw = 0, Pitch = 0, FocusId = 9, FocusYaw = 0.08f, FocusPitch = 0.05f, FocusRadius = 0.6f,
                    MoveX = 1f, TargetVx = 0.9f * targetDir,
                });
            return run;
        }
        var mirrorRun = StrafeRun(1f);
        var antiRun = StrafeRun(-1f);
        var mtl = RunTimeline.Build(mirrorRun);
        var atl = RunTimeline.Build(antiRun);
        bool split = mtl.Summary.StrafeFrames == 1800 && mtl.Summary.MirrorPct >= 0.99f
            && atl.Summary.AntiPct >= 0.99f && mtl.Seconds[10].StrafeFrames == 60 && mtl.Seconds[10].MirrorPct >= 0.99f;
        bool tags = mtl.Seconds[10].Tag == "mirroring" && atl.Seconds[10].Tag == "antimirror";
        bool findings = mtl.Findings.Any(f => f.Code == "mirroring") && atl.Findings.Any(f => f.Code == "antimirror");
        var mm = RunAnalysis.Run(mirrorRun);
        var am = RunAnalysis.Run(antiRun);
        bool metrics = mm.TryGetValue("strafe.mirror_pct", out var mp) && mp >= 99f
            && am.TryGetValue("strafe.anti_pct", out var ap) && ap >= 99f
            && mm.TryGetValue("strafe.frames", out var sf) && sf >= 1799f;
        var md = Assess.Run(mm, false, 1).Issues.FirstOrDefault(x => x.D.Id == "MIRRORING");
        var ad = Assess.Run(am, false, 1).Issues.FirstOrDefault(x => x.D.Id == "MIRRORING");
        bool coach = md != null && md.D.Drills.Contains("anti-mirror") && ad == null;
        P($"  {(split && tags && findings && metrics && coach ? "PASS" : "FAIL")} anti-mirroring: {mtl.Summary.StrafeFrames} strafe frames, " +
          $"mirror {mtl.Summary.MirrorPct * 100:0}%, anti {atl.Summary.AntiPct * 100:0}%, tags {mtl.Seconds[10].Tag}/{atl.Seconds[10].Tag}, " +
          $"findings {mtl.Findings.Count(f => f.Code == "mirroring")}/{atl.Findings.Count(f => f.Code == "antimirror")}, " +
          $"strafe.mirror_pct {(mm.TryGetValue("strafe.mirror_pct", out var mv) ? mv : float.NaN):0.#}, " +
          $"MIRRORING {(md != null ? "yes" : "no")}/{(ad != null ? "yes" : "no")}");
    }

    /// <summary>
    /// Routine and glossary audit: every step shows its original task name, every step of a playable routine points at a
    /// drill that resolves, the cartoon routines reproduce all their scenarios with the source durations, and every
    /// glossary term is either implemented somewhere real or explicitly marked as context.
    /// </summary>
    static void RoutineCases()
    {
        P();
        P("##### ROUTINES AND GLOSSARY AUDIT");
        var routines = RoutineLibrary.Routines;
        var problems = new List<string>();
        void Bad(string id, string what) => problems.Add($"{id}: {what}");
        if (routines.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != routines.Count)
            Bad("routine ids", "every built-in routine id must be unique");
        var repeated = new Routine
        {
            Steps =
            {
                new RoutineStep { Drill = "flick", RecoilOn = true, Runs = { new RoutineRun(1) } },
                new RoutineStep { Drill = "flick", Optional = true, Runs = { new RoutineRun(2, 1.2f) } },
            },
        };
        var full = repeated.ToPlaylist(out var fullSteps);
        var core = repeated.ToPlaylist(out var coreSteps, includeOptional: false);
        if (!fullSteps.SequenceEqual(new[] { 0, 1 }) || !coreSteps.SequenceEqual(new[] { 0 })
            || full.RecoilAt(0) != true || full.RecoilAt(1) != false || core.RecoilAt(0) != true
            || full.MinutesAt(1) != 2 || full.SensAt(1) != 1.2f)
            Bad("repeated drill", "per-run settings or optional step selection were lost");
        foreach (var r in routines)
        {
            var playlist = r.ToPlaylist(out var owners);
            int expectedRuns = r.Steps.Sum(s => s.Runs.Count);
            if (r.Playable && (playlist.Modes.Count != expectedRuns || owners.Count != expectedRuns))
                Bad(r.Id, "playlist drops a task or repetition");
            for (int n = 0; n < owners.Count; n++)
                if (!ReferenceEquals(r.StepOfRun(n), r.Steps[owners[n]]))
                    Bad(r.Id, $"round {n} points at the wrong task");
            if (r.Steps.Count == 0) Bad(r.Id, "no steps");
            if (r.Playable && r.Steps.Count(s => s.Drill.Length > 0) == 0)
                Bad(r.Id, "marked playable but no step has a drill");
            foreach (var s in r.Steps)
            {
                if (string.IsNullOrWhiteSpace(s.Scenario)) Bad(r.Id, "step without the original task name");
                else if (s.Scenario.Contains("Playlist externa", StringComparison.OrdinalIgnoreCase)
                    || s.Scenario.Contains("external playlist", StringComparison.OrdinalIgnoreCase)
                    || s.Scenario.Contains("AQUÍ", StringComparison.OrdinalIgnoreCase))
                    Bad(r.Id, $"placeholder scenario “{s.Scenario}”");
                if (!r.Playable) continue;
                if (s.Drill.Length == 0) { Bad(r.Id, $"step “{s.Scenario}” has no drill"); continue; }
                if (ModeRegistry.Find(s.Drill)?.Invoke().Key != s.Drill)
                    Bad(r.Id, $"drill “{s.Drill}” does not resolve to the exact authored key");
                if (s.Runs.Count == 0 || s.Minutes <= 0) Bad(r.Id, $"step “{s.Scenario}” has no runs");
                if (s.Runs.Any(run => !float.IsFinite(run.Minutes) || run.Minutes <= 0
                    || !float.IsFinite(run.Sens) || run.Sens <= 0))
                    Bad(r.Id, $"step “{s.Scenario}” has invalid timing or sensitivity");
                if (string.IsNullOrWhiteSpace(s.HowEs) || string.IsNullOrWhiteSpace(s.HowEn)
                    || string.IsNullOrWhiteSpace(s.WhyEs) || string.IsNullOrWhiteSpace(s.WhyEn))
                    Bad(r.Id, $"step “{s.Scenario}” lacks bilingual coaching instructions or purpose");
                if (s.DrillName.Length == 0) Bad(r.Id, $"drill “{s.Drill}” has no display name");
            }
        }
        foreach (var scenario in ScenarioDrills.All)
            if (scenario.At(0) != scenario || scenario.At(4) != scenario)
                Bad(scenario.Id, "global rank changes the authored scenario");
        Routine? ById(string id) => routines.FirstOrDefault(r => r.Id == id);
        var flicks = ById("cartoon-flicks");
        var micro = ById("cartoon-micro");
        var ingame = ById("voltaic-ingame");
        bool flicksOk = flicks is { Steps.Count: 8 } && MathF.Abs(flicks.Minutes - 32f) < 0.01f
            && flicks.Steps.All(s => s.Scenario == s.DrillName);
        bool microOk = micro is { Steps.Count: 12 } && MathF.Abs(micro.Minutes - 36f) < 0.01f
            && micro.Steps.All(s => s.Scenario == s.DrillName);
        bool ingameOk = ingame is { Playable: true } && ingame.Steps.Count > 0
            && ingame.Steps.All(s => s.Drill.Length > 0 && ModeRegistry.Find(s.Drill) != null);
        bool antiDrill = ModeRegistry.Find("anti-mirror") != null;
        if (!flicksOk) Bad("cartoon-flicks", "expected 8 steps, 32 min, name = drill name");
        if (!microOk) Bad("cartoon-micro", "expected 12 steps, 36 min, name = drill name");
        if (!ingameOk) Bad("voltaic-ingame", "expected a playable routine with a drill on every step");
        if (!antiDrill) Bad("anti-mirror", "the drill does not resolve");

        // Every step of the community routines must be the source task itself (a sc-* reproduction), not a generic
        // drill. Grouped source steps keep the full "A / B" text and play A; the drill name has to be that first task.
        string[] official = { "voltaic-easy", "bardoz-advanced", "voltaic-classic", "cartoon-warmup",
            "voltaic-valorant-advanced" };
        int officialSteps = 0;
        foreach (string id in official)
        {
            if (ById(id) is not { } r) { Bad(id, "the routine is missing"); continue; }
            foreach (var s in r.Steps)
            {
                if (!s.Drill.Contains(":sc-", StringComparison.OrdinalIgnoreCase))
                    Bad(id, $"“{s.Scenario}” still plays the generic drill “{s.Drill}”");
                else if (!s.Scenario.StartsWith(s.DrillName, StringComparison.Ordinal))
                    Bad(id, $"“{s.Scenario}” plays “{s.DrillName}”, not its first source task");
                else officialSteps++;
            }
        }
        if (officialSteps != official.Sum(id => ById(id)?.Steps.Count ?? 0))
            Bad("official tasks", $"{officialSteps} steps matched, expected {official.Sum(id => ById(id)?.Steps.Count ?? 0)}");
        if (ScenarioDrills.Find("voltaic-pokeball-ww6t") is not { Count: 6, Walls: 1, Drift: 0, ContactSeconds: > 0 }
            || ScenarioDrills.Find("voltaic-pokeball-ww6t")?.Create() is not { SingleClick: false, Weapon: WeaponKind.None }
            || ScenarioDrills.Find("voltaic-6wall18") is not { Count: 18, Walls: 6, TapOnly: true }
            || ScenarioDrills.Find("voltaic-6wall18")?.Create() is not { SingleClick: true, Weapon: WeaponKind.None }
            || ScenarioDrills.Find("voltaic-5-sphere-extra-small") is not { Count: 5, Drift: 0 }
            || ScenarioDrills.Find("voltaic-reactive-clicking-hard") is not { HitsToClear: 2 }
            || ScenarioDrills.Find("voltaic-pistol-strafe-gallery")?.Create() is not { Movement: true, Weapon: WeaponKind.Classic })
            Bad("official mechanics", "target count, movement or firing rules changed");
        var classicFirst = ById("voltaic-classic")?.Steps.FirstOrDefault();
        var easyPokeball = ById("voltaic-easy")?.Steps.FirstOrDefault(s => s.Drill == "flickx:sc-voltaic-pokeball-frenzy-te");
        if (classicFirst is not { Runs.Count: 3 } || MathF.Abs(classicFirst.Minutes - 5) > 0.01f
            || easyPokeball is not { Runs.Count: 10 } || easyPokeball.Runs.Any(r => r.Minutes != 1))
            Bad("official timings", "the three-run tracking block or 60-second Pokeball rounds changed");

        // The three new category routines exist, resolve and are playable.
        string[] labs = { "recoil-lab", "deathmatch-lab", "map-lab" };
        foreach (string id in labs)
        {
            if (ById(id) is not { Playable: true } r) { Bad(id, "the routine is missing or not playable"); continue; }
            if (r.Steps.Count == 0) Bad(id, "no steps");
            foreach (var s in r.Steps)
                if (s.Drill.Length == 0 || ModeRegistry.Find(s.Drill) == null)
                    Bad(id, $"drill “{s.Drill}” does not resolve");
        }

        // Match simulations always use a real magazine and camera climb, whatever the global options say.
        string[] matchModes = { "spray_vandal", "spray_phantom", "spray_transfer", "deathmatch", "siteclear",
            "postplant", "retake", "anchor", "flashmap", "sound" };
        foreach (string key in matchModes)
        {
            var mode = ModeRegistry.Find(key)?.Invoke();
            if (mode == null) { Bad(key, "the drill does not resolve"); continue; }
            if (!mode.ForcedRealAmmo || !mode.ForcedRecoil || mode.EffectiveInfiniteAmmo)
                Bad(key, "match simulation does not force real ammo + recoil");
        }
        var aimMode = ModeRegistry.Find("flick")?.Invoke();
        if (aimMode is { ForcedRealAmmo: true } or { ForcedRecoil: true })
            Bad("flick", "a pure aim drill must not force match settings");
        int forcedSteps = labs.Where(id => ById(id) is { } r && r.Steps.All(s =>
            ModeRegistry.Find(s.Drill)?.Invoke() is { ForcedRealAmmo: true, ForcedRecoil: true })).Count();

        CorrectiveRoutineCases(routines, problems);

        P($"  {(problems.Count == 0 ? "PASS" : "FAIL")} routines: {routines.Count} routines, {routines.Sum(r => r.Steps.Count)} steps, " +
          $"{routines.Sum(r => r.PlayableSteps)} with a built-in drill, {problems.Count} problems; " +
          $"cartoon {flicks?.Minutes:0.#}/{micro?.Minutes:0.#} min (32/36), in-game {ingame?.PlayableSteps ?? 0} playable steps, " +
          $"official {officialSteps}/{official.Sum(id => ById(id)?.Steps.Count ?? 0)}, forced labs {forcedSteps}/{labs.Length}");
        foreach (var problem in problems.Take(12)) P("    " + problem);

        var terms = Glossary.All.Select(t => t.Term).ToList();
        var known = new HashSet<string>(terms, StringComparer.OrdinalIgnoreCase);
        var missing = terms.Where(t => !GlossaryActions.Applicable(t) && !GlossaryActions.IsContext(t)).ToList();
        var stale = GlossaryActions.MappedTerms.Concat(GlossaryActions.ContextTerms).Where(t => !known.Contains(t)).ToList();
        var both = GlossaryActions.MappedTerms.Where(GlossaryActions.IsContext).ToList();
        var empty = GlossaryActions.MappedTerms.Where(t => GlossaryActions.For(t).Count == 0).ToList();
        var broken = new List<string>();
        foreach (var term in GlossaryActions.MappedTerms)
            foreach (var target in GlossaryActions.For(term))
            {
                if (target.Kind == GlossaryTargetKind.Drill && ModeRegistry.Find(target.Arg) == null)
                    broken.Add($"{term} → drill “{target.Arg}”");
                if (target.Kind == GlossaryTargetKind.Routines && target.Arg.Length > 0
                    && routines.All(r => r.Id != target.Arg))
                    broken.Add($"{term} → routine “{target.Arg}”");
            }
        var anti = GlossaryActions.For("Anti-Mirroring");
        bool antiOk = anti.Any(t => t.Kind == GlossaryTargetKind.Drill && t.Arg == "anti-mirror")
            && anti.Any(t => t.Kind == GlossaryTargetKind.Coach);
        if (!antiOk) broken.Add("Anti-Mirroring → expected a drill and a coach destination");
        bool glossaryOk = missing.Count == 0 && stale.Count == 0 && both.Count == 0 && empty.Count == 0 && broken.Count == 0;
        P($"  {(glossaryOk ? "PASS" : "FAIL")} glossary: {terms.Count} terms, {GlossaryActions.ImplementedCount} linked, " +
          $"{GlossaryActions.ContextCount} context; missing {missing.Count}, stale {stale.Count}, both {both.Count}, " +
          $"empty {empty.Count}, broken {broken.Count}; Anti-Mirroring drill+coach {(antiOk ? "yes" : "no")}");
        foreach (var line in missing.Take(8).Select(t => "missing " + t)
            .Concat(stale.Take(8).Select(t => "stale " + t)).Concat(broken.Take(8)))
            P("    " + line);
    }

    /// <summary>Structural and conditional-selection contracts for the ten measured-fault routines.</summary>
    static void CorrectiveRoutineCases(IReadOnlyList<Routine> routines, List<string> problems)
    {
        void Bad(string id, string what) => problems.Add($"{id}: {what}");
        (string Id, int Baseline, string[] Keys)[] specs =
        {
            ("aim-overflick", 1, new[]
            {
                "flickx:course-precision-0-0", "flickx:tech-brake-ladder", "flickx:coach-brake-near",
                "flickx:coach-brake-wide", "microx:coach-micro-confirm", "flickx:course-precision-0-1",
                "flickx:course-precision-0-0", "deathmatch",
            }),
            ("aim-underflick", 1, new[]
            {
                "flickx:course-sensitivity-2-0", "flickx:tech-wide-arm", "flickx:coach-brake-wide",
                "flickx:sens-braking", "microx:coach-micro-confirm", "flickx:course-sensitivity-2-1",
                "flickx:course-sensitivity-2-0", "deathmatch",
            }),
            ("aim-mixed-flick", 1, new[]
            {
                "flickx:course-sensitivity-0-0", "flickx:tech-clean-pace", "flickx:settle-confirm",
                "microx:line", "flickx:tech-vertical-brake", "flickx:course-sensitivity-0-1",
                "flickx:course-sensitivity-0-0", "deathmatch",
            }),
            ("aim-tremor", 2, new[]
            {
                "trackv:course-control-0-0", "flickx:course-precision-0-0", "trackv:tech-smooth-slow",
                "flickx:tech-still-hold", "trackv:sens-smooth", "trackv:tech-curve-track",
                "trackv:course-control-0-1", "trackv:course-control-0-0", "flickx:course-precision-0-0", "deathmatch",
            }),
            ("aim-tracking-control", 2, new[]
            {
                "trackv:course-tracking-0-0", "trackv:course-reactive-0-0", "trackv:tech-pace-match",
                "trackv:tech-reversal-read", "trackv:stopgo", "trackv:react-diagonal",
                "trackv:course-reactive-0-1", "trackv:course-tracking-0-0", "trackv:course-reactive-0-0", "deathmatch",
            }),
            ("aim-click-control", 2, new[]
            {
                "microx:course-micro-0-0", "flickx:course-precision-0-0", "microx:tech-one-correction",
                "microx:coach-micro-confirm", "flickx:settle-confirm", "flickx:tech-clean-pace",
                "microx:course-micro-0-1", "microx:course-micro-0-0", "flickx:course-precision-0-0", "deathmatch",
            }),
            ("aim-response-timing", 2, new[]
            {
                "reaction", "flickx:course-precision-0-0", "flickx:tech-brake-ladder", "reflex:tech-wait-commit",
                "flickx:timed", "reflex:quick", "reflex:course-reflex-0-1", "reaction",
                "flickx:course-precision-0-0", "deathmatch",
            }),
            ("aim-target-order", 1, new[]
            {
                "gridshot", "flickx:tech-sweep-order", "flickx:triple", "switch", "flickx:settle-confirm",
                "flickx:course-switching-0-1", "gridshot", "deathmatch",
            }),
            ("aim-crosshair-placement", 1, new[]
            {
                "peek", "flickx:tech-head-line", "microx:tech-body-to-head", "flickx:horizontal", "siteclear",
                "peek_mix", "peek", "deathmatch",
            }),
            ("aim-stop-shoot", 1, new[]
            {
                "counterstrafe", "flickx:tech-stop-shoot", "flickx:stop-tap", "anti-mirror", "peekduel",
                "jigglepeek", "counterstrafe", "deathmatch",
            }),
        };

        static bool ExpectedRecoil(string key) => key is "deathmatch" or "peek" or "siteclear" or "peek_mix"
            or "counterstrafe" or "peekduel" or "jigglepeek" or "flickx:tech-stop-shoot" or "flickx:stop-tap";
        static bool SameBlock(RoutineStep a, RoutineStep b) => a.Drill == b.Drill && a.RecoilOn == b.RecoilOn
            && a.Optional == b.Optional && a.Runs.Count == b.Runs.Count && a.Runs.Zip(b.Runs).All(pair =>
                pair.First.Minutes == pair.Second.Minutes && pair.First.Sens == pair.Second.Sens);

        int structuralBefore = problems.Count;
        foreach (var spec in specs)
        {
            if (routines.FirstOrDefault(r => r.Id == spec.Id) is not { } r)
            {
                Bad(spec.Id, "missing measured-fault routine");
                continue;
            }
            if (!r.Playable) Bad(spec.Id, "must be playable");
            if (r.Steps.Count != spec.Keys.Length) Bad(spec.Id, $"expected {spec.Keys.Length} ordered steps, got {r.Steps.Count}");
            if (MathF.Abs(r.Minutes - 18) > .001f) Bad(spec.Id, $"expected 18 full minutes, got {r.Minutes}");
            int runCount = r.Steps.Sum(s => s.Runs.Count);
            int expectedRuns = spec.Id == "aim-response-timing" ? 17 : 15; // two 30 s reaction baselines and repeats
            if (runCount != expectedRuns) Bad(spec.Id, $"expected {expectedRuns} full runs, got {runCount}");
            if (!r.CreditEn.Contains("does not establish", StringComparison.Ordinal)
                || !r.CreditEn.Contains("does not prove improvement", StringComparison.Ordinal))
                Bad(spec.Id, "missing sensitivity-causation and improvement guardrails");

            int count = Math.Min(r.Steps.Count, spec.Keys.Length);
            for (int i = 0; i < count; i++)
            {
                var step = r.Steps[i];
                if (step.Drill != spec.Keys[i]) Bad(spec.Id, $"step {i + 1} expected {spec.Keys[i]}, got {step.Drill}");
                if (ModeRegistry.Find(step.Drill)?.Invoke().Key != step.Drill)
                    Bad(spec.Id, $"step {i + 1} does not resolve exact drill {step.Drill}");
                if (step.RecoilOn != ExpectedRecoil(step.Drill))
                    Bad(spec.Id, $"step {i + 1} has wrong recoil for {step.Drill}");
                if (step.Optional != (i == r.Steps.Count - 1)) Bad(spec.Id, $"step {i + 1} has wrong optional flag");
                if (step.Runs.Any(run => run.Sens != 1f)) Bad(spec.Id, $"step {i + 1} must keep sensitivity at 1x");
                if (string.IsNullOrWhiteSpace(step.HowEn) || string.IsNullOrWhiteSpace(step.HowEs)
                    || string.IsNullOrWhiteSpace(step.WhyEn) || string.IsNullOrWhiteSpace(step.WhyEs))
                    Bad(spec.Id, $"step {i + 1} lacks bilingual instructions and purpose");
            }

            if (r.Steps.Count > spec.Baseline)
            {
                int validation = r.Steps.Count - 1 - spec.Baseline;
                for (int i = 0; i < spec.Baseline; i++)
                    if (validation + i >= 0 && validation + i < r.Steps.Count - 1 && !SameBlock(r.Steps[i], r.Steps[validation + i]))
                        Bad(spec.Id, $"baseline block {i + 1} and validation are not matched");
            }
            if (r.Steps.LastOrDefault() is not { Optional: true, Drill: "deathmatch", RecoilOn: true } transfer
                || transfer.Runs.Count != 1 || MathF.Abs(transfer.Minutes - 4) > .001f)
                Bad(spec.Id, "last step must be one optional four-minute deathmatch with recoil");

            var full = r.ToPlaylist(out var owners);
            var core = r.ToPlaylist(out var coreOwners, includeOptional: false);
            if (full.Modes.Count != expectedRuns || owners.Count != expectedRuns
                || core.Modes.Count != expectedRuns - 1 || coreOwners.Count != expectedRuns - 1)
                Bad(spec.Id, $"expected {expectedRuns}/{expectedRuns - 1} full/core runs, got {full.Modes.Count}/{core.Modes.Count}");
            if (MathF.Abs(full.TotalMinutes - 18) > .001f || MathF.Abs(core.TotalMinutes - 14) > .001f)
                Bad(spec.Id, $"expected 18/14 full/core playlist minutes, got {full.TotalMinutes}/{core.TotalMinutes}");
            if (!core.Modes.SequenceEqual(full.Modes.Take(core.Modes.Count))) Bad(spec.Id, "optional filtering changed the core order");
            var flat = r.Steps.SelectMany((s, owner) => s.Runs.Select(run => (owner, run))).ToArray();
            for (int i = 0; i < Math.Min(full.Modes.Count, flat.Length); i++)
            {
                var expected = flat[i];
                if (owners[i] != expected.owner || full.Modes[i] != r.Steps[expected.owner].Drill)
                    Bad(spec.Id, $"run {i + 1} lost its drill or step owner");
                if (full.MinutesAt(i) != expected.run.Minutes || full.SensAt(i) != 1f
                    || full.RecoilAt(i) != r.Steps[expected.owner].RecoilOn)
                    Bad(spec.Id, $"run {i + 1} lost minutes, 1x sensitivity or recoil");
            }
        }
        P($"  {(problems.Count == structuralBefore ? "PASS" : "FAIL")} corrective routine structure: " +
          $"{specs.Length} routines, exact drills/order, 14 min core + 4 min optional DM, matched validation, 1x sens and recoil");

        int selectionBefore = problems.Count;
        Diagnosis Finding(string id, Severity severity = Severity.Major) =>
            new(id, Skill.Flicking, severity, id, "measured evidence", "measured pattern", new[] { "cue" }, Array.Empty<string>(), 30);
        AimRoutineRecommendation? Select(string id, Severity severity = Severity.Major)
        {
            var profile = new SkillProfile();
            profile.Problems.Add(Finding(id, severity));
            return AimRoutinePrescription.For(profile);
        }
        (string Code, string Id)[] diagnosisCases =
        {
            ("OVERFLICK", "aim-overflick"), ("OVER_NEAR", "aim-overflick"), ("OVER_WIDE", "aim-overflick"),
            ("RECOVERED_OVER", "aim-overflick"), ("UNDERFLICK", "aim-underflick"),
            ("MIXED_FLICK", "aim-mixed-flick"), ("CURVED", "aim-mixed-flick"), ("LEFT_WEAK", "aim-mixed-flick"),
            ("RIGHT_WEAK", "aim-mixed-flick"), ("UP_WEAK", "aim-mixed-flick"), ("DOWN_WEAK", "aim-mixed-flick"),
            ("AIM_TREMOR", "aim-tremor"), ("JITTER", "aim-tremor"),
            ("TRACK_BEHIND", "aim-tracking-control"), ("TRACK_OVERRUN", "aim-tracking-control"),
            ("SLOW_REACQ", "aim-tracking-control"), ("MICRO_CONFIRM", "aim-click-control"),
            ("NO_MICRO", "aim-click-control"), ("SLOW_MICRO", "aim-click-control"), ("PREMATURE", "aim-click-control"),
            ("HESITATE", "aim-response-timing"), ("SLOW_START", "aim-response-timing"),
            ("SLOW_REACT", "aim-response-timing"), ("TARGET_ORDER", "aim-target-order"),
            ("XHAIR_LOW", "aim-crosshair-placement"), ("XHAIR_WIDE", "aim-crosshair-placement"),
            ("RUN_GUN", "aim-stop-shoot"), ("CLUMSY_MOVE", "aim-stop-shoot"), ("MIRRORING", "aim-stop-shoot"),
            ("SPRAY_VERT", "recoil-lab"), ("SPRAY_HORIZ", "recoil-lab"),
        };
        foreach (var test in diagnosisCases)
        {
            var selected = Select(test.Code);
            if (selected?.Routine.Id != test.Id || selected.Source?.Id != test.Code || selected.Sens != null)
                Bad("aim prescription", $"{test.Code} should select {test.Id} with its original evidence");
        }
        if (Select("UNDERFLICK", Severity.Minor)?.Routine.Id != "aim-underflick")
            Bad("aim prescription", "confirmed Minor findings must be eligible");
        if (Select("OVERFLICK", Severity.Tip) != null) Bad("aim prescription", "an unconfirmed Tip must not create a routine");
        if (Select("FLASH_SLOW") != null) Bad("aim prescription", "an unrelated finding must not borrow an aim routine");
        if (AimRoutinePrescription.For(new SkillProfile()) != null) Bad("aim prescription", "empty profile must keep the existing fallback");
        if (AimRoutinePrescription.For(null) != null) Bad("aim prescription", "null profile must be safe");

        var candidateOnly = new SkillProfile
        {
            Sens = new SensAdvice(.225f, 800, .240f, 30, 28, "higher", "candidate", .8f),
        };
        if (AimRoutinePrescription.For(candidateOnly) != null)
            Bad("aim prescription", "a candidate sensitivity without a measured fault must not create a routine");

        SensBlock Block(SensVerdict verdict, int flicks = 24, int off = 16, float seconds = 24)
        {
            var now = DateTime.Now;
            return new SensBlock(.225f, 4, 2, now.AddDays(-2), now, flicks, off, seconds,
                .20f, .80f, 6, 1.7f, 1.1f, 0, 0, .07f, .75f, verdict);
        }
        SkillProfile WithSens(SensBlock? current)
        {
            var profile = new SkillProfile { SensLab = new SensLabData { CurrentSens = .225f, Dpi = 800, Current = current } };
            return profile;
        }
        (SensVerdict Verdict, string Id)[] sensCases =
        {
            (SensVerdict.Overshoot, "aim-overflick"), (SensVerdict.Undershoot, "aim-underflick"),
            (SensVerdict.Mixed, "aim-mixed-flick"), (SensVerdict.Shaky, "aim-tremor"),
            (SensVerdict.Tracking, "aim-tracking-control"),
        };
        foreach (var test in sensCases)
        {
            var selected = AimRoutinePrescription.For(WithSens(Block(test.Verdict)));
            if (selected?.Routine.Id != test.Id || selected.Source != null || selected.Sens?.Verdict != test.Verdict)
                Bad("aim prescription", $"current measured {test.Verdict} should select {test.Id} with its SensBlock evidence");
        }
        if (AimRoutinePrescription.For(WithSens(Block(SensVerdict.Balanced))) != null
            || AimRoutinePrescription.For(WithSens(Block(SensVerdict.NoData))) != null)
            Bad("aim prescription", "balanced and no-data verdicts must not create routines");
        if (AimRoutinePrescription.For(WithSens(Block(SensVerdict.Overshoot, flicks: 4, off: 2, seconds: 0))) != null)
            Bad("aim prescription", "a thin but non-empty sample must not create a routine");
        var historyOnly = WithSens(null);
        historyOnly.SensLab!.History.Add(Block(SensVerdict.Overshoot));
        if (AimRoutinePrescription.For(historyOnly) != null)
            Bad("aim prescription", "history at another sensitivity must not stand in for the current block");

        var priority = WithSens(Block(SensVerdict.Undershoot));
        priority.Problems.Add(Finding("OVERFLICK"));
        if (AimRoutinePrescription.For(priority) is not { Routine.Id: "aim-overflick", Source.Id: "OVERFLICK" })
            Bad("aim prescription", "a specific confirmed diagnosis must take priority over the sens fallback");
        var deterministic = new SkillProfile();
        deterministic.Problems.Add(Finding("XHAIR_LOW"));
        deterministic.Problems.Add(Finding("OVERFLICK"));
        if (AimRoutinePrescription.For(deterministic)?.Routine.Id != "aim-crosshair-placement"
            || AimRoutinePrescription.For(deterministic)?.Routine.Id != "aim-crosshair-placement")
            Bad("aim prescription", "multiple findings must produce one deterministic recommendation in profile order");

        P($"  {(problems.Count == selectionBefore ? "PASS" : "FAIL")} corrective routine selection: " +
          $"{diagnosisCases.Length} diagnosis mappings (including recoil-lab spray reuse), {sensCases.Length} current-sens fallbacks, " +
          "evidence gates and deterministic priority");
    }

    // ------------------------------------------------------------------ 3D Rewind (.vtr)

    /// <summary>"--replay-check": one line per run, "  replay-check: PASS|FAIL|SKIP …" (plus size / rate for the report).</summary>
    static void ReplayCheck(string vtt, RunTelemetry t)
    {
        var support = Game.Replay.ReplayFile.SupportFor(t.Mode);
        var path = Game.Replay.ReplayFile.SidecarOf(vtt);
        if (support == Game.Replay.ReplaySupport.None)
        {
            P(File.Exists(path) ? "  replay-check: FAIL sidecar written for a drill without 3D replay" : "  replay-check: SKIP (no 3D replay for this drill)");
            return;
        }
        if (!File.Exists(path)) { P("  replay-check: FAIL no .vtr sidecar"); return; }
        long bytes = new FileInfo(path).Length;
        var rec = Game.Replay.ReplayFile.For(t);
        if (rec == null) { P(F($"  replay-check: FAIL sidecar unreadable ({bytes} B)")); return; }
        var bad = new List<string>();
        float dur = Math.Max(0.001f, t.Duration);
        if (rec.Header.Mode != t.Mode) bad.Add($"header mode {rec.Header.Mode} != {t.Mode}");
        // 60 Hz player track (cuts add a few; the first sample is at the first frame).
        float rate = rec.Player.Count / dur;
        if (rate < 54 || rate > 66) bad.Add(F($"player rate {rate:0.0}/s"));
        // Monotonic time everywhere.
        static bool Mono(IEnumerable<float> ts) { float p = float.NegativeInfinity; foreach (var x in ts) { if (!(x >= p)) return false; p = x; } return true; }
        if (!Mono(rec.Player.Select(s => s.T))) bad.Add("player time not monotonic");
        if (!Mono(rec.Events.Select(e => e.T))) bad.Add("event time not monotonic");
        int bots = 0, tgts = 0, samples = 0;
        foreach (var e in rec.Entities)
        {
            if (e.Kind == Game.Replay.EntKind.Bot) bots++; else tgts++;
            samples += e.Bot.Count + e.Tgt.Count;
            bool mono = e.Kind == Game.Replay.EntKind.Bot ? Mono(e.Bot.Select(s => s.T)) : Mono(e.Tgt.Select(s => s.T));
            if (!mono) bad.Add($"entity {e.Id} time not monotonic");
            if (e.EndT < e.SpawnT) bad.Add($"entity {e.Id} ends before it spawns");
        }
        // One PlayerShot event per telemetry shot, indices 0..n-1.
        var shotIdx = rec.Events.Where(e => e.Kind == Game.Replay.RxKind.PlayerShot).Select(e => e.Arg).ToList();
        if (shotIdx.Count != t.Shots.Count || !shotIdx.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, t.Shots.Count)))
            bad.Add($"{shotIdx.Count} PlayerShot events for {t.Shots.Count} shots");
        int kills = t.Events.Count(e => e.Kind == "kill");
        int dies = rec.Events.Count(e => e.Kind == Game.Replay.RxKind.BotDie);
        if (bots > 0 && dies < kills) bad.Add($"{dies} BotDie events < {kills} kills");
        // Size: under 0.5 MB per 120 s.
        double perMin = bytes * 60.0 / dur;
        if (bytes * 120.0 / dur > 512 * 1024) bad.Add(F($"too big: {bytes / 1024.0:0.0} KB for {dur:0.0} s"));
        string info = F($"{bytes / 1024.0:0.0} KB for {dur:0.0} s ({perMin / 1024.0:0.0} KB/min), player {rate:0.0}/s, {bots} bots, {tgts} targets, {samples} entity samples, {rec.Events.Count} events");
        P(bad.Count == 0 ? "  replay-check: PASS " + info : "  replay-check: FAIL " + string.Join("; ", bad) + " | " + info);
        if (!replayDump) return;
        // With --replay-dump: a peek at the tracks (first / middle / last sample, cuts, event kinds).
        static string V(Vector3 v) => FormattableString.Invariant($"({v.X:0.00},{v.Y:0.00},{v.Z:0.00})");
        var h = rec.Header;
        P(F($"    header: map={h.MapKey} hash={h.MapHash:x8} extras={h.ExtraSolids.Length} weapon={h.Weapon} enemy={h.EnemyColor} support={h.Support} vm={h.Viewmodel} app={h.AppVersion}"));
        if (rec.Player.Count > 0)
            foreach (var s in new[] { rec.Player[0], rec.Player[rec.Player.Count / 2], rec.Player[^1] })
                P(F($"    player t={s.T:0.000} eye={V(s.Eye)} zoom={s.VisualZoom:0.00} ads={s.AdsBlend:0.00} reload={s.Reload:0.00} blind={s.Blind:0.00} focus={V(s.Focus)} bits={s.Bits}"));
        P($"    player cuts={rec.Player.Count(s => (s.Bits & Game.Replay.PBits.Cut) != 0)}; events: " +
          string.Join(" ", rec.Events.GroupBy(e => e.Kind).Select(g => $"{g.Key}={g.Count()}")));
        foreach (var e in rec.Entities.Take(4))
        {
            P(F($"    ent {e.Id} {e.Kind} v{e.Variant} [{e.SpawnT:0.00}, {e.EndT:0.00}] n={e.Bot.Count + e.Tgt.Count} cuts={e.Bot.Count(s => (s.Bits & Game.Replay.BBits.Cut) != 0) + e.Tgt.Count(s => (s.Bits & Game.Replay.TBits.Cut) != 0)}"));
            foreach (var s in e.Bot.Take(1).Concat(e.Bot.TakeLast(1)))
                P(F($"      t={s.T:0.000} feet={V(s.Feet)} vel={V(s.Vel)} facing={Mathf.RadToDeg(s.Facing):0.0}° pitch={Mathf.RadToDeg(s.AimPitch):0.0}° {s.Bits}"));
            foreach (var s in e.Tgt.Take(1).Concat(e.Tgt.TakeLast(1)))
                P(F($"      t={s.T:0.000} pos={V(s.Pos)} r={s.Radius:0.000} {s.Bits}"));
        }
    }

    /// <summary>"--replay-selftest": a synthetic recording survives save → load within the quantisation error; damaged
    /// files load as null.</summary>
    /// <summary>Stored runs saved by older versions are repaired by <see cref="RunAnalysis.Normalize"/>: Site Anchor's
    /// flashes and Sound Lock's sight-to-hit "reaction" no longer feed Utility / Reaction, and agent / map drills' crosshair
    /// placement recorded before the 60° gate is dropped, while gated runs and Flash Dodge keep their numbers.</summary>
    static void FeedSelfTest()
    {
        P();
        P("##### COACH FEED SELF-TEST (stored runs of older versions)");
        void Ok(bool ok, string what) => P($"  {(ok ? "PASS" : "FAIL")} feed {what}");
        var flash = new Dictionary<string, float> { ["flash.n"] = 6, ["flash.dodge_pct"] = 10, ["flash.flashed_pct"] = 90, ["xhair.n"] = 3, ["xhair.gated"] = 1 };
        var a = RunAnalysis.Normalize("anchor:killjoy", 1, flash);
        Ok(!a.Keys.Any(k => k.StartsWith("flash.")) && a.ContainsKey("xhair.n"), "Site Anchor's flashes don't rate Utility");
        var f = RunAnalysis.Normalize("flashmap", 1, flash);
        Ok(f.ContainsKey("flash.dodge_tier"), "Flash Dodge still rates Utility");
        var s = RunAnalysis.Normalize("sound", 1, new Dictionary<string, float> { ["react.n"] = 3, ["react.ms"] = 1050 });
        Ok(!s.ContainsKey("react.ms"), "Sound Lock's sight-to-hit time doesn't rate Reaction");
        var old = new Dictionary<string, float> { ["xhair.n"] = 4, ["xhair.err_deg"] = 95, ["xhair.pitch_deg"] = -3, ["flick.n"] = 4 };
        var o = RunAnalysis.Normalize("smokeexec:omen", 1, old);
        Ok(!o.Keys.Any(k => k.StartsWith("xhair.")) && o.ContainsKey("flick.n"), "ungated crosshair placement of an old agent-drill run is dropped (flicks kept)");
        var g = new Dictionary<string, float>(old) { ["xhair.gated"] = 1, ["xhair.err_deg"] = 20 };
        Ok(RunAnalysis.Normalize("smokeexec:omen", 1, g).ContainsKey("xhair.err_deg"), "gated runs keep their crosshair placement");
        Ok(RunAnalysis.Normalize("deathmatch", 1, old).ContainsKey("xhair.err_deg"), "Deathmatch (always gated) keeps its crosshair placement");
    }

    /// <summary>"--recordings-selftest": the Rewind recordings keep rules (RecordingStore) on a throwaway temp folder:
    /// newest 20 kept, then ≤ 3 examples per problem the coach still sees, fixed problems / older than 30 days / orphan
    /// 3D sidecars deleted. Problem codes are pre-seeded in recordings.json, so the files can be empty.</summary>
    static void RecordingsSelfTest()
    {
        P();
        P("##### RECORDINGS SELF-TEST (keep rules)");
        void Ok(bool ok, string what) => P($"  {(ok ? "PASS" : "FAIL")} recordings {what}");
        string dir = Path.Combine(Path.GetTempPath(), "vt-recordings-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(dir);
            var codes = new Dictionary<string, string[]>();
            string Make(DateTime when, string mode, params string[] c)
            {
                string name = when.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + mode + ".vtt";
                File.WriteAllText(Path.Combine(dir, name), "");
                File.WriteAllText(Path.Combine(dir, Path.ChangeExtension(name, ".vtr")), "");
                codes[name] = c;
                return name;
            }
            var now = DateTime.Now;
            var recent = Enumerable.Range(0, 22).Select(i => Make(now.AddMinutes(-10 * (i + 1)), "flick")).ToList();      // 22 newest, no problems
            var over = Enumerable.Range(0, 5).Select(i => Make(now.AddDays(-10).AddMinutes(-i), "flick", "OVERFLICK")).ToList(); // still a problem
            var fixedP = Enumerable.Range(0, 3).Select(i => Make(now.AddDays(-12).AddMinutes(-i), "peek", "XHAIR_LOW")).ToList(); // fixed
            var ancient = Make(now.AddDays(-40), "flick", "OVERFLICK");                                                   // too old
            File.WriteAllText(Path.Combine(dir, "20200101_000000_orphan.vtr"), "");                                        // run gone
            File.WriteAllText(Path.Combine(dir, "recordings.json"), System.Text.Json.JsonSerializer.Serialize(new { Runs = codes }));

            Game.RecordingStore.Maintain(new[] { "OVERFLICK" }, dir, retainAll: true);
            Ok(codes.Keys.All(n => File.Exists(Path.Combine(dir, n)) &&
                File.Exists(Path.Combine(dir, Path.ChangeExtension(n, ".vtr")))),
                "local archive retains older telemetry and replay sidecars");
            Game.RecordingStore.Maintain(new[] { "OVERFLICK", "SLOW_MICRO" }, dir);

            bool Has(string n) => File.Exists(Path.Combine(dir, n));
            bool HasVtr(string n) => File.Exists(Path.Combine(dir, Path.ChangeExtension(n, ".vtr")));
            Ok(recent.Take(20).All(Has) && recent.Take(20).All(HasVtr), "newest 20 runs (and their 3D sidecars) kept");
            Ok(!Has(recent[20]) && !Has(recent[21]) && !HasVtr(recent[20]), "older runs with no current problem deleted (with sidecars)");
            Ok(over.Take(3).All(Has) && !Has(over[3]) && !Has(over[4]), "3 newest examples of a current problem kept, the rest deleted");
            Ok(!fixedP.Any(Has), "examples of a fixed problem deleted");
            Ok(!Has(ancient), $"runs older than {Game.RecordingStore.MaxAgeDays} days deleted");
            Ok(!File.Exists(Path.Combine(dir, "20200101_000000_orphan.vtr")), "orphan 3D sidecar deleted");
            var (runs, _) = Game.RecordingStore.Usage(dir);
            Ok(runs == 23, $"usage counts the kept runs ({runs})");
            Game.RecordingStore.DeleteAll(dir);
            Ok(Directory.GetFiles(dir).Length == 0, "delete all empties the folder");
        }
        catch (Exception e) { Ok(false, $"threw: {e.Message}"); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static void ReplaySelfTest()
    {
        P();
        P("##### REPLAY SELF-TEST (.vtr round trip)");
        void Ok(bool ok, string what) => P($"  {(ok ? "PASS" : "FAIL")} replay {what}");
        var rng = new Random(11);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        Vector3 V(float s) => new(R(-s, s), R(0, s / 4), R(-s, s));

        var rec = new Game.Replay.ReplayRecording { Duration = 20.5f };
        rec.Header = new Game.Replay.ReplayHeader
        {
            Mode = "deathmatch", MapKey = "ascent_a", MapHash = 0xDEADBEEF, Weapon = "Vandal", EnemyColor = "ff3355ff", TargetStyle = "valorant",
            AppVersion = "9.9.9-test", ExtraSolids = new[] { new[] { -2.6f, 0f, -9.9f, 2.6f, 4.4f, -9.75f }, new[] { 0.1f, 0.2f, 0.3f, 1.1f, 2.2f, 3.3f } },
            Outlines = true, Viewmodel = true, LeftHanded = true, Support = Game.Replay.ReplaySupport.Full,
        };
        float tt = 0;
        var eye = new Vector3(0, 1.6f, 0);
        for (int i = 0; i < 1230; i++)
        {
            tt += R(0.010f, 0.020f);
            eye += new Vector3(R(-0.08f, 0.08f), R(-0.01f, 0.01f), R(-0.08f, 0.08f));
            if (i == 600) eye += new Vector3(12, 0, -7); // respawn jump
            rec.Player.Add(new Game.Replay.PlayerSample
            {
                T = tt, Eye = eye, Focus = V(40), VisualZoom = i % 50 < 20 ? 1f + R(0, 1.5f) : 1f, AdsBlend = R(0, 1), Reload = R(0, 1), Blind = R(0, 1),
                Bits = (Game.Replay.PBits)rng.Next(64),
            });
        }
        for (int k = 0; k < 6; k++)
        {
            var e = new Game.Replay.EntityTrack { Id = (ushort)(k + 1), Kind = k < 4 ? Game.Replay.EntKind.Bot : Game.Replay.EntKind.Target, Variant = (byte)(k % 4), SpawnT = k, EndT = k == 0 ? float.PositiveInfinity : k + 10.25f };
            float et = k;
            for (int i = 0; i < 400; i++)
            {
                et += 1 / 60f;
                if (e.Kind == Game.Replay.EntKind.Bot)
                    e.Bot.Add(new Game.Replay.BotSample { T = et, Feet = V(60), Vel = V(7), Facing = R(-MathF.PI, MathF.PI), AimPitch = R(-1.4f, 1.4f), Bits = (Game.Replay.BBits)rng.Next(32) });
                else
                    e.Tgt.Add(new Game.Replay.TargetSample { T = et, Pos = V(30), Radius = R(0.05f, 0.6f), Bits = (Game.Replay.TBits)rng.Next(16) });
            }
            rec.Entities.Add(e);
        }
        for (int i = 0; i < 300; i++)
        {
            var kind = (Game.Replay.RxKind)(i % 5);
            rec.Events.Add(new Game.Replay.ReplayEvent(i * 0.05f, kind, (ushort)(i % 7), i % 3 == 0 ? Vector3.Zero : V(50), i % 2 == 0 ? Vector3.Up : Vector3.Zero, i % 4 == 0 ? 0 : rng.Next(-5, 5000)));
        }

        var dir = Path.Combine(Path.GetTempPath(), "vt-replay-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "run.vtr");
            Game.Replay.ReplayFile.Save(rec, path);
            long size = new FileInfo(path).Length;
            var back = Game.Replay.ReplayFile.Load(path);
            Ok(back != null, F($"save → load ({size / 1024.0:0.0} KB, {rec.Player.Count} player samples, {rec.Entities.Sum(e => e.Bot.Count + e.Tgt.Count)} entity samples, {rec.Events.Count} events)"));
            if (back == null) return;

            var h = back.Header; var h0 = rec.Header;
            bool hdr = h.Mode == h0.Mode && h.MapKey == h0.MapKey && h.MapHash == h0.MapHash && h.Weapon == h0.Weapon && h.EnemyColor == h0.EnemyColor
                && h.TargetStyle == h0.TargetStyle && h.AppVersion == h0.AppVersion && h.Outlines == h0.Outlines && h.Viewmodel == h0.Viewmodel
                && h.LeftHanded == h0.LeftHanded && h.Support == h0.Support && h.ExtraSolids.Length == h0.ExtraSolids.Length
                && h.ExtraSolids.Zip(h0.ExtraSolids).All(z => z.First.SequenceEqual(z.Second)) && back.Duration == rec.Duration;
            Ok(hdr, "header and duration exact (ExtraSolids bit-exact)");

            const float Tq = 0.5e-4f + 2e-6f;
            static float D(Vector3 a, Vector3 b) => MathF.Max(MathF.Abs(a.X - b.X), MathF.Max(MathF.Abs(a.Y - b.Y), MathF.Abs(a.Z - b.Z)));
            float eT = 0, eEye = 0, eFoc = 0, eZoom = 0, e8 = 0; bool bits = back.Player.Count == rec.Player.Count;
            for (int i = 0; bits && i < rec.Player.Count; i++)
            {
                var a = rec.Player[i]; var b = back.Player[i];
                eT = MathF.Max(eT, MathF.Abs(a.T - b.T)); eEye = MathF.Max(eEye, D(a.Eye, b.Eye)); eFoc = MathF.Max(eFoc, D(a.Focus, b.Focus));
                eZoom = MathF.Max(eZoom, MathF.Abs(a.VisualZoom - b.VisualZoom));
                e8 = MathF.Max(e8, MathF.Max(MathF.Abs(a.AdsBlend - b.AdsBlend), MathF.Max(MathF.Abs(a.Reload - b.Reload), MathF.Abs(a.Blind - b.Blind))));
                bits &= a.Bits == b.Bits;
            }
            Ok(bits && eT <= Tq && eEye <= 0.0005f + 1e-5f && eFoc <= 0.005f + 1e-5f && eZoom <= 0.0005f + 1e-6f && e8 <= 0.5f / 255 + 1e-6f,
               F($"player within quantisation: T {eT * 1000:0.000} ms, eye {eEye * 1000:0.00} mm, focus {eFoc * 100:0.00} cm, zoom {eZoom:0.0000}, 8-bit {e8 * 255:0.00}/255"));

            float bT = 0, bFeet = 0, bVel = 0, bFace = 0, bPitch = 0, gPos = 0, gRad = 0; bool ents = back.Entities.Count == rec.Entities.Count;
            for (int k = 0; ents && k < rec.Entities.Count; k++)
            {
                var a = rec.Entities[k]; var b = back.Entities[k];
                ents &= a.Id == b.Id && a.Kind == b.Kind && a.Variant == b.Variant && a.SpawnT == b.SpawnT && a.EndT.Equals(b.EndT)
                        && a.Bot.Count == b.Bot.Count && a.Tgt.Count == b.Tgt.Count;
                for (int i = 0; ents && i < a.Bot.Count; i++)
                {
                    var x = a.Bot[i]; var y = b.Bot[i];
                    bT = MathF.Max(bT, MathF.Abs(x.T - y.T)); bFeet = MathF.Max(bFeet, D(x.Feet, y.Feet)); bVel = MathF.Max(bVel, D(x.Vel, y.Vel));
                    bFace = MathF.Max(bFace, MathF.Abs(Mathf.AngleDifference(x.Facing, y.Facing))); bPitch = MathF.Max(bPitch, MathF.Abs(x.AimPitch - y.AimPitch));
                    ents &= x.Bits == y.Bits;
                }
                for (int i = 0; ents && i < a.Tgt.Count; i++)
                {
                    var x = a.Tgt[i]; var y = b.Tgt[i];
                    bT = MathF.Max(bT, MathF.Abs(x.T - y.T)); gPos = MathF.Max(gPos, D(x.Pos, y.Pos)); gRad = MathF.Max(gRad, MathF.Abs(x.Radius - y.Radius));
                    ents &= x.Bits == y.Bits;
                }
            }
            Ok(ents && bT <= Tq && bFeet <= 0.005f + 2e-5f && bVel <= 0.005f + 1e-5f && bFace <= MathF.PI / 65536 + 1e-5f && bPitch <= 0.0005f + 1e-6f
               && gPos <= 0.0005f + 1e-5f && gRad <= 0.0005f + 1e-6f,
               F($"entities within quantisation: T {bT * 1000:0.000} ms, feet {bFeet * 100:0.00} cm, vel {bVel * 100:0.00} cm/s, facing {Mathf.RadToDeg(bFace):0.0000}°, pitch {bPitch * 1000:0.00} mrad, target {gPos * 1000:0.00} mm r {gRad * 1000:0.00} mm"));
            Ok(back.Events.SequenceEqual(rec.Events), $"events exact ({back.Events.Count})");

            // Damaged files: truncated anywhere, wrong magic / version, missing → null (never throws).
            var bytes = File.ReadAllBytes(path);
            bool allNull = true;
            foreach (int len in new[] { 0, 3, 8, 20, bytes.Length / 4, bytes.Length / 2, bytes.Length - 10, bytes.Length - 5 })
            {
                var cut = Path.Combine(dir, $"cut{len}.vtr");
                File.WriteAllBytes(cut, bytes[..Math.Max(0, len)]);
                if (Game.Replay.ReplayFile.Load(cut) != null) { allNull = false; P($"    truncated to {len} B loaded"); }
            }
            Ok(allNull, F($"truncated files load as null ({bytes.Length} B file)"));
            var wrong = (byte[])bytes.Clone(); wrong[4] = 99;
            File.WriteAllBytes(Path.Combine(dir, "ver.vtr"), wrong);
            var magic = (byte[])bytes.Clone(); magic[0] ^= 0xff;
            File.WriteAllBytes(Path.Combine(dir, "magic.vtr"), magic);
            Ok(Game.Replay.ReplayFile.Load(Path.Combine(dir, "ver.vtr")) == null && Game.Replay.ReplayFile.Load(Path.Combine(dir, "magic.vtr")) == null
               && Game.Replay.ReplayFile.Load(Path.Combine(dir, "missing.vtr")) == null, "unknown version / bad magic / missing file load as null");

            // Interpolation never crosses a cut; empty recording round-trips.
            var p0 = new Game.Replay.ReplayRecording();
            p0.Player.Add(new Game.Replay.PlayerSample { T = 1, Eye = Vector3.Zero, VisualZoom = 1 });
            p0.Player.Add(new Game.Replay.PlayerSample { T = 2, Eye = new Vector3(10, 0, 0), VisualZoom = 1, Bits = Game.Replay.PBits.Cut });
            var empty = Game.Replay.ReplayFile.Read(new MemoryStream(Game.Replay.ReplayFile.Encode(new Game.Replay.ReplayRecording())));
            Ok(p0.PlayerAt(1.5f).Eye == Vector3.Zero && empty != null && empty.Player.Count == 0 && empty.Entities.Count == 0, "cut holds the previous sample; empty recording round-trips");

            // Support table.
            var S = Game.Replay.ReplayFile.SupportFor;
            bool sup = S("flick") == Game.Replay.ReplaySupport.Full && S("deathmatch") == Game.Replay.ReplaySupport.Full && S("peek_mix") == Game.Replay.ReplaySupport.Full
                && S("angleclear") == Game.Replay.ReplaySupport.Full
                && S("flashpeek:skye") == Game.Replay.ReplaySupport.Partial && S("anchor:killjoy") == Game.Replay.ReplaySupport.Partial
                && S("retake") == Game.Replay.ReplaySupport.Partial && S("something_new") == Game.Replay.ReplaySupport.Partial
                && S("reaction") == Game.Replay.ReplaySupport.None && S("sensfinder") == Game.Replay.ReplaySupport.None && S("xhairfinder") == Game.Replay.ReplaySupport.None;
            Ok(sup, "support table");
        }
        catch (Exception e) { Ok(false, $"threw {e.GetType().Name}: {e.Message}"); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
