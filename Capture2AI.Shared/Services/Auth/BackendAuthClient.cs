using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// backend の認証エンドポイント(/auth/google, /auth/refresh, /me)を呼ぶ薄いクライアント（段階5 / M4-T3）。
/// HttpClient.BaseAddress は DI（IClientConfig）で設定する。非 2xx は code で分岐できる
/// <see cref="BackendApiException"/> に正規化する。
/// </summary>
public sealed class BackendAuthClient(HttpClient http, ILogger<BackendAuthClient>? logger = null)
{
    private readonly ILogger<BackendAuthClient> _log = logger ?? NullLogger<BackendAuthClient>.Instance;

    public Task<AuthGoogleResponse> SignInWithGoogleAsync(string idToken, CancellationToken ct = default)
        => PostAsync<AuthGoogleRequest, AuthGoogleResponse>("/auth/google", new AuthGoogleRequest(idToken), ct);

    public Task<AuthRefreshResponse> RefreshAsync(string refreshToken, CancellationToken ct = default)
        => PostAsync<AuthRefreshRequest, AuthRefreshResponse>("/auth/refresh", new AuthRefreshRequest(refreshToken), ct);

    public async Task<MeResponse> GetMeAsync(string accessToken, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        HttpResponseMessage resp;
        try
        {
            resp = await http.SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "backend auth call failed: transport error");
            throw;
        }
        using (resp)
            return await ReadAsync<MeResponse>(resp, ct);
    }

    private async Task<TResp> PostAsync<TReq, TResp>(string path, TReq body, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PostAsJsonAsync(path, body, ProxyJson.Options, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "backend auth call failed: transport error");
            throw;
        }
        using (resp)
            return await ReadAsync<TResp>(resp, ct);
    }

    private async Task<T> ReadAsync<T>(HttpResponseMessage resp, CancellationToken ct)
    {
        if (!resp.IsSuccessStatusCode)
        {
            _log.LogWarning("backend auth call failed: status {Status}", (int)resp.StatusCode);
            throw await BackendErrors.ToExceptionAsync(resp, ct);
        }
        var value = await resp.Content.ReadFromJsonAsync<T>(ProxyJson.Options, ct);
        if (value is null)
            _log.LogWarning("backend auth call failed: status {Status}", (int)resp.StatusCode);
        return value ?? throw new BackendApiException(
            (int)resp.StatusCode, "bad_response", "サーバ応答の解析に失敗しました。", retryable: false);
    }
}
