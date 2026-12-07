namespace Capture2AI.Services;

public enum HistorySource
{
	Capture,
	ClipboardText,
	ClipboardImage,
}

/// <summary>履歴1件。画像はファイル名（相対）のみ保持し、実体は history/images・history/thumbs 配下に置く。</summary>
public sealed record HistoryEntry
{
	public required string Id { get; init; }
	public required DateTimeOffset Timestamp { get; init; }
	public required HistorySource Source { get; init; }
	public string? Text { get; init; }
	public string? TranslatedText { get; init; }
	public string? ImageFileName { get; init; }
	public string? ThumbFileName { get; init; }
}
