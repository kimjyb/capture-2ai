using System.Text.Json;
using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class ProxyContractsTests
{
    [Fact]
    public void Request_serializes_to_camelCase()
    {
        var json = JsonSerializer.Serialize(new AuthGoogleRequest("tok"), ProxyJson.Options);
        Assert.Contains("\"idToken\":\"tok\"", json);
    }

    [Fact]
    public void Response_deserializes_from_camelCase()
    {
        const string json = """
        {"accessToken":"a","tokenType":"Bearer","expiresIn":900,"refreshToken":"r",
         "user":{"sub":"u","email":"e","name":"n"},
         "entitlements":{"ocrEnabled":true,"translateEnabled":false}}
        """;
        var r = JsonSerializer.Deserialize<AuthGoogleResponse>(json, ProxyJson.Options)!;
        Assert.Equal("a", r.AccessToken);
        Assert.Equal("r", r.RefreshToken);
        Assert.Equal(900, r.ExpiresIn);
        Assert.Equal("u", r.User.Sub);
        Assert.True(r.Entitlements.OcrEnabled);
        Assert.False(r.Entitlements.TranslateEnabled);
    }
}
