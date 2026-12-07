using Capture2AI.Services;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版のサムネイル生成（No-op）。HistoryService の必須依存を満たすためだけに存在し、
/// 常に null を返す（呼び出し側はフル画像へフォールバックする）。Web に履歴サムネイル UI は無い。
/// ※ 未登録だと HistoryService 解決時に起動時 DI 例外になるため、No-op でも必ず登録する。
/// </summary>
public sealed class WebImageThumbnailer : IImageThumbnailer
{
    public Task<byte[]?> CreateThumbnailAsync(byte[] png, int maxWidth)
        => Task.FromResult<byte[]?>(null);
}
