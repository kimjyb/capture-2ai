using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Backend;

/// <summary>ローテーション後に返すリフレッシュレコード（sub/email/name と family）。</summary>
public sealed record RefreshRecord(string FamilyId, string Sub, string Email, string Name);

/// <summary>
/// リフレッシュトークン（旧 <c>security.py</c> の RefreshStore 移植）。ハッシュ保存・ローテーション・
/// 再利用検知(family 失効)。プロセス内インメモリ（現行本番と同じ＝切替時は一度だけ再ログイン）。
/// </summary>
public sealed class RefreshTokenStore(BackendOptions options, ILogger<RefreshTokenStore>? logger = null)
{
    private readonly ILogger<RefreshTokenStore> _log = logger ?? NullLogger<RefreshTokenStore>.Instance;

    private sealed class Entry
    {
        public required string FamilyId;
        public required string Sub;
        public required string Email;
        public required string Name;
        public double ExpiresAt;
        public bool Used;
    }

    private const int MaxEntries = 10_000;
    private readonly Dictionary<string, Entry> _byHash = new();
    private readonly HashSet<string> _revokedFamilies = [];
    private readonly object _lock = new();

    private static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    private static string Hash(string raw)
        => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));

    private static string NewRaw()
        => FernetCrypto.Base64UrlEncode(RandomNumberGenerator.GetBytes(48)).TrimEnd('=');

    public string Issue(string sub, string email, string name, string? familyId = null)
    {
        var raw = NewRaw();
        var entry = new Entry
        {
            FamilyId = familyId ?? Guid.NewGuid().ToString("N"),
            Sub = sub,
            Email = email,
            Name = name,
            ExpiresAt = Now() + options.RefreshTtlSeconds,
        };
        lock (_lock)
        {
            PruneExpiredLocked(Now());
            _byHash[Hash(raw)] = entry;
        }
        return raw;
    }

    /// <summary>
    /// 提示トークンを検証し、ローテーション後の新トークンとレコードを返す。
    /// 失効/期限切れ/未知 → <c>invalid_refresh_token</c>。再利用検知(used 済み再提示)→ family 全体失効。
    /// </summary>
    public (string newRaw, RefreshRecord record) Rotate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw ApiException.InvalidRefreshToken();
        var tokenHash = Hash(raw);
        var now = Now();
        lock (_lock)
        {
            if (!_byHash.TryGetValue(tokenHash, out var rec))
                throw ApiException.InvalidRefreshToken();
            if (_revokedFamilies.Contains(rec.FamilyId))
                throw ApiException.InvalidRefreshToken();
            if (rec.ExpiresAt < now)
                throw ApiException.InvalidRefreshToken();
            if (rec.Used)
            {
                // 再利用検知: family 全体を失効（盗用対策）。
                _revokedFamilies.Add(rec.FamilyId);
                _log.LogWarning("refresh token reuse detected; revoking family {FamilyId} for sub {Sub}", rec.FamilyId, rec.Sub);
                throw ApiException.InvalidRefreshToken();
            }
            rec.Used = true;
            var newRaw = NewRaw();
            var newRec = new Entry
            {
                FamilyId = rec.FamilyId,
                Sub = rec.Sub,
                Email = rec.Email,
                Name = rec.Name,
                ExpiresAt = now + options.RefreshTtlSeconds,
            };
            PruneExpiredLocked(now);
            _byHash[Hash(newRaw)] = newRec;
            return (newRaw, new RefreshRecord(rec.FamilyId, rec.Sub, rec.Email, rec.Name));
        }
    }

    public void RevokeFamily(string familyId)
    {
        if (string.IsNullOrWhiteSpace(familyId))
            return;
        lock (_lock)
            _revokedFamilies.Add(familyId);
    }

    /// <summary>生のリフレッシュトークンから該当 family を特定して失効させる（サインアウト時の即時無効化用）。</summary>
    public void RevokeByRaw(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;
        var tokenHash = Hash(raw);
        lock (_lock)
        {
            if (_byHash.TryGetValue(tokenHash, out var rec))
                _revokedFamilies.Add(rec.FamilyId);
        }
    }

    private void PruneExpiredLocked(double now)
    {
        if (_byHash.Count < MaxEntries / 2)
            return;
        var expiredKeys = new List<string>();
        foreach (var kv in _byHash)
        {
            if (kv.Value.ExpiresAt < now)
                expiredKeys.Add(kv.Key);
        }
        foreach (var k in expiredKeys)
            _byHash.Remove(k);

        // 期限切れ掃除後も上限を超過していれば最古エントリから間引く（512MB コンテナでのメモリ枯渇防止）。
        if (_byHash.Count >= MaxEntries)
        {
            var overflow = _byHash.OrderBy(kv => kv.Value.ExpiresAt).Take(_byHash.Count - MaxEntries + 1).Select(kv => kv.Key).ToList();
            foreach (var k in overflow)
                _byHash.Remove(k);
        }
        if (_revokedFamilies.Count > MaxEntries)
        {
            var activeFamilies = new HashSet<string>(_byHash.Values.Select(v => v.FamilyId));
            _revokedFamilies.IntersectWith(activeFamilies);
        }
    }
}
