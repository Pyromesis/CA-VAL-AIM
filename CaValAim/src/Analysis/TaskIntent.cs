using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CaValAim.Core;
using CaValAim.Modes;

namespace CaValAim.Analysis;

/// <summary>One task the player asked for (or picked by hand): a drill with minutes, a sensitivity multiplier and
/// the camera-climb setting for that run. <see cref="Note"/> is the player's own words for it, shown in the list.</summary>
public sealed record TaskSpec(string Drill, float Minutes, float Sens, bool Recoil, string Note = "");

/// <summary>
/// Turns a free-form request ("10 min de flicks frenando y 5 de counterstrafe, sens x1.2") into concrete tasks.
/// Two paths share the same validated output: a deterministic local keyword parser (always available, no network)
/// and the optional configured AI (strict structured output, drills checked against the local registry). The local
/// parser is the fallback when no provider is configured or the provider's answer fails validation.
/// </summary>
public static class TaskIntent
{
    public const int MaxTasks = 8;
    public const float MaxTotalMinutes = 240f;
    public const int MaxPromptChars = 240;

    public sealed record DrillInfo(string Key, string Name, string Category, string Description);

    /// <summary>Every playable drill the studio can offer (agent drills excluded, like the playlists screen).</summary>
    public static List<DrillInfo> AllowedDrills()
    {
        var list = new List<DrillInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var make in ModeRegistry.All)
        {
            TrainingMode info;
            try { info = make(); } catch { continue; }
            if (info.Category == "Agents") continue;
            if (!seen.Add(info.Key)) continue;
            list.Add(new DrillInfo(info.Key, info.Name, info.Category, info.Description));
        }
        return list;
    }

    public static bool IsAllowed(string key, IReadOnlyCollection<DrillInfo>? allowed = null) =>
        (allowed ?? AllowedDrills()).Any(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));

    static string Fold(string text)
    {
        // Length-preserving accent fold (indices stay aligned with the original for note slices).
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            string d = c.ToString().Normalize(NormalizationForm.FormD);
            char f = d.Length > 0 ? d[0] : c;
            sb.Append(CharUnicodeInfo.GetUnicodeCategory(f) == UnicodeCategory.NonSpacingMark ? c : char.ToLowerInvariant(f));
        }
        return sb.ToString();
    }

    // (keyword in folded text -> drill key). Longer keywords win overlaps, so "strafe bots" beats "strafe".
    static readonly (string Kw, string Drill)[] Keywords =
    {
        ("counterstrafe", "counterstrafe"), ("counter-strafe", "counterstrafe"), ("counter strafe", "counterstrafe"),
        ("strafe bots", "strafebots"), ("strafebots", "strafebots"),
        ("spray transfer", "spray_transfer"), ("spraytransfer", "spray_transfer"),
        ("control de spray", "spray_vandal"), ("spray control", "spray_vandal"), ("spray", "spray_vandal"),
        ("gridshot", "gridshot"), ("grid shot", "gridshot"),
        ("spidershot", "spider"), ("spider", "spider"),
        ("microshot", "microshot"), ("micro shot", "microshot"), ("microajuste", "microshot"),
        ("microadjust", "microshot"), ("micro-adjust", "microshot"), ("micro ajuste", "microshot"),
        ("airtrack", "airtrack"), ("tracking aereo", "airtrack"),
        ("reacttrack", "reacttrack"), ("tracking reactivo", "reacttrack"),
        ("target switch", "switch"), ("cambio de objetivo", "switch"), ("switch", "switch"),
        ("longtaps", "longtaps"), ("long taps", "longtaps"), ("taps largos", "longtaps"),
        ("anti-mirror", "anti-mirror"), ("antimirror", "anti-mirror"), ("anti mirroring", "anti-mirror"),
        ("peekduel", "peekduel"), ("peek duel", "peekduel"), ("duelo de peeks", "peekduel"), ("duelos", "peekduel"),
        ("jumppeek", "jumppeek"), ("salto y peek", "jumppeek"),
        ("jigglepeek", "jigglepeek"), ("jiggle", "jigglepeek"),
        ("peek mix", "peek_mix"), ("peekmix", "peek_mix"),
        ("site clear", "siteclear"), ("siteclear", "siteclear"), ("limpiar el site", "siteclear"),
        ("angle clear", "angleclear"), ("angleclear", "angleclear"), ("limpiar angulos", "angleclear"),
        ("flashpeek", "flashpeek"), ("flash peek", "flashpeek"),
        ("flashmap", "flashmap"),
        ("postplant", "postplant"), ("post plant", "postplant"), ("despues de plantar", "postplant"),
        ("retake", "retake"), ("retomar", "retake"),
        ("deathmatch", "deathmatch"),
        ("sensfinder", "sensfinder"), ("sens finder", "sensfinder"), ("buscar sens", "sensfinder"),
        ("find my sens", "sensfinder"), ("encontrar mi sens", "sensfinder"), ("buscar mi sensibilidad", "sensfinder"),
        ("operator", "operator"),
        ("popup", "popup"), ("pop-up", "popup"),
        ("arsenal", "arsenal"),
        ("sound", "sound"), ("sonido", "sound"), ("audio", "sound"),
        ("reaction", "reaction"), ("reaccion", "reaction"), ("reflejos", "reaction"),
        ("tracking", "tracking"), ("seguimiento", "tracking"), ("rastrear", "tracking"), ("rastreo", "tracking"),
        ("flick", "flick"),
        ("strafe", "counterstrafe"),
        ("peek", "peek"),
        ("micro", "microshot"),
    };

    static readonly Regex MinutesRe = new(@"(\d+(?:[.,]\d+)?)\s*(minutos|minuto|mins|min|horas|hora|hrs|hr|h|segundos|segundo|secs|sec|s)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex SensNumRe = new(@"sens(?:ibilidad)?\s*(?:x|×)?\s*(\d+(?:[.,]\d+)?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex SensPctRe = new(@"sens(?:ibilidad)?[^0-9]{0,12}([+-]?\d+(?:[.,]\d+)?)\s*%",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static float ParseNum(string s) =>
        float.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : float.NaN;

    static float MinutesIn(string folded, int from, int to, float fallback)
    {
        if (to <= from || from >= folded.Length) return fallback;
        from = Math.Max(0, from); to = Math.Min(folded.Length, to);
        var m = MinutesRe.Match(folded, from);
        if (!m.Success || m.Index >= to) return fallback;
        float v = ParseNum(m.Groups[1].Value);
        if (!float.IsFinite(v) || v <= 0) return fallback;
        string unit = m.Groups[2].Value;
        float minutes = unit is "h" or "hr" or "hrs" or "hora" or "horas" ? v * 60f
            : unit is "s" or "sec" or "secs" or "segundo" or "segundos" ? v / 60f : v;
        return Math.Clamp(minutes, 1f, 60f);
    }

    static float SensIn(string folded, int from, int to, float fallback)
    {
        from = Math.Max(0, from); to = Math.Min(folded.Length, to);
        if (to <= from) return fallback;
        string window = folded[from..to];
        var num = SensNumRe.Match(window);
        if (num.Success && ParseNum(num.Groups[1].Value) is { } v && float.IsFinite(v) && v is >= 0.4f and <= 2.5f) return v;
        var pct = SensPctRe.Match(window);
        if (pct.Success && ParseNum(pct.Groups[1].Value) is { } p && float.IsFinite(p)) return Math.Clamp(1f + p / 100f, 0.5f, 2f);
        if (window.Contains("sens alta") || window.Contains("alta sens") || window.Contains("high sens") || window.Contains("sens high")) return 1.1f;
        if (window.Contains("sens baja") || window.Contains("baja sens") || window.Contains("low sens") || window.Contains("sens low")) return 0.9f;
        return fallback;
    }

    static bool RecoilIn(string folded, int from, int to, string drill, bool dflt)
    {
        from = Math.Max(0, from); to = Math.Min(folded.Length, to);
        if (to > from)
        {
            string w = folded[from..to];
            if (w.Contains("sin recoil") || w.Contains("no recoil") || w.Contains("recoil off") || w.Contains("sin subida")) return false;
            if (w.Contains("con recoil") || w.Contains("recoil on") || w.Contains("con subida")) return true;
        }
        return dflt;
    }

    /// <summary>Deterministic request parser: keyword drills with nearby minutes / sensitivity / recoil words.
    /// Returns an empty list when nothing recognizable is found.</summary>
    public static List<TaskSpec> ParseLocal(string? prompt, IReadOnlyCollection<DrillInfo>? allowed = null)
    {
        var tasks = new List<TaskSpec>();
        if (string.IsNullOrWhiteSpace(prompt)) return tasks;
        string original = prompt.Trim();
        if (original.Length > MaxPromptChars) original = original[..MaxPromptChars];
        string folded = Fold(original);
        var ok = allowed == null ? null : new HashSet<string>(allowed.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);

        var hits = new List<(int Start, int Len, string Drill)>();
        foreach (var (kw, drill) in Keywords)
        {
            if (ok != null && !ok.Contains(drill)) continue;
            int at = 0;
            while ((at = folded.IndexOf(kw, at, StringComparison.Ordinal)) >= 0)
            {
                hits.Add((at, kw.Length, drill));
                at += kw.Length;
            }
        }
        // Greedy by position, longest keyword wins overlaps.
        hits.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.Len.CompareTo(a.Len));
        var taken = new List<(int Start, int End, string Drill)>();
        foreach (var h in hits)
        {
            int end = h.Start + h.Len;
            if (taken.Any(t => h.Start < t.End && end > t.Start)) continue;
            taken.Add((h.Start, end, h.Drill));
            if (tasks.Count >= MaxTasks) break;
        }
        taken.Sort((a, b) => a.Start.CompareTo(b.Start));

        float total = 0f;
        foreach (var (start, end, drill) in taken)
        {
            if (tasks.Count >= MaxTasks) break;
            // Minutes usually precede the drill in Spanish ("10 min de flicks") and follow it in English ("10 min flicks").
            float minutes = MinutesIn(folded, Math.Max(0, start - 22), start, float.NaN);
            if (!float.IsFinite(minutes)) minutes = MinutesIn(folded, end, end + 18, 8f);
            float sens = SensIn(folded, Math.Max(0, start - 30), Math.Min(folded.Length, end + 30), 1f);
            bool dflt = CoachPlan.RecoilFor(drill).Advice == RecoilAdvice.On;
            bool recoil = RecoilIn(folded, Math.Max(0, start - 30), Math.Min(folded.Length, end + 30), drill, dflt);
            if (total + minutes > MaxTotalMinutes) break;
            total += minutes;
            int noteFrom = Math.Max(0, start);
            int noteTo = Math.Min(original.Length, end + 24);
            string note = original[noteFrom..noteTo].Trim();
            if (note.Length > 80) note = note[..80].Trim();
            tasks.Add(new TaskSpec(drill, minutes, sens, recoil, note));
        }
        return tasks;
    }

    // ------------------------------------------------------------------ AI (optional, strict)

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    static string CleanPrompt(string? prompt)
    {
        string p = (prompt ?? "").Trim();
        p = string.Concat(p.Where(c => !char.IsControl(c)));
        return p.Length > MaxPromptChars ? p[..MaxPromptChars] : p;
    }

    /// <summary>Structured request for the configured provider: the player's words plus the drills that exist.</summary>
    public static object BuildAiRequest(string? prompt, IReadOnlyCollection<DrillInfo>? allowed = null)
    {
        var drills = (allowed ?? AllowedDrills()).ToArray();
        bool es = Loc.Spanish;
        string system = es
            ? "Eres un planificador de sesiones de CA-VAL-AIM. Conviertes la petición del jugador en tareas de ejercicios reales de la lista permitida. No inventes ejercicios. Cada tarea: drill de la lista, minutos entre 1 y 60, multiplicador de sensibilidad entre 0.5 y 2 (1 = normal), recoil sí/no (en ejercicios de spray mejor sí; en flick/micro/precisión mejor no) y una nota breve con la instrucción concreta. Como máximo 8 tareas y 240 minutos en total. Responde en español con el esquema JSON exigido."
            : "You are a CA-VAL-AIM session planner. Turn the player's request into tasks using only real drills from the allowed list. Never invent drills. Each task: a listed drill, minutes between 1 and 60, a sensitivity multiplier between 0.5 and 2 (1 = normal), recoil yes/no (yes for spray drills, no for flick/micro/precision), and a short note with the concrete instruction. At most 8 tasks and 240 total minutes. Reply in English using the required JSON schema.";
        return new
        {
            model = NimCoach.Model,
            messages = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = JsonSerializer.Serialize(new
                {
                    create_tasks = true,
                    request = CleanPrompt(prompt),
                    allowed_drills = drills.Select(d => new { key = d.Key, name = d.Name, category = d.Category, description = d.Description }).ToArray(),
                    task = es
                        ? "Crea las tareas que pide el jugador, en el orden pedido. Si pide algo imposible, crea lo más parecido con ejercicios permitidos."
                        : "Create the tasks the player asked for, in the requested order. If something is impossible, use the closest allowed drills.",
                }, Json) },
            },
            temperature = 0.3,
            max_tokens = 1200,
            seed = 42,
            stream = false,
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "task_studio_plan",
                    strict = true,
                    schema = new
                    {
                        type = "object",
                        additionalProperties = false,
                        properties = new
                        {
                            tasks = new
                            {
                                type = "array",
                                minItems = 1,
                                maxItems = MaxTasks,
                                items = new
                                {
                                    type = "object",
                                    additionalProperties = false,
                                    properties = new
                                    {
                                        drill = new { type = "string" },
                                        minutes = new { type = "number", minimum = 1, maximum = 60 },
                                        sens = new { type = "number", minimum = 0.5, maximum = 2 },
                                        recoil = new { type = "boolean" },
                                        note = new { type = "string", maxLength = 160 },
                                    },
                                    required = new[] { "drill", "minutes", "sens", "recoil", "note" },
                                },
                            },
                        },
                        required = new[] { "tasks" },
                    },
                },
            },
        };
    }

    /// <summary>Validates a provider answer exactly like the coach validators: strict fields, drills must exist,
    /// numbers clamped to the studio's ranges, session length capped.</summary>
    public static bool TryParseAiTasks(string json, IReadOnlyCollection<DrillInfo>? allowed, out List<TaskSpec> tasks, out string error)
    {
        tasks = new List<TaskSpec>();
        error = "";
        var ok = new HashSet<string>((allowed ?? AllowedDrills()).Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!NimCoach.ExactFields(root, "tasks") || !root.TryGetProperty("tasks", out var arr)
                || arr.ValueKind != JsonValueKind.Array)
            {
                error = "invalid task plan shape";
                return false;
            }
            var items = arr.EnumerateArray().ToArray();
            if (items.Length == 0 || items.Length > MaxTasks)
            {
                error = "task plan has the wrong number of tasks";
                return false;
            }
            float total = 0f;
            foreach (var item in items)
            {
                if (!NimCoach.ExactFields(item, "drill", "minutes", "sens", "recoil", "note")
                    || !NimCoach.Text(item, "drill", 1, 60, out string drill) || !ok.Contains(drill)
                    || !item.TryGetProperty("minutes", out var minutesEl) || !minutesEl.TryGetSingle(out float minutes)
                    || !item.TryGetProperty("sens", out var sensEl) || !sensEl.TryGetSingle(out float sens)
                    || !item.TryGetProperty("recoil", out var recoilEl) || recoilEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !NimCoach.Text(item, "note", 0, 160, out string note))
                {
                    error = "a task is malformed or names an unknown drill";
                    return false;
                }
                if (!float.IsFinite(minutes) || minutes < 1 || minutes > 60 || !float.IsFinite(sens) || sens < 0.5f || sens > 2f)
                {
                    error = "a task's minutes or sensitivity is out of range";
                    return false;
                }
                total += minutes;
                if (total > MaxTotalMinutes)
                {
                    error = "the planned session is too long";
                    return false;
                }
                tasks.Add(new TaskSpec(drill.Trim(), minutes, sens, recoilEl.GetBoolean(), note.Trim()));
            }
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            error = "malformed task plan";
            return false;
        }
    }

    /// <summary>Converts validated specs to playlist runs. Sensitivity goes through the same clamp the runner uses.</summary>
    public static PlaylistRun[] ToRuns(IEnumerable<TaskSpec> specs) =>
        specs.Select(s => new PlaylistRun(s.Drill, s.Recoil, s.Sens, s.Minutes)).ToArray();
}
