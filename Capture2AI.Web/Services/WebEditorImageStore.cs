using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版の画像受け渡しストア（Singleton）。ページ遷移をまたいで PNG を受け渡すために使う。
/// Blazor Server の「ページ単位インタラクティブ＋静的ルーター」構成では Scoped サービスは
/// ナビゲーションをまたいで持続しない（遷移ごとに別サーキット/スコープになりうる）ため、
/// アプリ全体で 1 つの Singleton に CSPRNG 256bit トークン＋所有者 sub 紐付けで格納し、
/// トークンを URL クエリ(?img=/?ocr=)で運んで受け取り側が取り出す。
/// take-once（取り出すと破棄）＋ 所有者照合（IDOR 防止）＋ 期限/件数上限で安全性とメモリを両立する。
/// </summary>
public sealed class WebEditorImageStore
{
    private sealed record Entry(byte[] Png, string? OwnerSub, DateTimeOffset CreatedAt);

    private readonly ConcurrentDictionary<string, Entry> _items = new();
    private const int MaxEntries = 64;
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(15);

    /// <summary>PNG を格納し、CSPRNG 256bit の取り出し用トークンを返す。</summary>
    public string Put(byte[] png, string? ownerSub = null)
    {
        ArgumentNullException.ThrowIfNull(png);
        Evict();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _items[token] = new Entry(png, string.IsNullOrWhiteSpace(ownerSub) ? null : ownerSub, DateTimeOffset.UtcNow);
        return token;
    }

    /// <summary>
    /// トークンに対応する PNG を取り出して破棄する。無い／期限切れ／所有者不一致なら null。
    /// 所有者不一致の場合はエントリを破棄しない（他者によるトークン指定 DoS を防止）。
    /// </summary>
    public byte[]? Take(string? token, string? ownerSub = null)
    {
        if (string.IsNullOrEmpty(token))
            return null;
        if (!_items.TryGetValue(token, out var e))
            return null;
        if (DateTimeOffset.UtcNow - e.CreatedAt > Ttl)
        {
            _items.TryRemove(token, out _);
            return null;
        }
        if (!IsOwnerMatch(e.OwnerSub, ownerSub))
            return null;
        return _items.TryRemove(token, out var removed) ? removed.Png : null;
    }

    /// <summary>取り出さずに存在確認する（編集画面の初期表示判定に使う）。所有者不一致は false。</summary>
    public bool Has(string? token, string? ownerSub = null)
        => !string.IsNullOrEmpty(token)
           && _items.TryGetValue(token, out var e)
           && DateTimeOffset.UtcNow - e.CreatedAt <= Ttl
           && IsOwnerMatch(e.OwnerSub, ownerSub);

    private static bool IsOwnerMatch(string? storedOwner, string? callerOwner)
        => storedOwner is null || string.Equals(storedOwner, callerOwner, StringComparison.Ordinal);

    // 期限切れエントリと件数超過分を掃除する。
    private void Evict()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _items)
            if (now - kv.Value.CreatedAt > Ttl)
                _items.TryRemove(kv.Key, out _);

        if (_items.Count >= MaxEntries)
            foreach (var kv in _items.OrderBy(k => k.Value.CreatedAt).Take(_items.Count - MaxEntries + 1))
                _items.TryRemove(kv.Key, out _);
    }

    /// <summary>期限切れエントリを掃除して削除件数を返す（メモリ最適化サービスが定期実行）。</summary>
    public int EvictExpired()
    {
        var now = DateTimeOffset.UtcNow;
        var removed = 0;
        foreach (var kv in _items)
            if (now - kv.Value.CreatedAt > Ttl && _items.TryRemove(kv.Key, out _))
                removed++;
        return removed;
    }

    /// <summary>メモリ逼迫時に、新しい keep 件だけ残して古いものを破棄する。破棄件数を返す。</summary>
    public int TrimToNewest(int keep)
    {
        var removed = 0;
        foreach (var kv in _items.OrderByDescending(k => k.Value.CreatedAt).Skip(Math.Max(0, keep)))
            if (_items.TryRemove(kv.Key, out _))
                removed++;
        return removed;
    }

    /// <summary>現在の保持件数と概算バイト数（最適化判断／ログ用）。</summary>
    public (int Count, long Bytes) Stats()
    {
        var count = 0;
        long bytes = 0;
        foreach (var kv in _items)
        {
            count++;
            bytes += kv.Value.Png.Length;
        }
        return (count, bytes);
    }
}
