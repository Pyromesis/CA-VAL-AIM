using System.Globalization;
using Godot;
using CaValAim.Analysis;
using CaValAim.Core;

namespace CaValAim.UI;

/// <summary>
/// Task Studio: build your own practice session task by task — pick drills from the full library, set minutes,
/// a sensitivity multiplier and the camera climb per task, reorder them, then save the session as a playlist or
/// start it right away. The optional AI panel turns a sentence ("10 min de flicks frenando") into tasks using the
/// provider configured in Settings; without one, the same sentence goes through a local keyword parser.
/// Nothing is sent anywhere until a button is pressed.
/// </summary>
public partial class TaskStudioScreen : ScreenBase
{
    static readonly List<TaskIntent.DrillInfo> drills = TaskIntent.AllowedDrills();
    static readonly List<TaskSpec> draft = new();
    static string sessionNameStat = "";

    string sessionName = sessionNameStat;
    string searchText = "", promptText = "", status = "", statusKind = "";
    float addMinutes = 8f, addSens = 1f;
    int recoilMode; // 0 coach default per drill, 1 on, 2 off
    bool aiPending;
    int aiReqId, stateRevision, builtRevision = -1;
    float spinT;
    DrawBox? spinner;
    LineEdit? nameBox, searchBox, promptBox;
    string? focusKind;
    bool devStarted, devChecked;

    static string L(string en, string es) => Loc.Spanish ? es : en;
    float DraftMinutes => draft.Sum(t => t.Minutes);

    protected override void Back() => Main.I.ShowMenu();

    public override void _Ready()
    {
        base._Ready();
        if (Main.I.Dev && !devStarted && CmdLine.Has("--taskstudio-ai"))
        {
            devStarted = true;
            if (CmdLine.Has("--taskstudio-ai-fixture")) Callable.From(() => StartAi(fixture: true)).CallDeferred();
        }
        if (Main.I.Dev && !devChecked && CmdLine.Has("--taskstudio-check"))
        {
            devChecked = true;
            Callable.From(RunDevCheck).CallDeferred();
        }
    }

    protected override void Tick(float dt)
    {
        if (builtRevision != stateRevision) Rebuild();
        if (aiPending)
        {
            spinT += dt;
            spinner?.QueueRedraw();
        }
    }

    static string Lbl2(string en, string es) => Loc.Spanish ? es : en;

    protected override void Build()
    {
        builtRevision = stateRevision;
        spinner = null;
        nameBox = searchBox = promptBox = null;
        float k = K;
        var root = Margins(VBox(16 * k), 48 * k, 26 * k, 48 * k, 30 * k);
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(root);
        var col = (VBoxContainer)root.GetChild(0);
        col.AddChild(Header());

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        col.AddChild(scroll);
        var content = VBox(16 * k);
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(content);
        content.AddChild(SessionPanel());
        content.AddChild(DrillsPanel());
        content.AddChild(DraftPanel());
        content.AddChild(AiPanel());
        content.AddChild(Para(L(
            "Runs with a sensitivity other than ×1 are practice, not scores: they stay out of your personal bests, and the multiplier is clamped so it never goes under 15 cm/360.",
            "Las series con sensibilidad distinta de ×1 son práctica, no puntuación: no cuentan para tus récords, y el multiplicador está limitado para no bajar de 15 cm/360."), 12, UiTheme.Faint));
        RestoreFocus();
    }

    Control Header()
    {
        float k = K;
        var head = HBox(12 * k);
        head.AddChild(Heading("TASK STUDIO", L("BUILD YOUR OWN SESSION · DRILL BY DRILL", "CREA TU SESIÓN · EJERCICIO A EJERCICIO")));
        var list = Btn(L("PLAYLISTS", "LISTAS"), VButton.Look.Select, Main.I.ShowPlaylists, 150, 46, 14);
        list.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(list);
        var back = Btn("BACK", VButton.Look.Primary, Main.I.ShowMenu, 132, 46, 17);
        back.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(back);
        return head;
    }

    Label Para(string text, float px, Color c)
    {
        var l = Lbl(text, UiTheme.Body, px, c);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return l;
    }

