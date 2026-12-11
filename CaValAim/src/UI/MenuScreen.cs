using System.Globalization;
using Godot;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Maps;
using CaValAim.Modes;

namespace CaValAim.UI;

/// <summary>
/// Main menu with training actions and a drill library on the left, and separate
/// setup and Deathmatch tabs on the right.
/// </summary>
public partial class MenuScreen : ScreenBase
{
    /// <summary>Category of the per-agent drills: listed on the Agents screen, not in the menu library.</summary>
    public const string AgentsCategory = "Agents";

    /// <summary>The generic aim-only mode ("other games" in the menu's Games selector).</summary>
    static bool AimOnlyNow => Main.I?.AimOnly == true;

    // Instantiating every mode factory on each menu visit hitched every return to the menu; instances are
    // read-only library metadata (the factories themselves stay shared), so build the full list once.
    static readonly List<(Func<TrainingMode> Make, TrainingMode Info)> SharedModes =
        ModeRegistry.All.Select(f => (Make: f, Info: f())).Where(m => m.Info.Category != AgentsCategory).ToList();

    readonly List<(Func<TrainingMode> Make, TrainingMode Info)> modes =
        SharedModes.Where(m => !AimOnlyNow || TrainingCatalog.IsAimOnly(m.Info)).ToList();
    readonly List<(MDrillRow Row, TrainingMode Info, string Category, string Section, string Description, string SearchText)> rows = new();
    readonly Dictionary<(string Mode, int Tier), int> bests = new();
    readonly HashSet<string> playedModes = new();
    MMapSelector? mapSel;
    MWeaponSelector? weaponSel;
    OptionButton? categoryTabs;
    LineEdit? searchBox;
    Label? noResults;
    /// <summary>"ALL" or one of the drill categories: only that category's drills are listed. Static, so returning from a
    /// drill (the menu screen is rebuilt) lands on the same library tab.</summary>
    static string catFilter = "ALL";
    static string taskQuery = "";
    SessionSummary summary;
    GridContainer? grid;
    MText? tierNote, dmNote, subLine;
    int gridColumns = 3;
    static int setupTab;

    protected override bool AnimatedBackdrop => false;

    /// <summary>Esc closes pop-ups, then clears the library search/category; the menu itself stays open (Quit is a link).</summary>
    protected override void Back()
    {
        if (weaponSel?.IsOpen == true) { weaponSel.Close(); return; }
        if (mapSel?.IsOpen == true) { mapSel.Close(); return; }
        if (taskQuery.Length > 0) { SetSearch(""); return; }
        if (catFilter != "ALL")
        {
            catFilter = "ALL";
            if (categoryTabs != null) categoryTabs.Selected = 0;
            FillGrid();
            return;
        }
        searchBox?.ReleaseFocus();
    }

