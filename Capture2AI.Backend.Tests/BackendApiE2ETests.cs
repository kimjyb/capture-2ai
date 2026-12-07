using System.Net;
using System.Net.Http.Json;
using Capture2AI.Services;          // Shared: BackendAuthClient / ProxyBackend / AuthStateService / DTO
using Capture2AI.Shared.Abstractions; // ITokenStore / IGoogleSignIn / TokenSet
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Capture2AI.Backend.Tests;

/// <summary>
/// Web に in-process 化した backend を、**既存のデスクトップ用クライアントスタック**
/// (BackendAuthClient / AuthStateService / ProxyBackend) でそのまま叩く契約 E2E。
/// OPENAI_MOCK=true + AUTH_TEST_JWKS(テスト鍵) で実 OpenAI / 実 Google 無しに /auth/google→/me→/ocr→/translate を回す。
/// </summary>
public class BackendApiE2ETests : IClassFixture<BackendApiE2ETests.Factory>
{
    private const string Aud = "ctc-test-aud";
    private const string Iss = "https://accounts.google.com";

    private readonly Factory _factory;
    public BackendApiE2ETests(Factory factory) => _factory = factory;

    [Fact]
    public async Task SignIn_me_ocr_analyze_translate_models_happy_path()
    {
        var http = _factory.CreateClient();
        var authClient = new BackendAuthClient(http);
        var store = new FakeTokenStore();
        var idToken = _factory.Identity.MintIdToken("google-sub-123", "user@example.com", "Test User", Aud, Iss);
        var auth = new AuthStateService(authClient, store, new FakeGoogleSignIn(idToken));
        var proxy = new ProxyBackend(http, auth);

        // /auth/google
        await auth.SignInWithIdTokenAsync(idToken);
        Assert.True(auth.IsSignedIn);
        Assert.Equal("user@example.com", auth.CurrentUser!.Email);
        Assert.True(auth.Entitlements!.OcrEnabled); // example.com は ALLOWED_DOMAINS

        // /me
        var me = await authClient.GetMeAsync((await auth.GetAccessTokenAsync())!);
        Assert.Equal("user@example.com", me.User.Email);
        Assert.Equal(UserService.StableSub("google-sub-123"), me.User.Sub);

        // /ocr /analyze /translate /models（OPENAI_MOCK）
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        Assert.Contains("MOCK-OCR", await proxy.ExtractTextAsync(png, "gpt-4o-mini"));
        Assert.Contains("MOCK-ANALYZE", await proxy.AnalyzeImageAsync(png, "gpt-4o-mini"));
        Assert.Contains("MOCK-TRANSLATE", await proxy.TranslateAsync("hello", "ja"));
        Assert.Contains("gpt-4o-mini", await proxy.ListModelsAsync());
    }

    [Fact]
    public async Task Invalid_id_token_is_rejected()
    {
        var http = _factory.CreateClient();
        var ex = await Assert.ThrowsAsync<BackendApiException>(
            () => new BackendAuthClient(http).SignInWithGoogleAsync("not-a-real-token"));
        Assert.Equal("invalid_id_token", ex.Code);
    }

    [Fact]
    public async Task Protected_endpoint_without_token_is_unauthorized()
    {
        var http = _factory.CreateClient();
        var ex = await Assert.ThrowsAsync<BackendApiException>(() => new BackendAuthClient(http).GetMeAsync(""));
        Assert.Equal(401, ex.Status);
    }

    [Fact]
    public async Task Web_responses_include_security_headers_and_block_open_redirect_and_csrf_signout()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. セキュリティヘッダーの確認（重複なし・単一値）
        var loginResp = await client.GetAsync("/login");
        Assert.Equal("nosniff", loginResp.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", loginResp.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", loginResp.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("frame-ancestors 'none'", loginResp.Headers.GetValues("Content-Security-Policy").Single());

        // 2. API の Cache-Control: no-store 確認
        var meResp = await client.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meResp.StatusCode);
        Assert.Contains("no-store", meResp.Headers.CacheControl?.ToString() ?? "");

        // 3. /Culture/Set オープンリダイレクト防止（//evil.com, /\evil.com）と HttpOnly Cookie
        foreach (var badRedirect in new[] { "//evil.com", "/\\evil.com", "https://evil.com" })
        {
            var r = await client.GetAsync($"/Culture/Set?culture=en&redirectUri={Uri.EscapeDataString(badRedirect)}");
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            Assert.Equal("/", r.Headers.Location?.ToString());
            var setCookie = string.Join("; ", r.Headers.GetValues("Set-Cookie"));
            Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        }

        // 4. GET /signout は不許可（405 または Blazor NotFound 404）・Antiforgery なし POST /signout は 400
        var getSignout = await client.GetAsync("/signout");
        Assert.True(getSignout.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound);

        var postSignoutNoToken = await client.PostAsync("/signout", content: null);
        Assert.Equal(HttpStatusCode.BadRequest, postSignoutNoToken.StatusCode);

        // 5. null フィールドでの /auth/google は 500 ではなく 401 を返す
        var nullAuth = await client.PostAsJsonAsync("/auth/google", new { idToken = (string?)null });
        Assert.Equal(HttpStatusCode.Unauthorized, nullAuth.StatusCode);
    }

    // ----- fixtures -----
    public sealed class Factory : WebApplicationFactory<Program>
    {
        public TestGoogleIdentity Identity { get; } = new();
        private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ctc-test-{Guid.NewGuid():N}.db");

        public Factory()
        {
            // 最小ホスティングの top-level Program は CreateBuilder 時点で構成を読むため、
            // ConfigureAppConfiguration では間に合わない。env 変数（CreateBuilder が必ず読む）で注入する。
            Environment.SetEnvironmentVariable("JWT_SECRET", "integration-test-secret-value-0123456789"); // ≥32B (HS256)
            Environment.SetEnvironmentVariable("AUTH_TEST_JWKS", Identity.JwksJson);
            Environment.SetEnvironmentVariable("GOOGLE_ALLOWED_AUDIENCES", Aud);
            Environment.SetEnvironmentVariable("ALLOWED_DOMAINS", "example.com");
            Environment.SetEnvironmentVariable("OPENAI_MOCK", "true");
            Environment.SetEnvironmentVariable("IS_PRODUCTION", "false");
            Environment.SetEnvironmentVariable("DATABASE_URL", "sqlite:///" + _dbPath);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development");

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && File.Exists(_dbPath))
                try { File.Delete(_dbPath); } catch { /* best effort */ }
        }
    }

    private sealed class FakeTokenStore : ITokenStore
    {
        private TokenSet? _tokens;
        public Task<TokenSet?> GetAsync() => Task.FromResult(_tokens);
        public Task<bool> SaveAsync(TokenSet tokens) { _tokens = tokens; return Task.FromResult(true); }
        public Task ClearAsync() { _tokens = null; return Task.CompletedTask; }
    }

    private sealed class FakeGoogleSignIn(string idToken) : IGoogleSignIn
    {
        public Task<string> GetIdTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(idToken);
    }
}