    static LineEdit Styled(string placeholder, string text, float k, int max)
    {
        var e = new LineEdit { PlaceholderText = placeholder, Text = text, MaxLength = max, CustomMinimumSize = new Vector2(0, 40 * k) };
        SettingsScreen.StyleEdit(e, k, 14, UiTheme.Body);
        return e;
    }

    Control SessionPanel()
    {
        float k = K;
        var panel = new VPanel { Title = L("YOUR SESSION", "TU SESIÓN"), Caption = L("name · minutes · sensitivity · recoil per task", "nombre · minutos · sensibilidad · retroceso por tarea"), K = k };
        var v = VBox(10 * k);
        panel.AddChild(v);

        nameBox = Styled(L("Session name (e.g. Evening flicks)", "Nombre de la sesión (p. ej. Flicks de tarde)"), sessionName, k, 40);
        nameBox.TextChanged += t => { sessionName = t; sessionNameStat = t; };
        nameBox.FocusEntered += () => focusKind = "name";
        v.AddChild(nameBox);

        var row = HBox(18 * k);
        row.AddChild(Stepper(L("MINUTES", "MINUTOS"), $"{addMinutes:0}", -1f, 1f, 1f, 60f, val => addMinutes = val));
        row.AddChild(Stepper(L("SENSITIVITY", "SENSIBILIDAD"), "×" + addSens.ToString("0.00", CultureInfo.InvariantCulture), -0.05f, 0.05f, 0.7f, 1.5f, val => addSens = MathF.Round(val * 20f) / 20f));
        var recoilBox = VBox(2 * k);
        recoilBox.AddChild(Lbl(L("CAMERA CLIMB (RECOIL)", "SUBIDA DE CÁMARA (RECOIL)"), UiTheme.HudWide, 11, UiTheme.Dim));
        var recoilRow = HBox(6 * k);
        string[] recoilLabels = { L("COACH", "COACH"), "ON", "OFF" };
        for (int i = 0; i < 3; i++)
        {
            int mode = i;
            var b = Btn(recoilLabels[i], VButton.Look.Secondary, () => { recoilMode = mode; Changed(); }, 92, 38, 13);
            b.Selected = recoilMode == mode;
            recoilRow.AddChild(b);
        }
        recoilBox.AddChild(recoilRow);
        row.AddChild(recoilBox);
        v.AddChild(row);
        v.AddChild(Para(L(
            "These values apply to each exercise you add with +. COACH picks the climb per drill (on for spray and map drills, off for flick/micro precision work).",
            "Estos valores se aplican a cada ejercicio que añadas con +. COACH elige la subida por ejercicio (activada en spray y mapas, desactivada en flick/micro de precisión)."), 13, UiTheme.Dim));
        return panel;
    }

    Control Stepper(string caption, string value, float down, float up, float min, float max, Action<float> set)
    {
        float k = K;
        float current = caption.Contains("MIN") || caption.Contains("MINUT") ? addMinutes : addSens;
        var box = VBox(2 * k);
        box.AddChild(Lbl(caption, UiTheme.HudWide, 11, UiTheme.Dim));
        var r = HBox(6 * k);
        r.AddChild(Btn("−", VButton.Look.Secondary, () => { set(Math.Clamp(current + down, min, max)); Changed(); }, 46, 38, 16));
        var val = Lbl(value, UiTheme.Display, 20, UiTheme.Text);
        val.CustomMinimumSize = new Vector2(84 * k, 0);
        val.HorizontalAlignment = HorizontalAlignment.Center;
        val.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        r.AddChild(val);
        r.AddChild(Btn("+", VButton.Look.Secondary, () => { set(Math.Clamp(current + up, min, max)); Changed(); }, 46, 38, 16));
        box.AddChild(r);
        return box;
    }

