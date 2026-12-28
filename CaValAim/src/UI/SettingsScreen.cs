using System.Globalization;
using Godot;
using CaValAim.Analysis;
using CaValAim.Audio;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Valorant;

namespace CaValAim.UI;

/// <summary>
/// Trainer settings grouped by category, with imported controls and app information in their own sections.
/// </summary>
public partial class SettingsScreen : ScreenBase
{
    public enum Page { General, Aim, Targets, Training, Video, Audio, Account, About }

    /// <summary>Page the next settings screen opens on (dev: --screen about).</summary>
    public static Page StartPage = Page.Aim;

    public Action? BackToPause { get; init; }

    protected override void Back() => (BackToPause ?? Main.I.ShowMenu)();

    Page page;
    bool stacked;
    int updateRev = -1, localRev = -1;
    float copyFlash;

    public SettingsScreen()
    {
        page = StartPage;
        StartPage = Page.Aim;
    }

    static readonly string[] WindowModes = { "Fullscreen", "Windowed Fullscreen", "Windowed" };
    static readonly string[] WindowModesEs = { "Pantalla completa", "Pantalla completa sin bordes", "Ventana" };
    static readonly int[] FpsCaps = { 0, 60, 144, 165, 240, 360 };
    static readonly int[] Dpis = { 400, 800, 1000, 1200, 1600, 2000, 3200 };
    internal static readonly string[] Qualities ={ "Competitive (Low)", "Medium", "High", "Ultra" };
    static readonly string[] QualitiesEs = { "Competitivo (bajo)", "Medio", "Alto", "Ultra" };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string AaName(int v) => v switch { -1 => "Default", 0 => "None", 1 => "MSAA 2x", 2 => "MSAA 4x", 3 => "FXAA", _ => v.ToString() };
    static string AaNameLocal(int v) => Loc.Spanish
        ? v switch { -1 => "Predeterminado", 0 => "Ninguno", 3 => "FXAA", _ => AaName(v) }
        : AaName(v);
    static string WM(int i) => (Loc.Spanish ? WindowModesEs : WindowModes)[Math.Clamp(i, 0, 2)];
    internal static string QualityName(int i) => (Loc.Spanish ? QualitiesEs : Qualities)[Math.Clamp(i, 0, 3)];
    static string Q(int v) => Loc.Spanish
        ? v switch { -1 => "Predeterminado", 0 => "Bajo", 1 => "Medio", 2 => "Alto", 3 => "Ultra", _ => v.ToString() }
        : v switch { -1 => "Default", 0 => "Low", 1 => "Medium", 2 => "High", 3 => "Ultra", _ => v.ToString() };
    static string B(bool? b) => b == null ? Loc.T("Default") : b.Value ? Loc.T("On") : Loc.T("Off");
    static int Wrap(int v, int min, int max) => v < min ? max : v > max ? min : v;

    readonly List<Action> refreshers = new();
    float reimportFlash;
    DrawBox? reimportNote;

    static Main App => Main.I;
    static AppSettings St => Main.I.Settings;
    static string L(string es, string en) => Loc.Spanish ? es : en;

    protected override bool AnimatedBackdrop => false;

    protected override void Build()
    {
        AddChild(new MinimalBackdrop());
        refreshers.Clear();
        float k = K;
        float vw = GetViewportRect().Size.X;
        bool compact = vw / k < 950;
        stacked = compact || (page == Page.About && vw / k < 1420);
        var root = Margins(VBox(18 * k), 44 * k, 24 * k, 44 * k, 24 * k);
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(root);
        var col = (VBoxContainer)root.GetChild(0);

        var head = HBox(16 * k);
        var title = Heading("SETTINGS", L("LOS CAMBIOS SE GUARDAN AL INSTANTE", "CHANGES ARE SAVED IMMEDIATELY"));
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(BackLink(Back));
        col.AddChild(head);

        var categories = new[]
        {
            (Page.Aim, L("Sensibilidad y mira", "Sensitivity and crosshair")), (Page.General, L("Idioma", "Language")),
            (Page.Targets, L("Objetivos", "Targets")), (Page.Training, L("Entrenamiento", "Training")),
            (Page.Video, L("Vídeo", "Video")), (Page.Audio, "Audio"), (Page.Account, "VALORANT"),
            (Page.About, L("Acerca de", "About")),
        };
        int selected = Array.FindIndex(categories, x => x.Item1 == page);
        var groups = HBox(22 * k);
        groups.SizeFlagsVertical = SizeFlags.ExpandFill;
        if (compact)
        {
            var picker = new OptionButton { CustomMinimumSize = new Vector2(0, 42 * k) };
            foreach (var (_, label) in categories) picker.AddItem(label);
            picker.Select(selected);
            picker.ItemSelected += i => Open(categories[(int)i].Item1);
            col.AddChild(picker);
        }
        else
        {
            var nav = VBox(6 * k);
            nav.CustomMinimumSize = new Vector2(214 * k, 0);
            groups.AddChild(nav);
            foreach (var (pg, label) in categories)
            {
                var b = Btn(label, VButton.Look.Select, () => Open(pg), 214, 44, 16);
                b.Selected = pg == page;
                nav.AddChild(b);
            }
        }
        col.AddChild(groups);
        var content = HBox(18 * k);
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        groups.AddChild(content);
        if (page == Page.About)
        {
            BuildAbout(content);
            col.AddChild(Lbl(L("Software libre GPL-3.0 · Proyecto independiente de Riot Games",
                "GPL-3.0 free software · Independent of Riot Games"), UiTheme.Body, 13, UiTheme.Faint));
        }
        else if (page == Page.Account) BuildImported(content);
        else
        {
            var panel = Column(content, categories[selected].Item2.ToUpperInvariant(), null, 1);
            switch (page)
            {
                case Page.General: BuildGeneral(panel); break;
                case Page.Aim: BuildAim(panel); break;
                case Page.Targets: BuildTargets(panel); break;
                case Page.Training: BuildTraining(panel); break;
                case Page.Video: BuildVideo(panel); break;
                case Page.Audio: BuildAudio(panel); break;
            }
        }
        void Open(Page next) { if (page != next) { page = next; Rebuild(); } }
        updateRev = UpdateCheck.Revision;
        localRev = ProviderGateway.ProviderFor(St) == "local" ? LocalModelManager.Default.Revision : -1;
        RefreshAll();
    }

    protected override void Tick(float dt)
    {
        if (reimportFlash > 0) { reimportFlash -= dt; reimportNote?.QueueRedraw(); }
        if (copyFlash > 0) { copyFlash -= dt; RefreshAll(); }
        if (updateRev != UpdateCheck.Revision) { updateRev = UpdateCheck.Revision; RefreshAll(); }
        if (ProviderGateway.ProviderFor(St) == "local" && localRev != LocalModelManager.Default.Revision)
        {
            localRev = LocalModelManager.Default.Revision;
            RefreshAll();
        }
    }

    VBoxContainer Column(HBoxContainer cols, string title, string? caption, float ratio)
    {
        var p = new VPanel { Title = title, Caption = caption, K = K, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = ratio };
        cols.AddChild(p);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        p.AddChild(scroll);
        var v = VBox(4 * K);
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(v);
        return v;
    }

    public void RefreshAll()
    {
        foreach (var r in refreshers) r();
    }

    void Changed()
    {
        St.Save();
        RefreshAll();
    }

    // ---------------- left column ----------------

    void BuildGeneral(VBoxContainer v)
    {
        float k = K;
        v.AddChild(new SectionLabel { Text = "LANGUAGE", K = k });
        v.AddChild(Segmented("Interface language", new[] { "ENGLISH", "ESPAÑOL" }, () => St.Language == "es" ? 1 : 0,
            i => App.SetLanguage(i == 1 ? "es" : "en"),
            note: () => "The whole interface changes immediately"));
        v.AddChild(Spacer(0, 6 * k));
        v.AddChild(new SectionLabel { Text = L("ENTRENAMIENTO Y CONFIGURACIÓN", "TRAINING AND CONFIGURATION"), K = k });
        v.AddChild(Selector(L("Juego objetivo", "Training game"), () => OnboardingCatalog.DisplayName(St.TrainingGame), d =>
        {
            int index = OnboardingCatalog.Games.ToList().FindIndex(game => game.Id == OnboardingCatalog.NormalizeGame(St.TrainingGame));
            index = Wrap(index + d, 0, OnboardingCatalog.Games.Count - 1);
            St.TrainingGame = OnboardingCatalog.Games[index].Id;
        }, note: () => L("Solo indica tu objetivo; no importa ni simula otros juegos", "Training intent only; it does not import or simulate other games")));
        v.AddChild(Segmented(L("Origen de la configuración", "Configuration source"), new[] { L("ESTÁNDAR", "STANDARD"), "VALORANT" },
            () => St.UseValorantConfig ? 1 : 0, i =>
            {
                St.UseValorantConfig = i == 1;
                App.ApplyConfigurationChoice();
            }, note: () => St.UseValorantConfig
                ? L("Lectura de sensibilidad, mira, controles y vídeo de VALORANT; nunca los modifica", "Read-only VALORANT sensitivity, crosshair, keybinds and display; never modifies them")
                : L("Valores predeterminados de CA-VAL-AIM; no lee la configuración de VALORANT", "CA-VAL-AIM defaults; does not read VALORANT configuration")));
    }

    void BuildAccount(VBoxContainer v)
    {
        float k = K;
        v.AddChild(new SectionLabel { Text = "VALORANT ACCOUNT", K = k });
        v.AddChild(Selector("Account", () =>
            {
                if (App.Accounts.Count == 0) return "None found";
                var a = CurrentAccount();
                return $"{a.ShortId}… · {a.Region} · {(a.Sens?.ToString("0.###", Inv) ?? "?")}";
            },
            d =>
            {
                if (App.Accounts.Count == 0) return;
                int idx = Math.Max(0, App.Accounts.IndexOf(CurrentAccount()));
                St.AccountId = App.Accounts[(idx + d + App.Accounts.Count) % App.Accounts.Count].Id;
                App.Reimport();
                UiTheme.ConfirmSound();
            },
            enabled: () => App.Accounts.Count > 1,
            note: () => App.Accounts.Count == 0
                ? Loc.Spanish ? "No se ha encontrado la configuración de VALORANT en este PC" : "No Valorant config folder found on this PC"
                : Loc.Spanish
                    ? $"{App.Accounts.Count} encontradas{(CurrentAccount().IsLastUsed ? " · esta se usó la última" : "")}"
                    : $"{App.Accounts.Count} found{(CurrentAccount().IsLastUsed ? " · this one was used last" : "")}"));

    }

