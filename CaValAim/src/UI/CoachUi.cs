using System.Globalization;
using Godot;
using CaValAim.Analysis;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Modes;

namespace CaValAim.UI;

/// <summary>
/// Rank names for the coach's continuous tier (spec B): Iron &lt; 0 ≤ Bronze &lt; 0.5 ≤ Silver &lt; 1 ≤ Gold &lt; 1.5 ≤
/// Platinum &lt; 2 ≤ Diamond &lt; 2.5 ≤ Ascendant &lt; 3 ≤ Immortal &lt; 3.5 ≤ Radiant. Each rank band (0.5 wide) is split
/// into three divisions. Tiers below -0.5 (the engine's -1) mean "not rated".
/// <para>The band maths lives in <see cref="RankModel"/> (the population model) and <see cref="RankEstimate"/> (how
/// wide the plausible range is); this class only turns a tier into something to draw.</para>
/// </summary>
public static class CoachRank
{
    public static readonly string[] Names = RankModel.Names;
    public static readonly string[] Short = { "IRON", "BRONZE", "SILVER", "GOLD", "PLAT", "DIAMOND", "ASCENDANT", "IMMORTAL", "RADIANT" };
    /// <summary>Ladder labels for narrow ladders (small windows), where the short names would run together.</summary>
    public static readonly string[] Tiny = { "IRON", "BRNZ", "SILV", "GOLD", "PLAT", "DIA", "ASC", "IMM", "RAD" };

    /// <summary>Generic rank palette (no Riot art).</summary>
    public static readonly Color[] Colors =
    {
        Color.Color8(150, 150, 146), // Iron
        Color.Color8(196, 136, 86),  // Bronze
        Color.Color8(200, 210, 218), // Silver
        Color.Color8(238, 194, 86),  // Gold
        Color.Color8(74, 198, 208),  // Platinum
        Color.Color8(196, 142, 250), // Diamond
        Color.Color8(76, 210, 132),  // Ascendant
        Color.Color8(240, 82, 108),  // Immortal
        Color.Color8(255, 232, 150), // Radiant
    };

    /// <summary>Axis of the rank ladder: Iron starts at -0.5 and the nine bands end at Radiant's 4.0, so the drawn
    /// segments line up with the tier boundaries <see cref="RankModel.Band"/> uses.</summary>
    public const float Min = RankModel.Min, Max = RankModel.LadderMax;

    public static bool Rated(float tier) => !float.IsNaN(tier) && tier >= Min - 1e-3f;
    public static bool Rated(SkillRating? r) => r != null && Rated(r.Tier) && r.Confidence > 0;

    public static int Index(float t) => RankModel.Band(t);

    public static int Division(float t) => RankModel.Division(t);

    public static string Name(float t)
    {
        int i = Index(t);
        if (i < 0) return "NOT RATED";
        return i == 8 ? "RADIANT" : $"{Names[i].ToUpperInvariant()} {Division(t)}";
    }

    public static string Title(float t) => Rated(t) ? Name(t) : "NOT RATED";

    /// <summary>
    /// Uncertainty half-width in tier units, symmetric around the estimate: ±0.15 (about one division either way) even
    /// with full evidence, because aim mechanics only partly predict rank; wider for low confidence.
    /// </summary>
    public static float Spread(float conf) => 0.15f + 0.30f * (1f - Mathf.Clamp(conf, 0, 1));

    /// <summary>
    /// The plausible band around an estimate, in rank names. With a real estimate the band comes from the evidence
    /// (how wide it is depends on the sample size, on how much of the profile is covered and on how much the skills
    /// disagree); without one it falls back to the confidence-based spread.
    /// </summary>
    public static (string Lo, string? Hi) Range(float t, float conf) => Range(t, t, Spread(conf));

    /// <summary>The plausible band around an estimate whose limits are already known.</summary>
    public static (string Lo, string? Hi) Range(float low, float high, float spread)
    {
        float u = spread;
        string lo = Name(Mathf.Max(low - u, Min)), hi = Name(Mathf.Min(high + u, Max));
        return lo == hi ? (lo, null) : (lo, hi);
    }

    /// <summary>The band of a full estimate (its own limits, no extra spread added).</summary>
    public static (string Lo, string? Hi) Band(float low, float high)
    {
        string lo = Name(Mathf.Max(low, Min)), hi = Name(Mathf.Min(high, Max));
        return lo == hi ? (lo, null) : (lo, hi);
    }

    public static string RangeText(float t, float conf)
    {
        var (lo, hi) = Range(t, conf);
        return hi == null ? lo : $"{lo} – {hi}";
    }

    /// <summary>The band of a full estimate as text.</summary>
    public static string BandText(float low, float high)
    {
        var (lo, hi) = Band(low, high);
        return hi == null ? lo : $"{lo} – {hi}";
    }

    public static Color Col(float t) => Rated(t) ? Colors[Math.Clamp(Index(t), 0, Colors.Length - 1)] : UiTheme.NoTier;
    public static Color Col(string name)
    {
        for (int i = 0; i < Names.Length; i++) if (name.StartsWith(Names[i], StringComparison.OrdinalIgnoreCase)) return Colors[i];
        return UiTheme.NoTier;
    }

    /// <summary>Rank name in the UI language ("DIAMANTE 3" / "DIAMOND 3"); used inside written coach sentences,
    /// which cannot rely on the drawing-time translator because they are already Spanish.</summary>
    public static string LocalName(float t)
    {
        if (!Rated(t)) return Loc.Spanish ? "SIN VALORAR" : "NOT RATED";
        if (!Loc.Spanish) return Name(t);
        int i = Index(t);
        return i == 8 ? RankModel.NamesEs[8].ToUpperInvariant() : $"{RankModel.NamesEs[i].ToUpperInvariant()} {Division(t)}";
    }

    /// <summary>The trainer's own emblem for the matching tier band (Rookie = Iron–Bronze … Pro = Radiant).</summary>
    public static int EmblemTier(float t) => Rated(t) ? Math.Clamp((int)MathF.Round(t, MidpointRounding.AwayFromZero), 0, 4) : -1;

    public static string Confidence(float c) => c < 0.5f ? "LOW" : c < 0.75f ? "MEDIUM" : "HIGH";
    public static int ConfidenceBars(float c) => c <= 0 ? 0 : c < 0.5f ? 1 : c < 0.75f ? 2 : 3;
    public static Color ConfidenceColor(float c) => c < 0.5f ? UiTheme.Warn : c < 0.75f ? UiTheme.Text : UiTheme.Good;
}

