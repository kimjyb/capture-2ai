using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;

namespace Capture2AI.Backend;

/// <summary>検証済み Google ID トークンの最小クレーム。</summary>
public sealed record GoogleClaims(string Sub, string Email, string Name);

/// <summary>
/// Google ID トークン検証（旧 <c>security.py</c> の GoogleVerifier 移植）。ローカル JWKS(RS256) で
/// 署名 / aud(複数許可) / iss / email_verified を検証。tokeninfo 非依存。鍵は TTL キャッシュでローテーション追従。
/// AUTH_TEST_JWKS でテスト鍵へ差し替え可（E2E 用）。失敗時は ID トークンをログに残さない。
/// </summary>
public sealed class GoogleIdTokenVerifier(BackendOptions options, IHttpClientFactory httpFactory, ILogger<GoogleIdTokenVerifier>? logger = null)
{
    private readonly ILogger<GoogleIdTokenVerifier> _log = logger ?? NullLogger<GoogleIdTokenVerifier>.Instance;
    private const int JwksTtlSeconds = 3600;
    private readonly JwtSecurityTokenHandler _handler = new() { MapInboundClaims = false };
    private readonly object _lock = new();
    private JsonWebKeySet? _jwks;
    private double _fetchedAt;

    private JsonWebKeySet LoadJwks()
    {
        if (options.AuthTestMode)
            return new JsonWebKeySet(options.AuthTestJwks);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        lock (_lock)
        {
            if (_jwks is null || (now - _fetchedAt) > JwksTtlSeconds)
            {
                if (!Uri.TryCreate(options.GoogleJwksUrl, UriKind.Absolute, out var jwksUri)
                    || (jwksUri.Scheme != Uri.UriSchemeHttps && !jwksUri.IsLoopback))
                    throw new InvalidOperationException("GOOGLE_JWKS_URL must use HTTPS.");
                using var client = httpFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                var json = client.GetStringAsync(jwksUri).GetAwaiter().GetResult();
                _jwks = new JsonWebKeySet(json);
                _fetchedAt = now;
            }
            return _jwks;
        }
    }

    public GoogleClaims Verify(string idToken)
    {
        if (string.IsNullOrEmpty(idToken) || idToken.Count(c => c == '.') != 2)
            throw ApiException.InvalidIdToken();

        JwtSecurityToken header;
        try
        {
            header = _handler.ReadJwtToken(idToken);
        }
        catch
        {
            throw ApiException.InvalidIdToken();
        }
        // §8-2: alg=none 拒否・RS256 ホワイトリスト（Google ID トークンは RS256）。
        if (header.Header.Alg != "RS256")
            throw ApiException.InvalidIdToken();

        JsonWebKeySet jwks;
        try
        {
            jwks = LoadJwks();
        }
        catch (Exception ex)
        {
            // JWKS 取得失敗はトークン不正と区別せず 401。
            _log.LogWarning(ex, "JWKS load/verify failed; treating token as invalid (jwksUrl={JwksUrl})", options.GoogleJwksUrl);
            throw ApiException.InvalidIdToken();
        }

        // 許可 audience: GOOGLE_ALLOWED_AUDIENCES があればそれ、無ければ GoogleClientId 単独。
        // フェイルクローズ: audience が空の場合は決して検証をスキップせず拒否する（他アプリ向け ID トークンの混入防止）。
        var allowedAud = options.GoogleAllowedAudiences
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .ToList();
        if (allowedAud.Count == 0 && !string.IsNullOrWhiteSpace(options.GoogleClientId))
            allowedAud = [options.GoogleClientId];
        if (allowedAud.Count == 0)
        {
            _log.LogError("Google ID token rejected because no allowed audiences are configured.");
            throw ApiException.InvalidIdToken();
        }

        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuers = options.GoogleAllowedIss,
            ValidateAudience = true,
            ValidAudiences = allowedAud,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = jwks.GetSigningKeys(),
            ValidAlgorithms = ["RS256"],
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.Zero,
        };

        System.Security.Claims.ClaimsPrincipal principal;
        try
        {
            principal = _handler.ValidateToken(idToken, validationParameters, out _);
        }
        catch
        {
            throw ApiException.InvalidIdToken();
        }

        var sub = principal.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(sub))
            throw ApiException.InvalidIdToken();
        var email = principal.FindFirst("email")?.Value;
        if (string.IsNullOrEmpty(email))
            throw ApiException.EmailUnverified();
        var emailVerified = principal.FindFirst("email_verified")?.Value;
        if (!string.Equals(emailVerified, "true", StringComparison.OrdinalIgnoreCase))
            throw ApiException.EmailUnverified();

        return new GoogleClaims(sub, email, principal.FindFirst("name")?.Value ?? "");
    }
}