    void BuildAim(VBoxContainer v)
    {
        float k = K;
        v.AddChild(new SectionLabel { Text = "SENSITIVITY", K = k });
        v.AddChild(Segmented("Sensitivity source", new[] { "VALORANT", "CUSTOM" }, () => St.UseSensOverride ? 1 : 0, i =>
        {
            bool custom = i == 1;
            if (custom && !St.UseSensOverride) St.SensOverride = App.Valorant.Sensitivity;
            St.UseSensOverride = custom;
        }));
        v.AddChild(SensRow());
        v.AddChild(Selector("Mouse DPI", () => St.Dpi.ToString(),
            d => St.Dpi = Dpis[Wrap(Array.IndexOf(Dpis, St.Dpi) + d, 0, Dpis.Length - 1)],
            note: () => L("Calcula los cm/360 y conserva el giro físico de tus perfiles por categoría.",
                "Calculates cm/360 and preserves the physical rotation of category profiles.")));
        v.AddChild(SensSummary());
        if (BackToPause == null)
        {
            v.AddChild(Btn(L("PERFILES POR CATEGORÍA", "CATEGORY PROFILES"), VButton.Look.Secondary, App.ShowSensLab, 230, 40, 15));
            v.AddChild(Btn(L("CONVERTIDOR ENTRE JUEGOS", "GAME SENSITIVITY CONVERTER"), VButton.Look.Secondary,
                App.ShowSensitivityConverter, 260, 40, 15));
        }

        // Crosshair: VALORANT's imported profile, or CA-VAL-AIM's own code: the Crosshair Finder's result or a pasted code
        // (CA-VAL-AIM only; VALORANT is never changed).
        v.AddChild(Spacer(0, 6 * k));
        v.AddChild(new SectionLabel { Text = "CROSSHAIR", K = k });
        v.AddChild(Segmented("Crosshair", new[] { "VALORANT", "CUSTOM" }, () => St.UseFinderCrosshair && CrosshairCode.Finder != null ? 1 : 0,
            i => St.UseFinderCrosshair = i == 1 && CrosshairCode.Finder != null,
            note: () => CrosshairCode.Finder is not { } f ? "Run the Crosshair Finder (Coach) or paste a code below for a second option"
                : St.UseFinderCrosshair ? $"{f.Name} · CA-VAL-AIM only" : "Your imported VALORANT crosshair"));
        v.AddChild(NoteRow(() => !St.UseFinderCrosshair && App.Valorant.Found ? App.Valorant.CrosshairNote : null));
        v.AddChild(new CrosshairPreview { K = k, BoxHeight = 120, Backdrop = CrosshairBackdrop });
        v.AddChild(CrosshairHintRow());
        v.AddChild(CodeRow("Code of the crosshair CA-VAL-AIM uses now", () => CrosshairCode.EffectiveCode));
        if (!string.IsNullOrWhiteSpace(St.LastFinderCrosshairCode))
            v.AddChild(CodeRow("Last Crosshair Finder result", () => St.LastFinderCrosshairCode ?? ""));
        v.AddChild(PasteRow());
    }

    void BuildTargets(VBoxContainer v)
    {
        float k = K;
        v.AddChild(Selector("Enemy highlight",
            () => St.EnemyColorOverride < 0 ? $"Valorant ({UiTheme.EnemyColorNames[Math.Clamp(App.Valorant.EnemyHighlight, 0, 3)]})"
                : St.EnemyColorOverride == 4 ? L("Custom", "Personalizado")
                : UiTheme.EnemyColorNames[Math.Clamp(St.EnemyColorOverride, 0, 3)],
            d => St.EnemyColorOverride = Wrap(St.EnemyColorOverride + d, -1, 4), swatch: () => App.EnemyColor));
        var pickerRow = HBox(10 * k);
        pickerRow.AddChild(Lbl(L("Custom colour", "Color personalizado"), UiTheme.Body, 14, UiTheme.TextSoft));
        var picker = new ColorPickerButton
        {
            Color = App.EnemyColor, EditAlpha = false,
            CustomMinimumSize = new Vector2(170 * k, 38 * k), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        picker.ColorChanged += c =>
        {
            St.EnemyColorCustom = "#" + c.ToHtml(false);
            St.EnemyColorOverride = 4;
            Changed();
        };
        pickerRow.AddChild(picker);
        v.AddChild(pickerRow);
        v.AddChild(Segmented("Enemy outlines + fresnel", new[] { "OFF", "ON" }, () => St.Outlines ? 1 : 0, i => St.Outlines = i == 1));
        v.AddChild(Segmented("Aim drill targets", new[] { "VALORANT", "CLASSIC" }, () => St.TargetStyle == Target.StyleClassic ? 1 : 0,
            i => St.TargetStyle = i == 1 ? Target.StyleClassic : Target.StyleValorant,
            note: () => St.TargetStyle == Target.StyleClassic ? "Solid spheres in the highlight colour" : "Dark body + highlight outline, like VALORANT enemies"));
    }

    /// <summary>A warning line (hidden while <paramref name="text"/> returns null).</summary>
    Control NoteRow(Func<string?> text)
    {
        float k = K;
        var row = HBox(8 * k);
        var mark = Lbl("!", UiTheme.Body, 16, UiTheme.Warn);
        mark.CustomMinimumSize = new Vector2(18 * k, 0);
        mark.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        var lbl = Lbl("", UiTheme.Body, 14, UiTheme.Text);
        lbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        lbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(Spacer(2 * k, 0));
        row.AddChild(mark);
        row.AddChild(lbl);
        void Refresh()
        {
            var t = text();
            row.Visible = t != null;
            lbl.Text = t ?? "";
        }
        Refresh();
        refreshers.Add(Refresh);
        return row;
    }

    /// <summary>"Paste a crosshair code": uses a VALORANT code from the clipboard as CA-VAL-AIM's CUSTOM crosshair (for
    /// accounts whose profiles VALORANT keeps online, or to try a pro's crosshair). VALORANT itself is never changed.</summary>
    Control PasteRow()
    {
        float k = K;
        var row = HBox(12 * k);
        row.CustomMinimumSize = new Vector2(0, 50 * k);
        var txt = new DrawBox
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            OnDraw = d =>
            {
                float cy = d.Size.Y / 2;
                int ls = UiTheme.Fs(14, k);
                Gfx.TextFit(d, UiTheme.Body, "Use a crosshair code", 10 * k, Gfx.Mid(cy - 9 * k, ls), ls, UiTheme.Dim, d.Size.X - 10 * k);
                Gfx.TextFit(d, UiTheme.Body, "Copy it in VALORANT (Export Profile Code), then PASTE here", 10 * k, Gfx.Mid(cy + 10 * k, ls), ls, UiTheme.Text, d.Size.X - 10 * k);
            },
        };
        row.AddChild(txt);
        VButton? paste = null;
        void Flash(string label)
        {
            paste!.Label = label;
            paste.QueueRedraw();
            GetTree().CreateTimer(2.5).Timeout += () => { if (IsInstanceValid(paste)) { paste.Label = "PASTE"; paste.QueueRedraw(); } };
        }
        paste = Btn("PASTE", VButton.Look.Secondary, () =>
        {
            string code = (DisplayServer.ClipboardGet() ?? "").Trim();
            if (CrosshairCode.Decode(code) == null) { Flash("NOT A CODE"); return; }
            St.FinderCrosshairCode = code;
            St.FinderCrosshairTab = null; // a pasted code is the whole profile
            St.UseFinderCrosshair = true;
            Flash("USED ✓");
            Changed();
        }, 110, 36, 16);
        paste.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        paste.TooltipText = "Uses the crosshair code on your clipboard in CA-VAL-AIM (Crosshair → CUSTOM). VALORANT isn't changed.";
        row.AddChild(paste);
        return row;
    }

    /// <summary>Range wall with a dummy head under the crosshair (the preview's backdrop).</summary>
    void CrosshairBackdrop(DrawBox d)
    {
        float k = K;
        var s = d.Size;
        var c = (s / 2).Floor();
        float floorY = c.Y + 52 * k;
        Gfx.VGradient(d, new Rect2(0, 0, s.X, floorY), Color.Color8(96, 112, 126), Color.Color8(74, 88, 100));
        Gfx.VGradient(d, new Rect2(0, floorY, s.X, s.Y - floorY), Color.Color8(58, 66, 76), Color.Color8(40, 46, 54));
        var enemy = App.EnemyColor;
        var body = Color.Color8(120, 128, 136);
        float hr = 8 * k, ow = 2f * Mathf.Max(1, k);
        var torso = new Rect2(c.X - 20 * k, c.Y + hr + 4 * k, 40 * k, s.Y - (c.Y + hr + 4 * k));
        d.DrawRect(torso.Grow(ow), enemy);
        d.DrawCircle(c, hr + ow, enemy);
        d.DrawRect(torso, body);
        d.DrawCircle(c, hr, body.Lightened(0.08f));
        d.DrawRect(new Rect2(Vector2.Zero, s).Grow(-1), new Color(UiTheme.Text, 0.12f), false, Mathf.Max(1, k));
    }

    /// <summary>Visibility hint for the imported VALORANT crosshair (same check as the Lock-In setup check); refreshed on re-import.</summary>
    Control CrosshairHintRow()
    {
        float k = K;
        var row = HBox(8 * k);
        var mark = Lbl("", UiTheme.Body, 16, UiTheme.Good);
        mark.CustomMinimumSize = new Vector2(18 * k, 0);
        mark.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        var text = Lbl("", UiTheme.Body, 14, UiTheme.Dim);
        text.MouseFilter = MouseFilterEnum.Pass;
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(Spacer(2 * k, 0));
        row.AddChild(mark);
        row.AddChild(text);
        void Refresh()
        {
            var hint = Modes.CrosshairHint.ForImported();
            row.Visible = hint != null;
            if (hint is not { } h) return;
            mark.Text = h.Ok ? "✓" : "!";
            mark.LabelSettings.FontColor = h.Ok ? UiTheme.Good : UiTheme.Warn;
            text.Text = h.Ok ? "Your VALORANT crosshair stands out on common map colours." : h.Long;
            text.TooltipText = h.Ok ? h.Long : "";
            text.LabelSettings.FontColor = h.Ok ? UiTheme.Dim : UiTheme.Text;
        }
        Refresh();
        refreshers.Add(Refresh);
        return row;
    }

    /// <summary>A VALORANT crosshair code with a COPY button (paste it in VALORANT → Settings → Crosshair → Import Profile Code).</summary>
    Control CodeRow(string label, Func<string> code)
    {
        float k = K;
        var row = HBox(12 * k);
        row.CustomMinimumSize = new Vector2(0, 50 * k);
        // The whole code, wrapped anywhere (a split profile's code is long): what you see is what COPY copies.
        var txt = VBox(2 * k);
        txt.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        txt.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var head = Lbl(label, UiTheme.Body, 14, UiTheme.Dim);
        var body = Lbl(code(), UiTheme.Body, 13, UiTheme.Text);
        body.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        body.MouseFilter = MouseFilterEnum.Pass;
        txt.AddChild(head);
        txt.AddChild(body);
        refreshers.Add(() => { var c = code(); if (body.Text != c) body.Text = c; });
        var pad = Margins(txt, 10 * k, 0, 0, 0);
        pad.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(pad);
        VButton? copy = null;
        copy = Btn("COPY", VButton.Look.Secondary, () =>
        {
            DisplayServer.ClipboardSet(code());
            copy!.Label = "COPIED ✓";
            copy.QueueRedraw();
            GetTree().CreateTimer(2.0).Timeout += () => { if (IsInstanceValid(copy)) { copy.Label = "COPY"; copy.QueueRedraw(); } };
        }, 110, 36, 16);
        copy.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        copy.TooltipText = "Copy, then paste it in VALORANT: Settings → Crosshair → Import Profile Code";
        row.AddChild(copy);
        return row;
    }

