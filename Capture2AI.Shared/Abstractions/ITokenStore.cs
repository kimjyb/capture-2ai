namespace Capture2AI.Shared.Abstractions;

/// <summary>backend 認証トークン（access は短命、refresh は永続用）。</summary>
public sealed record TokenSet(string AccessToken, string RefreshToken);

/// <summary>
/// 認証トークンの保管を抽象化する（段階5 / ADR-0003 §3.8）。
/// <para>
/// MAUI=<c>SecureStorage</c> のみ（平文フォールバック禁止）。Web=サーバ側保護ストア。
/// セキュア保存が使えない場合は保存せず <see cref="SaveAsync"/> が <c>false</c> を返し、再ログインを促す。
/// </para>
/// </summary>
public interface ITokenStore
{
    /// <summary>保管済みトークンを返す。未保存/不完全なら <c>null</c>。</summary>
    Task<TokenSet?> GetAsync();

    /// <summary>保存に成功したら <c>true</c>。セキュア保存が使えなければ保存せず <c>false</c>（=要再ログイン）。</summary>
    Task<bool> SaveAsync(TokenSet tokens);

    /// <summary>保管済みトークンを削除する。</summary>
    Task ClearAsync();
}
