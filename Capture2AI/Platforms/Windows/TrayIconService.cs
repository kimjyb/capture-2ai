using System.Runtime.InteropServices;

namespace Capture2AI.Services;

/// <summary>
/// Windows の通知領域（システムトレイ）へ常駐アイコンを表示し、右クリックでメニューを出す。
/// アイコンのコールバックメッセージを受け取るため、メインウィンドウの WndProc を SetWindowSubclass でフックする。
/// </summary>
public class TrayIconService : ITrayIconService
{
	private const uint NIM_ADD = 0x0, NIM_DELETE = 0x2;
	private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4;
	private const int WM_TRAY = 0x8000 + 1; // WM_APP + 1
	private const int WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B;
	private const uint MF_STRING = 0x0, MF_SEPARATOR = 0x800;
	private const uint TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 0x2;
	private const uint TrayUid = 1;
	private static readonly IntPtr SubclassId = 0xC002;
	private static readonly IntPtr IDI_APPLICATION = 32512;

	private const uint IdCapture = 1, IdHistory = 2, IdSettings = 3, IdShow = 4, IdExit = 5,
		IdFullScreen = 6, IdWindow = 7, IdEditor = 8;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct NOTIFYICONDATA
	{
		public uint cbSize;
		public IntPtr hWnd;
		public uint uID;
		public uint uFlags;
		public uint uCallbackMessage;
		public IntPtr hIcon;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
		public uint dwState;
		public uint dwStateMask;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
		public uint uTimeoutOrVersion;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
		public uint dwInfoFlags;
		public Guid guidItem;
		public IntPtr hBalloonIcon;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT { public int X; public int Y; }

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

	[DllImport("user32.dll")]
	private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr ExtractIcon(IntPtr hInst, string lpszExeFileName, uint nIconIndex);

	[DllImport("user32.dll")]
	private static extern IntPtr CreatePopupMenu();

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, uint uIDNewItem, string? lpNewItem);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DestroyMenu(IntPtr hMenu);

	[DllImport("user32.dll")]
	private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetCursorPos(out POINT lpPoint);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetForegroundWindow(IntPtr hWnd);

	private delegate IntPtr SubclassProc(
		IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, IntPtr uIdSubclass, IntPtr dwRefData);

