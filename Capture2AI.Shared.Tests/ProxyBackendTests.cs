using System.Net;
using System.Text.Json;
using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class ProxyBackendTests
{
    [Fact]
    public async Task ExtractText_retries_once_after_token_expired_then_refresh()
    {
        var ocrCalls = 0;
        var handler = new FuncHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/ocr")
            {
                ocrCalls++;
                if (ocrCalls == 1)
                    return Task.FromResult(
                        TestHttp.Json(HttpStatusCode.Unauthorized, Payloads.Error("token_expired")));
                return Task.FromResult(TestHttp.Ok(
                    JsonSerializer.Serialize(new OcrResponse("MOCK-OCR", "gpt-4o-mini"), ProxyJson.Options)));
            }
            return Task.FromResult(TestHttp.Ok("{}"));
        });
        var auth = new FakeAuthState();
        var proxy = new ProxyBackend(TestHttp.Client(handler), auth);

        var text = await proxy.ExtractTextAsync([1, 2, 3], "gpt-4o-mini");

        Assert.Equal("MOCK-OCR", text);
        Assert.Equal(2, ocrCalls);          // 401 → refresh → 再試行で 2 回
        Assert.Equal(1, auth.RefreshCount); // refresh は 1 回
    }

    [Fact]
    public async Task Error_is_mapped_to_OcrException_with_message()
    {
        var handler = new FuncHandler((_, _) =>
            Task.FromResult(TestHttp.Json(HttpStatusCode.Forbidden, Payloads.Error("not_entitled"))));
        var proxy = new ProxyBackend(TestHttp.Client(handler), new FakeAuthState());

        var ex = await Assert.ThrowsAsync<OcrException>(() => proxy.TranslateAsync("hi", "en"));

        Assert.Equal("テスト用エラー", ex.Message);
    }

    [Fact]
    public async Task ListModels_returns_backend_list_without_refilter()
    {
        var json = JsonSerializer.Serialize(
            new ModelsResponse(["gpt-4o", "gpt-4o-mini"], "gpt-4o-mini"), ProxyJson.Options);
        var handler = new FuncHandler((_, _) => Task.FromResult(TestHttp.Ok(json)));
        var proxy = new ProxyBackend(TestHttp.Client(handler), new FakeAuthState());

        var models = await proxy.ListModelsAsync();

        Assert.Equal(["gpt-4o", "gpt-4o-mini"], models);
    }

    [Fact]
    public async Task Refresh_failure_throws_signin_required()
    {
        var handler = new FuncHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/ocr")
                return Task.FromResult(
                    TestHttp.Json(HttpStatusCode.Unauthorized, Payloads.Error("token_expired")));
            return Task.FromResult(TestHttp.Ok("{}"));
        });
        var auth = new FakeAuthState { RefreshResult = false };
        var proxy = new ProxyBackend(TestHttp.Client(handler), auth);

        await Assert.ThrowsAsync<OcrException>(() => proxy.ExtractTextAsync([1], "gpt-4o-mini"));
    }
}
