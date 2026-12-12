using System.Text.Json;
using CaValAim.Core;
using CaValAim.Modes;

namespace CaValAim.Analysis;

public sealed record NimProfileSensitivity(string Direction, float Sens, string Reason);
public sealed record NimProfileResult(string Summary, string[] Evidence, NimCoachTask[] Tasks, NimProfileSensitivity Sensitivity);
public sealed record NimProfileResponse(NimProfileResult? Analysis, string Error, double Seconds);

/// <summary>On-demand aggregate Coach analysis. Local measurements, drills and sensitivity remain authoritative.</summary>
public static class NimProfileCoach
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static bool HasEvidence(SkillProfile profile) => profile.RunsAnalyzed > 0
        && (profile.Metrics.Count > 0 || profile.Skills.Count > 0 || profile.Problems.Count > 0 || profile.SensLab is { HasData: true });

    static float CurrentSens(SkillProfile profile)
    {
        if (profile.Sens is { CurrentSens: > 0 } advice) return advice.CurrentSens;
        if (profile.SensLab is { CurrentSens: > 0 }) return profile.SensLab.CurrentSens;
        return Main.I.Sens;
    }

    static (string Direction, float Sens) LocalSensitivity(SkillProfile profile)
    {
        if (profile.Sens is { CurrentSens: > 0, RecommendedSens: > 0 } advice)
            return advice.Direction == "keep" ? ("keep", advice.CurrentSens) : (advice.Direction, advice.RecommendedSens);
        return ("keep", CurrentSens(profile));
    }

    static Dictionary<string, float> ProfileMetrics(SkillProfile profile)
    {
        string[] prefixes = { "move.", "flick.", "track.", "xhair.", "react.", "shot.", "head.", "micro.", "spray.", "sens.", "game.", "run.", "training." };
        var metrics = profile.Metrics.Where(pair => prefixes.Any(prefix => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                && float.IsFinite(pair.Value))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal).Take(100)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        void Put(string key, float value)
        {
            if (float.IsFinite(value) && !metrics.ContainsKey(key)) metrics[key] = value;
        }
        Put("profile.runs_analyzed", profile.RunsAnalyzed);
        Put("profile.overall_tier", profile.OverallTier);
        Put("profile.overall_confidence", profile.OverallConfidence);
        foreach (var skill in profile.Skills)
        {
            string key = skill.Skill.ToString().ToLowerInvariant();
            Put($"skill.{key}.tier", skill.Tier);
            Put($"skill.{key}.confidence", skill.Confidence);
            Put($"skill.{key}.samples", skill.Samples);
        }
        foreach (var (skill, delta) in profile.Trend)
            if (float.IsFinite(delta)) Put($"trend.{skill.ToString().ToLowerInvariant()}.tier_delta", delta);
        Put("sens.current", CurrentSens(profile));
        if (profile.Sens is { } sens)
        {
            Put("sens.recommended", sens.RecommendedSens);
            Put("sens.current_cm360", sens.CurrentCm360);
            Put("sens.recommended_cm360", sens.RecommendedCm360);
            Put("sens.confidence", sens.Confidence);
        }
        return metrics;
    }

    static HashSet<string> AllowedDrills(SkillProfile profile)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in CoachPlan.Build(profile).Drills) keys.Add(key);
        foreach (var issue in profile.Problems)
        {
            foreach (var key in issue.Drills ?? Array.Empty<string>()) keys.Add(key);
            if (PersonalDrills.For(issue, profile.Metrics) is { } personal) keys.Add(personal);
        }
        if (keys.Count == 0)
            foreach (var step in CoachPlan.Starter) keys.Add(step.Key);
        keys.RemoveWhere(key => ModeRegistry.Find(key) == null);
        return keys;
    }

    static RunReview LocalReview(SkillProfile profile) => new()
    {
        Metrics = profile.Metrics,
        Issues = profile.Problems,
        Findings = profile.Problems,
    };

    static float? FiniteOrNull(float value) => float.IsFinite(value) ? value : null;

    public static object BuildRequest(SkillProfile profile)
    {
        var metrics = ProfileMetrics(profile);
        var review = LocalReview(profile);
        var allowed = AllowedDrills(profile).OrderBy(key => key, StringComparer.OrdinalIgnoreCase).Select(key =>
        {
            var mode = ModeRegistry.Find(key)!.Invoke();
            return new { key, name = mode.Name, description = mode.Description, recoil = CoachPlan.RecoilFor(key).Advice.ToString() };
        }).ToArray();
        var findings = profile.Problems.Select(issue => new
        {
            id = issue.Id, skill = issue.Skill.ToString(), severity = issue.Severity.ToString(), title = issue.Title,
            evidence = issue.Evidence, fixes = issue.Fixes ?? Array.Empty<string>(), drills = issue.Drills ?? Array.Empty<string>(),
        }).ToArray();
        var (direction, recommended) = LocalSensitivity(profile);
        float biasR = SensAdvisor.BiasR(profile.Metrics);
        object sensitivity = new
        {
            current_sens = CurrentSens(profile), dpi = Main.I.Settings.Dpi,
            direction, recommended_sens = recommended,
            confidence = profile.Sens?.Confidence ?? 0,
            reason = profile.Sens?.Reason ?? "No local sensitivity candidate is supported yet.",
            // Raw landing evidence so the AI can genuinely analyse the sensitivity instead of echoing the local
            // candidate: it may propose its own value inside the guardrails (validated on receipt, then A/B-tested).
            bias_r = float.IsFinite(biasR) ? biasR : (float?)null,
            gain = FiniteOrNull(profile.Metrics.GetValueOrDefault("flick.gain", float.NaN)),
            counted_flicks = profile.Metrics.GetValueOrDefault("flick.n_still") + profile.Metrics.GetValueOrDefault("sens.n"),
            overshoots = profile.Metrics.GetValueOrDefault("flick.n_over") + profile.Metrics.GetValueOrDefault("sens.over"),
            undershoots = profile.Metrics.GetValueOrDefault("flick.n_under") + profile.Metrics.GetValueOrDefault("sens.under"),
        };
        bool es = Loc.Spanish;
        string system = es
            ? "Eres un coach de VALORANT que solo analiza estadísticas agregadas. No conversas ni aceptas preguntas. No inventes métricas, fallos ni ejercicios. Resume el diagnóstico principal en 2-4 frases. La evidencia debe tener formato 'clave_métrica: valor' y copiar un valor recibido. Crea de una a cuatro tareas con drills permitidos, direcciones seguras e instrucciones mecánicas concretas. Esas tareas formarán una playlist con sus minutos. En sensitivity analiza la evidencia de aterrizaje (sensitivity.bias_r: positivo = te pasas, gain: >1 = te pasas, overshoots/undershoots) y propón la mejor sens: la dirección debe coincidir con el signo de esa evidencia, el valor dentro de ±18% de current_sens y entre 15 y 100 cm/360, y cita las métricas de sensibilidad que lo justifican; si la evidencia es débil o mixta, usa keep con la sens actual. Tu candidata se valida y se prueba en A/B antes de aplicarse. Responde en español con el esquema JSON exigido."
            : "You are a VALORANT coach analysing aggregate statistics only. You do not chat or take questions. Never invent metrics, faults or drills. Summarise the main diagnosis in 2-4 sentences. Evidence must use 'metric_key: value' and copy a supplied value. Create one to four tasks using allowed drills, safe directions and concrete mechanical instructions; those tasks become a timed playlist. In sensitivity, analyse the landing evidence (sensitivity.bias_r: positive = overshooting, gain: >1 = overshooting, overshoots/undershoots) and propose the best sens: the direction must match the evidence sign, the value within ±18% of current_sens and 15–100 cm/360, citing the sens metrics that justify it; with weak or mixed evidence, use keep at the current sens. Your candidate is validated and A/B-tested before it can be applied. Reply in English using the required JSON schema.";
        return new
        {
            model = NimCoach.Model,
            messages = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = JsonSerializer.Serialize(new
                {
                    analysis_only = true,
                    scope = new { runs_analyzed = profile.RunsAnalyzed, updated = profile.Updated, trend_span = profile.TrendSpan },
                    metrics,
                    overall = new { tier = FiniteOrNull(profile.OverallTier), confidence = FiniteOrNull(profile.OverallConfidence), percentile = FiniteOrNull(profile.OverallPercentile) },
                    skills = profile.Skills.Select(skill => new
                    {
                        skill = skill.Skill.ToString(), tier = FiniteOrNull(skill.Tier), confidence = FiniteOrNull(skill.Confidence),
                        samples = skill.Samples, headline = skill.Headline,
                    }).ToArray(),
                    trends = profile.Trend.Where(pair => float.IsFinite(pair.Value)).ToDictionary(pair => pair.Key.ToString(), pair => pair.Value),
                    local_findings = findings,
                    strengths = profile.Strengths.Take(8).ToArray(),
                    local_plan = CoachPlan.Build(profile).Steps.Select(step => new { step.Drill, step.Runs, step.Why }).ToArray(),
                    allowed_drills = allowed,
                    direction_rules = NimCoach.DirectionRules(review),
                    sensitivity,
                    task = es ? "Analiza todo el perfil agregado, crea las tareas y explica la recomendación de sensibilidad local." : "Analyse the complete aggregate profile, create the tasks and explain the local sensitivity recommendation.",
                }, Json) },
            },
            temperature = 0.2,
            top_p = 0.95,
            max_tokens = 3000,
            seed = 42,
            stream = false,
            chat_template_kwargs = new { enable_thinking = true },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "aggregate_ai_coach_analysis",
                    strict = true,
                    schema = new
                    {
                        type = "object", additionalProperties = false,
                        properties = new
                        {
                            summary = new { type = "string" },
                            evidence = new { type = "array", minItems = 1, maxItems = 10, items = new { type = "string" } },
                            tasks = new
                            {
                                type = "array", minItems = 1, maxItems = 4,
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
                            sensitivity = new
                            {
                                type = "object", additionalProperties = false,
                                properties = new
                                {
                                    direction = new { type = "string", @enum = new[] { "keep", "lower", "higher" } },
                                    sens = new { type = "number" },
                                    reason = new { type = "string" },
                                },
                                required = new[] { "direction", "sens", "reason" },
                            },
                        },
                        required = new[] { "summary", "evidence", "tasks", "sensitivity" },
                    },
                },
            },
        };
    }

    public static bool TryParse(string json, SkillProfile profile, out NimProfileResult? result, out string error)
    {
        result = null;
        error = "";
        try
        {
            if (!HasEvidence(profile)) { error = "not enough measured profile data"; return false; }
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!NimCoach.ExactFields(root, "summary", "evidence", "tasks", "sensitivity")
                || !NimCoach.Text(root, "summary", 20, 1000, out string summary)
                || !NimCoach.Strings(root, "evidence", 1, 10, out string[] evidence)
                || !root.TryGetProperty("tasks", out var taskElement) || taskElement.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("sensitivity", out var sensElement))
            {
                error = "invalid profile analysis shape";
                return false;
            }
            var metrics = ProfileMetrics(profile);
            if (evidence.Any(line => !NimCoach.EvidenceMatches(line, metrics)))
            {
                error = "evidence does not match a measured value sent in the request";
                return false;
            }
            string[] contextOnly = { "profile.runs_analyzed", "run.secs", "run.weapon", "run.recoil", "context.", "analysis.version" };
            if (evidence.All(line => contextOnly.Any(key => line.Contains(key, StringComparison.OrdinalIgnoreCase))))
            {
                error = "evidence contains only profile context";
                return false;
            }
            var review = LocalReview(profile);
            if (!NimCoach.SummaryDiagnoses(review, summary))
            {
                error = "summary does not diagnose the measured profile";
                return false;
            }
            if (!NimCoach.ExactFields(sensElement, "direction", "sens", "reason")
                || !NimCoach.Text(sensElement, "direction", 2, 10, out string direction)
                || !sensElement.TryGetProperty("sens", out var sensValue) || !sensValue.TryGetSingle(out float sens)
                || !float.IsFinite(sens) || sens <= 0
                || !NimCoach.Text(sensElement, "reason", 8, 500, out string sensReason))
            {
                error = "invalid sensitivity recommendation";
                return false;
            }
            // The AI may propose its own candidate from the landing evidence, inside hard guardrails:
            // coherent direction, within ±18% of current, inside the 15–100 cm/360 band, never against a
            // strong local candidate's direction, and only against weak local evidence when the measured
            // bias/gain itself is strong. Anything accepted here still has to survive a matched A/B test
            // in the UI before it can be applied.
            var local = LocalSensitivity(profile);
            float current = CurrentSens(profile);
            int dpi = Main.I.Settings.Dpi;
            bool coherent = direction switch
            {
                "lower" => sens < current,
                "higher" => sens > current,
                "keep" => MathF.Abs(sens - current) <= current * .001f,
                _ => false,
            };
            float cm = SensAdvisor.Cm360(sens, dpi);
            bool bounds = sens >= current * .82f && sens <= current * 1.18f && cm >= 15f && cm <= 100f
                && SensitivityProfiles.Valid(sens);
            float bias = SensAdvisor.BiasR(profile.Metrics);
            float gain = profile.Metrics.GetValueOrDefault("flick.gain", float.NaN);
            float counted = profile.Metrics.GetValueOrDefault("flick.n_still") + profile.Metrics.GetValueOrDefault("sens.n");
            string evidenceDir = float.IsFinite(bias) && bias > .15f || float.IsFinite(gain) && gain > 1.04f ? "lower"
                : float.IsFinite(bias) && bias < -.15f || float.IsFinite(gain) && gain < .96f ? "higher" : "";
            bool strongEvidence = counted >= 60
                && ((float.IsFinite(bias) && MathF.Abs(bias) >= .35f)
                    || (float.IsFinite(gain) && (gain >= 1.06f || gain <= .94f)));
            bool sensOk = direction == "keep" ? coherent
                : coherent && bounds && (local.Direction != "keep"
                    ? direction == local.Direction
                    : strongEvidence && direction == evidenceDir);
            if (!sensOk)
            {
                error = "sensitivity outside the measured guardrails";
                return false;
            }
            var allowed = AllowedDrills(profile);
            var taskItems = taskElement.EnumerateArray().ToArray();
            if (taskItems.Length is < 1 or > 4)
            {
                error = "a profile playlist needs one to four tasks";
                return false;
            }
            var tasks = new List<NimCoachTask>();
            int totalMinutes = 0;
            foreach (var item in taskItems)
            {
                if (!NimCoach.ExactFields(item, "drill", "minutes", "reason", "instructions")
                    || !NimCoach.Text(item, "drill", 1, 100, out string drill) || !allowed.Contains(drill)
                    || !item.TryGetProperty("minutes", out var minutesElement) || !minutesElement.TryGetInt32(out int minutes)
                    || !NimCoach.Text(item, "reason", 8, 500, out string reason)
                    || !NimCoach.Strings(item, "instructions", 1, 4, out string[] instructions))
                {
                    error = "invalid or disallowed profile task";
                    return false;
                }
                if (minutes < 3 || minutes > 15 || tasks.Any(task => task.Drill.Equals(drill, StringComparison.OrdinalIgnoreCase)))
                {
                    error = "invalid duration or duplicate drill";
                    return false;
                }
                totalMinutes += minutes;
                if (totalMinutes > 45 || NimCoach.BadDirection(review, string.Join("\n", summary, reason, string.Join("\n", instructions))))
                {
                    error = "advice contradicts the measured profile";
                    return false;
                }
                tasks.Add(new NimCoachTask(drill, minutes, reason, instructions));
            }
            if (NimCoach.BadDirection(review, string.Join("\n", summary, sensReason)))
            {
                error = "advice contradicts the measured profile";
                return false;
            }
            result = new NimProfileResult(summary, evidence, tasks.ToArray(), new NimProfileSensitivity(direction, sens, sensReason));
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            error = "malformed profile analysis";
            return false;
        }
    }

    public static NimProfileResponse ValidateResponse(string json, SkillProfile profile, double seconds)
    {
        if (CmdLine.Dev && CmdLine.Has("--ai-trace")) Log.Info($"[ai-profile] {json}");
        if (TryParse(json, profile, out var analysis, out string error))
        {
            Log.Info($"[ai-profile] accepted in {seconds:0.0}s");
            return new NimProfileResponse(analysis, "", seconds);
        }
        Log.Info($"[ai-profile] rejected: {error}");
        return new NimProfileResponse(null, error, seconds);
    }

    public static PlaylistRun[] PlaylistRuns(NimProfileResult result) => result.Tasks.Select(task =>
        new PlaylistRun(task.Drill, CoachPlan.RecoilFor(task.Drill).Advice == RecoilAdvice.On, 1f, task.Minutes)).ToArray();
}