    static ValorantAccount CurrentAccount() => App.Accounts.FirstOrDefault(x => x.Id == App.Valorant.AccountId) ?? App.Accounts[0];

    Control SensSummary()
    {
        float k = K;
        var d = new DrawBox { CustomMinimumSize = new Vector2(0, 84 * k), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        d.OnDraw = b =>
        {
            var r = new Rect2(0, 6 * k, b.Size.X, b.Size.Y - 12 * k);
            // flat readout: hairline box, one accent tick, three numbers
            Mn.Card(b, r, k);
            b.DrawRect(new Rect2(r.Position.X, r.Position.Y, Mathf.Max(1.5f, 2.2f * k), r.Size.Y), new Color(UiTheme.Accent, 0.65f));
            float sens = App.Sens;
            (string L, string V)[] items =
            {
                ("SENSITIVITY", sens.ToString("0.###", Inv)),
                ("eDPI", (sens * St.Dpi).ToString("0", Inv)),
                ("CM / 360°", Loc.Numeric(PlayerView.Cm360(sens, St.Dpi).ToString("0.0", Inv))),
            };
            float cw = r.Size.X / items.Length;
            int ls = UiTheme.Fs(11, k), vs = UiTheme.Fs(30, k);
            for (int i = 0; i < items.Length; i++)
            {
                float cx = r.Position.X + cw * (i + 0.5f);
                Gfx.TextC(b, UiTheme.Light, items[i].V, cx, r.Position.Y + 42 * k, vs, i == 0 && St.UseSensOverride ? UiTheme.Warn : UiTheme.Text);
                Gfx.TextC(b, UiTheme.HudWide, items[i].L, cx, r.Position.Y + 62 * k, ls, UiTheme.Dim);
                if (i > 0) b.DrawRect(new Rect2(r.Position.X + cw * i, r.Position.Y + 14 * k, 1, r.Size.Y - 28 * k), new Color(UiTheme.Text, 0.08f));
            }
        };
        refreshers.Add(d.QueueRedraw);
        return d;
    }

    // ---------------- middle column ----------------

    void BuildVideo(VBoxContainer v)
    {
        float k = K;
        v.AddChild(new SectionLabel { Text = "DISPLAY", K = k });
        v.AddChild(Selector("Display mode",
            () => St.WindowModeOverride < 0 ? $"Valorant ({WM(App.Valorant.WindowMode)})" : WM(St.WindowModeOverride),
            d => { St.WindowModeOverride = Wrap(St.WindowModeOverride + d, -1, 2); App.ApplyDisplay(); }));
        int monCount = Math.Max(1, DisplayServer.GetScreenCount());
        string MonName(int i) { var s = DisplayServer.ScreenGetSize(i); return $"#{i + 1} · {s.X}×{s.Y}"; }
        v.AddChild(Selector("Monitor",
            () => St.MonitorOverride < 0 ? $"Valorant ({MonName(Math.Clamp(App.Valorant.MonitorIndex, 0, monCount - 1))})" : MonName(Math.Min(St.MonitorOverride, monCount - 1)),
            d => { St.MonitorOverride = Wrap(St.MonitorOverride + d, -1, monCount - 1); App.ApplyDisplay(); },
            enabled: () => monCount > 1 || St.MonitorOverride >= 0));
        v.AddChild(Selector("VSync",
            () => St.VSyncOverride < 0 ? $"Valorant ({(App.Valorant.VSync ? Loc.T("On") : Loc.T("Off"))})" : St.VSyncOverride == 1 ? Loc.T("On") : Loc.T("Off"),
            d => { St.VSyncOverride = Wrap(St.VSyncOverride + d, -1, 1); App.ApplyFps(); }));
        v.AddChild(Selector("FPS cap",
            () => St.FpsCapOverride < 0 ? $"Valorant ({(App.Valorant.FrameRateLimit <= 0 ? Loc.T("Unlimited") : App.Valorant.FrameRateLimit.ToString("0", Inv))})"
                : St.FpsCapOverride == 0 ? Loc.T("Unlimited") : St.FpsCapOverride.ToString(),
            d =>
            {
                int fi = St.FpsCapOverride < 0 ? -1 : Array.IndexOf(FpsCaps, St.FpsCapOverride);
                fi = Wrap(fi + d, -1, FpsCaps.Length - 1);
                St.FpsCapOverride = fi < 0 ? -1 : FpsCaps[fi];
                App.ApplyFps();
            }));
        v.AddChild(Segmented(L("Show FPS + ms", "Mostrar FPS + ms"), new[] { "OFF", "ON" },
            () => St.ShowFps ? 1 : 0, i => St.ShowFps = i == 1,
            note: () => L("Frame rate and frame time in the top-right corner during drills. VALORANT's own FPS counter setting keeps working too.",
                "Fotogramas por segundo y milisegundos por fotograma arriba a la derecha durante los ejercicios. El contador de FPS de VALORANT también sigue funcionando.")));

        v.AddChild(Spacer(0, 6 * k));
        v.AddChild(new SectionLabel { Text = "GRAPHICS", K = k });
        v.AddChild(Selector("Graphics quality", () => QualityName(St.Quality),
            d => St.Quality = Wrap(St.Quality + d, 0, 3),
            note: () => "Applies on next drill"));
        v.AddChild(Segmented(L("Map lighting", "Iluminación del mapa"),
            new[] { L("Map default", "Del mapa"), L("Day", "Día"), L("Dusk", "Atardecer"), L("Night", "Noche") },
            () => Math.Clamp(St.MapMood, 0, 3), i => St.MapMood = i,
            note: () => L("Sun, sky and fog mood for every map. Applies on the next drill.",
                "Sol, cielo y niebla de todos los mapas. Se aplica en el próximo ejercicio.")));

        Color ParseHex(string hex, Color fallback)
        {
            string h = (hex ?? "").Trim().TrimStart('#');
            if (h.Length < 6 || !int.TryParse(h[..6], System.Globalization.NumberStyles.HexNumber, null, out int rgb)) return fallback;
            return new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);
        }
        void TintRow(string label, string hex, Action<string> set)
        {
            var row = HBox(10 * k);
            row.AddChild(Lbl(label, UiTheme.Body, 14, UiTheme.TextSoft));
            var picker = new ColorPickerButton
            {
                Color = ParseHex(hex, Colors.White), EditAlpha = false,
                CustomMinimumSize = new Vector2(170 * k, 38 * k), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            picker.ColorChanged += c => { set("#" + c.ToHtml(false)); Changed(); };
            row.AddChild(picker);
            v.AddChild(row);
        }
        TintRow(L("Wall colour", "Color de paredes"), St.WallColorCustom ?? "", h => St.WallColorCustom = (h == "#ffffff" ? "" : h));
        TintRow(L("Floor colour", "Color de suelo"), St.FloorColorCustom ?? "", h => St.FloorColorCustom = (h == "#ffffff" ? "" : h));
        v.AddChild(NoteRow(() => L("White = the map's own colours. Applies on the next drill.",
            "Blanco = colores propios del mapa. Se aplica en el próximo ejercicio.")));

    }

    void BuildTraining(VBoxContainer v)
    {
        float k = K;
        v.AddChild(new SectionLabel { Text = "DRILLS", K = k });
        v.AddChild(Segmented(L("Calentamiento libre", "Unscored warm-up"), new[] { "OFF", "ON" },
            () => St.UnscoredWarmup ? 1 : 0, i => St.UnscoredWarmup = i == 1,
            note: () => L("Los ejercicios libres se inician sin coach, puntos ni búsqueda de sensibilidad.", "Free practice starts with the coach, points and sensitivity search paused.")));
        v.AddChild(Segmented(L("Armas de VALORANT", "VALORANT weapons"), new[] { "OFF", "ON" }, () => St.ValorantWeapons ? 1 : 0,
            i => St.ValorantWeapons = i == 1,
            note: () => St.ValorantWeapons
                ? L("Cada ejercicio equipa su arma de VALORANT · se aplica en el próximo ejercicio.", "Every drill equips its VALORANT gun · applies on next drill")
                : L("Sin arma en mano: las balas van 100% donde apunta tu mira, sin dispersión, retroceso, zoom ni recargas, como un entrenador de mira normal · se aplica en el próximo ejercicio.", "No gun in hand: bullets go 100% where your crosshair points — no spread, recoil, zoom or reload, like a plain aim trainer · applies on next drill")));
        v.AddChild(Segmented("Primary rifle", new[] { "VANDAL", "PHANTOM" }, () => St.PrimaryRifle == 1 ? 1 : 0,
            i => St.PrimaryRifle = i,
            note: () => St.ValorantWeapons
                ? "Used by every drill that accepts a rifle; Vandal Spray and Phantom Spray keep their own"
                : "Ignored while VALORANT weapons are OFF (every drill uses the weaponless trainer gun)"));
        v.AddChild(Selector("Ammo",
            () => St.AmmoMode switch { -1 => "Drill default", 0 => "Real magazines", _ => "Infinite" },
            d => St.AmmoMode = Wrap(St.AmmoMode + d, -1, 1),
            note: () => St.AmmoMode switch
            {
                -1 => "Each drill decides (aim drills: infinite; bot drills: reloads)",
                0 => "Magazines and reserve run out",
                _ => "No reloading, unlimited reserve",
            }));
        v.AddChild(Spacer(0, 6 * k));
        v.AddChild(new SectionLabel { Text = "GAMEPLAY", K = k });
        v.AddChild(Selector("Difficulty tier", () => { var t = Difficulty.Get(St.Tier); return $"{t.Name} · {t.Ranks}"; },
            d => St.Tier = Wrap(St.Tier + d, 0, 4),
            emblem: () => St.Tier,
            note: () => Loc.Spanish
                ? $"Los bots reaccionan en ~{Difficulty.Get(St.Tier).Bot.ReactMs:0} ms"
                : $"Bots react in ~{Difficulty.Get(St.Tier).Bot.ReactMs:0} ms"));
        v.AddChild(Segmented("Viewmodel (first-person gun)", new[] { "OFF", "ON" }, () => St.ViewModel ? 1 : 0, i => St.ViewModel = i == 1,
            note: () => "Applies on next drill"));
        v.AddChild(Segmented("Guide line", new[] { "OFF", "LINE", "LINE + ROUTE" }, () => Math.Clamp(St.GuideLine, 0, 2), i => St.GuideLine = i,
            note: () => St.GuideLine switch
            {
                0 => "No guide",
                1 => "A line from the crosshair to the nearest target",
                _ => "Aim line, plus the shortest route to the nearest enemy on map drills",
            }));
        v.AddChild(Segmented(L("Consejos durante el ejercicio", "Tips during practice"), new[] { "OFF", "ON" },
            () => St.LiveCoach ? 1 : 0, i => St.LiveCoach = i == 1,
            note: () => L("El resumen y el consejo final aparecen al terminar una ronda evaluada.", "Scored rounds always end with a summary and a tip.")));
        string ProviderLabel(string id) => id switch
        {
            "openai" => "OpenAI", "grok" => "Grok / xAI", "anthropic" => "Anthropic Claude",
            "gemini" => "Google Gemini", "local" => L("IA local", "Local AI"), _ => "NVIDIA Bolt",
        };
        string SelectedProvider() => ProviderGateway.ProviderFor(St);
        bool HasStoredProviderKey() => St.AiApiKeysProtected.ContainsKey(SelectedProvider())
            || SelectedProvider() == "nvidia" && !string.IsNullOrWhiteSpace(St.AiApiKeyProtected);
        v.AddChild(Selector("AI PROVIDER", () => ProviderLabel(SelectedProvider()), d =>
        {
            int index = Array.IndexOf(ProviderGateway.ProviderIds, SelectedProvider());
            index = Wrap(index + d, 0, ProviderGateway.ProviderIds.Length - 1);
            St.AiProvider = ProviderGateway.ProviderIds[index];
            St.AiModelOverride = null;
            Callable.From(Rebuild).CallDeferred();
        }, note: () => SelectedProvider() == "local"
            ? L("Sin clave ni nube · descargas solo cuando tú las inicias", "No key or cloud · downloads only when you start them")
            : $"{ProviderGateway.ModelFor(St, SelectedProvider())} · " + L("tu propia clave · el proveedor puede cobrar", "your own key · provider charges may apply")));
        string keyError = "";
        v.AddChild(Segmented("AI ANALYSIS", new[] { "OFF", "ON" },
            () => St.AiCoachEnabled ? 1 : 0, i => St.AiCoachEnabled = i == 1,
            note: () => keyError.Length > 0 ? keyError : SelectedProvider() == "local"
                ? L("El modelo y el runtime deben estar descargados y verificados", "The model and runtime must be downloaded and verified")
                : St.AiCoachEnabled && NimCoach.Available
                    ? HasStoredProviderKey()
                        ? L("Clave cifrada por usuario · análisis activado", "Per-user encrypted key · analysis enabled")
                        : L("Clave del entorno · análisis activado", "Environment key · analysis enabled")
                    : L("Cifrado DPAPI por usuario de Windows · requiere tu propia clave", "Per-Windows-user DPAPI encryption · requires your own key")));
        if (SelectedProvider() != "local")
        {
            var keyRow = HBox(8 * k);
            keyRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var keyEdit = new LineEdit
            {
                PlaceholderText = L("Clave API del proveedor", "Provider API key"), Secret = true, MaxLength = 512,
                SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 36 * k),
                TooltipText = L("Pega tu clave y pulsa Intro o GUARDAR CLAVE; nunca se escribe en texto plano", "Paste your key and press Enter or SAVE KEY; it is never written in plaintext"),
            };
            StyleEdit(keyEdit, k, 16);
            void SaveKey()
            {
                if (ProviderGateway.StoreApiKey(St, SelectedProvider(), keyEdit.Text))
                {
                    keyEdit.Text = "";
                    keyError = "";
                    St.AiCoachEnabled = true;
                }
                else keyError = L("Introduce una clave válida para el proveedor seleccionado", "Enter a valid key for the selected provider");
                Changed();
            }
            keyEdit.TextSubmitted += _ => { SaveKey(); keyEdit.ReleaseFocus(); };
            keyRow.AddChild(keyEdit);
            keyRow.AddChild(Btn(L("GUARDAR CLAVE", "SAVE KEY"), VButton.Look.Secondary, SaveKey, 132, 36, 13));
            keyRow.AddChild(Btn(L("BORRAR", "CLEAR"), VButton.Look.Ghost, () =>
            {
                ProviderGateway.ClearApiKey(St, SelectedProvider());
                St.AiCoachEnabled = false;
                keyEdit.Text = "";
                keyError = "";
                Changed();
            }, 92, 36, 13));
            v.AddChild(keyRow);
        }
        else BuildLocalAi(v);
        v.AddChild(Segmented("Weapon hand", new[] { "RIGHT", "LEFT" }, () => St.LeftHandedWeapon ? 1 : 0, i => St.LeftHandedWeapon = i == 1,
            note: () => Main.I.Valorant.Found
                ? Loc.Spanish
                    ? $"Se aplica en el siguiente ejercicio · VALORANT usa {(Main.I.Valorant.LeftHanded ? "izquierda" : "derecha")}"
                    : $"Applies on next drill · VALORANT uses {(Main.I.Valorant.LeftHanded ? "left" : "right")}"
                : Loc.Spanish ? "Se aplica en el siguiente ejercicio" : "Applies on next drill"));

    }

