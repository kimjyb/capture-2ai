using System.Collections.Concurrent;
using Capture2AI.Services;
using Capture2AI.Services.LiveAnalysis;
using Capture2AI.Shared.Abstractions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Capture2AI.Shared.Tests;

public sealed class LiveAnalysisTests : IDisposable
{
    private readonly string _tempDir;

    public LiveAnalysisTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ctc-live-analysis-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        StageLog.ResetDefault();
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
        }
    }

    // --- 1. FrameChangeDetector ---

    [Fact]
    public void FrameChangeDetector_IdentifiesBaselineUnchangedAndChangedFrames()
    {
        var detector = new FrameChangeDetector();
        var frameA = SolidFrame(40, 40, b: 10, g: 20, r: 30);
        var frameASame = SolidFrame(40, 40, b: 10, g: 20, r: 30);
        var frameSubtleNoise = SolidFrame(40, 40, b: 12, g: 20, r: 30); // delta=2 < 24
        var frameChanged = SolidFrame(40, 40, b: 200, g: 200, r: 200);
        var frameResized = SolidFrame(42, 40, b: 10, g: 20, r: 30);

        Assert.True(detector.HasSignificantChange(null, frameA));
        Assert.False(detector.HasSignificantChange(frameA, frameASame));
        Assert.False(detector.HasSignificantChange(frameA, frameSubtleNoise));
        Assert.True(detector.HasSignificantChange(frameA, frameChanged));
        Assert.True(detector.HasSignificantChange(frameA, frameResized));
    }

    // --- 2. MarkdownHtmlRenderer ---

    [Fact]
    public void MarkdownHtmlRenderer_RendersMarkdownAndNeutralizesXss()
    {
        var md = """
            # 分析サマリー
            - **重要**: 数値が `120` に変化
            - [安全リンク](https://example.com/docs)
            - [危険リンク](javascript:alert(1))

            <script>alert('xss')</script>

            | 項目 | 値 |
            | --- | --- |
            | CPU | 85% |
            """;

        var html = MarkdownHtmlRenderer.ToSafeHtml(md);

        Assert.Contains("<h1>分析サマリー</h1>", html);
        Assert.Contains("<strong>重要</strong>", html);
        Assert.Contains("<code>120</code>", html);
        Assert.Contains("href=\"https://example.com/docs\"", html);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("<table class=\"md-table\">", html);
        Assert.Contains("<td>85%</td>", html);
    }

    // --- 3. StageLog (開発ステージ vs 正式版ログ出力) ---

    [Fact]
    public void StageLog_EmitsSystemLogsOnlyInDevelopmentAndAlwaysEmitsErrors()
    {
        var logger = new CapturingLogger<LiveAnalysisTests>();

        StageLog.IsDevelopmentStage = true;
        StageLog.System(logger, "dev trace {Value}", 1);
        StageLog.Error(logger, new InvalidOperationException("boom-dev"), "dev error");

        Assert.Equal(2, logger.Entries.Count);
        Assert.Equal(LogLevel.Information, logger.Entries[0].Level);
        Assert.Equal(LogLevel.Error, logger.Entries[1].Level);

        logger.Entries.Clear();

        StageLog.IsDevelopmentStage = false;
        StageLog.System(logger, "release trace {Value}", 2);
        StageLog.Error(logger, new InvalidOperationException("boom-rel"), "release error");

        var only = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, only.Level);
        Assert.Contains("release error", only.Message);
    }

    // --- 4. SqliteLiveAnalysisRepository (ローカル SQLite DB + 画像ファイル保存/削除) ---

    [Fact]
    public async Task SqliteRepository_PersistsTabsHistoryImagesAndCleansUpOnDelete()
    {
        var paths = new TempAppDataPaths(_tempDir);
        var thumb = new FakeThumbnailer();
        var repo = new SqliteLiveAnalysisRepository(paths, thumb);

        await repo.InitializeAsync();
        Assert.True(File.Exists(repo.DatabasePath));

        var tab = new LiveAnalysisTabConfig
        {
            Id = "tab-1",
            Title = "株価モニター",
            SortOrder = 0,
            Region = new ScreenRegion(100, 200, 640, 360),
            Prompt = "価格変動を要約して",
            MinIntervalSeconds = 15,
        };
        await repo.UpsertTabAsync(tab);

        var loadedTabs = await repo.GetTabsAsync();
        var savedTab = Assert.Single(loadedTabs);
        Assert.Equal("株価モニター", savedTab.Title);
        Assert.Equal(new ScreenRegion(100, 200, 640, 360), savedTab.Region);
        Assert.Equal("価格変動を要約して", savedTab.Prompt);
        Assert.Equal(15, savedTab.MinIntervalSeconds);

        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
        var t1 = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddSeconds(30);

        var rec1 = await repo.AddHistoryAsync(tab.Id, tab.Title, t1, png, tab.Prompt, "## First", tab.Region!, "Codex", "gpt-5", "HASH_1");
        var rec2 = await repo.AddHistoryAsync(tab.Id, tab.Title, t2, png, tab.Prompt, "## Second", tab.Region!, "Codex", "gpt-5", "HASH_2");

        Assert.Equal(1, rec1.SeqId);
        Assert.Equal(2, rec2.SeqId);
        Assert.Equal("HASH_1", rec1.FrameHash);
        Assert.Equal("HASH_2", rec2.FrameHash);

        var imgPath1 = repo.GetImagePath(rec1);
        var thumbPath1 = repo.GetThumbPath(rec1);
        Assert.NotNull(imgPath1);
        Assert.NotNull(thumbPath1);
        Assert.True(File.Exists(imgPath1));
        Assert.True(File.Exists(thumbPath1));

        var history = await repo.GetHistoryByTabAsync(tab.Id);
        Assert.Equal(2, history.Count);
        Assert.Equal(rec2.Id, history[0].Id); // 新しい順
        Assert.Equal(2, history[0].SeqId);
        Assert.Equal("## Second", history[0].ResultMarkdown);
        Assert.Equal(rec1.Id, history[1].Id);
        Assert.Equal(1, history[1].SeqId);

        var latestHashes = await repo.GetLatestFrameHashesByTabAsync();
        Assert.Equal("HASH_2", latestHashes[tab.Id]);

        var counts = await repo.GetHistoryCountsByTabAsync();
        Assert.Equal(2, counts[tab.Id]);

        // 1 件削除で DB と画像ファイルが消える
        await repo.DeleteHistoryItemAsync(rec1.Id);
        Assert.False(File.Exists(imgPath1));
        Assert.False(File.Exists(thumbPath1));
        Assert.Single(await repo.GetHistoryByTabAsync(tab.Id));

        // タブ削除で残りの履歴・画像ファイルもカスケード削除される
        var imgPath2 = repo.GetImagePath(rec2)!;
        await repo.DeleteTabAsync(tab.Id);
        Assert.False(File.Exists(imgPath2));
        Assert.Empty(await repo.GetTabsAsync());
        Assert.Empty(await repo.GetHistoryByTabAsync(tab.Id));
    }

    // --- 5. LiveAnalysisTimeFormatter (時間：分 変換 & カウントダウン) ---

    [Fact]
    public void TimeFormatter_ConvertsSecondsToHoursMinutesAndFormatsCountdown()
    {
        Assert.Equal("00:00 (+10秒)", LiveAnalysisTimeFormatter.FormatHoursMinutes(10));
        Assert.Equal("00:01 (+30秒)", LiveAnalysisTimeFormatter.FormatHoursMinutes(90));
        Assert.Equal("00:05", LiveAnalysisTimeFormatter.FormatHoursMinutes(300));
        Assert.Equal("01:00", LiveAnalysisTimeFormatter.FormatHoursMinutes(3600));
        Assert.Equal("01:30", LiveAnalysisTimeFormatter.FormatHoursMinutes(5400));
        Assert.Equal("02:05 (+15s)", LiveAnalysisTimeFormatter.FormatHoursMinutes(7515, "s"));

        var now = new DateTimeOffset(2026, 12, 7, 6, 0, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, LiveAnalysisTimeFormatter.GetRemainingCooldown(null, now));
        Assert.Equal(TimeSpan.Zero, LiveAnalysisTimeFormatter.GetRemainingCooldown(now.AddSeconds(-1), now));
        Assert.Equal(TimeSpan.FromSeconds(10), LiveAnalysisTimeFormatter.GetRemainingCooldown(now.AddMilliseconds(9200), now));
        Assert.Equal("00:00:10", LiveAnalysisTimeFormatter.FormatCountdown(TimeSpan.FromSeconds(10)));
        Assert.Equal("01:05:03", LiveAnalysisTimeFormatter.FormatCountdown(new TimeSpan(1, 5, 3)));
        Assert.Equal("00:00:00", LiveAnalysisTimeFormatter.FormatCountdown(TimeSpan.Zero));
    }

    // --- 6. LiveAnalysisCoordinatorService (複数タブ / 変化検知 / 最短時間間隔 / Task スレッド / DB 復元) ---

    [Fact]
    public async Task Coordinator_DetectsChangesRespectsMinIntervalAndRunsOnBackgroundTask()
    {
        var paths = new TempAppDataPaths(_tempDir);
        var repo = new SqliteLiveAnalysisRepository(paths, new FakeThumbnailer());
        var settings = new SettingsService(new MemorySettingsStore());
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        var screen = new FakeLiveScreenRegionService();
        var backend = new FakeOcrBackend();

        var tab1Region = new ScreenRegion(10, 20, 32, 32);
        screen.SetFrame(tab1Region, SolidFrame(32, 32, b: 10, g: 10, r: 10));

        await using var coordinator = new LiveAnalysisCoordinatorService(
            repo, screen, backend, settings,
            new FrameChangeDetector(),
            clock,
            pollInterval: TimeSpan.FromMilliseconds(25));

        await coordinator.InitializeAsync();
        var initialTab = Assert.Single(coordinator.GetTabViewStates());

        await coordinator.SetRegionAsync(initialTab.Config.Id, tab1Region);
        await coordinator.UpdatePromptAsync(initialTab.Config.Id, "変化を教えて");
        await coordinator.UpdateMinIntervalAsync(initialTab.Config.Id, 10);

        // 監視開始直後は現在画面をローカル基準として記憶するのみで、変化がないうちは AI を呼ばない
        await coordinator.StartMonitoringAsync(initialTab.Config.Id);
        await WaitUntilAsync(
            () => coordinator.GetTabViewStates()[0].SkippedNoChangeCount >= 2,
            TimeSpan.FromSeconds(5));
        Assert.Empty(backend.Calls);

        // 画面内容が変化すると初めてバックグラウンド Task で 1 回目の AI 分析を実行する（時刻 12:00:00）
        screen.SetFrame(tab1Region, SolidFrame(32, 32, b: 120, g: 180, r: 60));
        await WaitUntilAsync(() => backend.Calls.Count >= 1, TimeSpan.FromSeconds(5));

        Assert.Single(backend.Calls);
        Assert.True(backend.Calls[0].WasThreadPoolThread);
        Assert.Equal("変化を教えて", backend.Calls[0].AdditionalPrompt);

        // 画面が変化しても最短時間間隔(10秒)未満（12:00:05）なら分析されない
        clock.Set(new DateTimeOffset(2026, 12, 6, 12, 0, 5, TimeSpan.Zero));
        screen.SetFrame(tab1Region, SolidFrame(32, 32, b: 220, g: 40, r: 40));
        await Task.Delay(100);
        Assert.Single(backend.Calls);

        // 最短時間間隔(10秒)を超える（12:00:11）と、クールダウン中の変化を確実に検知して 2 回目を実行する
        clock.Set(new DateTimeOffset(2026, 12, 6, 12, 0, 11, TimeSpan.Zero));
        await WaitUntilAsync(() => backend.Calls.Count >= 2, TimeSpan.FromSeconds(5));
        Assert.Equal(2, backend.Calls.Count);

        // 同一画面のまま時間を進めてもローカル判定でスキップされ再分析されない
        clock.Advance(TimeSpan.FromSeconds(20));
        await Task.Delay(100);
        Assert.Equal(2, backend.Calls.Count);

        // 監視停止→再開しても画面内容が変わっていなければ AI を再実行しない
        await coordinator.StopMonitoringAsync(initialTab.Config.Id);
        await coordinator.StartMonitoringAsync(initialTab.Config.Id);
        await WaitUntilAsync(
            () => coordinator.GetTabViewStates()[0].SkippedNoChangeCount >= 2,
            TimeSpan.FromSeconds(5));
        Assert.Equal(2, backend.Calls.Count);

        await coordinator.StopMonitoringAsync(initialTab.Config.Id);

        // ローカル DB に連番 SeqId つきで 2 件の履歴が保存されている
        var savedHistory = await coordinator.GetHistoryAsync(initialTab.Config.Id);
        Assert.Equal(2, savedHistory.Count);
        Assert.Equal(2, savedHistory[0].SeqId);
        Assert.Equal(1, savedHistory[1].SeqId);
        Assert.All(savedHistory, h =>
        {
            Assert.Contains("# Analysis", h.ResultMarkdown);
            Assert.False(string.IsNullOrEmpty(h.FrameHash));
            Assert.True(File.Exists(coordinator.GetImagePath(h)));
        });

        // 2 つ目のタブを追加し、別エリアで独立管理できること & 再起動復元を確認
        var tab2 = await coordinator.AddTabAsync("エラー監視");
        var tab2Region = new ScreenRegion(500, 100, 48, 48);
        screen.SetFrame(tab2Region, SolidFrame(48, 48, b: 50, g: 150, r: 200));
        await coordinator.SetRegionAsync(tab2.Config.Id, tab2Region);
        await coordinator.AnalyzeNowAsync(tab2.Config.Id);

        Assert.Equal(2, coordinator.GetTabViewStates().Count);
        var tab2History = await coordinator.GetHistoryAsync(tab2.Config.Id);
        Assert.Single(tab2History);
        Assert.Equal(3, tab2History[0].SeqId);

        // 別インスタンスで同じ DB から復元し、変化のない画面を監視開始してもハッシュ一致で AI を呼ばない
        var callsBeforeReload = backend.Calls.Count;
        await using var reloaded = new LiveAnalysisCoordinatorService(
            new SqliteLiveAnalysisRepository(paths, new FakeThumbnailer()),
            screen, backend, settings,
            new FrameChangeDetector(),
            clock,
            pollInterval: TimeSpan.FromMilliseconds(25));
        await reloaded.InitializeAsync();
        var restoredTabs = reloaded.GetTabViewStates();
        Assert.Equal(2, restoredTabs.Count);
        Assert.Equal(2, restoredTabs[0].HistoryCount);
        Assert.Equal("エラー監視", restoredTabs[1].Config.Title);
        Assert.Equal(1, restoredTabs[1].HistoryCount);

        await reloaded.StartMonitoringAsync(restoredTabs[0].Config.Id);
        await WaitUntilAsync(
            () => reloaded.GetTabViewStates()[0].SkippedNoChangeCount >= 2,
            TimeSpan.FromSeconds(5));
        Assert.Equal(callsBeforeReload, backend.Calls.Count);
        await reloaded.StopMonitoringAsync(restoredTabs[0].Config.Id);
    }

    // --- Test helpers ---

    private static RegionPixelSnapshot SolidFrame(int w, int h, byte b, byte g, byte r)
    {
        var pixels = new byte[w * h * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }
        return new RegionPixelSnapshot(w, h, pixels);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
                return;
            await Task.Delay(20);
        }
        Assert.True(predicate(), $"Condition was not met within {timeout.TotalSeconds:0.##}s.");
    }

    private sealed class TempAppDataPaths(string dir) : IAppDataPaths
    {
        public string AppDataDirectory => dir;
    }

    private sealed class FakeThumbnailer : IImageThumbnailer
    {
        public Task<byte[]?> CreateThumbnailAsync(byte[] pngBytes, int maxWidth) =>
            Task.FromResult<byte[]?>(pngBytes.ToArray());
    }

    private sealed class FakeLiveScreenRegionService : ILiveScreenRegionService
    {
        private readonly ConcurrentDictionary<ScreenRegion, RegionPixelSnapshot> _frames = new();

        public bool IsSupported => true;

        public void SetFrame(ScreenRegion region, RegionPixelSnapshot snapshot) =>
            _frames[region] = snapshot;

        public Task<ScreenRegion?> SelectRegionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ScreenRegion?>(new ScreenRegion(0, 0, 32, 32));

        public Task<RegionPixelSnapshot?> CaptureSnapshotAsync(ScreenRegion region, CancellationToken cancellationToken = default) =>
            Task.FromResult(_frames.TryGetValue(region, out var snap) ? snap : null);

        public Task<byte[]?> EncodePngAsync(RegionPixelSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            var bytes = new byte[12];
            bytes[0] = 0x89;
            bytes[1] = 0x50;
            bytes[2] = 0x4E;
            bytes[3] = 0x47;
            bytes[4] = snapshot.BgraPixels[0];
            bytes[5] = snapshot.BgraPixels[1];
            bytes[6] = snapshot.BgraPixels[2];
            return Task.FromResult<byte[]?>(bytes);
        }
    }

    private sealed record AnalyzeCall(string Model, string? AdditionalPrompt, bool WasThreadPoolThread);

    private sealed class FakeOcrBackend : IOcrBackend
    {
        private int _seq;
        public List<AnalyzeCall> Calls { get; } = [];

        public Task<string> ExtractTextAsync(byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default) =>
            Task.FromResult("text");

        public Task<string> AnalyzeImageAsync(byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        {
            var n = Interlocked.Increment(ref _seq);
            lock (Calls)
            {
                Calls.Add(new AnalyzeCall(model, additionalPrompt, Thread.CurrentThread.IsThreadPoolThread));
            }
            return Task.FromResult($"# Analysis #{n}\n\n- 変更を検知しました");
        }

        public Task<string> TranslateAsync(string text, string targetLanguageCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(text);

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["test-model"]);
    }

    private sealed class MemorySettingsStore : ISecureSettingsStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public bool UsingPlaintextFallback => false;
        public Task<string?> GetAsync(string key) => Task.FromResult(_values.TryGetValue(key, out var v) ? v : null);
        public Task SetAsync(string key, string value) { _values[key] = value; return Task.CompletedTask; }
        public void Remove(string key) => _values.Remove(key);
        public void RemovePlain(string key) => _values.Remove(key);
        public string GetString(string key, string defaultValue) => _values.TryGetValue(key, out var v) ? v : defaultValue;
        public void SetString(string key, string value) => _values[key] = value;
        public bool GetBool(string key, bool defaultValue) => _values.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : defaultValue;
        public void SetBool(string key, bool value) => _values[key] = value.ToString();
        public int GetInt(string key, int defaultValue) => _values.TryGetValue(key, out var v) && int.TryParse(v, out var i) ? i : defaultValue;
        public void SetInt(string key, int value) => _values[key] = value.ToString();
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Set(DateTimeOffset utc) => _now = utc;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }
}
