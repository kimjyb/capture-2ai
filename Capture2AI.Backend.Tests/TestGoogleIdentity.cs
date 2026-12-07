using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Capture2AI.Backend.Tests;

/// <summary>テスト用 RSA 鍵で JWKS と Google 風 ID トークンを発行する（AUTH_TEST_JWKS 経路の検証）。</summary>
public sealed class TestGoogleIdentity
{
    private const string Kid = "test-key-1";
    private readonly RSA _rsa = RSA.Create(2048);
    public string JwksJson { get; }

    public TestGoogleIdentity()
    {
        var p = _rsa.ExportParameters(false);
        var n = Base64UrlEncoder.Encode(p.Modulus);
        var e = Base64UrlEncoder.Encode(p.Exponent);
        JwksJson = $"{{\"keys\":[{{\"kty\":\"RSA\",\"use\":\"sig\",\"alg\":\"RS256\",\"kid\":\"{Kid}\",\"n\":\"{n}\",\"e\":\"{e}\"}}]}}";
    }

    public string MintIdToken(string sub, string email, string name, string audience, string issuer)
    {
        var key = new RsaSecurityKey(_rsa) { KeyId = Kid };
        var creds = new SigningCredentials(key, SecurityAlgorithms.RsaSha256);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims:
            [
                new Claim("sub", sub),
                new Claim("email", email),
                new Claim("email_verified", "true"),
                new Claim("name", name),
            ],
            notBefore: now,
            expires: now.AddMinutes(10),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

/// <summary>テスト用 IHttpClientFactory（AuthTestMode では実呼び出ししないためダミー）。</summary>
public sealed class TestHttpClientFactory : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new();
}
