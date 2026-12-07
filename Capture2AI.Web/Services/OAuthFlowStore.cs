using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Capture2AI.Web.Services;

/// <summary>
/// OAuth 認可フローの一時状態（段階6b）。state → (PKCE code_verifier, ブラウザ紐付け nonce) を短時間保持し、
/// コールバックで照合・回収する。Singleton。10 分で失効・件数上限あり（メモリ枯渇対策）。
/// </summary>
public sealed class OAuthFlowStore
{
    private sealed record Entry(string Verifier, string BrowserNonce, DateTimeOffset At);

    private readonly ConcurrentDictionary<string, Entry> _flows = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
    private const int MaxEntries = 1024;

    public void Put(string state, string verifier, string browserNonce)
    {
        EvictExpiredAndOverflow();
        _flows[state] = new Entry(verifier, browserNonce, DateTimeOffset.UtcNow);
    }

    public bool TryTake(string state, string? browserNonce, out string verifier)
    {
        verifier = "";
        if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(browserNonce))
            return false;
        if (!_flows.TryRemove(state, out var entry))
            return false;
        if (DateTimeOffset.UtcNow - entry.At > Ttl)
            return false;

        // Login CSRF 対策: 認可開始時のブラウザに付与した HttpOnly Cookie と定数時間比較で照合する。
        var expected = Encoding.UTF8.GetBytes(entry.BrowserNonce);
        var actual = Encoding.UTF8.GetBytes(browserNonce);
        if (expected.Length != actual.Length || !CryptographicOperations.FixedTimeEquals(expected, actual))
            return false;

        verifier = entry.Verifier;
        return true;
    }

    private void EvictExpiredAndOverflow()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _flows)
        {
            if (now - kv.Value.At > Ttl)
                _flows.TryRemove(kv.Key, out _);
        }
        if (_flows.Count >= MaxEntries)
        {
            foreach (var kv in _flows.OrderBy(k => k.Value.At).Take(_flows.Count - MaxEntries + 1))
                _flows.TryRemove(kv.Key, out _);
        }
    }
}
