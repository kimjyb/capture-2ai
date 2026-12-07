using Capture2AI.Shared.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// <see cref="IAuthStateService"/> の共通実装（Shared）。BackendAuthClient + ITokenStore + IGoogleSignIn を束ねる。
/// ID トークン取得のみ IGoogleSignIn でプラットフォーム差を吸収する（MAUI=OAuth / Web=OIDC）。
/// </summary>
public sealed class AuthStateService(
    BackendAuthClient auth, ITokenStore store, IGoogleSignIn googleSignIn,
    ILogger<AuthStateService>? logger = null) : IAuthStateService
{
    private readonly ILogger<AuthStateService> _log = logger ?? NullLogger<AuthStateService>.Instance;
    private readonly object _lock = new();
    private TokenSet? _tokens;
    private Task<bool>? _refreshing;

    public bool IsSignedIn { get; private set; }
    public bool IsAdmin { get; private set; }
    public UserDto? CurrentUser { get; private set; }
    public EntitlementsDto? Entitlements { get; private set; }
    public event Action? StateChanged;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        // すでにこのセッションでサインイン済みなら何もしない。本メソッドはページ遷移ごとに呼ばれるため、
        // 毎回ストアを読み直すと、セキュア保存が使えない環境（ad-hoc 署名の Mac Catalyst では
        // キーチェーン保存が失敗し SaveAsync=false）でメモリ上の有効なサインイン状態を誤って破棄してしまう。
        if (IsSignedIn)
            return;
        _tokens = await store.GetAsync();
        if (_tokens is null)
        {
            SetSignedOut();
            return;
        }
        if (!await TryLoadMeAsync(cancellationToken))
        {
            // access 失効等 → refresh して再試行。失敗時は RefreshAsync 内でサインアウト。
            if (await RefreshAsync(cancellationToken))
                await TryLoadMeAsync(cancellationToken);
        }
    }

    public async Task SignInWithGoogleAsync(CancellationToken cancellationToken = default)
    {
        var idToken = await googleSignIn.GetIdTokenAsync(cancellationToken);
        await SignInWithIdTokenAsync(idToken, cancellationToken);
    }

    public async Task SignInWithIdTokenAsync(string idToken, CancellationToken cancellationToken = default)
    {
        var resp = await auth.SignInWithGoogleAsync(idToken, cancellationToken);
        _tokens = new TokenSet(resp.AccessToken, resp.RefreshToken);
        if (!await store.SaveAsync(_tokens))
            _log.LogWarning("Token save failed (secure storage unavailable); session persists in memory only and re-login is required after app restart.");
        CurrentUser = resp.User;
        Entitlements = resp.Entitlements;
        IsAdmin = resp.IsAdmin;
        IsSignedIn = true;
        RaiseChanged();
    }

    public async Task SignOutAsync()
    {
        _tokens = null;
        await store.ClearAsync();
        SetSignedOut();
    }

    public Task<string?> GetAccessTokenAsync() => Task.FromResult(_tokens?.AccessToken);

    public Task<bool> RefreshAsync(CancellationToken cancellationToken = default)
    {
        // single-flight: 同時呼び出しは同一 Task を共有し /auth/refresh を 1 回に集約する（§9.3-4）。
        lock (_lock)
        {
            _refreshing ??= DoRefreshAsync(cancellationToken);
            return _refreshing;
        }
    }

    private async Task<bool> DoRefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            var refreshToken = _tokens?.RefreshToken;
            if (string.IsNullOrEmpty(refreshToken))
            {
                _log.LogInformation("Forced sign-out: no refresh token available.");
                await SignOutAsync();
                return false;
            }
            try
            {
                var resp = await auth.RefreshAsync(refreshToken, cancellationToken);
                _tokens = new TokenSet(resp.AccessToken, resp.RefreshToken);
                await store.SaveAsync(_tokens);
                return true;
            }
            catch (BackendApiException ex)
                when (ex.Code is "invalid_refresh_token" or "not_entitled" or "unauthorized")
            {
                // 再ログインが必要なエラーはサインアウト（再試行しない）。
                _log.LogWarning(ex, "Refresh rejected (code {Code}); forcing sign-out.", ex.Code);
                await SignOutAsync();
                return false;
            }
        }
        finally
        {
            lock (_lock)
            {
                _refreshing = null;
            }
        }
    }

    private async Task<bool> TryLoadMeAsync(CancellationToken cancellationToken)
    {
        var accessToken = _tokens?.AccessToken;
        if (string.IsNullOrEmpty(accessToken))
            return false;
        try
        {
            var me = await auth.GetMeAsync(accessToken, cancellationToken);
            CurrentUser = me.User;
            Entitlements = me.Entitlements;
            IsAdmin = me.IsAdmin;
            IsSignedIn = true;
            RaiseChanged();
            return true;
        }
        catch (BackendApiException ex)
        {
            _log.LogWarning(ex, "Failed to load /me (code {Code}).", ex.Code);
            return false;
        }
    }

    private void SetSignedOut()
    {
        IsSignedIn = false;
        IsAdmin = false;
        CurrentUser = null;
        Entitlements = null;
        RaiseChanged();
    }

    private void RaiseChanged() => StateChanged?.Invoke();
}
