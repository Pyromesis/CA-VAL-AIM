using System.Globalization;
using Godot;
using CaValAim.Core;
using CaValAim.Modes;

namespace CaValAim.UI;

/// <summary>
/// Career / stats, in the same minimal language as the reaction-times screen: tier tabs on top; for the selected
/// tier one row per drill with runs, best, average of the last 10, accuracy, kill/reaction time, best badge and a
/// history line of the last 20 scores.
/// </summary>
public partial class StatsScreen : ScreenBase
{
    protected override bool AnimatedBackdrop => false;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>Remembered across visits within the session.</summary>
    static int selTier = -99;

    // Instantiating every mode factory on each visit cost a visible hitch on entry; instances are read-only here.
    static readonly List<TrainingMode> SharedModes = ModeRegistry.All.Select(f => f()).ToList();
    readonly List<TrainingMode> modes = SharedModes;
    readonly List<StatsTierTab> tabs = new();
    VBoxContainer? table;
    DrawBox? summary;

    /// <summary>Column layout as fractions of the row width: mode, runs, best, avg10, accuracy, kill/react, badge, sparkline.</summary>
    internal static readonly float[] Cols = { 0f, 0.235f, 0.305f, 0.39f, 0.48f, 0.565f, 0.665f, 0.82f };
    static bool Narrow => DisplayServer.WindowGetSize().X < 1280;
    internal static string[] Heads => Loc.Spanish
        ? Narrow
            ? new[] { "EJERCICIO", "PART.", "MEJOR", "MEDIA · 10", "PRECISIÓN", "BAJA / REAC.", "INSIGNIA", "ÚLT. 20" }
            : new[] { "EJERCICIO", "PARTIDAS", "MEJOR", "MEDIA · ÚLTIMAS 10", "PRECISIÓN", "BAJA / REACCIÓN", "MEJOR INSIGNIA", "ÚLTIMAS 20 PARTIDAS" }
        : Narrow
            ? new[] { "DRILL", "RUNS", "BEST", "AVG · 10", "ACCURACY", "KILL / REACT", "BADGE", "LAST 20" }
            : new[] { "DRILL", "RUNS", "BEST", "AVG · LAST 10", "ACCURACY", "KILL / REACT", "BEST BADGE", "LAST 20 RUNS" };

    static string L(string en, string es) => Loc.Spanish ? es : en;

    protected override void Build()
    {
        float k = K;
        tabs.Clear();
        if (selTier == -99) selTier = Main.I.Tier;
        bool legacy = Main.I.Stats.Runs.Any(r => r.Tier < 0);
        if (selTier < 0 && !legacy) selTier = Main.I.Tier;

        var vp = GetViewportRect().Size;
        float side = Mathf.Clamp(vp.X * 0.05f, 28 * k, 112 * k);
        AddChild(new MinimalBackdrop());
        var page = Margins(VBox(0), side, 44 * k, side, 30 * k);
        page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(page);
        var col = (VBoxContainer)page.GetChild(0);

        var head = HBox(0);
        var back = new MLink { K = k, Label = L("← MENU", "← MENÚ"), Px = 12.5f, Delay = 0.02f };
        back.Pressed += Main.I.ShowMenu;
        head.AddChild(back);
        head.AddChild(Expander());
        var react = new MLink
        {
            K = k, Label = L("REACTION TIMES →", "TIEMPOS DE REACCIÓN →"), Px = 12.5f, Delay = 0.05f,
            TooltipText = L("Your reaction times by category: visual, audio, peripheral, choice and flick",
                            "Tus tiempos de reacción por categoría: visual, auditiva, periférica, elección y flick"),
        };
        react.Pressed += Main.I.ShowReactionStats;
        head.AddChild(react);
        col.AddChild(head);
        col.AddChild(Spacer(0, 40 * k));

        col.AddChild(new MText { K = k, Text = L("STATS", "ESTADÍSTICAS"), Font = UiTheme.HudWide, Px = 11.5f, Color = UiTheme.Faint, Delay = 0.08f });
        col.AddChild(Spacer(0, 6 * k));
        col.AddChild(new MText { K = k, Text = L("Career", "Trayectoria"), Font = UiTheme.Light, Px = 56, Delay = 0.12f });
        col.AddChild(Spacer(0, 6 * k));
        col.AddChild(new MText
        {
            K = k, Font = UiTheme.Body, Px = 15, Color = UiTheme.Dim, Delay = 0.16f,
            Text = L("Your runs per drill and tier. Scores are only comparable within a tier.",
                     "Tus partidas por ejercicio y nivel. Las puntuaciones solo son comparables dentro de un nivel."),
        });
        col.AddChild(Spacer(0, 22 * k));

        // totals: plain numbers over faint labels, like the reaction screen's quiet figures
        summary = new DrawBox { OnDraw = DrawSummary, CustomMinimumSize = new Vector2(0, 52 * k) };
        col.AddChild(summary);
        col.AddChild(Spacer(0, 10 * k));

        // tier tabs: recoloured text with an accent underline on the selected one (no boxes)
        var tabRow = HBox(28 * k);
        foreach (var t in Difficulty.Tiers) AddTab(tabRow, t.Id, t.Name.ToUpperInvariant(), t.Ranks);
        if (legacy) AddTab(tabRow, -1, "LEGACY", L("old Easy/Normal/Hard runs", "partidas antiguas Fácil/Normal/Difícil"));
        col.AddChild(tabRow);
        col.AddChild(Spacer(0, 20 * k));

        col.AddChild(new StatsHeaderRow { K = k, CustomMinimumSize = new Vector2(0, 26 * k) });
        col.AddChild(new MRule { Delay = 0.2f });
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        col.AddChild(scroll);
        table = VBox(0);
        table.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(table);
        FillTable();
    }

