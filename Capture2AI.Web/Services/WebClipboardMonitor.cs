using Capture2AI.Services;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版のクリップボード監視（No-op）。常駐監視はデスクトップ専用機能のため Web では何もしない。
/// ただし CaptureWorkflowService が AI 分析時に SuppressNextText / MarkImageSeen を呼ぶため、
/// null サービスや例外ではなく「空実装」にしておく（呼ばれても安全に無視する）。
/// </summary>
public sealed class WebClipboardMonitor : IClipboardMonitor
{
    public void Start() { }
    public void Stop() { }
    public void SuppressNextText(string text) { }
    public void MarkImageSeen(byte[] png) { }
    public void PauseImageCapture() { }
    public void ResumeImageCapture() { }
}
