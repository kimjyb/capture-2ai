using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Capture2AI.Backend;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Capture2AI.Backend.Tests;

public class AccessJwtServiceTests
{
    private static BackendOptions Options(int ttl = 900) => new()
    {
        JwtSecret = "test-secret-key-which-is-long-enough",
        JwtIssuer = "ctc-backend",
        JwtAudience = "ctc-client",
        AccessTtlSeconds = ttl,
    };

    [Fact]
    public void Issue_then_verify_roundtrips_claims()
    {
        var svc = new AccessJwtService(Options());
        var (token, ttl) = svc.IssueAccess("u_abc", "a@example.com", "Alice");
        Assert.Equal(900, ttl);

        var claims = svc.VerifyAccess(token);
        Assert.Equal("u_abc", claims.Sub);
        Assert.Equal("a@example.com", claims.Email);
        Assert.Equal("Alice", claims.Name);
    }

    [Fact]
    public void Verify_expired_token_throws_token_expired()
    {
        var opt = Options();
        // 既に期限切れのトークンを同じ秘密/issuer/audience で手発行（exp/nbf を過去に設定）。
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(opt.JwtSecret));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var past = DateTime.UtcNow.AddMinutes(-10);
        var expired = new JwtSecurityToken(
            issuer: opt.JwtIssuer, audience: opt.JwtAudience,
            claims: [new Claim("sub", "u_abc"), new Claim("jti", Guid.NewGuid().ToString("N"))],
            notBefore: past, expires: past.AddMinutes(1), signingCredentials: creds);
        var token = new JwtSecurityTokenHandler().WriteToken(expired);

        var svc = new AccessJwtService(opt);
        var ex = Assert.Throws<ApiException>(() => svc.VerifyAccess(token));
        Assert.Equal("token_expired", ex.Code);
        Assert.Equal(401, ex.HttpStatus);
    }

    [Fact]
    public void Verify_wrong_secret_throws_unauthorized()
    {
        var issuer = new AccessJwtService(Options());
        var (token, _) = issuer.IssueAccess("u_abc", "a@example.com", "Alice");

        var other = new AccessJwtService(new BackendOptions { JwtSecret = "a-completely-different-secret-value" });
        var ex = Assert.Throws<ApiException>(() => other.VerifyAccess(token));
        Assert.Equal("unauthorized", ex.Code);
    }

    [Fact]
    public void Verify_garbage_throws_unauthorized()
    {
        var svc = new AccessJwtService(Options());
        var ex = Assert.Throws<ApiException>(() => svc.VerifyAccess("not.a.jwt"));
        Assert.Equal("unauthorized", ex.Code);
    }
}