/// <summary>Display names, descriptions and rating drills of the coach's skills.</summary>
public static class CoachSkills
{
    public static string Name(Skill s) => s switch
    {
        Skill.Flicking => "FLICKING",
        Skill.Precision => "PRECISION",
        Skill.Tracking => "TRACKING",
        Skill.Reaction => "REACTION",
        Skill.CrosshairPlacement => "CROSSHAIR PLACEMENT",
        Skill.SprayControl => "SPRAY CONTROL",
        Skill.Movement => "MOVEMENT",
        Skill.Utility => "UTILITY",
        _ => s.ToString().ToUpperInvariant(),
    };

    public static string Short(Skill s) => s switch
    {
        Skill.Flicking => "FLICK",
        Skill.Precision => "PRECISION",
        Skill.CrosshairPlacement => "PLACEMENT",
        Skill.SprayControl => "SPRAY",
        _ => Name(s),
    };

    public static string About(Skill s) => s switch
    {
        Skill.Flicking => "The first big motion onto a target: how fast you start, how fast you get there and how close the flick lands.",
        Skill.Precision => "Micro-adjustment after the flick: first-shot accuracy, how long you need to settle and how many corrections you make.",
        Skill.Tracking => "Keeping the crosshair on a strafing target: time on target, lag behind it and how fast you re-acquire after a reversal.",
        Skill.Reaction => "Raw reaction time to a visual cue (Reaction Test).",
        Skill.CrosshairPlacement => "Where your crosshair already is when an enemy appears: distance to the head and how far below it you hold.",
        Skill.SprayControl => "Pulling down against recoil: how far bullets 4–15 drift vertically and sideways, and how early you start pulling.",
        Skill.Movement => "Stopping before you shoot: counter-strafe use, stop time and shots fired while moving.",
        Skill.Utility => "Dodging flashes: how fast you turn away from the audio cue and how often you still get blinded.",
        _ => "",
    };

    /// <summary>Drills that produce data for the skill (first = best).</summary>
    public static string[] Drills(Skill s) => CoachPlan.DrillsFor(s);

    /// <summary>Short skill name in the UI language, for sentences built outside the drawing code.</summary>
    public static string Local(Skill s) => Loc.Spanish ? s switch
    {
        Skill.Flicking => "Flick",
        Skill.Precision => "Precisión",
        Skill.Tracking => "Seguimiento",
        Skill.Reaction => "Reacción",
        Skill.CrosshairPlacement => "Colocación",
        Skill.SprayControl => "Control de spray",
        Skill.Movement => "Movimiento",
        Skill.Utility => "Utilidad",
        _ => s.ToString(),
    } : Short(s);

    public static Color SeverityColor(Severity s) => s switch
    {
        Severity.Major => UiTheme.Accent,
        Severity.Minor => UiTheme.Warn,
        _ => UiTheme.Teal,
    };

    /// <summary>The engine marks low-confidence findings as Tip, shown as "POSSIBLE".</summary>
    public static string SeverityName(Severity s) => s switch { Severity.Major => "MAJOR", Severity.Minor => "MINOR", _ => "POSSIBLE" };
}

/// <summary>
/// Loads the coach's data for the UI: the skill profile is built on a background thread (cached until the run
/// count, sensitivity or DPI change) and the post-run review comes from the session. Dev-only
/// <c>--dev --fakecoach [full|partial|empty|under]</c> swaps in hand-made data (<see cref="CoachFake"/>) for layout work.
/// </summary>
public static class CoachData
{
    static readonly string[] Args = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).ToArray();

    /// <summary>null = real coach; otherwise "full", "partial", "empty" or "under".</summary>
    public static readonly string? FakeVariant = ParseFake();
    public static bool Fake => FakeVariant != null;

    static string? ParseFake()
    {
        if (!Args.Contains("--dev")) return null;
        int i = Array.IndexOf(Args, "--fakecoach");
        if (i < 0) return null;
        string v = i + 1 < Args.Length && !Args[i + 1].StartsWith("--", StringComparison.Ordinal) ? Args[i + 1].ToLowerInvariant() : "full";
        return v is "empty" or "partial" or "under" ? v : "full";
    }

    // ---------------- profile (background) ----------------

    static Task<SkillProfile>? task;
    static string taskKey = "";
    public static string? LastError { get; private set; }

    static string Key()
    {
        var app = Main.I;
        string sections = string.Join("|", TrainingCatalog.Sections.Select(s => app.SensFor(s).ToString("R", CultureInfo.InvariantCulture)));
        return string.Create(CultureInfo.InvariantCulture, $"{app.Stats.Runs.Count}|{app.Sens:R}|{app.Settings.Dpi}|{app.Tier}|{FakeVariant}|{sections}");
    }

    /// <summary>Starts the analysis (or keeps the cached / running one if nothing changed). Main thread only.</summary>
    public static void Request()
    {
        string key = Key();
        if (task != null && key == taskKey) return;
        taskKey = key;
        var app = Main.I;
        // Snapshot so a run finishing meanwhile can't modify the list under the worker.
        var snapshot = new StatsStore { Runs = app.Stats.Runs.ToList() };
        float sens = app.Sens;
        int dpi = app.Settings.Dpi;
        int tier = app.Tier;
        var sectionSens = TrainingCatalog.Sections.Where(s => !SensLab.SameSens(app.SensFor(s), sens))
            .ToDictionary(s => s, app.SensFor);
        string? fake = FakeVariant;
        bool saves = app.SavesData; // dev runs never touch the player's recordings
        task = Task.Run(() =>
        {
            try
            {
                if (fake != null)
                {
                    Thread.Sleep(300); // exercise the loading state
                    return CoachFake.Profile(fake, sens, dpi);
                }
                LastError = null;
                var profile = Coach.BuildProfile(snapshot, sens, dpi, tier, sectionSens);
                // Refresh examples from recent recordings without deleting the local archive.
                if (saves)
                {
                    var active = profile.Problems.Select(p => p.Id).ToList();
                    Task.Run(() => Game.RecordingStore.Maintain(active, retainAll: true));
                }
                return profile;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return new SkillProfile();
            }
        });
    }

    /// <summary>The finished profile of the last <see cref="Request"/>, or null while it's still being built.</summary>
    public static SkillProfile? Ready => task is { IsCompleted: true } t ? t.Result : null;

    /// <summary>True when the profile has anything to show beyond the empty state.</summary>
    public static bool HasData(SkillProfile p) => p.Skills.Any(CoachRank.Rated) || p.Problems.Count > 0 || CoachRank.Rated(p.OverallTier)
        || p.SensLab is { HasData: true };

    public static bool HasOverall(SkillProfile p) => CoachRank.Rated(p.OverallTier);

    // ---------------- run review ----------------

    public static RunReview? ReviewFor(GameSession s)
    {
        if (Fake) return CoachFake.Review(FakeVariant!, s.Mode.Key);
        return s.Review;
    }

    public static bool HasContent(RunReview? r) => r != null && (r.Summary.Length > 0 || r.Issues.Count > 0 || r.Strengths.Count > 0 || r.Sens is { HasData: true });

    // ---------------- drills ----------------

    static Dictionary<string, string>? names;

    static Dictionary<string, string> Names => names ??= ModeRegistry.All.Select(f => f())
        .GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);

    static AimVariant? VariantFor(string key)
    {
        var parts = key.Split(':', 2);
        return parts.Length == 2 ? AimVariants.Find(parts[0], parts[1]) ?? PersonalDrills.Resolve(parts[1]) : null;
    }
    public static bool HasDrill(string key) => Names.ContainsKey(key) || VariantFor(key) != null;
    public static string DrillName(string key)
    {
        if (key.StartsWith("reactgame:", StringComparison.Ordinal) && ReactionGameMode.Parse(key[10..]) is { } game) return game.Name;
        return VariantFor(key)?.DisplayName ?? (Names.TryGetValue(key, out var n) ? n : key);
    }

    /// <summary>Starts a drill; the optional focus cue is shown during its countdown.</summary>
    public static void StartDrill(string key, Focus? focus = null)
    {
        var make = ModeRegistry.Find(key);
        if (make == null) return;
        pending = focus == null ? null : focus with { Mode = key };
        Main.I.StartMode(make);
    }

    // ---------------- plan → playlist ----------------

    /// <summary>
    /// Turns the plan into a real playlist (one entry per run, its recoil setting included) and selects it in the
    /// PLAYLISTS screen. Building the same plan again on the same day updates that playlist instead of duplicating it.
    /// </summary>
    public static Playlist CreatePlaylist(CoachPlan plan)
    {
        var p = PlaylistStore.Replace(plan.Name, plan.Queue());
        PlaylistsScreen.Select(p.Id);
        return p;
    }

    /// <summary>The drills the empty state asks for, how many coached runs each needs and what they rate.</summary>
    public static readonly (string Key, int Target, string Rates)[] Starter = CoachPlan.Starter;

    /// <summary>Runs of a drill that carry coach data (metrics or telemetry).</summary>
    public static int CoachedRuns(string key)
    {
        if (FakeVariant == "empty") return 0;
        if (FakeVariant == "partial") return key switch { "flick" => 3, "tracking" => 1, _ => 0 };
        if (Fake) return 3;
        return Main.I.Stats.Runs.Count(r => r.Mode == key && (r.Metrics is { Count: > 0 } || r.TelemetryFile != null));
    }

    public static int RunsNeeded() => Starter.Sum(s => Math.Max(0, s.Target - CoachedRuns(s.Key)));

    // ---------------- focus cue (shown during the next countdown) ----------------

    public sealed record Focus(string Mode, string Title, string Cue);
    static Focus? pending;

    public static Focus? FocusFrom(Diagnosis d) => new("", d.Title ?? "", d.Fixes?.FirstOrDefault() ?? "");

    /// <summary>Takes the pending focus cue for this drill (set by a "Practise" button).</summary>
    public static Focus? TakeFocus(string modeKey)
    {
        var p = pending;
        pending = null;
        if (p != null && string.Equals(p.Mode, modeKey, StringComparison.OrdinalIgnoreCase)) return p;
        if (FakeVariant == "full")
        {
            // Dev layout check: show the fake profile's top problem for this drill.
            var d = CoachFake.Profile("full", 0.21f, 800).Problems.FirstOrDefault(x => x.Drills.Contains(modeKey));
            if (d != null) return FocusFrom(d)! with { Mode = modeKey };
        }
        return null;
    }

    /// <summary>Saves settings unless this is a dev run on fake data (layout checks never touch the user's files).</summary>
    public static void SaveSettings()
    {
        if (!Fake) Main.I.Settings.Save();
    }
}

