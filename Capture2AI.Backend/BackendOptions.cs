using Microsoft.Extensions.Configuration;

namespace Capture2AI.Backend;

/// <summary>
/// backend 設定（旧 Python <c>config.py</c> の <c>Settings</c> 移植）。env/構成から読み取り、平文はログに出さない。
/// 環境変数名は旧 backend と同一（OPENAI_API_KEY / JWT_SECRET / ALLOWED_DOMAINS …）で互換を保つ。
/// </summary>
public sealed class BackendOptions
{
    // ADR §7.6: サーバが許可するモデルのみ返す（コスト統制）。
    public static readonly string[] DefaultAllowedModels = ["gpt-4o", "gpt-4o-mini", "gpt-4.1", "gpt-4.1-mini"];
    // ADR §7.5: SettingsService.SupportedLanguages の Code。
    public static readonly string[] SupportedLanguages =
        ["en", "ja", "zh-Hans", "ko", "th", "vi", "id", "ru", "zh-Hant-TW"];

    // --- Google OIDC ---
    public string GoogleClientId { get; init; } = "";
    public IReadOnlyList<string> GoogleAllowedAudiences { get; init; } = [];
    public string GoogleJwksUrl { get; init; } = "https://www.googleapis.com/oauth2/v3/certs";
    public IReadOnlyList<string> GoogleAllowedIss { get; init; } =
        ["accounts.google.com", "https://accounts.google.com"];
    public string AuthTestJwks { get; init; } = "";

    // --- backend アクセス JWT ---
    public string JwtAlg { get; init; } = "HS256";
    public string JwtSecret { get; init; } = "";
    public string JwtIssuer { get; init; } = "ctc-backend";
    public string JwtAudience { get; init; } = "ctc-client";
    public int AccessTtlSeconds { get; init; } = 900;            // 15分
    public int RefreshTtlSeconds { get; init; } = 30 * 24 * 3600; // 30日

    // --- OpenAI proxy ---
    public string OpenAiApiKey { get; init; } = "";
    public string OpenAiBaseUrl { get; init; } = "https://api.openai.com/v1";
    public bool OpenAiMock { get; init; }
    public string DefaultModel { get; init; } = "gpt-4o-mini";
    public IReadOnlyList<string> AllowedModels { get; init; } = DefaultAllowedModels;

    // --- rate limit ---
    public int RatePerMinute { get; init; } = 20;
    public int RatePerDay { get; init; } = 200;

    // --- 入力検証 ---
    public int MaxImageBytes { get; init; } = 10 * 1024 * 1024;
    public int MaxPromptChars { get; init; } = 2000;
    public int MaxTextChars { get; init; } = 20000;

    // --- DB / 暗号鍵 / 認可 ---
    public string DatabaseUrl { get; init; } = "sqlite:///./ctc_local.db";
    public string AppEncryptionKey { get; init; } = "";
    public IReadOnlyList<string> AllowedDomains { get; init; } = [];
    public IReadOnlyList<string> DisabledEmails { get; init; } = [];
    public IReadOnlyList<string> AdminEmails { get; init; } = [];
    public bool IsProduction { get; init; }

    /// <summary>
    /// AUTH_TEST_JWKS が設定されていればテスト鍵で検証（本番は未設定）。
    /// 多層防御: 本番(IS_PRODUCTION)では AuthTestJwks 自体を構成段階で空にするうえ、ここでも明示的に無効化する
    /// （env 1 つの誤設定で Google 署名検証が全面バイパスされるのを防ぐ）。
    /// </summary>
    public bool AuthTestMode => !IsProduction && !string.IsNullOrEmpty(AuthTestJwks);

