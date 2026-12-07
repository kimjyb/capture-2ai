using System.Net;
using System.Text.Json;
using Capture2AI.Services;
using Capture2AI.Services.Providers;
using Capture2AI.Shared.Abstractions;
using Xunit;

namespace Capture2AI.Shared.Tests;

public sealed class ApiKeyProvidersTests
{
    private sealed class InMemorySecureStore : ISecureSettingsStore
    {
        private readonly Dictionary<string, string> _plain = [];
        private readonly Dictionary<string, string> _secrets = [];

        public bool UsingPlaintextFallback => false;
        public Task<string?> GetAsync(string key) => Task.FromResult(_secrets.TryGetValue(key, out var v) ? v : null);
        public Task SetAsync(string key, string value) { _secrets[key] = value; return Task.CompletedTask; }
        public void Remove(string key) => _secrets.Remove(key);
        public string GetString(string key, string defaultValue) => _plain.TryGetValue(key, out var v) ? v : defaultValue;
        public void SetString(string key, string value) => _plain[key] = value;
        public bool GetBool(string key, bool defaultValue) => _plain.TryGetValue(key, out var v) ? bool.Parse(v) : defaultValue;
        public void SetBool(string key, bool value) => _plain[key] = value.ToString();
        public int GetInt(string key, int defaultValue) => _plain.TryGetValue(key, out var v) ? int.Parse(v) : defaultValue;
        public void SetInt(string key, int value) => _plain[key] = value.ToString();
        public void RemovePlain(string key) => _plain.Remove(key);
    }

    [Theory]
    [InlineData("openai_api", AiProvider.OpenAiApi, true)]
    [InlineData("openai", AiProvider.OpenAiApi, true)]
    [InlineData("anthropic_api", AiProvider.AnthropicApi, true)]
    [InlineData("claude_api", AiProvider.AnthropicApi, true)]
    [InlineData("gemini_api", AiProvider.GeminiApi, true)]
    [InlineData("gemini", AiProvider.GeminiApi, true)]
    [InlineData("codex", AiProvider.Codex, false)]
    [InlineData("local_llm", AiProvider.LocalLlm, false)]
    public void AiProviders_Parse_and_IsApiKeyProvider_work(string raw, AiProvider expected, bool isApiKey)
    {
        var parsed = AiProviders.Parse(raw);
        Assert.Equal(expected, parsed);
        Assert.Equal(isApiKey, parsed.IsApiKeyProvider());
        Assert.Equal(parsed, AiProviders.Parse(parsed.ToStorageValue()));
    }

    [Fact]
    public async Task SettingsService_isolates_api_keys_urls_models_and_efforts_per_cloud_provider()
    {
        var store = new InMemorySecureStore();
        var s = new SettingsService(store);

        await s.SetOpenAiApiKeyAsync("  sk-openai-123  ");
        s.OpenAiApiBaseUrl = "https://openrouter.ai/api/v1";
        s.DesktopAiProvider = AiProvider.OpenAiApi;
        s.SetActiveDesktopModel("openai/gpt-4o");
        s.SetActiveDesktopReasoningEffort("high");

        await s.SetAnthropicApiKeyAsync("sk-ant-456");
        s.DesktopAiProvider = AiProvider.AnthropicApi;
        s.SetActiveDesktopModel("claude-sonnet-4-6");
        s.SetActiveDesktopReasoningEffort("medium");

        await s.SetGeminiApiKeyAsync("AIza-789");
        s.DesktopAiProvider = AiProvider.GeminiApi;
        s.SetActiveDesktopModel("gemini-2.5-pro");
        s.SetActiveDesktopReasoningEffort("low");

        var reloaded = new SettingsService(store);
        Assert.Equal("sk-openai-123", await reloaded.GetOpenAiApiKeyAsync());
        Assert.Equal("https://openrouter.ai/api/v1", reloaded.OpenAiApiBaseUrl);
        Assert.Equal("sk-ant-456", await reloaded.GetAnthropicApiKeyAsync());
        Assert.Equal(SettingsService.DefaultAnthropicApiBaseUrl, reloaded.AnthropicApiBaseUrl);
        Assert.Equal("AIza-789", await reloaded.GetGeminiApiKeyAsync());
        Assert.Equal(SettingsService.DefaultGeminiApiBaseUrl, reloaded.GeminiApiBaseUrl);

        reloaded.DesktopAiProvider = AiProvider.OpenAiApi;
        Assert.Equal("openai/gpt-4o", reloaded.GetActiveDesktopModel());
        Assert.Equal("high", reloaded.GetActiveDesktopReasoningEffort());

        reloaded.DesktopAiProvider = AiProvider.AnthropicApi;
        Assert.Equal("claude-sonnet-4-6", reloaded.GetActiveDesktopModel());
        Assert.Equal("medium", reloaded.GetActiveDesktopReasoningEffort());

        reloaded.DesktopAiProvider = AiProvider.GeminiApi;
        Assert.Equal("gemini-2.5-pro", reloaded.GetActiveDesktopModel());
        Assert.Equal("low", reloaded.GetActiveDesktopReasoningEffort());

        // 空文字保存でキーが削除されること
        await reloaded.SetOpenAiApiKeyAsync("   ");
        Assert.Equal("", await reloaded.GetOpenAiApiKeyAsync());
    }

