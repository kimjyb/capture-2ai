using Capture2AI.Shared.Abstractions;
using Microsoft.AspNetCore.Components.Authorization;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版のトークン保管（段階6b）。Cookie 認証の sid(claim) をキーに <see cref="WebSessionStore"/> から
/// backend の TokenSet を読み書きする。回路(ユーザー)ごとに Scoped。
/// sid は <see cref="AuthenticationStateProvider"/>（Blazor Server が Cookie プリンシパルを回路へ供給）から取得する。
/// </summary>
public sealed class WebTokenStore(WebSessionStore sessions, AuthenticationStateProvider authState) : ITokenStore
{
    private async Task<string?> SidAsync()
    {
        var state = await authState.GetAuthenticationStateAsync();
        return state.User.FindFirst("ctc_sid")?.Value;
    }

    public async Task<TokenSet?> GetAsync()
    {
        var sid = await SidAsync();
        return sid is null ? null : sessions.Get(sid);
    }

    public async Task<bool> SaveAsync(TokenSet tokens)
    {
        var sid = await SidAsync();
        if (sid is null)
            return false;
        sessions.Set(sid, tokens);
        return true;
    }

    public async Task ClearAsync()
    {
        var sid = await SidAsync();
        if (sid is not null)
            sessions.Remove(sid);
    }
}
