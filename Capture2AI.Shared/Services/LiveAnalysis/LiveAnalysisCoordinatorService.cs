using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// 「随時分析」の複数タブ管理・画面変化監視ループ・C# Task による AI 分析・ローカル DB 保存を統括するシングルトンサービス。
/// ページ遷移してもバックグラウンド監視は継続し、アプリ終了時に <see cref="StopAllAsync"/> で安全に停止する。
/// </summary>
public sealed class LiveAnalysisCoordinatorService : IAsyncDisposable
{
    public const int MaxTabs = 20;
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(600);

    private readonly ILiveAnalysisRepository _repository;
    private readonly ILiveScreenRegionService _screenRegion;
    private readonly IOcrBackend _ocrBackend;
    private readonly SettingsService _settings;
    private readonly FrameChangeDetector _changeDetector;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _pollInterval;
    private readonly ILogger<LiveAnalysisCoordinatorService> _log;

    private readonly SemaphoreSlim _initGate = new(1, 1);
    private readonly object _tabsLock = new();
    private readonly List<TabRuntime> _tabs = [];
    private bool _initialized;
    private int _nextTabNumber = 1;

    /// <summary>タブ一覧・ステータス・プレビュー等が変化したときに発火する。</summary>
    public event EventHandler? StateChanged;

    /// <summary>指定タブの分析履歴が追加・削除・クリアされたときに発火する（引数は tabId）。</summary>
    public event EventHandler<string>? HistoryChanged;

    public string? ActiveTabId { get; private set; }

    public bool IsRegionCaptureSupported => _screenRegion.IsSupported;

    public LiveAnalysisCoordinatorService(
        ILiveAnalysisRepository repository,
        ILiveScreenRegionService screenRegion,
        IOcrBackend ocrBackend,
        SettingsService settings,
        FrameChangeDetector? changeDetector = null,
        TimeProvider? timeProvider = null,
        TimeSpan? pollInterval = null,
        ILogger<LiveAnalysisCoordinatorService>? logger = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _screenRegion = screenRegion ?? throw new ArgumentNullException(nameof(screenRegion));
        _ocrBackend = ocrBackend ?? throw new ArgumentNullException(nameof(ocrBackend));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _changeDetector = changeDetector ?? new FrameChangeDetector();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pollInterval = pollInterval is { TotalMilliseconds: >= 20 } p ? p : DefaultPollInterval;
        _log = logger ?? NullLogger<LiveAnalysisCoordinatorService>.Instance;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _initGate.WaitAsync(ct);
        try
        {
            if (_initialized)
                return;

            StageLog.System(_log, "LiveAnalysisCoordinatorService.InitializeAsync starting.");
            await _repository.InitializeAsync(ct);
            var savedTabs = await _repository.GetTabsAsync(ct);
            var historyCounts = await _repository.GetHistoryCountsByTabAsync(ct);
            var latestHashes = await _repository.GetLatestFrameHashesByTabAsync(ct);

            lock (_tabsLock)
            {
                _tabs.Clear();
                foreach (var config in savedTabs)
                {
                    historyCounts.TryGetValue(config.Id, out var count);
                    latestHashes.TryGetValue(config.Id, out var frameHash);
                    _tabs.Add(new TabRuntime(config)
                    {
                        HistoryCount = count,
                        LastAnalyzedFrameHash = frameHash,
                    });
                }
                _nextTabNumber = Math.Max(1, _tabs.Count + 1);
            }

            if (_tabs.Count == 0)
            {
                var defaultTab = CreateDefaultTabConfig(0, "分析 1");
                await _repository.UpsertTabAsync(defaultTab, ct);
                lock (_tabsLock)
                {
                    _tabs.Add(new TabRuntime(defaultTab));
                    _nextTabNumber = 2;
                    ActiveTabId = defaultTab.Id;
                }
            }
            else
            {
                lock (_tabsLock)
                {
                    ActiveTabId ??= _tabs[0].Config.Id;
                }
            }

            _initialized = true;
            StageLog.System(_log, "LiveAnalysisCoordinatorService.InitializeAsync completed with {Count} tabs.", _tabs.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.InitializeAsync cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.InitializeAsync failed.");
            throw;
        }
        finally
        {
            _initGate.Release();
        }

        NotifyStateChanged();
    }

    public IReadOnlyList<LiveAnalysisTabViewState> GetTabViewStates()
    {
        try
        {
            lock (_tabsLock)
            {
                return _tabs.Select(t => t.ToViewState()).ToList();
            }
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.GetTabViewStates failed.");
            return [];
        }
    }

    public LiveAnalysisTabViewState? GetActiveTabViewState()
    {
        try
        {
            lock (_tabsLock)
            {
                var active = _tabs.FirstOrDefault(t => t.Config.Id == ActiveTabId) ?? _tabs.FirstOrDefault();
                return active?.ToViewState();
            }
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.GetActiveTabViewState failed.");
            return null;
        }
    }

    public bool SelectTab(string tabId)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(tabId))
                return false;

