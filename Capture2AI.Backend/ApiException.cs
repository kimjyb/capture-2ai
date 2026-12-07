namespace Capture2AI.Backend;

/// <summary>
/// 全エンドポイント共通のエラー（旧 Python <c>errors.py</c> の <c>ApiError</c> 移植）。
/// code 毎に HTTP / 日本語メッセージ / retryable を固定。Web 層が <c>{ error: { code, message, retryable } }</c>
/// エンベロープへ変換する。メッセージは旧 backend と一字一句一致（クライアントの OcrException 互換）。
/// </summary>
public sealed class ApiException(int httpStatus, string code, string message, bool retryable = false, int? retryAfter = null)
    : Exception(message)
{
    public int HttpStatus { get; } = httpStatus;
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
    public int? RetryAfter { get; } = retryAfter; // 429 用 Retry-After（秒）

    // ADR §7.7 のマッピング表を厳密に再現。
    public static ApiException BadRequest(string message = "リクエストが不正です。") => new(400, "bad_request", message);
    public static ApiException Unauthorized(string message = "サインインの有効期限が切れました。") => new(401, "unauthorized", message);
    public static ApiException TokenExpired() => new(401, "token_expired", "サインインの有効期限が切れました。");
    public static ApiException InvalidIdToken() => new(401, "invalid_id_token", "サインインに失敗しました。もう一度お試しください。");
    public static ApiException InvalidRefreshToken() => new(401, "invalid_refresh_token", "再ログインが必要です。");
    public static ApiException EmailUnverified() => new(403, "email_unverified", "メールアドレスが未確認のため利用できません。");
    public static ApiException NotEntitled() => new(403, "not_entitled", "この機能は現在ご利用いただけません。");
    public static ApiException ForbiddenAdmin() => new(403, "forbidden", "管理者権限が必要です。");
    public static ApiException SelfDemotionForbidden() => new(400, "self_demotion", "自分自身の管理者権限は変更できません。");
    public static ApiException LastAdminProtected() => new(409, "last_admin", "最後の管理者は降格できません。");
    public static ApiException UserNotFound() => new(404, "user_not_found", "対象のユーザーが見つかりません。");
    public static ApiException ImageTooLarge() => new(413, "image_too_large", "画像が大きすぎます。範囲を狭めて再試行してください。", retryable: true);
    public static ApiException TextTooLarge() => new(413, "text_too_large", "テキストが大きすぎます。範囲を狭めて再試行してください。", retryable: true);
    public static ApiException ResultTruncated() => new(422, "result_truncated", "認識結果が出力上限に達して途中で切れました。範囲を狭めて再試行してください。", retryable: true);
    public static ApiException ContentFiltered() => new(422, "content_filtered", "コンテンツフィルタによりブロックされました。別の範囲で再試行してください。", retryable: true);
    public static ApiException EmptyTranslation() => new(422, "empty_translation", "翻訳結果が空でした。");
    public static ApiException RateLimited(int retryAfter) => new(429, "rate_limited", "リクエストが多すぎます。しばらく待って再試行してください。", retryable: true, retryAfter: retryAfter);
    public static ApiException UpstreamError() => new(502, "upstream_error", "サーバでエラーが発生しました。しばらく待って再試行してください。", retryable: true);
    public static ApiException InternalError() => new(500, "internal", "サーバでエラーが発生しました。しばらく待って再試行してください。", retryable: true);
}
