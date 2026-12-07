using System.Net.Http.Json;
using System.Text.Json;

namespace Capture2AI.Services;

// backend(ADR-0001 §7) の JSON 契約に対応する DTO（段階5 / 実装計画 M4-T1）。
// プロパティは C# 慣習の PascalCase。シリアライズは Web 既定(camelCase + 読み取り大小無視)で
// backend の camelCase フィールドと一致させる。

/// <summary>backend との JSON 入出力に使う共通シリアライズ設定（camelCase）。</summary>
public static class ProxyJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

// --- 認証 ---
public sealed record AuthGoogleRequest(string IdToken);

public sealed record AuthGoogleResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string RefreshToken,
    UserDto User,
    EntitlementsDto Entitlements,
    bool IsAdmin = false);

public sealed record AuthRefreshRequest(string RefreshToken);

public sealed record AuthRefreshResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string RefreshToken);

public sealed record MeResponse(UserDto User, EntitlementsDto Entitlements, UsageDto Usage, bool IsAdmin = false);

public sealed record UserDto(string Sub, string Email, string Name);

public sealed record EntitlementsDto(bool OcrEnabled, bool TranslateEnabled);

public sealed record UsageDto(int OcrCallsToday, int DailyLimit);

// --- OCR / 分析 / 翻訳 / モデル（M5 の ProxyBackend が使用）---
public sealed record OcrJsonRequest(string ImageBase64, string? Model = null, string? AdditionalPrompt = null);

public sealed record OcrResponse(string Text, string Model);

public sealed record AnalyzeJsonRequest(string ImageBase64, string? Model = null, string? AdditionalPrompt = null);

public sealed record AnalyzeResponse(string Markdown, string Model);

public sealed record TranslateRequest(string Text, string TargetLanguage);

public sealed record TranslateResponse(string TranslatedText, string TargetLanguage);

public sealed record ModelsResponse(IReadOnlyList<string> Models, string Default);

// --- admin（段階6 / Web 管理画面が使用。backend /admin/* と対応）---
public sealed record AdminUserDto(string Sub, string Email, string Name, bool IsAdmin);

public sealed record AdminUsersResponse(IReadOnlyList<AdminUserDto> Users);

public sealed record SetAdminRequest(bool IsAdmin);

public sealed record ConfigSetRequest(string Key, string Value);

public sealed record ConfigKeysResponse(IReadOnlyList<string> Keys);

// --- エラーエンベロープ（§7.7）---
public sealed record ApiErrorEnvelope(ApiErrorBody? Error);

public sealed record ApiErrorBody(string Code, string Message, bool Retryable);

/// <summary>backend のエラーエンベロープ(§7.7)を表す例外。HTTP ステータスでなく code で分岐する。</summary>
public sealed class BackendApiException(int status, string code, string message, bool retryable)
    : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
}

/// <summary>非 2xx 応答を共通エンベロープ(§7.7)から <see cref="BackendApiException"/> へ正規化する共通ヘルパ。</summary>
internal static class BackendErrors
{
    public static async Task<BackendApiException> ToExceptionAsync(
        HttpResponseMessage resp, CancellationToken cancellationToken)
    {
        var status = (int)resp.StatusCode;
        try
        {
            var env = await resp.Content.ReadFromJsonAsync<ApiErrorEnvelope>(ProxyJson.Options, cancellationToken);
            if (env?.Error is { } e)
                return new BackendApiException(status, e.Code, e.Message, e.Retryable);
        }
        catch
        {
            // 非 JSON 応答（プロキシ層の生エラー等）はフォールバックへ。
        }
        return new BackendApiException(status, "unknown", "サーバでエラーが発生しました。", retryable: false);
    }
}
