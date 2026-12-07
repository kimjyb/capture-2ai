using Capture2AI.Services.LiveAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// MacCatalyst 向けスタブ実装（随時分析の画面四角囲み・矩形監視は Windows 専用）。
/// </summary>
public sealed class LiveScreenRegionService(ILogger<LiveScreenRegionService>? logger = null) : ILiveScreenRegionService
{
    private readonly ILogger<LiveScreenRegionService> _log = logger ?? NullLogger<LiveScreenRegionService>.Instance;

    public bool IsSupported => false;

    public Task<ScreenRegion?> SelectRegionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            StageLog.System(_log, "LiveScreenRegionService.SelectRegionAsync is not supported on MacCatalyst.");
            return Task.FromResult<ScreenRegion?>(null);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveScreenRegionService.SelectRegionAsync failed.");
            return Task.FromResult<ScreenRegion?>(null);
        }
    }

    public Task<RegionPixelSnapshot?> CaptureSnapshotAsync(ScreenRegion region, CancellationToken cancellationToken = default)
    {
        try
        {
            StageLog.System(_log, "LiveScreenRegionService.CaptureSnapshotAsync is not supported on MacCatalyst.");
            return Task.FromResult<RegionPixelSnapshot?>(null);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveScreenRegionService.CaptureSnapshotAsync failed.");
            return Task.FromResult<RegionPixelSnapshot?>(null);
        }
    }

    public Task<byte[]?> EncodePngAsync(RegionPixelSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        try
        {
            StageLog.System(_log, "LiveScreenRegionService.EncodePngAsync is not supported on MacCatalyst.");
            return Task.FromResult<byte[]?>(null);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "LiveScreenRegionService.EncodePngAsync failed.");
            return Task.FromResult<byte[]?>(null);
        }
    }
}
