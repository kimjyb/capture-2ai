namespace Capture2AI.Services;

/// <summary>画像（PNG）をOSのクリップボードへ読み書きする。プラットフォーム固有実装。</summary>
public interface IImageClipboardService
{
	/// <summary>PNGバイト列を画像としてクリップボードへコピーする。成功なら true。</summary>
	Task<bool> SetImageAsync(byte[] png);

	/// <summary>
	/// クリップボードに画像があれば PNG バイト列として取得する。
	/// 画像が無い／取得に失敗した場合は null（要望3: クリップボード画像を編集に使う）。
	/// </summary>
	Task<byte[]?> GetImageAsync();
}
