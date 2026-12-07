namespace Capture2AI.Services;

/// <summary>
/// ネイティブ層（グローバルホットキー・トレイメニュー・ウィンドウ制御）と Blazor UI を
/// 疎結合に繋ぐシングルトンのイベントバス。発火と購読がスレッドをまたぐため、
/// 購読側は必要に応じて UI スレッドへマーシャリングすること。
/// </summary>
public class AppShellEvents
{
	private CaptureSource? _pendingCapture;

	/// <summary>キャプチャ開始要求（取得方法つき）。Home がマウント済みなら即発火、未マウントなら保留して初期化時に消費される。</summary>
	public event Action<CaptureSource>? CaptureRequested;

	/// <summary>指定ルートへの画面遷移要求（"/", "history", "settings", "editor" など）。</summary>
	public event Action<string>? NavigateRequested;

	/// <summary>ウィンドウを前面へ復元する要求。</summary>
	public event Action? RestoreWindowRequested;

	/// <summary>キャプチャを要求する。Home へ遷移させつつ、既に Home にいれば即発火する。</summary>
	public void RequestCapture(CaptureSource source = CaptureSource.Region)
	{
		_pendingCapture = source;
		NavigateRequested?.Invoke("/");
		CaptureRequested?.Invoke(source);
	}

	public void RequestNavigate(string route) => NavigateRequested?.Invoke(route);

	public void RequestRestoreWindow() => RestoreWindowRequested?.Invoke();

	/// <summary>保留中のキャプチャ要求（取得方法）を取り出してクリアする。未保留なら null（Home 初期化時の一回限り実行用）。</summary>
	public CaptureSource? ConsumePendingCapture()
	{
		var pending = _pendingCapture;
		_pendingCapture = null;
		return pending;
	}
}