    Control DrillsPanel()
    {
        float k = K;
        var panel = new VPanel { Title = L("DRILLS", "EJERCICIOS"), Caption = L("tap + to add with the values above", "pulsa + para añadir con los valores de arriba"), K = k };
        var v = VBox(8 * k);
        panel.AddChild(v);
        var host = VBox(4 * k);
        host.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        v.AddChild(host);

        var rows = new List<(Control Row, string Text)>();
        var empty = new Label { Text = L("No drills match that search.", "Ningún ejercicio coincide con esa búsqueda."), Visible = false };
        var search = TaskSearch.Create(k, searchText, text =>
        {
            searchText = text;
            focusKind = "search";
            int shown = 0;
            foreach (var (row, rowText) in rows) { row.Visible = TaskSearch.Matches(text, rowText); if (row.Visible) shown++; }
            empty.Visible = shown == 0;
        });
        searchBox = search;
        search.FocusEntered += () => focusKind = "search";
        host.AddChild(search);
        host.AddChild(empty);

        foreach (var group in drills.GroupBy(d => d.Category))
        {
            var header = new SectionLabel { Text = Loc.T(group.Key), K = k };
            host.AddChild(header);
            rows.Add((header, group.Key));
            foreach (var d in group)
            {
                string key = d.Key;
                var row = HBox(10 * k);
                var texts = VBox(1 * k);
                texts.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                texts.AddChild(Lbl(d.Name, UiTheme.Display, 16, UiTheme.Text));
                var meta = Lbl(Loc.T(d.Description), UiTheme.Body, 12, UiTheme.Dim);
                meta.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                texts.AddChild(meta);
                row.AddChild(texts);
                var add = Btn("+", VButton.Look.Primary, () => AddTask(key), 56, 40, 18);
                add.TooltipText = L("Add to the session", "Añadir a la sesión");
                row.AddChild(add);
                host.AddChild(row);
                rows.Add((row, $"{d.Name} {d.Description} {d.Category} {d.Key}"));
            }
        }
        if (searchText.Length > 0)
        {
            int shown = 0;
            foreach (var (row, rowText) in rows) { row.Visible = TaskSearch.Matches(searchText, rowText); if (row.Visible) shown++; }
            empty.Visible = shown == 0;
        }
        return panel;
    }

    Control DraftPanel()
    {
        float k = K;
        var panel = new VPanel
        {
            Title = L("SESSION TASKS", "TAREAS DE LA SESIÓN"),
            Caption = draft.Count == 0 ? "" : L($"{draft.Count} tasks · {DraftMinutes:0} min", $"{draft.Count} tareas · {DraftMinutes:0} min"),
            K = k,
        };
        var v = VBox(8 * k);
        panel.AddChild(v);
        if (draft.Count == 0)
        {
            v.AddChild(Para(L("Nothing here yet. Add exercises above, or describe the session to the AI below.",
                "Todavía no hay nada. Añade ejercicios arriba, o describe la sesión a la IA abajo."), 13, UiTheme.Dim));
        }
        for (int i = 0; i < draft.Count; i++)
        {
            int index = i;
            var t = draft[i];
            var row = HBox(8 * k);
            var texts = VBox(1 * k);
            texts.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            texts.AddChild(Lbl($"{i + 1}. {CoachData.DrillName(t.Drill)}", UiTheme.Display, 16, UiTheme.Text));
            string meta = $"{t.Minutes:0} {L("MIN", "MIN")} · ×{t.Sens.ToString("0.00", CultureInfo.InvariantCulture)} · {(t.Recoil ? "RECOIL ON" : "RECOIL OFF")}" + (t.Note.Length > 0 ? $" · {t.Note}" : "");
            var metaLbl = Lbl(meta, UiTheme.Body, 12, UiTheme.Dim);
            metaLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            texts.AddChild(metaLbl);
            row.AddChild(texts);
            row.AddChild(Btn("↑", VButton.Look.Secondary, () => Move(index, -1), 44, 36, 14));
            row.AddChild(Btn("↓", VButton.Look.Secondary, () => Move(index, 1), 44, 36, 14));
            row.AddChild(Btn("✕", VButton.Look.Secondary, () => { draft.RemoveAt(index); SetStatus(L("Task removed.", "Tarea eliminada."), "ok"); }, 44, 36, 14));
            v.AddChild(row);
        }
        var actions = HBox(10 * k);
        var save = Btn(L("SAVE SESSION", "GUARDAR SESIÓN"), VButton.Look.Primary, () => SaveSession(start: false), 230, 46, 15);
        save.Disabled = draft.Count == 0;
        actions.AddChild(save);
        var start = Btn(L("START SESSION", "EMPEZAR SESIÓN"), VButton.Look.Primary, () => SaveSession(start: true), 230, 46, 15);
        start.Disabled = draft.Count == 0;
        actions.AddChild(start);
        var clear = Btn(L("CLEAR", "VACIAR"), VButton.Look.Secondary, () => { draft.Clear(); SetStatus(L("Session cleared.", "Sesión vaciada."), "ok"); }, 140, 46, 15);
        clear.Disabled = draft.Count == 0;
        actions.AddChild(clear);
        v.AddChild(actions);
        if (status.Length > 0)
            v.AddChild(Para(status, 13, statusKind == "err" ? UiTheme.Warn : UiTheme.Good));
        return panel;
    }