    void AddTab(HBoxContainer row, int tier, string name, string sub)
    {
        int runs = Main.I.Stats.Runs.Count(r => tier < 0 ? r.Tier < 0 : r.Tier == tier);
        bool narrow = GetViewportRect().Size.X < 1280;
        string runText = Loc.Spanish ? SensLabText.Runs(runs) : $"{runs} run{(runs == 1 ? "" : "s")}";
        // Five tabs with a full rank range plus a run count overflow 1024 px. Keep the range (the tab's identity) and
        // move the count into the tooltip until there is room for it.
        if (narrow && tier < 0) sub = Loc.Spanish ? "Fácil/Normal/Difícil" : "Easy/Normal/Hard";
        string subLine = narrow ? sub : $"{sub} · {runText}";
        var b = new StatsTierTab
        {
            K = K, Label = name, Sub = subLine, IsSel = selTier == tier,
            Delay = 0.18f + tabs.Count * Mn.Stagger,
            CustomMinimumSize = new Vector2(0, 52 * K), SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = $"{name} · {sub} · {runText}",
        };
        b.Pressed += () =>
        {
            selTier = tier;
            foreach (var t in tabs) t.SetSel(t == b);
            FillTable();
            summary?.QueueRedraw();
        };
        tabs.Add(b);
        row.AddChild(b);
    }

    void FillTable()
    {
        if (table == null) return;
        foreach (var c in table.GetChildren()) { table.RemoveChild(c); c.QueueFree(); }
        // Group once per fill instead of rescanning every run for every row.
        var byKey = new Dictionary<string, List<RunRecord>>(StringComparer.Ordinal);
        foreach (var r in Main.I.Stats.Runs)
        {
            if (selTier < 0 ? r.Tier >= 0 : r.Tier != selTier) continue;
            if (!byKey.TryGetValue(r.Mode ?? "", out var l)) byKey[r.Mode ?? ""] = l = new List<RunRecord>();
            l.Add(r);
        }
        int i = 0;
        foreach (var (m, label) in Rows())
        {
            var runs = byKey.TryGetValue(m.Key, out var l) ? l : new List<RunRecord>();
            table.AddChild(new StatsRow(m, runs) { Label = label, K = K, Legacy = selTier < 0, Stripe = i++ % 2 == 0, CustomMinimumSize = new Vector2(0, 64 * K) });
        }
    }

