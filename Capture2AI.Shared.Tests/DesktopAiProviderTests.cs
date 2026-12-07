using Capture2AI.Services;
using Capture2AI.Services.Providers;
using Capture2AI.Shared.Abstractions;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class DesktopAiProviderTests
{
    private sealed class InMemorySecureSettingsStore : ISecureSettingsStore
    {
        private readonly Dictionary<string, string> _plain = [];
        private readonly Dictionary<string, string> _secrets = [];

        public bool UsingPlaintextFallback => false;

        public Task<string?> GetAsync(string key)
            => Task.FromResult(_secrets.TryGetValue(key, out var v) ? v : null);

        public Task SetAsync(string key, string value)
        {
            _secrets[key] = value;
            return Task.CompletedTask;
        }

        public void Remove(string key) => _secrets.Remove(key);

        public string GetString(string key, string defaultValue)
            => _plain.TryGetValue(key, out var v) ? v : defaultValue;

        public void SetString(string key, string value) => _plain[key] = value;
        public bool GetBool(string key, bool defaultValue) => _plain.TryGetValue(key, out var v) ? bool.Parse(v) : defaultValue;
        public void SetBool(string key, bool value) => _plain[key] = value.ToString();
        public int GetInt(string key, int defaultValue) => _plain.TryGetValue(key, out var v) ? int.Parse(v) : defaultValue;
        public void SetInt(string key, int value) => _plain[key] = value.ToString();
        public void RemovePlain(string key) => _plain.Remove(key);
    }

    [Theory]
    [InlineData(null, AiProvider.Codex)]
    [InlineData("", AiProvider.Codex)]
    [InlineData("codex", AiProvider.Codex)]
    [InlineData("antigravity", AiProvider.Antigravity)]
    [InlineData("agy", AiProvider.Antigravity)]
    [InlineData("claude_code", AiProvider.ClaudeCode)]
    [InlineData("claude", AiProvider.ClaudeCode)]
    [InlineData("local_llm", AiProvider.LocalLlm)]
    [InlineData("ollama", AiProvider.LocalLlm)]
    [InlineData("unknown", AiProvider.Codex)]
    public void AiProviders_Parse_maps_expected_values(string? raw, AiProvider expected)
    {
        Assert.Equal(expected, AiProviders.Parse(raw));
    }

    [Fact]
    public void SettingsService_isolates_models_per_provider()
    {
        var store = new InMemorySecureSettingsStore();
        var settings = new SettingsService(store);

        Assert.Equal(AiProvider.Codex, settings.DesktopAiProvider);

        settings.SetActiveDesktopModel("codex-m1");

        settings.DesktopAiProvider = AiProvider.Antigravity;
        Assert.Equal("", settings.GetActiveDesktopModel());
        settings.SetActiveDesktopModel("gemini-4-neon-high");

        settings.DesktopAiProvider = AiProvider.ClaudeCode;
        settings.SetActiveDesktopModel("sonnet");

        settings.DesktopAiProvider = AiProvider.LocalLlm;
        settings.SetActiveDesktopModel("qwen2.5vl:7b");

        // Reload and verify each provider keeps its own model
        var reloaded = new SettingsService(store);
        Assert.Equal(AiProvider.LocalLlm, reloaded.DesktopAiProvider);
        Assert.Equal("qwen2.5vl:7b", reloaded.GetActiveDesktopModel());

        reloaded.DesktopAiProvider = AiProvider.Codex;
        Assert.Equal("codex-m1", reloaded.GetActiveDesktopModel());

        reloaded.DesktopAiProvider = AiProvider.Antigravity;
        Assert.Equal("gemini-4-neon-high", reloaded.GetActiveDesktopModel());

        reloaded.DesktopAiProvider = AiProvider.ClaudeCode;
        Assert.Equal("sonnet", reloaded.GetActiveDesktopModel());
    }

    [Fact]
    public async Task SettingsService_persists_and_clears_LocalLlm_url_and_secret_api_key()
    {
        var store = new InMemorySecureSettingsStore();
        var settings = new SettingsService(store);

        Assert.Equal(SettingsService.DefaultLocalLlmBaseUrl, settings.LocalLlmBaseUrl);
        Assert.Equal("", await settings.GetLocalLlmApiKeyAsync());

        settings.LocalLlmBaseUrl = "  http://localhost:1234/v1  ";
        await settings.SetLocalLlmApiKeyAsync("  sk-local-secret  ");

        Assert.Equal("http://localhost:1234/v1", settings.LocalLlmBaseUrl);
        Assert.Equal("sk-local-secret", await settings.GetLocalLlmApiKeyAsync());

        // Blank resets URL to default and removes secret key
        settings.LocalLlmBaseUrl = "   ";
        await settings.SetLocalLlmApiKeyAsync("   ");

        Assert.Equal(SettingsService.DefaultLocalLlmBaseUrl, settings.LocalLlmBaseUrl);
        Assert.Equal("", await settings.GetLocalLlmApiKeyAsync());
    }

    [Fact]
    public async Task RoutingOcrBackend_switches_provider_dynamically()
    {
        var settings = new SettingsService(new InMemorySecureSettingsStore());
        var codex = new FakeOcrBackend { ExtractedText = "CODEX" };
        var agy = new FakeOcrBackend { ExtractedText = "AGY" };
        var claude = new FakeOcrBackend { ExtractedText = "CLAUDE" };
        var local = new FakeOcrBackend { ExtractedText = "LOCAL" };

        var router = new RoutingOcrBackend(settings, new Dictionary<AiProvider, IOcrBackend>
        {
            [AiProvider.Codex] = codex,
            [AiProvider.Antigravity] = agy,
            [AiProvider.ClaudeCode] = claude,
            [AiProvider.LocalLlm] = local,
        });

        Assert.Equal("CODEX", await router.ExtractTextAsync([1, 2], "m1"));

        settings.DesktopAiProvider = AiProvider.Antigravity;
        Assert.Equal("AGY", await router.ExtractTextAsync([1, 2], "m2"));

        settings.DesktopAiProvider = AiProvider.ClaudeCode;
        Assert.Equal("CLAUDE", await router.ExtractTextAsync([1, 2], "m3"));
        await router.AnalyzeImageAsync([1, 2], "m3");

        settings.DesktopAiProvider = AiProvider.LocalLlm;
        Assert.Equal("LOCAL", await router.ExtractTextAsync([1, 2], "m4"));
        await router.TranslateAsync("hello", "ja");
        await router.ListModelsAsync();

        Assert.Equal(1, codex.ExtractCalls);
        Assert.Equal(1, agy.ExtractCalls);
        Assert.Equal(1, claude.ExtractCalls);
        Assert.Equal(1, claude.AnalyzeCalls);
        Assert.Equal(1, local.ExtractCalls);
        Assert.Equal(1, local.TranslateCalls);
    }
}
