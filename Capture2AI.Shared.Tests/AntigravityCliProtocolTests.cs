using Capture2AI.Services;
using Capture2AI.Services.Providers;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class AntigravityCliProtocolTests
{
    [Fact]
    public void BuildRunArguments_includes_model_image_dir_and_sandboxed_plan_mode_without_skip_permissions()
    {
        var args = AntigravityCliProtocol.BuildRunArguments("extract", "gemini-4-neon-high", "/tmp/work");

        Assert.Contains("-p", args);
        Assert.Contains("--output-format", args);
        Assert.Contains("json", args);
        Assert.Contains("--disable-slash-commands", args);
        Assert.Contains("--sandbox", args);
        Assert.Contains("--mode", args);
        Assert.Contains("plan", args);
        Assert.Contains("--model", args);
        Assert.Contains("gemini-4-neon-high", args);
        Assert.Contains("--add-dir", args);
        Assert.Contains("/tmp/work", args);
        Assert.DoesNotContain("--dangerously-skip-permissions", args);
    }

    [Fact]
    public void BuildRunArguments_omits_optional_flags_for_text_only_default_model()
    {
        var args = AntigravityCliProtocol.BuildRunArguments("translate", "", null);

        Assert.Contains("--sandbox", args);
        Assert.Contains("--mode", args);
        Assert.Contains("plan", args);
        Assert.DoesNotContain("--model", args);
        Assert.DoesNotContain("--add-dir", args);
        Assert.DoesNotContain("--dangerously-skip-permissions", args);
    }

    [Theory]
    [InlineData("--dangerously-skip-permissions")]
    [InlineData("-p")]
    [InlineData("model with space")]
    [InlineData("model\ninjection")]
    public void BuildRunArguments_rejects_cli_option_injection_in_model_or_effort(string malicious)
    {
        Assert.Throws<OcrException>(() => AntigravityCliProtocol.BuildRunArguments("extract", malicious, null));
        Assert.Throws<OcrException>(() => AntigravityCliProtocol.BuildRunArguments("extract", "gemini-4", null, malicious));
        Assert.Throws<OcrException>(() => ClaudeCodeCliProtocol.BuildRunArguments("sys", malicious));
        Assert.Throws<OcrException>(() => ClaudeCodeCliProtocol.BuildRunArguments("sys", "sonnet", malicious));
    }

    [Fact]
    public void ParseModelsOutput_strips_spinner_and_ansi_codes()
    {
        var raw = "\r\x1B[36m⠋ Fetching available models...\r⠙ Fetching available models...\r" +
                  "gemini-4-neon-high             Gemini 4 Neon (High)\n" +
                  "gemini-4-hydrogen-low          Gemini 4 Hydrogen (Low)\n" +
                  "claude-sonnet-5-5-medium       Claude Sonnet 5.5 (Medium)\n";

        var models = AntigravityCliProtocol.ParseModelsOutput(raw);

        Assert.Equal(["gemini-4-neon-high", "gemini-4-hydrogen-low", "claude-sonnet-5-5-medium"], models);
    }

    [Fact]
    public void ParseJsonResponse_extracts_trimmed_response()
    {
        var json = """{"conversation_id":"abc","status":"SUCCESS","response":"HI\n","num_turns":1}""";
        Assert.Equal("HI", AntigravityCliProtocol.ParseJsonResponse(json));
    }

    [Fact]
    public void ParseJsonResponse_throws_unavailable_on_auth_error()
    {
        Assert.Throws<OcrUnavailableException>(() =>
            AntigravityCliProtocol.ParseJsonResponse("", "Error: User is not logged in"));
    }

    [Fact]
    public void ParseJsonResponse_throws_OcrException_on_failed_status()
    {
        var json = """{"status":"ERROR","error":"quota exceeded"}""";
        var ex = Assert.Throws<OcrException>(() => AntigravityCliProtocol.ParseJsonResponse(json));
        Assert.Contains("quota exceeded", ex.Message);
    }
}
