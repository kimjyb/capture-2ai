namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// 画面上の矩形領域（物理ピクセル座標・マルチモニタの負座標にも対応）。
/// </summary>
public sealed record ScreenRegion(int X, int Y, int Width, int Height)
{
    public bool IsValid => Width > 0 && Height > 0;

    public string FormatDisplay() => $"X:{X}, Y:{Y} ({Width} × {Height} px)";
}

/// <summary>
/// 指定矩形から取得した未圧縮 BGRA32 スナップショット（画面変化検知と遅延 PNG エンコードに使用）。
/// </summary>
public sealed class RegionPixelSnapshot
{
    public int Width { get; }
    public int Height { get; }
    public byte[] BgraPixels { get; }

    public RegionPixelSnapshot(int width, int height, byte[] bgraPixels)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));
        ArgumentNullException.ThrowIfNull(bgraPixels);
        if (bgraPixels.Length < width * height * 4)
            throw new ArgumentException("BGRA buffer is smaller than width * height * 4.", nameof(bgraPixels));

        Width = width;
        Height = height;
        BgraPixels = bgraPixels;
    }
}

/// <summary>随時分析タブの永続化設定。</summary>
public sealed class LiveAnalysisTabConfig
{
    public const int DefaultMinIntervalSeconds = 10;
    public const int MinAllowedIntervalSeconds = 1;
    public const int MaxAllowedIntervalSeconds = 86400;
    public const int MaxTitleLength = 80;
    public const string DefaultPrompt = "この画面の内容を読み取り、変化点や重要な情報を簡潔に Markdown 形式で分析してください。";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public ScreenRegion? Region { get; set; }
    public string Prompt { get; set; } = DefaultPrompt;
    public int MinIntervalSeconds { get; set; } = DefaultMinIntervalSeconds;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public static int ClampInterval(int seconds) =>
        Math.Clamp(seconds, MinAllowedIntervalSeconds, MaxAllowedIntervalSeconds);

    public static string NormalizeTitle(string? title, string fallback)
    {
        if (string.IsNullOrWhiteSpace(title))
            return fallback;
        var trimmed = title.Trim();
        return trimmed.Length > MaxTitleLength ? trimmed[..MaxTitleLength] : trimmed;
    }

    public LiveAnalysisTabConfig Clone() => new()
    {
        Id = Id,
        Title = Title,
        SortOrder = SortOrder,
        Region = Region is null ? null : Region with { },
        Prompt = Prompt,
        MinIntervalSeconds = MinIntervalSeconds,
        CreatedAtUtc = CreatedAtUtc,
        UpdatedAtUtc = UpdatedAtUtc,
    };
}

/// <summary>ローカル画面変化検知の評価結果。</summary>
public sealed record FrameChangeEvaluation(
    bool HasChanged,
    double ChangedRatio,
    int ChangedPixels,
    int SampledPixels,
    string FrameHash);

/// <summary>ローカル DB に保存される随時分析の 1 回分の履歴レコード。</summary>
public sealed class LiveAnalysisHistoryRecord
{
    /// <summary>表示・参照用の連番 ID（1, 2, 3, ...）。</summary>
    public long SeqId { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TabId { get; set; } = string.Empty;
    public string TabTitle { get; set; } = string.Empty;
    public DateTimeOffset AnalyzedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string ImageFileName { get; set; } = string.Empty;
    public string? ThumbFileName { get; set; }
    public string PromptUsed { get; set; } = string.Empty;
    public string ResultMarkdown { get; set; } = string.Empty;
    public int RegionX { get; set; }
    public int RegionY { get; set; }
    public int RegionWidth { get; set; }
    public int RegionHeight { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    /// <summary>ローカル変化検知用のフレームハッシュ（SHA-256）。</summary>
    public string FrameHash { get; set; } = string.Empty;
}

/// <summary>各タブの実行ステータス。</summary>
public enum LiveAnalysisRunState
{
    Idle,
    Monitoring,
    Analyzing,
    Error,
}

/// <summary>UI 表示用のタブ状態スナップショット。</summary>
public sealed record LiveAnalysisTabViewState(
    LiveAnalysisTabConfig Config,
    LiveAnalysisRunState RunState,
    bool IsMonitoring,
    bool IsAnalyzing,
    string? LastError,
    DateTimeOffset? LastCheckedAtUtc,
    DateTimeOffset? LastAnalyzedAtUtc,
    DateTimeOffset? NextEligibleAtUtc,
    int HistoryCount,
    byte[]? LatestPreviewPng,
    int SkippedNoChangeCount = 0,
    double? LastChangeRatio = null,
    bool HasBaseline = false);

/// <summary>
/// 随時分析の時間表示（秒→時間：分変換、監視中のカウントダウン計算・整形）ヘルパ。
/// </summary>
public static class LiveAnalysisTimeFormatter
{
    /// <summary>
    /// 秒数を「時間：分（HH:MM）」表記へ変換する。60 秒未満の端数がある場合は (+XX秒) を併記する。
    /// </summary>
    public static string FormatHoursMinutes(int seconds, string remainderSecondsUnit = "秒")
    {
        var safe = Math.Max(0, seconds);
        var hours = safe / 3600;
        var minutes = (safe % 3600) / 60;
        var rem = safe % 60;
        var hhmm = $"{hours:D2}:{minutes:D2}";
        return rem == 0 ? hhmm : $"{hhmm} (+{rem}{remainderSecondsUnit})";
    }

    /// <summary>
    /// 次回分析可能時刻までの残り時間を秒単位（切り上げ）で返す。既に到達済みなら <see cref="TimeSpan.Zero"/>。
    /// </summary>
    public static TimeSpan GetRemainingCooldown(DateTimeOffset? nextEligibleAtUtc, DateTimeOffset nowUtc)
    {
        if (nextEligibleAtUtc is not { } next)
            return TimeSpan.Zero;
        var diff = next - nowUtc;
        if (diff <= TimeSpan.Zero)
            return TimeSpan.Zero;
        return TimeSpan.FromSeconds(Math.Ceiling(diff.TotalSeconds));
    }

    /// <summary>残り時間を HH:MM:SS 形式で整形する。</summary>
    public static string FormatCountdown(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
            return "00:00:00";
        var totalSeconds = (long)Math.Ceiling(remaining.TotalSeconds);
        var hours = totalSeconds / 3600;
        var minutes = (totalSeconds % 3600) / 60;
        var secs = totalSeconds % 60;
        return $"{hours:D2}:{minutes:D2}:{secs:D2}";
    }
}
