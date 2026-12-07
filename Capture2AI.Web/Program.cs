using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Capture2AI.Backend;
using Capture2AI.Backend.Data;
using Capture2AI.Services;
using Capture2AI.Shared;
using Capture2AI.Shared.Abstractions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Localization;
using Capture2AI.Web.Components;
using Capture2AI.Web.Endpoints;
using Capture2AI.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

// --- 構造化ロギング（Serilog）: 未処理例外・起動失敗・各サービスの警告/エラーをローリングファイルへ出力する ---
// ログディレクトリは設定で差し替え可能（既定はコンテナ配置直下 /app/logs。コンテナ再作成で消える＝
// 永続化が要るなら volume マウントして Logging:File:Directory を指す）。既定をここに統一することで
// Serilog のファイルシンクと admin 画面の LogFileService が必ず同一ディレクトリを参照する。
var logDir = builder.Configuration["Logging:File:Directory"]
             ?? Environment.GetEnvironmentVariable("CTC_LOG_DIR")
             ?? Path.Combine(AppContext.BaseDirectory, "logs");
try
{
    Directory.CreateDirectory(logDir);
}
catch (Exception ex)
{
    // 書き込み不可でも起動は止めない（ファイルシンクが無効になるだけ。コンソールには残る）。
    Console.Error.WriteLine($"[startup] log directory '{logDir}' could not be created: {ex.Message}");
}

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .ReadFrom.Configuration(builder.Configuration)   // appsettings の "Serilog" セクションで上書き可
    .WriteTo.Console()                                // docker logs 互換（標準出力も維持）
    .WriteTo.File(
        Path.Combine(logDir, "ctc-web-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 7,                    // 512MB/Swap0・ディスク逼迫のため上限を絞る（最大 ~7日分）
        fileSizeLimitBytes: 16L * 1024 * 1024,
        rollOnFileSizeLimit: true)
    .CreateLogger();
builder.Host.UseSerilog();

// プロセス全体の最後の砦: 要求スコープ外（in-memory シングルトン・常駐サービス・fire-and-forget Task）の
// 例外を確実にファイルへ残す。機微値はメッセージに含めない方針（各サービス側で担保）。
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    Log.Fatal(e.ExceptionObject as Exception, "AppDomain unhandled exception (terminating={Terminating})", e.IsTerminating);
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    Log.Error(e.Exception, "unobserved task exception");
    e.SetObserved();
};

// 大きすぎる HTTP 本文を読み取り中に拒否（バッファ後検査によるメモリ枯渇対策）。
// /ocr の最大画像(10MB)+base64+JSON に余裕を見て 15MB。画像エディタの大きな base64 は
// SignalR ハブ経由（HTTP 本文ではない）ため、この上限の影響を受けない。
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 15L * 1024 * 1024);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    // 画像エディタは exportPngBase64 / cropExport / commitImageLayer で大きな base64 を JS→.NET で返す。
    // 既定の SignalR 受信上限(32KB)では超過するため上限を拡張する。
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 32 * 1024 * 1024);

// 本番フラグを統一判定（ASPNETCORE_ENVIRONMENT=Production と IS_PRODUCTION=true のいずれか一方でも本番扱い）。
var isProd = builder.Environment.IsProduction()
             || string.Equals(builder.Configuration["IS_PRODUCTION"], "true", StringComparison.OrdinalIgnoreCase);

// Cookie 認証（段階6b）: Google 認可後に sid(claim) を持つ Cookie を発行し、回路へプリンシパルを供給する。
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "ctc_auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        // 本番(HTTPS, Caddy 終端)では常に Secure を強制。dev(http://localhost)は Cookie を発行できるよう SameAsRequest。
        options.Cookie.SecurePolicy = isProd
            ? CookieSecurePolicy.Always
            : CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
        options.LoginPath = "/login";
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

// i18n: 共有 RCL(Capture2AI.Shared) の Resources/AppStrings.*.resx を IStringLocalizer で参照する。
// 中立(AppStrings.resx)＝日本語。サポートカルチャーは AppLanguages.CultureCodes（ja/en/zh-Hans/...）。
builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");

// 未認証の /auth/google・/auth/refresh への濫用（外向き Google 検証を増幅させる DoS）を per-IP で抑制する。
// UseForwardedHeaders の後で評価されるため RemoteIpAddress は実クライアント IP（Caddy ではなく）になる。
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});

