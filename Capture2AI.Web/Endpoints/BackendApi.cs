using Capture2AI.Backend;
using Capture2AI.Services; // Shared の wire DTO（ProxyContracts）

namespace Capture2AI.Web.Endpoints;

/// <summary>
/// 旧 Python backend(<c>main.py</c>) の HTTP API を Web 内に in-process で再実装した Minimal API 群。
/// レスポンス/リクエストは Shared の <see cref="ProxyJson"/> DTO と**完全一致**（camelCase）させ、
/// デスクトップ(MAUI ProxyBackend/BackendAuthClient)が BaseUrl を変えるだけで継続動作できるようにする。
/// エラーは <c>{ error: { code, message, retryable } }</c> エンベロープ（§7.7）へ正規化する。
/// </summary>
public static class BackendApi
{
    public static void MapBackendApi(this WebApplication app)
    {
        // API はデスクトップ(非ブラウザ)が JSON を POST する。antiforgery トークンは送らないため
        // グループ単位で antiforgery を無効化する（Blazor フォームには影響しない）。
        var api = app.MapGroup("").DisableAntiforgery();

        // §7.1 POST /auth/google
        api.MapPost("/auth/google", (HttpContext ctx, AuthGoogleRequest body,
            GoogleIdTokenVerifier google, UserService users, AccessJwtService jwt, RefreshTokenStore refresh) =>
            Guard(ctx, async () =>
            {
                if (body is null || string.IsNullOrWhiteSpace(body.IdToken))
                    throw ApiException.InvalidIdToken();
                var claims = google.Verify(body.IdToken); // 失敗時 401/403
                var user = await users.UpsertFromGoogleAsync(claims.Sub, claims.Email, claims.Name);
                var (access, ttl) = jwt.IssueAccess(user.Sub, user.Email, user.Name);
                var refreshToken = refresh.Issue(user.Sub, user.Email, user.Name);
                return Ok(new AuthGoogleResponse(
                    access, "Bearer", ttl, refreshToken,
                    new UserDto(user.Sub, user.Email, user.Name),
                    new EntitlementsDto(user.OcrEnabled, user.TranslateEnabled),
                    user.IsAdmin));
            })).RequireRateLimiting("auth");

        // §7.2 POST /auth/refresh
        api.MapPost("/auth/refresh", (HttpContext ctx, AuthRefreshRequest body,
            RefreshTokenStore refresh, UserService users, AccessJwtService jwt) =>
            Guard(ctx, async () =>
            {
                if (body is null || string.IsNullOrWhiteSpace(body.RefreshToken))
                    throw ApiException.InvalidRefreshToken();
                var (newRaw, rec) = refresh.Rotate(body.RefreshToken); // 失敗時 401 invalid_refresh_token
                // 剥奪即時反映: rec.Sub から DB ユーザを再ロードし entitlement を再評価する。
                var user = await users.GetBySubAsync(rec.Sub);
                if (user is null || !users.IsEntitled(user.Email))
                    throw ApiException.NotEntitled();
                var (access, ttl) = jwt.IssueAccess(user.Sub, user.Email, user.Name);
                return Ok(new AuthRefreshResponse(access, "Bearer", ttl, newRaw));
            })).RequireRateLimiting("auth");

        // §7.3 GET /me
        api.MapGet("/me", (HttpContext ctx, AccessJwtService jwt, UserService users, RateLimiter rate, BackendOptions opt) =>
            Guard(ctx, async () =>
            {
                var claims = RequireAccess(ctx, jwt);
                // source of truth は DB。claims.Sub→DB 再照会で最新 email/name/entitlement を反映。
                var user = await users.GetBySubAsync(claims.Sub);
                var email = user?.Email ?? claims.Email;
                var name = user?.Name ?? claims.Name;
                var ocrEnabled = users.IsEntitled(email);
                return Ok(new MeResponse(
                    new UserDto(claims.Sub, email, name),
                    new EntitlementsDto(ocrEnabled, ocrEnabled),
                    new UsageDto(rate.UsageToday(claims.Sub), opt.RatePerDay),
                    user?.IsAdmin ?? false));
            }));

        // §7.4 POST /ocr
        api.MapPost("/ocr", (HttpContext ctx, OcrJsonRequest body,
            AccessJwtService jwt, UserService users, RateLimiter rate, OpenAiClient openai, BackendOptions opt) =>
            Guard(ctx, async () =>
            {
                var claims = RequireAccess(ctx, jwt);
                await RequireEntitledAsync(claims, users);
                EnforceRate(claims.Sub, rate);
                var (bytes, model, prompt) = ReadImage(body.ImageBase64, body.Model, body.AdditionalPrompt, opt);
                var text = await openai.OcrAsync(bytes, model, prompt);
                return Ok(new OcrResponse(text, model));
            }));

        // POST /analyze（画像→Markdown 詳細分析。/ocr をミラー）
        api.MapPost("/analyze", (HttpContext ctx, AnalyzeJsonRequest body,
            AccessJwtService jwt, UserService users, RateLimiter rate, OpenAiClient openai, BackendOptions opt) =>
            Guard(ctx, async () =>
            {
                var claims = RequireAccess(ctx, jwt);
                await RequireEntitledAsync(claims, users);
                EnforceRate(claims.Sub, rate);
                var (bytes, model, prompt) = ReadImage(body.ImageBase64, body.Model, body.AdditionalPrompt, opt);
                var markdown = await openai.AnalyzeAsync(bytes, model, prompt);
                return Ok(new AnalyzeResponse(markdown, model));
            }));

        // §7.5 POST /translate
        api.MapPost("/translate", (HttpContext ctx, TranslateRequest body,
            AccessJwtService jwt, UserService users, RateLimiter rate, OpenAiClient openai, BackendOptions opt) =>
            Guard(ctx, async () =>
            {
                var claims = RequireAccess(ctx, jwt);
                await RequireEntitledAsync(claims, users);
                EnforceRate(claims.Sub, rate);
                if (body is null || body.Text is null)
                    throw ApiException.BadRequest();
                if (body.Text.Length > opt.MaxTextChars)
                    throw ApiException.TextTooLarge();
                var text = ImageValidation.SanitizeText(body.Text);
                var target = body.TargetLanguage is not null && BackendOptions.SupportedLanguages.Contains(body.TargetLanguage)
                    ? body.TargetLanguage
                    : "en";
                var result = await openai.TranslateAsync(text, target);
                return Ok(new TranslateResponse(result, target));
            }));

        // §7.6 GET /models
        api.MapGet("/models", (HttpContext ctx, AccessJwtService jwt, BackendOptions opt) =>
            Guard(ctx, () =>
            {
                RequireAccess(ctx, jwt);
                return Task.FromResult(Ok(new ModelsResponse(opt.AllowedModels.ToList(), opt.DefaultModel)));
            }));

        // --- 管理者 API（ADR-0003 §3.3, §3.4）---
        api.MapGet("/admin/users", (HttpContext ctx, AccessJwtService jwt, UserService users) =>
            Guard(ctx, async () =>
            {
                await RequireAdminAsync(ctx, jwt, users);
                var list = await users.ListUsersAsync();
                return Ok(new AdminUsersResponse(list.Select(ToAdminDto).ToList()));
            }));

        api.MapPost("/admin/users/{sub}/admin", (HttpContext ctx, string sub, SetAdminRequest body,
            AccessJwtService jwt, UserService users) =>
            Guard(ctx, async () =>
            {
                var admin = await RequireAdminAsync(ctx, jwt, users);
                var target = await users.GetBySubAsync(sub);
                if (target is null)
                    throw ApiException.UserNotFound();
                if (target.IsAdmin == body.IsAdmin)
                    return Ok(ToAdminDto(target)); // 同状態は冪等
                if (body.IsAdmin == false)
                {
                    // 降格時の安全則: 最後の admin 保護 → 自己降格禁止。
                    if (await users.CountAdminsAsync() <= 1)
                        throw ApiException.LastAdminProtected();
                    if (sub == admin.Sub)
                        throw ApiException.SelfDemotionForbidden();
                }
                var updated = await users.SetAdminAsync(sub, body.IsAdmin);
                if (updated is null)
                    throw ApiException.UserNotFound();
                ctx.RequestServices.GetService<ILoggerFactory>()?
                    .CreateLogger("ctc.audit")
                    .LogInformation("admin {AdminSub} changed IsAdmin={IsAdmin} for user {TargetSub}", admin.Sub, body.IsAdmin, sub);
                return Ok(ToAdminDto(updated));
            }));

        api.MapPost("/admin/config", (HttpContext ctx, ConfigSetRequest body,
            AccessJwtService jwt, UserService users, AppConfigService appConfig, OpenAiClient openai) =>
            Guard(ctx, async () =>
            {
                var admin = await RequireAdminAsync(ctx, jwt, users);
                if (body is null || !IsValidConfigKey(body.Key))
                    throw ApiException.BadRequest("設定キーの形式が不正です。");
                if (body.Value is not null && body.Value.Length > 4096)
                    throw ApiException.TextTooLarge();
                await appConfig.SetAsync(body.Key, body.Value, encrypt: true);
                if (string.Equals(body.Key, OpenAiClient.OpenAiApiKeyConfig, StringComparison.Ordinal))
                    openai.InvalidateApiKeyCache();
                ctx.RequestServices.GetService<ILoggerFactory>()?
                    .CreateLogger("ctc.audit")
                    .LogInformation("admin {AdminSub} updated config key {Key} (cleared={Cleared})",
                        admin.Sub, body.Key, string.IsNullOrEmpty(body.Value));
                return Results.Json(new { status = "ok" }, ProxyJson.Options);
            }));

        api.MapGet("/admin/config", (HttpContext ctx, AccessJwtService jwt, UserService users, AppConfigService appConfig) =>
            Guard(ctx, async () =>
            {
                await RequireAdminAsync(ctx, jwt, users);
                return Ok(new ConfigKeysResponse(await appConfig.KeysAsync()));
            }));

        // ヘルスチェック（認証不要・本文を持たない）
        api.MapGet("/healthz", () => Results.Json(new { status = "ok" }, ProxyJson.Options));
    }

