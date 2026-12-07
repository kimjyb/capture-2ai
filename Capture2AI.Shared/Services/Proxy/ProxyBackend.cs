using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// <see cref="IOcrBackend"/> の HTTP 実装（段階5 / M5a-T1）。OCR/分析/翻訳/モデルを backend 経由で呼ぶ。
/// <list type="bullet">
///   <item>Authorization は <see cref="IAuthStateService.GetAccessTokenAsync"/> から都度付与。</item>
///   <item>401(code=token_expired) のときだけ single-flight refresh → 1 回だけ再試行（§9.3-4）。
///         invalid_refresh_token/unauthorized は AuthStateService がサインアウトするので再試行しない。</item>
///   <item>エラーは日本語メッセージの <see cref="OcrException"/> へ正規化。</item>
/// </list>
/// HttpClient.BaseAddress は DI（IClientConfig）で設定する。
/// </summary>
public sealed class ProxyBackend(HttpClient http, IAuthStateService auth, ILogger<ProxyBackend>? logger = null) : IOcrBackend
{
    private readonly ILogger<ProxyBackend> _log = logger ?? NullLogger<ProxyBackend>.Instance;

    public async Task<string> ExtractTextAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
    {
        var body = new OcrJsonRequest(Convert.ToBase64String(pngImage), model, additionalPrompt);
        var r = await SendWithRetryAsync<OcrResponse>(
            () => JsonRequest(HttpMethod.Post, "/ocr", body), cancellationToken);
        return r.Text;
    }

    public async Task<string> AnalyzeImageAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
    {
        var body = new AnalyzeJsonRequest(Convert.ToBase64String(pngImage), model, additionalPrompt);
        var r = await SendWithRetryAsync<AnalyzeResponse>(
            () => JsonRequest(HttpMethod.Post, "/analyze", body), cancellationToken);
        return r.Markdown;
    }

    public async Task<string> TranslateAsync(
        string text, string targetLanguageCode, CancellationToken cancellationToken = default)
    {
        var body = new TranslateRequest(text, targetLanguageCode);
        var r = await SendWithRetryAsync<TranslateResponse>(
            () => JsonRequest(HttpMethod.Post, "/translate", body), cancellationToken);
        return r.TranslatedText;
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        // backend が許可モデルのみ返すため、クライアント側で IsLikelyVisionModel 等の再フィルタはしない（§9.3-7）。
        var r = await SendWithRetryAsync<ModelsResponse>(
            () => new HttpRequestMessage(HttpMethod.Get, "/models"), cancellationToken);
        return r.Models;
    }

    private static HttpRequestMessage JsonRequest<T>(HttpMethod method, string path, T body)
        => new(method, path) { Content = JsonContent.Create(body, options: ProxyJson.Options) };

    private async Task<T> SendWithRetryAsync<T>(Func<HttpRequestMessage> requestFactory, CancellationToken ct)
    {
        using (var first = await SendWithAuthAsync(requestFactory(), ct))
        {
            if (first.IsSuccessStatusCode)
                return await ReadAsync<T>(first, ct);

            var err = await BackendErrors.ToExceptionAsync(first, ct);
            if (first.StatusCode == HttpStatusCode.Unauthorized)
            {
                // access 期限切れのみ refresh→再試行（single-flight は AuthStateService が所有）。
                if (err.Code == "token_expired" && await auth.RefreshAsync(ct))
                {
                    _log.LogInformation("401 token_expired: refreshed and retrying request once.");
                    using var second = await SendWithAuthAsync(requestFactory(), ct);
                    if (second.IsSuccessStatusCode)
                        return await ReadAsync<T>(second, ct);
                    // 再試行後の非認証エラー(5xx 等)はサインアウトに巻き込まずそのまま返す。
                    if (second.StatusCode != HttpStatusCode.Unauthorized)
                        throw new OcrException((await BackendErrors.ToExceptionAsync(second, ct)).Message);
                }
                // token_expired 以外の 401・refresh 失敗・再試行後も 401 → サインアウトして再ログイン誘導
                // （状態不整合: IsSignedIn=true のまま失敗し続けるのを防ぐ）。
                _log.LogInformation("Forced sign-out after unrecoverable 401 (status {StatusCode}, code {Code}).", (int)first.StatusCode, err.Code);
                await auth.SignOutAsync();
                throw new OcrException("サインインが必要です。もう一度ログインしてください。");
            }
            throw new OcrException(err.Message);
        }
    }

    private async Task<HttpResponseMessage> SendWithAuthAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var token = await auth.GetAccessTokenAsync();
        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            _log.LogWarning(ex, "backend request failed (HttpRequestException, status {StatusCode}).", (int?)ex.StatusCode);
            throw new OcrException($"backend に接続できませんでした: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning(ex, "backend request timed out (TaskCanceledException).");
            throw new OcrException("リクエストがタイムアウトしました。");
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage resp, CancellationToken ct)
    {
        var value = await resp.Content.ReadFromJsonAsync<T>(ProxyJson.Options, ct);
        return value ?? throw new OcrException("サーバ応答の解析に失敗しました。");
    }
}
