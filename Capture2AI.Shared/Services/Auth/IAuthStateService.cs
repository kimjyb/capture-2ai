namespace Capture2AI.Services;

/// <summary>
/// クライアントの認証状態を一元管理する（段階5 / M4-T4）。MAUI=Singleton / Web=Scoped で登録。
/// single-flight refresh を所有し、ProxyBackend は 401 時にこの RefreshAsync を呼ぶ。
/// </summary>
public interface IAuthStateService
{
    bool IsSignedIn { get; }
    bool IsAdmin { get; }
    UserDto? CurrentUser { get; }
    EntitlementsDto? Entitlements { get; }

    /// <summary>認証状態が変化したとき発火（UI 再描画用）。</summary>
    event Action? StateChanged;

    /// <summary>起動時: 保管トークンから /me で状態を復元する（失効時は refresh→再試行）。</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Google サインイン（IGoogleSignIn で ID トークン取得 → /auth/google）。</summary>
    Task SignInWithGoogleAsync(CancellationToken cancellationToken = default);

    /// <summary>取得済みの Google ID トークンでサインイン（/auth/google）。テスト/Web からも使う。</summary>
    Task SignInWithIdTokenAsync(string idToken, CancellationToken cancellationToken = default);

    Task SignOutAsync();

    /// <summary>現在の access トークンを返す（refresh はしない。無ければ null）。</summary>
    Task<string?> GetAccessTokenAsync();

    /// <summary>access を更新する。同時呼び出しは single-flight で 1 回に集約。成功=true。</summary>
    Task<bool> RefreshAsync(CancellationToken cancellationToken = default);
}
