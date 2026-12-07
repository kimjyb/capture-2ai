using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Services.Platform;

/// <summary>段階2.2: ITextClipboard の MAUI 実装。MAUI の Clipboard.Default.SetTextAsync を呼ぶ。</summary>
public sealed class MauiTextClipboard : ITextClipboard
{
	public Task SetTextAsync(string text) => Clipboard.Default.SetTextAsync(text);
}
