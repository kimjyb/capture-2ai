using Capture2AI.Services.LiveAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// Windows 向けの随時分析用・画面範囲選択および矩形キャプチャ実装。
/// 範囲選択は <see cref="Win32RegionSelector"/>（単一 exe 対応・静止画オーバーレイ・トレイ退避回避）を共有する。
/// </summary>
public sealed class LiveScreenRegionService(ILogger<LiveScreenRegionService>? logger = null) : ILiveScreenRegionService
{
    private readonly ILogger<LiveScreenRegionService> _log = logger ?? NullLogger<LiveScreenRegionService>.Instance;

    public bool IsSupported => true;

    public async Task<ScreenRegion?> SelectRegionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            StageLog.System(_log, "LiveScreenRegionService.SelectRegionAsync starting.");
            var result = await Win32RegionSelector.SelectRegionWithSnapshotAsync(
                "ドラッグで分析範囲を選択 • F5: 更新（長押しでリアルタイム表示） • Enter: 確定 • Esc: キャンセル",
                cancellationToken);
            if (result is null)
            {
                StageLog.System(_log, "LiveScreenRegionService.SelectRegionAsync cancelled by user.");
                return null;
            }

            var region = new ScreenRegion(result.X, result.Y, result.Width, result.Height);
            StageLog.System(_log, "LiveScreenRegionService.SelectRegionAsync selected {Region}.", region.FormatDisplay());
            return region;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveScreenRegionService.SelectRegionAsync cancelled via token.");
            return null;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveScreenRegionService.SelectRegionAsync failed.");
            throw;
        }
    }

    public async Task<RegionPixelSnapshot?> CaptureSnapshotAsync(
        ScreenRegion region, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(region);
            if (!region.IsValid)
                return null;

            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bgra = Win32RegionSelector.CaptureRectToBgra(region.X, region.Y, region.Width, region.Height);
                if (bgra is null)
                    return null;
                return new RegionPixelSnapshot(region.Width, region.Height, bgra);
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveScreenRegionService.CaptureSnapshotAsync cancelled.");
            return null;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveScreenRegionService.CaptureSnapshotAsync failed for {Region}.", region.FormatDisplay());
            return null;
        }
    }

    public async Task<byte[]?> EncodePngAsync(
        RegionPixelSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            cancellationToken.ThrowIfCancellationRequested();

            var png = await MainThread.InvokeOnMainThreadAsync(
                () => Win32RegionSelector.EncodeBgraToPngAsync(snapshot.BgraPixels, snapshot.Width, snapshot.Height));
            StageLog.System(_log, "LiveScreenRegionService.EncodePngAsync encoded {W}x{H} -> {Bytes} bytes.",
                snapshot.Width, snapshot.Height, png.Length);
            return png;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StageLog.System(_log, "LiveScreenRegionService.EncodePngAsync cancelled.");
            return null;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveScreenRegionService.EncodePngAsync failed.");
            return null;
        }
    }
}