/// <summary>Drawing helpers shared by the coach screens.</summary>
public static class CoachDraw
{
    /// <summary>Three "signal" bars for confidence (Low 1 / Medium 2 / High 3). Returns the width used.</summary>
    public static float ConfBars(CanvasItem ci, Vector2 leftMid, float k, float conf, float alpha = 1f)
    {
        int n = CoachRank.ConfidenceBars(conf);
        var on = new Color(CoachRank.ConfidenceColor(conf), alpha);
        var off = new Color(UiTheme.Text, 0.16f * alpha);
        float bw = 4 * k, gap = 2.5f * k;
        for (int i = 0; i < 3; i++)
        {
            float h = (6 + i * 4) * k;
            ci.DrawRect(new Rect2(leftMid.X + i * (bw + gap), leftMid.Y + 7 * k - h, bw, h), i < n ? on : off);
        }
        return 3 * bw + 2 * gap;
    }

    /// <summary>Small outlined chip ("MAJOR", "POSSIBLE"). Returns its width.</summary>
    public static float Chip(CanvasItem ci, string text, float x, float cy, float k, Color c, bool filled = false)
    {
        int fs = UiTheme.Fs(11, k);
        float w = Gfx.TextW(UiTheme.HudWide, text, fs) + 12 * k;
        var r = new Rect2(x, cy - 9.5f * k, w, 19 * k);
        ci.DrawRect(r, filled ? c : new Color(c, 0.14f));
        if (!filled) ci.DrawRect(r, new Color(c, 0.75f), false, 1f);
        Gfx.Text(ci, UiTheme.HudWide, text, x + 6 * k, Gfx.Mid(cy, fs), fs, filled ? UiTheme.Bg : c);
        return w;
    }

