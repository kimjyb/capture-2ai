namespace Capture2AI.Backend;

/// <summary>
/// レート制限（旧 <c>ratelimit.py</c> 移植）。ユーザ sub 単位の分次/日次クォータ。
/// プロセス内インメモリ（固定ウィンドウ）。単一インスタンス前提（現行本番と同じ）。
/// </summary>
public sealed class RateLimiter(BackendOptions options)
{
    private sealed class Counter
    {
        public double MinuteWindowStart;
        public int MinuteCount;
        public double DayWindowStart;
        public int DayCount;
    }

    private readonly Dictionary<string, Counter> _counters = new();
    private readonly object _lock = new();

    private static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>(許可か, Retry-After秒)。超過時は false と待機秒。</summary>
    public (bool ok, int retryAfter) Check(string sub)
    {
        var now = Now();
        lock (_lock)
        {
            if (!_counters.TryGetValue(sub, out var c))
            {
                c = new Counter();
                _counters[sub] = c;
            }
            if (now - c.MinuteWindowStart >= 60)
            {
                c.MinuteWindowStart = now;
                c.MinuteCount = 0;
            }
            if (now - c.DayWindowStart >= 86400)
            {
                c.DayWindowStart = now;
                c.DayCount = 0;
            }
            if (c.MinuteCount >= options.RatePerMinute)
                return (false, Math.Max(1, (int)(60 - (now - c.MinuteWindowStart))));
            if (c.DayCount >= options.RatePerDay)
                return (false, Math.Max(1, (int)(86400 - (now - c.DayWindowStart))));
            c.MinuteCount++;
            c.DayCount++;
            return (true, 0);
        }
    }

    public int UsageToday(string sub)
    {
        var now = Now();
        lock (_lock)
        {
            if (!_counters.TryGetValue(sub, out var c))
                return 0;
            if (now - c.DayWindowStart >= 86400)
                return 0;
            return c.DayCount;
        }
    }
}
