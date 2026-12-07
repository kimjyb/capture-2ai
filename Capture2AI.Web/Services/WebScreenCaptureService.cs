using Capture2AI.Services;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版の画面キャプチャ（非対応）。ブラウザから OS の範囲キャプチャはできない。
/// CaptureWorkflowService のコンストラクタを満たすためだけに存在する。エディタ/OCR/AI 分析の
/// 経路ではキャプチャは呼ばれないため、呼ばれた場合は null（＝キャンセル扱い）を返す。
/// </summary>
public sealed class WebScreenCaptureService : IScreenCaptureService
{
    public Task<byte[]?> CaptureRegionAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<byte[]?>(null);

    // Web ではいずれも非対応（ブラウザから OS 画面はキャプチャできない）。
    public Task<byte[]?> CaptureFullScreenAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<byte[]?>(null);

    public Task<byte[]?> CaptureForegroundWindowAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<byte[]?>(null);
}