    /// <summary>旧 backend と同一の環境変数名で構成から組み立てる。</summary>
    public static BackendOptions FromConfiguration(IConfiguration cfg, bool hostIsProduction = false)
    {
        // 本番フラグを先に確定し、dev/test 専用フィールド（AUTH_TEST_JWKS / OPENAI_MOCK）を本番では構造的に無効化する。
        // これにより、本番 env への誤設定（テスト鍵の混入・モック有効化）が認証/プロキシ動作に波及しない。
        // ASPNETCORE_ENVIRONMENT=Production と IS_PRODUCTION=true のどちらか一方でも立っていれば本番として扱う。
        var isProd = hostIsProduction || Bool(cfg, "IS_PRODUCTION", false);
        return new BackendOptions
        {
            GoogleClientId = Str(cfg, "GOOGLE_OAUTH_CLIENT_ID", ""),
            GoogleAllowedAudiences = Csv(cfg, "GOOGLE_ALLOWED_AUDIENCES"),
            GoogleJwksUrl = Str(cfg, "GOOGLE_JWKS_URL", "https://www.googleapis.com/oauth2/v3/certs"),
            GoogleAllowedIss = Csv(cfg, "GOOGLE_ALLOWED_ISS") is { Count: > 0 } iss
                ? iss
                : ["accounts.google.com", "https://accounts.google.com"],
            AuthTestJwks = isProd ? "" : Str(cfg, "AUTH_TEST_JWKS", ""),

            JwtAlg = Str(cfg, "JWT_ALG", "HS256"),
            JwtSecret = Str(cfg, "JWT_SECRET", ""),
            JwtIssuer = Str(cfg, "JWT_ISSUER", "ctc-backend"),
            JwtAudience = Str(cfg, "JWT_AUDIENCE", "ctc-client"),
            AccessTtlSeconds = Int(cfg, "ACCESS_TTL_SECONDS", 900),
            RefreshTtlSeconds = Int(cfg, "REFRESH_TTL_SECONDS", 30 * 24 * 3600),

            OpenAiApiKey = Str(cfg, "OPENAI_API_KEY", ""),
            OpenAiBaseUrl = Str(cfg, "OPENAI_BASE_URL", "https://api.openai.com/v1"),
            OpenAiMock = !isProd && Bool(cfg, "OPENAI_MOCK", false),
            DefaultModel = Str(cfg, "DEFAULT_MODEL", "gpt-4o-mini"),
            AllowedModels = Csv(cfg, "ALLOWED_MODELS") is { Count: > 0 } models ? models : DefaultAllowedModels,

            RatePerMinute = Int(cfg, "RATE_PER_MINUTE", 20),
            RatePerDay = Int(cfg, "RATE_PER_DAY", 200),

            MaxImageBytes = Int(cfg, "MAX_IMAGE_BYTES", 10 * 1024 * 1024),
            MaxPromptChars = Int(cfg, "MAX_PROMPT_CHARS", 2000),
            MaxTextChars = Int(cfg, "MAX_TEXT_CHARS", 20000),

            DatabaseUrl = Str(cfg, "DATABASE_URL", "sqlite:///./ctc_local.db"),
            AppEncryptionKey = Str(cfg, "APP_ENCRYPTION_KEY", ""),
            AllowedDomains = Csv(cfg, "ALLOWED_DOMAINS").Select(d => d.ToLowerInvariant()).ToList(),
            DisabledEmails = Csv(cfg, "DISABLED_EMAILS").Select(e => e.ToLowerInvariant()).ToList(),
            AdminEmails = Csv(cfg, "ADMIN_EMAILS").Select(e => e.ToLowerInvariant()).ToList(),
            IsProduction = isProd,
        };
    }

    /// <summary>
    /// HS256 でシークレット未設定なら起動時エラー。さらに .NET の HS256 は鍵長 256bit(32byte) 以上を要求するため
    /// （PyJWT には無い制約）、短い JWT_SECRET も起動時に弾く。リフレッシュは in-memory のため鍵更新＝再ログインで安全。
    /// </summary>
    public string EffectiveJwtSecret()
    {
        if (JwtAlg.ToUpperInvariant() == "HS256")
        {
            if (string.IsNullOrEmpty(JwtSecret))
                throw new InvalidOperationException("JWT_SECRET が未設定です（Secret から注入してください）。");
            if (System.Text.Encoding.UTF8.GetByteCount(JwtSecret) < 32)
                throw new InvalidOperationException("JWT_SECRET は HS256 のため 32 バイト以上が必要です。");
        }
        return JwtSecret;
    }

