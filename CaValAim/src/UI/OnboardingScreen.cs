using Godot;
using CaValAim.Core;

namespace CaValAim.UI;

/// <summary>Supported training intents for first-run setup. These IDs describe intent only; they are not game importers.</summary>
public static class OnboardingCatalog
{
    public const string DefaultGameId = "valorant";
    public const string OtherGameId = "other";

    public sealed record Game(string Id, string EnglishName, string SpanishName);

    public static IReadOnlyList<Game> Games { get; } = Array.AsReadOnly(new[]
    {
        new Game("valorant", "VALORANT", "VALORANT"),
        new Game("cs2", "Counter-Strike 2", "Counter-Strike 2"),
        new Game("apex", "Apex Legends", "Apex Legends"),
        new Game("overwatch2", "Overwatch 2", "Overwatch 2"),
        new Game("fortnite", "Fortnite", "Fortnite"),
        new Game("cod", "Call of Duty", "Call of Duty"),
        new Game("rainbow6", "Rainbow Six Siege", "Rainbow Six Siege"),
        new Game("other", "Other FPS/custom", "Otro FPS/personalizado"),
    });

    /// <summary>True for a supported ID, ignoring surrounding whitespace and letter case.</summary>
    public static bool IsValidGame(string? id) => !string.IsNullOrWhiteSpace(id)
        && Games.Any(game => game.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Canonical supported ID. Missing settings mean VALORANT; an unlisted custom intent means Other.</summary>
    public static string NormalizeGame(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return DefaultGameId;
        string candidate = id.Trim();
        return Games.FirstOrDefault(game => game.Id.Equals(candidate, StringComparison.OrdinalIgnoreCase))?.Id ?? OtherGameId;
    }

    /// <summary>Localized display name. Omit <paramref name="language"/> to use the current interface language.</summary>
    public static string DisplayName(string? id, string? language = null)
    {
        var game = Games.First(entry => entry.Id == NormalizeGame(id));
        return Loc.Normalize(language ?? Loc.Language) == "es" ? game.SpanishName : game.EnglishName;
    }

    /// <summary>Only VALORANT recommends its read-only configuration. Every other intent recommends app defaults.</summary>
    public static bool RecommendsValorantConfig(string? id) => NormalizeGame(id) == DefaultGameId;
}

/// <summary>
/// Explicit three-step first-run setup: interface language, training intent and configuration source. Choices update
/// only the in-memory settings until FINISH; Main.CompleteOnboarding applies and persists them. Other game IDs never
/// promise imports or simulation: CA-VAL-AIM remains a VALORANT-specialized trainer.
/// </summary>
public partial class OnboardingScreen : ScreenBase
{
    int step;
    string selectedLanguage = "en";
    string selectedGame = OnboardingCatalog.DefaultGameId;
    bool useValorantConfig = true;
    bool sourceTouched;
    bool finished;
    Control? initialFocus;

    static AppSettings St => Main.I.Settings;
    static string L(string en, string es) => Loc.Spanish ? es : en;
    protected override bool AnimatedBackdrop => false;

    public override void _Ready()
    {
        selectedLanguage = Loc.Normalize(Loc.Language);
        selectedGame = OnboardingCatalog.NormalizeGame(St.TrainingGame);
        useValorantConfig = St.UseValorantConfig;
        // Dev-only visual fixture: open any wizard step without changing persistent data or simulating clicks.
        if (Main.I.Dev && int.TryParse(CmdLine.DevAfter("--onboarding-step"), out int requestedStep))
            step = Math.Clamp(requestedStep, 0, 2);
        base._Ready();
    }

    protected override void Back()
    {
        if (finished || step == 0) return;
        step--;
        Rebuild();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        // ScreenBase handles Escape. Accept the standard controller cancel action as the same between-step Back.
        if (e is InputEventJoypadButton && e.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            Back();
        }
    }

    void Next()
    {
        if (finished || step >= 2) return;
        if (step == 0)
        {
            St.Language = selectedLanguage;
            step = 1;
        }
        else
        {
            selectedGame = OnboardingCatalog.NormalizeGame(selectedGame);
            St.TrainingGame = selectedGame;
            step = 2;
            if (!sourceTouched) ApplySourceRecommendation();
        }
        Rebuild();
    }

    void Finish()
    {
        if (finished || step != 2) return;
        finished = true;
        St.Language = Loc.Language;
        St.TrainingGame = OnboardingCatalog.NormalizeGame(selectedGame);
        St.UseValorantConfig = useValorantConfig;
        Main.I.CompleteOnboarding();
    }

    void SelectLanguage(string language)
    {
        selectedLanguage = Loc.Normalize(language);
        // Change all wizard copy now. CompleteOnboarding persists Loc.Language only after explicit FINISH.
        Loc.SetLanguage(selectedLanguage);
        St.Language = Loc.Language;
        // ScreenBase observes Loc.Revision and rebuilds on the next frame. A same-language choice needs no rebuild.
    }

    void SelectGame(string id)
    {
        selectedGame = OnboardingCatalog.NormalizeGame(id);
        St.TrainingGame = selectedGame;
        if (!sourceTouched) ApplySourceRecommendation();
        Rebuild();
    }