    Control AiPanel()
    {
        float k = K;
        bool canAi = NimCoach.ShouldAnalyze(Main.I.Settings) || (Main.I.Dev && CmdLine.Has("--taskstudio-ai-fixture"));
        var panel = new VPanel { Title = L("DESCRIBE IT · OPTIONAL AI", "DESCRÍBELO · IA OPCIONAL"), Caption = L("your AI, only when you press the button", "tu IA, solo al pulsar el botón"), K = k };
        var v = VBox(10 * k);
        panel.AddChild(v);
        v.AddChild(Para(L(
            "Write what you want to train and the studio builds the tasks for you. The AI uses the provider or local model from Settings; the local suggestion works always, offline, with the same drill library.",
            "Escribe qué quieres entrenar y el estudio crea las tareas por ti. La IA usa el proveedor o modelo local de Ajustes; la sugerencia local funciona siempre, sin conexión, con la misma biblioteca de ejercicios."), 13, UiTheme.TextSoft));
        promptBox = Styled(L("e.g. 10 min of flicks braking early, 5 min counterstrafe, sens ×1.2",
            "p. ej. 10 min de flicks frenando pronto, 5 min de counterstrafe, sens ×1.2"), promptText, k, TaskIntent.MaxPromptChars);
        promptBox.FocusEntered += () => focusKind = "prompt";
        promptBox.TextChanged += t => promptText = t;
        v.AddChild(promptBox);
        var row = HBox(10 * k);
        var ai = Btn(aiPending ? L("THINKING…", "PENSANDO…") : L("BUILD WITH AI", "CREAR CON IA"), VButton.Look.Primary, () => StartAi(fixture: false), 230, 46, 15);
        ai.Disabled = aiPending || !canAi;
        ai.TooltipText = !canAi
            ? L("Enable AI analysis and your own key (or a local model) in Settings → Gameplay", "Activa AI ANALYSIS y tu clave (o un modelo local) en Ajustes → Gameplay")
            : L("One on-demand request with your configured provider", "Una solicitud bajo demanda con tu proveedor configurado");
        row.AddChild(ai);
        var local = Btn(L("SUGGEST LOCALLY", "SUGERIR LOCAL"), VButton.Look.Secondary, StartLocal, 210, 46, 15);
        local.Disabled = aiPending;
        row.AddChild(local);
        v.AddChild(row);
        if (aiPending)
        {
            spinner = new DrawBox
            {
                CustomMinimumSize = new Vector2(0, 54 * k),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                OnDraw = d =>
                {
                    var c = d.Size / 2;
                    CoachDraw.Spinner(d, c - new Vector2(0, 4 * k), 18 * k, K, spinT);
                    Gfx.TextC(d, UiTheme.HudWide, L("THE AI IS BUILDING YOUR SESSION…", "LA IA ESTÁ CREANDO TU SESIÓN…"), c.X, c.Y + 28 * K, UiTheme.Fs(13, K), UiTheme.Dim);
                },
            };
            v.AddChild(spinner);
        }
        else if (!canAi)
        {
            v.AddChild(Para(L("AI is off or has no key yet — the local suggestion below still understands minutes, sensitivity and recoil words.",
                "La IA está apagada o sin clave todavía — la sugerencia local de abajo entiende minutos, sensibilidad y retroceso."), 12, UiTheme.Faint));
        }
        return panel;
    }

