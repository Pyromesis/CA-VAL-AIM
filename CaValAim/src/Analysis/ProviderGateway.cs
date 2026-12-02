using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CaValAim.Core;

namespace CaValAim.Analysis;

internal sealed record ProviderGatewayRequest(string Endpoint, string Body);

/// <summary>Converts the existing coach requests for each supported provider without changing their validated JSON schema.</summary>
public static class ProviderGateway
{
    public const string LocalEndpoint = "http://127.0.0.1:8765/v1/chat/completions";
    public static readonly string[] ProviderIds = { "nvidia", "openai", "grok", "anthropic", "gemini", "local" };
    static readonly JsonSerializerOptions Json = new();
    static readonly JsonSerializerOptions SnapshotJson = new() { IncludeFields = true };

    internal static AppSettings Snapshot(AppSettings settings) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, SnapshotJson), SnapshotJson) ?? new AppSettings();

    static string Normalize(string? provider) => string.IsNullOrWhiteSpace(provider)
        ? "nvidia" : provider.Trim().ToLowerInvariant();

    static string Label(string provider) => provider switch
    {
        "nvidia" => "NVIDIA",
        "openai" => "OpenAI",
        "grok" => "Grok",
        "anthropic" => "Anthropic",
        "gemini" => "Gemini",
        "local" => "Local",
        _ => "AI",
    };

    public static string ProviderFor(AppSettings settings) => Normalize(settings.AiProvider);

    public static string DefaultModel(string provider) => Normalize(provider) switch
    {
        "nvidia" => NimCoach.Model,
        "openai" => "gpt-6-luna",
        "grok" => "grok-4.3",
        "anthropic" => "claude-haiku-5-5",
        "gemini" => "gemini-3.8-flash",
        "local" => "local",
        _ => "",
    };

    public static string ModelFor(AppSettings settings, string provider) =>
        DefaultModel(provider).Length == 0 ? "" : string.IsNullOrWhiteSpace(settings.AiModelOverride) ? DefaultModel(provider) : settings.AiModelOverride.Trim();

    static string? EnvironmentVariable(string provider) => provider switch
    {
        "nvidia" => "NVIDIA_API_KEY",
        "openai" => "OPENAI_API_KEY",
        "grok" => "XAI_API_KEY",
        "anthropic" => "ANTHROPIC_API_KEY",
        "gemini" => "GEMINI_API_KEY",
        _ => null,
    };

    public static bool StoreApiKey(AppSettings settings, string provider, string key)
    {
        provider = Normalize(provider);
        key = key.Trim();
        if (key.Length == 0 || key.Length > 512 || key.Any(char.IsControl) || provider == "local" || DefaultModel(provider).Length == 0
            || provider == "nvidia" && !key.StartsWith("nvapi-", StringComparison.Ordinal)) return false;
        string protectedKey = Convert.ToBase64String(NimCoach.Dpapi(Encoding.UTF8.GetBytes(key), true));
        settings.AiApiKeysProtected ??= new Dictionary<string, string>();
        settings.AiApiKeysProtected[provider] = protectedKey;
        if (provider == "nvidia") settings.AiApiKeyProtected = protectedKey;
        return true;
    }

    public static string? ApiKeyFor(AppSettings settings, string provider)
    {
        provider = Normalize(provider);
        if (provider == "local" || DefaultModel(provider).Length == 0) return null;
        string? protectedKey = null;
        bool stored = settings.AiApiKeysProtected != null
            && settings.AiApiKeysProtected.TryGetValue(provider, out protectedKey);
        if (!stored && provider == "nvidia")
        {
            protectedKey = settings.AiApiKeyProtected;
            stored = !string.IsNullOrWhiteSpace(protectedKey);
        }
        if (stored && !string.IsNullOrWhiteSpace(protectedKey)
            && !string.Equals(protectedKey, "disabled", StringComparison.Ordinal))
        {
            try { return Encoding.UTF8.GetString(NimCoach.Dpapi(Convert.FromBase64String(protectedKey), false)); }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }
        string? variable = EnvironmentVariable(provider);
        return variable == null ? null : Environment.GetEnvironmentVariable(variable);
    }

    public static void ClearApiKey(AppSettings settings, string provider)
    {
        provider = Normalize(provider);
        settings.AiApiKeysProtected?.Remove(provider);
        if (provider == "nvidia") settings.AiApiKeyProtected = null;
    }

    static (string System, string User) Messages(JsonObject root)
    {
        string system = "", user = "";
        foreach (var message in root["messages"]?.AsArray() ?? throw new InvalidOperationException())
        {
            if (message?["role"]?.GetValue<string>() == "system") system = message["content"]?.GetValue<string>() ?? "";
            if (message?["role"]?.GetValue<string>() == "user") user = message["content"]?.GetValue<string>() ?? "";
        }
        if (system.Length == 0 || user.Length == 0) throw new InvalidOperationException();
        return (system, user);
    }

    static JsonNode Schema(JsonObject root) => root["response_format"]?["json_schema"]?["schema"]?.DeepClone()
        ?? throw new InvalidOperationException();

    static string SchemaName(JsonObject root) => root["response_format"]?["json_schema"]?["name"]?.GetValue<string>()
        ?? throw new InvalidOperationException();

    static void SanitizeGeminiSchema(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            obj.Remove("additionalProperties");
            if (obj["type"] is JsonValue type && type.TryGetValue<string>(out string? name))
                obj["type"] = name.ToUpperInvariant();
            foreach (var pair in obj.ToList()) SanitizeGeminiSchema(pair.Value);
        }
        else if (node is JsonArray array)
            foreach (var item in array) SanitizeGeminiSchema(item);
    }

    static ProviderGatewayRequest OpenAiCompatible(string provider, string model, JsonObject root)
    {
        root["model"] = model;
        root["stream"] = false;
        if (provider != "nvidia") root.Remove("chat_template_kwargs");
        if (provider == "openai")
        {
            var maxTokens = root["max_tokens"]?.DeepClone();
            root.Remove("max_tokens");
            if (maxTokens != null) root["max_completion_tokens"] = maxTokens;
            root.Remove("temperature");
            root.Remove("top_p");
            root["reasoning_effort"] = "none";
        }
        string endpoint = provider switch
        {
            "nvidia" => NimCoach.Endpoint,
            "openai" => "https://api.openai.com/v1/chat/completions",
            "grok" => "https://api.x.ai/v1/chat/completions",
            "local" => LocalEndpoint,
            _ => throw new InvalidOperationException(),
        };
        return new ProviderGatewayRequest(endpoint, root.ToJsonString(Json));
    }

    static ProviderGatewayRequest Gemini(string model, JsonObject root)
    {
        var (system, user) = Messages(root);
        var schema = Schema(root);
        SanitizeGeminiSchema(schema);
        var body = new JsonObject
        {
            ["system_instruction"] = new JsonObject
            {
                ["parts"] = new JsonArray(new JsonObject { ["text"] = system }),
            },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = user }),
            }),
            ["generationConfig"] = new JsonObject
            {
                ["temperature"] = root["temperature"]?.DeepClone(),
                ["topP"] = root["top_p"]?.DeepClone(),
                ["maxOutputTokens"] = root["max_tokens"]?.DeepClone(),
                ["seed"] = root["seed"]?.DeepClone(),
                ["responseMimeType"] = "application/json",
                ["responseSchema"] = schema,
            },
        };
        string endpoint = "https://generativelanguage.googleapis.com/v1beta/models/"
            + Uri.EscapeDataString(model) + ":generateContent";
        return new ProviderGatewayRequest(endpoint, body.ToJsonString(Json));
    }

    static ProviderGatewayRequest Anthropic(string model, JsonObject root)
    {
        var (system, user) = Messages(root);
        string name = SchemaName(root);
        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = root["max_tokens"]?.DeepClone(),
            ["temperature"] = root["temperature"]?.DeepClone(),
            ["top_p"] = root["top_p"]?.DeepClone(),
            ["system"] = system,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user }),
            ["tools"] = new JsonArray(new JsonObject
            {
                ["name"] = name,
                ["strict"] = true,
                ["input_schema"] = Schema(root),
            }),
            ["tool_choice"] = new JsonObject { ["type"] = "tool", ["name"] = name },
        };
        return new ProviderGatewayRequest("https://api.anthropic.com/v1/messages", body.ToJsonString(Json));
    }

    internal static ProviderGatewayRequest BuildRequest(string provider, string model, object request)
    {
        provider = Normalize(provider);
        model = model.Trim();
        if (model.Length == 0 || DefaultModel(provider).Length == 0) throw new InvalidOperationException();
        var root = JsonNode.Parse(JsonSerializer.Serialize(request, Json))?.AsObject()
            ?? throw new InvalidOperationException();
        return provider switch
        {
            "nvidia" or "openai" or "grok" or "local" => OpenAiCompatible(provider, model, root),
            "gemini" => Gemini(model, root),
            "anthropic" => Anthropic(model, root),
            _ => throw new InvalidOperationException(),
        };
    }

    static string OpenAiContent(JsonElement root) => root.GetProperty("choices")[0]
        .GetProperty("message").GetProperty("content").GetString() ?? "";

    static string GeminiContent(JsonElement root)
    {
        var text = new StringBuilder();
        foreach (var part in root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts").EnumerateArray())
        {
            if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True) continue;
            if (part.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
                text.Append(value.GetString());
        }
        return text.ToString();
    }

    static string AnthropicContent(JsonElement root)
    {
        foreach (var block in root.GetProperty("content").EnumerateArray())
            if (block.TryGetProperty("type", out var type) && type.GetString() == "tool_use"
                && block.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object)
                return input.GetRawText();
        return "";
    }

    internal static string ExtractContent(string provider, string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        string content = Normalize(provider) switch
        {
            "nvidia" or "openai" or "grok" or "local" => OpenAiContent(doc.RootElement),
            "gemini" => GeminiContent(doc.RootElement),
            "anthropic" => AnthropicContent(doc.RootElement),
            _ => "",
        };
        if (string.IsNullOrWhiteSpace(content)) throw new InvalidOperationException();
        return content;
    }

    internal static void AddRequestHeaders(HttpRequestMessage message, string provider, string? key)
    {
        message.Headers.UserAgent.Add(new ProductInfoHeaderValue("CA-VAL-AIM", AppInfo.Version));
        switch (Normalize(provider))
        {
            case "nvidia":
            case "openai":
            case "grok":
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                break;
            case "anthropic":
                message.Headers.TryAddWithoutValidation("x-api-key", key);
                message.Headers.TryAddWithoutValidation("anthropic-version", "2026-10-21");
                break;
            case "gemini":
                message.Headers.TryAddWithoutValidation("x-goog-api-key", key);
                break;
        }
    }

    public static async Task<NimCoachFetch> FetchAsync(AppSettings settings, object request, int timeoutSeconds = 12)
    {
        string provider = ProviderFor(settings);
        string label = Label(provider);
        string model = ModelFor(settings, provider);
        if (model.Length == 0) return new NimCoachFetch("", $"Unknown AI provider: {provider}", 0);
        string? key = ApiKeyFor(settings, provider);
        if (provider != "local" && string.IsNullOrWhiteSpace(key))
            return new NimCoachFetch("", $"{label} API key is not configured", 0);
        var watch = Stopwatch.StartNew();
        try
        {
            var built = BuildRequest(provider, model, request);
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, provider == "local" ? 300 : 30)) };
            using var message = new HttpRequestMessage(HttpMethod.Post, built.Endpoint);
            AddRequestHeaders(message, provider, key);
            using var content = new StringContent(built.Body, Encoding.UTF8, "application/json");
            message.Content = content;
            using var response = await client.SendAsync(message).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new NimCoachFetch("", $"{label} API HTTP {(int)response.StatusCode}", watch.Elapsed.TotalSeconds);
            string raw = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            return new NimCoachFetch(ExtractContent(provider, raw), "", watch.Elapsed.TotalSeconds);
        }
        catch (Exception ex)
        {
            return new NimCoachFetch("", $"{label} API: {ex.GetType().Name}", watch.Elapsed.TotalSeconds);
        }
    }
}
