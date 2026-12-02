using System.Text.Json;
using System.Text.Json.Nodes;
using CaValAim.Core;

namespace CaValAim.Analysis;

/// <summary>Offline contract checks for provider request/response conversion and protected key storage.</summary>
static class ProviderGatewayChecks
{
    static object SampleRequest() => new
    {
        model = NimCoach.Model,
        messages = new object[]
        {
            new { role = "system", content = "system rules" },
            new { role = "user", content = "{\"analysis_only\":true}" },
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

    static JsonObject Body(string provider, string model)
    {
        var built = ProviderGateway.BuildRequest(provider, model, SampleRequest());
        return JsonNode.Parse(built.Body)!.AsObject();
    }

    static bool WithoutAdditionalProperties(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            if (obj.ContainsKey("additionalProperties")) return false;
            return obj.All(pair => WithoutAdditionalProperties(pair.Value));
        }
        if (node is JsonArray array) return array.All(WithoutAdditionalProperties);
        return true;
    }

    public static void Run(Action<string> report)
    {
        void Check(bool ok, string label) => report($"  {(ok ? "PASS" : "FAIL")} provider gateway: {label}");

        var overridden = new AppSettings { AiProvider = " OPENAI ", AiModelOverride = " gpt-test " };
        var overriddenBody = Body(ProviderGateway.ProviderFor(overridden), ProviderGateway.ModelFor(overridden, "openai"));
        Check(overriddenBody["model"]!.GetValue<string>() == "gpt-test",
            "provider ids are normalized and a trimmed model override reaches the request");
        Check(ProviderGateway.DefaultModel("nvidia") == NimCoach.Model
            && ProviderGateway.DefaultModel("openai") == "gpt-6-luna"
            && ProviderGateway.DefaultModel("grok") == "grok-4.3"
            && ProviderGateway.DefaultModel("anthropic") == "claude-haiku-5-5"
            && ProviderGateway.DefaultModel("gemini") == "gemini-3.8-flash"
            && ProviderGateway.DefaultModel("local").Length > 0
            && ProviderGateway.DefaultModel("unknown").Length == 0,
            "each supported provider has its intended default model and unknown providers have none");

        var openAi = ProviderGateway.BuildRequest("openai", "gpt-6-luna", SampleRequest());
        var openAiBody = JsonNode.Parse(openAi.Body)!.AsObject();
        Check(openAi.Endpoint == "https://api.openai.com/v1/chat/completions"
            && openAiBody["model"]!.GetValue<string>() == "gpt-6-luna"
            && openAiBody["messages"]!.AsArray().Count == 2
            && openAiBody["messages"]![0]!["role"]!.GetValue<string>() == "system"
            && openAiBody["response_format"]!["json_schema"]!["schema"]!["properties"]!["sensitivity"] != null
            && openAiBody["response_format"]!["json_schema"]!["schema"]!["additionalProperties"]!.GetValue<bool>() == false
            && openAiBody["max_completion_tokens"]!.GetValue<int>() == 2000
            && openAiBody["reasoning_effort"]!.GetValue<string>() == "none"
            && openAiBody["stream"]!.GetValue<bool>() == false
            && !openAiBody.ContainsKey("max_tokens") && !openAiBody.ContainsKey("temperature")
            && !openAiBody.ContainsKey("top_p") && !openAiBody.ContainsKey("chat_template_kwargs"),
            "OpenAI gpt-6-luna uses reasoning_effort none and max_completion_tokens without unsupported sampling or NVIDIA options");
        var grok = ProviderGateway.BuildRequest("grok", "grok-4.3", SampleRequest());
        var local = ProviderGateway.BuildRequest("local", "local", SampleRequest());
        Check(grok.Endpoint == "https://api.x.ai/v1/chat/completions"
            && local.Endpoint == ProviderGateway.LocalEndpoint
            && JsonNode.Parse(grok.Body)!["response_format"] != null
            && JsonNode.Parse(local.Body)!["response_format"] != null,
            "Grok and local use their OpenAI-compatible endpoints and structured response format");
        var nvidia = Body("nvidia", NimCoach.Model);
        Check(nvidia["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>()
            && nvidia["stream"]!.GetValue<bool>() == false,
            "NVIDIA preserves the existing Bolt thinking and non-streaming request options");

        var gemini = ProviderGateway.BuildRequest("gemini", "gemini-3.8-flash", SampleRequest());
        var geminiBody = JsonNode.Parse(gemini.Body)!.AsObject();
        var generation = geminiBody["generationConfig"]!.AsObject();
        var geminiSchema = generation["responseSchema"]!;
        Check(gemini.Endpoint == "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent"
            && geminiBody["system_instruction"]!["parts"]![0]!["text"]!.GetValue<string>() == "system rules"
            && geminiBody["contents"]!.AsArray().Count == 1
            && geminiBody["contents"]![0]!["role"]!.GetValue<string>() == "user"
            && geminiBody["contents"]![0]!["parts"]![0]!["text"]!.GetValue<string>() == "{\"analysis_only\":true}"
            && generation["responseMimeType"]!.GetValue<string>() == "application/json"
            && generation["topP"]!.GetValue<double>() == .95
            && generation["maxOutputTokens"]!.GetValue<int>() == 2000
            && geminiSchema["type"]!.GetValue<string>() == "OBJECT"
            && geminiSchema["properties"]!["tasks"]!["items"]!["type"]!.GetValue<string>() == "OBJECT"
            && geminiSchema["properties"]!["evidence"]!["minItems"]!.GetValue<int>() == 1
            && geminiSchema["properties"]!["evidence"]!["maxItems"]!.GetValue<int>() == 10
            && geminiSchema["properties"]!["sensitivity"]!["properties"]!["direction"]!["enum"]!.AsArray().Count == 3
            && WithoutAdditionalProperties(geminiSchema)
            && !geminiBody.ContainsKey("messages") && !geminiBody.ContainsKey("response_format"),
            "Gemini maps system/user content and generationConfig to a sanitized recursive responseSchema");

        var anthropic = ProviderGateway.BuildRequest("anthropic", "claude-haiku-5-5", SampleRequest());
        var anthropicBody = JsonNode.Parse(anthropic.Body)!.AsObject();
        var tool = anthropicBody["tools"]![0]!;
        Check(anthropic.Endpoint == "https://api.anthropic.com/v1/messages"
            && anthropicBody["system"]!.GetValue<string>() == "system rules"
            && anthropicBody["messages"]!.AsArray().Count == 1
            && anthropicBody["messages"]![0]!["role"]!.GetValue<string>() == "user"
            && anthropicBody["messages"]![0]!["content"]!.GetValue<string>() == "{\"analysis_only\":true}"
            && anthropicBody["max_tokens"]!.GetValue<int>() == 2000
            && tool["name"]!.GetValue<string>() == "aggregate_ai_coach_analysis"
            && tool["strict"]!.GetValue<bool>()
            && tool["input_schema"]!["additionalProperties"]!.GetValue<bool>() == false
            && tool["input_schema"]!["properties"]!["sensitivity"] != null
            && anthropicBody["tool_choice"]!["type"]!.GetValue<string>() == "tool"
            && anthropicBody["tool_choice"]!["name"]!.GetValue<string>() == "aggregate_ai_coach_analysis"
            && !anthropicBody.ContainsKey("response_format"),
            "Anthropic separates system, constrains the user turn to the named tool and preserves input_schema");

        const string coachJson = "{\"summary\":\"Measured diagnosis\",\"evidence\":[\"shot.hits: 34\"],\"tasks\":[]}";
        string openAiResponse = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-test", @object = "chat.completion", created = 1, model = "gpt-test",
            choices = new[] { new { index = 0, message = new { role = "assistant", content = coachJson }, finish_reason = "stop" } },
            usage = new { prompt_tokens = 10, completion_tokens = 5, total_tokens = 15 },
        });
        Check(ProviderGateway.ExtractContent("openai", openAiResponse) == coachJson
            && ProviderGateway.ExtractContent("grok", openAiResponse) == coachJson
            && ProviderGateway.ExtractContent("local", openAiResponse) == coachJson
            && ProviderGateway.ExtractContent("nvidia", openAiResponse) == coachJson,
            "all OpenAI-compatible responses extract only the assistant JSON content");
        string geminiResponse = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        role = "model",
                        parts = new[] { new { text = coachJson[..20] }, new { text = coachJson[20..] } },
                    },
                    finishReason = "STOP",
                },
            },
            usageMetadata = new { promptTokenCount = 10, candidatesTokenCount = 5, totalTokenCount = 15 },
            modelVersion = "gemini-test",
        });
        Check(ProviderGateway.ExtractContent("gemini", geminiResponse) == coachJson,
            "Gemini joins structured text parts from the first candidate");
        string anthropicResponse = JsonSerializer.Serialize(new
        {
            id = "msg_test", type = "message", role = "assistant", model = "claude-test",
            content = new[]
            {
                new { type = "tool_use", id = "toolu_test", name = "aggregate_ai_coach_analysis",
                    input = new { summary = "Measured diagnosis", evidence = new[] { "shot.hits: 34" }, tasks = Array.Empty<object>() } },
            },
            stop_reason = "tool_use", usage = new { input_tokens = 10, output_tokens = 5 },
        });
        using var anthropicContent = JsonDocument.Parse(ProviderGateway.ExtractContent("anthropic", anthropicResponse));
        Check(anthropicContent.RootElement.GetProperty("summary").GetString() == "Measured diagnosis"
            && anthropicContent.RootElement.GetProperty("evidence")[0].GetString() == "shot.hits: 34",
            "Anthropic extracts the forced tool_use input as the coach JSON document");

        var protectedSettings = new AppSettings();
        string[] providers = { "nvidia", "openai", "grok", "anthropic", "gemini" };
        bool stored = true;
        string KeyFor(string provider) => provider == "nvidia" ? "nvapi-nvidia-PLAINTEXT-MARKER" : $"test-{provider}-PLAINTEXT-MARKER";
        foreach (string provider in providers)
            stored &= ProviderGateway.StoreApiKey(protectedSettings, provider, KeyFor(provider));
        string protectedJson = JsonSerializer.Serialize(protectedSettings, new JsonSerializerOptions { IncludeFields = true });
        Check(stored && providers.All(provider =>
                ProviderGateway.ApiKeyFor(protectedSettings, provider) == KeyFor(provider))
            && protectedSettings.AiApiKeysProtected.Count == providers.Length
            && !protectedJson.Contains("PLAINTEXT-MARKER", StringComparison.Ordinal)
            && !protectedJson.Contains("test-openai", StringComparison.Ordinal)
            && protectedJson.Contains("AiApiKeysProtected", StringComparison.Ordinal)
            && protectedJson.Contains("AiApiKeyProtected", StringComparison.Ordinal),
            "per-provider keys roundtrip through DPAPI and serialized settings contain no plaintext or legacy NVIDIA regression");
        var legacySettings = new AppSettings
        {
            AiApiKeyProtected = Convert.ToBase64String(NimCoach.Dpapi(
                System.Text.Encoding.UTF8.GetBytes("nvapi-LEGACY-TEST-ONLY"), true)),
        };
        Check(ProviderGateway.ApiKeyFor(legacySettings, "nvidia") == "nvapi-LEGACY-TEST-ONLY",
            "NVIDIA still decrypts the legacy protected-key field");
        ProviderGateway.ClearApiKey(protectedSettings, "nvidia");
        Check(!protectedSettings.AiApiKeysProtected.ContainsKey("nvidia")
            && string.IsNullOrEmpty(protectedSettings.AiApiKeyProtected)
            && ProviderGateway.ApiKeyFor(protectedSettings, "openai") == "test-openai-PLAINTEXT-MARKER",
            "clearing NVIDIA removes both NVIDIA storage locations without disturbing other providers");
        Check(!ProviderGateway.StoreApiKey(protectedSettings, "local", "not-needed")
            && !ProviderGateway.StoreApiKey(protectedSettings, "unknown", "not-valid")
            && !ProviderGateway.StoreApiKey(protectedSettings, "openai", "  ")
            && !ProviderGateway.StoreApiKey(protectedSettings, "nvidia", "not-an-nvidia-key")
            && !ProviderGateway.StoreApiKey(protectedSettings, "openai", "bad\nkey"),
            "local, unknown, empty, malformed NVIDIA and control-character key input cannot create stored credentials");
        bool headers = true;
        foreach (string provider in new[] { "nvidia", "openai", "grok" })
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "https://example.invalid/");
            ProviderGateway.AddRequestHeaders(message, provider, "dummy-key");
            headers &= message.Headers.Authorization?.Scheme == "Bearer" && message.Headers.Authorization.Parameter == "dummy-key";
        }
        using (var message = new HttpRequestMessage(HttpMethod.Post, "https://example.invalid/"))
        {
            ProviderGateway.AddRequestHeaders(message, "anthropic", "dummy-anthropic");
            headers &= message.Headers.GetValues("x-api-key").Single() == "dummy-anthropic"
                && message.Headers.GetValues("anthropic-version").Single() == "2026-10-21";
        }
        using (var message = new HttpRequestMessage(HttpMethod.Post, "https://example.invalid/"))
        {
            ProviderGateway.AddRequestHeaders(message, "gemini", "dummy-gemini");
            headers &= message.Headers.GetValues("x-goog-api-key").Single() == "dummy-gemini"
                && !message.Headers.Contains("Authorization");
        }
        Check(headers, "provider authentication and version headers use dummy keys without network access");
    }
}
