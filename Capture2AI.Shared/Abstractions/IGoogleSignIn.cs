namespace Capture2AI.Shared.Abstractions;

/// <summary>
/// Google サインインの ID トークン取得をプラットフォーム別に抽象化する（段階5 / ADR-0003 §3.9）。
/// MAUI=システムブラウザ OAuth（M5b）、Web=OIDC（M6）。取得した ID トークンを backend の /auth/google へ渡す。
/// </summary>
public interface IGoogleSignIn
{
    /// <summary>Google サインインを実行し、検証用の ID トークンを返す。キャンセル/失敗時は例外。</summary>
    Task<string> GetIdTokenAsync(CancellationToken cancellationToken = default);
}
