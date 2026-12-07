using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Capture2AI.Backend;

/// <summary>検証済みアクセストークンの最小クレーム。</summary>
public sealed record AccessClaims(string Sub, string Email, string Name);

/// <summary>
/// backend アクセス JWT（旧 <c>security.py</c> の JwtService 移植）。自己完結・短命(≤15分)・HS256 固定・
/// alg ホワイトリスト・jti 付与。期限切れは <c>token_expired</c>、その他は <c>unauthorized</c> に区別する。
/// </summary>
public sealed class AccessJwtService
{
    private readonly BackendOptions _options;
    private readonly SymmetricSecurityKey _key;
    private readonly JwtSecurityTokenHandler _handler = new() { MapInboundClaims = false };

    public AccessJwtService(BackendOptions options)
    {
        _options = options;
        if (options.JwtAlg.ToUpperInvariant() != "HS256")
            throw new InvalidOperationException($"未対応の JWT_ALG: {options.JwtAlg}（本実装は HS256 対応）");
        _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.EffectiveJwtSecret()));
    }

    public (string token, int ttl) IssueAccess(string sub, string email, string name)
    {
        var ttl = _options.AccessTtlSeconds;
        var now = DateTime.UtcNow;
        var creds = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _options.JwtIssuer,
            audience: _options.JwtAudience,
            claims:
            [
                new Claim("sub", sub),
                new Claim("email", email),
                new Claim("name", name),
                new Claim("jti", Guid.NewGuid().ToString("N")),
            ],
            notBefore: now,
            expires: now.AddSeconds(ttl),
            signingCredentials: creds);
        return (_handler.WriteToken(token), ttl);
    }

    public AccessClaims VerifyAccess(string token)
    {
        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = _options.JwtIssuer,
            ValidateAudience = true,
            ValidAudience = _options.JwtAudience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = _key,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256], // alg ホワイトリスト（alg=none/別アルゴリズム拒否）
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.Zero, // 旧実装はスキュー無し
        };
        ClaimsPrincipal principal;
        try
        {
            principal = _handler.ValidateToken(token, validationParameters, out _);
        }
        catch (SecurityTokenExpiredException)
        {
            throw ApiException.TokenExpired();
        }
        catch (Exception)
        {
            throw ApiException.Unauthorized();
        }
        var sub = principal.FindFirst("sub")?.Value;
        var jti = principal.FindFirst("jti")?.Value;
        if (string.IsNullOrEmpty(sub) || string.IsNullOrEmpty(jti)) // require sub/jti
            throw ApiException.Unauthorized();
        return new AccessClaims(sub, principal.FindFirst("email")?.Value ?? "", principal.FindFirst("name")?.Value ?? "");
    }
}
