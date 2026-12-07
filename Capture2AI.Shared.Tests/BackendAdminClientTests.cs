using System.Net;
using System.Text.Json;
using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class BackendAdminClientTests
{
    [Fact]
    public async Task ListUsers_sends_bearer_and_parses()
    {
        string? auth = null;
        var json = JsonSerializer.Serialize(
            new AdminUsersResponse([new AdminUserDto("u_1", "a@example.com", "A", true)]), ProxyJson.Options);
        var handler = new FuncHandler((req, _) =>
        {
            auth = req.Headers.Authorization?.ToString();
            return Task.FromResult(TestHttp.Ok(json));
        });
        var client = new BackendAdminClient(TestHttp.Client(handler), new FakeAuthState { AccessToken = "tok" });

        var r = await client.ListUsersAsync();

        Assert.Equal("Bearer tok", auth);
        Assert.Single(r.Users);
        Assert.True(r.Users[0].IsAdmin);
        Assert.Equal("a@example.com", r.Users[0].Email);
        Assert.Contains("/admin/users", handler.Paths);
    }

    [Fact]
    public async Task SetConfig_posts_and_maps_forbidden()
    {
        var handler = new FuncHandler((_, _) =>
            Task.FromResult(TestHttp.Json(HttpStatusCode.Forbidden, Payloads.Error("forbidden"))));
        var client = new BackendAdminClient(TestHttp.Client(handler), new FakeAuthState());

        var ex = await Assert.ThrowsAsync<BackendApiException>(
            () => client.SetConfigAsync("AI:OpenAiApiKey", "sk-x"));

        Assert.Equal("forbidden", ex.Code);
        Assert.Equal(403, ex.Status);
    }
}