    void Changed() { stateRevision++; if (IsInsideTree()) Rebuild(); }

    void SetStatus(string text, string kind) { status = text; statusKind = kind; Changed(); }

    void AddTask(string key)
    {
        if (draft.Count >= TaskIntent.MaxTasks)
        {
            SetStatus(L("The session already has the maximum of 8 tasks.", "La sesión ya tiene el máximo de 8 tareas."), "err");
            return;
        }
        bool recoil = recoilMode == 0 ? CoachPlan.RecoilFor(key).Advice == RecoilAdvice.On : recoilMode == 1;
        draft.Add(new TaskSpec(key, addMinutes, addSens, recoil));
        SetStatus(L($"{CoachData.DrillName(key)} added.", $"{CoachData.DrillName(key)} añadido."), "ok");
    }

    void Move(int index, int dir)
    {
        int to = index + dir;
        if (to < 0 || to >= draft.Count) return;
        (draft[index], draft[to]) = (draft[to], draft[index]);
        Changed();
    }

    Playlist? SaveSession(bool start)
    {
        if (draft.Count == 0) return null;
        string name = (sessionName ?? "").Trim();
        if (name.Length == 0) name = L("MY SESSION", "MI SESIÓN") + " " + DateTime.Now.ToString("dd/MM", CultureInfo.InvariantCulture);
        var p = PlaylistStore.ReplaceRuns(name, TaskIntent.ToRuns(draft));
        if (start) PlaylistRunner.Play(p);
        else SetStatus(L($"Session saved as “{p.Name}” in Playlists.", $"Sesión guardada como «{p.Name}» en Listas."), "ok");
        return p;
    }

    void StartLocal()
    {
        var found = TaskIntent.ParseLocal(promptText, drills);
        if (found.Count == 0)
        {
            SetStatus(L("Try naming drills with minutes, e.g. “10 min flicks, 5 min counterstrafe”.", "Prueba nombrar ejercicios con minutos, p. ej. «10 min de flicks, 5 min de counterstrafe»."), "err");
            return;
        }
        Append(found);
    }

    void Append(List<TaskSpec> specs)
    {
        int added = 0;
        float total = DraftMinutes;
        foreach (var s in specs)
        {
            if (draft.Count >= TaskIntent.MaxTasks) break;
            if (total + s.Minutes > TaskIntent.MaxTotalMinutes) break;
            draft.Add(s);
            total += s.Minutes;
            added++;
        }
        if (Main.I.Dev) GD.Print($"[taskstudio] appended {added} task(s); draft={draft.Count} total={total:0} min");
        SetStatus(added == 0
            ? L("Nothing more fits in this session (8 tasks / 240 min).", "Ya no cabe nada más en esta sesión (8 tareas / 240 min).")
            : L($"{added} task(s) added below — adjust or remove them there.", $"{added} tarea(s) añadida(s) — ajústalas o quítalas ahí abajo."),
            added == 0 ? "err" : "ok");
    }

    static bool DevAiFixture => Main.I.Dev && CmdLine.Has("--taskstudio-ai-fixture");

    const string FixtureJson = """
        {"tasks":[
          {"drill":"flick","minutes":10,"sens":1.2,"recoil":false,"note":"Brake early, then click."},
          {"drill":"counterstrafe","minutes":5,"sens":1.0,"recoil":true,"note":"Stop fully before the shot."}
        ]}
        """;