    [Fact]
    public async Task OpenAiApi_requires_key_sends_bearer_vision_request_and_retries_without_unsupported_params()
    {
        var settings = new SettingsService(new InMemorySecureStore());
        var attempts = new List<string>();
        string? seenAuth = null;

        var handler = new FuncHandler(async (req, ct) =>
        {
            seenAuth = req.Headers.Authorization?.ToString();
            var body = req.Content is null ? "" : await req.Content.ReadAsStringAsync(ct);
            attempts.Add(body);

            if (attempts.Count == 1)
                return TestHttp.Json(HttpStatusCode.BadRequest, """{"error":{"message":"Unsupported parameter: reasoning_effort"}}""");

            return TestHttp.Ok("""{"choices":[{"message":{"content":"Hello OCR"}}]}""");
        });

        var backend = new OpenAiApiOcrBackend(new HttpClient(handler), settings);

        // API キー未設定時は OcrUnavailableException
        await Assert.ThrowsAsync<OcrUnavailableException>(() => backend.ExtractTextAsync([1, 2, 3], "gpt-4o-mini"));

        await settings.SetOpenAiApiKeyAsync("sk-test-openai");
        settings.OpenAiApiReasoningEffort = "high";

        var text = await backend.ExtractTextAsync([1, 2, 3], "gpt-4o-mini");

        Assert.Equal("Hello OCR", text);
        Assert.Equal("Bearer sk-test-openai", seenAuth);
        Assert.Equal(2, attempts.Count);
        Assert.Contains("reasoning_effort", attempts[0]);
        Assert.DoesNotContain("reasoning_effort", attempts[1]);
        Assert.Contains("data:image/png;base64,", attempts[1]);
    }

    [Fact]
    public async Task OpenAiApi_ListModelInfos_filters_non_chat_models_on_official_endpoint()
    {
        var settings = new SettingsService(new InMemorySecureStore());
        await settings.SetOpenAiApiKeyAsync("sk-test");

        var handler = new FuncHandler((_, _) => Task.FromResult(TestHttp.Ok("""
        {
          "data": [
            { "id": "text-embedding-3-small" },
            { "id": "whisper-1" },
            { "id": "gpt-4o-mini" },
            { "id": "gpt-4.1" },
            { "id": "o4-mini" }
          ]
        }
        """)));

        var backend = new OpenAiApiOcrBackend(new HttpClient(handler), settings);
        var models = await backend.ListModelsAsync();

        Assert.Contains("gpt-4o-mini", models);
        Assert.Contains("gpt-4.1", models);
        Assert.Contains("o4-mini", models);
        Assert.DoesNotContain("text-embedding-3-small", models);
        Assert.DoesNotContain("whisper-1", models);
    }

