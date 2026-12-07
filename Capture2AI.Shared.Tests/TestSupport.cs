using System.Net;
using System.Text;
using System.Text.Json;
using Capture2AI.Services;
using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Shared.Tests;

/// <summary>応答を関数で差し替えるテスト用 HttpMessageHandler。呼び出し回数とパスを記録する。</summary>
internal sealed class FuncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
    : HttpMessageHandler
{
    private int _callCount;
    private readonly List<string> _paths = [];

    public int CallCount => _callCount;
    public IReadOnlyList<string> Paths
    {
        get { lock (_paths) return _paths.ToList(); }
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _callCount);
        lock (_paths) _paths.Add(request.RequestUri!.AbsolutePath);
        return await responder(request, cancellationToken);
    }
}

internal static class TestHttp
{
    public static HttpClient Client(HttpMessageHandler handler)
        => new(handler) { BaseAddress = new Uri("http://localhost") };

    public static HttpResponseMessage Json(HttpStatusCode status, string json)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Ok(string json) => Json(HttpStatusCode.OK, json);
}

internal sealed class InMemoryTokenStore : ITokenStore
{
    public TokenSet? Stored;
    public int SaveCount;
    public int ClearCount;

    public Task<TokenSet?> GetAsync() => Task.FromResult(Stored);

    public Task<bool> SaveAsync(TokenSet tokens)
    {
        Stored = tokens;
        SaveCount++;
        return Task.FromResult(true);
    }

    public Task ClearAsync()
    {
        Stored = null;
        ClearCount++;
        return Task.CompletedTask;
    }
}

internal sealed class StubGoogleSignIn(string idToken = "stub-id-token") : IGoogleSignIn
{
    public Task<string> GetIdTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(idToken);
}

/// <summary>設定可能な認証状態のフェイク（ProxyBackend / CaptureWorkflow のゲート検証用）。</summary>
internal sealed class FakeAuthState : IAuthStateService
{
    public bool IsSignedIn { get; set; } = true;
    public bool IsAdmin { get; set; }
    public UserDto? CurrentUser { get; set; }
    public EntitlementsDto? Entitlements { get; set; } = new(true, true);
    public string? AccessToken { get; set; } = "tok";
    public int RefreshCount;
    public bool RefreshResult = true;

    public event Action? StateChanged;

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SignInWithGoogleAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task SignInWithIdTokenAsync(string idToken, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SignOutAsync()
    {
        IsSignedIn = false;
        StateChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task<string?> GetAccessTokenAsync() => Task.FromResult(AccessToken);

    public Task<bool> RefreshAsync(CancellationToken cancellationToken = default)
    {
        RefreshCount++;
        AccessToken = "tok-refreshed";
        return Task.FromResult(RefreshResult);
    }
}

/// <summary>呼び出し回数を数える IOcrBackend フェイク（ゲートで未呼び出しを検証）。</summary>
internal sealed class FakeOcrBackend : IOcrBackend
{
    public int ExtractCalls;
    public int AnalyzeCalls;
    public int TranslateCalls;
    public string? LastModel;
    public string ExtractedText = "TEXT";

    public Task<string> ExtractTextAsync(byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
    {
        ExtractCalls++;
        LastModel = model;
        return Task.FromResult(ExtractedText);
    }

    public Task<string> AnalyzeImageAsync(byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
    {
        AnalyzeCalls++;
        return Task.FromResult("MD");
    }

    public Task<string> TranslateAsync(string text, string targetLanguageCode, CancellationToken cancellationToken = default)
    {
        TranslateCalls++;
        return Task.FromResult("T");
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult((IReadOnlyList<string>)["gpt-4o-mini"]);
}

/// <summary>backend 応答 JSON を DTO から生成（camelCase）= backend が返す形と一致させる。</summary>
internal static class Payloads
{
    public static string Google(bool ocr = true) => JsonSerializer.Serialize(
        new AuthGoogleResponse("access-1", "Bearer", 900, "refresh-1",
            new UserDto("u_1", "a@example.com", "A"), new EntitlementsDto(ocr, ocr)),
        ProxyJson.Options);

    public static string Refresh(string access = "access-2", string refresh = "refresh-2") => JsonSerializer.Serialize(
        new AuthRefreshResponse(access, "Bearer", 900, refresh), ProxyJson.Options);

    public static string Me(bool ocr = true) => JsonSerializer.Serialize(
        new MeResponse(new UserDto("u_1", "a@example.com", "A"), new EntitlementsDto(ocr, ocr), new UsageDto(0, 200)),
        ProxyJson.Options);

    public static string Error(string code, bool retryable = false) => JsonSerializer.Serialize(
        new ApiErrorEnvelope(new ApiErrorBody(code, "テスト用エラー", retryable)), ProxyJson.Options);
}