	[DllImport("comctl32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, IntPtr uIdSubclass, IntPtr dwRefData);

	[DllImport("comctl32.dll")]
	private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

	private SubclassProc? _subclassProc; // 関数ポインタにマーシャルされるため GC されないよう保持する
	private IntPtr _hwnd;
	private bool _subclassed;
	private bool _shown;

	public bool IsSupported => true;

	public event Action<CaptureSource>? CaptureRequested;
	public event Action? EditorRequested;
	public event Action? HistoryRequested;
	public event Action? SettingsRequested;
	public event Action? ShowRequested;
	public event Action? ExitRequested;

	public void Show()
	{
		if (_shown || !EnsureHooked())
			return;

		var data = new NOTIFYICONDATA
		{
			cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
			hWnd = _hwnd,
			uID = TrayUid,
			uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
			uCallbackMessage = WM_TRAY,
			hIcon = LoadAppIcon(),
			szTip = "Capture2AI",
			szInfo = string.Empty,
			szInfoTitle = string.Empty,
		};
		_shown = Shell_NotifyIcon(NIM_ADD, ref data);
	}

	public void Hide()
	{
		if (!_shown)
			return;

		var data = new NOTIFYICONDATA
		{
			cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
			hWnd = _hwnd,
			uID = TrayUid,
			szTip = string.Empty,
			szInfo = string.Empty,
			szInfoTitle = string.Empty,
		};
		Shell_NotifyIcon(NIM_DELETE, ref data);
		_shown = false;
	}

	// exe に埋め込まれたアプリアイコン（MauiIcon＝c2t）を取得する。取れなければシステム既定にフォールバック
	private static IntPtr LoadAppIcon()
	{
		try
		{
			var exe = Environment.ProcessPath;
			if (!string.IsNullOrEmpty(exe))
			{
				var icon = ExtractIcon(IntPtr.Zero, exe, 0);
				if (icon != IntPtr.Zero && icon != (IntPtr)1) // 1 はアイコンが見つからない場合の戻り値
					return icon;
			}
		}
		catch (Exception)
		{
		}
		return LoadIcon(IntPtr.Zero, IDI_APPLICATION);
	}

	private bool EnsureHooked()
	{
		if (_subclassed)
			return true;

		var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView
			as Microsoft.UI.Xaml.Window;
		if (nativeWindow is null)
			return false;

		_hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
		if (_hwnd == IntPtr.Zero)
			return false;

		_subclassProc = WndProc;
		_subclassed = SetWindowSubclass(_hwnd, _subclassProc, SubclassId, IntPtr.Zero);
		return _subclassed;
	}

	private IntPtr WndProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, IntPtr uIdSubclass, IntPtr dwRefData)
	{
		if (uMsg == WM_TRAY)
		{
			var ev = (int)(lParam.ToInt64() & 0xFFFF); // 下位ワードにマウスイベント種別が入る
			switch (ev)
			{
				case WM_LBUTTONUP:
				case WM_LBUTTONDBLCLK:
					Invoke(ShowRequested);
					break;
				case WM_RBUTTONUP:
				case WM_CONTEXTMENU:
					ShowMenu();
					break;
			}
			return IntPtr.Zero;
		}
		return DefSubclassProc(hWnd, uMsg, wParam, lParam);
	}

	private void ShowMenu()
	{
		var menu = CreatePopupMenu();
		if (menu == IntPtr.Zero)
			return;
		try
		{
			// 絵文字をアイコンとしてラベル先頭に付ける（キャプチャ画面のボタンと同じ図柄で揃える）。
			AppendMenu(menu, MF_STRING, IdCapture, "📷 範囲を選択してキャプチャ");
			AppendMenu(menu, MF_STRING, IdFullScreen, "🖥️ 全画面キャプチャ");
			AppendMenu(menu, MF_STRING, IdWindow, "🪟 ウィンドウキャプチャ");
			AppendMenu(menu, MF_STRING, IdEditor, "🖊️ 画像編集");
			AppendMenu(menu, MF_SEPARATOR, 0, null);
			AppendMenu(menu, MF_STRING, IdHistory, "🕘 履歴");
			AppendMenu(menu, MF_STRING, IdSettings, "⚙️ 設定");
			AppendMenu(menu, MF_SEPARATOR, 0, null);
			AppendMenu(menu, MF_STRING, IdShow, "🔼 ウィンドウを表示");
			AppendMenu(menu, MF_SEPARATOR, 0, null);
			AppendMenu(menu, MF_STRING, IdExit, "❌ 終了");

			// TrackPopupMenu の前に前面化しないと、メニュー外クリックで閉じない既知の作法
			SetForegroundWindow(_hwnd);
			GetCursorPos(out var pt);
			var cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, _hwnd, IntPtr.Zero);
			switch (cmd)
			{
				case IdCapture: Invoke(CaptureRequested, CaptureSource.Region); break;
				case IdFullScreen: Invoke(CaptureRequested, CaptureSource.FullScreen); break;
				case IdWindow: Invoke(CaptureRequested, CaptureSource.ForegroundWindow); break;
				case IdEditor: Invoke(EditorRequested); break;
				case IdHistory: Invoke(HistoryRequested); break;
				case IdSettings: Invoke(SettingsRequested); break;
				case IdShow: Invoke(ShowRequested); break;
				case IdExit: Invoke(ExitRequested); break;
			}
		}
		finally
		{
			DestroyMenu(menu);
		}
	}

	private static void Invoke(Action? action)
	{
		try { action?.Invoke(); }
		catch (Exception) { /* ベストエフォート。例外でメッセージループを壊さない */ }
	}

	private static void Invoke(Action<CaptureSource>? action, CaptureSource source)
	{
		try { action?.Invoke(source); }
		catch (Exception) { /* ベストエフォート。例外でメッセージループを壊さない */ }
	}
}