// dev 専用: 実 Google なしのワンクリック・サインイン（CTC_DEV_AUTOLOGIN=true）。旧 mint_id_token を置換。
if (!isProd
    && string.Equals(builder.Configuration["CTC_DEV_AUTOLOGIN"], "true", StringComparison.OrdinalIgnoreCase))
{
    var devAud = builder.Configuration["GOOGLE_ALLOWED_AUDIENCES"];
    if (string.IsNullOrWhiteSpace(devAud) && string.IsNullOrWhiteSpace(builder.Configuration["GOOGLE_OAUTH_CLIENT_ID"]))
    {
        devAud = "ctc-dev";
        builder.Configuration["GOOGLE_ALLOWED_AUDIENCES"] = devAud;
    }
    var dev = DevGoogleIdentity.Create(devAud);
    builder.Configuration["AUTH_TEST_JWKS"] = dev.JwksJson;     // GoogleIdTokenVerifier がテスト鍵で検証
    Environment.SetEnvironmentVariable("CTC_DEV_ID_TOKEN", dev.IdToken); // WebGoogleSignIn が dev fast-path で使用
}

// --- 旧 Python backend を in-process 化（Capture2AI.Backend）---
// env/構成（OPENAI_API_KEY / JWT_SECRET / APP_ENCRYPTION_KEY / DATABASE_URL / ALLOWED_DOMAINS …）を
// 旧 backend と同一名で読む。起動時に機微設定を検証し、本番の未設定/不正を弾く。
var backendOptions = BackendOptions.FromConfiguration(builder.Configuration, hostIsProduction: builder.Environment.IsProduction());
string backendDbUrl;
try
{
    backendOptions.ValidateProductionSafety(builder.Configuration); // 本番で dev/mock/test 鍵の誤設定を起動拒否
    backendOptions.EffectiveJwtSecret();          // HS256 シークレット必須
    backendOptions.EffectiveAppEncryptionKey();   // 本番は Fernet 鍵必須＋形式検証
    backendOptions.EffectiveGoogleAudiences();    // 本番は Google OAuth audience 必須
    backendDbUrl = backendOptions.EffectiveDatabaseUrl(); // 本番は PostgreSQL 必須
}
catch (Exception ex)
{
    // 本番で最も起きやすい起動失敗（JWT_SECRET/APP_ENCRYPTION_KEY 未設定・本番 SQLite 等）。
    // 構造化ログへ残してから fail-fast（機微値は例外メッセージに含まれない）。
    Log.Fatal(ex, "invalid backend configuration at startup");
    Log.CloseAndFlush();
    throw;
}
builder.Services.AddSingleton(backendOptions);
builder.Services.AddHttpClient();             // IHttpClientFactory（Google JWKS / OpenAI 用）
builder.Services.AddDbContext<Capture2AIDbContext>(o =>
{
    if (DatabaseUrl.IsSqlite(backendDbUrl))
        o.UseSqlite(DatabaseUrl.ToSqliteConnectionString(backendDbUrl));
    else
        o.UseNpgsql(DatabaseUrl.ToNpgsqlConnectionString(backendDbUrl));
});
builder.Services.AddSingleton<FernetCrypto>();
builder.Services.AddSingleton<AccessJwtService>();
builder.Services.AddSingleton<RefreshTokenStore>();   // in-memory（プロセス内シングルトン）
builder.Services.AddSingleton<Capture2AI.Backend.RateLimiter>();         // in-memory（per-user クォータ。ASP.NET の per-IP リミッタとは別物）
builder.Services.AddSingleton<GoogleIdTokenVerifier>(); // JWKS キャッシュを保持
builder.Services.AddSingleton<OpenAiClient>();          // DB キー 60s キャッシュを保持
builder.Services.AddScoped<UserService>();             // DbContext 依存
builder.Services.AddScoped<AppConfigService>();        // DbContext 依存