    /// <summary>app_config の Fernet 暗号鍵。本番で未設定なら起動拒否。設定済みなら形式も検証。</summary>
    public string EffectiveAppEncryptionKey()
    {
        if (IsProduction && string.IsNullOrEmpty(AppEncryptionKey))
            throw new InvalidOperationException("APP_ENCRYPTION_KEY が未設定です（Secret から注入してください）。");
        if (!string.IsNullOrEmpty(AppEncryptionKey))
            FernetCrypto.ValidateKey(AppEncryptionKey); // 不正フォーマットは InvalidOperationException
        return AppEncryptionKey;
    }

    /// <summary>本番は PostgreSQL 必須。SQLite 既定のまま本番起動を防ぐ（大文字小文字を区別しない）。</summary>
    public string EffectiveDatabaseUrl()
    {
        if (IsProduction && (string.IsNullOrEmpty(DatabaseUrl) || Data.DatabaseUrl.IsSqlite(DatabaseUrl)))
            throw new InvalidOperationException(
                "本番では DATABASE_URL に PostgreSQL を指定してください（SQLite 不可）。");
        return DatabaseUrl;
    }

    /// <summary>許可 Google OAuth audience 一覧。本番では未設定を禁止（他アプリ向け ID トークン混入防止）。</summary>
    public IReadOnlyList<string> EffectiveGoogleAudiences()
    {
        var allowed = GoogleAllowedAudiences.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        if (allowed.Count == 0 && !string.IsNullOrWhiteSpace(GoogleClientId))
            allowed.Add(GoogleClientId);
        if (IsProduction && allowed.Count == 0)
            throw new InvalidOperationException(
                "本番では GOOGLE_ALLOWED_AUDIENCES または GOOGLE_OAUTH_CLIENT_ID の設定が必須です。");
        return allowed;
    }

    /// <summary>本番環境で dev/test 専用バイパス環境変数が誤設定されていたら起動拒否する（fail-fast 多層防御）。</summary>
    public void ValidateProductionSafety(IConfiguration cfg)
    {
        if (!IsProduction)
            return;
        if (Bool(cfg, "CTC_DEV_AUTOLOGIN", false))
            throw new InvalidOperationException("本番環境では CTC_DEV_AUTOLOGIN を有効化できません。");
        if (Bool(cfg, "OPENAI_MOCK", false))
            throw new InvalidOperationException("本番環境では OPENAI_MOCK を有効化できません。");
        if (!string.IsNullOrWhiteSpace(cfg["AUTH_TEST_JWKS"]))
            throw new InvalidOperationException("本番環境では AUTH_TEST_JWKS を設定できません。");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CTC_DEV_ID_TOKEN"))
            || !string.IsNullOrWhiteSpace(cfg["Auth:DevIdToken"]))
            throw new InvalidOperationException("本番環境では開発用 ID トークン（CTC_DEV_ID_TOKEN / Auth:DevIdToken）を設定できません。");
    }

    // --- helpers ---
    private static string Str(IConfiguration cfg, string name, string fallback)
    {
        var v = cfg[name];
        return string.IsNullOrWhiteSpace(v) ? fallback : v;
    }

    private static int Int(IConfiguration cfg, string name, int fallback)
    {
        var v = cfg[name];
        return string.IsNullOrWhiteSpace(v) ? fallback : int.Parse(v);
    }

    private static bool Bool(IConfiguration cfg, string name, bool fallback)
    {
        var v = cfg[name];
        if (v is null) return fallback;
        return v.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";
    }

    private static List<string> Csv(IConfiguration cfg, string name)
    {
        var v = cfg[name];
        if (string.IsNullOrWhiteSpace(v)) return [];
        return v.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
    }
}
