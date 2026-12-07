using Capture2AI.Shared.Abstractions;
using Microsoft.JSInterop;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版のテキストクリップボード。navigator.clipboard.writeText を JS interop で呼ぶ
/// （wwwroot/js/editor-clipboard.js 経由）。AI 分析結果(Markdown)のコピー等で使われる。
/// IJSRuntime に依存するため Scoped（回路ごと）で登録する。
/// </summary>
public sealed class WebTextClipboard(IJSRuntime js) : ITextClipboard
{
    public async Task SetTextAsync(string text)
        => await js.InvokeAsync<bool>("c2aiEditorClip.copyText", text ?? string.Empty);
}