// 段階6 (ADR-0003, 案1): 認証 + OCR/翻訳 + admin を「自プロセスの API」へループバックで呼ぶ。
// Blazor Server は回路(ユーザー)ごとに Scoped 登録し、ユーザー間で状態(トークン)が漏れないようにする。
builder.Services.AddSingleton<IClientConfig, WebClientConfig>();
builder.Services.AddSingleton(sp =>
{
    var cfg = sp.GetRequiredService<IClientConfig>();
    var baseUrl = cfg.BackendBaseUrl;
    if (string.IsNullOrWhiteSpace(baseUrl))
        baseUrl = LoopbackBaseUrl(sp); // 空 = 自プロセス（実リッスンアドレスを補完）
    return new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(120) };
});
builder.Services.AddSingleton<WebSessionStore>();   // sid → backend TokenSet（サーバ側保管）
builder.Services.AddSingleton<OAuthFlowStore>();    // state → PKCE verifier（認可フロー一時状態）
builder.Services.AddScoped<ITokenStore, WebTokenStore>();
builder.Services.AddScoped<IGoogleSignIn, WebGoogleSignIn>();
builder.Services.AddScoped<BackendAuthClient>();
builder.Services.AddScoped<IAuthStateService, AuthStateService>();
builder.Services.AddScoped<IOcrBackend, ProxyBackend>();
builder.Services.AddScoped<BackendAdminClient>();

// 段階6（Web 画像エディタ移植）: エディタとその依存グラフ（CaptureWorkflowService 経由）を Web 用に解決する。
// IJSRuntime 依存サービス（画像/テキストクリップボード）や CaptureWorkflowService は回路ごとの Scoped。
// 画像の画面間受け渡しは Scoped だとページ遷移で失われる（ページ単位インタラクティブ＝遷移ごとに別スコープ）ため、
// アプリ全体 1 つの WebEditorImageStore(Singleton) にトークンで格納し URL クエリで運ぶ（take-once＋期限/件数上限）。
builder.Services.AddSingleton<WebEditorImageStore>();
// メモリ自動最適化（常駐）: 512MB/Swap 0 コンテナで OOM を避けるため、逼迫時に画像ストア縮小＋LOH 圧縮 GC を行う。
builder.Services.AddHostedService<MemoryOptimizer>();
builder.Services.AddScoped<IImageClipboardService, WebImageClipboardService>();
builder.Services.AddScoped<ITextClipboard, WebTextClipboard>();
builder.Services.AddScoped<IImageThumbnailer, WebImageThumbnailer>();
builder.Services.AddScoped<IAppDataPaths, WebAppDataPaths>();
builder.Services.AddScoped<ISecureSettingsStore, WebSecureSettingsStore>();
builder.Services.AddScoped<IScreenCaptureService, WebScreenCaptureService>();
builder.Services.AddScoped<IClipboardMonitor, WebClipboardMonitor>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<HistoryService>();
builder.Services.AddScoped<CaptureWorkflowService>();

// admin 画面のログ一覧/ダウンロードが参照するサービス。Serilog と同一ディレクトリを共有する。
builder.Services.AddSingleton(sp => new LogFileService(logDir, sp.GetRequiredService<ILogger<LogFileService>>()));

// Blazor 回路のライフサイクル/接続断をログへ残す（リコネクト系不具合の診断用）。
builder.Services.AddScoped<CircuitHandler, LoggingCircuitHandler>();
// 本番では回路の例外詳細をブラウザへ漏らさない（サーバ側ログには完全なスタックが残る）。
builder.Services.Configure<CircuitOptions>(o => o.DetailedErrors = builder.Environment.IsDevelopment());

var app = builder.Build();

// dev/新規 DB（SQLite）のみ自動生成。本番(PostgreSQL)は Alembic 作成済テーブルをそのまま使う（EF は生成しない）。
if (DatabaseUrl.IsSqlite(backendDbUrl))
{
    try
    {
        using var dbScope = app.Services.CreateScope();
        dbScope.ServiceProvider.GetRequiredService<Capture2AIDbContext>().Database.EnsureCreated();
    }
    catch (Exception ex)
    {
        Log.Fatal(ex, "failed to initialize SQLite database at startup");
        Log.CloseAndFlush();
        throw;
    }
}

// リバースプロキシ(Caddy)が HTTPS を終端し http で転送するため、X-Forwarded-Proto/For を信頼して
// Request.Scheme を https に復元する（OAuth redirect_uri を https で生成するために必須）。
// 任意の外部 IP からの X-Forwarded-* 偽装を防ぐため、ループバックとプライベート空間(Docker/LAN)のみ信頼する。
var forwardedOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1,
};
forwardedOptions.KnownIPNetworks.Clear();
forwardedOptions.KnownProxies.Clear();
forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("127.0.0.0"), 8));
forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("10.0.0.0"), 8));
forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("172.16.0.0"), 12));
forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("192.168.0.0"), 16));
forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.IPv6Loopback, 128));
forwardedOptions.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("fc00::"), 7));
app.UseForwardedHeaders(forwardedOptions);