    // --- helpers ---
    private static IResult Ok<T>(T value) => Results.Json(value, ProxyJson.Options);

    private static async Task<IResult> Guard(HttpContext ctx, Func<Task<IResult>> fn)
    {
        // 認証トークン・OCR/翻訳結果・管理情報をプロキシ/ブラウザにキャッシュさせない。
        ctx.Response.Headers.CacheControl = "no-store, no-cache";
        ctx.Response.Headers.Pragma = "no-cache";
        try
        {
            return await fn();
        }
        catch (ApiException ex)
        {
            if (ex.RetryAfter is int ra)
                ctx.Response.Headers["Retry-After"] = ra.ToString();
            return Results.Json(
                new ApiErrorEnvelope(new ApiErrorBody(ex.Code, ex.Message, ex.Retryable)),
                ProxyJson.Options, statusCode: ex.HttpStatus);
        }
        catch (Exception ex)
        {
            // 未処理例外は種別のみログ（本文/トークンは出さない）。詳細は Development でのみメッセージに含める。
            ctx.RequestServices.GetService<ILoggerFactory>()?
                .CreateLogger("ctc.backend").LogError(ex, "unhandled error in backend API");
            var err = ApiException.InternalError();
            var message = ctx.RequestServices.GetService<IHostEnvironment>()?.IsDevelopment() == true
                ? $"{err.Message} [{ex.GetType().Name}: {ex.Message}]"
                : err.Message;
            return Results.Json(
                new ApiErrorEnvelope(new ApiErrorBody(err.Code, message, err.Retryable)),
                ProxyJson.Options, statusCode: err.HttpStatus);
        }
    }

