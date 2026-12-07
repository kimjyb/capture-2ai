using Capture2AI.Services;
using Microsoft.JSInterop;

namespace Capture2AI.Web.Services;

/// <summary>
/// Web 版の画像クリップボード。ブラウザの Clipboard API（wwwroot/js/editor-clipboard.js）へ
/// JS interop で委譲する。ブラウザのクリップボードはセキュアコンテキスト(https/localhost)＋
/// ユーザー操作＋許可が必要なため、失敗時は false/null を返して劣化動作にとどめる。
/// IJSRuntime に依存するため Scoped（回路ごと）で登録する。
/// </summary>
public sealed class WebImageClipboardService(IJSRuntime js) : IImageClipboardService
{
    public async Task<bool> SetImageAsync(byte[] png)
    {
        if (png is null || png.Length == 0)
            return false;
        try
        {
            var base64 = Convert.ToBase64String(png);
            return await js.InvokeAsync<bool>("c2aiEditorClip.copyImagePng", base64);
        }
        catch
        {
            return false;
        }
    }

    public async Task<byte[]?> GetImageAsync()
    {
        try
        {
            var base64 = await js.InvokeAsync<string?>("c2aiEditorClip.readImagePng");
            return string.IsNullOrEmpty(base64) ? null : Convert.FromBase64String(base64);
        }
        catch
        {
            return null;
        }
    }
}