            var changed = false;
            lock (_tabsLock)
            {
                if (_tabs.Any(t => t.Config.Id == tabId) && ActiveTabId != tabId)
                {
                    ActiveTabId = tabId;
                    changed = true;
                }
            }

            if (changed)
            {
                StageLog.System(_log, "LiveAnalysisCoordinatorService.SelectTab switched active tab to {TabId}.", tabId);
                NotifyStateChanged();
            }
            return changed;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.SelectTab failed for {TabId}.", tabId);
            return false;
        }
    }

    public async Task<LiveAnalysisTabViewState> AddTabAsync(string? title = null, CancellationToken ct = default)
    {
        try
        {
            await InitializeAsync(ct);

            LiveAnalysisTabConfig config;
            lock (_tabsLock)
            {
                if (_tabs.Count >= MaxTabs)
                    throw new InvalidOperationException($"同時に作成できる分析タブは最大 {MaxTabs} 個までです。");

                var sortOrder = _tabs.Count == 0 ? 0 : _tabs.Max(t => t.Config.SortOrder) + 1;
                var fallbackTitle = $"分析 {_nextTabNumber++}";
                config = CreateDefaultTabConfig(sortOrder, LiveAnalysisTabConfig.NormalizeTitle(title, fallbackTitle));
            }

            await _repository.UpsertTabAsync(config, ct);

            LiveAnalysisTabViewState viewState;
            lock (_tabsLock)
            {
                var runtime = new TabRuntime(config);
                _tabs.Add(runtime);
                ActiveTabId = config.Id;
                viewState = runtime.ToViewState();
            }

            StageLog.System(_log, "LiveAnalysisCoordinatorService.AddTabAsync created tab {TabId} ({Title}).",
                config.Id, config.Title);
            NotifyStateChanged();
            return viewState;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.AddTabAsync cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.AddTabAsync failed.");
            throw;
        }
    }

    public async Task<bool> RenameTabAsync(string tabId, string newTitle, CancellationToken ct = default)
    {
        try
        {
            var runtime = FindRuntime(tabId);
            if (runtime is null)
                return false;

            var normalized = LiveAnalysisTabConfig.NormalizeTitle(newTitle, string.Empty);
            if (string.IsNullOrEmpty(normalized))
                return false;

            LiveAnalysisTabConfig updated;
            lock (_tabsLock)
            {
                runtime.Config.Title = normalized;
                runtime.Config.UpdatedAtUtc = _timeProvider.GetUtcNow();
                updated = runtime.Config.Clone();
            }

            await _repository.UpsertTabAsync(updated, ct);
            StageLog.System(_log, "LiveAnalysisCoordinatorService.RenameTabAsync renamed {TabId} to {Title}.", tabId, normalized);
            NotifyStateChanged();
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.RenameTabAsync cancelled for {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.RenameTabAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task UpdatePromptAsync(string tabId, string prompt, CancellationToken ct = default)
    {
        try
        {
            var runtime = FindRuntime(tabId);
            if (runtime is null)
                return;

            LiveAnalysisTabConfig updated;
            lock (_tabsLock)
            {
                runtime.Config.Prompt = prompt ?? string.Empty;
                runtime.Config.UpdatedAtUtc = _timeProvider.GetUtcNow();
                updated = runtime.Config.Clone();
            }

            await _repository.UpsertTabAsync(updated, ct);
            StageLog.System(_log, "LiveAnalysisCoordinatorService.UpdatePromptAsync saved prompt for {TabId} ({Len} chars).",
                tabId, updated.Prompt.Length);
            NotifyStateChanged();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.UpdatePromptAsync cancelled for {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.UpdatePromptAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task UpdateMinIntervalAsync(string tabId, int seconds, CancellationToken ct = default)
    {
        try
        {
            var runtime = FindRuntime(tabId);
            if (runtime is null)
                return;

            var clamped = LiveAnalysisTabConfig.ClampInterval(seconds);
            LiveAnalysisTabConfig updated;
            lock (_tabsLock)
            {
                var now = _timeProvider.GetUtcNow();
                runtime.Config.MinIntervalSeconds = clamped;
                runtime.Config.UpdatedAtUtc = now;
                if (runtime.IsMonitoring && runtime.LastTriggeredAtUtc is { } lastTrig)
                {
                    var next = lastTrig.AddSeconds(clamped);
                    runtime.NextEligibleAtUtc = next > now ? next : null;
                }
                updated = runtime.Config.Clone();
            }

            await _repository.UpsertTabAsync(updated, ct);
            StageLog.System(_log, "LiveAnalysisCoordinatorService.UpdateMinIntervalAsync set interval={Seconds}s for {TabId}.",
                clamped, tabId);
            NotifyStateChanged();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.UpdateMinIntervalAsync cancelled for {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.UpdateMinIntervalAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task<ScreenRegion?> SelectRegionInteractiveAsync(string tabId, CancellationToken ct = default)
    {
        try
        {
            var runtime = FindRuntime(tabId);
            if (runtime is null)
                return null;

            if (!_screenRegion.IsSupported)
                throw new NotSupportedException("画面範囲の四角囲み設定は Windows デスクトップ版でご利用いただけます。");

            StageLog.System(_log, "LiveAnalysisCoordinatorService.SelectRegionInteractiveAsync starting for {TabId}.", tabId);
            var selected = await _screenRegion.SelectRegionAsync(ct);
            if (selected is null || !selected.IsValid)
            {
                StageLog.System(_log, "LiveAnalysisCoordinatorService.SelectRegionInteractiveAsync cancelled by user for {TabId}.", tabId);
                return null;
            }

            RegionPixelSnapshot? previewSnapshot = null;
            byte[]? previewPng = null;
            try
            {
                previewSnapshot = await _screenRegion.CaptureSnapshotAsync(selected, ct);
                if (previewSnapshot is not null)
                    previewPng = await _screenRegion.EncodePngAsync(previewSnapshot, ct);
            }
            catch (Exception ex)
            {
                StageLog.Error(_log, ex, "Preview capture failed after selecting region for {TabId}.", tabId);
            }

            await SetRegionAsync(tabId, selected, previewPng, previewSnapshot, ct);
            return selected;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.SelectRegionInteractiveAsync cancelled for {TabId}.", tabId);
            return null;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.SelectRegionInteractiveAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task SetRegionAsync(
        string tabId,
        ScreenRegion region,
        byte[]? previewPng = null,
        RegionPixelSnapshot? initialBaseline = null,
        CancellationToken ct = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(region);
            if (!region.IsValid)
                throw new ArgumentException("分析範囲の幅と高さは 1px 以上である必要があります。", nameof(region));

            var runtime = FindRuntime(tabId);
            if (runtime is null)
                return;

            var initialHash = initialBaseline is not null
                ? _changeDetector.ComputeFrameHash(initialBaseline)
                : null;

            LiveAnalysisTabConfig updated;
            lock (_tabsLock)
            {
                runtime.Config.Region = region;
                runtime.Config.UpdatedAtUtc = _timeProvider.GetUtcNow();
                // 範囲変更時は前回の比較基準を新しい範囲のベースラインへ更新（無ければ null）
                runtime.LastAnalyzedSnapshot = initialBaseline;
                runtime.LastAnalyzedFrameHash = initialHash;
                runtime.SkippedNoChangeCount = 0;
                runtime.LastChangeRatio = null;
                runtime.LastError = null;
                if (previewPng is not null)
                    runtime.LatestPreviewPng = previewPng;
                updated = runtime.Config.Clone();
            }

            await _repository.UpsertTabAsync(updated, ct);
            StageLog.System(_log, "LiveAnalysisCoordinatorService.SetRegionAsync updated region for {TabId}: {Region}.",
                tabId, region.FormatDisplay());
            NotifyStateChanged();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.SetRegionAsync cancelled for {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.SetRegionAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task<bool> CloseTabAsync(string tabId, CancellationToken ct = default)
    {
        try
        {
            var runtime = FindRuntime(tabId);
            if (runtime is null)
                return false;

            await StopTabInternalAsync(runtime);
            await _repository.DeleteTabAsync(tabId, ct);

            lock (_tabsLock)
            {
                var idx = _tabs.FindIndex(t => t.Config.Id == tabId);
                if (idx >= 0)
                    _tabs.RemoveAt(idx);

                if (ActiveTabId == tabId)
                {
                    ActiveTabId = _tabs.Count == 0
                        ? null
                        : _tabs[Math.Min(idx, _tabs.Count - 1)].Config.Id;
                }
            }

            StageLog.System(_log, "LiveAnalysisCoordinatorService.CloseTabAsync closed tab {TabId}.", tabId);
            NotifyStateChanged();
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.CloseTabAsync cancelled for {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.CloseTabAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public Task StartMonitoringAsync(string tabId)
    {
        try
        {
            var runtime = FindRuntime(tabId)
                ?? throw new InvalidOperationException("対象の分析タブが見つかりません。");

            if (!_screenRegion.IsSupported)
                throw new NotSupportedException("画面の監視・随時分析は Windows デスクトップ版でご利用いただけます。");

            lock (_tabsLock)
            {
                if (runtime.Config.Region is not { IsValid: true })
                    throw new InvalidOperationException("先に「分析範囲を設定」で監視する四角エリアを指定してください。");

                if (runtime.IsMonitoring)
                {
                    StageLog.System(_log, "LiveAnalysisCoordinatorService.StartMonitoringAsync ignored: tab {TabId} already monitoring.", tabId);
                    return Task.CompletedTask;
                }

                runtime.MonitorCts = new CancellationTokenSource();
                runtime.IsMonitoring = true;
                runtime.LastError = null;
                // 既存のベースライン（LastAnalyzedSnapshot / LastAnalyzedFrameHash）は維持し、
                // 監視停止→再開時に画面内容が変わっていなければ AI を再実行しない。
                var now = _timeProvider.GetUtcNow();
                runtime.SkippedNoChangeCount = 0;
                runtime.NextEligibleAtUtc = runtime.LastTriggeredAtUtc is { } lastTrig
                    && lastTrig.AddSeconds(runtime.Config.MinIntervalSeconds) > now
                    ? lastTrig.AddSeconds(runtime.Config.MinIntervalSeconds)
                    : null;
                runtime.RunState = LiveAnalysisRunState.Monitoring;

                var token = runtime.MonitorCts.Token;
                // 要件6: C# Task スレッド上で監視ループを実行する
                runtime.MonitorLoopTask = Task.Run(() => MonitorLoopAsync(runtime, token), token);
            }

            StageLog.System(_log, "LiveAnalysisCoordinatorService.StartMonitoringAsync started background monitor task for {TabId}.", tabId);
            NotifyStateChanged();
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.StartMonitoringAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task StopMonitoringAsync(string tabId)
    {
        try
        {
            var runtime = FindRuntime(tabId);
            if (runtime is null)
                return;

            await StopTabInternalAsync(runtime);
            StageLog.System(_log, "LiveAnalysisCoordinatorService.StopMonitoringAsync stopped tab {TabId}.", tabId);
            NotifyStateChanged();
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.StopMonitoringAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    /// <summary>
    /// 指定タブの現在画面を 1 回だけ即座にキャプチャし、C# Task スレッドで AI 分析を実行して DB へ保存する。
    /// </summary>
    public async Task AnalyzeNowAsync(string tabId, CancellationToken ct = default)
    {
        try
        {
            var runtime = FindRuntime(tabId)
                ?? throw new InvalidOperationException("対象の分析タブが見つかりません。");

            if (!_screenRegion.IsSupported)
                throw new NotSupportedException("画面のキャプチャ・随時分析は Windows デスクトップ版でご利用いただけます。");

            ScreenRegion region;
            lock (_tabsLock)
            {
                if (runtime.Config.Region is not { IsValid: true } r)
                    throw new InvalidOperationException("先に「分析範囲を設定」で分析エリアを指定してください。");
                region = r;
            }

            StageLog.System(_log, "LiveAnalysisCoordinatorService.AnalyzeNowAsync capturing region for {TabId}.", tabId);
            var snapshot = await _screenRegion.CaptureSnapshotAsync(region, ct);
            if (snapshot is null)
                throw new InvalidOperationException("指定範囲の画面キャプチャに失敗しました。");

            var png = await _screenRegion.EncodePngAsync(snapshot, ct);
            if (png is null || png.Length == 0)
                throw new InvalidOperationException("キャプチャ画像の PNG 変換に失敗しました。");

            var frameHash = _changeDetector.ComputeFrameHash(snapshot);
            var now = _timeProvider.GetUtcNow();
            lock (_tabsLock)
            {
                runtime.LastCheckedAtUtc = now;
                runtime.LatestPreviewPng = png;
                runtime.LastAnalyzedSnapshot = snapshot;
                runtime.LastAnalyzedFrameHash = frameHash;
                runtime.LastTriggeredAtUtc = now;
                runtime.NextEligibleAtUtc = now.AddSeconds(runtime.Config.MinIntervalSeconds);
            }
            NotifyStateChanged();

            // 要件6: C# Task で AI 分析を実行
            await Task.Run(() => ExecuteAiAnalysisAsync(runtime, region, png, frameHash, now, ct), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.AnalyzeNowAsync cancelled for {TabId}.", tabId);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.AnalyzeNowAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task<IReadOnlyList<LiveAnalysisHistoryRecord>> GetHistoryAsync(
        string tabId, int limit = 200, CancellationToken ct = default)
    {
        try
        {
            return await _repository.GetHistoryByTabAsync(tabId, limit, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.GetHistoryAsync cancelled for {TabId}.", tabId);
            return [];
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.GetHistoryAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public async Task DeleteHistoryItemAsync(string tabId, string historyId, CancellationToken ct = default)
    {
        try
        {
            await _repository.DeleteHistoryItemAsync(historyId, ct);
            var runtime = FindRuntime(tabId);
            if (runtime is not null)
            {
                lock (_tabsLock)
                {
                    runtime.HistoryCount = Math.Max(0, runtime.HistoryCount - 1);
                }
            }
            StageLog.System(_log, "LiveAnalysisCoordinatorService.DeleteHistoryItemAsync removed {HistoryId} from {TabId}.",
                historyId, tabId);
            NotifyHistoryChanged(tabId);
            NotifyStateChanged();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.DeleteHistoryItemAsync cancelled for {HistoryId}.", historyId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.DeleteHistoryItemAsync failed for {HistoryId}.", historyId);
            throw;
        }
    }

    public async Task ClearTabHistoryAsync(string tabId, CancellationToken ct = default)
    {
        try
        {
            await _repository.ClearTabHistoryAsync(tabId, ct);
            var runtime = FindRuntime(tabId);
            if (runtime is not null)
            {
                lock (_tabsLock)
                {
                    runtime.HistoryCount = 0;
                }
            }
            StageLog.System(_log, "LiveAnalysisCoordinatorService.ClearTabHistoryAsync cleared history for {TabId}.", tabId);
            NotifyHistoryChanged(tabId);
            NotifyStateChanged();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveAnalysisCoordinatorService.ClearTabHistoryAsync cancelled for {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.ClearTabHistoryAsync failed for {TabId}.", tabId);
            throw;
        }
    }

    public string? GetImagePath(LiveAnalysisHistoryRecord record) => _repository.GetImagePath(record);

    public string? GetThumbPath(LiveAnalysisHistoryRecord record) => _repository.GetThumbPath(record);

    public async Task StopAllAsync()
    {
        List<TabRuntime> snapshot;
        lock (_tabsLock)
        {
            snapshot = _tabs.ToList();
        }

        foreach (var runtime in snapshot)
        {
            try
            {
                await StopTabInternalAsync(runtime);
            }
            catch (Exception ex)
            {
                StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.StopAllAsync failed while stopping tab {TabId}.",
                    runtime.Config.Id);
            }
        }
        NotifyStateChanged();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAllAsync();
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveAnalysisCoordinatorService.DisposeAsync failed.");
        }
    }

    // --- 監視ループ & バックグラウンド AI 分析 Task ---

    private async Task MonitorLoopAsync(TabRuntime runtime, CancellationToken ct)
    {
        var tabId = runtime.Config.Id;
        StageLog.System(_log, "MonitorLoopAsync entered for tab {TabId}.", tabId);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await PollOnceAsync(runtime, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    StageLog.Error(_log, ex, "MonitorLoopAsync iteration error for tab {TabId}.", tabId);
                    lock (_tabsLock)
                    {
                        runtime.LastError = ex.Message;
                        if (!runtime.IsAnalyzing)
                            runtime.RunState = LiveAnalysisRunState.Error;
                    }
                    NotifyStateChanged();
                }

                await Task.Delay(_pollInterval, _timeProvider, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "MonitorLoopAsync cancelled cleanly for tab {TabId}.", tabId);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "MonitorLoopAsync terminated unexpectedly for tab {TabId}.", tabId);
        }
        finally
        {
            StageLog.System(_log, "MonitorLoopAsync exited for tab {TabId}.", tabId);
        }
    }

    private async Task PollOnceAsync(TabRuntime runtime, CancellationToken ct)
    {
        ScreenRegion? region;
        int minIntervalSeconds;
        RegionPixelSnapshot? baseline;
        string? baselineHash;
        DateTimeOffset? lastTriggered;
        bool busy;

        lock (_tabsLock)
        {
            region = runtime.Config.Region;
            minIntervalSeconds = runtime.Config.MinIntervalSeconds;
            baseline = runtime.LastAnalyzedSnapshot;
            baselineHash = runtime.LastAnalyzedFrameHash;
            lastTriggered = runtime.LastTriggeredAtUtc;
            busy = runtime.IsAnalyzing;
        }

        if (region is not { IsValid: true })
            return;

        if (busy)
            return;

        var now = _timeProvider.GetUtcNow();
        if (lastTriggered is { } prevTrigger)
        {
            var nextAllowed = prevTrigger.AddSeconds(minIntervalSeconds);
            if (now < nextAllowed)
            {
                lock (_tabsLock)
                {
                    runtime.LastCheckedAtUtc = now;
                    runtime.NextEligibleAtUtc = nextAllowed;
                }
                return;
            }
        }

        var currentSnapshot = await _screenRegion.CaptureSnapshotAsync(region, ct);
        if (currentSnapshot is null)
            return;

        // 初回ベースライン未確定（監視開始直後かつ過去ハッシュなし）の場合は、
        // まず現在画面をローカル基準として記憶し、内容に変化があるまで AI を呼び出さない。
        if (baseline is null && string.IsNullOrEmpty(baselineHash))
        {
            var initialHash = _changeDetector.ComputeFrameHash(currentSnapshot);
            byte[]? initialPreview = null;
            try
            {
                initialPreview = await _screenRegion.EncodePngAsync(currentSnapshot, ct);
            }
            catch (Exception ex)
            {
                StageLog.Error(_log, ex, "PollOnceAsync failed to encode initial baseline preview for tab {TabId}.", runtime.Config.Id);
            }

            lock (_tabsLock)
            {
                runtime.LastCheckedAtUtc = now;
                runtime.LastAnalyzedSnapshot = currentSnapshot;
                runtime.LastAnalyzedFrameHash = initialHash;
                runtime.LastChangeRatio = 0.0;
                if (initialPreview is { Length: > 0 })
                    runtime.LatestPreviewPng = initialPreview;
            }

            StageLog.System(_log,
                "PollOnceAsync captured initial local baseline for tab {TabId}; skipping AI until visual change occurs.",
                runtime.Config.Id);
            NotifyStateChanged();
            return;
        }

        // ローカルで前回基準フレーム（および永続化ハッシュ）と差分評価する。
        // 変化がない場合は AI を一切呼ばずスキップする。
        var evaluation = _changeDetector.EvaluateChange(baseline, currentSnapshot, baselineHash);
        if (!evaluation.HasChanged)
        {
            int skipped;
            lock (_tabsLock)
            {
                runtime.LastCheckedAtUtc = now;
                runtime.LastChangeRatio = evaluation.ChangedRatio;
                runtime.SkippedNoChangeCount++;
                skipped = runtime.SkippedNoChangeCount;
                // アプリ再起動直後にハッシュ一致した場合は、生ピクセル基準もメモリに補完しておく
                runtime.LastAnalyzedSnapshot ??= currentSnapshot;
            }

            StageLog.System(_log,
                "PollOnceAsync: no local change for tab {TabId} (ratio={Ratio:P3}, skipped={Skipped}); AI analysis skipped.",
                runtime.Config.Id, evaluation.ChangedRatio, skipped);
            NotifyStateChanged();
            return;
        }

        var png = await _screenRegion.EncodePngAsync(currentSnapshot, ct);
        if (png is null || png.Length == 0)
        {
            StageLog.Error(_log, "PollOnceAsync failed to encode PNG for tab {TabId}.", runtime.Config.Id);
            return;
        }

        var triggerTime = _timeProvider.GetUtcNow();
        Task? analysisTask;
        lock (_tabsLock)
        {
            if (runtime.IsAnalyzing || ct.IsCancellationRequested)
                return;

            runtime.LastCheckedAtUtc = triggerTime;
            runtime.LastAnalyzedSnapshot = currentSnapshot;
            runtime.LastAnalyzedFrameHash = evaluation.FrameHash;
            runtime.LastChangeRatio = evaluation.ChangedRatio;
            runtime.LatestPreviewPng = png;
            runtime.LastTriggeredAtUtc = triggerTime;
            runtime.NextEligibleAtUtc = triggerTime.AddSeconds(minIntervalSeconds);
            runtime.IsAnalyzing = true;
            runtime.RunState = LiveAnalysisRunState.Analyzing;
            runtime.LastError = null;

            // 要件6: AI 分析処理を独立した C# Task スレッドで起動する
            analysisTask = Task.Run(() => ExecuteAiAnalysisBodyAsync(runtime, region, png, evaluation.FrameHash, triggerTime, ct), ct);
            runtime.ActiveAnalysisTask = analysisTask;
        }

        StageLog.System(_log,
            "PollOnceAsync dispatched AI analysis Task for tab {TabId} (diffRatio={Ratio:P3}, {Bytes} bytes).",
            runtime.Config.Id, evaluation.ChangedRatio, png.Length);
        NotifyStateChanged();

        // 監視ループ側はこの分析 Task の完了を待ってから次サイクルへ進む（タブ内直列・タブ間並列）
        if (analysisTask is not null)
            await analysisTask;
    }

    private async Task ExecuteAiAnalysisAsync(
        TabRuntime runtime, ScreenRegion region, byte[] png, string frameHash, DateTimeOffset capturedAtUtc, CancellationToken ct)
    {
        lock (_tabsLock)
        {
            if (runtime.IsAnalyzing)
                throw new InvalidOperationException("このタブでは既に AI 分析を実行中です。完了までお待ちください。");
            runtime.IsAnalyzing = true;
            runtime.RunState = LiveAnalysisRunState.Analyzing;
            runtime.LastError = null;
        }
        NotifyStateChanged();

        await ExecuteAiAnalysisBodyAsync(runtime, region, png, frameHash, capturedAtUtc, ct);
    }

    private async Task ExecuteAiAnalysisBodyAsync(
        TabRuntime runtime, ScreenRegion region, byte[] png, string frameHash, DateTimeOffset capturedAtUtc, CancellationToken ct)
    {
        var tabId = runtime.Config.Id;
        await runtime.AnalysisGate.WaitAsync(ct);
        try
        {
            string tabTitle;
            string prompt;
            lock (_tabsLock)
            {
                tabTitle = runtime.Config.Title;
                prompt = string.IsNullOrWhiteSpace(runtime.Config.Prompt)
                    ? LiveAnalysisTabConfig.DefaultPrompt
                    : runtime.Config.Prompt.Trim();
            }

            var provider = _settings.DesktopAiProvider;
            var model = _settings.GetActiveDesktopModel();
            StageLog.System(_log,
                "ExecuteAiAnalysisBodyAsync starting AI analysis for tab {TabId} (provider={Provider}, model={Model}, bytes={Bytes}).",
                tabId, provider, string.IsNullOrEmpty(model) ? "(default)" : model, png.Length);

            var markdown = await _ocrBackend.AnalyzeImageAsync(png, model, prompt, ct);
            if (string.IsNullOrWhiteSpace(markdown))
                throw new OcrException("AI から分析結果を取得できませんでした。");

            var saved = await _repository.AddHistoryAsync(
                tabId: tabId,
                tabTitle: tabTitle,
                analyzedAtUtc: capturedAtUtc,
                capturedPng: png,
                promptUsed: prompt,
                resultMarkdown: markdown.Trim(),
                region: region,
                providerName: provider.DisplayName(),
                modelName: model,
                frameHash: frameHash,
                ct: ct);

            lock (_tabsLock)
            {
                runtime.LastAnalyzedAtUtc = saved.AnalyzedAtUtc;
                runtime.HistoryCount++;
                runtime.LastError = null;
            }

            StageLog.System(_log,
                "ExecuteAiAnalysisBodyAsync completed for tab {TabId}: historyId={HistoryId}, markdownLen={Len}.",
                tabId, saved.Id, saved.ResultMarkdown.Length);
            NotifyHistoryChanged(tabId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "ExecuteAiAnalysisBodyAsync cancelled for tab {TabId}.", tabId);
        }
        catch (OcrException ex)
        {
            StageLog.Error(_log, ex, "ExecuteAiAnalysisBodyAsync AI error for tab {TabId}: {Message}", tabId, ex.Message);
            lock (_tabsLock)
            {
                runtime.LastError = ex.Message;
            }
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "ExecuteAiAnalysisBodyAsync unexpected error for tab {TabId}.", tabId);
            lock (_tabsLock)
            {
                runtime.LastError = $"分析中にエラーが発生しました: {ex.Message}";
            }
        }
        finally
        {
            lock (_tabsLock)
            {
                runtime.IsAnalyzing = false;
                runtime.ActiveAnalysisTask = null;
                runtime.RunState = runtime.LastError is not null && !runtime.IsMonitoring
                    ? LiveAnalysisRunState.Error
                    : runtime.IsMonitoring
                        ? (runtime.LastError is not null ? LiveAnalysisRunState.Error : LiveAnalysisRunState.Monitoring)
                        : LiveAnalysisRunState.Idle;
            }
            runtime.AnalysisGate.Release();
            NotifyStateChanged();
        }
    }

    private async Task StopTabInternalAsync(TabRuntime runtime)
    {
        CancellationTokenSource? cts;
        Task? monitorTask;
        Task? analysisTask;

        lock (_tabsLock)
        {
            cts = runtime.MonitorCts;
            runtime.MonitorCts = null;
            monitorTask = runtime.MonitorLoopTask;
            runtime.MonitorLoopTask = null;
            analysisTask = runtime.ActiveAnalysisTask;
            runtime.IsMonitoring = false;
            runtime.NextEligibleAtUtc = null;
            if (!runtime.IsAnalyzing)
                runtime.RunState = LiveAnalysisRunState.Idle;
        }

        if (cts is not null)
        {
            try { await cts.CancelAsync(); }
            catch (Exception ex) { StageLog.Error(_log, ex, "Failed to cancel monitor CTS for tab {TabId}.", runtime.Config.Id); }
            finally { cts.Dispose(); }
        }

        if (monitorTask is not null)
        {
            try { await monitorTask.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (OperationCanceledException) { }
            catch (TimeoutException ex) { StageLog.Error(_log, ex, "Timed out waiting for monitor loop stop on tab {TabId}.", runtime.Config.Id); }
            catch (Exception ex) { StageLog.Error(_log, ex, "Monitor loop ended with error on tab {TabId}.", runtime.Config.Id); }
        }

        if (analysisTask is not null)
        {
            try { await analysisTask.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (OperationCanceledException) { }
            catch (TimeoutException ex) { StageLog.Error(_log, ex, "Timed out waiting for analysis task stop on tab {TabId}.", runtime.Config.Id); }
            catch (Exception ex) { StageLog.Error(_log, ex, "Analysis task ended with error on tab {TabId}.", runtime.Config.Id); }
        }

        lock (_tabsLock)
        {
            runtime.IsAnalyzing = false;
            runtime.RunState = LiveAnalysisRunState.Idle;
        }
    }

    private TabRuntime? FindRuntime(string tabId)
    {
        if (string.IsNullOrWhiteSpace(tabId))
            return null;
        lock (_tabsLock)
        {
            return _tabs.FirstOrDefault(t => t.Config.Id == tabId);
        }
    }

    private LiveAnalysisTabConfig CreateDefaultTabConfig(int sortOrder, string title)
    {
        var now = _timeProvider.GetUtcNow();
        return new LiveAnalysisTabConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = title,
            SortOrder = sortOrder,
            Region = null,
            Prompt = LiveAnalysisTabConfig.DefaultPrompt,
            MinIntervalSeconds = LiveAnalysisTabConfig.DefaultMinIntervalSeconds,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
    }

    private void NotifyStateChanged()
    {
        try
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "StateChanged subscriber threw an exception.");
        }
    }

    private void NotifyHistoryChanged(string tabId)
    {
        try
        {
            HistoryChanged?.Invoke(this, tabId);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "HistoryChanged subscriber threw an exception for tab {TabId}.", tabId);
        }
    }

    private sealed class TabRuntime(LiveAnalysisTabConfig config)
    {
        public LiveAnalysisTabConfig Config { get; } = config;
        public SemaphoreSlim AnalysisGate { get; } = new(1, 1);
        public LiveAnalysisRunState RunState { get; set; } = LiveAnalysisRunState.Idle;
        public bool IsMonitoring { get; set; }
        public bool IsAnalyzing { get; set; }
        public string? LastError { get; set; }
        public DateTimeOffset? LastCheckedAtUtc { get; set; }
        public DateTimeOffset? LastAnalyzedAtUtc { get; set; }
        public DateTimeOffset? LastTriggeredAtUtc { get; set; }
        public DateTimeOffset? NextEligibleAtUtc { get; set; }
        public int HistoryCount { get; set; }
        public int SkippedNoChangeCount { get; set; }
        public double? LastChangeRatio { get; set; }
        public RegionPixelSnapshot? LastAnalyzedSnapshot { get; set; }
        public string? LastAnalyzedFrameHash { get; set; }
        public byte[]? LatestPreviewPng { get; set; }
        public CancellationTokenSource? MonitorCts { get; set; }
        public Task? MonitorLoopTask { get; set; }
        public Task? ActiveAnalysisTask { get; set; }

        public LiveAnalysisTabViewState ToViewState() => new(
            Config: Config.Clone(),
            RunState: RunState,
            IsMonitoring: IsMonitoring,
            IsAnalyzing: IsAnalyzing,
            LastError: LastError,
            LastCheckedAtUtc: LastCheckedAtUtc,
            LastAnalyzedAtUtc: LastAnalyzedAtUtc,
            NextEligibleAtUtc: NextEligibleAtUtc,
            HistoryCount: HistoryCount,
            LatestPreviewPng: LatestPreviewPng,
            SkippedNoChangeCount: SkippedNoChangeCount,
            LastChangeRatio: LastChangeRatio,
            HasBaseline: LastAnalyzedSnapshot is not null || !string.IsNullOrEmpty(LastAnalyzedFrameHash));
    }
}