    private static AccessClaims RequireAccess(HttpContext ctx, AccessJwtService jwt)
    {
        var auth = ctx.Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(auth) || !auth.StartsWith("Bearer ", StringComparison.Ordinal))
            throw ApiException.Unauthorized();
        var token = auth["Bearer ".Length..].Trim();
        if (string.IsNullOrEmpty(token))
            throw ApiException.Unauthorized();
        return jwt.VerifyAccess(token); // 期限切れは token_expired
    }

    private static async Task RequireEntitledAsync(AccessClaims claims, UserService users)
    {
        // claims.Sub→DB 再照会で最新 email を取り entitlement を評価（剥奪即時反映）。
        var user = await users.GetBySubAsync(claims.Sub);
        var email = user?.Email ?? claims.Email;
        if (!users.IsEntitled(email))
            throw ApiException.NotEntitled();
    }

    private static void EnforceRate(string sub, RateLimiter rate)
    {
        var (ok, retry) = rate.Check(sub);
        if (!ok)
            throw ApiException.RateLimited(retry);
    }

    private static async Task<BackendUser> RequireAdminAsync(HttpContext ctx, AccessJwtService jwt, UserService users)
    {
        var claims = RequireAccess(ctx, jwt);
        var user = await users.GetBySubAsync(claims.Sub);
        if (user is null || !user.IsAdmin)
            throw ApiException.ForbiddenAdmin();
        return user;
    }

    private static AdminUserDto ToAdminDto(BackendUser u) => new(u.Sub, u.Email, u.Name, u.IsAdmin);

    /// <summary>方式A=JSON 画像入力の共通処理（旧 <c>_read_image_request</c> 相当）。モデル正規化＋サイズ/プロンプト検証。</summary>
    private static (byte[] bytes, string model, string? prompt) ReadImage(
        string? imageBase64, string? requestedModel, string? additionalPrompt, BackendOptions opt)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
            throw ApiException.BadRequest();
        // base64 長から概算サイズで早期 413（デコード前のメモリ保護、long でオーバーフロー防止）。
        var approx = ((long)imageBase64.Length * 3L) / 4L;
        if (approx > opt.MaxImageBytes)
            throw ApiException.ImageTooLarge();

        byte[] bytes;
        try
        {
            bytes = ImageValidation.DecodePngBase64(imageBase64);
        }
        catch (FormatException ex) when (ex.Message == "not_png")
        {
            throw ApiException.BadRequest("画像は PNG 形式のみ対応しています。");
        }
        catch (FormatException)
        {
            throw ApiException.BadRequest();
        }
        if (bytes.Length > opt.MaxImageBytes)
            throw ApiException.ImageTooLarge();

        var model = (requestedModel ?? "").Trim();
        if (model.Length == 0)
            model = opt.DefaultModel;
        // モデルはサーバ許可リストに限定（§7.6 / §8-6）。
        if (!opt.AllowedModels.Contains(model))
            model = opt.DefaultModel;

        string? prompt = additionalPrompt;
        if (prompt is not null)
        {
            if (prompt.Length > opt.MaxPromptChars)
                throw ApiException.TextTooLarge();
            prompt = ImageValidation.SanitizeText(prompt);
        }
        return (bytes, model, prompt);
    }

    private static bool IsValidConfigKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128)
            return false;
        foreach (var c in key)
        {
            if (!(char.IsLetterOrDigit(c) || c is ':' or '_' or '-' or '.'))
                return false;
        }
        return true;
    }
}
