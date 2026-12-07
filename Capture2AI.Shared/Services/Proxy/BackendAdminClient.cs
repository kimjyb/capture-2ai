using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// backend の管理者 API(/admin/users, /admin/config)を呼ぶクライアント（段階6 / Web 管理画面用）。
/// Bearer は <see cref="IAuthStateService.GetAccessTokenAsync"/> から付与。enforcement は backend の require_admin
/// （非管理者は 403 forbidden）。エラーは <see cref="BackendApiException"/> へ正規化する。
/// </summary>
public sealed class BackendAdminClient(HttpClient http, IAuthStateService auth, ILogger<BackendAdminClient>? logger = null)
{
    private readonly ILogger<BackendAdminClient> _log = logger ?? NullLogger<BackendAdminClient>.Instance;

    public Task<AdminUsersResponse> ListUsersAsync(CancellationToken ct = default)
        => SendAsync<AdminUsersResponse>(() => new HttpRequestMessage(HttpMethod.Get, "/admin/users"), ct);

    public Task<AdminUserDto> SetAdminAsync(string sub, bool isAdmin, CancellationToken ct = default)
        => SendAsync<AdminUserDto>(() => new HttpRequestMessage(
            HttpMethod.Post, $"/admin/users/{Uri.EscapeDataString(sub)}/admin")
        {
            Content = JsonContent.Create(new SetAdminRequest(isAdmin), options: ProxyJson.Options),
        }, ct);

    public Task<ConfigKeysResponse> ListConfigKeysAsync(CancellationToken ct = default)
        => SendAsync<ConfigKeysResponse>(() => new HttpRequestMessage(HttpMethod.Get, "/admin/config"), ct);

    public async Task SetConfigAsync(string key, string value, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/admin/config")
        {
            Content = JsonContent.Create(new ConfigSetRequest(key, value), options: ProxyJson.Options),
        };
        await AuthorizeAsync(req);
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            _log.LogWarning("Admin API returned non-success status {StatusCode}", (int)resp.StatusCode);
            throw await BackendErrors.ToExceptionAsync(resp, ct);
        }
    }

    private async Task<T> SendAsync<T>(Func<HttpRequestMessage> requestFactory, CancellationToken ct)
    {
        using var req = requestFactory();
        await AuthorizeAsync(req);
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            _log.LogWarning("Admin API returned non-success status {StatusCode}", (int)resp.StatusCode);
            throw await BackendErrors.ToExceptionAsync(resp, ct);
        }
        var value = await resp.Content.ReadFromJsonAsync<T>(ProxyJson.Options, ct);
        if (value is null)
        {
            var ex = new BackendApiException(
                (int)resp.StatusCode, "bad_response", "サーバ応答の解析に失敗しました。", retryable: false);
            _log.LogWarning(ex, "Admin API bad_response, status {StatusCode}", (int)resp.StatusCode);
            throw ex;
        }
        return value;
    }

    private async Task AuthorizeAsync(HttpRequestMessage req)
    {
        var token = await auth.GetAccessTokenAsync();
        if (!string.IsNullOrEmpty(token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }
}
