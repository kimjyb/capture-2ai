using System.Text.Json;
using Capture2AI.Services;
using Capture2AI.Services.Providers;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class ClaudeCodeCliProtocolTests
{
    [Fact]
    public void BuildRunArguments_configures_safe_headless_stream_json()
    {
        var args = ClaudeCodeCliProtocol.BuildRunArguments("system instructions", "sonnet");

        Assert.Contains("-p", args);
        Assert.Contains("--input-format", args);
        Assert.Contains("--output-format", args);
        Assert.Contains("stream-json", args);
        Assert.Contains("--no-session-persistence", args);
        Assert.Contains("--tools", args);
        Assert.Contains("", args);
        Assert.Contains("--safe-mode", args);
        Assert.Contains("--system-prompt", args);
        Assert.Contains("system instructions", args);
        Assert.Contains("--model", args);
        Assert.Contains("sonnet", args);
    }

    [Fact]
    public void BuildUserMessageLine_embeds_base64_png_block()
    {
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var line = ClaudeCodeCliProtocol.BuildUserMessageLine("OCR please", bytes);

        using var doc = JsonDocument.Parse(line);
        Assert.Equal("user", doc.RootElement.GetProperty("type").GetString());
        var content = doc.RootElement.GetProperty("message").GetProperty("content");
        Assert.Equal(2, content.GetArrayLength());
        Assert.Equal("image", content[0].GetProperty("type").GetString());
        Assert.Equal("base64", content[0].GetProperty("source").GetProperty("type").GetString());
        Assert.Equal("image/png", content[0].GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal(Convert.ToBase64String(bytes), content[0].GetProperty("source").GetProperty("data").GetString());
        Assert.Equal("OCR please", content[1].GetProperty("text").GetString());
    }

    [Fact]
    public void ParseStreamJsonOutput_returns_result_text()
    {
        var ndjson =
            """{"type":"system","subtype":"init"}""" + "\n" +
            """{"type":"assistant","message":{"content":[{"type":"text","text":"HI"}]}}""" + "\n" +
            """{"type":"result","subtype":"success","is_error":false,"result":"HI"}""";

        Assert.Equal("HI", ClaudeCodeCliProtocol.ParseStreamJsonOutput(ndjson));
    }

    [Fact]
    public void ParseStreamJsonOutput_throws_unavailable_on_auth_error()
    {
        var ndjson = """{"type":"result","is_error":true,"result":"Not logged in · Please run claude auth login"}""";
        Assert.Throws<OcrUnavailableException>(() => ClaudeCodeCliProtocol.ParseStreamJsonOutput(ndjson));
    }

    [Fact]
    public void ParseAuthStatus_reads_logged_in_account_metadata()
    {
        var json = """{"loggedIn":true,"email":"user@example.com","subscriptionType":"max"}""";
        var status = ClaudeCodeCliProtocol.ParseAuthStatus(json);

        Assert.True(status.LoggedIn);
        Assert.Equal("user@example.com", status.Email);
        Assert.Equal("max", status.SubscriptionType);
    }

    [Fact]
    public void ParseAuthStatus_returns_logged_out_for_invalid_or_false_payload()
    {
        Assert.False(ClaudeCodeCliProtocol.ParseAuthStatus("""{"loggedIn":false}""").LoggedIn);
        Assert.False(ClaudeCodeCliProtocol.ParseAuthStatus("not json").LoggedIn);
    }
}