    /// <summary>
    /// Iron → Radiant ladder with the tier marker, its uncertainty band and (optionally) labels under each rank.
    /// <paramref name="tier"/> &lt; -0.5 draws the empty ladder.
    /// <paramref name="band"/> is the estimate's own plausible range (bottom, top): when given, the drawn band is the
    /// real one instead of a fixed spread around the estimate.
    /// </summary>
    public static void Ladder(CanvasItem ci, Rect2 r, float k, float tier, float conf, bool labels, float? reference = null,
        (float Low, float High)? band = null)
    {
        int n = CoachRank.Names.Length;
        float gap = 2 * k, segW = (r.Size.X - gap * (n - 1)) / n;
        bool rated = CoachRank.Rated(tier);
        int cur = rated ? CoachRank.Index(tier) : -1;
        float X(float t) => r.Position.X + (Mathf.Clamp(t, CoachRank.Min, CoachRank.Max) - CoachRank.Min) / (CoachRank.Max - CoachRank.Min) * r.Size.X;
        int lfs = UiTheme.Fs(Gfx.TextW(UiTheme.Display, "ASCENDANT", UiTheme.Fs(13, k)) > segW - 2 * k ? 11.5f : 13f, k);
        // the longest name doesn't fit its segment (e.g. 1280×720 where fonts hit their size floor, or 16:10 where the
        // card is narrower): abbreviate the labels wider than their segment, else DIAMOND/ASCENDANT/IMMORTAL run together
        bool tight = Gfx.TextW(UiTheme.Display, "ASCENDANT", lfs) > segW;
        for (int i = 0; i < n; i++)
        {
            var c = CoachRank.Colors[i];
            var sr = new Rect2(r.Position.X + i * (segW + gap), r.Position.Y, segW, r.Size.Y);
            ci.DrawRect(sr, new Color(c, i == cur ? 0.55f : 0.16f));
            if (i == cur) ci.DrawRect(new Rect2(sr.Position.X, sr.End.Y - 2 * k, sr.Size.X, 2 * k), c);
            if (labels)
            {
                int fs = lfs;
                string label = tight && Gfx.TextW(UiTheme.Display, CoachRank.Short[i], fs) > segW ? CoachRank.Tiny[i] : CoachRank.Short[i];
                // labels may overhang into the gaps (neighbours of the longest name are short)
                Gfx.TextFit(ci, UiTheme.Display, label, sr.Position.X - 5 * k, sr.End.Y + 8 * k + fs * 0.75f, fs,
                    i == cur ? c : new Color(UiTheme.Text, 0.38f), sr.Size.X + 10 * k, HorizontalAlignment.Center);
            }
        }
        if (reference is { } refT && CoachRank.Rated(refT))
        {
            float rx = X(refT);
            ci.DrawRect(new Rect2(rx - 1 * k, r.Position.Y - 5 * k, 2 * k, r.Size.Y + 10 * k), new Color(UiTheme.Text, 0.45f));
        }
        if (!rated) return;
        float x0, x1;
        if (band is { } b)
        {
            x0 = X(b.Low); x1 = X(b.High);
        }
        else
        {
            float u = CoachRank.Spread(conf);
            x0 = X(tier - u); x1 = X(tier + u);
        }
        float x = X(tier);
        ci.DrawRect(new Rect2(x0, r.Position.Y - 3 * k, Mathf.Max(2, x1 - x0), r.Size.Y + 6 * k), new Color(1, 1, 1, 0.13f));
        ci.DrawRect(new Rect2(x0, r.Position.Y - 3 * k, Mathf.Max(2, x1 - x0), r.Size.Y + 6 * k), new Color(1, 1, 1, 0.35f), false, 1f);
        ci.DrawRect(new Rect2(x - 1.5f * k, r.Position.Y - 7 * k, 3 * k, r.Size.Y + 14 * k), UiTheme.Text);
        ci.DrawRect(new Rect2(x - 5 * k, r.Position.Y - 9 * k, 10 * k, 2 * k), UiTheme.Text);
    }

    /// <summary>
    /// Spider chart of the 8 skills on the tier scale (-0.5 centre … 4.5 rim), with the overall tier as a dashed ring.
    /// </summary>
    public static void Radar(CanvasItem ci, Vector2 c, float R, float k, SkillProfile p)
    {
        var skills = Enum.GetValues<Skill>();
        int n = skills.Length;
        Vector2 Dir(int i) => Vector2.FromAngle(-Mathf.Pi / 2 + i * Mathf.Tau / n);
        float Rad(float t) => R * Mathf.Clamp((t + 0.5f) / 5f, 0, 1);
        Span<Vector2> ring = stackalloc Vector2[n + 1];

        // tier-group bands (Iron–Bronze, Silver–Gold, Plat–Dia, Asc–Imm, Radiant)
        for (int g = 4; g >= 0; g--)
        {
            float rr = Rad(0.5f + g);
            for (int i = 0; i <= n; i++) ring[i] = c + Dir(i % n) * rr;
            ci.FillPoly(ring[..n], g % 2 == 0 ? new Color(0.09f, 0.135f, 0.18f, 1f) : new Color(0.075f, 0.115f, 0.155f, 1f));
            ci.Polyline(ring, new Color(UiTheme.Text, g == 4 ? 0.22f : 0.08f), 1f, true);
        }
        for (int i = 0; i < n; i++) ci.DrawLine(c, c + Dir(i) * R, new Color(UiTheme.Text, 0.07f), 1f);

        // overall rank ring (dashed)
        if (CoachRank.Rated(p.OverallTier))
        {
            float rr = Rad(p.OverallTier);
            for (int i = 0; i < n; i++)
            {
                var a = c + Dir(i) * rr;
                var b = c + Dir((i + 1) % n) * rr;
                const int dashes = 6;
                for (int d = 0; d < dashes; d++)
                    ci.DrawLine(a.Lerp(b, d / (float)dashes), a.Lerp(b, (d + 0.5f) / dashes), new Color(UiTheme.Text, 0.55f), Mathf.Max(1, 1.5f * k), true);
            }
        }

        // data polygon
        Span<Vector2> pts = stackalloc Vector2[n + 1];
        var ratings = new SkillRating?[n];
        for (int i = 0; i < n; i++)
        {
            ratings[i] = p.Skills.FirstOrDefault(s => s.Skill == skills[i]);
            float t = CoachRank.Rated(ratings[i]) ? ratings[i]!.Tier : -0.5f;
            pts[i] = c + Dir(i) * Rad(t);
        }
        pts[n] = pts[0];
        if (p.Skills.Any(CoachRank.Rated))
        {
            try { ci.FillPoly(pts[..n], new Color(UiTheme.Accent, 0.26f)); } catch { /* degenerate polygon */ }
            ci.Polyline(pts, UiTheme.Accent, Mathf.Max(1.5f, 2.2f * k), true);
        }
        for (int i = 0; i < n; i++)
        {
            bool rated = CoachRank.Rated(ratings[i]);
            if (rated)
            {
                ci.DrawCircle(pts[i], 5 * k, UiTheme.Bg);
                ci.DrawCircle(pts[i], 3.6f * k, CoachRank.Col(ratings[i]!.Tier));
            }

            // labels outside the rim
            var dir = Dir(i);
            var lp = c + dir * (R + 14 * k);
            int ls = UiTheme.Fs(15, k), rs = UiTheme.Fs(12.5f, k);
            string name = CoachSkills.Short(skills[i]);
            string rank = rated ? CoachRank.Name(ratings[i]!.Tier) : "—";
            float wName = Gfx.TextW(UiTheme.Display, name, ls), wRank = Gfx.TextW(UiTheme.Display, rank, rs);
            float wMax = Mathf.Max(wName, wRank);
            float bx = dir.X > 0.3f ? lp.X : dir.X < -0.3f ? lp.X - wMax : lp.X - wMax / 2;
            float blockH = ls * 0.8f + rs * 0.95f;
            float by = dir.Y > 0.3f ? lp.Y : dir.Y < -0.3f ? lp.Y - blockH : lp.Y - blockH / 2;
            var align = dir.X > 0.3f ? HorizontalAlignment.Left : dir.X < -0.3f ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            Gfx.TextFit(ci, UiTheme.Display, name, bx, by + ls * 0.74f, ls, rated ? UiTheme.Text : UiTheme.Faint, wMax, align);
            Gfx.TextFit(ci, UiTheme.Display, rank, bx, by + ls * 0.8f + rs * 0.86f, rs, rated ? CoachRank.Col(ratings[i]!.Tier) : UiTheme.Faint, wMax, align);
        }
    }