    [Fact]
    public async Task AnthropicApi_sends_headers_base64_image_and_parses_response_and_models()
    {
        var settings = new SettingsService(new InMemorySecureStore());
        await settings.SetAnthropicApiKeyAsync("sk-ant-test");

        string? seenKey = null;
        string? seenVersion = null;
        string? seenBody = null;

        var handler = new FuncHandler(async (req, ct) =>
        {
            seenKey = req.Headers.GetValues("x-api-key").FirstOrDefault();
            seenVersion = req.Headers.GetValues("anthropic-version").FirstOrDefault();

            if (req.Method == HttpMethod.Get)
            {
                return TestHttp.Ok("""
                {
                  "data": [
                    { "id": "claude-sonnet-4-6", "display_name": "Claude Sonnet 4.6" },
                    { "id": "claude-haiku-4-5", "display_name": "Claude Haiku 4.5" }
                  ]
                }
                """);
            }

            seenBody = await req.Content!.ReadAsStringAsync(ct);
            return TestHttp.Ok("""
            {
              "content": [
                { "type": "thinking", "thinking": "internal" },
                { "type": "text", "text": "Claude OCR Result" }
              ]
            }
            """);
        });

        var backend = new AnthropicApiOcrBackend(new HttpClient(handler), settings);

        var models = await backend.ListModelInfosAsync();
        Assert.Equal(2, models.Count);
        Assert.Equal("claude-sonnet-4-6", models[0].Id);

        var text = await backend.ExtractTextAsync([10, 20, 30], "claude-sonnet-4-6");
        Assert.Equal("Claude OCR Result", text);
        Assert.Equal("sk-ant-test", seenKey);
        Assert.Equal(AnthropicApiOcrBackend.AnthropicVersion, seenVersion);
        Assert.Contains("\"media_type\":\"image/png\"", seenBody);
    }

    [Fact]
    public async Task GeminiApi_uses_header_not_query_param_skips_thought_parts_and_filters_models()
    {
        var settings = new SettingsService(new InMemorySecureStore());
        await settings.SetGeminiApiKeyAsync("AIza-secret-key");

        string? seenKeyHeader = null;
        string? seenUri = null;
        string? seenBody = null;

        var handler = new FuncHandler(async (req, ct) =>
        {
            seenKeyHeader = req.Headers.GetValues("x-goog-api-key").FirstOrDefault();
            seenUri = req.RequestUri!.ToString();

            if (req.Method == HttpMethod.Get)
            {
                return TestHttp.Ok("""
                {
                  "models": [
                    { "name": "models/embedding-001", "supportedGenerationMethods": ["embedContent"] },
                    { "name": "models/gemini-2.5-flash", "displayName": "Gemini 2.5 Flash", "supportedGenerationMethods": ["generateContent"] },
                    { "name": "models/gemini-2.5-pro", "displayName": "Gemini 2.5 Pro", "supportedGenerationMethods": ["generateContent"] }
                  ]
                }
                """);
            }

            seenBody = await req.Content!.ReadAsStringAsync(ct);
            return TestHttp.Ok("""
            {
              "candidates": [
                {
                  "content": {
                    "parts": [
                      { "text": "hidden reasoning", "thought": true },
                      { "text": "Gemini OCR Result" }
                    ]
                  }
                }
              ]
            }
            """);
        });

        var backend = new GeminiApiOcrBackend(new HttpClient(handler), settings);

        var models = await backend.ListModelsAsync();
        Assert.Equal(["gemini-2.5-flash", "gemini-2.5-pro"], models);
        Assert.DoesNotContain("AIza-secret-key", seenUri); // キーが URL クエリに漏れていないこと

        var text = await backend.ExtractTextAsync([1, 2, 3], "gemini-2.5-flash");
        Assert.Equal("Gemini OCR Result", text);
        Assert.Equal("AIza-secret-key", seenKeyHeader);
        Assert.DoesNotContain("AIza-secret-key", seenUri);
        Assert.EndsWith("/models/gemini-2.5-flash:generateContent", seenUri);
        Assert.Contains("\"inline_data\"", seenBody);
        Assert.Contains("\"mime_type\":\"image/png\"", seenBody);
    }

    [Fact]
    public async Task RoutingOcrBackend_routes_to_all_api_key_providers()
    {
        var settings = new SettingsService(new InMemorySecureStore());
        var openai = new FakeOcrBackend { ExtractedText = "OPENAI" };
        var anthropic = new FakeOcrBackend { ExtractedText = "ANTHROPIC" };
        var gemini = new FakeOcrBackend { ExtractedText = "GEMINI" };

        var router = new RoutingOcrBackend(settings, new Dictionary<AiProvider, IOcrBackend>
        {
            [AiProvider.OpenAiApi] = openai,
            [AiProvider.AnthropicApi] = anthropic,
            [AiProvider.GeminiApi] = gemini,
        });

        settings.DesktopAiProvider = AiProvider.OpenAiApi;
        Assert.Equal("OPENAI", await router.ExtractTextAsync([1], "m"));

        settings.DesktopAiProvider = AiProvider.AnthropicApi;
        Assert.Equal("ANTHROPIC", await router.ExtractTextAsync([1], "m"));

        settings.DesktopAiProvider = AiProvider.GeminiApi;
        Assert.Equal("GEMINI", await router.ExtractTextAsync([1], "m"));
    }
}
