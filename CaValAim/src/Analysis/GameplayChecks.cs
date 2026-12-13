using System.Text.Json;
using Godot;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Game.Weapon;
using CaValAim.Audio;

namespace CaValAim.Analysis;

/// <summary>Regression cases for real movement paths, timing and spatial audio.</summary>
static class GameplayChecks
{
    public static void Run(Action<string> report)
    {
        void Check(bool ok, string label) => report($"  {(ok ? "PASS" : "FAIL")} gameplay: {label}");
        Check(UI.TaskSearch.Matches("REACCION periferica", "Reacción periférica") &&
            UI.TaskSearch.Matches("micro", "Microcorrecciones") &&
            !UI.TaskSearch.Matches("tracking invisible", "Tracking continuo") && UI.TaskSearch.Matches("  ", "Cualquiera"),
            "library search ignores accents/case, matches partial words and requires all terms");
        // Custom enemy colour must drive the target's body colour, not keep a dark ball.
        {
            var previousOverride = Main.I.Settings.EnemyColorOverride;
            try
            {
                Main.I.Settings.EnemyColorOverride = 4;
                var custom = Game.Target.Create(0.5f, Colors.White);
                var mat = (ShaderMaterial)custom.GetType().GetField("vmat", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(custom)!;
                Check(((Color)mat.GetShaderParameter("body_color")).Equals(Colors.White), "target custom colour drives body colour (white ball)");
                Main.I.Settings.EnemyColorOverride = 0;
                var normal = Game.Target.Create(0.5f, Colors.White);
                var mat2 = (ShaderMaterial)normal.GetType().GetField("vmat", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(normal)!;
                Check(!((Color)mat2.GetShaderParameter("body_color")).Equals(Colors.White), "target default valorant look keeps dark body");
            }
            finally { Main.I.Settings.EnemyColorOverride = previousOverride; }
        }

        foreach (string section in Modes.TrainingCatalog.Sections)
        {
            var tasks = Modes.ModeRegistry.All.Select(make => make())
                .Where(m => m.Category != "Agents" && Modes.TrainingCatalog.SectionOf(m) == section).ToArray();
            Check(tasks.Length >= 20, $"training section {section}: {tasks.Length} exercises");
        }
        Check(Modes.TrainingCatalog.All.Select(v => v.Key).Distinct().Count() == 180,
            "180 unique progression keys");
        foreach (var variant in Modes.TrainingCatalog.All)
            Check(Modes.ModeRegistry.Find(variant.Key)?.Invoke().Key == variant.Key,
                $"catalog resolves {variant.Key}");
        var prescription = PersonalDrills.For(new Diagnosis("FLICK_SMALL", Skill.Flicking, Severity.Major,
            "", "", "", Array.Empty<string>(), Array.Empty<string>(), 12));
        Check(prescription != null && Modes.ModeRegistry.Find(prescription)?.Invoke().Key == prescription,
            "missing authored drill gets a reproducible personal task");
        Check(!RunAnalysis.StaticTargetMode("flickx:course-dynamic-0-0") &&
            RunAnalysis.StaticTargetMode("flickx:course-precision-0-0"),
            "moving click targets cannot masquerade as sensitivity braking errors");

        // Recommended routines: a new player gets the complete baseline, partial profiles gather evidence before
        // acting on Tips, and a well-rated profile keeps its personalised diagnosis-first plan.
        var emptyPlan = CoachPlan.Build(new SkillProfile());
        Check(emptyPlan.IsOnboarding && !emptyPlan.IsProvisional && emptyPlan.Steps.Count == CoachPlan.Starter.Length &&
            emptyPlan.TotalRuns == CoachPlan.Starter.Sum(s => s.Target) && emptyPlan.Steps.Select(s => s.Drill).Distinct().Count() == CoachPlan.Starter.Length &&
            emptyPlan.Steps.All(s => Modes.ModeRegistry.Find(s.Drill)?.Invoke().Key == s.Drill),
            $"recommended empty profile: all {CoachPlan.Starter.Length} baseline drills and {emptyPlan.TotalRuns} runs resolve");
        var emptyAgain = CoachPlan.Build(new SkillProfile());
        Check(string.Join("|", emptyPlan.Queue()) == string.Join("|", emptyAgain.Queue()),
            "recommended baseline is deterministic, including repetitions and recoil");
        var partialProfile = new SkillProfile { RunsAnalyzed = 4 };
        partialProfile.Skills.Add(new SkillRating(Skill.Flicking, 1.5f, 0.8f, 20, ""));
        partialProfile.Problems.Add(new Diagnosis("POSSIBLE_ONLY", Skill.Flicking, Severity.Tip, "Possible", "One clue", "",
            Array.Empty<string>(), new[] { "spider" }, 2));
        var partialPlan = CoachPlan.Build(partialProfile);
        Check(partialPlan.IsProvisional && !partialPlan.IsOnboarding && partialPlan.Steps.Count > 0 &&
            partialPlan.Steps.All(s => s.Source == null || s.Source.Severity != Severity.Tip) && partialPlan.Steps.Any(s => s.Source == null),
            "recommended partial profile prioritises evidence over unconfirmed Tips");
        var fullProfile = new SkillProfile { RunsAnalyzed = 40, OverallTier = 2 };
        foreach (var skill in Enum.GetValues<Skill>())
            fullProfile.Skills.Add(new SkillRating(skill, skill == Skill.Movement ? 0.5f : 2, 0.8f, 30, ""));
        var major = new Diagnosis("RUN_GUN", Skill.Movement, Severity.Major, "Confirmed movement issue", "Measured misses", "",
            Array.Empty<string>(), new[] { "counterstrafe" }, 30);
        fullProfile.Problems.Add(major);
        var fullPlan = CoachPlan.Build(fullProfile);
        Check(!fullPlan.IsProvisional && !fullPlan.IsOnboarding && fullPlan.Steps.Count <= 4 && fullPlan.Steps[0].Source == major,
            "recommended complete profile keeps its confirmed diagnosis first");
        var balancedProfile = new SkillProfile { RunsAnalyzed = 40, OverallTier = 2 };
        foreach (var skill in Enum.GetValues<Skill>())
            balancedProfile.Skills.Add(new SkillRating(skill, 2, 0.8f, 30, ""));
        var balancedPlan = CoachPlan.Build(balancedProfile);
        Check(!balancedPlan.IsOnboarding && !balancedPlan.IsProvisional && balancedPlan.Steps.Count == 4 && balancedPlan.TotalRuns == 4,
            "recommended balanced veteran gets varied practice, not new-player onboarding");

        var measuredUnder = new SensBlock(.225f, 4, 2, DateTime.Now.AddDays(-2), DateTime.Now, 24, 16, 0,
            .20f, .80f, 6, 1.7f, 1.1f, 0, 0, .07f, .75f, SensVerdict.Undershoot);
        var underCorrection = UI.SensLabScreen.CorrectivePlan(measuredUnder);
        Check(underCorrection is { Steps.Count: >= 2 and <= 3 } && underCorrection.Steps.All(s =>
                Modes.ModeRegistry.Find(s.Drill)?.Invoke().Key == s.Drill && s.Runs > 0
                && s.Source != null && s.Source.Fixes.Length > 0 && !string.IsNullOrWhiteSpace(s.Source.Fixes[0])
                && s.Recoil == CoachPlan.RecoilFor(s.Drill).Advice),
            "sensitivity correction: undershoot has resolvable steps, repetitions, cues and matching recoil");
        foreach (var kind in new[] { SensVerdict.Overshoot, SensVerdict.Mixed, SensVerdict.Shaky, SensVerdict.Tracking })
        {
            var correction = UI.SensLabScreen.CorrectivePlan(measuredUnder with { Verdict = kind });
            Check(correction is { Steps.Count: >= 2 and <= 3 } && correction.Steps.All(s =>
                    Modes.ModeRegistry.Find(s.Drill)?.Invoke().Key == s.Drill && s.Source?.Fixes.Length > 0),
                $"sensitivity correction: {kind} has a playable routine");
        }
        Check(UI.SensLabScreen.CorrectivePlan(measuredUnder with { Verdict = SensVerdict.Balanced }) == null,
            "sensitivity correction: balanced measurements never create a routine");
        Check(UI.SensLabScreen.CorrectivePlan(measuredUnder with { Flicks = 4, OffTarget = 2 }) == null,
            "sensitivity correction: insufficient measurements never create a routine");

        // Every section's runs feed the global sensitivity analysis, even sections with their own sens profile.
        var sensStore = new StatsStore();
        sensStore.Runs.Add(new RunRecord
        {
            Mode = "flick", When = DateTime.Now, Sens = .30f, SensSection = "Precision", Tier = 1,
            Metrics = new Dictionary<string, float>
            {
                ["analysis.version"] = 3, ["context.dpi"] = 800, ["context.weapon"] = 1,
                ["flick.n_still"] = 40, ["flick.n_over"] = 32, ["flick.n_under"] = 8, ["flick.n_off"] = 40,
                ["flick.overshoot_share"] = .8f, ["flick.under_share"] = .2f,
                ["shot.n"] = 40, ["micro.n"] = 20,
            },
        });
        var sensProfile = Coach.BuildProfile(sensStore, .30f, 800, 1,
            new Dictionary<string, float> { ["Precision"] = .22f });
        Check(sensProfile.Sens is { Confidence: > 0 } sensAdvice && sensAdvice.Reason.Contains("Signals:")
            && sensProfile.SensLab?.Current is { HasData: true },
            "sensitivity analysis uses runs from sections with their own profile too");

        // Balanced over/under counts can still land systematically past centre: the magnitude bias (and the
        // absolute gain, present on older runs) must produce a recommendation instead of a permanent "keep".
        var biasStore = new StatsStore();
        for (int s = 0; s < 2; s++)
            biasStore.Runs.Add(new RunRecord
            {
                Mode = "flick", When = DateTime.Now.AddDays(-2 + s * 2), Sens = .30f, Tier = 1,
                Metrics = new Dictionary<string, float>
                {
                    ["analysis.version"] = 4, ["context.dpi"] = 800, ["context.weapon"] = 1,
                    ["flick.n_still"] = 100, ["flick.n_over"] = 25, ["flick.n_under"] = 25, ["flick.n_off"] = 50,
                    ["flick.overshoot_share"] = .5f, ["flick.under_share"] = .5f, ["flick.bias_r"] = .8f, ["flick.gain"] = 1.08f,
                },
            });
        var biasProfile = Coach.BuildProfile(biasStore, .30f, 800, 1);
        Check(biasProfile.Sens?.Direction == "lower" && biasProfile.SensLab?.Current?.Verdict == SensVerdict.Overshoot,
            "sensitivity: balanced counts with a strong landing bias still recommend (magnitude + gain)");

        // Legacy runs have no bias keys, but flick.gain alone must be able to point the recommendation.
        var legacyStore = new StatsStore();
        for (int s = 0; s < 2; s++)
            legacyStore.Runs.Add(new RunRecord
            {
                Mode = "flick", When = DateTime.Now.AddDays(-2 + s * 2), Sens = .30f, Tier = 1,
                Metrics = new Dictionary<string, float>
                {
                    ["analysis.version"] = 3, ["context.dpi"] = 800, ["context.weapon"] = 1,
                    ["flick.n"] = 120, ["flick.n_still"] = 120, ["flick.n_over"] = 30, ["flick.n_under"] = 30, ["flick.n_off"] = 60,
                    ["flick.overshoot_share"] = .5f, ["flick.under_share"] = .5f, ["flick.gain"] = 1.14f,
                    ["flick.mean_overshoot_deg"] = 4f, ["flick.mean_undershoot_deg"] = 1f, ["flick.r_deg"] = 1f,
                },
            });
        var legacyProfile = Coach.BuildProfile(legacyStore, .30f, 800, 1);
        Check(legacyProfile.Sens?.Direction == "lower" && legacyProfile.Sens.RecommendedSens <= .30f * .93f,
            "sensitivity: legacy runs without bias keys still recommend (derived landing bias + gain, sized step)");

        // Aim-only ("other games") filtering: generic aim stays, Valorant execution/movement/spray goes.
        Modes.TrainingMode Mode(string key) => Modes.ModeRegistry.Find(key)!();
        Check(Modes.TrainingCatalog.IsAimOnly(Mode("gridshot")) && Modes.TrainingCatalog.IsAimOnly(Mode("flick"))
            && Modes.TrainingCatalog.IsAimOnly(Mode("tracking")) && Modes.TrainingCatalog.IsAimOnly(Mode("reactlab:visual")),
            "aim-only mode keeps generic flick/tracking/reaction drills");
        Check(!Modes.TrainingCatalog.IsAimOnly(Mode("peek")) && !Modes.TrainingCatalog.IsAimOnly(Mode("spray_vandal"))
            && !Modes.TrainingCatalog.IsAimOnly(Mode("deathmatch")) && !Modes.TrainingCatalog.IsAimOnly(Mode("counterstrafe"))
            && !Modes.TrainingCatalog.IsAimOnly(Mode("flashpeek")),
            "aim-only mode hides Valorant execution, spray patterns, deathmatch and movement drills");

        // Skill rows open only their own drills.
        Check(UI.SkillDrillsScreen.Matches(Skill.Flicking, Mode("gridshot"))
            && !UI.SkillDrillsScreen.Matches(Skill.Flicking, Mode("spray_vandal"))
            && UI.SkillDrillsScreen.Matches(Skill.Utility, Mode("flashpeek"))
            && !UI.SkillDrillsScreen.Matches(Skill.Movement, Mode("gridshot"))
            && UI.SkillDrillsScreen.Matches(Skill.Movement, Mode("counterstrafe")),
            "skill drill mapping: each skill matches only its own drills");
        var flickDrills = UI.SkillDrillsScreen.DrillsFor(Skill.Flicking, aimOnly: false);
        Check(flickDrills.Any(x => x.Info.Key == "flick") && flickDrills.Any(x => x.Info.Key == "gridshot")
            && flickDrills.All(x => !x.Info.Key.StartsWith("spray", StringComparison.Ordinal)),
            "skill drills list starts with the curated drills and contains nothing else");
        Check(UI.SkillDrillsScreen.DrillsFor(Skill.Utility, aimOnly: true).Count == 0
            && UI.SkillDrillsScreen.DrillsFor(Skill.Tracking, aimOnly: true).Count > 0,
            "aim-only skill lists drop Valorant-only skills but keep tracking");

        // Routines stay available in aim-only mode, filtered to generic aim steps (incl. Lock-In plans).
        string prevGame = Main.I.Settings.TrainingGame;
        try
        {
            Main.I.Settings.TrainingGame = "other";
            bool anyRoutine = false;
            foreach (var routine in Core.RoutineLibrary.All)
            {
                var pl = routine.ToPlaylist(out _);
                if (pl.Modes.Count > 0) anyRoutine = true;
                foreach (string key in pl.Modes)
                    Check(Modes.TrainingCatalog.IsAimOnly(Modes.ModeRegistry.Find(key)!()),
                        $"aim-only routines: {routine.Id} only plays aim steps");
            }
            var plan = Warmup.WarmupPlan.Build(Warmup.WarmupPresets.All.First(p => p.Key == "standard"),
                Warmup.ShiftMode.Off, Warmup.WarmupPresets.DefaultShiftPct, .3f, false);
            Check(anyRoutine && plan.Steps.Count > 0
                && plan.Steps.All(s => Modes.TrainingCatalog.IsAimOnly(Modes.ModeRegistry.Find(s.Mode)!())),
                "aim-only routines: library routines and Lock-In plans keep only aim steps (no deathmatch/tactical)");
        }
        finally { Main.I.Settings.TrainingGame = prevGame; }

        // Drills without flick trials (reaction, spray, ...) still feed H1 through first-shot evidence.
        var fallbackRun = new RunTelemetry { Mode = "reaction", Tier = 1, Sens = .3f, Dpi = 800, Weapon = "Vandal", Duration = 2 };
        for (int i = 0; i < 40; i++)
        {
            bool focused = i >= 10 && i < 30;
            fallbackRun.Frames.Add(new FrameSample
            {
                T = i * .05f, FocusId = focused ? 7 : 0,
                FocusYaw = focused ? 10f : 0f, FocusRadius = focused ? 1f : 0f,
                Flags = (byte)FrameFlags.Alive,
            });
        }
        fallbackRun.Shots.Add(new ShotSample { T = 1f, Zone = -1, FocusId = 7, ErrYaw = 2f, FocusRadius = 1f, Accurate = true });
        var fallbackMetrics = RunAnalysis.Run(fallbackRun);
        Check(fallbackMetrics.GetValueOrDefault("sens.n") == 1 && fallbackMetrics.GetValueOrDefault("sens.over") == 1,
            "sensitivity: drills without flick trials still feed the first-shot evidence");

        Check(Game.Bots.BotBrain.TurnDegPerSec(Difficulty.Get(4).Bot) > Game.Bots.BotBrain.TurnDegPerSec(Difficulty.Get(0).Bot),
            "bot aim turn speed follows the difficulty skill instead of snapping every tier equally");
        Check(Game.Bots.BotBrain.SoundErrorRadius(0, 30) > Game.Bots.BotBrain.SoundErrorRadius(0, 5)
            && Game.Bots.BotBrain.SoundErrorRadius(5, 30) < Game.Bots.BotBrain.SoundErrorRadius(0, 30),
            "bot hearing uncertainty grows with distance and stays nonzero at Nightmare");
        var heardSource = new Vector3(12, 1, -8);
        var heard = Game.Bots.BotBrain.SoundPosition(heardSource, Vector3.Zero, 2, new Random(19));
        float heardRadius = Game.Bots.BotBrain.SoundErrorRadius(2, heardSource.DistanceTo(Vector3.Zero));
        Check(Mathf.Abs(heard.Y - heardSource.Y) < .0001f && new Vector2(heard.X - heardSource.X, heard.Z - heardSource.Z).Length() <= heardRadius + .0001f,
            "bot sound estimates stay in the horizontal uncertainty disk");
        Check(Game.Bots.BotBrain.SoundPosition(heardSource, Vector3.Zero, 2, new Random(19)) == heard,
            "bot sound uncertainty is deterministic with the match RNG");
        Check(Modes.TacticalSite.StableSeed("lotus") == Modes.TacticalSite.StableSeed("lotus")
            && Modes.TacticalSite.StableSeed("lotus") != Modes.TacticalSite.StableSeed("ascent"),
            "tactical layout seeds use a stable text hash rather than process-randomized String.GetHashCode");

        Check(CaValAim.Maps.MapSpots.All.All(m => World.Themes.For(m).Key == m.Key),
            "every map keeps its own lighting preset");
        CollisionChecks();
        // ---- coach-built drills (CoachForge) ----
        Diagnosis Finding(string id, Skill skill) => new(id, skill, Severity.Major, "", "", "", Array.Empty<string>(), Array.Empty<string>(), 30);
        var small = new Dictionary<string, float> { ["flick.n_still"] = 40, ["flick.mean_overshoot_deg"] = 0.6f, ["flick.amp_deg"] = 18, ["flick.r_deg"] = 0.57f };
        var large = new Dictionary<string, float>(small) { ["flick.mean_overshoot_deg"] = 1.4f };
        string? builtSmall = PersonalDrills.For(Finding("OVERFLICK", Skill.Flicking), small);
        string? builtLarge = PersonalDrills.For(Finding("OVERFLICK", Skill.Flicking), large);
        var variantSmall = builtSmall == null ? null : PersonalDrills.Resolve(builtSmall[(builtSmall.IndexOf(':') + 1)..]);
        var variantLarge = builtLarge == null ? null : PersonalDrills.Resolve(builtLarge[(builtLarge.IndexOf(':') + 1)..]);
        Check(builtSmall != null && builtSmall.Contains(CoachForge.Prefix) && builtSmall == PersonalDrills.For(Finding("OVERFLICK", Skill.Flicking), small)
            && Modes.ModeRegistry.Find(builtSmall)?.Invoke().Key == builtSmall,
            "coach builds a reproducible, playable drill from measured overshoot");
        Check(variantSmall != null && variantLarge != null && variantLarge.Radius > variantSmall.Radius && variantSmall.At(0) == variantSmall,
            "a larger measured error builds a larger target, and the built size ignores the difficulty tier");
        Check(PersonalDrills.For(Finding("OVERFLICK", Skill.Flicking), new Dictionary<string, float> { ["flick.n_still"] = 3 })
            == PersonalDrills.For(Finding("OVERFLICK", Skill.Flicking)),
            "too few measurements fall back to the authored prescription");
        var trackM = new Dictionary<string, float> { ["track.secs"] = 40, ["track.jitter"] = 1.1f, ["track.r_deg"] = 1.2f, ["track.lag_deg"] = 1.5f, ["track.overrun_deg"] = 1.3f };
        foreach (string code in new[] { "JITTER", "TRACK_BEHIND", "TRACK_OVERRUN" })
        {
            string? key = PersonalDrills.For(Finding(code, Skill.Tracking), trackM);
            Check(key != null && key.StartsWith("trackv:" + CoachForge.Prefix, StringComparison.Ordinal) && Modes.ModeRegistry.Find(key)?.Invoke().Key == key,
                "coach builds a tracking drill for " + code);
        }
        Check(CoachForge.Resolve("forge-over-x-30") == null && CoachForge.Resolve("forge-nothing-10") == null && CoachForge.Resolve("forge-over") == null
            && CoachForge.Resolve("forge-over-9999-9999") is { Radius: <= 0.48f, Yaw: <= 60 },
            "malformed built ids are rejected and out-of-range values are clamped");

        // ---- Academy ----
        Check(Academy.All.Select(t => t.Id).Distinct().Count() == Academy.All.Length && Academy.All.All(t =>
                t.StepsEn.Length == t.StepsEs.Length && t.StepsEn.Length >= 4 && t.MistakesEn.Length == t.MistakesEs.Length
                && t.NameEs.Length > 0 && t.SummaryEs.Length > 0 && t.CueEs.Length > 0),
            $"academy: {Academy.All.Length} lessons, each complete in English and Spanish");
        foreach (var lesson in Academy.All)
            Check(lesson.Drills.Length >= 3 && lesson.Drills.All(k => Modes.ModeRegistry.Find(k)?.Invoke().Key == k),
                $"academy lesson {lesson.Id}: every drill resolves");
        Check(Academy.All.SelectMany(t => t.Videos).All(v => v.Url.StartsWith("https://www.youtube.com/watch?v=", StringComparison.Ordinal)
                && v.Url.Length == 43 && v.Author.Length > 0 && v.Title.Length > 0 && v.Language is "en" or "es"),
            "academy: every video is a credited YouTube link");
        string academyCredits = Godot.FileAccess.GetFileAsString("res://CREDITS.md");
        foreach (var video in Academy.All.SelectMany(t => t.Videos))
            Check(academyCredits.Contains(video.Url, StringComparison.Ordinal)
                && academyCredits.Contains(video.Author, StringComparison.OrdinalIgnoreCase),
                $"academy video appears with author and URL in shipped credits: {video.Url}");
        foreach (string code in new[] { "OVERFLICK", "UNDERFLICK", "AIM_TREMOR", "JITTER", "TRACK_BEHIND", "MICRO_CONFIRM", "XHAIR_LOW", "RUN_GUN", "SPRAY_VERT", "SLOW_REACT", "TARGET_ORDER" })
            Check(Academy.For(Finding(code, Skill.Flicking))?.Diagnoses.Contains(code) == true, "academy answers the finding " + code);

        Check(Academy.Find("scenarios") != null && Academy.Find("hands") != null && Academy.Find("warmup") != null
            && Academy.Find("mental") != null, "academy includes scenario selection, hands, warm-up and mental preparation");
        Check(Academy.Find("hands")!.PreparationGuideId == "hands" && Academy.Find("mental")!.PreparationGuideId == "mind"
            && Academy.Find("warmup")!.PreparationGuideId == "full", "academy lessons open their matching guided preparation");
        Check(new UI.AcademyScreen("PLACEMENT").SelectedId == "placement",
            "academy: direct lesson ids remain case-insensitive");
        Check(Academy.Find("tension")!.StepsEn.Any(s => s.Contains("Palm", StringComparison.Ordinal)
                && s.Contains("Claw", StringComparison.Ordinal) && s.Contains("Fingertip", StringComparison.Ordinal)),
            "grip lesson explains palm, claw and fingertip without declaring a universal winner");
        Check(Academy.All.SelectMany(t => t.Research).All(r => r.Url.StartsWith("https://", StringComparison.Ordinal)
                && r.Title.Length > 0 && r.Author.Length > 0 && r.Language is "en" or "es"),
            "academy research references have an author, title, language and HTTPS URL");
        foreach (var source in Academy.All.SelectMany(t => t.Research))
            Check(academyCredits.Contains(source.Url, StringComparison.Ordinal)
                && academyCredits.Contains(source.Author, StringComparison.OrdinalIgnoreCase),
                $"academy research appears with author and URL in shipped credits: {source.Url}");
        Check(PreparationGuide.All.Select(p => p.Id).Distinct().Count() == 3
            && PreparationGuide.All.All(p => p.Steps.All(s => s.Seconds > 0 && s.TitleEn.Length > 0 && s.TitleEs.Length > 0
                && s.DetailEn.Length > 0 && s.DetailEs.Length > 0 && s.SourceUrl.StartsWith("https://", StringComparison.Ordinal))),
            "preparation: hands, mind and full guides have unique IDs and complete credited bilingual steps");
        Check(PreparationGuide.Get("hands").TotalSeconds == 180 && PreparationGuide.Get("mind").TotalSeconds == 120
            && PreparationGuide.Get("full").TotalSeconds == 300, "preparation: hands 3 min, mind 2 min, full 5 min");
        var prep = new PreparationSession(PreparationGuide.Get("hands"));
        Check(prep.Index == 0 && prep.Paused && prep.Remaining == 15, "preparation starts paused with the first posture step ready");
        prep.TogglePause(); prep.Advance(15);
        Check(prep.Index == 1 && prep.Remaining == 15, "preparation advances exactly to shoulder mobility");
        prep.TogglePause(); prep.Advance(30);
        Check(prep.Index == 1 && prep.Remaining == 15, "preparation pause freezes the active step");
        prep.Next();
        Check(prep.Index == 2 && prep.Remaining == 20 && !prep.Paused, "preparation next skips only the current step");
        prep.Advance(1000);
        Check(prep.Done && prep.Remaining == 0, "preparation finishes at zero without negative time");
        prep.Reset();
        Check(prep.Index == 0 && prep.Paused && prep.Remaining == 15 && !prep.Done, "preparation restart restores the initial paused state");
        foreach (var source in PreparationGuide.All.SelectMany(p => p.Steps).Select(s => s.SourceUrl).Distinct())
            Check(academyCredits.Contains(source, StringComparison.Ordinal), "preparation source is included in shipped credits: " + source);

        foreach (var (id, minutes) in new[] { ("flick-focus-10", 10f), ("flick-to-duel-20", 20f), ("complete-aim-30", 30f) })
        {
            var routine = RoutineLibrary.Find(id);
            Check(routine != null && routine.Playable && routine.Minutes == minutes && routine.Steps.First().Drill == routine.Steps.Last().Drill
                && routine.Steps.All(s => s.HowEn.Length > 0 && s.HowEs.Length > 0 && s.WhyEn.Length > 0 && s.WhyEs.Length > 0),
                $"editorial routine {id}: {minutes} minutes, playable steps and matched baseline/validation");
            Check(routine != null && routine.CreditEn.Contains("editorial", StringComparison.OrdinalIgnoreCase)
                && routine.CreditEs.Contains("editorial", StringComparison.OrdinalIgnoreCase),
                $"editorial routine {id}: no universal-best or scientifically optimal claim");
        }

        var editorial20 = RoutineLibrary.Find("flick-to-duel-20")!;
        Check(editorial20.DescriptionEn.Contains("stop-shoot", StringComparison.Ordinal) && !editorial20.DescriptionEn.Contains("peek duels", StringComparison.Ordinal)
            && !editorial20.DescriptionEs.Contains("peek duels", StringComparison.Ordinal), "20-minute routine description names only included transfer activities");

        var warmup = new CaValAim.Warmup.WarmupScreen();
        warmup.OpenSources();
        Check(Main.I.GetChildren().OfType<UI.AcademyScreen>().LastOrDefault()?.BackAction == Main.I.ShowLockIn,
            "Lock-In sources return to Lock-In instead of the main menu");
        Action expectedBack = () => { };
        var academyLesson = new UI.AcademyScreen("hands", expectedBack);
        academyLesson.OpenPreparation("hands");
        var preparation = Main.I.GetChildren().OfType<UI.PreparationScreen>().LastOrDefault();
        Check(preparation != null, "Academy opens its matching preparation screen");
        preparation!.BackAction!.Invoke();
        Check(Main.I.GetChildren().OfType<UI.AcademyScreen>().LastOrDefault()?.BackAction == expectedBack,
            "Academy preparation preserves the original coach/practice return action");

        // Static drill rows must sleep after their entrance and wake for real interactions.
        var sleepingRow = new UI.MDrillRow { Delay = 0 };
        Main.I.AddChild(sleepingRow);
        sleepingRow._Process(1);
        Check(!sleepingRow.IsProcessing(), "performance: drill row sleeps after entrance");
        sleepingRow.EmitSignal(BaseButton.SignalName.MouseEntered);
        Check(sleepingRow.IsProcessing(), "performance: drill row wakes on hover");
        sleepingRow.QueueFree();
        var statefulLink = new UI.MUpdateLink();
        Main.I.AddChild(statefulLink);
        statefulLink._Process(1);
        Check(statefulLink.IsProcessing(), "performance: stateful links keep processing");
        statefulLink.QueueFree();

        Check(!World.GltfStrip.IsFoliageMaterial("Concrete_M3_StreetSidewalksDark_MI"),
            "maps: street materials are not foliage");
        Check(!World.GltfStrip.IsFoliageMaterial("TreeBark_M1_Striation_MI")
            && !World.GltfStrip.IsFoliageMaterial("Rock_M1_BasaltGrassD_BlendB_MI")
            && !World.GltfStrip.IsFoliageMaterial("Concrete_M7_GrassMossBlend_MI")
            && !World.GltfStrip.IsFoliageMaterial("Jam_M0_GravelGrass_MI")
            && !World.GltfStrip.IsFoliageMaterial("Brick_M13_ArcSmallTilesGrass_MI")
            && !World.GltfStrip.IsFoliageMaterial("Brick_M6_HerringBoneGrass_MI")
            && !World.GltfStrip.IsFoliageMaterial("Plaster_M6_TempleWall_OrangeBlendMoss_Dark_MI")
            && !World.GltfStrip.IsFoliageMaterial("Roof_M0_TraditionalTileToMoss_MI_V5_MRA1")
            && !World.GltfStrip.IsFoliageMaterial("Door_1_M0_VillageDoubleAFrame_MI")
            && !World.GltfStrip.IsFoliageMaterial("Grass_M0_DirtblendDarkPitt_MI")
            && !World.GltfStrip.IsFoliageMaterial("Moss_M0_MossToRock_MI")
            && !World.GltfStrip.IsFoliageMaterial("Tree_1_M0_VistaTreeTrunkA_MI")
            && !World.GltfStrip.IsFoliageMaterial("Signs_1_M0_PlantsLabA_MI"),
            "maps: trunks and structural moss blends are not foliage");
        Check(World.GltfStrip.IsFoliageMaterial("Grass_M0_Cards_MI")
            && World.GltfStrip.IsFoliageMaterial("Tree_3_M1_Conifer_MI")
            && World.GltfStrip.IsFoliageMaterial("Foliage_9_M0_Ivy_MI")
            && World.GltfStrip.IsFoliageMaterial("RangeGrass_4_Small_MI")
            && World.GltfStrip.IsFoliageMaterial("RangeFoliage_1_M0_VegetationLeaves_MI")
            && World.GltfStrip.IsFoliageMaterial("MI_Infinity_GlowingLeaves")
            && World.GltfStrip.IsFoliageMaterial("LotusProps_0_M0_LotusFlowerDecorLargeA_MI")
            && World.GltfStrip.IsFoliageMaterial("Vegetation_0_M0_TreePalmA_MI")
            && World.GltfStrip.IsFoliageMaterial("Garden_0_M0_PlantPotted_MI")
            && World.GltfStrip.IsFoliageMaterial("Sack_0_M0_TeaLeaves_MI")
            && World.GltfStrip.IsFoliageMaterial("VinesTech_0_M0_CablesLeafs_MI"),
            "maps: leaves, grass and ivy keep their foliage material");
        void RealFloor(Maps.MapSpot spot, Vector3 point, float expected, float step = 1.0f)
        {
            if (World.MapAssets.Find(spot.RealMapFolder + "/collision.json") == null) return;
            float ground = Collision.Ground(point, spot.Solid, step);
            Check(float.IsFinite(ground) && Mathf.Abs(ground - expected) < 0.35f,
                $"maps: {spot.Key} keeps visible floor at {point} (ground {ground:0.00}, expected {expected:0.00})");
        }
        RealFloor(Maps.MapSpots.Abyss, new Vector3(-25.25f, 0, 66.08f), 0f);
        RealFloor(Maps.MapSpots.Abyss, new Vector3(-8.75f, -1, 66.08f), -1f);
        RealFloor(Maps.MapSpots.Split, new Vector3(-7.75f, 4, 66.25f), 4f);
        RealFloor(Maps.MapSpots.Split, new Vector3(9.75f, 8, 66.25f), 7.95f);
        RealFloor(Maps.MapSpots.Ascent, new Vector3(52.279f, -.8f, 37.217f), -.8f, .05f);
        RealFloor(Maps.MapSpots.Ascent, new Vector3(22.894f, -1.8f, 57.716f), -1.8f, .05f);
        RealFloor(Maps.MapSpots.Fracture, Maps.MapSpots.Fracture.StartFeet, .05f);
        RealFloor(Maps.MapSpots.Fracture, new Vector3(-21.7f, .9f, -4.2f), .9f);
        RealFloor(Maps.MapSpots.Lotus, new Vector3(-18.9f, 0, 1.05f), 0f);
        if (World.MapAssets.Find(Maps.MapSpots.Lotus.RealMapFolder + "/collision.json") != null)
            Check(Collision.Blocked(new Vector3(9.783f, 3.027f, 5.864f), new Vector3(10.483f, 3.027f, 5.864f), Maps.MapSpots.Lotus.Solid),
                "maps: lotus visible plaster wall remains solid");
        if (World.MapAssets.Find(Maps.MapSpots.Corrode.RealMapFolder + "/collision.json") != null)
            Check(Collision.Blocked(new Vector3(62.318f, .302f, 40.995f), new Vector3(62.318f, .302f, 40.295f), Maps.MapSpots.Corrode.Solid),
                "maps: corrode visible DoubleAFrame door frame remains solid");
        if (World.MapAssets.Find("maps/abyss/collision.json") != null)
            Check(Collision.Ground(new Vector3(42.25f, 2.15f, 13), Maps.MapSpots.Abyss.Solid) < 2.0f,
                "maps: abyss tree canopy does not lift the player to 2.50 m");
        Check(Maps.MapSpots.Fracture.Enemies.Single(e => e.Name == "A Link").Feet.DistanceTo(new Vector3(-21.7f, 0.9f, -4.2f)) < 0.01f,
            "maps: fracture A Link uses reachable visible floor instead of an isolated platform");
        Check(Maps.MapSpots.Fracture.StartFeet.DistanceTo(new Vector3(3.75f, 0.05f, 18.25f)) < 0.01f,
            "maps: fracture starts on open floor instead of the crate top");
        Check(Maps.MapSpots.Lotus.Enemies.Single(e => e.Name == "A Stairs").Feet.DistanceTo(new Vector3(-18.9f, 0, 1.05f)) < 0.01f,
            "maps: lotus A Stairs uses reachable gravel floor");
        var unsafeAuditMap = new Maps.MapSpot
        {
            Key = "spawn-audit-selftest", Map = "Test", Name = "Unsafe start", Drill = "", StartFeet = new Vector3(100, 50, 100),
            Choke = Vector3.Zero, Palette = Maps.MapSpots.Ascent.Palette,
            Boxes = new[] { new Maps.BoxDef(new Vector3(-2, -.3f, -2), new Vector3(2, 0, 2), Maps.Surf.Floor) },
            Enemies = Array.Empty<Maps.EnemySpot>(), Flashes = Array.Empty<Maps.FlashSpot>(),
        };
        string unsafeAuditFile = ProjectSettings.GlobalizePath("res://../.tmp-selftest/spawn-audit-exit.json");
        int unsafeAuditCode = Maps.SpawnAudit.Run(unsafeAuditFile, null, new[] { unsafeAuditMap });
        Check(unsafeAuditCode != 0, "maps: spawn audit returns failure for an unsafe start");

        var exposure = new Modes.AngleExposureTracker();
        exposure.Add(0, 0.1f);
        exposure.Add(1, 0.1f);
        exposure.Add(2, 0.1f);
        exposure.Add(2, 0.1f);
        exposure.Add(1, 0.1f);
        Check(exposure.MaxSimultaneous == 2 && Mathf.Abs(exposure.Seconds - 0.4f) < 0.001f
            && Mathf.Abs(exposure.OverlapSeconds - 0.2f) < 0.001f,
            "mechanics: angle exposure separates single-angle time from overlapping threats");
        Check(Modes.ModeRegistry.Find("angleclear")?.Invoke().Key == "angleclear",
            "mechanics: angle clearing drill resolves from the mechanics library");
        var mechanics = new UI.MechanicsScreen();
        Check(mechanics.SyllabusLength >= 5 && UI.MechanicsScreen.LessonIds.Contains("stop")
            && UI.MechanicsScreen.LessonIds.Contains("peek") && UI.MechanicsScreen.LessonIds.Contains("placement"),
            "mechanics: dedicated section covers stopping, peeking and angle clearing");
        Main.I.ShowMechanics();
        Check(Main.I.GetChildren().OfType<UI.MechanicsScreen>().Any(), "mechanics: main menu opens the mechanics section");

        var angleRun = new RunTelemetry { Mode = "angleclear", Tier = 1, Sens = .35f, Dpi = 800, Weapon = "Vandal", Duration = 3 };
        for (int i = 0; i < 180; i++)
            angleRun.Frames.Add(new FrameSample
            {
                T = i / 60f, FocusId = i < 60 ? 7 : i < 120 ? 8 : 0, FocusYaw = 5, FocusPitch = 1, FocusRadius = .5f,
                Flags = (byte)FrameFlags.Alive,
            });
        angleRun.Events.Add(new TelemetryEvent(.1f, "bot_seen", 5.1f, 1));
        angleRun.Events.Add(new TelemetryEvent(1.1f, "bot_seen", 5.1f, 1));
        angleRun.Shots.Add(new ShotSample { T = .5f, Zone = 0, FocusId = 7, FocusRadius = .5f, Speed = 3 });
        angleRun.Shots.Add(new ShotSample { T = 1.5f, Zone = 0, FocusId = 8, FocusRadius = .5f, Speed = 3 });
        var angleMetrics = RunAnalysis.Run(angleRun);
        Check(angleMetrics.GetValueOrDefault("flick.n") == 2 && angleMetrics.GetValueOrDefault("move.shots") == 2
            && angleMetrics.GetValueOrDefault("move.moving") == 2,
            "mechanics: coach measures bot engagements and movement shots");
        var anglePlays = PlayByPlay.Analyze(angleRun);
        Check(anglePlays.Kind == "engagements" && anglePlays.Plays.Count == 2,
            "mechanics: play-by-play keeps one engagement per defender");
        Check(RunSummary.NoData("angleclear") == RunSummary.NoData("siteclear"),
            "mechanics: empty-run guidance asks for real duels");
        string previousLanguage = Loc.Language;
        Loc.SetLanguage("es");
        var localizedAngle = Modes.ModeRegistry.Find("angleclear")!.Invoke();
        Check(Loc.T(localizedAngle.Name) == "Limpieza de ángulos"
            && Loc.T(localizedAngle.Description).StartsWith("Limpia un sitio real", StringComparison.Ordinal),
            "mechanics: drill name and description are localized");
        Loc.SetLanguage(previousLanguage);

        var aiReview = new RunReview
        {
            Metrics = new Dictionary<string, float>
            {
                ["move.moving_shot_pct"] = 46, ["move.early_shot_pct"] = 31, ["head.first_hit_pct"] = 19,
            },
        };
        aiReview.Issues.Add(new Diagnosis("RUN_GUN", Skill.Movement, Severity.Major, "Moving shots", "46% moving shots", "",
            new[] { "Stop before firing." }, new[] { "counterstrafe" }, 40));
        string AiJson(string instruction, string drill = "counterstrafe", string evidence = "move.moving_shot_pct: 46%") =>
            JsonSerializer.Serialize(new
            {
                summary = "46% of shots were moving and 31% were early.",
                evidence = new[] { evidence },
                tasks = new[] { new { drill, minutes = 5, reason = "Train a complete stop.", instructions = new[] { instruction, "Fire only after stopping." } } },
            });
        Check(NimCoach.TryParse(AiJson("Release A/D and wait for the stop."), aiReview, out var validAi, out _)
            && validAi?.Tasks.Length == 1 && validAi.Tasks[0].Minutes == 5,
            "ai coach: accepts structured analysis with safe drills and measured evidence");
        Check(!NimCoach.TryParse(AiJson("Medición: Mantener moving_shot_pct por encima del 48% en la próxima sesión."), aiReview, out _, out _),
            "ai coach: rejects advice that increases the measured moving-shot problem");
        Check(!NimCoach.TryParse(AiJson("Release.", "unknown_drill"), aiReview, out _, out _)
            && !NimCoach.TryParse(AiJson("Release.", "flick"), aiReview, out _, out _),
            "ai coach: rejects unknown drills and drills not allowed by the local diagnosis");
        Check(!NimCoach.TryParse(AiJson("Release.", evidence: "flick.n_over: 999%"), aiReview, out _, out _)
            && !NimCoach.TryParse("not-json", aiReview, out _, out _),
            "ai coach: rejects invented evidence and malformed responses");
        Check(!NimCoach.TryParse(AiJson("Release.", evidence: "move.moving_shot_pct: 0%"), aiReview, out _, out _)
            && !NimCoach.TryParse(AiJson("Release.", evidence: "The metric move.moving_shot_pct: 46% looks high"), aiReview, out _, out _),
            "ai coach: rejects evidence with a fabricated value or prose around a measured value");
        aiReview.Metrics["zz.not_sent"] = 999;
        Check(!NimCoach.TryParse(AiJson("Release.", evidence: "zz.not_sent: 999"), aiReview, out _, out _),
            "ai coach: rejects evidence omitted from the request metrics");
        aiReview.Metrics.Remove("zz.not_sent");
        var fourTaskReview = new RunReview
        {
            Metrics = new Dictionary<string, float> { ["move.moving_shot_pct"] = 46 },
            PrescribedDrills = new[] { "counterstrafe", "flick", "gridshot", "tracking" },
        };
        fourTaskReview.Issues.Add(new Diagnosis("RUN_GUN", Skill.Movement, Severity.Major, "Moving shots", "46% moving shots", "",
            new[] { "Stop before firing." }, fourTaskReview.PrescribedDrills, 40));
        string fourTaskJson = JsonSerializer.Serialize(new
        {
            summary = "You are firing while moving, so stop before each shot.",
            evidence = new[] { "move.moving_shot_pct: 46%" },
            tasks = fourTaskReview.PrescribedDrills.Select(drill => new
            {
                drill, minutes = 3, reason = "Train a complete stop.", instructions = new[] { "Release before firing." },
            }).ToArray(),
        });
        Check(!NimCoach.TryParse(fourTaskJson, fourTaskReview, out _, out _),
            "ai coach: rejects more than three practice tasks");
        var aiTelemetry = new RunTelemetry { Mode = "counterstrafe", Tier = 1, Duration = 12, Sens = .35f, Dpi = 800, Weapon = "Vandal" };
        aiTelemetry.Frames.Add(new FrameSample { T = .1f, Yaw = 12, FocusId = 99 });
        string aiRequest = JsonSerializer.Serialize(NimCoach.BuildRequest(aiTelemetry, aiReview));
        Check(aiRequest.Contains(NimCoach.Model, StringComparison.Ordinal) && aiRequest.Contains("json_schema", StringComparison.Ordinal)
            && aiRequest.Contains("enable_thinking\":true", StringComparison.Ordinal) && aiRequest.Contains("stream\":false", StringComparison.Ordinal)
            && !aiRequest.Contains("frames", StringComparison.OrdinalIgnoreCase) && !aiRequest.Contains("account", StringComparison.OrdinalIgnoreCase),
            "ai coach: requests Bolt structured output without raw frames or account data");
        Check(!new AppSettings().AiCoachEnabled && !NimCoach.ShouldAnalyze(new AppSettings()),
            "ai coach: cloud analysis is opt-in and disabled by default");
        var protectedSettings = new AppSettings();
        bool stored = NimCoach.StoreApiKey(protectedSettings, "nvapi-TEST-ONLY");
        string protectedJson = JsonSerializer.Serialize(protectedSettings, new JsonSerializerOptions { IncludeFields = true });
        Check(stored && NimCoach.ApiKeyFor(protectedSettings) == "nvapi-TEST-ONLY"
            && protectedJson.Contains("AiApiKeyProtected", StringComparison.Ordinal)
            && !protectedJson.Contains("TEST-ONLY", StringComparison.Ordinal)
            && NimCoach.ShouldAnalyze(protectedSettings),
            "ai coach: a user-entered key is encrypted and enables normal analysis");
        Check(!NimCoach.StoreApiKey(protectedSettings, "  ") && NimCoach.ApiKeyFor(protectedSettings) == "nvapi-TEST-ONLY"
            && NimCoach.ShouldAnalyze(protectedSettings),
            "ai coach: saving an empty field does not clear a stored key");
        NimCoach.ClearApiKey(protectedSettings);
        Check(!NimCoach.ShouldAnalyze(protectedSettings) && string.IsNullOrEmpty(protectedSettings.AiApiKeyProtected),
            "ai coach: clearing the stored key disables analysis");
        var cleanAiReview = new RunReview { Metrics = new Dictionary<string, float> { ["shot.n"] = 40, ["shot.hits"] = 34 } };
        string cleanAiJson = JsonSerializer.Serialize(new
        {
            summary = "34 hits in 40 shots shows reliable first-shot control.",
            evidence = new[] { "shot.hits: 34" }, tasks = Array.Empty<object>(),
        });
        Check(NimCoach.TryParse(cleanAiJson, cleanAiReview, out var cleanAi, out _)
            && cleanAi?.Tasks.Length == 0,
            "ai coach: a clean run gets evidence and no corrective routine");
        string genericAiJson = JsonSerializer.Serialize(new
        {
            summary = "flick: Head Flicks", evidence = new[] { "run.secs: 8" },
            tasks = new[] { new { drill = "flick", minutes = 10, reason = "run.recoil: 1", instructions = new[] { "Flick, click, repeat" } } },
        });
        Check(!NimCoach.TryParse(genericAiJson, cleanAiReview, out _, out _),
            "ai coach: rejects generic labels and context-only evidence");
        string metricOnlyAiJson = JsonSerializer.Serialize(new
        {
            summary = "move.moving_shot_pct: 46, move.early_shot_pct: 31",
            evidence = new[] { "move.moving_shot_pct: 46" },
            tasks = new[] { new { drill = "counterstrafe", minutes = 12, reason = "Reduce moving shots", instructions = new[] { "Stop completely before firing.", "Release A/D and wait for the stop." } } },
        });
        Check(!NimCoach.TryParse(metricOnlyAiJson, aiReview, out _, out _),
            "ai coach: rejects a metric-only summary without a diagnosis");
        string singleInstructionAiJson = JsonSerializer.Serialize(new
        {
            summary = "Your moving shots need a deliberate stop before firing.",
            evidence = new[] { "move.moving_shot_pct: 46" },
            tasks = new[] { new { drill = "counterstrafe", minutes = 8, reason = "Brake before the target.", instructions = new[] { "Brake deliberately before the target and click only after the stop." } } },
        });
        Check(NimCoach.TryParse(singleInstructionAiJson, aiReview, out _, out _),
            "ai coach: accepts one complete instruction without weakening semantic checks");
        foreach (string code in new[] { "JITTER", "TRACK_BEHIND", "TRACK_OVERRUN" })
        {
            var trackingReview = new RunReview();
            trackingReview.Issues.Add(new Diagnosis(code, Skill.Tracking, Severity.Major, "Tracking", "Measured", "",
                Array.Empty<string>(), new[] { "tracking" }, 30));
            Check(NimCoach.BadDirection(trackingReview, "Reduce time on target")
                && NimCoach.BadDirection(trackingReview, "Use less time on target")
                && NimCoach.BadDirection(trackingReview, "Reduce el tiempo en blanco")
                && NimCoach.BadDirection(trackingReview, "Mantén menos tiempo en blanco")
                && !NimCoach.BadDirection(trackingReview, "Increase time on target")
                && !NimCoach.BadDirection(trackingReview, "Aumenta tu tiempo en blanco"),
                $"ai coach directions: {code} never recommends less target contact in English or Spanish");
        }
        var overReview = new RunReview();
        overReview.Issues.Add(new Diagnosis("OVERFLICK", Skill.Flicking, Severity.Major, "Overshoot", "Measured", "",
            Array.Empty<string>(), new[] { "flick" }, 30));
        Check(NimCoach.BadDirection(overReview, "Increase overshoot") && NimCoach.BadDirection(overReview, "Aumentar sobrepasos")
            && !NimCoach.BadDirection(overReview, "Reduce overshoot and improve braking"),
            "ai coach directions: overshoot advice must reduce rather than increase the measured fault");
        var underReview = new RunReview();
        underReview.Issues.Add(new Diagnosis("UNDERFLICK", Skill.Flicking, Severity.Major, "Undershoot", "Measured", "",
            Array.Empty<string>(), new[] { "flick" }, 30));
        Check(NimCoach.BadDirection(underReview, "Increase undershoot") && NimCoach.BadDirection(underReview, "Stop shorter")
            && NimCoach.BadDirection(underReview, "Haz movimientos más cortos") && !NimCoach.BadDirection(underReview, "Complete the first motion"),
            "ai coach directions: undershoot advice must complete rather than shorten the first motion");

        var aiProfile = UI.CoachFake.Profile("full", .21f, 800);
        string ProfileAiJson(string[] drills, string evidence = "sens.recommended: 0.19", string direction = "lower",
            float sens = .19f, int minutes = 8) => JsonSerializer.Serialize(new
            {
                summary = "Your flicks overshoot and braking needs work; use measured repetitions to improve control.",
                evidence = new[] { evidence },
                tasks = drills.Select(drill => new
                {
                    drill, minutes, reason = "Improve braking with measured repetitions.",
                    instructions = new[] { "Brake early and confirm the target before clicking." },
                }).ToArray(),
                sensitivity = new { direction, sens, reason = "The measured local candidate supports this recommendation." },
            });
        Check(NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }), aiProfile, out var validProfileAi, out _)
            && validProfileAi?.Tasks.Length == 1 && validProfileAi.Sensitivity.Direction == "lower"
            && NimProfileCoach.PlaylistRuns(validProfileAi).Single() is { Key: "flick", Minutes: 8 } run
            && run.Recoil == (CoachPlan.RecoilFor("flick").Advice == RecoilAdvice.On),
            "ai profile: accepts measured analysis and preserves exact task minutes for its playlist");
        Check(!NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, evidence: "sens.recommended: 0.01"), aiProfile, out _, out _)
            && !NimProfileCoach.TryParse(ProfileAiJson(new[] { "unknown_drill" }), aiProfile, out _, out _),
            "ai profile: rejects fabricated evidence and drills outside the local plan");
        Check(!NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, sens: .17f), aiProfile, out _, out _)
            && !NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, sens: .25f), aiProfile, out _, out _)
            && !NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, direction: "higher"), aiProfile, out _, out _),
            "ai profile: rejects sensitivity outside the ±18% guardrails and incoherent directions");
        Check(NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, sens: .185f), aiProfile, out var aiCandidate, out _)
            && aiCandidate!.Sensitivity.Direction == "lower" && MathF.Abs(aiCandidate.Sensitivity.Sens - .185f) < .0001f,
            "ai profile: accepts an AI sensitivity candidate inside the measured guardrails");
        Check(!NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick", "peek", "tracking", "counterstrafe", "gridshot" }),
                aiProfile, out _, out _)
            && !NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick", "peek", "tracking", "counterstrafe" }, minutes: 15),
                aiProfile, out _, out _),
            "ai profile: rejects more than four tasks and playlists over 45 minutes");
        string profileRequest = JsonSerializer.Serialize(NimProfileCoach.BuildRequest(aiProfile));
        Check(profileRequest.Contains(NimCoach.Model, StringComparison.Ordinal) && profileRequest.Contains("sens.recommended", StringComparison.Ordinal)
            && profileRequest.Contains("sensitivity", StringComparison.Ordinal) && profileRequest.Contains("json_schema", StringComparison.Ordinal)
            && !profileRequest.Contains("frames", StringComparison.OrdinalIgnoreCase) && !profileRequest.Contains("account", StringComparison.OrdinalIgnoreCase),
            "ai profile: request includes the complete aggregate and sensitivity schema without raw or account data");
        var keepSensProfile = UI.CoachFake.Profile("partial", .35f, 800);
        keepSensProfile.SensLab = new SensLabData { CurrentSens = .35f, Dpi = 800 };
        Check(NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, evidence: "skill.flicking.tier: 1.62", direction: "keep", sens: .35f),
                keepSensProfile, out _, out _)
            && !NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, evidence: "skill.flicking.tier: 1.62", sens: .19f),
                keepSensProfile, out _, out _),
            "ai profile: keeps current sensitivity without a local candidate and rejects an invented one");
        var strongKeepProfile = UI.CoachFake.Profile("partial", .35f, 800);
        strongKeepProfile.SensLab = new SensLabData { CurrentSens = .35f, Dpi = 800 };
        strongKeepProfile.Metrics = new Dictionary<string, float> { ["flick.bias_r"] = .8f, ["flick.n_still"] = 120f };
        var weakKeepProfile = UI.CoachFake.Profile("partial", .35f, 800);
        weakKeepProfile.SensLab = new SensLabData { CurrentSens = .35f, Dpi = 800 };
        Check(NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, evidence: "flick.bias_r: 0.8", direction: "lower", sens: .30f),
                strongKeepProfile, out _, out _)
            && !NimProfileCoach.TryParse(ProfileAiJson(new[] { "flick" }, evidence: "skill.flicking.tier: 1.62", direction: "lower", sens: .30f),
                weakKeepProfile, out _, out _),
            "ai profile: proposes its own candidate only with strong measured landing evidence");

        var studioDrills = TaskIntent.AllowedDrills();
        var localEs = TaskIntent.ParseLocal("10 min de flicks y 5 min de counterstrafe", studioDrills);
        Check(localEs.Count == 2 && localEs[0].Drill == "flick" && localEs[0].Minutes == 10f
            && localEs[1].Drill == "counterstrafe" && localEs[1].Minutes == 5f,
            "task studio: local parser reads Spanish minutes before each drill");
        var localEn = TaskIntent.ParseLocal("8 min tracking then 6 min of spray", studioDrills);
        Check(localEn.Count == 2 && localEn[0].Drill == "tracking" && localEn[0].Minutes == 8f && !localEn[0].Recoil
            && localEn[1].Drill == "spray_vandal" && localEn[1].Minutes == 6f && localEn[1].Recoil,
            "task studio: local parser reads English requests and the coach's per-drill recoil defaults");
        var localSens = TaskIntent.ParseLocal("flicks con sens x1.2 y spray sin recoil", studioDrills);
        Check(localSens.Count == 2 && Math.Abs(localSens[0].Sens - 1.2f) < 0.001f && !localSens[1].Recoil,
            "task studio: local parser picks up a sensitivity multiplier and a no-recoil request");
        Check(TaskIntent.ParseLocal("", studioDrills).Count == 0
            && TaskIntent.ParseLocal("quiero mejorar en general", studioDrills).Count == 0,
            "task studio: local parser stays quiet when nothing recognizable was asked");
        string studioAiJson = JsonSerializer.Serialize(new
        {
            tasks = new[]
            {
                new { drill = "flick", minutes = 10f, sens = 1.2f, recoil = false, note = "Brake before clicking." },
                new { drill = "counterstrafe", minutes = 5f, sens = 1f, recoil = true, note = "Stop, then shoot." },
            },
        });
        Check(TaskIntent.TryParseAiTasks(studioAiJson, studioDrills, out var studioAi, out _)
            && studioAi.Count == 2 && studioAi[0].Drill == "flick" && studioAi[0].Minutes == 10f
            && Math.Abs(studioAi[0].Sens - 1.2f) < 0.001f && !studioAi[0].Recoil
            && studioAi[1].Drill == "counterstrafe" && studioAi[1].Recoil,
            "task studio: a well-formed AI plan parses with its values preserved");
        string studioBadDrill = JsonSerializer.Serialize(new
        {
            tasks = new[] { new { drill = "aimbot_simulator", minutes = 10f, sens = 1f, recoil = true, note = "" } },
        });
        string studioBadMinutes = JsonSerializer.Serialize(new
        {
            tasks = new[] { new { drill = "flick", minutes = 90f, sens = 1f, recoil = true, note = "" } },
        });
        string studioExtraField = "{\"tasks\":[{\"drill\":\"flick\",\"minutes\":10,\"sens\":1,\"recoil\":true,\"note\":\"\",\"cheat\":1}]}";
        Check(!TaskIntent.TryParseAiTasks(studioBadDrill, studioDrills, out _, out _)
            && !TaskIntent.TryParseAiTasks(studioBadMinutes, studioDrills, out _, out _)
            && !TaskIntent.TryParseAiTasks(studioExtraField, studioDrills, out _, out _),
            "task studio: AI plans with unknown drills, absurd minutes or extra fields are rejected");
        string studioRequest = JsonSerializer.Serialize(TaskIntent.BuildAiRequest("10 min de flicks frenando", studioDrills));
        Check(studioRequest.Contains(NimCoach.Model, StringComparison.Ordinal)
            && studioRequest.Contains("json_schema", StringComparison.Ordinal)
            && studioRequest.Contains("flicks frenando", StringComparison.Ordinal)
            && !studioRequest.Contains("FrameSample", StringComparison.Ordinal)
            && !studioRequest.Contains("FocusId", StringComparison.Ordinal),
            "task studio: the AI request carries the player's words and the schema, without raw frames");

        var reactionRun = new RunTelemetry { Mode = "reaction", Duration = 1 };
        reactionRun.Events.Add(new TelemetryEvent(0.8f, "reaction", 420));
        reactionRun.Shots.Add(new ShotSample { T = 0.8f, Accurate = false, Speed = 2 });
        var observations = CoachObservations.Build(reactionRun);
        Check(observations.Count == 2 && observations.Any(o => o.Code == "reaction_ms" && o.Value == 420) &&
            observations.Any(o => o.Code == "inaccurate_shot"), "independent observations preserve concurrent findings");
        var archive = CoachArchive.From(reactionRun, new RunReview { Observations = observations,
            PrescribedDrills = new[] { prescription! } }, null);
        var jsonOptions = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
        var restored = System.Text.Json.JsonSerializer.Deserialize<CoachArchive>(
            System.Text.Json.JsonSerializer.Serialize(archive, jsonOptions), jsonOptions);
        Check(restored?.Review.Observations.Count == 2 && restored.Review.PrescribedDrills[0] == prescription,
            "coach observations and generated prescriptions survive JSON round trip");
        var normalView = new PlayerView();
        var targetAngle = new Vector2(8, 5);
        var beforeScreen = PlayerView.ScreenOffset(targetAngle, 10);
        normalView.Look(new Vector2(30, -20), 1, 1);
        var afterScreen = PlayerView.ScreenOffset(targetAngle - new Vector2(normalView.ViewYaw, normalView.ViewPitch), 10);
        Check(beforeScreen.X > 0 && beforeScreen.Y < 0 && afterScreen.Length() < beforeScreen.Length(),
            "reaction aiming uses normal mouse directions: moving up/right approaches an upper-right target");
        normalView.Look(new Vector2(-30, 20), 1, 1);
        Check(normalView.ViewYaw == 0 && normalView.ViewPitch == 0,
            "reaction projection does not alter raw mouse sensitivity or direction");
        var reactionGames = Modes.ReactionGameMode.Factories().Select(f => (Modes.ReactionGameMode)f()).ToArray();
        Check(reactionGames.Length == 50 && reactionGames.Select(g => g.Key).Distinct().Count() == 50 &&
            reactionGames.Count(g => !g.NeedsAim) == 35 && reactionGames.All(g => Modes.ModeRegistry.Find(g.Key)?.Invoke().Key == g.Key),
            "50 reaction games resolve, 35 without aiming and 15 with aiming");
        Check(Modes.ReactionGameMode.ShouldGo(Modes.ReactionGameKind.Memory, 3, 3, false, 0) &&
            !Modes.ReactionGameMode.ShouldGo(Modes.ReactionGameKind.Memory, 2, 3, false, 0) &&
            Modes.ReactionGameMode.ShouldGo(Modes.ReactionGameKind.Rules, 2, 1, false, 0) &&
            !Modes.ReactionGameMode.ShouldGo(Modes.ReactionGameKind.Rules, 2, 1, false, 1) &&
            !Modes.ReactionGameMode.ShouldGo(Modes.ReactionGameKind.Parity, 3, 1, true, 0),
            "memory, parity and rule-switch decisions follow their instructions");
        Check(Math.Abs(85 + Modes.ReactionGameMode.ReachablePitchOffset(85, 20) - 65) < 0.001f &&
            Math.Abs(-85 + Modes.ReactionGameMode.ReachablePitchOffset(-85, -20) + 65) < 0.001f,
            "reaction aim targets stay reachable at both pitch limits");
        var gameRun = new RunTelemetry { Mode = "reactgame:rules-3", Duration = 4 };
        gameRun.Events.Add(new TelemetryEvent(1, "reaction_game", 450));
        gameRun.Events.Add(new TelemetryEvent(2, "reaction_game_false_alarm"));
        gameRun.Events.Add(new TelemetryEvent(2, "reaction_game_trial", 0));
        gameRun.Events.Add(new TelemetryEvent(3, "reaction_game_trial", 1));
        var gameReview = Coach.ReviewRun(gameRun, Coach.Summarize(gameRun), 1);
        Check(gameReview.Metrics.GetValueOrDefault("game.response_ms") == 450 && !gameReview.Metrics.ContainsKey("react.ms") &&
            gameReview.Plays?.Plays.Count == 2 && gameReview.Timeline?.Seconds.Count >= 4 && gameReview.Observations.Count == 2 && gameReview.Issues.Any(d => d.Id == "REACTION_GAME_RULE") && gameReview.PrescribedDrills.Single() == "reactgame:rules-2" &&
            CoachPlan.FromRun(gameReview).Steps[0].Drill == "reactgame:rules-2",
            "game coach records decision errors and prescribes an easier matching game without simple-reaction rank norms");
        foreach (var (name, make) in new (string, Action<VmMesh>)[]
        {
            ("box", m => m.Box(Vector3.One, Transform3D.Identity)),
            ("beveled receiver", m => m.ChamferZ(-1, 1, Vector2.One, Vector2.One, 0, 0, 0.2f)),
            ("descending magazine", m => m.ChamferPathY(new[] { (1f, 1f, 1f, 0f), (-1f, 1f, 1f, 0f) }, 0.2f, Transform3D.Identity)),
        })
        {
            var source = new VmMesh();
            make(source);
            using var mesh = new ArrayMesh();
            using var material = new StandardMaterial3D();
            source.AddTo(mesh, material);
            var arrays = mesh.SurfaceGetArrays(0);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            bool exterior = indices.Length > 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                var face = (vertices[b] - vertices[a]).Cross(vertices[c] - vertices[a]);
                exterior &= face.Dot(vertices[a] + vertices[b] + vertices[c]) < 0
                    && normals[a].Dot(vertices[a]) > 0;
            }
            Check(exterior, $"{name} faces are visible from outside");
        }
        ProceduralMeshChecks(report);
        foreach (bool indexed in new[] { false, true })
        {
            var world = new List<Box>
            {
                new(new Vector3(1, 0, -5), new Vector3(1.03f, 3, 5)),
            };
            if (indexed)
                for (int i = 0; i < 40; i++)
                    world.Add(new Box(new Vector3(20 + i, 0, 20), new Vector3(20.1f + i, 3, 21)));
            var feet = Vector3.Zero;
            var velocity = new Vector3(30, 0, 2);
            Collision.MoveAndSlide(ref feet, ref velocity, new Vector3(4, 0, 1), world);
            Check(Mathf.Abs(feet.X - (1 - Collision.PlayerRadius)) < 0.001f
                && Mathf.Abs(feet.Z - 1) < 0.001f && velocity.X == 0 && velocity.Z == 2,
                $"swept thin wall, slide preserved (grid={indexed})");
            feet = new Vector3(4, 0, 0); velocity = new Vector3(-30, 0, 0);
            Collision.MoveAndSlide(ref feet, ref velocity, new Vector3(-5, 0, 0), world);
            Check(Mathf.Abs(feet.X - (1.03f + Collision.PlayerRadius)) < 0.001f,
                $"reverse sweep stops on near face (grid={indexed})");
        }
        var ceiling = new List<Box> { new(new Vector3(-5, 1.4f, -5), new Vector3(5, 2, 5)) };
        var crouched = Vector3.Zero; var vel = new Vector3(2, 0, 0);
        Collision.MoveAndSlide(ref crouched, ref vel, new Vector3(1, 0, 0), ceiling, 0, MovementTuning.CrouchHeight);
        Check(crouched.X == 1 && Collision.Ceiling(crouched, ceiling, 1.2f) == 1.4f,
            "crouched passage preserves low ceiling");
        var keys = new CaValAim.Valorant.ValorantProfile();
        var oldInput = Mover.KeyOverride;
        try
        {
            bool crouchHeld = true;
            Mover.KeyOverride = key => crouchHeld && key == keys.Binds.Primary(CaValAim.Valorant.GameAction.Crouch);
            var floor = new Box(new Vector3(-10, -1, -10), new Vector3(10, 0, 10));
            var tunnel = new List<Box>(ceiling) { floor };
            var mover = new Mover();
            var feet = Vector3.Zero;
            mover.Place(ref feet, tunnel);
            mover.Step(1f / 60, 0, keys, ref feet, tunnel);
            crouchHeld = false;
            mover.Step(1f / 60, 0, keys, ref feet, tunnel);
            Check(mover.BodyCrouched && mover.Crouching && mover.BodyHeight == MovementTuning.CrouchHeight,
                "releasing crouch under a roof keeps both body and movement crouched");
            mover.Step(1f / 60, 0, keys, ref feet, new[] { floor });
            Check(!mover.BodyCrouched && !mover.Crouching,
                "leaving the low roof restores standing automatically");
        }
        finally { Mover.KeyOverride = oldInput; }
        var stair = new List<Box> { new(new Vector3(-2, 2, -2), new Vector3(2, 3, 2)) };
        Check(Mathf.Abs(Collision.HeadroomStep(Vector3.Zero, stair, 0.7f, 1.8f) - 0.2f) < 0.001f,
            "step height respects headroom");
        float RecoverAt(int fps)
        {
            float h = 4;
            for (int i = 0; i < fps / 2; i++) h = WeaponController.Recover(h, 1f / fps, 0.375f);
            return h;
        }
        Check(Mathf.Abs(RecoverAt(30) - RecoverAt(144)) < 0.0001f
            && Mathf.Abs(RecoverAt(30) - 4f / 9f) < 0.0001f,
            "recoil recovery agrees at 30 and 144 FPS");
        var health = new Modes.ContactHealth();
        health.Tick(true, 0.25f, 0.5f, 0.3f, 1f);
        health.Tick(false, 0.2f, 0.5f, 0.3f, 1f);
        Check(Mathf.Abs(health.Progress - 0.25f) < 0.0001f, "regen preserves damage during grace period");
        health.Tick(false, 0.3f, 0.5f, 0.3f, 1f);
        Check(Mathf.Abs(health.Progress - 0.15f) < 0.0001f, "regen heals only the part of a frame beyond grace");
        health.Tick(true, 0.35f, 0.5f, 0.3f, 1f);
        Check(Mathf.Abs(health.Progress - 0.5f) < 0.0001f, "reacquiring finishes remaining target health");
        health.Reset();
        Check(health.Progress == 0, "respawn resets target health");
        float previous = 1;
        bool monotonic = true;
        for (int distance = 0; distance <= 45; distance++)
        {
            float gain = Sfx.DistanceGain(distance, 40, 0.45f);
            monotonic &= gain >= 0 && gain <= previous;
            previous = gain;
        }
        Check(monotonic && Sfx.DistanceGain(40, 40, 0.45f) == 0,
            "spatial audio fades monotonically to silence");
    }

    /// <summary>Structural and rendering-safety invariants for every self-authored first-person mesh.</summary>
    static void ProceduralMeshChecks(Action<string> report)
    {
        void Check(bool ok, string label) => report($"  {(ok ? "PASS" : "FAIL")} gameplay: {label}");
        static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);

        var kinds = Enum.GetValues<WeaponKind>()
            .Where(k => k is WeaponKind.Vandal or WeaponKind.Phantom || ProceduralArsenal.Has(k)).ToArray();
        var rifleGeometry = new Dictionary<WeaponKind, HashSet<Vector3I>>();
        int totalTriangles = 0;
        foreach (var kind in kinds)
        {
            Node3D? root = null;
            try
            {
                root = kind is WeaponKind.Vandal or WeaponKind.Phantom
                    ? ProceduralRifle.Build(kind) : ProceduralArsenal.Build(kind);
                var muzzle = root.GetNodeOrNull<Node3D>("Muzzle");
                var magazine = root.GetNodeOrNull<Node3D>("Magazine");
                Check(muzzle != null && magazine != null && Finite(muzzle.Position),
                    $"procedural {kind}: Muzzle and Magazine anchors exist and are finite");

                bool valid = true;
                int meshCount = 0, triangles = 0;
                var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                var geometry = new HashSet<Vector3I>();

                void Visit(Node node, Transform3D parent)
                {
                    var transform = node is Node3D spatial ? parent * spatial.Transform : parent;
                    if (node is MeshInstance3D mi && mi.Mesh != null)
                    {
                        meshCount++;
                        for (int surface = 0; surface < mi.Mesh.GetSurfaceCount(); surface++)
                        {
                            var arrays = mi.Mesh.SurfaceGetArrays(surface);
                            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                            valid &= vertices.Length > 0 && normals.Length == vertices.Length && indices.Length >= 3 && indices.Length % 3 == 0;
                            triangles += indices.Length / 3;
                            for (int i = 0; i < vertices.Length; i++)
                            {
                                var vertex = vertices[i];
                                var normal = normals.Length == vertices.Length ? normals[i] : Vector3.Zero;
                                valid &= Finite(vertex) && Finite(normal) && Mathf.Abs(normal.LengthSquared() - 1f) < 0.004f;
                                if (!Finite(vertex)) continue;
                                var point = transform * vertex;
                                valid &= Finite(point);
                                min = new Vector3(Mathf.Min(min.X, point.X), Mathf.Min(min.Y, point.Y), Mathf.Min(min.Z, point.Z));
                                max = new Vector3(Mathf.Max(max.X, point.X), Mathf.Max(max.Y, point.Y), Mathf.Max(max.Z, point.Z));
                                // Quantisation makes this independent of vertex order, material slots and exact counts.
                                geometry.Add(new Vector3I(Mathf.RoundToInt(point.X * 100000f),
                                    Mathf.RoundToInt(point.Y * 100000f), Mathf.RoundToInt(point.Z * 100000f)));
                            }
                            for (int i = 0; i < indices.Length; i++)
                                valid &= indices[i] >= 0 && indices[i] < vertices.Length;
                        }
                    }
                    foreach (var child in node.GetChildren()) Visit(child, transform);
                }
                Visit(root, Transform3D.Identity);

                var size = max - min;
                bool bounds = meshCount > 0 && Finite(min) && Finite(max) && Finite(size) &&
                    size.X > 0.002f && size.Y > 0.002f && size.Z > 0.002f && size.Length() < 2f &&
                    min.Length() < 2f && max.Length() < 2f;
                Check(valid && bounds && triangles > 0 && triangles <= 24000,
                    $"procedural {kind}: {triangles} triangles within budget; finite vertices, unit normals, valid indices and sane bounds ({size.X:0.00}/{size.Y:0.00}/{size.Z:0.00} m)");
                totalTriangles += triangles;
                if (kind is WeaponKind.Vandal or WeaponKind.Phantom) rifleGeometry[kind] = geometry;
            }
            finally
            {
                root?.Free();
            }
        }
        Check(totalTriangles > 0 && totalTriangles <= 240000,
            $"procedural arsenal total rendering budget: {totalTriangles} triangles across {kinds.Length} models");

        var vandal = rifleGeometry.GetValueOrDefault(WeaponKind.Vandal);
        var phantom = rifleGeometry.GetValueOrDefault(WeaponKind.Phantom);
        int shared = vandal != null && phantom != null ? vandal.Intersect(phantom).Count() : 0;
        int union = vandal != null && phantom != null ? vandal.Count + phantom.Count - shared : 0;
        float distinct = union > 0 ? 1f - shared / (float)union : 0f;
        Check(union > 0 && distinct > 0.05f,
            $"Vandal and Phantom retain genuinely distinct mesh geometry ({distinct:P0} non-shared quantised vertices)");
    }

    /// <summary>
    /// The collision rules the bots and the player share: what blocks a body, what only blocks a bullet, and what the
    /// nav grid may plan through. These are the cases behind "the bots get stuck" and "there are invisible walls".
    /// </summary>
    static void CollisionChecks()
    {
        void Check(bool ok, string label) => Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} collision: {label}");

        float fallHigh = GameSession.FallLimit(0, null, new Vector3(0, 8, 0));
        float fallBelow = GameSession.FallLimit(0, null, new Vector3(0, -30, 0));
        Check(fallHigh == -12 && fallBelow == -50,
            $"fall guard without a safe floor uses a fixed spawn/map threshold ({fallHigh:0.###}/{fallBelow:0.###}, expected -12/-50)");
        Check(GameSession.FallLimit(0, new Vector3(0, 12, 0), new Vector3(0, 8, 0)) == -8 &&
            GameSession.FallLimit(-40, null, new Vector3(0, 8, 0)) == -44,
            "fall guard respects both the last safe floor and the map underside");

        // A ray that starts on a wall and points away from it does not cross the wall: it must not report a hit.
        var wall = new List<Box> { new(new Vector3(-1, 0, -1), new Vector3(1, 3, 1)) };
        Check(!Collision.Blocked(new Vector3(1, 1.5f, 0), new Vector3(3, 1.5f, 0), wall),
            "a ray leaving a wall through its face is not blocked");
        Check(Collision.Blocked(new Vector3(-3, 1.5f, 0), new Vector3(3, 1.5f, 0), wall),
            "a ray crossing a wall is blocked");
        Check(!Collision.Blocked(new Vector3(-3, 1.5f, 0), new Vector3(3, 1.5f, 0), new List<Box>()),
            "an empty world blocks nothing");

        // The nav grid must not plan a straight line through a gap the body does not fit through. The old test cast a
        // ray at knee height, so a ledge at head height was invisible to it and the bot pushed into it forever.
        var floor = new Box(new Vector3(-20, -0.5f, -20), new Vector3(20, 0, 20));
        var ledge = new Box(new Vector3(-20, 1.2f, -20), new Vector3(20, 1.4f, 20)); // 1.2 m up: the body does not fit
        var navWorld = new List<Box> { floor, ledge };
        var nav = CaValAim.Game.Bots.BotNav.For("collision-check:overhang", navWorld, Vector3.Zero);
        bool straightUnderLedge = nav.Straight(new Vector3(-4, 0, 0), new Vector3(4, 0, 0));
        Check(!straightUnderLedge,
            "the nav does not plan through a gap the body does not fit through");
        // A low obstacle is stepped over, so the line stays walkable.
        var step = new Box(new Vector3(-20, 0, -20), new Vector3(20, 0.3f, 20));
        var stepNav = CaValAim.Game.Bots.BotNav.For("collision-check:step", new List<Box> { floor, step }, Vector3.Zero);
        Check(stepNav.Straight(new Vector3(-4, 0, 0), new Vector3(4, 0, 0)),
            "the nav walks over an obstacle it can step onto");
        // An open corridor is walkable.
        var openNav = CaValAim.Game.Bots.BotNav.For("collision-check:open", new List<Box> { floor }, Vector3.Zero);
        Check(openNav.Straight(new Vector3(-4, 0, 0), new Vector3(4, 0, 0)),
            "the nav walks through open ground");

        var testSpot = new Maps.MapSpot
        {
            Key = "spawn-pool-check", Map = "Test", Name = "Test", Drill = "Test",
            StartFeet = Vector3.Zero, Choke = Vector3.Zero, Palette = Maps.MapSpots.Ascent.Palette,
            Boxes = Array.Empty<Maps.BoxDef>(), Enemies = Array.Empty<Maps.EnemySpot>(), Flashes = Array.Empty<Maps.FlashSpot>(),
        };
        // Fewer than 40 safe nodes force the small-pool fallback. The thin high slab leaves nav nodes below it, but
        // SpawnSafety rejects them as shadowed; the floor boundary also supplies nodes without eight open neighbours.
        var spawnWorld = new List<Box>
        {
            new(new Vector3(-2, -.5f, -2), new Vector3(2, 0, 2)),
            new(new Vector3(-.5f, 1.9f, -.5f), new Vector3(.5f, 2.1f, .5f)),
        };
        var spawnNav = CaValAim.Game.Bots.BotNav.For("collision-check:deathmatch-spawn-fallback", spawnWorld, Vector3.Zero);
        var spawnPool = Modes.DeathmatchMode.SpawnPool(spawnNav, spawnWorld, testSpot, out string spawnWhy);
        bool safeSpawnPool = spawnPool.All(i => spawnNav.Degree(i) == 8
            && SpawnSafety.Standable(spawnNav.Pos[i], spawnWorld, _ => -1)
            && !spawnNav.Stacked(i, 3.2f)
            && Collision.Ceiling(spawnNav.Pos[i], spawnWorld, spawnNav.Pos[i].Y + .05f) >= spawnNav.Pos[i].Y + 2.2f);
        Check(spawnNav.Count >= 40 && spawnPool.Length is > 0 and < 40 && safeSpawnPool,
            $"deathmatch small-pool fallback keeps only safe open candidates ({spawnPool.Length}/{spawnNav.Count}; {spawnWhy})");

        var sealedWorld = new List<Box> { new(new Vector3(-2, -1, -2), new Vector3(2, 31, 2)) };
        var sealedNav = CaValAim.Game.Bots.BotNav.For("collision-check:sealed", sealedWorld, Vector3.Zero);
        Check(sealedNav.Count == 0,
            "a world without standing room produces an empty nav grid without crashing");
        Check(Modes.DeathmatchMode.SpawnPool(sealedNav, sealedWorld, testSpot, out _).Length == 0,
            "deathmatch spawn pool stays empty when no safe candidates exist");
        Check(sealedNav.Random(new Random(7)) == Vector3.Zero,
            "an empty nav grid falls back to its seed instead of indexing an empty node array");

        var dividedWorld = new List<Box>
        {
            new(new Vector3(-4, -.5f, -4), new Vector3(4, 0, 4)),
            new(new Vector3(1, 0, -4), new Vector3(1.2f, 3, 4)),
        };
        var dividedNav = CaValAim.Game.Bots.BotNav.For("collision-check:reachable-unwedge", dividedWorld, Vector3.Zero);
        int reachable = dividedNav.NearestReachable(Vector3.Zero);
        Check(reachable >= 0 && dividedNav.Pos[reachable].X < 1,
            "un-wedging chooses a reachable node rather than the geometrically closest point through a wall");

        // Shared broadphase stamps must remain correct while navigation is built on workers and the main thread
        // continues LOS/body queries. Use >32 boxes so this exercises the grid rather than the linear fallback.
        var concurrentWorld = new List<Box> { floor };
        for (int i = 0; i < 40; i++)
            concurrentWorld.Add(new Box(new Vector3(i * 3, 0, 5), new Vector3(i * 3 + 1, 3, 6)));
        int concurrentFailures = 0;
        Parallel.For(0, 2000, _ =>
        {
            bool ok = Collision.Ground(Vector3.Zero, concurrentWorld) == 0
                && !Collision.Overlaps(Vector3.Zero, concurrentWorld)
                && Collision.Overlaps(new Vector3(.5f, 0, 5.5f), concurrentWorld)
                && Collision.Blocked(new Vector3(-2, 1.5f, 5.5f), new Vector3(120, 1.5f, 5.5f), concurrentWorld);
            var near = new List<int>();
            Collision.Near(concurrentWorld, -1, -1, 1, 1, near);
            ok &= near.Count > 0 && near.Count == near.Distinct().Count();
            if (!ok) Interlocked.Increment(ref concurrentFailures);
        });
        Check(concurrentFailures == 0, $"parallel collision queries keep independent query stamps ({concurrentFailures} failures)");

        // A spawn in the middle of a wall must be moved to a standable spot, never left inside the geometry.
        var solid = new List<Box> { floor, new Box(new Vector3(-1, 0, -1), new Vector3(1, 3, 1)) };
        bool inside = Collision.Overlaps(Vector3.Zero, solid, Collision.PlayerRadius);
        var resolved = SpawnSafety.Resolve(Vector3.Zero, solid, out bool ok);
        Check(inside && ok && !Collision.Overlaps(resolved, solid, Collision.PlayerRadius),
            "a spawn inside a wall is moved to a standable spot");
    }
}
