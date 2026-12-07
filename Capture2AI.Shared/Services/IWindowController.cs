namespace Capture2AI.Services;

/// <summary>
/// メインウィンドウの表示状態を制御する（トレイ常駐運用のための復元・退避と最小化検知）。
/// プラットフォーム固有実装。
/// </summary>
public interface IWindowController
{
	/// <summary>このプラットフォームでウィンドウの退避／復元が可能か。</summary>
	bool IsSupported { get; }

	/// <summary>
	/// ウィンドウ生成後に最小化検知などのプラットフォームフックを確立する（起動時に一度呼ぶ）。冪等。
	/// これを呼ばないと Windows では初回最小化で <see cref="Minimized"/> が発火せずトレイ退避が動かない。
	/// </summary>
	void Initialize();

	/// <summary>ウィンドウを表示して最前面へ復元する（トレイ／最小化から戻す）。</summary>
	void Restore();

	/// <summary>ウィンドウを画面・タスクバーから隠す（トレイ常駐運用で使う）。</summary>
	void HideToTray();

	/// <summary>ウィンドウが最小化されたときに発火する。</summary>
	event Action? Minimized;
}
