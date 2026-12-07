using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Capture2AI.Web.Services;

/// <summary>
/// dev 専用のワンクリック・サインイン補助（CTC_DEV_AUTOLOGIN=true）。実 Google なしで /auth/google 結線を検証する。
/// 起動時に一時 RSA 鍵で JWKS と Google 相当の ID トークンを 1 組生成し、JWKS を <c>AUTH_TEST_JWKS</c> に、
/// トークンを <c>CTC_DEV_ID_TOKEN</c>（WebGoogleSignIn が読む）に流し込む。旧 Python backend の mint_id_token を置換。
/// 本番(IsProduction)では絶対に有効化しない。
/// </summary>
public sealed class DevGoogleIdentity
{
    public string JwksJson { get; }
    public string IdToken { get; }

    private DevGoogleIdentity(string jwksJson, string idToken)
    {
        JwksJson = jwksJson;
        IdToken = idToken;
    }

    public static DevGoogleIdentity Create(string? audience, string email = "dev@example.com", string name = "Dev User")
    {
        const string kid = "ctc-dev-key";
        using var rsa = RSA.Create(2048);
        var p = rsa.ExportParameters(false);
        var jwks = $"{{\"keys\":[{{\"kty\":\"RSA\",\"use\":\"sig\",\"alg\":\"RS256\",\"kid\":\"{kid}\"," +
                   $"\"n\":\"{Base64UrlEncoder.Encode(p.Modulus)}\",\"e\":\"{Base64UrlEncoder.Encode(p.Exponent)}\"}}]}}";

        var key = new RsaSecurityKey(rsa) { KeyId = kid };
        var creds = new SigningCredentials(key, SecurityAlgorithms.RsaSha256);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: "https://accounts.google.com",
            audience: string.IsNullOrWhiteSpace(audience) ? "ctc-dev" : audience,
            claims:
            [
                new Claim("sub", "dev-google-sub"),
                new Claim("email", email),
                new Claim("email_verified", "true"),
                new Claim("name", name),
            ],
            notBefore: now,
            expires: now.AddYears(1), // dev: 長命でよい
            signingCredentials: creds);
        return new DevGoogleIdentity(jwks, new JwtSecurityTokenHandler().WriteToken(token));
    }
}
