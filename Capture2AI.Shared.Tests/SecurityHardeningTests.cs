using Capture2AI.Services;
using Capture2AI.Services.LiveAnalysis;
using Capture2AI.Services.Providers;
using Xunit;

namespace Capture2AI.Shared.Tests;

public sealed class SecurityHardeningTests
{
    [Theory]
    [InlineData("http://api.openai.com/v1")]
    [InlineData("http://example.com/v1")]
    [InlineData("https://user:pass@api.openai.com/v1")]
    [InlineData("ftp://api.openai.com/v1")]
    public void Cloud_api_backends_reject_plaintext_remote_http_and_userinfo_urls(string url)
    {
        Assert.Throws<OcrUnavailableException>(() => OpenAiApiOcrBackend.ParseBaseUrl(url));
        Assert.Throws<OcrUnavailableException>(() => AnthropicApiOcrBackend.ParseBaseUrl(url));
        Assert.Throws<OcrUnavailableException>(() => GeminiApiOcrBackend.ParseBaseUrl(url));
    }

    [Theory]
    [InlineData("https://api.openai.com/v1")]
    [InlineData("http://localhost:8080/v1")]
    [InlineData("http://127.0.0.1:11434/v1")]
    public void Cloud_api_backends_allow_https_and_loopback_http(string url)
    {
        Assert.Equal(new Uri(url), OpenAiApiOcrBackend.ParseBaseUrl(url));
        Assert.Equal(new Uri(url), AnthropicApiOcrBackend.ParseBaseUrl(url));
        Assert.Equal(new Uri(url), GeminiApiOcrBackend.ParseBaseUrl(url));
    }

    [Fact]
    public void MarkdownHtmlRenderer_protects_links_from_emphasis_corruption_and_blocks_xss()
    {
        var md = "[link1](https://example.com/a*b) and [link2](https://example.com/c*d)\n" +
                 "[evil](javascript:alert(1))\n" +
                 "<script>alert(1)</script>\n" +
                 "\u0001CODE0\u0002 and `safe`";

        var html = MarkdownHtmlRenderer.ToSafeHtml(md);

        Assert.Contains("href=\"https://example.com/a*b\"", html);
        Assert.Contains("href=\"https://example.com/c*d\"", html);
        Assert.DoesNotContain("<em>", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        // 入力の \u0001CODE0\u0002 がプレースホルダ展開されて <code>safe</code> に化けないこと
        Assert.Equal(1, html.Split("<code>safe</code>").Length - 1);
    }
}