    /// <summary>Spinning arc for loading states.</summary>
    public static void Spinner(CanvasItem ci, Vector2 c, float r, float k, float t)
    {
        ci.DrawArc(c, r, 0, Mathf.Tau, 48, new Color(UiTheme.Text, 0.1f), Mathf.Max(2, 3 * k), true);
        float a = t * 5f;
        ci.DrawArc(c, r, a, a + 1.6f, 24, UiTheme.Accent, Mathf.Max(2, 3 * k), true);
    }

    /// <summary>Height of word-wrapped text.</summary>
    public static float TextH(Font f, string text, float width, int fs, int maxLines = -1) =>
        text.Length == 0 ? 0 : f.GetMultilineStringSize(text, HorizontalAlignment.Left, width, fs, maxLines).Y;

    /// <summary>Draws word-wrapped text whose first line's TOP is at <paramref name="top"/>; returns the height.</summary>
    public static float Para(CanvasItem ci, Font f, string text, float x, float top, float width, int fs, Color c, int maxLines = -1)
    {
        if (text.Length == 0) return 0;
        ci.DrawMultilineString(f, new Vector2(x, top + f.GetAscent(fs)), text, HorizontalAlignment.Left, width, fs, maxLines, c);
        return TextH(f, text, width, fs, maxLines);
    }
}

/// <summary>Flat card for coach cards: a hairline box with a severity strip down the left edge.</summary>
public partial class CardFrame : MarginContainer
{
    public float K = 1f;
    public Color Strip = UiTheme.Accent;
    public Color Fill = new(0.075f, 0.115f, 0.155f, 0.92f);

    public CardFrame() => MouseFilter = MouseFilterEnum.Ignore;

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        Mn.Card(this, r, K);
        DrawRect(new Rect2(0, 0, Mathf.Max(1.5f, 2 * K), r.Size.Y), Strip);
    }
}

/// <summary>Clickable header of a problem card: priority, severity, skill, title and (collapsed) one line of evidence.</summary>
public partial class ProblemHeader : BaseButton
{
    public Diagnosis D = null!;
    public int Index;
    public bool Possible, Expanded;
    public float K = 1f;
    float hover;

    public ProblemHeader()
    {
        FocusMode = FocusModeEnum.None;
        MouseDefaultCursorShape = CursorShape.PointingHand;
    }

    public override void _Ready()
    {
        MouseEntered += UiTheme.HoverSound;
        Pressed += UiTheme.ClickSound;
    }

    public float WantedHeight => (Expanded ? 78 : 104) * K;

    public override void _Process(double delta)
    {
        float t = IsHovered() ? 1f : 0f;
        if (hover != t) { hover = Mathf.MoveToward(hover, t, (float)delta * 8f); QueueRedraw(); }
    }

    public override void _Draw()
    {
        float k = K, pad = 24 * k, w = Size.X;
        if (hover > 0.01f) DrawRect(new Rect2(4 * k, 0, w - 4 * k, Size.Y), new Color(1, 1, 1, 0.035f * hover));
        float cy = 24 * k, x = pad;
        var sc = CoachSkills.SeverityColor(D.Severity);
        int ns = UiTheme.Fs(19, k);
        x += Gfx.TextW(UiTheme.Display, $"#{Index}", ns) + 10 * k;
        Gfx.Text(this, UiTheme.Display, $"#{Index}", pad, Gfx.Mid(cy, ns), ns, new Color(UiTheme.Text, 0.4f));
        x += CoachDraw.Chip(this, CoachSkills.SeverityName(D.Severity), x, cy, k, sc, filled: D.Severity == Severity.Major) + 8 * k;
        if (Possible) x += CoachDraw.Chip(this, "POSSIBLE", x, cy, k, UiTheme.Dim) + 8 * k;
        int ts = UiTheme.Fs(12, k);
        Gfx.Text(this, UiTheme.HudWide, CoachSkills.Name(D.Skill), x + 4 * k, Gfx.Mid(cy, ts), ts, UiTheme.Dim);

        // expand chevron + sample count (right)
        float ax = w - pad;
        var chev = new Color(UiTheme.Text, 0.55f + 0.45f * hover);
        if (Expanded) Gfx.ChevronDown(this, new Vector2(ax - 7 * k, cy), 14 * k, -8 * k, -3 * k, chev);
        else Gfx.ChevronDown(this, new Vector2(ax - 7 * k, cy), 14 * k, 8 * k, 3 * k, chev);
        if (D.Samples > 0)
            Gfx.TextR(this, UiTheme.HudWide, $"{D.Samples} SAMPLES", ax - 24 * k, Gfx.Mid(cy, ts), ts, UiTheme.Faint);

        int hs = UiTheme.Fs(27, k);
        Gfx.TextFit(this, UiTheme.Display, D.Title, pad, Gfx.Mid(55 * k, hs), hs, UiTheme.Text, w - pad * 2);
        if (!Expanded)
        {
            int es = UiTheme.Fs(15, k);
            Gfx.TextFit(this, UiTheme.Body, D.Evidence, pad, Gfx.Mid(84 * k, es), es, UiTheme.Dim, w - pad * 2);
        }
    }
}

/// <summary>One skill: name, rank, confidence bars and the coach's headline. Unrated rows start a drill that rates it.</summary>
public partial class SkillRow : BaseButton
{
    public Skill Skill;
    public SkillRating? Rating;
    public float K = 1f;
    public bool Stripe;
    /// <summary>Rating change, newer runs − older runs, in tiers (null = no trend yet); see <see cref="Coach.Trends"/>.</summary>
    public float? Trend;
    public string TrendSpan = "";
    float hover;
    bool Rated => CoachRank.Rated(Rating);
    /// <summary>A quarter of a rank (0.12 tiers) either way counts as steady.</summary>
    int TrendDir => Trend is not { } t || !Rated ? 0 : t >= 0.12f ? 1 : t <= -0.12f ? -1 : 0;