    void BuildLocalAi(VBoxContainer v)
    {
        float k = K;
        var manager = LocalModelManager.Default;
        var tier = LocalModelManager.ParseTier(St.LocalModelTier) ?? LocalModelTier.Light;
        var model = LocalModelManager.Definition(tier);
        v.AddChild(Spacer(0, 8 * k));
        v.AddChild(new SectionLabel { Text = L("IA LOCAL · DESCARGAS OPCIONALES", "LOCAL AI · OPTIONAL DOWNLOADS"), K = k });
        v.AddChild(Selector(L("Modelo local", "Local model"), () => model.Label, d =>
        {
            int next = Wrap((int)tier + d, 0, 2);
            LocalModelManager.StopDefault();
            St.LocalModelTier = LocalModelManager.TierId((LocalModelTier)next);
            Callable.From(Rebuild).CallDeferred();
        }, note: () => L("Nada está preinstalado · la inferencia vuelve a verificar todo antes de ejecutarse", "Nothing is preinstalled · inference verifies everything again before running")));
        v.AddChild(NoteRow(() => L(
            $"{model.Label} · {model.TotalBytes:N0} bytes · {model.LicenseId}\n{string.Join("\n", model.Files.Select(file => $"{file.FileName}\n{file.Size:N0} bytes · SHA-256 {file.Sha256}"))}\nLICENSE: {model.LicenseUrl}",
            $"{model.Label} · {model.TotalBytes:N0} bytes · {model.LicenseId}\n{string.Join("\n", model.Files.Select(file => $"{file.FileName}\n{file.Size:N0} bytes · SHA-256 {file.Sha256}"))}\nLICENSE: {model.LicenseUrl}")));
        var runtime = LocalModelManager.RuntimeManifest;
        v.AddChild(NoteRow(() => $"llama.cpp {runtime.Version} · Vulkan x64 · {runtime.Archive.Size:N0} bytes · {runtime.LicenseId}\nSHA-256 {runtime.Archive.Sha256}\nLICENSE: {runtime.LicenseUrl}"));
        v.AddChild(NoteRow(() => L($"Carpeta real: {manager.RootDirectory}\nDebe ser escribible; Program Files no se eleva ni se sustituye silenciosamente.",
            $"Actual folder: {manager.RootDirectory}\nIt must be writable; Program Files is never silently elevated or substituted.")));
        v.AddChild(NoteRow(() => manager.IsDownloading
            ? $"{manager.Status} · {manager.Progress:P0}"
            : manager.Status + (manager.HasModelFiles(tier) && manager.HasRuntimeFiles(runtime)
                ? L(" · archivos presentes; se comprobarán antes de inferir", " · files present; verified again before inference") : "")));
        var row = HBox(8 * k);
        var downloadModel = Btn(L("DESCARGAR MODELO", "DOWNLOAD MODEL"), VButton.Look.Secondary,
            () => RunLocalDownload(() => manager.DownloadModelAsync(tier)), 224, 38, 12);
        downloadModel.Disabled = manager.IsDownloading;
        row.AddChild(downloadModel);
        var downloadRuntime = Btn(L("DESCARGAR RUNTIME", "DOWNLOAD RUNTIME"), VButton.Look.Secondary,
            () => RunLocalDownload(() => manager.DownloadRuntimeAsync(runtime)), 224, 38, 12);
        downloadRuntime.Disabled = manager.IsDownloading;
        row.AddChild(downloadRuntime);
        var cancel = Btn(L("CANCELAR", "CANCEL"), VButton.Look.Ghost, manager.CancelDownload, 128, 38, 12);
        cancel.Disabled = !manager.IsDownloading;
        row.AddChild(cancel);
        var delete = Btn(L("BORRAR MODELO", "DELETE MODEL"), VButton.Look.Ghost, () =>
        {
            try { manager.DeleteModel(tier); RefreshAll(); } catch (Exception e) { Log.Error($"Cannot delete local model: {e.Message}"); }
        }, 172, 38, 12);
        delete.Disabled = manager.IsDownloading || manager.IsServerRunning || !manager.HasModelFiles(tier);
        row.AddChild(delete);
        v.AddChild(row);
        refreshers.Add(() =>
        {
            downloadModel.Disabled = downloadRuntime.Disabled = manager.IsDownloading;
            cancel.Disabled = !manager.IsDownloading;
            delete.Disabled = manager.IsDownloading || manager.IsServerRunning || !manager.HasModelFiles(tier);
        });
    }

    void RunLocalDownload(Func<Task> action)
    {
        if (LocalModelManager.Default.IsDownloading) return;
        Task.Run(async () =>
        {
            try { await action().ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Error($"Optional local AI download: {e.Message}"); }
            finally { Callable.From(RefreshAll).CallDeferred(); }
        });
    }

    void BuildAudio(VBoxContainer v)
    {
        v.AddChild(Segmented(L("Mezcla de juego", "Game mix"), new[] { L("SUAVE", "SOFT"), L("CLÁSICA", "CLASSIC") },
            () => St.SoftGameAudio ? 0 : 1, i => { St.SoftGameAudio = i == 0; Sfx.I?.Play("phantom", .6f); }));
        v.AddChild(Selector(L("Disparos", "Gunshots"), () => $"{St.ShotVolume:P0}",
            d => { St.ShotVolume = Math.Clamp(St.ShotVolume + d * .05f, 0, 1); Sfx.I?.Play("phantom", .6f); },
            bar: () => St.ShotVolume));
        v.AddChild(Selector(L("Aciertos y fallos", "Hit and miss cues"), () => $"{St.FeedbackVolume:P0}",
            d => { St.FeedbackVolume = Math.Clamp(St.FeedbackVolume + d * .05f, 0, 1); Sfx.I?.Play("head"); },
            bar: () => St.FeedbackVolume));
        var previews = HBox(10 * K);
        previews.AddChild(Btn(L("PROBAR ACIERTO", "PREVIEW HIT"), VButton.Look.Secondary, () => Sfx.I?.Play("head"), 180, 40, 14));
        previews.AddChild(Btn(L("PROBAR FALLO", "PREVIEW MISS"), VButton.Look.Secondary, () => Sfx.I?.Play("miss"), 180, 40, 14));
        v.AddChild(previews);
        v.AddChild(Selector("Volume", () => $"{St.Volume * 100:0}%",
            d =>
            {
                St.Volume = Math.Clamp(MathF.Round((St.Volume + d * 0.05f) * 20f) / 20f, 0f, 1f);
                Sfx.Volume = St.Volume;
                Sfx.I?.Play("body");
            },
            bar: () => St.Volume));
        v.AddChild(Segmented("Interface sounds", new[] { "OFF", "ON" }, () => St.UiSounds ? 1 : 0, i =>
            {
                St.UiSounds = i == 1;
                UiTheme.ClickSound();
            },
            note: () => St.UiSounds ? "A soft click on buttons and a quiet chime on confirmations; hover is silent" : "Menus make no sound"));
        v.AddChild(Selector("Interface volume", () => $"{St.UiVolume * 100:0}%",
            d =>
            {
                St.UiVolume = Math.Clamp(MathF.Round((St.UiVolume + d * 0.05f) * 20f) / 20f, 0f, 1f);
                UiTheme.ClickSound();
            },
            enabled: () => St.UiSounds,
            note: () => "Relative to the volume above",
            bar: () => St.UiVolume));
    }