// セキュリティヘッダー（多層防御）: クリックジャッキング / MIME スニッフィング / Referer 経由トークン漏洩 /
// 外部スクリプト注入をアプリ層でも抑止する。OnStarting で適用し、Antiforgery 等が付与する X-Frame-Options と重複しないようにする。
app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() =>
    {
        var headers = ctx.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), display-capture=(self)";
        headers["Content-Security-Policy"] =
            "default-src 'self'; " +
            "script-src 'self' 'unsafe-inline'; " +
            "style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data: blob:; " +
            "font-src 'self' data:; " +
            "connect-src 'self' ws: wss:; " +
            "object-src 'none'; " +
            "base-uri 'self'; " +
            "frame-ancestors 'none'; " +
            "form-action 'self'";
        return Task.CompletedTask;
    });
    await next();
});

if (isProd)
{
    app.UseHsts();
}

// HTTP リクエストの要約（メソッド/パス/ステータス/所要時間）を1行で記録する。本文・トークンは出力しない。
// UseForwardedHeaders の後に置くことで実クライアント IP（Caddy ではなく）が反映される。
app.UseSerilogRequestLogging();

// i18n: クッキー(/Culture/Set で発行)＞クエリ＞Accept-Language の順でカルチャーを解決し、未一致は ja。
// 認証やコンポーネント描画より前に置き、回路のスレッドカルチャーを確定させる。
var localizationOptions = new RequestLocalizationOptions()
    .SetDefaultCulture(AppLanguages.DefaultCulture)
    .AddSupportedCultures(AppLanguages.CultureCodes)
    .AddSupportedUICultures(AppLanguages.CultureCodes);
app.UseRequestLocalization(localizationOptions);

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseRateLimiter();

const string OAuthNonceCookieName = "ctc_oauth_nonce";

// --- Google OAuth エンドポイント（段階6b。認可コード+PKCE+ブラウザ紐付け nonce Cookie。dev トークン fast-path 付き）---
app.MapGet("/signin-google", async (
    HttpContext ctx, IConfiguration cfg, OAuthFlowStore flows, BackendAuthClient authClient,
    WebSessionStore sessions, RefreshTokenStore refreshStore, IGoogleSignIn dev, ILoggerFactory loggerFactory) =>
{
    ctx.Response.Headers.CacheControl = "no-store, no-cache";
    var log = loggerFactory.CreateLogger("ctc.auth");
    try
    {
        var clientId = cfg["Auth:Google:ClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
        {
            // dev fast-path: Google クライアント未設定なら開発用 ID トークンで直接サインイン（実 Google 不要）。
            // 本番では絶対に発火させない（多層防御: 本来 prod は ClientId 設定済みで此処に来ない）。
            if (!isProd)
            {
                string? devToken = null;
                try { devToken = await dev.GetIdTokenAsync(); }
                catch (Exception ex) { log.LogDebug(ex, "dev id token unavailable"); /* 無ければ下で案内 */ }
                if (!string.IsNullOrWhiteSpace(devToken))
                {
                    await CompleteSignIn(ctx, authClient, sessions, refreshStore, devToken);
                    return Results.Redirect("/");
                }
            }
            return Results.Redirect("/login?error=not_configured");
        }

        var verifier = WebGoogleOAuth.NewVerifier();
        var state = WebGoogleOAuth.NewState();
        var browserNonce = WebGoogleOAuth.NewState();
        flows.Put(state, verifier, browserNonce);
        ctx.Response.Cookies.Append(OAuthNonceCookieName, browserNonce, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = isProd,
            Path = "/signin-google/callback",
            MaxAge = TimeSpan.FromMinutes(10),
        });
        var redirectUri = $"{ctx.Request.Scheme}://{ctx.Request.Host}/signin-google/callback";
        return Results.Redirect(WebGoogleOAuth.BuildAuthUrl(clientId, redirectUri, WebGoogleOAuth.Challenge(verifier), state));
    }
    catch (Exception ex)
    {
        // backend 不通・dev サインイン失敗などで 500 にせず、ログインへ穏当に戻す（トークンは出力しない）。
        log.LogWarning(ex, "sign-in initiation failed");
        return Results.Redirect("/login?error=exchange");
    }
}).RequireRateLimiting("auth");

