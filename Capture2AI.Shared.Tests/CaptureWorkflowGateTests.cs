using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

/// <summary>段階5 M5a: 未認証/権限なしでは OCR・分析が backend を呼ばず早期 return することを検証。</summary>
public class CaptureWorkflowGateTests
{
    // ゲートは backend/auth のみを使い、その他の依存に触れる前に return するため null! で構築できる。
    private static CaptureWorkflowService Make(FakeOcrBackend backend, FakeAuthState auth)
        => new(null!, null!, null!, null!, backend, auth, null!, null!);

    [Fact]
    public async Task OcrImage_blocks_and_does_not_call_backend_when_not_signed_in()
    {
        var backend = new FakeOcrBackend();
        var wf = Make(backend, new FakeAuthState { IsSignedIn = false });

        var outcome = await wf.OcrImageAsync([1, 2, 3], _ => { }, default);

        Assert.False(outcome.Success);
        Assert.Contains("サインイン", outcome.ErrorMessage);
        Assert.Equal(0, backend.ExtractCalls);
    }

    [Fact]
    public async Task OcrImage_blocks_when_signed_in_but_not_entitled()
    {
        var backend = new FakeOcrBackend();
        var auth = new FakeAuthState { IsSignedIn = true, Entitlements = new EntitlementsDto(false, false) };
        var wf = Make(backend, auth);

        var outcome = await wf.OcrImageAsync([1, 2, 3], _ => { }, default);

        Assert.False(outcome.Success);
        Assert.Equal(0, backend.ExtractCalls);
    }

    [Fact]
    public async Task Analyze_blocks_and_does_not_call_backend_when_not_signed_in()
    {
        var backend = new FakeOcrBackend();
        var wf = Make(backend, new FakeAuthState { IsSignedIn = false });

        var outcome = await wf.AnalyzeImageToClipboardAsync([1, 2, 3], _ => { }, default);

        Assert.False(outcome.Success);
        Assert.Equal(0, backend.AnalyzeCalls);
    }

    [Fact]
    public async Task Desktop_uses_the_Codex_model_without_the_Web_auth_service()
    {
        var backend = new FakeOcrBackend { ExtractedText = "" };
        var settings = new SettingsService(new FakeSettingsStore())
        {
            Model = "gpt-4o-mini",
            CodexModel = "codex-vision",
        };
        var workflow = new CaptureWorkflowService(null!, null!, null!, null!, backend, null, null!, settings);
        byte[] png = [1, 2, 3];

        var outcome = await workflow.OcrImageAsync(png, _ => { }, default);

        Assert.Equal(1, backend.ExtractCalls);
        Assert.Equal("codex-vision", backend.LastModel);
        Assert.Same(png, outcome.CapturedPng);
    }
}
