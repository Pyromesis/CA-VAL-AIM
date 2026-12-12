using System.Globalization;
using System.Text.Json;
using Godot;
using CaValAim.Analysis;
using CaValAim.Core;

namespace CaValAim.UI;

/// <summary>Dedicated on-demand AI section inside Aim Coach. The local profile stays visible and authoritative.</summary>
public partial class AiCoachScreen : ScreenBase
{
    static NimProfileResult? result;
    static SkillProfile? resultProfile;
    static string resultSignature = "", error = "";
    static bool pending;
    static int requestId, stateRevision;

    SkillProfile? profile;
    int builtRevision = -1;
    DrawBox? spinner;
    float spinT;
    string? createdPlaylistId;
    bool devDemoDone;

    static string L(string en, string es) => Loc.Spanish ? es : en;
    static string DirectionText(string direction) => direction switch
    {
        "lower" => L("LOWER", "BAJAR"),
        "higher" => L("HIGHER", "SUBIR"),
        _ => L("KEEP", "MANTENER"),
    };
    protected override void Back() => Main.I.ShowProfile();

    public override void _Ready()
    {
        CoachData.Request();
        profile = CoachData.Ready;
        base._Ready();
    }

    protected override void Tick(float dt)
    {
        if (builtRevision != stateRevision) Rebuild();
        if (profile == null && CoachData.Ready is { } ready)
        {
            profile = ready;
            Rebuild();
        }
        if (pending)
        {
            spinT += dt;
            spinner?.QueueRedraw();
        }
        if (Main.I.Dev && !devDemoDone && profile != null
            && (CmdLine.Has("--aicoach-demo") || CmdLine.Has("--aicoach-check")))
        {
            devDemoDone = true;
            PrepareDevResult();
            if (CmdLine.Has("--aicoach-check")) Callable.From(RunDevCheck).CallDeferred();
        }
    }

    static string Signature(SkillProfile p) => string.Create(CultureInfo.InvariantCulture,
        $"{p.RunsAnalyzed}|{p.Updated.Ticks}|{Main.I.Stats.Runs.Count}|{Main.I.Sens:R}|{Main.I.Settings.Dpi}|{ProviderGateway.ProviderFor(Main.I.Settings)}|{ProviderGateway.ModelFor(Main.I.Settings, ProviderGateway.ProviderFor(Main.I.Settings))}|{Main.I.Settings.LocalModelTier}|{Loc.Language}");

    bool Current => result != null && profile != null && resultSignature == Signature(profile);

    protected override bool AnimatedBackdrop => false;

    protected override void Build()
    {
        AddChild(new MinimalBackdrop());
        builtRevision = stateRevision;
        float k = K;
        spinner = null;
        var root = Margins(VBox(16 * k), 48 * k, 26 * k, 48 * k, 30 * k);
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(root);
        var col = (VBoxContainer)root.GetChild(0);
        col.AddChild(Header());
        if (profile == null)
        {
            col.AddChild(Loading(L("BUILDING YOUR LOCAL PROFILE…", "CREANDO TU PERFIL LOCAL…")));
            return;
        }

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        col.AddChild(scroll);
        var content = VBox(16 * k);
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(content);
        content.AddChild(AnalysisPanel(profile));
        if (error.Length > 0) content.AddChild(MessagePanel(L("AI ANALYSIS UNAVAILABLE", "ANÁLISIS IA NO DISPONIBLE"), error,
            L("The local Coach and its measured plan remain available.", "El Coach local y su plan medido siguen disponibles."), true));
        if (Current)
        {
            content.AddChild(ResultPanel(result!));
            content.AddChild(TasksPanel(result!));
            content.AddChild(SensitivityPanel(resultProfile ?? profile));
        }
        else if (result != null)
        {
            content.AddChild(MessagePanel(L("ANALYSIS INPUTS CHANGED", "HAN CAMBIADO LOS DATOS DEL ANÁLISIS"),
                L("Your last AI analysis belongs to different profile, sensitivity, language or AI settings. Analyse again before creating tasks or a playlist.",
                    "Tu último análisis IA usa otro perfil, sensibilidad, idioma o ajuste de IA. Analiza de nuevo antes de crear tareas o una playlist."),
                L("No outdated recommendation can be applied.", "No se puede aplicar ninguna recomendación obsoleta."), false));
        }
    }

