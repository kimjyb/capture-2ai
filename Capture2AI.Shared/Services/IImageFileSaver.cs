namespace Capture2AI.Services;

/// <summary>
/// OS ネイティブの「名前を付けて保存」ダイアログでファイル名・保存先・形式を選ばせ、
/// 選ばれた形式へ変換して書き出す。プラットフォーム固有実装。
/// </summary>
public interface IImageFileSaver
{
	/// <summary>このプラットフォームで保存ダイアログを出せるか。</summary>
	bool IsSupported { get; }

	/// <summary>
	/// 保存ダイアログを表示して PNG バイト列を書き出す。
	/// </summary>
	/// <param name="png">保存対象の PNG バイト列。</param>
	/// <param name="suggestedFileName">ダイアログの初期ファイル名（拡張子なしでよい）。</param>
	/// <param name="defaultFormat">ダイアログで最初に選択される形式。</param>
	/// <param name="initialFolder">初期表示フォルダ。null／存在しないパスなら OS 既定に任せる。</param>
	/// <returns>保存先のフルパス。ユーザーがキャンセルした場合は null。失敗時は例外を投げる。</returns>
	Task<string?> SaveImageAsync(
		byte[] png,
		string suggestedFileName,
		ImageSaveFormat defaultFormat = ImageSaveFormat.Png,
		string? initialFolder = null,
		CancellationToken cancellationToken = default);
}
