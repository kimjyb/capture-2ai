using System.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版のメモリ自動最適化（常駐サービス）。本番は 512MB / Swap 0 のコンテナで OOM kill リスクがあるため、
/// 定期的に大きい保持物（画像ストア）を掃除し、メモリ逼迫時には積極的に縮小＋LOH 圧縮 GC を行う。
///
/// 動作:
///  - 毎周期: 期限切れの編集画像を掃除（軽量・常時）。
///  - メモリ負荷が高い時のみ: 画像ストアを新しい数件まで縮小し、LOH 圧縮つきの aggressive GC を実行。
/// 逼迫時以外は GC を強制しない（通常時はランタイムの GC に委ねる）。
/// </summary>
public sealed class MemoryOptimizer(WebEditorImageStore imageStore, ILogger<MemoryOptimizer> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(45);
    private const double HighLoadRatio = 0.85;  // 利用可能メモリの85%超で積極最適化
    private const int KeepUnderPressure = 4;    // 逼迫時に残す編集画像の件数

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                SafeOptimize();
        }
        catch (OperationCanceledException)
        {
            // 停止要求。正常終了。
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "memory optimizer loop terminated unexpectedly");
        }
    }

    private void SafeOptimize()
    {
        // 最適化の失敗で常駐サービスを落とさない（ベストエフォート）。
        try
        {
            Optimize();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "memory optimize iteration failed");
        }
    }

    private void Optimize()
    {
        // 1) 期限切れ画像を常時掃除（軽量）。
        var expired = imageStore.EvictExpired();

        // 2) メモリ負荷を評価。逼迫時のみ積極最適化（通常時は GC を強制しない）。
        var info = GC.GetGCMemoryInfo();
        var available = info.TotalAvailableMemoryBytes;   // コンテナのメモリ上限を反映（cgroup 検出）
        if (available <= 0)
            return;

        var load = (double)info.MemoryLoadBytes / available;
        if (load < HighLoadRatio)
            return;

        // 大きい保持物（編集画像）を縮小してから LOH 圧縮つきで gen2 GC。
        var (beforeCount, beforeBytes) = imageStore.Stats();
        var trimmed = imageStore.TrimToNewest(KeepUnderPressure);

        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);

        logger.LogInformation(
            "memory high (load={Load:P0}); image cache {Before} entries/{BeforeMB}MB -> trimmed {Trimmed} (+{Expired} expired), LOH-compacting GC done",
            load, beforeCount, beforeBytes / (1024 * 1024), trimmed, expired);
    }
}