    Control Header()
    {
        float k = K;
        var head = HBox(12 * k);
        var title = Heading("AIM COACH · AI", L("AGGREGATE ANALYSIS · TASKS · TIMED PLAYLIST · SENSITIVITY",
            "ANÁLISIS AGREGADO · TAREAS · PLAYLIST CON MINUTOS · SENSIBILIDAD"));
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(HeadLink("COACH →", Main.I.ShowProfile));
        head.AddChild(HeadLink("AI", () => { }, active: true));
        head.AddChild(BackLink(Main.I.ShowMenu));
        return head;
    }

    Control Loading(string text)
    {
        var panel = new VPanel { K = K, SizeFlagsVertical = SizeFlags.ExpandFill };
        spinner = new DrawBox
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            OnDraw = d =>
            {
                var c = d.Size / 2;
                CoachDraw.Spinner(d, c - new Vector2(0, 24 * K), 26 * K, K, spinT);
                Gfx.TextC(d, UiTheme.HudWide, text, c.X, c.Y + 40 * K, UiTheme.Fs(15, K), UiTheme.Dim);
            },
        };
        panel.AddChild(spinner);
        return panel;
    }

    Control AnalysisPanel(SkillProfile p)
    {
        float k = K;
        bool evidence = NimProfileCoach.HasEvidence(p);
        bool enabled = NimCoach.ShouldAnalyze(Main.I.Settings);
        var panel = new VPanel
        {
            Title = L("ANALYSE THE COMPLETE PROFILE", "ANALIZAR TODO EL PERFIL"),
            Caption = L($"{p.RunsAnalyzed} measured runs · aggregate metrics only · no chat",
                $"{p.RunsAnalyzed} partidas medidas · solo métricas agregadas · sin chat"), K = k,
        };
        var v = VBox(10 * k);
        panel.AddChild(v);
        string provider = ProviderGateway.ProviderFor(Main.I.Settings);
        string providerLabel = provider switch { "openai" => "OpenAI", "grok" => "Grok", "anthropic" => "Claude", "gemini" => "Gemini", "local" => "Local AI", _ => "NVIDIA Bolt" };
        v.AddChild(Para(L(
            $"{providerLabel} reviews the same skills, findings, trends and sensitivity evidence as the local Coach. It can explain tasks and build a timed playlist; it cannot replace measurements or invent settings.",
            $"{providerLabel} revisa las mismas habilidades, conclusiones, tendencias y evidencia de sensibilidad que el Coach local. Puede explicar tareas y crear una playlist con minutos; no puede sustituir las mediciones ni inventar ajustes."),
            UiTheme.Body, 15, UiTheme.TextSoft));
        var row = HBox(12 * k);
        var analyze = Btn(pending ? L("ANALYSING…", "ANALIZANDO…") : L("ANALYSE WITH AI", "ANALIZAR CON IA"),
            VButton.Look.Primary, StartAnalysis, 250, 50, 16);
        analyze.Disabled = pending || !enabled || !evidence;
        analyze.TooltipText = !enabled
            ? L("Enable AI ANALYSIS and save your own key in Settings → Gameplay", "Activa AI ANALYSIS y guarda tu propia clave en Configuración → Gameplay")
            : !evidence ? L("Play some coached runs first", "Primero juega algunas partidas con coach")
            : L("One on-demand request; nothing is sent automatically", "Una solicitud bajo demanda; nada se envía automáticamente");
        row.AddChild(analyze);
        if (!enabled)
        {
            var settings = Btn(L("OPEN AI SETTINGS", "ABRIR AJUSTES IA"), VButton.Look.Secondary, () =>
            {
                SettingsScreen.StartPage = SettingsScreen.Page.Training;
                Main.I.ShowSettings();
            }, 220, 50, 14);
            row.AddChild(settings);
        }
        var local = Btn(L("LOCAL COACH", "COACH LOCAL"), VButton.Look.Secondary, Main.I.ShowProfile, 190, 50, 14);
        row.AddChild(local);
        v.AddChild(row);
        var focus = enabled && evidence ? analyze : local;
        Callable.From(() =>
        {
            if (IsInstanceValid(focus) && focus.IsInsideTree()) focus.GrabFocus();
        }).CallDeferred();
        if (!evidence)
            v.AddChild(Para(L("There is not enough measured history for an AI profile. Use the local baseline plan first.",
                "No hay suficiente historial medido para un perfil IA. Usa primero el plan inicial local."), UiTheme.Body, 14, UiTheme.Warn));
        else if (!enabled)
            v.AddChild(Para(L("AI is off or no key is configured. Your local analysis is already complete and needs no account.",
                "La IA está desactivada o falta la clave. Tu análisis local ya está completo y no necesita cuenta."), UiTheme.Body, 14, UiTheme.Dim));
        else if (pending) v.AddChild(Loading(L("THE SELECTED AI IS REVIEWING THE AGGREGATE PROFILE…", "LA IA SELECCIONADA ESTÁ REVISANDO EL PERFIL AGREGADO…")));
        return panel;
    }

    Control ResultPanel(NimProfileResult analysis)
    {
        float k = K;
        var panel = new VPanel { Title = L("DIAGNOSIS AND EVIDENCE", "DIAGNÓSTICO Y EVIDENCIA"),
            Caption = L("Validated against the metrics sent in this request", "Validado con las métricas enviadas en esta solicitud"), K = k };
        var v = VBox(10 * k);
        panel.AddChild(v);
        v.AddChild(Para(analysis.Summary, UiTheme.Body, 17, UiTheme.Text));
        foreach (var line in analysis.Evidence) v.AddChild(Bullet(line, UiTheme.Teal));
        return panel;
    }

    Control TasksPanel(NimProfileResult analysis)
    {
        float k = K;
        int minutes = analysis.Tasks.Sum(task => task.Minutes);
        var panel = new VPanel { Title = L("YOUR AI PRACTICE TASKS", "TUS TAREAS DE PRÁCTICA IA"),
            Caption = L($"{analysis.Tasks.Length} tasks · {minutes} minutes · every drill is locally allowed",
                $"{analysis.Tasks.Length} tareas · {minutes} minutos · todos los ejercicios están permitidos localmente"), K = k };
        var v = VBox(12 * k);
        panel.AddChild(v);
        for (int i = 0; i < analysis.Tasks.Length; i++) v.AddChild(TaskCard(analysis.Tasks[i], i + 1));
        var status = Para(createdPlaylistId == null ? "" : L("Playlist created or updated. It is ready in PLAYLISTS.",
            "Playlist creada o actualizada. Ya está lista en PLAYLISTS."), UiTheme.Body, 14, UiTheme.Good);
        v.AddChild(status);
        var row = HBox(12 * k);
        var create = Btn(L("CREATE TIMED PLAYLIST", "CREAR PLAYLIST CON MINUTOS"), VButton.Look.Primary, CreatePlaylist, 280, 48, 15);
        create.Disabled = !Current;
        row.AddChild(create);
        if (createdPlaylistId != null)
            row.AddChild(Btn(L("OPEN PLAYLIST", "ABRIR PLAYLIST"), VButton.Look.Secondary, Main.I.ShowPlaylists, 210, 48, 14));
        v.AddChild(row);
        return panel;
    }

    Control TaskCard(NimCoachTask task, int index)
    {
        float k = K;
        var card = new VPanel { K = k };
        var v = VBox(6 * k);
        card.AddChild(v);
        var head = HBox(10 * k);
        var name = Lbl($"{index:00} · {CoachData.DrillName(task.Drill).ToUpperInvariant()}", UiTheme.Display, 18, UiTheme.Text);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.ClipText = true;
        head.AddChild(name);
        head.AddChild(new CoachChip { Text = L($"{task.Minutes} MIN", $"{task.Minutes} MIN"), Color = UiTheme.Teal, K = k });
        var start = Btn(L("START", "EMPEZAR"), VButton.Look.Secondary, () => CoachData.StartDrill(task.Drill,
            new CoachData.Focus(task.Drill, CoachData.DrillName(task.Drill), task.Instructions.FirstOrDefault() ?? task.Reason)), 112, 34, 12);
        head.AddChild(start);
        v.AddChild(head);
        v.AddChild(Para(task.Reason, UiTheme.Body, 14, UiTheme.TextSoft));
        foreach (var instruction in task.Instructions) v.AddChild(Bullet(instruction, UiTheme.Dim));
        return card;
    }

    Control SensitivityPanel(SkillProfile p)
    {
        float k = K;
        var advice = result!.Sensitivity;
        // The validator already enforced the evidence guardrails; the AI candidate still must win a matched
        // A/B test (below) before anything is applied, exactly like the local candidate.
        bool actionable = advice.Direction != "keep" && SensitivityProfiles.Valid(advice.Sens);
        bool differsFromLocal = p.Sens is { } localSens && localSens.Direction != "keep"
            && MathF.Abs(localSens.RecommendedSens - advice.Sens) > .0005f;
        var panel = new VPanel { Title = "SENSITIVITY", Caption = actionable
            ? differsFromLocal
                ? L("AI candidate · matched A/B test before applying", "Candidata de la IA · prueba A/B equivalente antes de aplicar")
                : L("Local candidate · matched A/B test before applying", "Candidata local · prueba A/B equivalente antes de aplicar")
            : L("Keep the current setting", "Conserva el ajuste actual"), K = k };
        var v = VBox(10 * k);
        panel.AddChild(v);
        float current = p.Sens?.CurrentSens > 0 ? p.Sens.CurrentSens : p.SensLab?.CurrentSens ?? Main.I.Sens;
        v.AddChild(Lbl(L($"CURRENT {current:0.000}  →  {DirectionText(advice.Direction)} {advice.Sens:0.000}",
            $"ACTUAL {current:0.000}  →  {DirectionText(advice.Direction)} {advice.Sens:0.000}"), UiTheme.Display, 28,
            actionable ? UiTheme.Good : UiTheme.Text));
        v.AddChild(Para(advice.Reason, UiTheme.Body, 15, UiTheme.TextSoft));
        if (p.Sens is { } localAdvice && localAdvice.RecommendedSens > 0
            && (localAdvice.Direction != advice.Direction || MathF.Abs(localAdvice.RecommendedSens - advice.Sens) > .0005f))
            v.AddChild(Para(L($"Local coach candidate: {localAdvice.RecommendedSens:0.000} ({localAdvice.Direction}). The A/B test below decides between your current sens and the AI candidate.",
                $"Candidata del coach local: {localAdvice.RecommendedSens:0.000} ({localAdvice.Direction}). La prueba A/B siguiente decide entre tu sens actual y la candidata de la IA."),
                UiTheme.Body, 13, UiTheme.Dim));
        else if (p.Sens?.Reason.Length > 0) v.AddChild(Para(p.Sens.Reason, UiTheme.Body, 13, UiTheme.Dim));
        var row = HBox(12 * k);
        if (actionable)
            row.AddChild(Btn(L("RUN MATCHED A/B TEST", "PROBAR EN A/B EQUIVALENTE"), VButton.Look.Primary,
                () => StartSensitivityComparison(), 280, 48, 14));
        row.AddChild(Btn("SENS LAB", VButton.Look.Secondary, Main.I.ShowSensLab, 180, 48, 14));
        v.AddChild(row);
        return panel;
    }

    Control MessagePanel(string title, string body, string note, bool warning)
    {
        var panel = new VPanel { Title = title, K = K };
        var v = VBox(8 * K);
        panel.AddChild(v);
        v.AddChild(Para(body, UiTheme.Body, 14, warning ? UiTheme.Warn : UiTheme.TextSoft));
        v.AddChild(Para(note, UiTheme.Body, 13, UiTheme.Dim));
        return panel;
    }

    Label Para(string text, Font f, float px, Color c)
    {
        var label = Lbl(text, f, px, c);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.CustomMinimumSize = new Vector2(60 * K, 0);
        return label;
    }

    Control Bullet(string text, Color c)
    {
        var h = HBox(10 * K);
        h.AddChild(new DrawBox
        {
            CustomMinimumSize = new Vector2(14 * K, 22 * K),
            OnDraw = d => d.DrawRect(new Rect2(2 * K, 10 * K, 7 * K, 2 * K), c),
        });
        h.AddChild(Para(text, UiTheme.Body, 14, UiTheme.TextSoft));
        return h;
    }

    void StartAnalysis()
    {
        if (profile == null || pending || !NimProfileCoach.HasEvidence(profile) || !NimCoach.ShouldAnalyze(Main.I.Settings)) return;
        result = null;
        resultProfile = null;
        resultSignature = "";
        error = "";
        createdPlaylistId = null;
        pending = true;
        int id = ++requestId;
        stateRevision++;
        var snapshot = profile;
        string requestSignature = Signature(snapshot);
        var request = NimProfileCoach.BuildRequest(snapshot);
        Rebuild();
        Task.Run(async () =>
        {
            var fetch = await NimCoach.FetchAsync(request, timeoutSeconds: 20).ConfigureAwait(false);
            Callable.From(() =>
            {
                if (id != requestId) return;
                pending = false;
                var response = fetch.Error.Length > 0
                    ? new NimProfileResponse(null, fetch.Error, fetch.Seconds)
                    : NimProfileCoach.ValidateResponse(fetch.Content, snapshot, fetch.Seconds);
                error = response.Error;
                if (response.Analysis is { } analysis)
                {
                    result = analysis;
                    resultProfile = snapshot;
                    resultSignature = requestSignature;
                }
                stateRevision++;
                if (IsInstanceValid(this) && IsInsideTree()) Rebuild();
            }).CallDeferred();
        });
    }

    bool StartSensitivityComparison()
    {
        if (!Current || result!.Sensitivity.Direction == "keep"
            || !SensitivityProfiles.Valid(result.Sensitivity.Sens)) return false;
        if (Main.I.Dev) GD.Print($"[aicoach-check] A/B launched against candidate {result.Sensitivity.Sens:0.000} ({result.Sensitivity.Direction})");
        PracticeScreen.Compare(result.Sensitivity.Sens);
        return true;
    }

    void CreatePlaylist()
    {
        if (!Current) return;
        string name = "IA COACH · " + DateTime.Now.ToString("dd/MM", CultureInfo.InvariantCulture);
        var playlist = PlaylistStore.ReplaceRuns(name, NimProfileCoach.PlaylistRuns(result!));
        createdPlaylistId = playlist.Id;
        PlaylistsScreen.Select(playlist.Id);
        Rebuild();
    }

    void PrepareDevResult()
    {
        if (profile == null) return;
        var p = profile;
        float localSens = p.Sens?.RecommendedSens > 0 ? p.Sens.RecommendedSens : p.SensLab?.CurrentSens ?? Main.I.Sens;
        float sens = localSens;
        // Dev fixture: propose a slightly different candidate than the local one (inside the guardrails)
        // so the panel/A-B path for an AI-owned candidate is exercised end to end.
        if (p.Sens is { Direction: not "keep" }) sens *= .96f;
        string direction = p.Sens?.Direction ?? "keep";
        string evidence = p.Sens != null ? $"sens.recommended: {localSens.ToString("0.###", CultureInfo.InvariantCulture)}"
            : $"skill.flicking.tier: {(p.Skills.FirstOrDefault(s => s.Skill == Skill.Flicking)?.Tier ?? 0).ToString("0.###", CultureInfo.InvariantCulture)}";
        string drill = CoachPlan.Build(p).Steps.FirstOrDefault()?.Drill ?? "flick";
        string json = JsonSerializer.Serialize(new
        {
            summary = "Your flicks overshoot and need a controlled brake; these tasks reinforce the measured diagnosis.",
            evidence = new[] { evidence },
            tasks = new[] { new { drill, minutes = 8, reason = "Build a controlled stop with measured repetitions.",
                instructions = new[] { "Brake early and confirm the target before clicking." } } },
            sensitivity = new { direction, sens, reason = "AI candidate from the measured landing evidence, inside the validated guardrails; the matched A/B test decides." },
        });
        if (NimProfileCoach.TryParse(json, p, out var parsed, out string parseError))
        {
            result = parsed;
            resultProfile = p;
            resultSignature = Signature(p);
            error = "";
        }
        else
        {
            error = $"The development AI fixture did not pass validation: {parseError}";
            GD.Print($"[aicoach-check] {error}");
        }
        Rebuild();
    }

    async void RunDevCheck()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var failures = new List<string>();
        int total = 0;
        void Check(bool ok, string label) { total++; if (!ok) failures.Add(label); }
        Check(Current && result?.Tasks.Length == 1, "validated result is visible");
        Check(result != null && NimProfileCoach.PlaylistRuns(result)[0].Minutes == 8, "task minutes survive conversion");
        CreatePlaylist();
        var selected = PlaylistStore.All.FirstOrDefault(p => p.Id == createdPlaylistId);
        Check(selected != null && selected.Modes.Count == 1 && selected.MinutesAt(0) == 8 && selected.SensAt(0) == 1,
            "real playlist preserves drill, minutes and 1x sensitivity");
        string? id = createdPlaylistId;
        CreatePlaylist();
        Check(createdPlaylistId == id && PlaylistStore.All.Count(p => p.Id == id) == 1, "creating again updates rather than duplicates");
        Check(resultProfile?.Sens == null || result!.Sensitivity.Direction == "keep"
                || MathF.Abs(result.Sensitivity.Sens - resultProfile.Sens.RecommendedSens * .96f) < .001f,
            "AI candidate differs from the local candidate (dev fixture) inside the guardrails");
        var settings = Main.I.Settings;
        bool previousUse = settings.UseSensOverride;
        float previousSens = settings.SensOverride;
        float baseline = Main.I.Sens;
        int playlistCount = PlaylistStore.All.Count;
        try
        {
            settings.UseSensOverride = true;
            settings.SensOverride = baseline * 2f;
            CreatePlaylist();
            Check(!Current && PlaylistStore.All.Count == playlistCount && !StartSensitivityComparison(),
                "a settings change during analysis invalidates playlist and sensitivity actions");
        }
        finally
        {
            settings.UseSensOverride = previousUse;
            settings.SensOverride = previousSens;
        }
        string previousLanguage = Loc.Language;
        try
        {
            Loc.SetLanguage(previousLanguage == "es" ? "en" : "es");
            CreatePlaylist();
            Check(!Current && PlaylistStore.All.Count == playlistCount && !StartSensitivityComparison(),
                "a language change invalidates playlist and sensitivity actions");
        }
        finally { Loc.SetLanguage(previousLanguage); }
        // Last: launching switches to the practice screen, so nothing after this may touch this screen.
        Check(StartSensitivityComparison(), "A/B comparison starts against the AI candidate");
        GD.Print(failures.Count == 0 ? $"[aicoach-check] RESULT: PASS ({total} checks)" : $"[aicoach-check] RESULT: FAIL - {string.Join("; ", failures)}");
        GetTree().Quit(failures.Count == 0 ? 0 : 1);
    }
}
