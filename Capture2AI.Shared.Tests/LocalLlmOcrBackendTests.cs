using System.Net;
using System.Text.Json;
using Capture2AI.Services;
using Capture2AI.Services.Providers;
using Capture2AI.Shared.Abstractions;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class LocalLlmOcrBackendTests
{
    private sealed class SecretStore : ISecureSettingsStore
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

    [Fact]
    public async Task ExtractTextAsync_sends_openai_vision_payload_and_bearer_token()
    {
        var settings = new SettingsService(new SecretStore())
        {
            LocalLlmBaseUrl = "http://localhost:11434/v1",
            LocalLlmModel = "qwen2.5vl:7b",
        };
        await settings.SetLocalLlmApiKeyAsync("local-token-123");

        string? capturedBody = null;
        string? capturedAuth = null;
        string? capturedUrl = null;

        var handler = new FuncHandler(async (req, ct) =>
        {
            capturedUrl = req.RequestUri!.ToString();
            capturedAuth = req.Headers.Authorization?.ToString();
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return TestHttp.Ok("""{"choices":[{"message":{"role":"assistant","content":"認識テキスト"}}]}""");
        });

        var backend = new LocalLlmOcrBackend(new HttpClient(handler), settings);
        var result = await backend.ExtractTextAsync([0x89, 0x50, 0x4E, 0x47], "qwen2.5vl:7b", "数字は半角");

        Assert.Equal("認識テキスト", result);
        Assert.Equal("http://localhost:11434/v1/chat/completions", capturedUrl);
        Assert.Equal("Bearer local-token-123", capturedAuth);

        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("qwen2.5vl:7b", doc.RootElement.GetProperty("model").GetString());
        var userContent = doc.RootElement.GetProperty("messages")[1].GetProperty("content");
        Assert.Contains("数字は半角", userContent[0].GetProperty("text").GetString());
        Assert.StartsWith("data:image/png;base64,", userContent[1].GetProperty("image_url").GetProperty("url").GetString());
    }

    [Fact]
    public async Task ListModelsAsync_falls_back_to_v1_models_for_bare_host_url()
    {
        var settings = new SettingsService(new SecretStore())
        {
            LocalLlmBaseUrl = "http://localhost:11434",
        };

        var handler = new FuncHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/models")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            if (req.RequestUri!.AbsolutePath == "/v1/models")
                return Task.FromResult(TestHttp.Ok("""{"data":[{"id":"gemma3:12b"},{"id":"qwen2.5vl:7b"}]}"""));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        });

        var backend = new LocalLlmOcrBackend(new HttpClient(handler), settings);
        var models = await backend.ListModelsAsync();

        Assert.Equal(["gemma3:12b", "qwen2.5vl:7b"], models);
        Assert.Equal(["/models", "/v1/models"], handler.Paths);
    }

    [Fact]
    public void ParseModelsJson_supports_ollama_tags_format()
    {
        var models = LocalLlmOcrBackend.ParseModelsJson("""{"models":[{"name":"llava:13b"},{"name":"gemma3:4b"}]}""");
        Assert.Equal(["llava:13b", "gemma3:4b"], models);
    }

    [Fact]
    public void ParseChatCompletionContent_supports_array_content_parts()
    {
        var content = LocalLlmOcrBackend.ParseChatCompletionContent(
            """{"choices":[{"message":{"content":[{"type":"text","text":"Hello "},{"type":"text","text":"World"}]}}]}""");
        Assert.Equal("Hello World", content);
    }

    [Fact]
    public async Task ExtractTextAsync_resolves_first_model_when_model_is_blank()
    {
        var settings = new SettingsService(new SecretStore())
        {
            LocalLlmBaseUrl = "http://localhost:1234/v1",
        };

        string? usedModel = null;
        var handler = new FuncHandler(async (req, ct) =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/models")
                return TestHttp.Ok("""{"data":[{"id":"auto-picked-vl"}]}""");

            var body = await req.Content!.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            usedModel = doc.RootElement.GetProperty("model").GetString();
            return TestHttp.Ok("""{"choices":[{"message":{"content":"OK"}}]}""");
        });

        var backend = new LocalLlmOcrBackend(new HttpClient(handler), settings);
        var text = await backend.ExtractTextAsync([1, 2, 3], "");

        Assert.Equal("OK", text);
        Assert.Equal("auto-picked-vl", usedModel);
    }

    [Fact]
    public async Task Connection_failure_throws_OcrUnavailableException()
    {
        var settings = new SettingsService(new SecretStore())
        {
            LocalLlmBaseUrl = "http://localhost:11434/v1",
        };
        var handler = new FuncHandler((_, _) => throw new HttpRequestException("Connection refused"));
        var backend = new LocalLlmOcrBackend(new HttpClient(handler), settings);

        await Assert.ThrowsAsync<OcrUnavailableException>(() => backend.ListModelsAsync());
    }

    [Fact]
    public void Invalid_url_throws_OcrUnavailableException()
    {
        Assert.Throws<OcrUnavailableException>(() => LocalLlmOcrBackend.ParseBaseUrl("not-a-url"));
        Assert.Throws<OcrUnavailableException>(() => LocalLlmOcrBackend.ParseBaseUrl("ftp://localhost:11434"));
    }
}
