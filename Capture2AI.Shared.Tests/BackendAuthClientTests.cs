using System.Net;
using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class BackendAuthClientTests
{
    [Fact]
    public async Task SignInWithGoogle_returns_parsed_response()
    {
        var handler = new FuncHandler((_, _) => Task.FromResult(TestHttp.Ok(Payloads.Google())));
        var client = new BackendAuthClient(TestHttp.Client(handler));

        var r = await client.SignInWithGoogleAsync("idtok");

        Assert.Equal("access-1", r.AccessToken);
        Assert.Equal("refresh-1", r.RefreshToken);
        Assert.Equal("u_1", r.User.Sub);
        Assert.Contains("/auth/google", handler.Paths);
    }

    [Fact]
    public async Task Refresh_error_throws_typed_exception_with_code()
    {
        var handler = new FuncHandler((_, _) =>
            Task.FromResult(TestHttp.Json(HttpStatusCode.Unauthorized, Payloads.Error("invalid_refresh_token"))));
        var client = new BackendAuthClient(TestHttp.Client(handler));

        var ex = await Assert.ThrowsAsync<BackendApiException>(() => client.RefreshAsync("rt"));

        Assert.Equal(401, ex.Status);
        Assert.Equal("invalid_refresh_token", ex.Code);
    }

    [Fact]
    public async Task GetMe_sends_bearer_authorization_header()
    {
        string? auth = null;
        var handler = new FuncHandler((req, _) =>
        {
            auth = req.Headers.Authorization?.ToString();
            return Task.FromResult(TestHttp.Ok(Payloads.Me()));
        });
        var client = new BackendAuthClient(TestHttp.Client(handler));

        await client.GetMeAsync("access-xyz");

        Assert.Equal("Bearer access-xyz", auth);
    }
}