    // ---------------- right column (read-only) ----------------

    void BuildImported(HBoxContainer cols)
    {
        float k = K;
        var p = new VPanel { Title = "IMPORTED FROM VALORANT", Caption = "read-only", K = k, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.05f };
        cols.AddChild(p);
        var outer = VBox(12 * k);
        p.AddChild(outer);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
        outer.AddChild(scroll);
        var v = VBox(0);
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(v);
        BuildAccount(v);
        v.AddChild(Spacer(0, 10 * k));

        int stripe = 0;
        var vp = () => App.Valorant;
        InfoRow Info(string label, Func<string> value, Func<Color>? color = null, Func<Color?>? swatch = null)
        {
            var row = new InfoRow { K = k, H = 31, Label = label, Value = value, ValueColor = color, Swatch = swatch, Stripe = stripe++ % 2 == 0 };
            refreshers.Add(row.QueueRedraw);
            v.AddChild(row);
            return row;
        }
        // Keybind rows: hovering one shows every imported bind (both slots) in a tooltip.
        void Keys(string label, Func<string> value)
        {
            var row = Info(label, value);
            row.MouseFilter = MouseFilterEnum.Pass;
            string Tip() => (Loc.Spanish ? "Teclas de VALORANT (principal · secundaria)\n" : "VALORANT keybinds (primary · secondary)\n") + vp().Binds.ListText();
            row.TooltipText = Tip();
            refreshers.Add(() => row.TooltipText = Tip());
        }

        Info("Source", () => vp().Found ? vp().Source : Loc.Spanish ? "No encontrado: valores por defecto de Valorant" : "Not found — Valorant defaults", () => vp().Found ? UiTheme.Good : UiTheme.Warn);
        Info("Sensitivity", () => vp().SensFromFile ? vp().Sensitivity.ToString("0.####", Inv) : $"{vp().Sensitivity.ToString(Inv)} {(Loc.Spanish ? "(por defecto)" : "(default)")}");
        Info("Scoped / ADS multiplier", () => $"{vp().ZoomedSensMult.ToString("0.###", Inv)} / {vp().AdsSensMult.ToString("0.###", Inv)}");
        Info("Sniper scope input", () => vp().HoldToScope ? Loc.T("Hold") : Loc.T("Toggle"));
        Keys("Move (forward left back right)", () => string.Join(" ", new[] { GameAction.MoveForward, GameAction.StrafeLeft, GameAction.MoveBack, GameAction.StrafeRight }.Select(a => vp().Binds.Short(a))));
        Keys("Walk / crouch / jump", () => $"{vp().Binds.Text(GameAction.Walk)} / {vp().Binds.Text(GameAction.Crouch)} / {vp().Binds.Text(GameAction.Jump)}");
        Keys("Fire / alt fire", () => $"{vp().Binds.Text(GameAction.Fire)} / {vp().Binds.Text(GameAction.AltFire)}");
        Keys("Reload / use / plant-defuse", () => $"{vp().Binds.Text(GameAction.Reload)} / {vp().Binds.Text(GameAction.Use)} / {vp().Binds.Text(GameAction.UseSpike)}");
        Keys("Abilities C Q E X", () => string.Join(" ", Enumerable.Range(0, 4).Select(i => vp().AbilityBindText(i))));
        Info("Resolution", () => $"{vp().ResX} × {vp().ResY}{(vp().Letterbox ? (Loc.Spanish ? " (barras negras)" : " (letterbox)") : "")}");
        Info("Display mode / monitor", () => $"{WM(vp().WindowMode)} / #{vp().MonitorIndex + 1}");
        Info("VSync / FPS limit", () => $"{(vp().VSync ? Loc.T("On") : Loc.T("Off"))} / {(vp().FrameRateLimit <= 0 ? Loc.T("Unlimited") : vp().FrameRateLimit.ToString("0", Inv))}");
        Info("Material / Texture / Detail", () => $"{Q(vp().MaterialQuality)} / {Q(vp().TextureQuality)} / {Q(vp().DetailQuality)}");
        Info("UI quality / Anisotropic", () => $"{Q(vp().UIQuality)} / {(vp().Anisotropic < 0 ? Loc.T("Default") : vp().Anisotropic + "x")}");
        Info("Anti-aliasing", () => AaNameLocal(vp().AntiAliasing) + (vp().WantsMsaa ? " → MSAA 4x" : ""));
        Info("Improve clarity / Bloom", () => $"{B(vp().ImproveClarity)} / {Q(vp().BloomQuality)}");
        Info("NVIDIA Reflex", () => vp().Reflex switch
        {
            -1 => Loc.T("Default"),
            0 => Loc.T("Off"),
            1 => Loc.T("On"),
            2 => Loc.Spanish ? "Sí + Boost" : "On + Boost",
            _ => vp().Reflex.ToString(),
        });
        Info("Enemy highlight", () => UiTheme.EnemyColorNames[Math.Clamp(vp().EnemyHighlight, 0, 3)], () => UiTheme.EnemyColors[Math.Clamp(vp().EnemyHighlight, 0, 3)],
            () => UiTheme.EnemyColors[Math.Clamp(vp().EnemyHighlight, 0, 3)]);
        Info("Show FPS counter", () => vp().ShowFps ? "On" : "Off");
        Info("Crosshair profile", () => vp().Crosshair.Name);

        var bottom = HBox(14 * k);
        var re = Btn("RE-IMPORT FROM VALORANT", VButton.Look.Secondary, () =>
        {
            App.Reimport();
            App.ApplyFps();
            reimportFlash = 2.5f;
            UiTheme.ConfirmSound();
            RefreshAll();
        }, 300, 50, 18);
        bottom.AddChild(re);
        reimportNote = new DrawBox
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            OnDraw = d =>
            {
                if (reimportFlash <= 0) return;
                int fs = UiTheme.Fs(15, k);
                Gfx.Text(d, UiTheme.Body, $"Re-imported · {App.Accounts.Count} account(s)", 0, Gfx.Mid(d.Size.Y / 2, fs), fs,
                    new Color(UiTheme.Good, Mathf.Min(1f, reimportFlash)));
            },
        };
        bottom.AddChild(reimportNote);
        outer.AddChild(bottom);
    }

    // ---------------- ABOUT page ----------------

