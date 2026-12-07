namespace Capture2AI.Services;

/// <summary>OS ネイティブのフォルダ選択ダイアログ。キャプチャ自動保存の保存先指定に使う。</summary>
public interface IFolderPicker
{
	/// <summary>このプラットフォームでフォルダ選択ダイアログを出せるか。</summary>
	bool IsSupported { get; }

	/// <summary>
	/// フォルダ選択ダイアログを表示する。
	/// </summary>
	/// <param name="initialFolder">初期表示フォルダ。null／存在しないパスなら OS 既定に任せる。</param>
	/// <returns>選ばれたフォルダのフルパス。キャンセル時は null。</returns>
	Task<string?> PickFolderAsync(string? initialFolder = null, CancellationToken cancellationToken = default);
}