    /// <summary>
    /// One row per drill. Drills with per-agent variants (<see cref="ModeRegistry.WithArg"/>: "flashpeek:skye", "anchor:killjoy",
    /// "chamber:tdf") get a row per variant ever played ("FLASH &amp; PEEK · SKYE"); one with a plain version (Site Anchor) keeps
    /// its own row too, and one without any runs yet shows a single row.
    /// </summary>
    IEnumerable<(TrainingMode Mode, string? Label)> Rows()
    {
        var played = Main.I.Stats.Runs.Select(r => r.Mode ?? "").Where(k => k.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var m in modes)
        {
            int c = m.Key.IndexOf(':');
            string b = c > 0 ? m.Key[..c] : m.Key;
            if (!ModeRegistry.WithArg.ContainsKey(b)) { yield return (m, null); continue; }
            var variants = played.Where(k => k.Length > b.Length + 1 && k.StartsWith(b + ":", StringComparison.OrdinalIgnoreCase))
                .Select(k => (Key: k, Arg: Agents.AgentRoster.ArgName(k[(b.Length + 1)..]))).OrderBy(v => v.Arg, StringComparer.OrdinalIgnoreCase).ToList();
            bool plain = c < 0;
            if (plain || variants.Count == 0) yield return (m, null);
            foreach (var (key, arg) in variants)
            {
                TrainingMode v;
                try { v = ModeRegistry.Find(key)?.Invoke() ?? m; } catch { v = m; }
                if (v.Key != key) continue; // the drill no longer knows this argument
                yield return (v, $"{v.Name} · {arg}");
            }
        }
    }

    void DrawSummary(DrawBox d)
    {
        float k = K;
        var all = Main.I.Stats.Runs;
        int atTier = all.Count(r => selTier < 0 ? r.Tier < 0 : r.Tier == selTier);
        int badges = all.Where(r => r.Badge >= 0).Select(r => r.Badge).DefaultIfEmpty(-1).Max();
        (string L, string V, Color C)[] items =
        {
            (Loc.Spanish ? "TOTAL PARTIDAS" : "TOTAL RUNS", Loc.Score(all.Count), UiTheme.Text),
            (Loc.Spanish ? "A ESTE NIVEL" : "AT THIS TIER", Loc.Score(atTier), UiTheme.Text),
            (Loc.Spanish ? "MEJOR INSIGNIA" : "BEST BADGE", badges >= 0 ? Difficulty.Tiers[badges].Name.ToUpperInvariant() : "—", UiTheme.TierColor(badges)),
        };
        float cw = d.Size.X / items.Length, cy = d.Size.Y / 2;
        int vs = UiTheme.Fs(24, k), ls = UiTheme.Fs(10.5f, k);
        for (int i = 0; i < items.Length; i++)
        {
            float cx = cw * (i + 0.5f);
            Gfx.TextC(d, UiTheme.Hud, items[i].V, cx, Gfx.Mid(cy - 11 * k, vs), vs, items[i].C);
            Gfx.TextC(d, UiTheme.HudWide, items[i].L, cx, Gfx.Mid(cy + 15 * k, ls), ls, UiTheme.Faint);
        }
    }

    /// <summary>Minimal tier tab: bright name, faint rank range underneath, accent underline when selected.</summary>
    public partial class StatsTierTab : MButtonBase
    {
        public string Label = "";
        public string Sub = "";
        public bool IsSel;
        public void SetSel(bool v) { IsSel = v; QueueRedraw(); }

        public override void _Draw()
        {
            if (!BeginDraw()) return;
            float k = K, w = Size.X, hgt = Size.Y;
            if (Hover > 0.01f) DrawRect(new Rect2(0, hgt * (0.5f - 0.3f * Hover), Mathf.Max(1.5f, 2 * k), hgt * 0.6f * Hover), Mn.A(UiTheme.Accent, Hover));
            int ns = UiTheme.Fs(15, k), ss = UiTheme.Fs(11.5f, k);
            var col = IsSel ? UiTheme.Text : UiTheme.Dim.Lerp(UiTheme.Text, Hover);
            float x0 = 14 * k + 6 * k * Hover;
            DrawString(UiTheme.HudWide, new Vector2(x0, Gfx.Mid(hgt * 0.5f - 11 * k, ns)), Label, HorizontalAlignment.Left, -1, ns, col);
            DrawString(UiTheme.Body, new Vector2(x0, Gfx.Mid(hgt * 0.5f + 13 * k, ss)), Sub, HorizontalAlignment.Left, -1, ss, UiTheme.Faint);
            float line = IsSel ? 1f : Hover;
            if (line > 0.01f)
                DrawRect(new Rect2(x0, hgt - Mathf.Max(1.5f, 2 * k), (w - x0 - 8 * k) * line, Mathf.Max(1.5f, 2 * k)),
                    Mn.A(UiTheme.Accent, IsSel ? 0.9f : 0.55f * line));
        }
    }
}

