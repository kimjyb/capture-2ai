using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Capture2AI.Web.Services;

/// <summary>Web の Google 認可コードフロー(PKCE)ヘルパー（段階6b）。</summary>
public static class WebGoogleOAuth
{
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public static string BuildAuthUrl(string clientId, string redirectUri, string codeChallenge, string state)
        => $"{AuthEndpoint}?client_id={Uri.EscapeDataString(clientId)}" +
           $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
           "&response_type=code" +
           $"&scope={Uri.EscapeDataString("openid email profile")}" +
           $"&code_challenge={codeChallenge}&code_challenge_method=S256" +
           $"&state={state}&prompt=select_account";

    public static async Task<string> ExchangeCodeForIdTokenAsync(
        string code, string codeVerifier, string redirectUri, string clientId, string? clientSecret,
        CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = codeVerifier,
        };
        if (!string.IsNullOrWhiteSpace(clientSecret))
            form["client_secret"] = clientSecret;

        using var resp = await Http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), ct);
        var json = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"トークン交換に失敗しました（HTTP {(int)resp.StatusCode}）。");
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("id_token", out var idTok) && idTok.GetString() is { Length: > 0 } idToken)
            return idToken;
        throw new InvalidOperationException("id_token を取得できませんでした。");
    }

    public static string NewVerifier() => Base64Url(RandomNumberGenerator.GetBytes(64));

    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static string NewState() => Base64Url(RandomNumberGenerator.GetBytes(24));

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