    void BuildAbout(HBoxContainer cols)
    {
        float k = K;
        var v = Column(cols, "CA-VAL-AIM", $"version {AppInfo.Version}", 1f);

        v.AddChild(new DrawBox
        {
            CustomMinimumSize = new Vector2(0, 86 * k),
            OnDraw = d =>
            {
                int fs = UiTheme.Fs(54, k), vs = UiTheme.Fs(18, k), ss = UiTheme.Fs(14, k);
                float y = 50 * k, x = 10 * k;
                Gfx.Text(d, UiTheme.Display, "VAL", x, y, fs, UiTheme.Accent);
                x += Gfx.TextW(UiTheme.Display, "VAL", fs) + 1 * k;
                Gfx.Text(d, UiTheme.Display, "TRAINING", x, y, fs, UiTheme.Text);
                x += Gfx.TextW(UiTheme.Display, "TRAINING", fs) + 14 * k;
                Gfx.Text(d, UiTheme.HudWide, "v" + AppInfo.Version, x, y, vs, UiTheme.Dim);
                Gfx.TextFit(d, UiTheme.Body, "Free, fan-made aim trainer · open source (GPL-3.0) · not affiliated with Riot Games",
                    10 * k, 76 * k, ss, UiTheme.Dim, d.Size.X - 10 * k);
            },
        });

        int stripe = 0;
        void Info(string label, Func<string> value, Func<Color>? color = null)
        {
            var row = new InfoRow { K = k, H = 31, Label = label, Value = value, ValueColor = color, Stripe = stripe++ % 2 == 0 };
            refreshers.Add(row.QueueRedraw);
            v.AddChild(row);
        }

        v.AddChild(new SectionLabel { Text = "THIS PC", K = k });
        Info("Version", () => AppInfo.Version + (App.Dev ? (Loc.Spanish ? " (ejecución dev)" : " (dev run)") : ""));
        Info("Renderer", () => SysInfo.RendererName, () => SysInfo.IsCompatibility ? UiTheme.Warn : UiTheme.Text);
        Info("Graphics card", () => SysInfo.GpuName.Length > 0 ? SysInfo.GpuName : Loc.Spanish ? "Desconocida" : "Unknown");
        Info("Graphics quality", () => QualityName(St.Quality) + (St.AutoQualityReason != null ? (Loc.Spanish ? $" · auto ({St.AutoQualityReason})" : $" · auto ({St.AutoQualityReason})") : ""));

        v.AddChild(Spacer(0, 6 * k));
        v.AddChild(new SectionLabel { Text = "FOLDERS", K = k });
        v.AddChild(FolderRow("Settings, stats & recordings", Paths.DataDir));
        if (Paths.DataDirProblem is { } problem) v.AddChild(Lbl(problem, UiTheme.Body, 13, UiTheme.Warn));
        v.AddChild(RecordingsRow());
        v.AddChild(FolderRow("Logs (attach godot.log to bug reports)", Paths.LogDir));

        v.AddChild(Spacer(0, 6 * k));
        v.AddChild(new SectionLabel { Text = "UPDATES", K = k });
        // On by default (see UpdateCheck): OFF here is the player's explicit no and survives restarts.
        v.AddChild(Segmented("Check for updates", new[] { "OFF", "ON" }, () => St.AutoUpdates ? 1 : 0,
            i =>
            {
                St.CheckUpdates = i == 1;
                St.UpdatesConsent = i == 1;
                UpdatesPrompt.Pending = false;
                UpdateCheck.EnabledChanged();
            },
            note: () => !AppInfo.HasRepo ? "Not available: this build has no GitHub page set"
                : St.AutoUpdates ? "On by default: at startup and every 6 hours, asks GitHub whether a newer release is out (nothing about you is sent)"
                : "Off: CA-VAL-AIM makes no network requests. ON asks GitHub at startup and every 6 hours; CHECK NOW asks once"));
        var auto = Segmented("Download updates automatically", new[] { "OFF", "ON" }, () => St.AutoDownloadUpdates ? 1 : 0,
            i => { St.AutoDownloadUpdates = i == 1; Updater.SettingsChanged(); }, note: AutoUpdateNote);
        auto.Enabled = () => St.AutoUpdates && Updater.Status != Updater.State.Off;
        v.AddChild(auto);
        var upd = HBox(12 * k);
        upd.CustomMinimumSize = new Vector2(0, 52 * k);
        var check = Btn("CHECK NOW", VButton.Look.Secondary, UpdateCheck.CheckNow, 160, 40, 17);
        check.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        upd.AddChild(Spacer(4 * k, 0));
        upd.AddChild(check);
        var get = Btn("DOWNLOAD", VButton.Look.Primary, () =>
        {
            if (Updater.Status == Updater.State.Ready) Updater.RestartToUpdate();
            else if (!Updater.UpdateNow()) AppInfo.OpenGitHub(UpdateCheck.LatestUrl ?? AppInfo.LatestReleaseUrl);
        }, 210, 40, 17);
        get.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        upd.AddChild(get);
        var status = new DrawBox { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
        status.OnDraw = d =>
        {
            int fs = UiTheme.Fs(14, k);
            var (txt, col) = UpdateStatus();
            Gfx.TextFit(d, UiTheme.Body, txt, 0, Gfx.Mid(d.Size.Y / 2, fs), fs, col, d.Size.X);
        };
        upd.AddChild(status);
        v.AddChild(upd);
        refreshers.Add(() =>
        {
            check.Disabled = !UpdateCheck.CanCheck || UpdateCheck.Status == UpdateCheck.State.Checking;
            check.TooltipText = UpdateCheck.CanCheck ? "Ask GitHub once now whether a newer release is out" : UpdateCheck.Message ?? "";
            status.TooltipText = UpdateCheck.Status == UpdateCheck.State.Failed ? UpdateCheck.Message ?? "" : "";
            bool ready = Updater.ReadyVersion != null;
            get.Visible = ready || (UpdateCheck.NewerAvailable && AppInfo.HasRepo && Updater.Status != Updater.State.Applying);
            get.Label = ready ? "RESTART TO UPDATE" : Loc.T("UPDATE TO") + " " + UpdateCheck.Latest;
            get.TooltipText = ready ? "Installs the update and restarts CA-VAL-AIM" + (Updater.NeedsElevation ? " (Windows asks for permission)" : "")
                : "Downloads the installer, verifies it against SHA256SUMS.txt and offers to restart; opens the release page if this copy can't update itself";
            auto.Refresh();
            get.QueueRedraw();
            check.QueueRedraw();
            status.QueueRedraw();
        });

        v.AddChild(Spacer(0, 6 * k));
        v.AddChild(new SectionLabel { Text = "HELP & FEEDBACK", K = k });
        // flows onto a second row when the column is too narrow for all five buttons
        var help = new HFlowContainer();
        help.AddThemeConstantOverride("h_separation", (int)(10 * k));
        help.AddThemeConstantOverride("v_separation", (int)(8 * k));
        help.CustomMinimumSize = new Vector2(0, 52 * k);
        var donate = Btn(L("DONAR", "DONATE"), VButton.Look.Secondary, () => CommunityLinks.Open(CommunityLinks.PayPalDonate), 132, 40, 17);
        donate.TooltipText = L("Apoya el proyecto en PayPal, solo si tú decides hacerlo", "Support the project on PayPal, only if you choose to");
        help.AddChild(donate);
        var email = Btn(L("ENVIAR BUG", "EMAIL BUG"), VButton.Look.Secondary, () => CommunityLinks.OpenContact(), 152, 40, 17);
        email.TooltipText = L("Abre tu cliente de correo para informar de un bug o sugerencia; no incluyas claves", "Opens your email client to report a bug or suggestion; do not include keys");
        help.AddChild(email);
        if (AppInfo.HasRepo)
        {
            var site = Btn("GITHUB PAGE", VButton.Look.Secondary, () => AppInfo.OpenGitHub(AppInfo.RepoUrl), 160, 40, 17);
            site.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            help.AddChild(site);
        }
        var copy = Btn("COPY SYSTEM INFO", VButton.Look.Secondary, () =>
        {
            DisplayServer.ClipboardSet(SystemInfoText());
            copyFlash = 2.5f;
        }, 200, 40, 17);
        copy.TooltipText = "Version, renderer, GPU and folders, for a bug report";
        copy.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        help.AddChild(copy);
        var copied = new DrawBox { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(80 * k, 40 * k) };
        copied.OnDraw = d =>
        {
            if (copyFlash <= 0) return;
            int fs = UiTheme.Fs(14, k);
            Gfx.TextFit(d, UiTheme.Body, "Copied", 0, Gfx.Mid(d.Size.Y / 2, fs), fs, new Color(UiTheme.Good, Mathf.Min(1f, copyFlash)), d.Size.X);
        };
        refreshers.Add(copied.QueueRedraw);
        help.AddChild(copied);
        v.AddChild(Margins(help, 16 * k, 0, 0, 0)); // aligns project support actions with the update controls
        // Dev-only: "--about-bottom" scrolls the About column down to HELP & FEEDBACK (screenshots).
        if (CmdLine.Dev && CmdLine.Has("--about-bottom") && v.GetParent() is ScrollContainer sc)
            GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(sc)) sc.ScrollVertical = (int)sc.GetVScrollBar().MaxValue; };

