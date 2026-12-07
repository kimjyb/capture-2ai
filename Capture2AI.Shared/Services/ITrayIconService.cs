namespace Capture2AI.Services;

/// <summary>
/// ステータスバー（Windows: 通知領域 / Mac: メニューバー）への常駐アイコンを提供する。
/// 右クリックメニューからキャプチャ・履歴・設定・ウィンドウ表示を呼べる。プラットフォーム固有実装。
/// </summary>
public interface ITrayIconService
{
	/// <summary>このプラットフォームで常駐アイコンが利用可能か。</summary>
	bool IsSupported { get; }

	/// <summary>常駐アイコンを表示する（冪等）。利用不可なプラットフォームでは何もしない。</summary>
	void Show();

	/// <summary>常駐アイコンを取り除く。</summary>
	void Hide();

	/// <summary>メニューのキャプチャ系（範囲／全画面／ウィンドウ）選択。取得方法を引数で渡す。</summary>
	event Action<CaptureSource>? CaptureRequested;

	/// <summary>メニュー「画像編集」選択（画像編集ページを開く）。</summary>
	event Action? EditorRequested;

	/// <summary>メニュー「履歴」選択。</summary>
	event Action? HistoryRequested;

	/// <summary>メニュー「設定」選択。</summary>
	event Action? SettingsRequested;

	/// <summary>アイコンのクリック／メニュー「表示」選択（ウィンドウ復元）。</summary>
	event Action? ShowRequested;

	/// <summary>メニュー「終了」選択（アプリ終了）。</summary>
	event Action? ExitRequested;
}
