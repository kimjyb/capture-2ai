using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;

namespace Capture2AI.Services;

/// <summary>
/// Windows のメインウィンドウを AppWindow/OverlappedPresenter で制御する。
/// 最小化を検知してトレイ常駐へ切り替え、トレイからの復元で前面に戻す。
/// （Application は MAUI 型に解決させたいので using Microsoft.UI.Xaml は付けず WinUI 型は完全修飾する）
/// </summary>
public class WindowController : IWindowController
{
	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetForegroundWindow(IntPtr hWnd);

	private AppWindow? _appWindow;
	private bool _hooked;

	public bool IsSupported => true;

	public event Action? Minimized;

	// 起動時にウィンドウハンドルを取得して Changed フック（最小化検知）を確立する。
	// これを呼ばないと初回最小化で Minimized が発火せず、トレイ退避（最小化→トレイ常駐）が動かない。
	public void Initialize() => GetAppWindow();

	public void Restore()
	{
		var appWindow = GetAppWindow();
		if (appWindow is null)
			return;

		appWindow.Show();
		if (appWindow.Presenter is OverlappedPresenter presenter)
			presenter.Restore();
		SetForegroundWindow(Microsoft.UI.Win32Interop.GetWindowFromWindowId(appWindow.Id));
	}

	public void HideToTray() => GetAppWindow()?.Hide();

	private AppWindow? GetAppWindow()
	{
		if (_appWindow is not null)
			return _appWindow;

		var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView
			as Microsoft.UI.Xaml.Window;
		if (nativeWindow is null)
			return null;

		var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
		var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
		_appWindow = AppWindow.GetFromWindowId(windowId);
		HookChanged();
		return _appWindow;
	}

	private void HookChanged()
	{
		if (_hooked || _appWindow is null)
			return;
		_hooked = true;
		_appWindow.Changed += (sender, args) =>
		{
			// 最小化時に Changed が発火する。DidPresenterChange は State 変化では立たない場合があるため State を直接見る
			if (sender.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
			{
				try { Minimized?.Invoke(); }
				catch (Exception) { /* ベストエフォート */ }
			}
		};
	}
}