app.MapGet("/signin-google/callback", async (
    HttpContext ctx, IConfiguration cfg, OAuthFlowStore flows, BackendAuthClient authClient,
    WebSessionStore sessions, RefreshTokenStore refreshStore, ILoggerFactory loggerFactory, string? code, string? state, string? error) =>
{
    ctx.Response.Headers.CacheControl = "no-store, no-cache";
    var browserNonce = ctx.Request.Cookies[OAuthNonceCookieName];
    ctx.Response.Cookies.Delete(OAuthNonceCookieName, new CookieOptions { Path = "/signin-google/callback" });

    if (!string.IsNullOrEmpty(error))
        return Results.Redirect("/login?error=cancelled");
    if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state) || !flows.TryTake(state, browserNonce, out var verifier))
        return Results.Redirect("/login?error=state");

    var clientId = cfg["Auth:Google:ClientId"];
    if (string.IsNullOrWhiteSpace(clientId))
        return Results.Redirect("/login?error=not_configured");

    var redirectUri = $"{ctx.Request.Scheme}://{ctx.Request.Host}/signin-google/callback";
    try
    {
        var idToken = await WebGoogleOAuth.ExchangeCodeForIdTokenAsync(
            code, verifier, redirectUri, clientId, cfg["Auth:Google:ClientSecret"]);
        await CompleteSignIn(ctx, authClient, sessions, refreshStore, idToken);
        return Results.Redirect("/");
    }
    catch (Exception ex)
    {
        // トークン交換/サインインの失敗（コード/秘密値は出力しない）。詳細をログへ残しログインへ戻す。
        loggerFactory.CreateLogger("ctc.auth").LogWarning(ex, "google code exchange / sign-in failed");
        return Results.Redirect("/login?error=exchange");
    }
}).RequireRateLimiting("auth");

// i18n: UI 表示言語をクッキーへ保存して再読込（Blazor Server はカルチャーを回路接続時に確定するため、
// 反映には全ページ再読込が必要）。設定ページ／ナビ／ログイン画面の言語切替がここへ遷移する。
app.MapGet("/Culture/Set", (HttpContext ctx, string? culture, string? redirectUri) =>
{
    var normalized = AppLanguages.Normalize(culture);
    // オープンリダイレクト防止: 自サイト内の絶対パスのみ許可（//host・/\host・制御文字は拒否）。
    var target = IsSafeLocalRedirect(redirectUri) ? redirectUri! : "/";
    ctx.Response.Cookies.Append(
        CookieRequestCultureProvider.DefaultCookieName,
        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(normalized)),
        new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            HttpOnly = true,
            IsEssential = true,
            Path = "/",
            SameSite = SameSiteMode.Lax,
            Secure = isProd,
        });
    return Results.LocalRedirect(target);
});