    public SkillRow()
    {
        FocusMode = FocusModeEnum.None;
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(0, 58 * K);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var drill = CoachSkills.Drills(Skill).FirstOrDefault(CoachData.HasDrill);
        string rated = Rated
            ? $"{CoachRank.Name(Rating!.Tier)} · {CoachRank.Confidence(Rating.Confidence).ToLowerInvariant()} confidence ({Rating.Samples} samples)"
            : "Not rated yet" + (drill != null ? $" — click to play {CoachData.DrillName(drill)}" : "");
        if (Trend is { } tr && Rated)
        {
            string since = TrendSpan == "week"
                ? (Loc.Spanish ? "frente a antes de esta semana" : "compared with before this week")
                : (Loc.Spanish ? "frente a tus partidas anteriores" : "compared with your earlier runs");
            string how = TrendDir switch
            {
                1 => Loc.Spanish ? "mejorando" : "improving",
                -1 => Loc.Spanish ? "empeorando" : "dropping",
                _ => Loc.Spanish ? "estable" : "steady",
            };
            rated += $"\n{how} {since} ({(tr >= 0 ? "+" : "")}{tr / 0.5f:0.0} {(Loc.Spanish ? "rangos" : "ranks")})";
        }
        TooltipText = $"{CoachSkills.Name(Skill)}: {CoachSkills.About(Skill)}\n{rated}\n"
            + (Loc.Spanish ? "Haz clic para ver solo los ejercicios de esta habilidad" : "Click to see only this skill's drills");
        // Every skill row opens its own drill list (rated or not): only exercises that train this skill.
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseEntered += UiTheme.HoverSound;
        Pressed += () => { UiTheme.ClickSound(); Main.I.ShowSkillDrills(Skill); };
    }

    public override void _Process(double delta)
    {
        float t = IsHovered() ? 1f : 0f;
        if (hover != t) { hover = Mathf.MoveToward(hover, t, (float)delta * 8f); QueueRedraw(); }
    }

    public override void _Draw()
    {
        float k = K, pad = 16 * k, w = Size.X, cy = Size.Y / 2;
        var rc = Rated ? CoachRank.Col(Rating!.Tier) : UiTheme.NoTier;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(1, 1, 1, (Stripe ? 0.03f : 0.012f) + 0.03f * hover));
        DrawRect(new Rect2(0, 0, 3 * k, Size.Y), new Color(rc, Rated ? 0.85f : 0.35f));

        int ns = UiTheme.Fs(21, k), rs = UiTheme.Fs(21, k), hs = UiTheme.Fs(13.5f, k);
        float top = cy - 9 * k;
        string rank = Rated ? CoachRank.Name(Rating!.Tier) : "NOT RATED";
        float rw = Gfx.TextR(this, UiTheme.Display, rank, w - pad, Gfx.Mid(top, rs), rs, Rated ? rc : UiTheme.Faint);
        float bars = 0;
        if (Rated) bars = CoachDraw.ConfBars(this, new Vector2(w - pad - rw - 26 * k, top), k, Rating!.Confidence) + 10 * k;
        if (TrendDir != 0)
        {
            // Trend arrow left of the confidence bars: up = improving (green), down = dropping (amber).
            float ax = w - pad - rw - bars - 30 * k, ay = top;
            var tc = TrendDir > 0 ? UiTheme.Good : UiTheme.Warn;
            float h = 6 * k, hw = 6 * k;
            DrawColoredPolygon(TrendDir > 0
                ? new[] { new Vector2(ax, ay - h), new Vector2(ax + hw, ay + h), new Vector2(ax - hw, ay + h) }
                : new[] { new Vector2(ax, ay + h), new Vector2(ax - hw, ay - h), new Vector2(ax + hw, ay - h) }, tc);
            bars += 22 * k;
        }
        Gfx.TextFit(this, UiTheme.Display, CoachSkills.Name(Skill), pad, Gfx.Mid(top, ns), ns, Rated ? UiTheme.Text : UiTheme.Dim,
            w - pad * 2 - rw - bars - 20 * k);

        string line = Rated
            ? (Rating!.Headline.Length > 0 ? Rating.Headline : $"{CoachRank.Confidence(Rating.Confidence)} confidence · {Rating.Samples} samples")
            : NotRatedLine();
        Gfx.TextFit(this, UiTheme.Body, line, pad, Gfx.Mid(cy + 14 * k, hs), hs, Rated ? UiTheme.Dim : (hover > 0.5f ? UiTheme.Text : UiTheme.Faint), w - pad * 2);

        // thin tier bar along the bottom
        float by = Size.Y - 3 * k;
        DrawRect(new Rect2(pad, by, w - pad * 2, 2 * k), new Color(UiTheme.Text, 0.06f));
        if (Rated)
        {
            float f = Mathf.Clamp((Rating!.Tier - CoachRank.Min) / (4.5f - CoachRank.Min), 0.02f, 1f);
            DrawRect(new Rect2(pad, by, (w - pad * 2) * f, 2 * k), new Color(rc, 0.8f));
        }
    }

    string NotRatedLine()
    {
        // Actionable hint first; a specific engine headline ("12 of 30 flicks…") wins over the generic one.
        var drill = CoachSkills.Drills(Skill).FirstOrDefault(CoachData.HasDrill);
        if (Rating is { Headline.Length: > 0 } r
            && !r.Headline.StartsWith("Not enough data", StringComparison.OrdinalIgnoreCase)
            && !r.Headline.StartsWith("Aún no hay datos", StringComparison.OrdinalIgnoreCase))
        {
            // The coach's progress line usually already names the drill to play ("… — play Head Flicks or Spidershot").
            bool named = r.Headline.Contains(" play ", StringComparison.OrdinalIgnoreCase) || r.Headline.Contains(" take ", StringComparison.OrdinalIgnoreCase)
                || r.Headline.Contains(" juega ", StringComparison.OrdinalIgnoreCase) || r.Headline.Contains(" haz ", StringComparison.OrdinalIgnoreCase);
            string suffix = drill == null ? "" : named ? "  ›"
                : Loc.Spanish ? $"  ·  juega {CoachData.DrillName(drill)}  ›" : $"  ·  play {CoachData.DrillName(drill)}  ›";
            return r.Headline + suffix;
        }
        return drill != null
            ? Loc.Spanish ? $"Juega {CoachData.DrillName(drill)} para valorar esta habilidad  ›" : $"Play {CoachData.DrillName(drill)} to rate this skill  ›"
            : Loc.Spanish ? "Aún no hay datos suficientes" : "Not enough data yet";
    }
}

/// <summary>Quick-start tile for the empty state: drill name, what it rates and coached runs so far.</summary>
public partial class DrillTile : BaseButton
{
    public string Key = "", Rates = "";
    public int Runs, Target = 1;
    public float K = 1f;
    float hover;