    void StartAi(bool fixture)
    {
        if (aiPending) return;
        if (fixture || DevAiFixture)
        {
            aiPending = true;
            spinT = 0f;
            int fid = ++aiReqId;
            Changed();
            _ = Task.Run(async () =>
            {
                await Task.Delay(900);
                Callable.From(() =>
                {
                    if (!IsInstanceValid(this) || fid != aiReqId) return;
                    aiPending = false;
                    if (TaskIntent.TryParseAiTasks(FixtureJson, drills, out var specs, out string err)) Append(specs);
                    else { status = err; statusKind = "err"; Changed(); }
                }).CallDeferred();
            });
            return;
        }
        if (!NimCoach.ShouldAnalyze(Main.I.Settings)) return;
        object request;
        try { request = TaskIntent.BuildAiRequest(promptText, drills); }
        catch (Exception e) { SetStatus(e.Message, "err"); return; }
        aiPending = true;
        spinT = 0f;
        int id = ++aiReqId;
        Changed();
        _ = Task.Run(async () =>
        {
            var fetch = await NimCoach.FetchAsync(request, 25).ConfigureAwait(false);
            Callable.From(() =>
            {
                if (!IsInstanceValid(this) || id != aiReqId) return;
                aiPending = false;
                if (fetch.Error.Length > 0) { status = fetch.Error; statusKind = "err"; Changed(); return; }
                if (TaskIntent.TryParseAiTasks(fetch.Content, drills, out var specs, out string err)) Append(specs);
                else { status = L($"The AI answer was rejected ({err}). Try the local suggestion.", $"La respuesta de la IA fue rechazada ({err}). Prueba la sugerencia local."); statusKind = "err"; Changed(); }
            }).CallDeferred();
        });
    }

    /// <summary>Dev end-to-end check: local parse appends tasks, saving writes a real playlist, an optional live
    /// provider round-trip appends AI tasks, and starting the session enters the first drill. Quits with PASS/FAIL.</summary>
    async void RunDevCheck()
    {
        var fails = new List<string>();
        void Check(bool ok, string label)
        {
            GD.Print((ok ? "  PASS " : "  FAIL ") + label);
            if (!ok) fails.Add(label);
        }
        draft.Clear();
        Append(TaskIntent.ParseLocal("10 min de flicks y 5 min de counterstrafe", drills));
        Check(draft.Count == 2 && draft[0].Drill == "flick" && draft[0].Minutes == 10f && draft[1].Drill == "counterstrafe" && draft[1].Minutes == 5f,
            "local parse appends flicks 10 min + counterstrafe 5 min");
        sessionName = "CHECK SESION";
        var saved = SaveSession(start: false);
        Check(saved != null && saved.Modes.Count == 2 && saved.MinutesAt(0) == 10f && saved.MinutesAt(1) == 5f
            && saved.SensAt(0) == 1f && saved.RecoilAt(0) == (CoachPlan.RecoilFor("flick").Advice == RecoilAdvice.On),
            "save writes the playlist with minutes, sensitivity and per-task recoil");

        if (CmdLine.Has("--taskstudio-live"))
        {
            promptText = "10 min de flicks y 5 min de counterstrafe";
            Check(NimCoach.ShouldAnalyze(Main.I.Settings), "live AI: a provider or local model is configured");
            if (!fails.Contains("live AI: a provider or local model is configured"))
            {
                int before = draft.Count;
                StartAi(fixture: false);
                float waited = 0f;
                while (aiPending && waited < 60f) { await Task.Delay(250); waited += 0.25f; }
                Check(!aiPending, $"live AI: request finished in {waited:0}s");
                if (statusKind == "err") GD.Print("[taskstudio-check] live status: " + status);
                Check(draft.Count > before, $"live AI: provider tasks appended ({draft.Count - before} new)");
            }
        }

        // Start last: entering the session replaces this screen, so schedule the verdict before kicking it off.
        var tree = GetTree();
        tree.CreateTimer(4f).Timeout += () =>
        {
            GD.Print(fails.Count == 0 ? "[taskstudio-check] RESULT: PASS" : $"[taskstudio-check] RESULT: FAIL - {string.Join("; ", fails)}");
            tree.Quit(fails.Count == 0 ? 0 : 1);
        };
        try
        {
            var started = SaveSession(start: true);
            Check(started != null && started.Modes.Count == draft.Count, "start flow saves and enters the first drill");
        }
        catch (Exception e)
        {
            Check(false, "start flow threw: " + e.Message);
        }
    }

    void RestoreFocus()
    {
        var target = focusKind switch { "name" => nameBox, "search" => searchBox, "prompt" => promptBox, _ => null };
        if (target == null || !IsInsideTree()) return;
        Callable.From(() =>
        {
            if (!IsInstanceValid(target)) return;
            target.GrabFocus();
            target.CaretColumn = target.Text.Length;
        }).CallDeferred();
    }
}
