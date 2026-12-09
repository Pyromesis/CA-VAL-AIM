using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CaValAim.Core;
using CaValAim.Game;
using CaValAim.Modes;

namespace CaValAim.Analysis;

public sealed record NimCoachTask(string Drill, int Minutes, string Reason, string[] Instructions);
public sealed record NimCoachResult(string Summary, string[] Evidence, NimCoachTask[] Tasks);
public sealed record NimCoachResponse(NimCoachResult? Analysis, string Error, double Seconds);
public sealed record NimCoachFetch(string Content, string Error, double Seconds);

/// <summary>Optional provider-neutral post-run analysis. No conversational input is accepted or exposed.</summary>
public static class NimCoach
{
    public const string Model = "nvidia/nemotron-3.5-bolt-e4b";
    public const string Endpoint = "https://integrate.api.nvidia.com/v1/chat/completions";
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    [StructLayout(LayoutKind.Sequential)]
    struct DataBlob
    {
        public int Length;
        public IntPtr Bytes;
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CryptProtectData(ref DataBlob input, string description, IntPtr entropy, IntPtr reserved,
        IntPtr prompt, int flags, out DataBlob output);
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved,
        IntPtr prompt, int flags, out DataBlob output);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    internal static byte[] Dpapi(byte[] data, bool protect)
    {
        var input = new DataBlob { Length = data.Length, Bytes = Marshal.AllocHGlobal(data.Length) };
        Marshal.Copy(data, 0, input.Bytes, data.Length);
        var output = new DataBlob();
        try
        {
            bool ok = protect
                ? CryptProtectData(ref input, "CA-VAL-AIM.NimCoach.v1", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            var result = new byte[output.Length];
            Marshal.Copy(output.Bytes, result, 0, result.Length);
            return result;
        }
        finally
        {
            if (output.Bytes != IntPtr.Zero) LocalFree(output.Bytes);
            if (input.Bytes != IntPtr.Zero) Marshal.FreeHGlobal(input.Bytes);
        }
    }

    // Legacy NVIDIA helpers retained for existing callers and settings migration.
    public static bool StoreApiKey(AppSettings settings, string key)
    {
        key = key.Trim();
        if (!key.StartsWith("nvapi-", StringComparison.Ordinal)) return false;
        if (!ProviderGateway.StoreApiKey(settings, "nvidia", key)) return false;
        settings.AiCoachEnabled = true;
        return true;
    }

    public static string? ApiKeyFor(AppSettings settings) => ProviderGateway.ApiKeyFor(settings, "nvidia");

    public static void ClearApiKey(AppSettings settings)
    {
        ProviderGateway.ClearApiKey(settings, "nvidia");
        settings.AiCoachEnabled = false;
    }

    public static bool Available => ProviderGateway.ProviderFor(Main.I.Settings) == "local"
        ? LocalModelManager.CanUse(Main.I.Settings.LocalModelTier)
        : !string.IsNullOrWhiteSpace(ProviderGateway.ApiKeyFor(Main.I.Settings, ProviderGateway.ProviderFor(Main.I.Settings)));
    public static bool ShouldAnalyze(AppSettings settings)
    {
        if (!settings.AiCoachEnabled) return false;
        string provider = ProviderGateway.ProviderFor(settings);
        return provider == "local" ? LocalModelManager.CanUse(settings.LocalModelTier)
            : !string.IsNullOrWhiteSpace(ProviderGateway.ApiKeyFor(settings, provider));
    }

    static HashSet<string> AllowedDrills(RunReview review)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in review.PrescribedDrills) keys.Add(key);
        foreach (var issue in review.Issues)
            foreach (var key in issue.Drills ?? Array.Empty<string>()) keys.Add(key);
        foreach (var key in CoachPlan.FromRun(review).Drills) keys.Add(key);
        if (keys.Count == 0)
            foreach (var step in CoachPlan.Starter) keys.Add(step.Key);
        keys.RemoveWhere(key => ModeRegistry.Find(key) == null);
        return keys;
    }

    internal static List<string> DirectionRules(RunReview review)
    {
        var rules = new List<string>();
        foreach (var issue in review.Issues)
        {
            switch (issue.Id)
            {
                case "RUN_GUN":
                    rules.Add("RUN_GUN: reduce moving_shot_pct and early_shot_pct. Never recommend increasing or maintaining them, and never advise firing before stopping.");
                    break;
                case "OVERFLICK":
                    rules.Add("OVERFLICK: reduce overshoot and improve braking. Never recommend larger overshoot.");
                    break;
                case "UNDERFLICK":
                    rules.Add("UNDERFLICK: complete the first motion. Never recommend stopping shorter.");
                    break;
                case "JITTER":
                case "TRACK_BEHIND":
                case "TRACK_OVERRUN":
                    rules.Add("TRACKING: improve smooth time on target. Never recommend less time on target.");
                    break;
            }
        }
        if (review.Metrics.GetValueOrDefault("move.moving_shot_pct") >= 30 || review.Metrics.GetValueOrDefault("move.early_shot_pct") >= 30)
            rules.Add("MOVEMENT: moving_shot_pct and early_shot_pct are faults to reduce, never targets to increase or maintain.");
        return rules.Distinct().ToList();
    }

    static Dictionary<string, float> RequestMetrics(RunReview review)
    {
        string[] prefixes = { "move.", "flick.", "track.", "xhair.", "react.", "shot.", "head.", "micro.", "spray.", "game.", "run.", "training.", "replay." };
        return review.Metrics.Where(pair => prefixes.Any(prefix => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                && float.IsFinite(pair.Value))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal).Take(100)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    public static object BuildRequest(RunTelemetry run, RunReview review)
    {
        var metrics = RequestMetrics(review);
        // Per-engagement medians and worst-direction stats of this exact run (only the Rewind caller merges them).
        var replay = metrics.Where(pair => pair.Key.StartsWith("replay.", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        var allowed = AllowedDrills(review).OrderBy(key => key, StringComparer.OrdinalIgnoreCase).Select(key =>
        {
            var mode = ModeRegistry.Find(key)!.Invoke();
            return new { key, name = mode.Name, description = mode.Description, recoil = CoachPlan.RecoilFor(key).Advice.ToString() };
        }).ToArray();
        var findings = review.Issues.Select(issue => new
        {
            id = issue.Id, title = issue.Title, evidence = issue.Evidence,
            fixes = issue.Fixes ?? Array.Empty<string>(), drills = issue.Drills ?? Array.Empty<string>(),
        }).ToArray();
        bool es = Loc.Spanish;
        object example = es
            ? new { summary = "Disparas antes de completar la parada, así que la primera bala sale sin precisión.", evidence = new[] { "move.moving_shot_pct: 46" }, tasks = new[] { new { drill = "counterstrafe", minutes = 8, reason = "Reduce los disparos en movimiento", instructions = new[] { "Haz un strafe y suelta la tecla antes de disparar.", "Dispara solo cuando estés quieto." } } } }
            : new { summary = "You fire before the stop is complete, so the first bullet loses accuracy.", evidence = new[] { "move.moving_shot_pct: 46" }, tasks = new[] { new { drill = "counterstrafe", minutes = 8, reason = "Reduce moving shots", instructions = new[] { "Strafe and release the key before firing.", "Shoot only when stationary." } } } };
        string system = es
            ? "Eres un coach de VALORANT que solo analiza estadísticas. No conversas y no aceptas preguntas. No inventes métricas, fallos, objetivos ni ejercicios. Resume el fallo principal en 2-4 frases diagnósticas, nunca copies solo métricas o el nombre de un ejercicio. La evidencia debe tener formato 'clave_métrica: valor' usando solo claves recibidas, nunca como placeholder. Usa solo ejercicios permitidos y respeta las reglas de dirección. Da instrucciones mecánicas concretas, sin promesas ni objetivos numéricos arbitrarios. El objeto 'replay' resume los encuentros de esta partida (medianas de reacción/flick/ajuste/clic y precisión del primer disparo); cítalo en la evidencia cuando explique los fallos nuevos. Responde en español con el esquema JSON exigido."
            : "You are a VALORANT coach analysing statistics only. You do not chat or take questions. Never invent metrics, faults, targets or drills. Summarise the main fault in 2-4 diagnostic sentences; never return only metric keys or a drill name. Evidence entries must use 'metric_key: value' with supplied keys, never as a placeholder. Use only allowed drills and obey direction rules. Give concrete mechanical instructions, without promises or arbitrary numerical targets. The 'replay' object summarises this run's engagements (react/flick/settle/click medians and first-shot accuracy); cite it in the evidence when it explains new faults. Reply in English using the required JSON schema.";
        return new
        {
            model = Model,
            messages = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = JsonSerializer.Serialize(new
                {
                    analysis_only = true,
                    run = new { run.Mode, run.Tier, run.Duration, run.Sens, run.Dpi, run.Weapon, run.Map,
                        shots = run.Shots.Count, hits = run.Shots.Count(shot => shot.Hit), kills = run.Events.Count(e => e.Kind == "kill") },
                    metrics, replay,
                    local_findings = findings,
                    allowed_drills = allowed,
                    direction_rules = DirectionRules(review),
                    valid_example_do_not_copy = example,
                    task = es ? "Analiza la partida. Crea una o dos tareas solo si hay fallos locales; si local_findings está vacío, devuelve tasks=[]." : "Analyse the run. Create one or two tasks only when local findings exist; when local_findings is empty, return tasks=[].",
                }, Json) },
            },
            temperature = 0.2,
            top_p = 0.95,
            max_tokens = 2000,
            seed = 42,
            stream = false,
            chat_template_kwargs = new { enable_thinking = true },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "post_run_coach_analysis",
                    strict = true,
                    schema = new
                    {
                        type = "object",
                        additionalProperties = false,
                        properties = new
                        {
                            summary = new { type = "string" },
                            evidence = new { type = "array", minItems = 1, maxItems = 8, items = new { type = "string" } },
                            tasks = new
                            {
                                type = "array", minItems = 0, maxItems = 3,
                                items = new
                                {
                                    type = "object", additionalProperties = false,
                                    properties = new
                                    {
                                        drill = new { type = "string" },
                                        minutes = new { type = "integer", minimum = 3, maximum = 15 },
                                        reason = new { type = "string" },
                                        instructions = new { type = "array", minItems = 1, maxItems = 4, items = new { type = "string" } },
                                    },
                                    required = new[] { "drill", "minutes", "reason", "instructions" },
                                },
                            },
                        },
                        required = new[] { "summary", "evidence", "tasks" },
                    },
                },
            },
        };
    }

    internal static bool ExactFields(JsonElement obj, params string[] fields) =>
        obj.ValueKind == JsonValueKind.Object && obj.EnumerateObject().Count() == fields.Length
        && fields.All(name => obj.EnumerateObject().Any(property => property.Name == name));

    internal static bool Text(JsonElement obj, string name, int min, int max, out string text)
    {
        text = "";
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return false;
        text = value.GetString() ?? "";
        return text.Trim().Length >= min && text.Length <= max;
    }

    internal static bool Strings(JsonElement obj, string name, int minItems, int maxItems, out string[] values)
    {
        values = Array.Empty<string>();
        if (!obj.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array) return false;
        var items = array.EnumerateArray().ToArray();
        if (items.Length < minItems || items.Length > maxItems || items.Any(item => item.ValueKind != JsonValueKind.String)) return false;
        values = items.Select(item => item.GetString() ?? "").ToArray();
        return values.All(value => value.Trim().Length >= 3 && value.Length <= 500);
    }

    internal static bool BadDirection(RunReview review, string text)
    {
        string t = text.ToLowerInvariant();
        bool runGun = review.Issues.Any(issue => issue.Id == "RUN_GUN")
            || review.Metrics.GetValueOrDefault("move.moving_shot_pct") >= 30 || review.Metrics.GetValueOrDefault("move.early_shot_pct") >= 30;
        if (runGun)
        {
            string[] forbidden =
            {
                "mantener moving_shot_pct", "aumentar moving_shot_pct", "increase moving_shot_pct", "maintain moving_shot_pct",
                "increase moving", "keep firing while moving", "keep moving and shooting", "shoot before stopping",
                "disparar antes de detener", "dispara antes de detener", "sigue disparando en movimiento",
                "más disparos en movimiento", "mas disparos en movimiento", "mantén los disparos en movimiento",
            };
            if (forbidden.Any(t.Contains)) return true;
            if (t.Contains("moving_shot_pct") && (t.Contains("por encima") || t.Contains("above") || t.Contains("aument") || t.Contains("manten") || t.Contains("higher"))) return true;
        }
        if (review.Issues.Any(issue => issue.Id is "JITTER" or "TRACK_BEHIND" or "TRACK_OVERRUN"))
        {
            string[] forbidden =
            {
                "reduce time on target", "less time on target", "decrease time on target", "lower time on target",
                "reduce on-target time", "less on-target time", "decrease on-target time",
                "reduce el tiempo en blanco", "reducir el tiempo en blanco", "menos tiempo en blanco",
                "disminuye el tiempo en blanco", "disminuir el tiempo en blanco", "baja el tiempo en blanco", "bajar el tiempo en blanco",
                "acorta el tiempo en blanco", "acortar el tiempo en blanco",
                "reduce el tiempo sobre el objetivo", "reducir el tiempo sobre el objetivo", "menos tiempo sobre el objetivo",
                "disminuye el tiempo sobre el objetivo", "disminuir el tiempo sobre el objetivo",
                "reduce el tiempo en el blanco", "menos tiempo en el blanco",
            };
            if (forbidden.Any(t.Contains)) return true;
        }
        if (review.Issues.Any(issue => issue.Id == "OVERFLICK")
            && (t.Contains("increase overshoot") || t.Contains("aumentar sobrepasos") || t.Contains("more overshoot"))) return true;
        if (review.Issues.Any(issue => issue.Id == "UNDERFLICK")
            && (t.Contains("increase undershoot") || t.Contains("stop shorter") || t.Contains("más cortos"))) return true;
        return false;
    }

    internal static bool SummaryDiagnoses(RunReview review, string summary)
    {
        if (review.Issues.Count == 0) return true;
        string text = summary;
        foreach (var key in review.Metrics.Keys) text = text.Replace(key, "", StringComparison.OrdinalIgnoreCase);
        foreach (var issue in review.Issues)
        {
            string[] keywords = issue.Id switch
            {
                "RUN_GUN" => new[] { "moving", "movimiento", "dispar", "fren", "stop" },
                "OVERFLICK" => new[] { "over", "pasar", "brake", "flick", "fren" },
                "UNDERFLICK" => new[] { "short", "corto", "distance", "flick", "movimiento" },
                "PREMATURE" => new[] { "early", "premature", "pronto", "click", "dispar" },
                "XHAIR_LOW" => new[] { "crosshair", "mira", "head", "cabeza", "angle", "ángulo" },
                _ => issue.Id.Split('_').Where(word => word.Length >= 4).ToArray(),
            };
            if (keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    internal static bool EvidenceMatches(string line, IReadOnlyDictionary<string, float> metrics)
    {
        int colon = line.IndexOf(':');
        if (colon <= 0 || !metrics.TryGetValue(line[..colon].Trim(), out float expected)) return false;
        string text = line[(colon + 1)..].Trim();
        if (text.EndsWith('%')) text = text[..^1].Trim();
        text = text.Replace(',', '.');
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!float.TryParse(text, style, CultureInfo.InvariantCulture, out float actual) || !float.IsFinite(actual)) return false;
        float tolerance = Math.Max(.005f, Math.Abs(expected) * .0001f);
        return Math.Abs(actual - expected) <= tolerance;
    }

    public static bool TryParse(string json, RunReview review, out NimCoachResult? result, out string error)
    {
        result = null;
        error = "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!ExactFields(root, "summary", "evidence", "tasks") || !Text(root, "summary", 20, 800, out string summary)
                || !Strings(root, "evidence", 1, 8, out string[] evidence) || !root.TryGetProperty("tasks", out var taskElement)
                || taskElement.ValueKind != JsonValueKind.Array)
            {
                error = "invalid coach response shape";
                return false;
            }
            var allowed = AllowedDrills(review);
            var metrics = RequestMetrics(review);
            if (evidence.Any(line => !EvidenceMatches(line, metrics)))
            {
                error = "evidence does not match a measured value sent in the request";
                return false;
            }
            string[] contextOnly = { "run.secs", "run.weapon", "run.recoil", "context.", "analysis.version" };
            if (evidence.All(line => contextOnly.Any(key => line.Contains(key, StringComparison.OrdinalIgnoreCase))))
            {
                error = "evidence contains only run context";
                return false;
            }
            if (!SummaryDiagnoses(review, summary))
            {
                error = "summary does not diagnose the measured fault";
                return false;
            }
            var taskItems = taskElement.EnumerateArray().ToArray();
            if (taskItems.Length > 3)
            {
                error = "too many practice tasks";
                return false;
            }
            var tasks = new List<NimCoachTask>();
            int totalMinutes = 0;
            foreach (var item in taskItems)
            {
                if (!ExactFields(item, "drill", "minutes", "reason", "instructions")
                    || !Text(item, "drill", 1, 100, out string drill) || !allowed.Contains(drill)
                    || !item.TryGetProperty("minutes", out var minutesElement) || !minutesElement.TryGetInt32(out int minutes)
                    || !Text(item, "reason", 8, 500, out string reason) || !Strings(item, "instructions", 1, 4, out string[] instructions))
                {
                    error = "invalid or disallowed practice task";
                    return false;
                }
                if (minutes < 3 || minutes > 15 || tasks.Any(task => task.Drill.Equals(drill, StringComparison.OrdinalIgnoreCase)))
                {
                    error = "invalid duration or duplicate drill";
                    return false;
                }
                totalMinutes += minutes;
                if (totalMinutes > 30 || BadDirection(review, string.Join("\n", summary, reason, string.Join("\n", instructions))))
                {
                    error = "advice contradicts the measured fault";
                    return false;
                }
                tasks.Add(new NimCoachTask(drill, minutes, reason, instructions));
            }
            if (tasks.Count == 0 && review.Issues.Count > 0)
            {
                error = "a measured fault received no corrective task";
                return false;
            }
            if (BadDirection(review, summary))
            {
                error = "advice contradicts the measured fault";
                return false;
            }
            result = new NimCoachResult(summary, evidence, tasks.ToArray());
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            error = "malformed coach response";
            return false;
        }
    }

    public static NimCoachResponse ValidateResponse(string json, RunReview review, double seconds)
    {
        if (CmdLine.Dev && CmdLine.Has("--ai-trace")) Log.Info($"[ai-coach] {json}");
        if (TryParse(json, review, out var analysis, out string error))
        {
            Log.Info($"[ai-coach] accepted in {seconds:0.0}s");
            return new NimCoachResponse(analysis, "", seconds);
        }
        Log.Info($"[ai-coach] rejected: {error}");
        return new NimCoachResponse(null, error, seconds);
    }

    public static async Task<NimCoachFetch> FetchAsync(object request, int timeoutSeconds = 12)
    {
        var settings = ProviderGateway.Snapshot(Main.I.Settings);
        string provider = ProviderGateway.ProviderFor(settings);
        if (provider == "local") return await LocalModelManager.FetchSelectedAsync(settings, request,
            Math.Max(timeoutSeconds, 120)).ConfigureAwait(false);
        return await ProviderGateway.FetchAsync(settings, request, timeoutSeconds).ConfigureAwait(false);
    }

    public static async Task<NimCoachResponse> AnalyzeAsync(RunTelemetry run, RunReview review)
    {
        var fetch = await FetchAsync(BuildRequest(run, review)).ConfigureAwait(false);
        return fetch.Error.Length > 0 ? new NimCoachResponse(null, fetch.Error, fetch.Seconds) : ValidateResponse(fetch.Content, review, fetch.Seconds);
    }
}