    public DrillTile()
    {
        FocusMode = FocusModeEnum.None;
        MouseDefaultCursorShape = CursorShape.PointingHand;
    }

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(0, 70 * K);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseEntered += UiTheme.HoverSound;
        Pressed += () => { UiTheme.ClickSound(); CoachData.StartDrill(Key); };
        TooltipText = Loc.Spanish
            ? $"Empezar {Loc.T(CoachData.DrillName(Key))} — entrena {Rates.ToLowerInvariant()}"
            : $"Start {CoachData.DrillName(Key)} — rates {Rates.ToLowerInvariant()}";
    }

    public override void _Process(double delta)
    {
        float t = IsHovered() ? 1f : 0f;
        if (hover != t) { hover = Mathf.MoveToward(hover, t, (float)delta * 8f); QueueRedraw(); }
    }

    public override void _Draw()
    {
        float k = K, pad = 18 * k;
        var r = new Rect2(Vector2.Zero, Size);
        bool done = Runs >= Target;
        Mn.Card(this, r, k, hover);
        DrawRect(new Rect2(0, 0, Mathf.Max(1.5f, 2 * k), r.Size.Y), done ? UiTheme.Good : new Color(UiTheme.Accent, 0.45f + 0.4f * hover));

        int ns = UiTheme.Fs(23, k), ds = UiTheme.Fs(13, k), ps = UiTheme.Fs(22, k), ls = UiTheme.Fs(10.5f, k);
        float right = r.Size.X - pad;
        string prog = $"{Math.Min(Runs, Target)}/{Target}";
        float pw = Gfx.TextR(this, UiTheme.Display, prog, right, Gfx.Mid(r.Size.Y / 2 - 6 * k, ps), ps, done ? UiTheme.Good : UiTheme.Text);
        Gfx.TextR(this, UiTheme.HudWide, done ? "DONE" : "RUNS", right, Gfx.Mid(r.Size.Y / 2 + 15 * k, ls), ls, done ? UiTheme.Good : UiTheme.Faint);
        float tw = r.Size.X - pad * 2 - Mathf.Max(pw, 40 * k) - 12 * k;
        Gfx.TextFit(this, UiTheme.Display, CoachData.DrillName(Key).ToUpperInvariant(), pad, Gfx.Mid(r.Size.Y / 2 - 9 * k, ns), ns, UiTheme.Text, tw);
        Gfx.TextFit(this, UiTheme.Body, "Rates " + Rates.ToLowerInvariant(), pad, Gfx.Mid(r.Size.Y / 2 + 14 * k, ds), ds, UiTheme.Dim, tw);
    }
}

/// <summary>
/// Small outlined chip used by the coach ("RECOIL ON", "MAJOR"): a self-sizing control so it can live in an HBox next
/// to a label. The text is drawn by <see cref="CoachDraw.Chip"/>, the same shape the hand-drawn coach panels use.
/// </summary>
public partial class CoachChip : Control
{
    public string Text = "";
    public Color Color = UiTheme.Teal;
    public float K = 1f;
    public bool Filled = true;

    public CoachChip()
    {
        MouseFilter = MouseFilterEnum.Pass; // tooltips need the mouse
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
    }

    public override void _Ready()
    {
        int fs = UiTheme.Fs(11, K);
        CustomMinimumSize = new Vector2(Gfx.TextW(UiTheme.HudWide, Text, fs) + 12 * K, 19 * K);
    }

    public override void _Draw() => CoachDraw.Chip(this, Text, 0, Size.Y / 2, K, Color, Filled);
}

/// <summary>Tone of a written conclusion (colours it in the panel).</summary>
public enum ConclusionTone { Neutral, Good, Warn, Bad }

/// <summary>One paragraph of the coach's written synthesis.</summary>
public sealed record CoachConclusion(string Title, string Body, ConclusionTone Tone);

