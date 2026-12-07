using System.Collections.Concurrent;
using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版の設定ストア（回路ごとの in-memory）。ブラウザに OS セキュアストレージは無いため、
/// 機密値・非機密値とも プロセス内 Dictionary に保持する。ADR-0003 により OpenAI キーは
/// サーバ管理なので、クライアントに実質的な機密は保持しない。エディタ経路では Model 等の
/// 既定値読み取りに使われるのみ。Scoped（回路ごと）で登録する。
/// </summary>
public sealed class WebSecureSettingsStore : ISecureSettingsStore
{
    private readonly ConcurrentDictionary<string, string> _secure = new();
    private readonly ConcurrentDictionary<string, string> _plain = new();

    public bool UsingPlaintextFallback => false;

    public Task<string?> GetAsync(string key)
        => Task.FromResult(_secure.TryGetValue(key, out var v) ? v : null);

    public Task SetAsync(string key, string value)
    {
        _secure[key] = value;
        return Task.CompletedTask;
    }

    public void Remove(string key) => _secure.TryRemove(key, out _);

    public string GetString(string key, string defaultValue)
        => _plain.TryGetValue(key, out var v) ? v : defaultValue;

    public void SetString(string key, string value) => _plain[key] = value ?? string.Empty;

    public bool GetBool(string key, bool defaultValue)
        => _plain.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : defaultValue;

    public void SetBool(string key, bool value) => _plain[key] = value ? "true" : "false";

    public int GetInt(string key, int defaultValue)
        => _plain.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : defaultValue;

    public void SetInt(string key, int value) => _plain[key] = value.ToString();

    public void RemovePlain(string key) => _plain.TryRemove(key, out _);
}