    public override void _Input(InputEvent e)
    {
        // LineEdit consumes ui_cancel while editing; handle Escape before GUI input so Back() can clear the filters.
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }
            && searchBox?.IsEditing() == true && !LibraryCovered())
        {
            GetViewport().SetInputAsHandled();
            Back();
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } key && searchBox != null && !key.AltPressed)
        {
            bool find = key.Keycode == Key.F && key.CtrlPressed;
            bool slash = key.Keycode == Key.Slash && !key.CtrlPressed && (!searchBox.HasFocus() || !searchBox.IsEditing());
            if ((find || slash) && !LibraryCovered())
            {
                searchBox.GrabFocus();
                if (!searchBox.IsEditing()) searchBox.Edit();
                searchBox.SelectAll();
                searchBox.CaretColumn = searchBox.Text.Length;
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        base._UnhandledKeyInput(e);
    }

    bool LibraryCovered() => GetChildren().Any(c => c is DrillPreview or MapPickerOverlay or MWeaponPicker
        or BugReportPanel or WhatsNewPanel or UpdatesPromptPanel or UpdateOfferPanel);

    VBoxContainer? bannerSlot;
    int bannerRev = -1;

    protected override void Build()
    {
        rows.Clear();
        bests.Clear();
        playedModes.Clear();
        if (Main.I.Dev && CmdLine.DevAfter("--menu-search") is { } devQuery) taskQuery = devQuery;
        mapSel = null;
        weaponSel = null;
        categoryTabs = null;
        searchBox = null;
        noResults = null;
        grid = null;
        coachHint = null; coachHintDone = false;
        summary = SessionSummary.From(Main.I.Stats.Runs);
        foreach (var run in Main.I.Stats.Runs)
        {
            playedModes.Add(run.Mode);
            var key = (run.Mode, run.Tier);
            if (!bests.TryGetValue(key, out int best) || run.Score > best) bests[key] = run.Score;
        }
        // Dev-only: "--menu-filter aim|valorant|..." opens the menu on that category (layout screenshots).
        if (Main.I.Dev && CmdLine.DevAfter("--menu-filter") is { } mf)
            catFilter = Categories().FirstOrDefault(c => c.Equals(mf, StringComparison.OrdinalIgnoreCase)) ?? "ALL";
        float k = K;
        var vp = GetViewportRect().Size;
        float side = Mathf.Clamp(vp.X * 0.05f, 28 * k, 112 * k);

        AddChild(new MenuBackdrop());

        var page = Margins(VBox(0), side, 28 * k, side, 16 * k);
        page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(page);
        var col = (VBoxContainer)page.GetChild(0);

        col.AddChild(Header());

        // "CA-VAL-AIM X is available / downloading / ready" strip (filled when the background update check answers)
        bannerSlot = VBox(0);
        col.AddChild(bannerSlot);
        bannerRev = -1;
        banner = null;
        RefreshBanner();

        // first-launch panels, one at a time: "What's new" first, then the updates opt-in
        if (WhatsNew.Pending is { } notes)
            AddChild(new WhatsNewPanel(notes, k, CloseWhatsNew));
        else if (UpdatesPrompt.Pending)
            AddChild(new UpdatesPromptPanel(k, AnswerUpdatesPrompt));

        col.AddChild(Spacer(0, 22 * k));

        var body = HBox(Mathf.Clamp(vp.X * 0.035f, 28 * k, 80 * k));
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(body);

        var left = VBox(0);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(left);
        float rightW = Mathf.Clamp(vp.X * 0.25f, 360 * k, 460 * k);
        var right = VBox(0);
        right.CustomMinimumSize = new Vector2(rightW, 0);
        var console = new PanelContainer { CustomMinimumSize = new Vector2(rightW, 0) };
        var shell = new StyleBoxFlat
        {
            BgColor = new Color("#141a22e8"), BorderColor = new Color("#364454"),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
        };
        shell.ContentMarginLeft = shell.ContentMarginRight = 20 * k;
        shell.ContentMarginTop = shell.ContentMarginBottom = 18 * k;
        console.AddThemeStyleboxOverride("panel", shell);
        console.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        right.CustomMinimumSize = Vector2.Zero;
        console.AddChild(right);
        body.AddChild(console);

        float leftW = vp.X - side * 2 - rightW - body.GetThemeConstant("separation");
        gridColumns = leftW >= 1050 * k ? 3 : leftW >= 640 * k ? 2 : 1;
        BuildLeft(left);
        BuildRight(right);

        col.AddChild(Spacer(0, 18 * k));
        col.AddChild(new MRule { Delay = 0.5f });
        col.AddChild(Spacer(0, 12 * k));
        col.AddChild(Footer());
    }

    static string L(string en, string es) => Loc.Spanish ? es : en;

    IEnumerable<string> Categories() => new[] { "ALL" }.Concat(TrainingCatalog.Sections.Where(s => !AimOnlyNow || s != "Tactical"));

    // ---------------- header ----------------

    Control Header()
    {
        float k = K;
        var h = HBox(0);
        h.CustomMinimumSize = new Vector2(0, 34 * k);
        h.AddChild(new Wordmark { K = k, CustomMinimumSize = new Vector2(220 * k, 34 * k) });
        h.AddChild(Expander());
        var nav = HBox(22 * k);
        nav.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(nav);
        float d = 0.06f;
        void Link(string label, Action go, string tip)
        {
            var l = new MLink { K = k, Label = label, Px = 12.5f, Delay = d, TooltipText = tip };
            l.Pressed += go;
            nav.AddChild(l);
            d += Mn.Stagger;
        }
        Link(L("SETTINGS", "AJUSTES"), Main.I.ShowSettings, L("Sensitivity, crosshair, graphics and audio", "Sensibilidad, mira, gráficos y sonido"));
        Link(L("QUIT", "SALIR"), Main.I.Quit, L("Close CA-VAL-AIM", "Cerrar CA-VAL-AIM"));
        return h;
    }

    /// <summary>The wordmark: CA · VAL · AIM in tracked light caps, the middle word in the accent, a short rule under it
    /// that draws in once.</summary>
    public partial class Wordmark : Control
    {
        public float K = 1f;
        float t;

        public Wordmark() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Process(double delta)
        {
            if (t > 1.4f) return;
            t += (float)delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            float k = K, r = Mn.Reveal(t, 0f);
            int fs = UiTheme.Fs(17, k);
            float y = Gfx.Mid(Size.Y / 2 - 3 * k, fs) + (1 - r) * 6 * k;
            float x = 0;
            var f = UiTheme.LightWide;
            void Part(string s, Color c)
            {
                DrawString(f, new Vector2(x, y), s, HorizontalAlignment.Left, -1, fs, Mn.A(c, r));
                x += Gfx.RawW(f, s, fs);
            }
            Part("CA", UiTheme.Text);
            Part("-", UiTheme.Faint);
            Part("VAL", UiTheme.Accent);
            Part("-", UiTheme.Faint);
            Part("AIM", UiTheme.Text);
            float line = Gfx.EaseInOut(Mathf.Clamp((t - 0.25f) / 0.8f, 0, 1));
            DrawRect(new Rect2(0, Size.Y - 3 * k, 22 * k * line, Mathf.Max(1, 1.5f * k)), Mn.A(UiTheme.Accent, line));
        }
    }

    // ---------------- left: greeting, Lock-In, library ----------------

    void BuildLeft(VBoxContainer left)
    {
        float k = K;
        string kicker = summary.Streak > 1
            ? (Loc.Spanish ? $"RACHA DE {summary.Streak} DÍAS" : $"{summary.Streak}-DAY STREAK")
            : L("READY WHEN YOU ARE", "LISTO CUANDO QUIERAS");
        left.AddChild(new MText { K = k, Text = kicker, Font = UiTheme.HudWide, Px = 11.5f, Color = UiTheme.Faint, Delay = 0.08f });
        left.AddChild(Spacer(0, 6 * k));
        left.AddChild(new MText { K = k, Text = L("Training", "Entrenamiento"), Font = UiTheme.Light, Px = 52, Color = UiTheme.Text, Delay = 0.12f });
        left.AddChild(Spacer(0, 6 * k));
        subLine = new MText { K = k, Text = SubText(), Font = UiTheme.Body, Px = 15.5f, Color = UiTheme.Dim, Delay = 0.18f };
        left.AddChild(subLine);
        left.AddChild(Spacer(0, 4 * k));

        coachHint = new MLink { K = k, Font = UiTheme.Body, Px = 14, Arrow = true, Delay = 0.22f, Visible = false, TooltipText = "Open the aim coach", Label = " " };
        coachHint.Pressed += Main.I.ShowProfile;
        left.AddChild(coachHint);
        UpdateCoachHint();

        // Games selector: VALORANT shows the full library; OTHER GAMES hides everything Valorant-specific
        // (tactical/movement/utility/agent content, maps, deathmatch) and lists only generic aim drills.
        // Big buttons on purpose: the active game is a solid accent pill, the other a hairline box.
        left.AddChild(Caption(L("GAMES", "JUEGOS"), 0.2f));
        var gamesRow = HBox(10 * k);
        void GameButton(string label, string gameId, bool selected, string tip)
        {
            var b = new VButton
            {
                Kind = selected ? VButton.Look.Primary : VButton.Look.Secondary,
                K = k, Label = label, FontPx = 15,
                CustomMinimumSize = new Vector2(176 * k, 48 * k),
                SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = tip,
            };
            b.Pressed += () =>
            {
                Main.I.Settings.TrainingGame = gameId;
                Main.I.Settings.Save();
                Main.I.ShowMenu();
            };
            gamesRow.AddChild(b);
        }
        GameButton("VALORANT", "valorant", !AimOnlyNow,
            L("Full library: aim, Valorant execution, agents and deathmatch", "Biblioteca completa: aim, ejecución en Valorant, agentes y deathmatch"));
        GameButton(L("OTHER GAMES", "OTROS JUEGOS"), "other", AimOnlyNow,
            L("Generic aim only: flicking, tracking, micro and reflex — no VALORANT content, no movement drills",
                "Solo aim genérico: flicks, tracking, micro y reflejos, sin contenido de VALORANT ni ejercicios de movimiento"));
        left.AddChild(gamesRow);
        left.AddChild(Spacer(0, 4 * k));

        left.AddChild(Spacer(0, 14 * k));
        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", (int)(12 * k));
        actions.AddThemeConstantOverride("v_separation", (int)(8 * k));
        void ActionButton(string label, Action run, bool primary, string tip)
        {
            var button = new MAction
            {
                K = k, Label = label, Primary = primary, SweepHighlight = primary, Px = 13.5f, Delay = 0.24f,
                CustomMinimumSize = new Vector2(Gfx.TextW(UiTheme.HudWide, label, UiTheme.Fs(13.5f, k)) + 72 * k, 44 * k),
                TooltipText = tip,
            };
            button.Pressed += run;
            actions.AddChild(button);
        }
        ActionButton(L("GUIDED PRACTICE", "PRÁCTICA GUIADA"), Main.I.ShowPractice, true,
            L("Coach feedback between rounds", "Correcciones del coach entre rondas"));
        if (!AimOnlyNow)
            ActionButton(L("START LOCK-IN", "CALENTAMIENTO"), Main.I.ShowLockIn, false,
                L("A 12-minute warmup before ranked", "Calentamiento de 12 minutos antes de competitiva"));
        ActionButton(L("ACADEMY", "ACADEMIA"), Main.I.ShowAcademy, false,
            L("Aim techniques step by step, a drill for each and credited video guides", "Técnicas de aim paso a paso, un ejercicio para cada una y guías en vídeo con sus autores"));
        if (!AimOnlyNow)
            ActionButton(L("MECHANICS", "MECÁNICAS"), Main.I.ShowMechanics, false,
                L("Counter-strafe, peeks, angle clearing, firing and reaction with measurable drills", "Counter-strafe, peeks, limpieza de ángulos, disparo y reacción con ejercicios medibles"));
        left.AddChild(actions);

        // One click back into the last drill played (same tier, map and settings), without the preview.
        if (!string.IsNullOrEmpty(summary.LastMode) && modes.Any(m => m.Info.Key == summary.LastMode) && ModeRegistry.Find(summary.LastMode) is { } again)
        {
            left.AddChild(Spacer(0, 10 * k));
            var link = new MLink
            {
                K = k, Font = UiTheme.Body, Px = 14, Arrow = true, Delay = 0.3f, SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
                Label = (Loc.Spanish ? "Otra vez: " : "Again: ") + LastModeLabel(),
                TooltipText = L("Play your last drill again straight away", "Vuelve a jugar tu último ejercicio directamente"),
            };
            link.Pressed += () => Main.I.StartMode(again);
            left.AddChild(link);
        }

        left.AddChild(Spacer(0, 12 * k));
        var shortcuts = new HFlowContainer();
        shortcuts.AddThemeConstantOverride("h_separation", (int)(18 * k));
        void Shortcut(string label, Action go)
        {
            var link = new MLink { K = k, Label = label, Px = 12f, Delay = 0.29f };
            link.Pressed += go;
            shortcuts.AddChild(link);
        }
        if (!AimOnlyNow) Shortcut(L("ROUTINES", "RUTINAS"), Main.I.ShowRoutines);
        Shortcut(L("PLAYLISTS", "LISTAS"), Main.I.ShowPlaylists);
        Shortcut(L("TASK STUDIO", "CREAR TAREAS"), Main.I.ShowTaskStudio);
        Shortcut(L("FAVORITES", "FAVORITOS"), () => Main.I.ShowScreen(new FavoritesScreen()));
        if (!AimOnlyNow) Shortcut(L("AGENTS", "AGENTES"), Main.I.ShowAgents);
        Shortcut("COACH", Main.I.ShowProfile);
        Shortcut(L("SENSITIVITY", "SENSIBILIDAD"), Main.I.ShowSensitivity);
        Shortcut(L("CONVERTER", "CONVERTIDOR"), Main.I.ShowSensitivityConverter);
        Shortcut(L("STATS", "ESTADÍSTICAS"), Main.I.ShowStats);
        left.AddChild(shortcuts);

        left.AddChild(Spacer(0, 14 * k));
        left.AddChild(Caption(L("DRILL LIBRARY", "BIBLIOTECA DE EJERCICIOS"), 0.32f));
        var cats = Categories().ToList();
        if (!cats.Contains(catFilter)) catFilter = "ALL";
        var tabs = categoryTabs = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 38 * k) };
        foreach (string category in cats)
        {
            int count = modes.Count(m => category == "ALL" || TrainingCatalog.SectionOf(m.Info) == category);
            tabs.AddItem($"{(category == "ALL" ? L("All exercises", "Todos los ejercicios") : TrainingCatalog.SectionName(category))} · {count}");
        }
        tabs.Selected = cats.IndexOf(catFilter);
        tabs.ItemSelected += i => { catFilter = cats[(int)i]; FillGrid(); };
        left.AddChild(tabs);
        searchBox = TaskSearch.Create(k, taskQuery, SetSearch);
        searchBox.TooltipText = L("Ctrl+F or / to search · Enter opens the first result · Esc clears the filters",
            "Ctrl+F o / para buscar · Intro abre el primer resultado · Esc limpia los filtros");
        searchBox.TextSubmitted += _ => OpenFirstVisible();
        left.AddChild(searchBox);
        left.AddChild(Spacer(0, 8 * k));
        left.AddChild(new MRule { Delay = 0.36f });

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        left.AddChild(scroll);
        grid = new GridContainer { Columns = gridColumns, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", (int)(26 * k));
        grid.AddThemeConstantOverride("v_separation", 0);
        scroll.AddChild(grid);
        FillGrid(0.38f);
    }

    string SubText()
    {
        string map = MapSelector.NameOf(Main.I.MapKey);
        string map2 = map.Length > 1 ? map[0] + map[1..].ToLowerInvariant() : map;
        string tier = Loc.T(Difficulty.Get(Main.I.Tier).Name);
        string s = AimOnlyNow
            ? $"{L("Aim only", "Solo aim")}  ·  {tier}  ·  {modes.Count} {L("drills", "ejercicios")}"
            : $"{map2}  ·  {tier}  ·  {modes.Count} {L("drills", "ejercicios")}";
        if (summary.Last != null && !string.IsNullOrEmpty(summary.LastMode))
            s += Loc.Spanish ? $"  ·  último: {LastModeLabel()}" : $"  ·  last: {LastModeLabel()}";
        return s;
    }

    /// <summary>The last played drill's display name (falls back to the raw mode key).</summary>
    string LastModeLabel()
    {
        if (string.IsNullOrEmpty(summary.LastMode)) return "";
        foreach (var (_, info) in modes)
            if (info.Key == summary.LastMode) return Loc.T(info.Name);
        return summary.LastMode;
    }

    void SetSearch(string value)
    {
        if (taskQuery == value && searchBox?.Text == value) return;
        taskQuery = value;
        if (searchBox != null && searchBox.Text != value) searchBox.Text = value;
        FillGrid();
    }

    void OpenFirstVisible()
    {
        foreach (var item in rows)
            if (item.Row.Visible) { item.Row.EmitSignal(BaseButton.SignalName.Pressed); return; }
    }

    /// <summary>Builds every row once, then filters in place so typing keeps focus, scroll and the entrance animation.</summary>
    void FillGrid(float delay = 0f)
    {
        if (grid == null) return;
        bool build = rows.Count == 0;
        float k = K;
        if (build)
        {
            foreach (var (make, info) in modes)
            {
                string category = TrainingCatalog.SectionOf(info);
                string section = TrainingCatalog.SectionName(category);
                string description = Loc.T(info.Description);
                string title = Loc.T(info.Name);
                var row = new MDrillRow
                {
                    K = k, Title = info.Name, FavoriteType = FavoriteKind.Drill, FavoriteKey = info.Key,
                    IsNew = IsNew(info.Key), Delay = delay,
                    CustomMinimumSize = new Vector2(0, 62 * k), SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    TooltipText = $"{title} — {description}" + (info.MadeBy is { } by ? $"\nMade by the community: @{by}" : ""),
                };
                var m = make;
                row.Pressed += () => DrillPreview.Open(this, K, m, () => Main.I.StartMode(m), freePlay: () => Main.I.StartMode(m, true)); // preview first, START plays
                string searchText = TaskSearch.Normalize(string.Join(" ", title, description, section, info.Key));
                rows.Add((row, info, category, section, description, searchText));
                grid.AddChild(row);
            }
            noResults = new Label { Text = L("No results. Try another search or category.", "Sin resultados. Prueba otra búsqueda o categoría.") };
            grid.AddChild(noResults);
        }

        string[] terms = TaskSearch.Normalize(taskQuery).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int shown = 0;
        foreach (var item in rows)
        {
            string meta = catFilter == "ALL" ? $"{item.Section}  ·  {item.Description}" : item.Description;
            if (item.Row.Meta != meta) { item.Row.Meta = meta; item.Row.QueueRedraw(); }
            item.Row.Visible = (catFilter == "ALL" || item.Category == catFilter) && terms.All(item.SearchText.Contains);
            if (!item.Row.Visible) continue;
            // Entrance stagger only for the first rows on screen: animating ~430 rows on open is a visible
            // hitch (tirones) in the first second. Later rows appear instantly (negative delay = already revealed).
            if (build) item.Row.Delay = shown > 48 ? -1f : delay + Math.Min(0.42f, shown * 0.018f);
            shown++;
        }
        if (noResults != null) noResults.Visible = shown == 0;
        if (build) RefreshBests();
    }

    void RefreshBests()
    {
        foreach (var item in rows)
        {
            int pb = bests.TryGetValue((item.Info.Key, Main.I.Tier), out int best) ? best : -1;
            item.Row.Value = pb >= 0 ? pb.ToString("#,0", CultureInfo.InvariantCulture) : "";
            item.Row.ValueCaption = pb >= 0 ? L("BEST", "RÉCORD") : "";
            item.Row.QueueRedraw();
        }
    }

    /// <summary>Drills added in a version show a NEW mark until played once, through that version's minor releases.</summary>
    static readonly Dictionary<string, string> AddedIn = new()
    {
        ["microshot"] = "1.4", ["switch"] = "1.4", ["popup"] = "1.4", ["longtaps"] = "1.4", ["jumppeek"] = "1.4",
        ["jigglepeek"] = "1.4", ["postplant"] = "1.4", ["retake"] = "1.4", ["anchor"] = "1.4", ["sound"] = "1.4", ["peek_mix"] = "1.10",
        ["arsenal"] = "1.18", ["airtrack"] = "1.18", ["reacttrack"] = "1.18",
        ["reactlab:visual"] = "1.18", ["reactlab:audio"] = "1.18", ["reactlab:peripheral"] = "1.18",
        ["reactlab:choice"] = "1.18", ["reactlab:flick"] = "1.18",
    };

    bool IsNew(string key)
    {
        if (!AddedIn.TryGetValue(key, out var v) || !SemVer.TryParse(v, out var added) || !SemVer.TryParse(AppInfo.Version, out var app)) return false;
        bool current = added.Major > app.Major || (added.Major == app.Major && added.Minor >= app.Minor);
        return current && !playedModes.Contains(key);
    }

    // ---------------- right: difficulty, map, deathmatch, setup ----------------

    MText Caption(string text, float delay) =>
        new() { K = K, Text = text, Font = UiTheme.HudWide, Px = 11f, Color = UiTheme.Faint, Delay = delay, CustomMinimumSize = new Vector2(0, 20 * K) };

    void BuildRight(VBoxContainer panel)
    {
        var setup = VBox(0);
        var match = VBox(0);
        var tabs = new MSegment
        {
            K = K, Px = 12f, Gap = 18, Delay = 0.18f, RawLabels = true,
            Options = AimOnlyNow
                ? new[] { L("TRAINING SETUP", "CONFIGURACIÓN") }
                : new[] { L("TRAINING SETUP", "CONFIGURACIÓN"), L("DEATHMATCH", "COMBATE A MUERTE") },
            Selected = AimOnlyNow ? 0 : setupTab,
        };
        if (AimOnlyNow) setupTab = 0;
        void Select(int tab)
        {
            if (setupTab == tab && setup.Visible != match.Visible) return;
            setupTab = tab;
            setup.Visible = tab == 0;
            match.Visible = tab == 1;
            var active = tab == 0 ? setup : match;
            active.Modulate = new Color(1, 1, 1, 0.25f);
            active.CreateTween().TweenProperty(active, "modulate:a", 1f, 0.28)
                .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        }
        tabs.Changed = Select;
        panel.AddChild(tabs);
        panel.AddChild(new MRule { Delay = 0.19f });
        panel.AddChild(Spacer(0, 14 * K));
        panel.AddChild(setup);
        panel.AddChild(match);
        BuildTrainingSetup(setup);
        if (!AimOnlyNow) BuildDeathmatch(match, 0.2f);
        Select(setupTab);
    }

    void BuildTrainingSetup(VBoxContainer right)
    {
        float k = K;
        float d = 0.2f;

        // difficulty tier (drills and bots)
        right.AddChild(Caption("DIFFICULTY", d));
        var tiers = new MSegment
        {
            K = k, Delay = d + 0.03f, Px = 12f, Gap = 18,
            Options = Difficulty.Tiers.Select(t => t.Name.ToUpperInvariant()).ToArray(),
            Tips = Difficulty.Tiers.Select(TierLine).ToArray(),
            Selected = Main.I.Tier,
        };
        tiers.Changed = SelectTier;
        right.AddChild(tiers);
        tierNote = new MText { K = k, Font = UiTheme.Body, Px = 13, Color = UiTheme.Dim, Delay = d + 0.06f, Text = TierNote() };
        right.AddChild(tierNote);

        if (!AimOnlyNow)
        {
            right.AddChild(Spacer(0, 26 * k));
            d += 0.06f;
            right.AddChild(Caption("MAP", d));
            right.AddChild(Spacer(0, 4 * k));
            mapSel = new MMapSelector(this, k) { SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Delay = d + 0.03f };
            mapSel.Changed = () => { if (subLine != null) { subLine.Text = SubText(); subLine.QueueRedraw(); } };
            right.AddChild(mapSel);
        }

        if (!AimOnlyNow)
        {
            right.AddChild(Spacer(0, 20 * k));
            d += 0.05f;
            var weaponHead = HBox(0);
            var weaponCap = Caption(L("WEAPON", "ARMA"), d);
            weaponCap.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            weaponHead.AddChild(weaponCap);
            weaponHead.AddChild(new MText
            {
                K = k, Text = L("every drill", "cada ejercicio"), Font = UiTheme.Body, Px = 12, Color = UiTheme.Faint,
                Delay = d, Align = HorizontalAlignment.Right, CustomMinimumSize = new Vector2(160 * k, 20 * k),
            });
            right.AddChild(weaponHead);
            right.AddChild(Spacer(0, 2 * k));
            weaponSel = new MWeaponSelector(this, k) { SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Delay = d + 0.02f };
            right.AddChild(weaponSel);
        }

        // the Lock-In match-log card ("How did your first match go?") takes the setup's place when it is due
        matchSlot = VBox(0);
        right.AddChild(Spacer(0, 26 * k));
        right.AddChild(matchSlot);
        if (AimOnlyNow) matchSlot.Visible = false; // the match log is VALORANT ranked context
        else FillMatchSlot();
        if (!matchSlot.Visible) BuildSetup(right, d + 0.12f);
    }

    void BuildDeathmatch(VBoxContainer right, float d)
    {
        float k = K;
        var st = Main.I.Settings;
        right.AddChild(Caption(L("DEATHMATCH", "COMBATE A MUERTE"), d));
        var diff = new MSegment
        {
            K = k, Delay = d + 0.03f, Px = 12f, Gap = 18,
            Options = DeathmatchRules.All.Select(x => DmName(x).ToUpperInvariant()).ToArray(),
            Tips = DeathmatchRules.All.Select(DmBlurb).ToArray(),
            Selected = (int)DeathmatchRules.FromSetting(st.DmDifficulty),
        };
        diff.Changed = i =>
        {
            st.DmDifficulty = i;
            st.Save();
            if (dmNote != null) { dmNote.Text = DmBlurb(DeathmatchRules.FromSetting(i)); dmNote.QueueRedraw(); }
        };
        right.AddChild(diff);
        dmNote = new MText { K = k, Font = UiTheme.Body, Px = 13, Color = UiTheme.Dim, Delay = d + 0.06f, Text = DmBlurb(DeathmatchRules.FromSetting(st.DmDifficulty)) };
        right.AddChild(dmNote);
        right.AddChild(Spacer(0, 8 * k));

        int[] lobby = { 4, 6, 8, 10, 12 };
        int[] minutes = { 3, 5, 9, 15 };
        int Nearest(int[] opts, float v) => Array.IndexOf(opts, opts.OrderBy(o => MathF.Abs(o - v)).First());
        var row = HBox(36 * k);
        var lv = VBox(0);
        lv.AddChild(Caption(L("PLAYERS", "JUGADORES"), d + 0.08f));
        var players = new MSegment
        {
            K = k, Delay = d + 0.1f, Px = 12f, Gap = 14, Options = lobby.Select(x => x.ToString()).ToArray(),
            Tips = lobby.Select(x => Loc.Spanish ? $"Tú y {x - 1} bots" : $"You and {x - 1} bots").ToArray(),
            Selected = Nearest(lobby, Math.Clamp(st.DmPlayers, DeathmatchRules.MinPlayers, DeathmatchRules.LobbyPlayers)),
        };
        players.Changed = i => { st.DmPlayers = lobby[i]; st.Save(); };
        lv.AddChild(players);
        row.AddChild(lv);
        var mv = VBox(0);
        mv.AddChild(Caption("MINUTES", d + 0.1f));
        var mins = new MSegment
        {
            K = k, Delay = d + 0.12f, Px = 12f, Gap = 14, Options = minutes.Select(x => x.ToString()).ToArray(),
            Tips = minutes.Select(x => x == 9 ? L("VALORANT's length: 9 minutes or the kill target", "La duración de VALORANT: 9 minutos o el objetivo de bajas") : (Loc.Spanish ? $"{x} minutos" : $"{x} minutes")).ToArray(),
            Selected = Nearest(minutes, st.DmMinutes),
        };
        mins.Changed = i => { st.DmMinutes = minutes[i]; st.Save(); };
        mv.AddChild(mins);
        row.AddChild(mv);
        right.AddChild(row);
        right.AddChild(Spacer(0, 14 * k));

        var play = new MAction
        {
            K = k, Label = L("PLAY DEATHMATCH", "JUGAR COMBATE A MUERTE"), Px = 13f, Delay = d + 0.15f,
            CustomMinimumSize = new Vector2(0, 48 * k), SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = "Free-for-all against bots on the selected map, with the difficulty, lobby and length above",
        };
        play.Pressed += () =>
        {
            if (ModeRegistry.Find("deathmatch") is { } dm) Main.I.StartMode(dm);
        };
        right.AddChild(play);
    }

    static string DmName(DmDifficulty x) => DeathmatchRules.NameLocal(x);

    static string DmBlurb(DmDifficulty x) => DeathmatchRules.BlurbLocal(x);

    void BuildSetup(VBoxContainer right, float d)
    {
        float k = K;
        var app = Main.I;
        var v = app.Valorant;
        var head = HBox(0);
        var cap = Caption("YOUR SETUP", d);
        cap.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(cap);
        head.AddChild(new MText { K = k, Text = !app.Settings.UseValorantConfig ? L("standard CA-VAL-AIM setup", "configuración estándar de CA-VAL-AIM") : v.Found ? L("imported from VALORANT", "importado de VALORANT") : L("VALORANT defaults", "valores de VALORANT"), Font = UiTheme.Body, Px = 12, Color = UiTheme.Faint, Delay = d, Align = HorizontalAlignment.Right, CustomMinimumSize = new Vector2(260 * k, 20 * k) });
        right.AddChild(head);
        right.AddChild(Spacer(0, 4 * k));
        var inv = CultureInfo.InvariantCulture;
        int i = 0;
        void Row(string label, string value)
        {
            var r = new SetupRow { K = k, Label = label, Value = value, Delay = d + 0.04f + i++ * Mn.Stagger, CustomMinimumSize = new Vector2(0, 32 * k) };
            right.AddChild(r);
        }
        if (!app.Settings.UseValorantConfig) Row("Configuration", L("Standard · no VALORANT import", "Estándar · sin importar VALORANT"));
        else if (!v.Found) Row("VALORANT data", L("Not found — check Settings", "No encontrado — revisa Ajustes"));
        Row(L("Training for", "Entrenamiento para"), OnboardingCatalog.DisplayName(app.Settings.TrainingGame));
        Row("Sensitivity", Loc.Numeric(app.Sens.ToString("0.###", inv)) + (app.Settings.UseSensOverride ? L("  (custom)", "  (personalizada)") : ""));
        Row("eDPI · cm/360", Loc.Numeric(Loc.Spanish
            ? $"{app.Sens * app.Settings.Dpi:0} · {PlayerView.Cm360(app.Sens, app.Settings.Dpi):0.0} cm a {app.Settings.Dpi} DPI"
            : $"{app.Sens * app.Settings.Dpi:0} · {PlayerView.Cm360(app.Sens, app.Settings.Dpi):0.0} cm @ {app.Settings.Dpi} DPI"));
        Row("Crosshair", Valorant.CrosshairCode.Effective.Name);
        Row("Enemy highlight", Loc.T(UiTheme.EnemyColorNames[Math.Clamp(app.EnemyColorIndex, 0, 3)]));
        right.AddChild(Spacer(0, 6 * k));
        MLink? copy = null;
        copy = new MLink
        {
            K = k, Label = "COPY CROSSHAIR CODE", Px = 11.5f, Delay = d + 0.04f + i * Mn.Stagger,
            TooltipText = "The VALORANT code of this crosshair: paste it in VALORANT → Settings → Crosshair → Import Profile Code",
        };
        copy.Pressed += () =>
        {
            DisplayServer.ClipboardSet(Valorant.CrosshairCode.EffectiveCode);
            copy!.Label = L("COPIED ✓", "COPIADO ✓");
            copy.QueueRedraw();
            GetTree().CreateTimer(2.0).Timeout += () => { if (IsInstanceValid(copy)) { copy.Label = "COPY CROSSHAIR CODE"; copy.QueueRedraw(); } };
        };
        right.AddChild(copy);
    }

    /// <summary>"Label ........ value" over a hairline, fading in with the column.</summary>
    public partial class SetupRow : Control
    {
        public float K = 1f, Delay;
        public string Label = "", Value = "";
        float t;

        public SetupRow() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Process(double delta)
        {
            if (t > Delay + Mn.RevealTime) return;
            t += (float)delta;
            QueueRedraw();
        }

        public override void _Draw()
        {
            float k = K, r = Mn.Reveal(t, Delay);
            if (r <= 0) return;
            int fs = UiTheme.Fs(13.5f, k);
            float cy = Size.Y / 2 + (1 - r) * 6 * k;
            float lw = Gfx.TextW(UiTheme.Body, Label, fs);
            Gfx.Text(this, UiTheme.Body, Label, 0, Gfx.Mid(cy, fs), fs, Mn.A(UiTheme.Faint, r));
            Gfx.TextFit(this, UiTheme.BodySemi, Value, lw + 16 * k, Gfx.Mid(cy, fs), fs, Mn.A(UiTheme.TextSoft, r), Size.X - lw - 16 * k, HorizontalAlignment.Right);
            DrawRect(new Rect2(0, Size.Y - 1, Size.X * r, 1), UiTheme.Line);
        }
    }

    static string TierLine(Tier t)
    {
        var (fmin, fmax) = Difficulty.FlickDistance(t.Id);
        return Loc.Spanish
            ? $"Los bots reaccionan en ~{t.Bot.ReactMs:0} ms · objetivos Gridshot de {Difficulty.GridshotRadius(t.Id) * 200:0} cm · " +
              $"flicks a la cabeza a {fmin:0}–{fmax:0} m · {(t.Bot.RunAndGun ? "los bots disparan corriendo" : "los bots se paran antes de disparar")}"
            : $"Bots react in ~{t.Bot.ReactMs:0} ms · Gridshot targets {Difficulty.GridshotRadius(t.Id) * 200:0} cm wide · " +
              $"head flicks at {fmin:0}–{fmax:0} m · {(t.Bot.RunAndGun ? "bots run-and-gun" : "bots stop before shooting")}";
    }

    string TierNote()
    {
        var t = Difficulty.Get(Main.I.Tier);
        return Loc.Spanish ? $"{RanksEs(t.Ranks)} · los bots reaccionan en ~{t.Bot.ReactMs:0} ms" : $"{t.Ranks} · bots react in ~{t.Bot.ReactMs:0} ms";
    }

    /// <summary>Spanish rank names as the Spanish VALORANT client writes them (the same table Loc uses).</summary>
    static string RanksEs(string ranks) => Loc.T(ranks);

    void SelectTier(int id)
    {
        Main.I.Settings.Tier = id;
        Main.I.Settings.Save();
        RefreshBests();
        if (tierNote != null) { tierNote.Text = TierNote(); tierNote.QueueRedraw(); }
        if (subLine != null) { subLine.Text = SubText(); subLine.QueueRedraw(); }
    }

    // ---------------- footer ----------------

    Control Footer()
    {
        float k = K;
        var f = HBox(28 * k);
        f.CustomMinimumSize = new Vector2(0, 46 * k);
        var fan = new MText
        {
            K = k, Font = UiTheme.Body, Px = 12, Color = UiTheme.Faint, Delay = 0.5f,
            Text = L("Community trainer · unaffiliated with Riot Games", "Entrenador comunitario · sin afiliación con Riot Games"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        f.AddChild(fan);
        var donate = new MAction
        {
            K = k, Label = L("DONATE", "DONAR"), Px = 14, Delay = 0.54f,
            CustomMinimumSize = new Vector2(146 * k, 46 * k), SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = L("Open PayPal only if you choose to support the project", "Abre PayPal solo si decides apoyar el proyecto"),
        };
        donate.Pressed += () => CommunityLinks.Open(CommunityLinks.PayPalDonate);
        f.AddChild(donate);
        f.AddChild(new UpdateNowButton { K = k, CustomMinimumSize = new Vector2(342 * k, 46 * k), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        f.AddChild(new MText
        {
            K = k, Font = UiTheme.Hud, Px = 11.5f, Color = UiTheme.Faint, Delay = 0.6f, Align = HorizontalAlignment.Right,
            Text = "v" + AppInfo.Version + (Main.I.Dev && !CmdLine.Showcase ? " · DEV" : ""),
            CustomMinimumSize = new Vector2(90 * k, 30 * k), SizeFlagsVertical = SizeFlags.ShrinkCenter,
        });
        return f;
    }

    // ---------------- first-launch panels, bug report hooks ----------------

    void CloseWhatsNew()
    {
        WhatsNew.Pending = null;
        foreach (var c in GetChildren()) if (c is WhatsNewPanel p) p.QueueFree();
        UiTheme.ClickSound();
        if (UpdatesPrompt.Pending && !GetChildren().Any(c => c is UpdatesPromptPanel))
            AddChild(new UpdatesPromptPanel(K, AnswerUpdatesPrompt));
    }

    void AnswerUpdatesPrompt(bool yes)
    {
        foreach (var c in GetChildren()) if (c is UpdatesPromptPanel p) p.QueueFree();
        UiTheme.ClickSound();
        UpdatesPrompt.Answer(yes);
    }

    /// <summary>Dev hook (--screen bugreport): the Report a bug panel.</summary>
    void ShowBugReport()
    {
        if (GetChildren().Any(c => c is BugReportPanel)) return;
        AddChild(new BugReportPanel(K, "menu", () => { }));
    }

    /// <summary>Dev hook (--screen suggest): the same form for a feature idea.</summary>
    void ShowSuggest()
    {
        if (GetChildren().Any(c => c is BugReportPanel)) return;
        AddChild(new BugReportPanel(K, "menu", () => { }, idea: true));
    }

    // ---------------- update banner ----------------

    MUpdateStrip? banner;

    /// <summary>The strip under the header (minimal): "CA-VAL-AIM X is available · you have Y" with DOWNLOAD / SKIP / HIDE
    /// links → "Downloading … 42%" with a thin progress line → "X is ready" with RESTART TO UPDATE (the accent) / WHAT'S
    /// NEW / LATER (see <see cref="Updater"/>). Progress only redraws the strip; the links are rebuilt when the stage changes.</summary>
    void RefreshBanner()
    {
        if (bannerSlot == null || bannerRev == UpdateCheck.Revision) return;
        bannerRev = UpdateCheck.Revision;
        string? ver = UpdateCheck.BannerVersion;
        var stage = ver == null ? UpdateBanner.Stage.Available : BannerStage(ver);
        if (banner != null && IsInstanceValid(banner) && ver == banner.Version && stage == banner.Kind) { banner.QueueRedraw(); return; }
        foreach (var c in bannerSlot.GetChildren()) c.QueueFree();
        banner = null;
        if (ver == null) return;
        float k = K;
        bannerSlot.AddChild(Spacer(0, 22 * k));
        banner = new MUpdateStrip { K = k, Version = ver, Kind = stage, CustomMinimumSize = new Vector2(0, 40 * k) };
        var row = HBox(26 * k);
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.OffsetBottom = -4 * k;
        row.Alignment = BoxContainer.AlignmentMode.End;
        banner.AddChild(row);
        string? url = UpdateCheck.LatestUrl ?? (AppInfo.HasRepo ? AppInfo.LatestReleaseUrl : null);
        bool hasPage = url != null && AppInfo.HasRepo;
        float d = 0.1f;
        MLink Link(string label, Action act, string tip, bool accent = false, bool disabled = false)
        {
            var l = new MLink { K = k, Label = label, Px = 11.5f, Delay = d, TooltipText = tip, Tint = accent ? UiTheme.Accent : null, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            d += Mn.Stagger;
            l.Pressed += act;
            l.Disabled = disabled;
            row.AddChild(l);
            return l;
        }
        void Hide() { UpdateCheck.BannerDismissed = true; bannerRev = -1; RefreshBanner(); }
        switch (stage)
        {
            case UpdateBanner.Stage.Ready:
                Link("RESTART TO UPDATE", Updater.RestartToUpdate, Loc.T(Updater.NeedsElevation
                    ? "Installs the update and restarts CA-VAL-AIM. CA-VAL-AIM is installed for all users, so Windows asks for permission"
                    : "Installs the update and restarts CA-VAL-AIM (takes a few seconds; settings and stats are kept)"), accent: true);
                Link("WHAT'S NEW", () => AppInfo.OpenGitHub(url), Loc.T("Opens the release notes in your browser"), disabled: !hasPage);
                Link("LATER", Hide, Loc.T(Updater.NeedsElevation ? "Hide until next launch" : "Installs the next time you start CA-VAL-AIM"));
                break;
            case UpdateBanner.Stage.Applying:
                break;
            default:
                if (stage == UpdateBanner.Stage.Downloading)
                    Link("WHAT'S NEW", () => AppInfo.OpenGitHub(url), Loc.T("Opens the release notes in your browser"), disabled: !hasPage);
                else
                    Link("DOWNLOAD", () => { if (!Updater.UpdateNow()) AppInfo.OpenGitHub(url); },
                        Loc.T(hasPage ? "Downloads the update, verifies it against SHA256SUMS.txt and offers to restart" : "No download page is set for this build"),
                        accent: true, disabled: !hasPage);
                Link("SKIP THIS VERSION", () => UpdateCheck.SkipVersion(ver),
                    Loc.Spanish ? $"No volver a avisarme de la {ver} (ni descargarla)" : $"Don't remind me about {ver} again (and don't download it)");
                Link("HIDE", Hide, Loc.T("Hide until next launch"));
                break;
        }
        bannerSlot.AddChild(banner);
    }

    static UpdateBanner.Stage BannerStage(string ver)
    {
        if (Updater.Status == Updater.State.Applying && Updater.Target == ver) return UpdateBanner.Stage.Applying;
        if (Updater.ReadyVersion == ver) return UpdateBanner.Stage.Ready;
        if (Updater.Status == Updater.State.Downloading && Updater.Target == ver) return UpdateBanner.Stage.Downloading;
        return UpdateBanner.Stage.Available;
    }

    // ---------------- startup "update available" modal ----------------

    UpdateOfferPanel? offerPanel;

    /// <summary>
    /// Shows the update modal once per version and session as soon as the (asynchronous) check answers, so a new
    /// release can't be missed. Never stacks over another first-launch panel or a pop-up, and never for a version the
    /// player already put off with LATER (the strip under the header keeps offering it).
    /// </summary>
    void MaybeOfferUpdate()
    {
        // Dev builds only show it for a simulated release (screenshots and smoke runs must stay clean).
        if (CmdLine.Dev && CmdLine.DevAfter("--update-test") == null && CmdLine.DevAfter("--update-source") == null) return;
        if (offerPanel != null && IsInstanceValid(offerPanel)) return;
        offerPanel = null;
        if (UpdateCheck.Offered is not { } ver || ver == UpdateOffer.DeferredVersion) return;
        if (GetChildren().Any(c => c is WhatsNewPanel or UpdatesPromptPanel or BugReportPanel or DrillPreview
                                      or MapPickerOverlay or UpdateOfferPanel)) return;
        offerPanel = new UpdateOfferPanel(K, ver, () => offerPanel = null);
        AddChild(offerPanel);
    }

    // ---------------- coach hint (top problem one-liner, once the profile is ready) ----------------

    MLink? coachHint;
    bool coachHintDone;
    static bool devScreenDone, menuShotDone;

    public override void _Ready()
    {
        CoachData.Request(); // background: ready by the time the player looks at the header
        CheckMatchPrompt(false);
        base._Ready();
        if (devScreenDone || !Main.I.Dev) return;
        devScreenDone = true;
        // Dev-only "--menushot path [--menushot-delay S]": save the menu's own viewport and quit. Unlike a desktop
        // capture this works while the machine is locked (the Vulkan frame still renders).
        if (CmdLine.DevAfter("--menushot") is { } ms && !menuShotDone)
        {
            menuShotDone = true;
            float delay = float.TryParse(CmdLine.DevAfter("--menushot-delay"), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var sd) ? sd : 2.6f;
            GetTree().CreateTimer(delay).Timeout += () =>
            {
                if (!IsInstanceValid(this) || !IsInsideTree()) return;
                var img = GetViewport().GetTexture().GetImage();
                string path = ms.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ms : ms + ".png";
                img.SavePng(path);
                GD.Print($"[menushot] saved {path}");
                GetTree().Quit();
            };
        }
        // Dev-only: "--matchlog-readout" shows the Lock-In match-log readout over the menu (with --matchlog-demo [N]).
        if (CmdLine.Has("--matchlog-readout")) Callable.From(() => AddChild(new Warmup.MatchLogDevPanel(K))).CallDeferred();
        // Dev-only: "--screen profile" opens the coach screen directly (layout checks / screenshots).
        var a = OS.GetCmdlineUserArgs().Concat(OS.GetCmdlineArgs()).ToArray();
        int i = Array.IndexOf(a, "--screen");
        if (i >= 0 && i + 1 < a.Length && a[i + 1].Equals("profile", StringComparison.OrdinalIgnoreCase))
            Callable.From(Main.I.ShowProfile).CallDeferred();
        // Dev-only: "--screen bugreport" opens the Report a bug panel over the menu (+ --bugreport-demo, --bugreport-answer).
        if (i >= 0 && i + 1 < a.Length && a[i + 1].Equals("bugreport", StringComparison.OrdinalIgnoreCase))
            GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) ShowBugReport(); };
        // Dev-only: "--preview <drill key>" opens that drill's preview popup (screenshots of the live demo).
        if (CmdLine.DevAfter("--preview") is { } pk && ModeRegistry.Find(pk) is { } pmake)
            GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) DrillPreview.Open(this, K, pmake, () => Main.I.StartMode(pmake), freePlay: () => Main.I.StartMode(pmake, true)); };
        // Dev-only: "--screen suggest" opens the Suggest a feature panel (same --bugreport-* flags).
        if (i >= 0 && i + 1 < a.Length && a[i + 1].Equals("suggest", StringComparison.OrdinalIgnoreCase))
            GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) ShowSuggest(); };
        // Dev-only: "--map-picker" opens the map pop-up once the layout has settled (screenshots).
        if (a.Contains("--map-picker"))
            GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) mapSel?.Open(); };
        // Dev-only: "--menu-start <drill key>" presses that drill's START after a delay (loading-screen screenshots).
        if (CmdLine.DevAfter("--menu-start") is { } sk && ModeRegistry.Find(sk) is { } smake)
            GetTree().CreateTimer(1.2).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) Main.I.StartMode(smake); };
    }

    protected override void Tick(float dt)
    {
        if (!coachHintDone) UpdateCoachHint();
        if (bannerRev != UpdateCheck.Revision) RefreshBanner();
        MaybeOfferUpdate();
        // the menu may stay open while the player is in VALORANT: look again now and then
        if ((matchRecheck -= dt) <= 0) CheckMatchPrompt(true);
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what == NotificationApplicationFocusIn && IsInsideTree()) CheckMatchPrompt(true); // back from VALORANT
    }

    void UpdateCoachHint()
    {
        if (coachHint == null || CoachData.Ready is not { } p) return;
        coachHintDone = true;
        if (!CoachData.HasData(p)) return;
        string? rank = CoachData.HasOverall(p) ? CoachRank.RangeText(p.OverallTier, p.OverallConfidence) : null;
        string? problem = p.Problems.FirstOrDefault()?.Title;
        if (rank == null && problem == null) return;
        var parts = new List<string> { L("Coach", "Coach") };
        if (rank != null) parts.Add(rank);
        if (problem != null) parts.Add((Loc.Spanish ? "corrige primero: " : "fix first: ") + Loc.T(problem));
        coachHint.Label = string.Join("  ·  ", parts);
        int fs = UiTheme.Fs(coachHint.Px, K);
        coachHint.CustomMinimumSize = new Vector2(Gfx.TextW(UiTheme.Body, coachHint.Label, fs) + fs * 1.6f, 30 * K);
        coachHint.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        coachHint.Visible = true;
        coachHint.QueueRedraw();
    }

    // ---------------- match log (Lock-In) ----------------

    VBoxContainer? matchSlot;
    Warmup.WarmupRecord? matchAsk;
    bool matchDone;
    float matchRecheck = 30;

    /// <summary>"How did your first match after Lock-In go?": at most one card per menu, once per Lock-In, never while
    /// the "What's new" or updates panels are up (see <see cref="Warmup.LockInMatchLog.Due"/>).</summary>
    void CheckMatchPrompt(bool refill)
    {
        matchRecheck = 30;
        if (matchAsk != null || matchDone || WhatsNew.Pending != null || UpdatesPrompt.Pending) return;
        var rec = Warmup.LockInMatchLog.Due(Warmup.WarmupStore.I, DateTime.Now);
        if (rec == null) return;
        matchAsk = rec;
        Warmup.LockInMatchLog.MarkAsked(rec);
        if (refill) Callable.From(Rebuild).CallDeferred(); // the setup rows make room
    }

    void FillMatchSlot()
    {
        if (matchSlot == null) return;
        foreach (var c in matchSlot.GetChildren()) c.QueueFree();
        bool show = matchAsk != null && !matchDone;
        matchSlot.Visible = show;
        if (show) matchSlot.AddChild(new Warmup.MatchLogPrompt(matchAsk!, K, CloseMatchPrompt));
    }

    void CloseMatchPrompt()
    {
        matchDone = true;
        Callable.From(Rebuild).CallDeferred();
    }
}
