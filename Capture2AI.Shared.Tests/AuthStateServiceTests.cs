using System.Net;
using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class AuthStateServiceTests
{
    private static AuthStateService Make(FuncHandler handler, out InMemoryTokenStore store)
    {
        store = new InMemoryTokenStore();
        var client = new BackendAuthClient(TestHttp.Client(handler));
        return new AuthStateService(client, store, new StubGoogleSignIn());
    }

    [Fact]
    public async Task SignIn_sets_state_and_persists_tokens()
    {
        var handler = new FuncHandler((_, _) => Task.FromResult(TestHttp.Ok(Payloads.Google())));
        var svc = Make(handler, out var store);

        await svc.SignInWithIdTokenAsync("idtok");

        Assert.True(svc.IsSignedIn);
        Assert.Equal("u_1", svc.CurrentUser!.Sub);
        Assert.True(svc.Entitlements!.OcrEnabled);
        Assert.Equal("access-1", store.Stored!.AccessToken);
        Assert.Equal("refresh-1", store.Stored!.RefreshToken);
    }

    [Fact]
    public async Task Concurrent_refresh_is_single_flight()
    {
        var gate = new TaskCompletionSource();
        var refreshCalls = 0;
        var handler = new FuncHandler(async (req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/refresh")
            {
                Interlocked.Increment(ref refreshCalls);
                await gate.Task; // 全呼び出しが入るまで保留して並行を作る
                return TestHttp.Ok(Payloads.Refresh());
            }
            return TestHttp.Ok(Payloads.Google());
        });
        var svc = Make(handler, out _);
        await svc.SignInWithIdTokenAsync("idtok");

        var tasks = Enumerable.Range(0, 10).Select(_ => svc.RefreshAsync()).ToArray();
        await Task.Delay(50);
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.True(r));
        Assert.Equal(1, refreshCalls); // single-flight: /auth/refresh は 1 回のみ
    }

    [Fact]
    public async Task Refresh_invalid_refresh_token_signs_out()
    {
        var handler = new FuncHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/refresh")
                return Task.FromResult(
                    TestHttp.Json(HttpStatusCode.Unauthorized, Payloads.Error("invalid_refresh_token")));
            return Task.FromResult(TestHttp.Ok(Payloads.Google()));
        });
        var svc = Make(handler, out var store);
        await svc.SignInWithIdTokenAsync("idtok");
        Assert.True(svc.IsSignedIn);

        var ok = await svc.RefreshAsync();

        Assert.False(ok);
        Assert.False(svc.IsSignedIn);
        Assert.Null(store.Stored); // サインアウトでトークンをクリア
    }

    [Fact]
    public async Task Initialize_restores_session_from_stored_tokens()
    {
        var handler = new FuncHandler((req, _) =>
            Task.FromResult(TestHttp.Ok(req.RequestUri!.AbsolutePath == "/me" ? Payloads.Me() : Payloads.Google())));
        var store = new InMemoryTokenStore { Stored = new Shared.Abstractions.TokenSet("access-1", "refresh-1") };
        var svc = new AuthStateService(new BackendAuthClient(TestHttp.Client(handler)), store, new StubGoogleSignIn());

        await svc.InitializeAsync();

        Assert.True(svc.IsSignedIn);
        Assert.Equal("u_1", svc.CurrentUser!.Sub);
    }
}
