using System.Net;
using System.Text.Json;
using Capture2AI.Services;
using Capture2AI.Services.Providers;
using Capture2AI.Shared.Abstractions;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class ReasoningEffortTests
{
    private sealed class MemorySettingsStore : ISecureSettingsStore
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
    public void CodexModelCatalogParser_parses_dynamic_efforts_and_filters_non_image_models()
    {
        const string json = """
        {
          "data": [
            {
              "model": "gpt-6.1-sol",
              "displayName": "GPT-6.1 Sol",
              "isDefault": true,
              "inputModalities": ["text", "image"],
              "defaultReasoningEffort": "medium",
              "supportedReasoningEfforts": [
                { "reasoningEffort": "low", "description": "Fast responses" },
                { "reasoningEffort": "medium", "description": "Balanced" },
                { "reasoningEffort": "xhigh", "description": "Deep reasoning" }
              ]
            },
            {
              "model": "text-only-model",
              "isDefault": false,
              "inputModalities": ["text"]
            },
            {
              "model": "future-vision-model",
              "isDefault": false,
              "inputModalities": ["image"],
              "supportedReasoningEfforts": ["minimal", "ultra"]
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var models = CodexModelCatalogParser.ParseModelListPage(doc.RootElement);

        Assert.Equal(2, models.Count);
        Assert.Equal("gpt-6.1-sol", models[0].Id);
        Assert.Equal("GPT-6.1 Sol", models[0].DisplayName);
        Assert.True(models[0].IsDefault);
        Assert.Equal("medium", models[0].DefaultReasoningEffort);
        Assert.Equal(["low", "medium", "xhigh"], models[0].Efforts.Select(e => e.Value));
        Assert.Equal("Deep reasoning", models[0].Efforts[2].Description);

        // 文字列形式の将来モデルも自動的に取り込める
        Assert.Equal("future-vision-model", models[1].Id);
        Assert.Equal(["minimal", "ultra"], models[1].Efforts.Select(e => e.Value));
    }

    [Fact]
    public void CodexModelCatalogParser_ResolveEffortForModel_validates_against_advertised_efforts()
    {
        var reasoningModel = new AiModelInfo("m1", SupportedReasoningEfforts: [new("low"), new("high")]);
        var nonReasoningModel = new AiModelInfo("m2", SupportedReasoningEfforts: []);
        var unknownEffortsModel = new AiModelInfo("m3", SupportedReasoningEfforts: null);

        Assert.Equal("high", CodexModelCatalogParser.ResolveEffortForModel(reasoningModel, "HIGH"));
        Assert.Null(CodexModelCatalogParser.ResolveEffortForModel(reasoningModel, "xhigh"));
        Assert.Null(CodexModelCatalogParser.ResolveEffortForModel(nonReasoningModel, "high"));
        Assert.Equal("ultra", CodexModelCatalogParser.ResolveEffortForModel(unknownEffortsModel, "ultra"));
    }

    [Fact]
    public void AntigravityCliProtocol_dynamically_parses_efforts_and_passes_flag()
    {
        const string help = """
          --effort                        Reasoning effort for the current CLI session (low|medium|high|xhigh|ultra)
          --model                         Model for the current CLI session
        """;

        var efforts = AntigravityCliProtocol.ParseEffortsFromHelp(help);
        Assert.Equal(["low", "medium", "high", "xhigh", "ultra"], efforts.Select(e => e.Value));

        var infos = AntigravityCliProtocol.ParseModelInfosOutput(
            "gemini-5-next-high   Gemini 5 Next (High)\n", efforts);
        Assert.Single(infos);
        Assert.Equal("gemini-5-next-high", infos[0].Id);
        Assert.Equal("Gemini 5 Next (High)", infos[0].DisplayName);
        Assert.Contains(infos[0].Efforts, e => e.Value == "ultra");

        var args = AntigravityCliProtocol.BuildRunArguments("prompt", "gemini-5-next-high", null, "ultra");
        Assert.Contains("--effort", args);
        Assert.Contains("ultra", args);

        var argsDefault = AntigravityCliProtocol.BuildRunArguments("prompt", "gemini-5-next-high", null, "");
        Assert.DoesNotContain("--effort", argsDefault);
    }

    [Fact]
    public void ClaudeCodeCliProtocol_dynamically_parses_help_aliases_and_efforts()
    {
        const string help = """
          --effort <level>                      Effort level for the current session
                                                (low, medium, high, xhigh, max)
          --model <model>                       Model for the current session. Use an
                                                alias for the latest model (e.g.
                                                'fable', 'opus', or 'sonnet') or a
                                                model's full name.
          -n, --name <name>                     Session name
        """;

        var efforts = ClaudeCodeCliProtocol.ParseEffortsFromHelp(help);
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], efforts.Select(e => e.Value));

        var aliases = ClaudeCodeCliProtocol.ParseModelAliasesFromHelp(help);
        Assert.Contains("fable", aliases);
        Assert.Contains("opus", aliases);
        Assert.Contains("sonnet", aliases);
        Assert.Contains("haiku", aliases);

        var args = ClaudeCodeCliProtocol.BuildRunArguments("sys", "fable", "xhigh");
        Assert.Contains("--effort", args);
        Assert.Contains("xhigh", args);
    }

    [Fact]
    public async Task LocalLlmOcrBackend_sends_reasoning_effort_and_retries_without_it_when_rejected()
    {
        var settings = new SettingsService(new MemorySettingsStore())
        {
            LocalLlmBaseUrl = "http://localhost:11434/v1",
            LocalLlmModel = "qwen3-vl:8b",
            LocalLlmReasoningEffort = "high",
        };

        var seenPayloads = new List<string>();
        var handler = new FuncHandler(async (req, ct) =>
        {
            var body = await req.Content!.ReadAsStringAsync(ct);
            seenPayloads.Add(body);
            if (seenPayloads.Count == 1)
            {
                return TestHttp.Json(
                    HttpStatusCode.BadRequest,
                    """{"error":{"message":"Unknown field: reasoning_effort"}}""");
            }
            return TestHttp.Ok("""{"choices":[{"message":{"content":"FALLBACK OK"}}]}""");
        });

        var backend = new LocalLlmOcrBackend(new HttpClient(handler), settings);
        var result = await backend.ExtractTextAsync([1, 2, 3], "qwen3-vl:8b");

        Assert.Equal("FALLBACK OK", result);
        Assert.Equal(2, seenPayloads.Count);
        Assert.Contains("\"reasoning_effort\":\"high\"", seenPayloads[0]);
        Assert.DoesNotContain("reasoning_effort", seenPayloads[1]);
    }

    [Fact]
    public void LocalLlmOcrBackend_parses_optional_server_reasoning_efforts()
    {
        const string json = """
        {
          "data": [
            {
              "id": "deepseek-r1-vl",
              "default_reasoning_effort": "medium",
              "supported_reasoning_efforts": ["low", "medium", "high"]
            },
            {
              "id": "llava:13b"
            }
          ]
        }
        """;

        var models = LocalLlmOcrBackend.ParseModelInfosJson(json);
        Assert.Equal(2, models.Count);
        Assert.Equal("medium", models[0].DefaultReasoningEffort);
        Assert.Equal(["low", "medium", "high"], models[0].Efforts.Select(e => e.Value));
        Assert.Equal(StandardReasoningEfforts.OpenAiCompatible.Select(e => e.Value), models[1].Efforts.Select(e => e.Value));
    }

    [Fact]
    public void SettingsService_isolates_reasoning_effort_per_provider()
    {
        var store = new MemorySettingsStore();
        var settings = new SettingsService(store);

        settings.DesktopAiProvider = AiProvider.Codex;
        settings.SetActiveDesktopReasoningEffort("high");

        settings.DesktopAiProvider = AiProvider.Antigravity;
        settings.SetActiveDesktopReasoningEffort("xhigh");

        settings.DesktopAiProvider = AiProvider.ClaudeCode;
        settings.SetActiveDesktopReasoningEffort("low");

        settings.DesktopAiProvider = AiProvider.LocalLlm;
        settings.SetActiveDesktopReasoningEffort("medium");

        var reloaded = new SettingsService(store);
        reloaded.DesktopAiProvider = AiProvider.Codex;
        Assert.Equal("high", reloaded.GetActiveDesktopReasoningEffort());

        reloaded.DesktopAiProvider = AiProvider.Antigravity;
        Assert.Equal("xhigh", reloaded.GetActiveDesktopReasoningEffort());

        reloaded.DesktopAiProvider = AiProvider.ClaudeCode;
        Assert.Equal("low", reloaded.GetActiveDesktopReasoningEffort());

        reloaded.DesktopAiProvider = AiProvider.LocalLlm;
        Assert.Equal("medium", reloaded.GetActiveDesktopReasoningEffort());
    }
}
