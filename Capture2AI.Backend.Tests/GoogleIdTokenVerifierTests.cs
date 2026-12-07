using Capture2AI.Backend;
using Xunit;

namespace Capture2AI.Backend.Tests;

public class GoogleIdTokenVerifierTests
{
    private const string Aud = "ctc-test-aud";
    private const string Iss = "https://accounts.google.com";

    private static GoogleIdTokenVerifier Make(TestGoogleIdentity id) => new(
        new BackendOptions { AuthTestJwks = id.JwksJson, GoogleAllowedAudiences = [Aud] },
        new TestHttpClientFactory());

    [Fact]
    public void Verify_valid_token_returns_claims()
    {
        var id = new TestGoogleIdentity();
        var token = id.MintIdToken("google-sub-123", "user@example.com", "Test User", Aud, Iss);
        var claims = Make(id).Verify(token);
        Assert.Equal("google-sub-123", claims.Sub);
        Assert.Equal("user@example.com", claims.Email);
        Assert.Equal("Test User", claims.Name);
    }

    [Fact]
    public void Verify_wrong_audience_throws_invalid_id_token()
    {
        var id = new TestGoogleIdentity();
        var token = id.MintIdToken("s", "user@example.com", "U", "some-other-aud", Iss);
        var ex = Assert.Throws<ApiException>(() => Make(id).Verify(token));
        Assert.Equal("invalid_id_token", ex.Code);
    }

    [Fact]
    public void Verify_garbage_throws_invalid_id_token()
    {
        var id = new TestGoogleIdentity();
        var ex = Assert.Throws<ApiException>(() => Make(id).Verify("garbage"));
        Assert.Equal("invalid_id_token", ex.Code);
    }
}