    void ApplySourceRecommendation()
    {
        useValorantConfig = OnboardingCatalog.RecommendsValorantConfig(selectedGame);
        St.UseValorantConfig = useValorantConfig;
    }

    void SelectSource(bool importValorant)
    {
        sourceTouched = true;
        useValorantConfig = importValorant;
        St.UseValorantConfig = importValorant;
        Rebuild();
    }

    protected override void Build()
    {
        initialFocus = null;
        float k = K;
        AddChild(new MinimalBackdrop());

        var root = Margins(VBox(14 * k), 64 * k, 36 * k, 64 * k, 28 * k);
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(root);
        var col = (VBoxContainer)root.GetChild(0);

        var eyebrow = HBox(12 * k);
        var brand = Lbl(L("CA-VAL-AIM · FIRST-RUN SETUP", "CA-VAL-AIM · CONFIGURACIÓN INICIAL"),
            UiTheme.HudWide, 12, UiTheme.Accent);
        brand.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        eyebrow.AddChild(brand);
        eyebrow.AddChild(Lbl($"{L("STEP", "PASO")} {step + 1} / 3", UiTheme.HudWide, 12, UiTheme.Dim,
            HorizontalAlignment.Right));
        col.AddChild(eyebrow);

        var (title, subtitle) = StepCopy();
        col.AddChild(Heading(title, subtitle));
        col.AddChild(Progress());

        var panel = new VPanel
        {
            K = k,
            Pad = 26,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        col.AddChild(panel);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        panel.AddChild(scroll);
        var body = VBox(15 * k);
        body.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(body);

        switch (step)
        {
            case 0: BuildLanguage(body); break;
            case 1: BuildGames(body); break;
            default: BuildSources(body); break;
        }

        var footer = HBox(14 * k);
        footer.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        col.AddChild(footer);
        if (step > 0)
        {
            var back = ActionButton(L("BACK", "ATRÁS"), VButton.Look.Secondary, Back, 150, 50);
            back.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            footer.AddChild(back);
        }
        else footer.AddChild(Spacer(150 * k, 50 * k));

        string hint = step == 2
            ? L("Nothing is applied until FINISH. · Tab / D-pad: navigate · Enter / A: select · Esc / B: back",
                "Nada se aplica hasta FINALIZAR. · Tab / cruceta: navegar · Intro / A: seleccionar · Esc / B: atrás")
            : L("Tab / D-pad: navigate · Enter / A: select", "Tab / cruceta: navegar · Intro / A: seleccionar");
        if (step > 0) hint += L(" · Esc / B: back", " · Esc / B: atrás");
        var navigation = Wrapped(hint, UiTheme.Body, 12, UiTheme.Faint, HorizontalAlignment.Center);
        navigation.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        navigation.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        footer.AddChild(navigation);

        Action advance = step == 2 ? Finish : Next;
        var next = ActionButton(step == 2 ? L("FINISH", "FINALIZAR") : L("NEXT", "SIGUIENTE"),
            VButton.Look.Primary, advance, 190, 50);
        next.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        footer.AddChild(next);
        initialFocus ??= next;

        var focus = initialFocus;
        Callable.From(() =>
        {
            if (IsInstanceValid(focus) && focus.IsInsideTree() && focus.IsVisibleInTree()) focus.GrabFocus();
        }).CallDeferred();
    }

    (string Title, string Subtitle) StepCopy() => step switch
    {
        0 => (L("Choose your language", "Elige tu idioma"),
            L("You can change this later in Settings.", "Puedes cambiarlo más tarde en Ajustes.")),
        1 => (L("What are you training for?", "¿Para qué juego quieres entrenar?"),
            L("Select one training intent. You can go back before finishing.", "Elige una intención de entrenamiento. Puedes volver atrás antes de finalizar.")),
        _ => (L("Choose your configuration source", "Elige el origen de tu configuración"),
            L("Both choices are available for every training intent.", "Ambas opciones están disponibles para cualquier intención de entrenamiento.")),
    };

    Control Progress()
    {
        var row = HBox(8 * K);
        row.CustomMinimumSize = new Vector2(0, 3 * K);
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            row.AddChild(new DrawBox
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                OnDraw = d => d.DrawRect(new Rect2(Vector2.Zero, d.Size),
                    index <= step ? UiTheme.Accent : UiTheme.LineStrong),
            });
        }
        return row;
    }

    void BuildLanguage(VBoxContainer body)
    {
        body.AddChild(Wrapped(L("Pick the language for CA-VAL-AIM, then select NEXT.",
            "Elige el idioma de CA-VAL-AIM y después pulsa SIGUIENTE."), UiTheme.Body, 16, UiTheme.TextSoft));
        var grid = ChoiceGrid();
        body.AddChild(grid);
        AddChoice(grid, "English", L("Use the interface in English", "Usar la interfaz en inglés"),
            selectedLanguage == "en", () => SelectLanguage("en"));
        AddChoice(grid, "Español", L("Use the interface in Spanish", "Usar la interfaz en español"),
            selectedLanguage == "es", () => SelectLanguage("es"));
    }