// サインアウトは CSRF 防止のため POST + Antiforgery 検証必須。サーバ側セッションと refresh token family を即時失効する。
app.MapPost("/signout", async (
    HttpContext ctx, IAntiforgery antiforgery, WebSessionStore sessions, RefreshTokenStore refreshStore, ILoggerFactory loggerFactory) =>
{
    try
    {
        await antiforgery.ValidateRequestAsync(ctx);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest();
    }

    var sid = ctx.User.FindFirst("ctc_sid")?.Value;
    if (sid is not null)
    {
        var removed = sessions.TakeAndRemove(sid);
        if (removed is not null)
            refreshStore.RevokeByRaw(removed.RefreshToken);
    }
    try
    {
        await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
    catch (Exception ex)
    {
        // Cookie 失効に失敗してもサーバ側セッションは既に破棄済み。ログだけ残してログインへ。
        loggerFactory.CreateLogger("ctc.auth").LogWarning(ex, "sign-out cookie removal failed");
    }
    return Results.Redirect("/login");
});

// --- admin 専用: サーバログのダウンロード（Cookie 認証＋DB で admin をライブ確認）---
// 一覧は Admin ページがサーバ側で LogFileService から直接取得する。ここはブラウザがファイル本体を
// 取得するためのストリーム配信のみ。ファイル名は LogFileService が厳格検証（パストラバーサル/別ディレクトリ/
// シンボリックリンク/非 .log を拒否）。認可は Cookie の ctc_sub からユーザを引き当て、DB の IsAdmin を都度確認する。
app.MapGet("/admin/logs/download", async (
    HttpContext ctx, string? file, LogFileService logs, UserService users, ILoggerFactory loggerFactory) =>
{
    ctx.Response.Headers.CacheControl = "no-store, no-cache";
    var sub = ctx.User.FindFirst("ctc_sub")?.Value;
    var user = sub is null ? null : await users.GetBySubAsync(sub);
    if (user is null || !user.IsAdmin)
        return Results.Forbid();

    var stream = logs.OpenForDownload(file);
    if (stream is null)
        return Results.NotFound();
    var safeName = Path.GetFileName(file!);
    loggerFactory.CreateLogger("ctc.audit").LogInformation("admin {AdminSub} downloaded server log {File}", user.Sub, safeName);
    // Results.File は送信後にストリームを破棄する。ダウンロード名は検証済みの末端ファイル名のみ。
    return Results.File(stream, "text/plain; charset=utf-8", safeName);
}).RequireAuthorization();

// 旧 Python backend(/auth/* /me /ocr /analyze /translate /models /admin/* /healthz) を in-process で公開。
// デスクトップ(MAUI) と Web 自身（ループバック）が共用する。
app.MapBackendApi();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// プロセス全体の最終ハンドラ: ホスト稼働中の致命的例外をファイルへ残し、終了前にシンクを必ずフラッシュする
// （Swap 0 で OOM kill されうるため、CloseAndFlush で最後のログ行をディスクへ落とす確度を上げる）。
try
{
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "host terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}
return;

// Backend:BaseUrl 未設定時、自プロセスの実リッスンアドレスから http のループバック URL を組み立てる。
// HttpClient は初回利用（最初の回路リクエスト＝サーバ起動後）に生成されるためアドレスは解決済み。
static string LoopbackBaseUrl(IServiceProvider sp)
{
    var server = sp.GetRequiredService<IServer>();
    var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
    var pick = addresses.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
               ?? addresses.FirstOrDefault();
    if (string.IsNullOrEmpty(pick))
        return "http://localhost:8080";
    // ワイルドカードホストは localhost に正規化（コンテナ内ループバック）。
    return pick.Replace("[::]", "localhost").Replace("0.0.0.0", "localhost").Replace("+", "localhost");
}

static bool IsSafeLocalRedirect(string? redirectUri)
{
    if (string.IsNullOrWhiteSpace(redirectUri) || !redirectUri.StartsWith('/'))
        return false;
    if (redirectUri.StartsWith("//", StringComparison.Ordinal) || redirectUri.StartsWith("/\\", StringComparison.Ordinal))
        return false;
    foreach (var ch in redirectUri)
    {
        if (ch == '\\' || char.IsControl(ch))
            return false;
    }
    return true;
}

// backend /auth/google で自前 JWT を取得し、サーバ側に保管して Cookie(sid) を発行する。
static async Task CompleteSignIn(
    HttpContext ctx, BackendAuthClient authClient, WebSessionStore sessions, RefreshTokenStore refreshStore, string idToken)
{
    // 再ログイン時は既存セッションと refresh token family を破棄してセッション固定化を防ぐ。
    var oldSid = ctx.User.FindFirst("ctc_sid")?.Value;
    if (oldSid is not null)
    {
        var oldTokens = sessions.TakeAndRemove(oldSid);
        if (oldTokens is not null)
            refreshStore.RevokeByRaw(oldTokens.RefreshToken);
    }

    var resp = await authClient.SignInWithGoogleAsync(idToken);
    var sid = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    sessions.Set(sid, new TokenSet(resp.AccessToken, resp.RefreshToken));
    var claims = new List<Claim>
    {
        new("ctc_sid", sid),
        new("ctc_sub", resp.User.Sub),   // admin ログDLエンドポイントが DB で IsAdmin をライブ確認する際の照合キー
        new(ClaimTypes.Name, resp.User.Email),
    };
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
}

// WebApplicationFactory<Program>（統合テスト）からエントリポイントを参照可能にする。
public partial class Program;