        BuildLicenses(cols);
    }

    /// <summary>HELP &amp; FEEDBACK → REPORT A BUG (it also offers GitHub) or SUGGEST A FEATURE: the form over this screen.</summary>
    void ShowBugReport(bool idea = false)
    {
        if (GetChildren().Any(c => c is BugReportPanel)) return;
        AddChild(new BugReportPanel(K, "settings", () => { }, idea));
    }

    /// <summary>Settings → About note under "Download updates automatically": how this copy updates (or why it can't).</summary>
    static string AutoUpdateNote()
    {
        if (Updater.Status == Updater.State.Off)
            return Loc.Spanish
                ? "No disponible: " + (Updater.Message ?? "esta copia no puede actualizarse sola")
                : "Not available: " + (Updater.Message ?? "this copy can't update itself");
        return Updater.Kind switch
        {
            InstallKind.Portable => Loc.Spanish
                ? "Descarga las versiones nuevas en segundo plano; CA-VAL-AIM.exe se sustituye al reiniciar"
                : "Downloads new versions in the background; CA-VAL-AIM.exe is replaced when you restart",
            InstallKind.InstalledAdmin => Loc.Spanish
                ? "Descarga las versiones nuevas en segundo plano; REINICIAR PARA ACTUALIZAR las instala (Windows pedirá permiso)"
                : "Downloads new versions in the background; RESTART TO UPDATE installs them (Windows asks for permission)",
            _ => Loc.Spanish
                ? "Descarga las versiones nuevas en segundo plano; se instalan al reiniciar CA-VAL-AIM"
                : "Downloads new versions in the background; they install when you restart CA-VAL-AIM",
        };
    }

    (string, Color) UpdateStatus()
    {
        if (UpdateCheck.Status != UpdateCheck.State.Checking && Updater.StatusLine is { } line && UpdateCheck.Offered != null)
            return (line, Updater.Status switch
            {
                Updater.State.Ready => UiTheme.Good,
                Updater.State.Failed => UiTheme.Warn,
                Updater.State.Idle => UiTheme.Warn,
                _ => UiTheme.Dim,
            });
        return CheckStatus();
    }

    (string, Color) CheckStatus() => UpdateCheck.Status switch
    {
        UpdateCheck.State.Checking => (Loc.Spanish ? "Comprobando GitHub…" : "Checking GitHub…", UiTheme.Dim),
        UpdateCheck.State.Available => (Loc.Spanish ? $"CA-VAL-AIM {UpdateCheck.Latest} está disponible" : $"CA-VAL-AIM {UpdateCheck.Latest} is available", UiTheme.Good),
        UpdateCheck.State.UpToDate => (Loc.Spanish
            ? "Tienes la última versión" + (St.LastUpdateCheck > 0 ? $" · comprobado {Ago(St.LastUpdateCheck)}" : "")
            : "You have the latest version" + (St.LastUpdateCheck > 0 ? $" · checked {Ago(St.LastUpdateCheck)}" : ""), UiTheme.Dim),
        UpdateCheck.State.Failed => (string.IsNullOrWhiteSpace(UpdateCheck.Message)
            ? (Loc.Spanish ? "No se pudo comprobar si hay actualizaciones" : "Couldn't check for updates")
            : (Loc.Spanish ? $"No se pudo comprobar si hay actualizaciones: {UpdateCheck.Message}" : $"Couldn't check for updates: {UpdateCheck.Message}"), UiTheme.Warn),
        UpdateCheck.State.Off => (UpdateCheck.Message ?? (Loc.Spanish ? "Desactivado" : "Off"), UiTheme.Faint),
        _ => ("", UiTheme.Dim),
    };

    static string Ago(long unix)
    {
        var d = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(unix);
        if (d.TotalMinutes < 1) return Loc.Spanish ? "ahora mismo" : "just now";
        if (d.TotalHours < 1) return Loc.Spanish ? $"hace {(int)d.TotalMinutes} min" : $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return Loc.Spanish ? $"hace {(int)d.TotalHours} h" : $"{(int)d.TotalHours} h ago";
        return Loc.Spanish ? $"hace {(int)d.TotalDays} d" : $"{(int)d.TotalDays} d ago";
    }

    static string SystemInfoText()
    {
        bool es = Loc.Spanish;
        return $"CA-VAL-AIM {AppInfo.Version}{(App.Dev ? " (dev)" : "")}\n" +
               $"{(es ? "Renderizador" : "Renderer")}: {SysInfo.Summary}\n" +
               $"{(es ? "Calidad gráfica" : "Graphics quality")}: {Qualities[Math.Clamp(St.Quality, 0, 3)]}{(St.AutoQualityReason != null ? $" {(es ? "(auto" : "(auto")}: {St.AutoQualityReason})" : "")}\n" +
               $"{(es ? "Ajustes de VALORANT" : "VALORANT settings")}: {(App.Valorant.Found ? (es ? "importados" : "imported") : Loc.T(App.Valorant.Status.ToString()))}\n" +
               $"{(es ? "Carpeta de datos" : "Data folder")}: {Paths.DataDir}{(Paths.DataDirProblem != null ? $" [{Paths.DataDirProblem}]" : "")}\n" +
               $"{(es ? "Registros" : "Logs")}: {Paths.LogDir}";
    }

    /// <summary>"label / path ............ [OPEN]" (opens the folder in Explorer).</summary>
    Control FolderRow(string label, string path)
    {
        float k = K;
        var row = HBox(12 * k);
        row.CustomMinimumSize = new Vector2(0, 50 * k);
        var txt = new DrawBox
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            OnDraw = d =>
            {
                float cy = d.Size.Y / 2;
                int ls = UiTheme.Fs(14, k), ps = UiTheme.Fs(14, k);
                Gfx.TextFit(d, UiTheme.Body, label, 10 * k, Gfx.Mid(cy - 9 * k, ls), ls, UiTheme.Dim, d.Size.X - 10 * k);
                Gfx.TextFit(d, UiTheme.Body, path, 10 * k, Gfx.Mid(cy + 10 * k, ps), ps, UiTheme.Text, d.Size.X - 10 * k);
            },
        };
        row.AddChild(txt);
        var open = Btn("OPEN", VButton.Look.Secondary, () => AppInfo.OpenFolder(path), 96, 36, 16);
        open.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        open.TooltipText = path;
        row.AddChild(open);
        return row;
    }

    /// <summary>"Sensitivity": arrows (±0.01, Shift ±0.001) around a box you click and type an exact value into (Enter).
    /// Typing or an arrow switches the source to Custom, starting from VALORANT's sensitivity.</summary>
    SettingRow SensRow()
    {
        float k = K;
        var row = new SettingRow
        {
            K = k, Label = "Sensitivity", Stacked = stacked,
            Note = () => St.UseSensOverride ? "Custom · type a value or use the arrows (Shift ±0.001)" : "From VALORANT · type a value or use the arrows to set your own",
        };
        var sel = HBox(6 * k);
        sel.CustomMinimumSize = new Vector2(stacked ? 0 : 250 * k, 0);
        sel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sel.SizeFlagsStretchRatio = 1.15f;
        var l = new VButton { Kind = VButton.Look.Arrow, Dir = -1, K = k, CustomMinimumSize = new Vector2(36 * k, 36 * k), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var r = new VButton { Kind = VButton.Look.Arrow, Dir = 1, K = k, CustomMinimumSize = new Vector2(36 * k, 36 * k), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var edit = new LineEdit
        {
            MaxLength = 8, Alignment = HorizontalAlignment.Center, SelectAllOnFocus = true, CustomMinimumSize = new Vector2(0, 36 * k),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = "Click, type your sensitivity (e.g. 0.35), press Enter",
        };
        StyleEdit(edit, k, 18);
        string Shown() => App.Sens.ToString("0.000", Inv);
        edit.Text = Shown();
        void Step(int d)
        {
            if (!St.UseSensOverride) { St.UseSensOverride = true; St.SensOverride = App.Valorant.Sensitivity; }
            float step = Input.IsKeyPressed(Key.Shift) ? 0.001f : 0.01f;
            St.SensOverride = Math.Clamp(MathF.Round((St.SensOverride + d * step) * 1000f) / 1000f, SensInput.Min, SensInput.Max);
            Changed();
        }
        void Apply()
        {
            if (SensInput.TryParse(edit.Text, out var sens))
            {
                St.UseSensOverride = true;
                St.SensOverride = sens;
                Changed();
            }
            edit.Text = Shown(); // invalid input: back to the current value
        }
        l.Pressed += () => Step(-1);
        r.Pressed += () => Step(1);
        edit.TextSubmitted += _ => { Apply(); edit.ReleaseFocus(); };
        edit.FocusExited += Apply;
        sel.AddChild(l); sel.AddChild(edit); sel.AddChild(r);
        row.AddChild(sel);
        refreshers.Add(() =>
        {
            if (!edit.HasFocus() && edit.Text != Shown()) edit.Text = Shown();
            edit.AddThemeColorOverride("font_color", St.UseSensOverride ? UiTheme.Warn : UiTheme.Text);
            row.Refresh();
        });
        return row;
    }

    /// <summary>Text box look shared with the rest of the settings (dark field, accent border while typing).</summary>
    internal static void StyleEdit(LineEdit e, float k, int fontPx = 16, Font? font = null)
    {
        StyleBoxFlat Box(Color border, bool fill) => new()
        {
            BgColor = new Color(0.06f, 0.1f, 0.14f, 0.85f), DrawCenter = fill, BorderColor = border,
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            ContentMarginLeft = 8 * k, ContentMarginRight = 8 * k, ContentMarginTop = 4 * k, ContentMarginBottom = 4 * k,
        };
        e.AddThemeStyleboxOverride("normal", Box(new Color(UiTheme.Text, 0.2f), true));
        e.AddThemeStyleboxOverride("focus", Box(UiTheme.Accent, false));
        e.AddThemeFontOverride("font", font ?? UiTheme.Body);
        e.AddThemeFontSizeOverride("font_size", UiTheme.Fs(fontPx, k));
        e.AddThemeColorOverride("font_color", UiTheme.Text);
        e.AddThemeColorOverride("font_placeholder_color", UiTheme.Faint);
        e.AddThemeColorOverride("caret_color", UiTheme.Accent);
        e.AddThemeColorOverride("selection_color", new Color(UiTheme.Accent, 0.35f));
    }

    /// <summary>Rewind recordings: folder, size, what's kept automatically, OPEN and DELETE ALL (click twice).</summary>
    Control RecordingsRow()
    {
        float k = K;
        string dir = RecordingStore.Dir;
        var usage = RecordingStore.Usage(dir);
        var row = HBox(12 * k);
        row.CustomMinimumSize = new Vector2(0, 92 * k);
        var txt = new DrawBox
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            OnDraw = d =>
            {
                float cy = d.Size.Y / 2;
                int ls = UiTheme.Fs(14, k), ns = UiTheme.Fs(12, k);
                string mb = (usage.Bytes / 1048576.0).ToString(usage.Bytes < 10 * 1048576L ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture);
                Gfx.TextFit(d, UiTheme.Body, $"Rewind recordings · {usage.Runs} run{(usage.Runs == 1 ? "" : "s")} · {mb} MB", 10 * k, Gfx.Mid(cy - 29 * k, ls), ls, UiTheme.Dim, d.Size.X - 10 * k);
                Gfx.TextFit(d, UiTheme.Body, dir, 10 * k, Gfx.Mid(cy - 10 * k, ls), ls, UiTheme.Text, d.Size.X - 10 * k);
                Gfx.TextFit(d, UiTheme.Body,
                    Loc.Spanish
                        ? "Las rondas terminadas se guardan localmente, incluida la práctica."
                        : "Completed rounds are stored locally, including practice.",
                    10 * k, Gfx.Mid(cy + 9 * k, ns), ns, UiTheme.Faint, d.Size.X - 10 * k);
                Gfx.TextFit(d, UiTheme.Body,
                    Loc.Spanish
                        ? "Puedes liberar espacio desde este panel."
                        : "You can free disk space from this panel.",
                    10 * k, Gfx.Mid(cy + 25 * k, ns), ns, UiTheme.Faint, d.Size.X - 10 * k);
            },
        };
        row.AddChild(txt);
        var open = Btn("OPEN", VButton.Look.Secondary, () => AppInfo.OpenFolder(dir), 96, 36, 16);
        open.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        open.TooltipText = Loc.Spanish
            ? $"{dir}\nSon grabaciones de CA-VAL-AIM (datos de partida .vtt + repetición 3D .vtr) que se reproducen dentro del Rewind de CA-VAL-AIM — no son archivos de vídeo."
            : $"{dir}\nThese are CA-VAL-AIM recordings (.vtt run data + .vtr 3D replay), played back inside CA-VAL-AIM's Rewind — not video files.";
        row.AddChild(open);
        VButton? del = null;
        ulong armedAt = 0;
        del = Btn("DELETE ALL", VButton.Look.Ghost, () =>
        {
            ulong now = Time.GetTicksMsec();
            if (armedAt == 0 || now - armedAt > 4000)
            {
                // first click arms it: "CONFIRM?" for 4 s
                armedAt = now;
                del!.Label = "CONFIRM?";
                del.QueueRedraw();
                GetTree().CreateTimer(4.0).Timeout += () =>
                {
                    if (!IsInstanceValid(del) || armedAt == 0 || Time.GetTicksMsec() - armedAt < 3900) return;
                    armedAt = 0; del.Label = "DELETE ALL"; del.QueueRedraw();
                };
                return;
            }
            armedAt = 0;
            if (!App.Dev) RecordingStore.DeleteAll(dir); // dev runs never touch the player's data
            usage = RecordingStore.Usage(dir);
            del!.Label = "DELETE ALL";
            del.QueueRedraw();
            txt.QueueRedraw();
        }, 132, 36, 16);
        del.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        del.TooltipText = "Deletes every Rewind recording. Your stats, scores and coach results are kept.";
        row.AddChild(del);
        return row;
    }

    void BuildLicenses(HBoxContainer cols)
    {
        float k = K;
        var p = new VPanel { Title = "LICENSES", Caption = "open-source notices", K = k, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.3f };
        cols.AddChild(p);
        var v = VBox(10 * k);
        p.AddChild(v);

        var te = new TextEdit
        {
            Editable = false, WrapMode = TextEdit.LineWrappingMode.Boundary, SizeFlagsVertical = SizeFlags.ExpandFill,
            ContextMenuEnabled = false, HighlightCurrentLine = false, DeselectOnFocusLossEnabled = true, DragAndDropSelectionEnabled = false,
            MiddleMousePasteEnabled = false, VirtualKeyboardEnabled = false, CaretBlink = false, ScrollSmooth = true,
            Text = AboutLicenses.Text,
        };
        var bg = new StyleBoxFlat
        {
            BgColor = new Color(0.03f, 0.06f, 0.09f, 0.55f), BorderColor = new Color(UiTheme.Text, 0.08f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            ContentMarginLeft = 14 * k, ContentMarginRight = 10 * k, ContentMarginTop = 10 * k, ContentMarginBottom = 10 * k,
        };
        te.AddThemeStyleboxOverride("normal", bg);
        te.AddThemeStyleboxOverride("read_only", bg);
        te.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        te.AddThemeFontOverride("font", UiTheme.Body);
        te.AddThemeFontSizeOverride("font_size", UiTheme.Fs(13.5f, k));
        var fc = new Color(0.8f, 0.79f, 0.76f);
        te.AddThemeColorOverride("font_readonly_color", fc);
        te.AddThemeColorOverride("font_color", fc);
        te.AddThemeColorOverride("selection_color", new Color(UiTheme.Accent, 0.35f));
        te.AddThemeConstantOverride("line_spacing", (int)(3 * k));

        var chips = HBox(6 * k);
        var buttons = new List<VButton>();
        foreach (var (part, name) in new[]
                 {
                     (AboutLicenses.Part.App, "CA-VAL-AIM"), (AboutLicenses.Part.Community, "COMMUNITY"),
                     (AboutLicenses.Part.Godot, "GODOT"),
                     (AboutLicenses.Part.GodotThirdParty, "ENGINE PARTS"), (AboutLicenses.Part.DotNet, ".NET"), (AboutLicenses.Part.Assets, "ASSETS"),
                 })
        {
            var b = new VButton { Kind = VButton.Look.Select, K = k, Label = name, FontPx = 14, Selected = part == AboutLicenses.Part.App,
                CustomMinimumSize = new Vector2(0, 32 * k), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            b.Pressed += () =>
            {
                te.SetLineAsFirstVisible(AboutLicenses.LineOf(part));
                foreach (var o in buttons) o.SetSelected(o == b);
            };
            buttons.Add(b);
            chips.AddChild(b);
        }
        v.AddChild(chips);
        v.AddChild(te);
    }

    // ---------------- row builders ----------------

    SettingRow Selector(string label, Func<string> value, Action<int> step, Func<bool>? enabled = null, Func<string?>? note = null,
        Func<Color?>? swatch = null, Func<float>? bar = null, Func<int>? emblem = null)
    {
        float k = K;
        var row = new SettingRow { K = k, Label = label, Note = note, Enabled = enabled, Stacked = stacked };
        var sel = HBox(6 * k);
        sel.CustomMinimumSize = new Vector2(stacked ? 0 : 250 * k, 0);
        sel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sel.SizeFlagsStretchRatio = 1.15f;
        var l = new VButton { Kind = VButton.Look.Arrow, Dir = -1, K = k, CustomMinimumSize = new Vector2(36 * k, 36 * k), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var r = new VButton { Kind = VButton.Look.Arrow, Dir = 1, K = k, CustomMinimumSize = new Vector2(36 * k, 36 * k), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var field = new ValueField { K = k, Value = value, Swatch = swatch, Bar = bar, Emblem = emblem, CustomMinimumSize = new Vector2(0, 36 * k),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        void Do(int d)
        {
            if (enabled != null && !enabled()) return;
            step(d);
            Changed();
        }
        l.Pressed += () => Do(-1);
        r.Pressed += () => Do(1);
        field.Pressed += () => Do(1);
        sel.AddChild(l); sel.AddChild(field); sel.AddChild(r);
        row.AddChild(sel);
        refreshers.Add(() =>
        {
            bool on = enabled?.Invoke() ?? true;
            l.Disabled = r.Disabled = field.Disabled = !on;
            field.QueueRedraw();
            row.Refresh();
        });
        return row;
    }

    SettingRow Segmented(string label, string[] options, Func<int> get, Action<int> set, Func<string?>? note = null)
    {
        float k = K;
        var row = new SettingRow { K = k, Label = label, Note = note, Stacked = stacked };
        var seg = HBox(6 * k);
        seg.CustomMinimumSize = new Vector2(stacked ? 0 : 250 * k, 0);
        seg.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        seg.SizeFlagsStretchRatio = 1.15f;
        var buttons = new List<VButton>();
        for (int i = 0; i < options.Length; i++)
        {
            int idx = i;
            var b = new VButton { Kind = VButton.Look.Select, K = k, Label = options[i], FontPx = 16, CustomMinimumSize = new Vector2(0, 36 * k),
                SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            b.Pressed += () => { set(idx); Changed(); };
            buttons.Add(b);
            seg.AddChild(b);
        }
        row.AddChild(seg);
        refreshers.Add(() =>
        {
            int cur = get();
            for (int i = 0; i < buttons.Count; i++) buttons[i].SetSelected(i == cur);
            row.Refresh();
        });
        return row;
    }
}

/// <summary>One settings row: label (+ optional note) on the left, the control (selector / segmented) on the right —
/// or, when <see cref="Stacked"/> (narrow windows), the label above a full-width control. Labels reserve their full
/// width; a note that doesn't fit wraps onto a second line.</summary>
public partial class SettingRow : BoxContainer
{
    public string Label = "";
    public Func<string?>? Note;
    public Func<bool>? Enabled;
    public float K = 1f;
    public bool Stacked;
    float hover;
    bool twoLines;
    readonly DrawBox text = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };

    public SettingRow() => MouseFilter = MouseFilterEnum.Pass;

    public override void _Ready()
    {
        Vertical = Stacked;
        AddThemeConstantOverride("separation", (int)((Stacked ? 2 : 12) * K));
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.OnDraw = DrawText;
        if (!Stacked)
        {
            int ls = UiTheme.Fs(16, K);
            text.CustomMinimumSize = new Vector2(12 * K + Gfx.TextW(UiTheme.Body, Label, ls) + 6 * K, 0);
        }
        text.Resized += UpdateHeight;
        AddChild(text);
        MoveChild(text, 0);
        UpdateHeight();
    }

    public void Refresh()
    {
        UpdateHeight();
        text.QueueRedraw();
    }

    /// <summary>Row height: one or two note lines; stacked rows add the control below the text.</summary>
    void UpdateHeight()
    {
        float k = K;
        string? note = Note?.Invoke();
        if (note != null) note = Loc.T(note); // translate first: wrapping English and translating each line misses every entry
        twoLines = note != null && text.Size.X > 0 && NoteLines(note, UiTheme.Fs(12.5f, k), text.Size.X - 12 * k).Length > 1;
        if (Stacked)
        {
            text.CustomMinimumSize = new Vector2(0, (note == null ? 28 : twoLines ? 52 : 40) * k);
            CustomMinimumSize = new Vector2(0, text.CustomMinimumSize.Y + 46 * k);
        }
        else CustomMinimumSize = new Vector2(0, (twoLines ? 62 : 52) * k);
    }

    /// <summary>Word wrap into at most two balanced lines (no one-word orphan; the second is ellipsized if still too long).</summary>
    static string[] NoteLines(string note, int size, float w)
    {
        if (Gfx.TextW(UiTheme.Body, note, size) <= w) return new[] { note };
        var words = note.Split(' ');
        int best = 0;
        float bestW = float.MaxValue;
        for (int n = 1; n < words.Length; n++)
        {
            float w1 = Gfx.TextW(UiTheme.Body, string.Join(' ', words, 0, n), size);
            if (w1 > w) break;
            float m = Mathf.Max(w1, Gfx.TextW(UiTheme.Body, string.Join(' ', words, n, words.Length - n), size));
            if (m < bestW) { bestW = m; best = n; }
        }
        if (best == 0) return new[] { note };
        return new[] { string.Join(' ', words, 0, best), string.Join(' ', words, best, words.Length - best) };
    }

    public override void _Process(double delta)
    {
        float t = GetGlobalRect().HasPoint(GetGlobalMousePosition()) ? 1f : 0f;
        if (hover != t) { hover = Mathf.MoveToward(hover, t, (float)delta * 8f); QueueRedraw(); }
    }

    public override void _Draw()
    {
        if (hover <= 0.01f) return;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(1, 1, 1, 0.035f * hover));
        DrawRect(new Rect2(0, 0, 2 * K, Size.Y), new Color(UiTheme.Accent, hover));
    }

    void DrawText(DrawBox d)
    {
        float k = K, cy = d.Size.Y / 2;
        bool on = Enabled?.Invoke() ?? true;
        string? note = Note?.Invoke();
        if (note != null) note = Loc.T(note); // the wrapped lines below are drawn as-is
        int ls = UiTheme.Fs(16, k), ns = UiTheme.Fs(12.5f, k);
        float x = 12 * k, w = d.Size.X - x;
        var lc = on ? UiTheme.Text : UiTheme.Dim;
        if (note == null)
        {
            Gfx.TextFit(d, UiTheme.Body, Label, x, Gfx.Mid(cy, ls), ls, lc, w);
            return;
        }
        var lines = NoteLines(note, ns, w);
        if (lines.Length == 1)
        {
            Gfx.TextFit(d, UiTheme.Body, Label, x, Gfx.Mid(cy - 9 * k, ls), ls, lc, w);
            Gfx.TextFit(d, UiTheme.Body, note, x, Gfx.Mid(cy + 11 * k, ns), ns, UiTheme.Faint, w);
        }
        else
        {
            Gfx.TextFit(d, UiTheme.Body, Label, x, Gfx.Mid(cy - 15 * k, ls), ls, lc, w);
            Gfx.TextFit(d, UiTheme.Body, lines[0], x, Gfx.Mid(cy + 4 * k, ns), ns, UiTheme.Faint, w);
            Gfx.TextFit(d, UiTheme.Body, lines[1], x, Gfx.Mid(cy + 18 * k, ns), ns, UiTheme.Faint, w);
        }
    }
}

/// <summary>The value box between the &lt; &gt; arrows (click = next). Can show a colour swatch, a fill bar or a rank emblem.</summary>
public partial class ValueField : BaseButton
{
    public Func<string> Value = () => "";
    public Func<Color?>? Swatch;
    public Func<float>? Bar;
    public Func<int>? Emblem;
    public float K = 1f;
    float hover;

    public ValueField()
    {
        FocusMode = FocusModeEnum.None;
        MouseDefaultCursorShape = CursorShape.PointingHand;
    }

    public override void _Ready() => Pressed += UiTheme.ClickSound;

    public override void _Process(double delta)
    {
        float t = IsHovered() && !Disabled ? 1f : 0f;
        if (hover != t) { hover = Mathf.MoveToward(hover, t, (float)delta * 8f); QueueRedraw(); }
    }

    public override void _Draw()
    {
        float k = K, a = Disabled ? 0.45f : 1f;
        var r = new Rect2(Vector2.Zero, Size);
        // flat value row: a soft wash, one hairline, and the accent only when the pointer is on it
        DrawRect(r, new Color(1, 1, 1, (0.02f + 0.04f * hover) * a));
        DrawRect(new Rect2(0, r.Size.Y - Mathf.Max(1f, k), r.Size.X, Mathf.Max(1f, k)),
            UiTheme.Fade(UiTheme.Text.Lerp(UiTheme.Accent, hover), (0.14f + 0.5f * hover) * a));
        if (Bar != null)
        {
            float f = Mathf.Clamp(Bar(), 0, 1);
            DrawRect(new Rect2(0, r.Size.Y - 2.6f * k, r.Size.X * f, 2.6f * k), new Color(UiTheme.Accent, 0.85f * a));
        }
        string v = Value();
        int fs = UiTheme.Fs(15, k);
        float tw = Gfx.TextW(UiTheme.Light, v, fs);
        float extra = 0;
        Color? sw = Swatch?.Invoke();
        int em = Emblem?.Invoke() ?? -99;
        if (sw != null || em >= -1) extra = 22 * k;
        float maxW = r.Size.X - 16 * k - extra;
        float total = Mathf.Min(tw, maxW) + extra;
        float x = (r.Size.X - total) / 2;
        float cy = r.Size.Y / 2;
        if (sw is { } c)
        {
            float s = 11 * k;
            DrawRect(new Rect2(x, cy - s / 2, s, s), new Color(c, a));
            DrawRect(new Rect2(x, cy - s / 2, s, Mathf.Max(1f, k)), new Color(1, 1, 1, 0.28f * a));
        }
        else if (em >= -1) RankEmblem.Draw(this, new Vector2(x + 8 * k, cy), 9 * k, em, a);
        Gfx.TextFit(this, UiTheme.Light, v, x + extra, Gfx.Mid(cy, fs), fs, new Color(UiTheme.Text, a), maxW);
    }
}