    void BuildGames(VBoxContainer body)
    {
        body.AddChild(Wrapped(L(
            "Other games select training intent only. CA-VAL-AIM remains VALORANT-specialized and does not import or simulate those games.",
            "Los demás juegos solo indican tu intención de entrenamiento. CA-VAL-AIM sigue especializándose en VALORANT y no importa ni simula esos juegos."),
            UiTheme.Body, 16, UiTheme.TextSoft));
        var grid = ChoiceGrid();
        body.AddChild(grid);
        foreach (var game in OnboardingCatalog.Games)
        {
            string id = game.Id;
            AddChoice(grid, OnboardingCatalog.DisplayName(id), null, selectedGame == id, () => SelectGame(id));
        }
    }

    void BuildSources(VBoxContainer body)
    {
        body.AddChild(Wrapped(L(
            "Import reads VALORANT sensitivity, crosshair, keybinds and display settings read-only. Standard uses CA-VAL-AIM app defaults. Neither choice modifies VALORANT.",
            "Importar lee la sensibilidad, la mira, los controles y la pantalla de VALORANT en modo de solo lectura. Estándar usa los valores predeterminados de CA-VAL-AIM. Ninguna opción modifica VALORANT."),
            UiTheme.Body, 16, UiTheme.TextSoft));
        if (selectedGame != OnboardingCatalog.DefaultGameId)
        {
            string target = OnboardingCatalog.DisplayName(selectedGame);
            body.AddChild(Wrapped(L(
                $"Training intent: {target}. Import still reads only VALORANT settings; it never reads {target}.",
                $"Intención de entrenamiento: {target}. Importar sigue leyendo únicamente los ajustes de VALORANT; nunca lee {target}."),
                UiTheme.Body, 14, UiTheme.Dim));
        }

        bool importRecommended = OnboardingCatalog.RecommendsValorantConfig(selectedGame);
        var grid = ChoiceGrid();
        grid.Columns = 1; // full-width rows keep the read-only details readable in either language
        body.AddChild(grid);
        AddChoice(grid, L("Import VALORANT settings (read-only)", "Importar ajustes de VALORANT (solo lectura)"),
            importRecommended ? L("RECOMMENDED · sensitivity, crosshair, keybinds, display", "RECOMENDADA · sensibilidad, mira, controles y pantalla")
                : L("READ-ONLY · sensitivity, crosshair, keybinds, display", "SOLO LECTURA · sensibilidad, mira, controles y pantalla"),
            useValorantConfig, () => SelectSource(true));
        AddChoice(grid, L("Standard app defaults", "Valores predeterminados de la aplicación"),
            !importRecommended ? L("RECOMMENDED FOR THIS TRAINING INTENT", "RECOMENDADA PARA ESTA INTENCIÓN DE ENTRENAMIENTO")
                : L("USE CA-VAL-AIM'S OWN DEFAULTS", "USAR LOS VALORES PROPIOS DE CA-VAL-AIM"),
            !useValorantConfig, () => SelectSource(false));
    }

    GridContainer ChoiceGrid()
    {
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", (int)(12 * K));
        grid.AddThemeConstantOverride("v_separation", (int)(10 * K));
        return grid;
    }

    void AddChoice(GridContainer grid, string label, string? sub, bool selected, Action select)
    {
        var button = ActionButton(label, VButton.Look.Select, select, 0, 68, 19);
        button.Sub = sub;
        button.Selected = selected;
        button.Align = HorizontalAlignment.Left;
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        grid.AddChild(button);
        if (selected || initialFocus == null) initialFocus = button;
    }

    FocusButton ActionButton(string label, VButton.Look look, Action onClick, float width, float height, float fontPx = 17)
    {
        var button = new FocusButton
        {
            Label = label,
            Kind = look,
            K = K,
            FontPx = fontPx,
            SubPx = 12.5f,
            CustomMinimumSize = new Vector2(width * K, height * K),
        };
        button.Pressed += onClick;
        return button;
    }

    Label Wrapped(string text, Font font, float px, Color color,
        HorizontalAlignment align = HorizontalAlignment.Left) => new()
    {
        Text = text,
        LabelSettings = UiTheme.Label(font, px, K, color),
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        HorizontalAlignment = align,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        MouseFilter = MouseFilterEnum.Ignore,
    };

    /// <summary>VButton with keyboard/controller focus enabled and a visible focus outline.</summary>
    public partial class FocusButton : VButton
    {
        public FocusButton() => FocusMode = FocusModeEnum.All;

        public override void _Ready()
        {
            base._Ready();
            FocusEntered += QueueRedraw;
            FocusExited += QueueRedraw;
        }

        public override void _Draw()
        {
            base._Draw();
            if (!HasFocus()) return;
            float inset = Mathf.Max(2f, 3 * K);
            var rect = new Rect2(inset, inset, Mathf.Max(0, Size.X - 2 * inset), Mathf.Max(0, Size.Y - 2 * inset));
            DrawRect(rect, UiTheme.Accent, false, Mathf.Max(1.5f, 2 * K));
        }
    }
}