/// <summary>
/// The written read of the whole profile: where the player stands, the one skill that would move the rank most, what
/// already works, the trend and the sensitivity verdict. It is deliberately sentence-based (not another chart): the
/// screen already shows the numbers, this explains what they mean together.
/// </summary>
public static class CoachConclusions
{
    public static List<CoachConclusion> Build(SkillProfile p)
    {
        bool es = Loc.Spanish;
        var list = new List<CoachConclusion>();
        var rated = p.Skills.Where(Rated).OrderByDescending(r => r.Tier).ToList();
        string Skill(Skill s) => CoachSkills.Local(s);
        string Rank(float t) => CoachRank.LocalName(t);
        string Conf(float c) => es ? c < 0.5f ? "baja" : c < 0.75f ? "media" : "alta" : CoachRank.Confidence(c).ToLowerInvariant();

        if (rated.Count == 0 && !CoachRank.Rated(p.OverallTier))
        {
            list.Add(new CoachConclusion(es ? "EMPIEZA AQUÍ" : "START HERE",
                es ? "El coach todavía no tiene con qué compararte. Juega el plan de hoy (unas 6 series): en cuanto haya cuatro habilidades con confianza media tendrás rango estimado y conclusiones completas."
                   : "The coach has nothing to compare you with yet. Play today's plan (about 6 runs): four skills with medium confidence unlock your estimated rank and the full read.",
                ConclusionTone.Neutral));
            return list;
        }

        // 1. Where the player stands.
        if (CoachRank.Rated(p.OverallTier))
        {
            list.Add(new CoachConclusion(es ? "DÓNDE ESTÁS" : "WHERE YOU ARE",
                es ? $"Rango de puntería {Rank(p.OverallTier)}, con evidencia {Conf(p.OverallConfidence)} sobre {p.RunsAnalyzed} partidas. {rated.Count} de 8 habilidades tienen datos; el resto se desbloquea jugando sus ejercicios."
                   : $"Aim rank {Rank(p.OverallTier)}, with {Conf(p.OverallConfidence)} evidence across {p.RunsAnalyzed} runs. {rated.Count} of 8 skills have data; the rest unlock by playing their drills.",
                ConclusionTone.Neutral));
        }
        else
        {
            int confident = rated.Count(r => r.Confidence >= 0.5f);
            var most = rated.OrderByDescending(r => r.Confidence).First();
            list.Add(new CoachConclusion(es ? "DÓNDE ESTÁS" : "WHERE YOU ARE",
                es ? $"Aún no hay rango global: faltan {Math.Max(0, 4 - confident)} habilidades con confianza media. La que mejor conoces es {Skill(most.Skill)} ({Rank(most.Tier)}, confianza {Conf(most.Confidence)})."
                   : $"No overall rank yet: {Math.Max(0, 4 - confident)} more skill(s) at medium confidence are needed. Your best-known skill is {Skill(most.Skill)} ({Rank(most.Tier)}, {Conf(most.Confidence)} confidence).",
                ConclusionTone.Neutral));
        }

        // 2. The biggest lever, plus the shape of the profile (spiky vs even).
        float reference = p.OverallTier >= -0.5f ? p.OverallTier : rated[rated.Count / 2].Tier;
        var withGap = rated.Where(r => r.Confidence >= 0.3f).Select(r => (R: r, Gap: reference - r.Tier)).ToList();
        var lever = withGap.OrderByDescending(x => x.Gap * Weight(x.R.Skill)).First();
        float spread = rated[0].Tier - rated[^1].Tier;
        string shape = rated.Count < 2 ? ""
            : spread >= 0.8f
                ? (es ? $" Tu perfil es irregular: {Skill(rated[0].Skill)} está {spread:0.0} niveles por encima de {Skill(rated[^1].Skill)}, así que tu techo sube arreglando lo flojo, no puliendo lo bueno."
                      : $" Your profile is spiky: {Skill(rated[0].Skill)} sits {spread:0.0} tiers above {Skill(rated[^1].Skill)}, so fixing the weak side raises your ceiling more than polishing the strong one.")
                : (es ? $" Tu perfil es plano: todo lo valorado está dentro de {MathF.Max(0.1f, spread):0.0} niveles, así que el siguiente salto es subir el nivel medio, no una sola habilidad."
                      : $" Your profile is flat: everything rated sits within {MathF.Max(0.1f, spread):0.0} tiers, so the next jump is raising the average, not one skill.");
        if (lever.Gap >= 0.2f)
        {
            float weight = Weight(lever.R.Skill) * 100f;
            list.Add(new CoachConclusion(es ? "TU MAYOR PALANCA" : "YOUR BIGGEST LEVER",
                es ? $"{Skill(lever.R.Skill)} está en {Rank(lever.R.Tier)}, {lever.Gap:0.0} niveles por debajo de tu referencia, y pesa un {weight:0}% en el rango. {lever.R.Headline}{shape}"
                   : $"{Skill(lever.R.Skill)} is at {Rank(lever.R.Tier)}, {lever.Gap:0.0} tiers below your reference, and carries {weight:0}% of the rank. {lever.R.Headline}{shape}",
                lever.Gap >= 0.6f ? ConclusionTone.Warn : ConclusionTone.Neutral));
        }
        else if (shape.Length > 0)
        {
            list.Add(new CoachConclusion(es ? "TU MAYOR PALANCA" : "YOUR BIGGEST LEVER",
                es ? $"No hay una fuga dominante: ninguna habilidad está más de 0.2 niveles por debajo de tu referencia.{shape}"
                   : $"No dominant leak: no skill is more than 0.2 tiers below your reference.{shape}",
                ConclusionTone.Neutral));
        }

        // 3. What already works.
        var best = rated[0];
        if (CoachRank.Rated(best.Tier) && best.Confidence >= 0.25f)
            list.Add(new CoachConclusion(es ? "LO QUE YA FUNCIONA" : "WHAT ALREADY WORKS",
                es ? $"{Skill(best.Skill)} en {Rank(best.Tier)} es tu base más fiable ({best.Headline}). Es lo que sostiene tu rango mientras trabajas lo demás: no lo descuides."
                   : $"{Skill(best.Skill)} at {Rank(best.Tier)} is your most reliable base ({best.Headline}). It is what holds your rank while you work on the rest, so keep it warm.",
                ConclusionTone.Good));

        // 4. Trend.
        if (p.Trend.Count > 0)
        {
            string span = p.TrendSpan == "week" ? (es ? "en la última semana" : "in the last week") : (es ? "en la segunda mitad de tu histórico" : "over the newer half of your history");
            var up = p.Trend.OrderByDescending(kv => kv.Value).First();
            var down = p.Trend.OrderBy(kv => kv.Value).First();
            string body;
            if (up.Value >= 0.1f || down.Value <= -0.1f)
                body = es
                    ? $"{span[..1].ToUpperInvariant()}{span[1..]}, {Skill(up.Key)} cambia {up.Value:+0.0;-0.0;0.0} niveles y {Skill(down.Key)} {down.Value:+0.0;-0.0;0.0}. " +
                      (up.Value > 0 && down.Value < 0 ? "Ganas y pierdes a la vez: el plan ataca justo la que baja." : up.Value > 0 ? "La dirección es buena: mantén el volumen y no cambies de sensibilidad." : "Algo se está enfriando: dale una serie extra a esa habilidad esta semana.")
                    : $"{span[..1].ToUpperInvariant()}{span[1..]}, {Skill(up.Key)} moved {up.Value:+0.0;-0.0;0.0} tiers and {Skill(down.Key)} {down.Value:+0.0;-0.0;0.0}. " +
                      (up.Value > 0 && down.Value < 0 ? "You gain and lose at once: the plan targets the one going down." : up.Value > 0 ? "The direction is good: keep the volume and don't change sensitivity." : "Something is cooling off: give that skill an extra series this week.");
            else
                body = es ? $"Tus habilidades están estables {span}: ninguna se mueve más de 0.1 niveles. La constancia es buena señal; el plan busca el siguiente escalón."
                          : $"Your skills are stable {span}: none moves more than 0.1 tiers. Consistency is a good sign; the plan is looking for the next step.";
            list.Add(new CoachConclusion(es ? "TENDENCIA" : "TREND", body, up.Value >= 0.1f ? ConclusionTone.Good : ConclusionTone.Neutral));
        }
        else if (p.RunsAnalyzed >= 12)
        {
            list.Add(new CoachConclusion(es ? "TENDENCIA" : "TREND",
                es ? "Todavía no hay dos mitades comparables con datos suficientes; en unas partidas más el coach podrá decir qué sube y qué baja."
                   : "There are not two comparable halves with enough data yet; a few more runs and the coach can say what is rising and what is falling.",
                ConclusionTone.Neutral));
        }

        // 5. Sensitivity.
        if (p.Sens is { RecommendedSens: > 0 } a && a.CurrentSens > 0)
        {
            bool keep = a.Direction == "keep";
            string body = keep
                ? (es ? $"Mantén {a.CurrentSens:0.000} ({a.CurrentCm360:0.0} cm/360): no hay una dirección clara con confianza {Conf(a.Confidence)}. Cambiar por cambiar solo reinicia el aprendizaje."
                      : $"Keep {a.CurrentSens:0.000} ({a.CurrentCm360:0.0} cm/360): there is no clear direction at {Conf(a.Confidence)} confidence. Changing for the sake of it only resets your learning.")
                : (es ? $"{(a.Direction == "lower" ? "Baja" : "Sube")} de {a.CurrentSens:0.000} a {a.RecommendedSens:0.000} ({a.RecommendedCm360:0.0} cm/360), confianza {Conf(a.Confidence)}. Pruébalo antes en CA-VAL-AIM: tus ajustes de Valorant no cambian solos."
                      : $"{(a.Direction == "lower" ? "Lower" : "Raise")} from {a.CurrentSens:0.000} to {a.RecommendedSens:0.000} ({a.RecommendedCm360:0.0} cm/360), {Conf(a.Confidence)} confidence. Try it in CA-VAL-AIM first: your Valorant settings are untouched.");
            list.Add(new CoachConclusion(es ? "SENSIBILIDAD" : "SENSITIVITY", body, keep ? ConclusionTone.Neutral : ConclusionTone.Warn));
        }
        return list;
    }

    static bool Rated(SkillRating r) => r.Tier >= -0.5f && r.Confidence > 0 && !float.IsNaN(r.Tier);

    static float Weight(Skill s) => Assess.SkillWeight.TryGetValue(s, out var w) ? w : 0.1f;
}
