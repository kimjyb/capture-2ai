using System.Collections.Concurrent;
using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Web.Services;

/// <summary>
/// サーバ側のトークン保管（段階6b）。Cookie の sid(claim) をキーに backend の TokenSet を保持する。
/// Blazor Server の回路は HttpOnly Cookie を直接書けない（refresh 時の更新は回路から行う）ため、
/// トークン本体はサーバ側のこのストアに置き、Cookie には不透明な sid のみを入れる。
/// Singleton。TTL/件数上限付き（512MB コンテナでの無制限メモリ増加を防止）。
/// </summary>
public sealed class WebSessionStore
{
    private sealed record Entry(TokenSet Tokens, DateTimeOffset LastAccessedUtc);

    private static readonly TimeSpan Ttl = TimeSpan.FromDays(14);
    private const int MaxEntries = 4096;
    private readonly ConcurrentDictionary<string, Entry> _byId = new();

    public TokenSet? Get(string sid)
    {
        if (string.IsNullOrEmpty(sid) || !_byId.TryGetValue(sid, out var entry))
            return null;
        var now = DateTimeOffset.UtcNow;
        if (now - entry.LastAccessedUtc > Ttl)
        {
            _byId.TryRemove(sid, out _);
            return null;
        }
        _byId[sid] = entry with { LastAccessedUtc = now };
        return entry.Tokens;
    }

    public void Set(string sid, TokenSet tokens)
    {
        if (string.IsNullOrEmpty(sid))
            return;
        EvictIfNeeded();
        _byId[sid] = new Entry(tokens, DateTimeOffset.UtcNow);
    }

    public void Remove(string sid) => _byId.TryRemove(sid, out _);

    /// <summary>セッションを削除し、保持していた TokenSet を返す（サインアウト時の refresh token 失効用）。</summary>
    public TokenSet? TakeAndRemove(string sid)
        => !string.IsNullOrEmpty(sid) && _byId.TryRemove(sid, out var entry) ? entry.Tokens : null;

    private void EvictIfNeeded()
    {
        if (_byId.Count < MaxEntries / 2)
            return;
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _byId)
        {
            if (now - kv.Value.LastAccessedUtc > Ttl)
                _byId.TryRemove(kv.Key, out _);
        }
        if (_byId.Count >= MaxEntries)
        {
            foreach (var kv in _byId.OrderBy(k => k.Value.LastAccessedUtc).Take(_byId.Count - MaxEntries + 1))
                _byId.TryRemove(kv.Key, out _);
        }
    }
}
