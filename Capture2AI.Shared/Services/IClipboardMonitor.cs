namespace Capture2AI.Services;

/// <summary>アプリ起動中にクリップボードの変化を監視し、履歴へ自動格納する。</summary>
public interface IClipboardMonitor
{
	/// <summary>監視を開始する（冪等）。設定で無効化されていれば何もしない。</summary>
	void Start();

	/// <summary>監視を停止する。</summary>
	void Stop();

	/// <summary>
	/// 次にこのテキストがクリップボードで検知されても履歴へ追加しない（OCR結果の自己コピー除外用）。
	/// </summary>
	void SuppressNextText(string text);

	/// <summary>
	/// このPNG画像を「既知」として記録し、以後クリップボードで同じ画像を検知しても履歴へ追加しない
	/// （キャプチャ元画像が監視再開後に clipboard-image として二重登録されるのを防ぐ）。
	/// </summary>
	void MarkImageSeen(byte[] png);

	/// <summary>画像のクリップボード監視を一時停止する（キャプチャ元画像の二重登録を防ぐ）。</summary>
	void PauseImageCapture();

	/// <summary>画像のクリップボード監視を再開する。</summary>
	void ResumeImageCapture();
}