/// <summary>Column captions of the stats table, in the reaction screen's faint small-cap style.</summary>
public partial class StatsHeaderRow : Control
{
    public float K = 1f;
    float t;
    public StatsHeaderRow() => MouseFilter = MouseFilterEnum.Ignore;
    public override void _Process(double delta) { if (t < 1.2f) { t += (float)delta; QueueRedraw(); } }

    public override void _Draw()
    {
        float r = Mn.Reveal(t, 0.18f);
        float k = K, w = Size.X;
        int fs = UiTheme.Fs(10.5f, k);
        var heads = StatsScreen.Heads;
        for (int i = 0; i < heads.Length; i++)
        {
            float x = w * StatsScreen.Cols[i] + (i == 0 ? 14 * k : 0);
            float cw = (i + 1 < StatsScreen.Cols.Length ? StatsScreen.Cols[i + 1] : 1f) * w - StatsScreen.Cols[i] * w - 8 * k;
            Gfx.TextFit(this, UiTheme.HudWide, heads[i], x, Gfx.Mid(Size.Y / 2, fs), fs, Mn.A(UiTheme.Faint, r), cw);
        }
    }
}

/// <summary>One drill's stats at the selected tier (values precomputed; drawn in code).</summary>
public partial class StatsRow : Control
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly TrainingMode mode;
    readonly int runs, badge;
    readonly string best = "—", avg10 = "—", acc = "—", kill = "—";
    readonly List<float> spark;
    public float K = 1f;
    public bool Stripe;
    /// <summary>Old Easy/Normal/Hard runs were never rated.</summary>
    public bool Legacy;
    /// <summary>Row title instead of the drill name (per-agent variants: "Flash &amp; Peek · Skye").</summary>
    public string? Label;
    float hover;

    bool hoverWanted;

    public StatsRow(TrainingMode m, List<RunRecord> list)
    {
        mode = m;
        MouseFilter = MouseFilterEnum.Pass;
        // Signal-driven hover: with ~130 rows polling the mouse in _Process, just opening Stats burned a
        // visible share of every frame. Processing only runs while the hover value is animating.
        MouseEntered += () => { hoverWanted = true; SetProcess(true); };
        MouseExited += () => { hoverWanted = false; SetProcess(true); };
        SetProcess(false);
        runs = list.Count;
        badge = list.Select(r => r.Badge).DefaultIfEmpty(-1).Max();
        spark = list.TakeLast(20).Select(r => (float)r.Score).ToList();
        if (runs == 0) return;
        var last10 = list.TakeLast(10).ToList();
        best = Loc.Score(list.Max(r => r.Score));
        avg10 = Loc.Score((long)Math.Round(last10.Average(r => r.Score)));
        var accs = last10.Where(r => r.Accuracy >= 0).ToList();
        if (accs.Count > 0) acc = Loc.Numeric($"{accs.Average(r => r.Accuracy) * 100:0.0}%");
        var kt = last10.Where(r => r.AvgKillMs > 0).ToList();
        if (kt.Count > 0) kill = $"{kt.Average(r => r.AvgKillMs):0} ms";
    }

    public override void _Process(double delta)
    {
        float t = hoverWanted ? 1f : 0f;
        hover = Mathf.MoveToward(hover, t, (float)delta * 8f);
        QueueRedraw();
        if (hover == t) SetProcess(false);
    }

    public override void _Draw()
    {
        float k = K, w = Size.X, hgt = Size.Y, cy = hgt * 0.42f;
        if (hover > 0.01f) DrawRect(new Rect2(0, 0, w, hgt), new Color(1, 1, 1, 0.03f * hover));
        DrawRect(new Rect2(0, hgt * (0.5f - 0.3f * hover), Mathf.Max(1.5f, 2 * k), hgt * 0.6f * hover), Mn.A(UiTheme.Accent, hover));
        DrawRect(new Rect2(0, hgt - 1, w, 1), UiTheme.Line);
        float X(int c) => w * StatsScreen.Cols[c];
        float ColW(int c) => (c + 1 < StatsScreen.Cols.Length ? StatsScreen.Cols[c + 1] : 1f) * w - StatsScreen.Cols[c] * w - 10 * k;

        int ns = UiTheme.Fs(22, k), cs = UiTheme.Fs(11, k), vs = UiTheme.Fs(22, k);
        float x0 = 14 * k + 6 * k * hover;
        Gfx.TextFit(this, UiTheme.Light, (Label ?? mode.Name).ToUpperInvariant(), x0, Gfx.Mid(cy - 8 * k, ns), ns, UiTheme.Text, ColW(0));
        Gfx.Text(this, UiTheme.HudWide, mode.Category.ToUpperInvariant(), x0, Gfx.Mid(cy + 13 * k, cs), cs, UiTheme.Faint);

        if (runs == 0)
        {
            int fs = UiTheme.Fs(15, k);
            Gfx.Text(this, UiTheme.Body, Loc.Spanish ? "Aún no jugado en este nivel" : "Not played at this tier yet", X(1), Gfx.Mid(cy, fs), fs, UiTheme.Faint);
            return;
        }
        Gfx.Text(this, UiTheme.Hud, Loc.Score(runs), X(1), Gfx.Mid(cy, vs), vs, UiTheme.TextSoft);
        Gfx.Text(this, UiTheme.Hud, best, X(2), Gfx.Mid(cy, vs), vs, UiTheme.Text);
        Gfx.Text(this, UiTheme.Hud, avg10, X(3), Gfx.Mid(cy, vs), vs, UiTheme.TextSoft);
        Gfx.Text(this, UiTheme.Hud, acc, X(4), Gfx.Mid(cy, vs), vs, UiTheme.TextSoft);
        Gfx.Text(this, UiTheme.Hud, kill, X(5), Gfx.Mid(cy, vs), vs, UiTheme.TextSoft);

        float er = 12 * k;
        RankEmblem.Draw(this, new Vector2(X(6) + er, cy), er, badge, badge >= 0 ? 1f : 0.6f);
        int bs = UiTheme.Fs(14, k);
        string badgeText = badge >= 0 ? Difficulty.Tiers[badge].Name.ToUpperInvariant()
            : Legacy ? (Loc.Spanish ? "SIN VALORAR" : "NOT RATED")
            : (Loc.Spanish ? "BAJO NOVATO" : "BELOW ROOKIE");
        Gfx.TextFit(this, UiTheme.HudWide, badgeText, X(6) + er * 2 + 8 * k, Gfx.Mid(cy, bs), bs,
            UiTheme.TierColor(badge), ColW(6) - er * 2 - 8 * k);

        DrawHistory(new Rect2(X(7), hgt * 0.22f, w - X(7) - 14 * k, hgt * 0.5f));
    }

    /// <summary>Last scores as a quiet line (higher is better here); the best run is a dot in the accent.</summary>
    void DrawHistory(Rect2 r)
    {
        float k = K;
        DrawRect(new Rect2(r.Position.X, r.End.Y, r.Size.X, 1), new Color(1, 1, 1, 0.06f));
        if (spark.Count == 0) return;
        float lo = spark.Min(), hi = spark.Max(), span = Mathf.Max(8f, hi - lo);
        Vector2 P(int i) => new(spark.Count == 1 ? r.GetCenter().X : r.Position.X + i * r.Size.X / (spark.Count - 1),
                                r.End.Y - (spark[i] - lo) / span * r.Size.Y);
        for (int i = 1; i < spark.Count; i++) DrawLine(P(i - 1), P(i), Mn.A(UiTheme.TextSoft, 0.8f), Mathf.Max(1.2f, 1.5f * k), true);
        int best = spark.IndexOf(hi);
        DrawCircle(P(best), 3.2f * k, UiTheme.Accent);
        DrawCircle(P(spark.Count - 1), 2.4f * k, UiTheme.Text);
    }
}
