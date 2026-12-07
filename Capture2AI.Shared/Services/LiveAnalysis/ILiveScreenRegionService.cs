namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// 随時分析向けのプラットフォーム画面範囲選択・指定矩形キャプチャ抽象。
/// Windows では Win32 オーバーレイによる矩形囲みと GDI BitBlt バックグラウンド撮影を提供する。
/// </summary>
public interface ILiveScreenRegionService
{
    /// <summary>現在のプラットフォームが随時分析の範囲選択・矩形撮影に対応しているか。</summary>
    bool IsSupported { get; }

    /// <summary>
    /// ユーザーが画面上の任意の矩形をドラッグで囲んで選択する。
    /// キャンセルまたは非対応時は null を返す。
    /// </summary>
    Task<ScreenRegion?> SelectRegionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された画面矩形の現在内容をバックグラウンドで撮影し、BGRA スナップショットを返す。
    /// 自ウィンドウの最小化は行わない。
    /// </summary>
    Task<RegionPixelSnapshot?> CaptureSnapshotAsync(ScreenRegion region, CancellationToken cancellationToken = default);

    /// <summary>
    /// BGRA スナップショットを PNG バイト列へエンコードする。
    /// </summary>
    Task<byte[]?> EncodePngAsync(RegionPixelSnapshot snapshot, CancellationToken cancellationToken = default);
}
