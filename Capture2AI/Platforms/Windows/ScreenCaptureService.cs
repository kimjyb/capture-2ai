using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Windowing;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Capture2AI.Services;

/// <summary>
/// Windows 向けの画面キャプチャ実装（範囲選択 / 全画面 / ウィンドウ選択）。
/// 範囲選択は自前の Win32 静止画オーバーレイ（<see cref="Win32RegionSelector"/>）で実行するため、
/// Snipping Tool（ms-screenclip:）の起動失敗・最小化トレイ退避・クリップボード設定依存の不具合が発生しない。
/// </summary>
public class ScreenCaptureService : IScreenCaptureService
{
	public async Task<byte[]?> CaptureRegionAsync(CancellationToken cancellationToken = default)
	{
		var result = await CaptureRegionWithOptionsAsync(cancellationToken);
		return result?.Png;
	}

	public async Task<RegionCaptureResult?> CaptureRegionWithOptionsAsync(CancellationToken cancellationToken = default)
		=> await CaptureRegionWithOptionsAsync(RegionCaptureMode.Annotate, cancellationToken);

	public async Task<RegionCaptureResult?> CaptureRegionWithOptionsAsync(
		RegionCaptureMode mode, CancellationToken cancellationToken = default)
	{
		var instantCopy = mode == RegionCaptureMode.InstantCopy;
		var hint = instantCopy
			? "ドラッグで範囲を選択すると即クリップボードへコピー • F5(長押し): 更新 • Esc / 右クリック: キャンセル"
			: "ドラッグで範囲を選択 • F5(長押し): 更新 • 下バーで注釈追加 / 編集 • Esc / 右クリック: キャンセル";

		var result = await Win32RegionSelector.SelectRegionWithSnapshotAsync(
			hint,
			cancellationToken,
			enableAnnotationsAndEdit: !instantCopy,
			instantConfirm: instantCopy);
		if (result is null)
			return null;

		var png = await MainThread.InvokeOnMainThreadAsync(
			() => Win32RegionSelector.EncodeBgraToPngAsync(result.CroppedBgra, result.Width, result.Height));
		return new RegionCaptureResult(png, result.OpenEditor, result.Annotations);
	}

	/// <summary>
	/// クリップボードから画像を読み取りPNGへ変換する。
	/// 他プロセスとの競合（CLIPBRD_E_CANT_OPEN等）による一時的失敗は null を返し、呼び出し側のポーリングで再試行される。
	/// クリップボード監視（ClipboardMonitor）からも流用する。必ずメインスレッドで呼ぶこと。
	/// </summary>
	internal static async Task<byte[]?> TryReadClipboardImageAsync()
	{
		try
		{
			var content = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
			if (!content.Contains(StandardDataFormats.Bitmap))
				return null;

			var reference = await content.GetBitmapAsync();
			using var stream = await reference.OpenReadAsync();
			var decoder = await BitmapDecoder.CreateAsync(stream);
			var pixelData = await decoder.GetPixelDataAsync(
				BitmapPixelFormat.Bgra8,
				BitmapAlphaMode.Premultiplied,
				new BitmapTransform(),
				ExifOrientationMode.IgnoreExifOrientation,
				ColorManagementMode.DoNotColorManage);

			using var output = new InMemoryRandomAccessStream();
			var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
			encoder.SetPixelData(
				BitmapPixelFormat.Bgra8,
				BitmapAlphaMode.Premultiplied,
				decoder.PixelWidth,
				decoder.PixelHeight,
				96, 96,
				pixelData.DetachPixelData());
			await encoder.FlushAsync();

			// ReadAsync は渡したバッファではなく戻り値のバッファに結果を返す契約のため、戻り値を使う
			output.Seek(0);
			var buffer = await output.ReadAsync(
				new Windows.Storage.Streams.Buffer((uint)output.Size),
				(uint)output.Size,
				InputStreamOptions.None);
			return buffer.ToArray();
		}
		catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	// === #3 全画面 / #4 前面ウィンドウ キャプチャ（GDI BitBlt → WinRT PNG。System.Drawing 非依存） ===

	private const int SRCCOPY = 0x00CC0020;
	private const int CAPTUREBLT = 0x40000000;
	private const int SM_XVIRTUALSCREEN = 76;
	private const int SM_YVIRTUALSCREEN = 77;
	private const int SM_CXVIRTUALSCREEN = 78;
	private const int SM_CYVIRTUALSCREEN = 79;
	private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
	private const uint DIB_RGB_COLORS = 0;
	private const uint BI_RGB = 0;

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT { public int Left, Top, Right, Bottom; }

	[StructLayout(LayoutKind.Sequential)]
	private struct BITMAPINFOHEADER
	{
		public uint biSize;
		public int biWidth;
		public int biHeight;
		public ushort biPlanes;
		public ushort biBitCount;
		public uint biCompression;
		public uint biSizeImage;
		public int biXPelsPerMeter;
		public int biYPelsPerMeter;
		public uint biClrUsed;
		public uint biClrImportant;
	}

	[DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
	[DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
	[DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
	[DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT pvAttribute, int cbAttribute);
	[DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
	[DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
	[DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
	[DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
	[DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
	[DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);
	[DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);

	public async Task<byte[]?> CaptureFullScreenAsync(CancellationToken cancellationToken = default)
	{
		int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
		int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
		int w = GetSystemMetrics(SM_CXVIRTUALSCREEN);
		int h = GetSystemMetrics(SM_CYVIRTUALSCREEN);
		return await CaptureWithSelfHiddenAsync(() => (x, y, w, h), cancellationToken);
	}

	// 対話的ウィンドウピッカー: 全画面オーバーレイで対象ウィンドウ枠をハイライトし、クリックでそのウィンドウを
	// キャプチャ。Esc／右クリック／デスクトップクリックでキャンセル。実装詳細・落とし穴は WindowPicker 群を参照。
	public async Task<byte[]?> CaptureForegroundWindowAsync(CancellationToken cancellationToken = default)
	{
		// Minimize() はトレイ退避フックを発火させて復帰不能になるため AppWindow.Hide()/Show() で退避する。
		var hidden = await Win32RegionSelector.SelfWindowHideState.HideAsync();
		try
		{
			await Task.Delay(140, cancellationToken);

			// ピッカーはウィンドウ生成＋ネストしたメッセージループを回すため UI スレッドで実行する
			var rect = await MainThread.InvokeOnMainThreadAsync(() =>
			{
				try { return RunPickerModal(); }
				catch (InvalidOperationException) { throw; }
				catch { return ((int x, int y, int w, int h)?)null; }
			});

			if (rect is null)
				return null; // Esc／デスクトップクリック／キャンセル
			var (x, y, w, h) = rect.Value;

			// オーバーレイ破棄後、DWM が元画面を再合成するのを待ってから撮る。
			await Task.Delay(120, CancellationToken.None);

			var bgra = CaptureRectToBgra(x, y, w, h);
			if (bgra is null)
				return null;
			return await MainThread.InvokeOnMainThreadAsync(() => EncodeBgraToPngAsync(bgra, w, h));
		}
		finally
		{
			await hidden.RestoreAsync();
		}
	}

	// 自ウィンドウを退避 → 対象矩形を確定 → 画面を BitBlt → PNG。退避状態は元に戻す。
	private async Task<byte[]?> CaptureWithSelfHiddenAsync(
		Func<(int x, int y, int w, int h)> rectProvider, CancellationToken cancellationToken)
	{
		var hidden = await Win32RegionSelector.SelfWindowHideState.HideAsync();
		try
		{
			await Task.Delay(140, cancellationToken);
			var (x, y, w, h) = rectProvider();
			var bgra = CaptureRectToBgra(x, y, w, h);
			if (bgra is null)
				return null;
			return await MainThread.InvokeOnMainThreadAsync(() => EncodeBgraToPngAsync(bgra, w, h));
		}
		finally
		{
			await hidden.RestoreAsync();
		}
	}

	// 画面矩形を GDI で取得し、トップダウン BGRA バイト列を返す（アルファは不透明に補正）。
	private static byte[]? CaptureRectToBgra(int x, int y, int width, int height)
	{
		if (width <= 0 || height <= 0)
			return null;

		IntPtr screenDc = GetDC(IntPtr.Zero);
		if (screenDc == IntPtr.Zero)
			return null;
		IntPtr memDc = CreateCompatibleDC(screenDc);
		if (memDc == IntPtr.Zero) { ReleaseDC(IntPtr.Zero, screenDc); return null; }
		IntPtr hBitmap = CreateCompatibleBitmap(screenDc, width, height);
		if (hBitmap == IntPtr.Zero) { DeleteDC(memDc); ReleaseDC(IntPtr.Zero, screenDc); return null; }
		IntPtr old = SelectObject(memDc, hBitmap);
		try
		{
			if (!BitBlt(memDc, 0, 0, width, height, screenDc, x, y, SRCCOPY | CAPTUREBLT))
				return null;

			// GetDIBits は「DC に選択されていない」ビットマップを要求するため、いったん戻す。
			SelectObject(memDc, old);
			old = IntPtr.Zero;

			var header = new BITMAPINFOHEADER
			{
				biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
				biWidth = width,
				biHeight = -height, // 負 = トップダウン（先頭行が画像の上端）
				biPlanes = 1,
				biBitCount = 32,
				biCompression = BI_RGB,
			};
			var pixels = new byte[width * height * 4];
			if (GetDIBits(memDc, hBitmap, 0, (uint)height, pixels, ref header, DIB_RGB_COLORS) == 0)
				return null;

			// BitBlt/GetDIBits はアルファ未定義 → 不透明(255)に補正してから PNG 化する。
			for (int i = 3; i < pixels.Length; i += 4)
				pixels[i] = 255;
			return pixels;
		}
		finally
		{
			if (old != IntPtr.Zero)
				SelectObject(memDc, old);
			DeleteObject(hBitmap);
			DeleteDC(memDc);
			ReleaseDC(IntPtr.Zero, screenDc);
		}
	}

	// BGRA バイト列を PNG へエンコード（TryReadClipboardImageAsync と同じ WinRT 経路）。
	private static async Task<byte[]> EncodeBgraToPngAsync(byte[] bgra, int width, int height)
	{
		using var output = new InMemoryRandomAccessStream();
		var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
		encoder.SetPixelData(
			BitmapPixelFormat.Bgra8,
			BitmapAlphaMode.Premultiplied,
			(uint)width, (uint)height,
			96, 96,
			bgra);
		await encoder.FlushAsync();

		output.Seek(0);
		var buffer = await output.ReadAsync(
			new Windows.Storage.Streams.Buffer((uint)output.Size),
			(uint)output.Size,
			InputStreamOptions.None);
		return buffer.ToArray();
	}

	// =========================================================================================
	// 対話的ウィンドウピッカー（全画面レイヤードオーバーレイ）。
	// 透過は均一 LWA_ALPHA（穴を作らず全面ヒットテスト可）。カーソルは GetCursorPos（物理px）。
	// 候補は開始時に EnumWindows でスナップショット（トップモスト先頭）。撮影前にオーバーレイ破棄。
	// メッセージループは UI スレッドでネスト実行。詳細は設計チェックリスト参照。
	// =========================================================================================

	private const uint CS_HREDRAW = 0x0002, CS_VREDRAW = 0x0001;
	private const uint WS_POPUP = 0x80000000;
	private const uint WS_VISIBLE = 0x10000000;
	private const uint WS_EX_LAYERED = 0x00080000;
	private const uint WS_EX_TOPMOST = 0x00000008;
	private const uint WS_EX_TOOLWINDOW = 0x00000080;
	private const uint LWA_ALPHA = 0x00000002; // LWA_COLORKEY(=0x1) は使わない（クリックスルー化する）
	private const uint SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
	private static readonly IntPtr HWND_TOPMOST = new(-1);

	private const uint WM_PAINT = 0x000F;
	private const uint WM_SETCURSOR = 0x0020;
	private const uint WM_KEYDOWN = 0x0100;
	private const uint WM_MOUSEMOVE = 0x0200;
	private const uint WM_LBUTTONUP = 0x0202;
	private const uint WM_RBUTTONUP = 0x0205;
	private const int VK_ESCAPE = 0x1B;

	private const int IDC_CROSS = 32515;
	private const int PS_SOLID = 0;
	private const int NULL_BRUSH = 5;
	private const int SW_HIDE = 0;

	private const int GWL_STYLE = -16;
	private const int GWL_EXSTYLE = -20;
	private const long WS_DISABLED = 0x08000000L;
	private const long WS_EX_TOOLWINDOW_L = 0x00000080L;
	private const int DWMWA_CLOAKED = 14; // out は DWORD(int)。RECT 版とは別オーバーロード。

	private const int COLORREF_RED = 0x000000FF;   // 0x00BBGGRR
	private const int COLORREF_BLACK = 0x00000000;

	[StructLayout(LayoutKind.Sequential)]
	private struct POINT { public int X, Y; }

	[StructLayout(LayoutKind.Sequential)]
	private struct MSG
	{
		public IntPtr hwnd;
		public uint message;
		public IntPtr wParam, lParam;
		public uint time;
		public POINT pt;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PAINTSTRUCT
	{
		public IntPtr hdc;
		public bool fErase;
		public RECT rcPaint;
		public bool fRestore, fIncUpdate;
		public int r0, r1, r2, r3, r4, r5, r6, r7; // BYTE rgbReserved[32]
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASSEX
	{
		public uint cbSize;
		public uint style;
		public IntPtr lpfnWndProc;
		public int cbClsExtra, cbWndExtra;
		public IntPtr hInstance, hIcon, hCursor, hbrBackground;
		public IntPtr lpszMenuName;
		public IntPtr lpszClassName;
		public IntPtr hIconSm;
	}

	private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
	private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

	[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);
	[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	private static extern IntPtr CreateWindowEx(uint dwExStyle, IntPtr lpClassName, string? lpWindowName, uint dwStyle,
		int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
	[DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyWindow(IntPtr hWnd);
	[DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
	[DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint crKey, byte bAlpha, uint dwFlags);
	[DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
	[DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int nCmdShow);
	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
	[DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
	[DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
	[DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
	[DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
	[DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
	[DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
	[DllImport("user32.dll")] private static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
	[DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr h, IntPtr lpRect, bool erase);
	[DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
	[DllImport("user32.dll")] private static extern int FillRect(IntPtr hdc, ref RECT r, IntPtr hbr);
	[DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);
	[DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr h);
	[DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
	[DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
	[DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
	[DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
	[DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
	[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int pvAttribute, int cbAttribute);
	[DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int colorref);
	[DllImport("gdi32.dll")] private static extern IntPtr CreatePen(int style, int width, int colorref);
	[DllImport("gdi32.dll")] private static extern bool Rectangle(IntPtr hdc, int l, int t, int r, int b);
	[DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int i);

	private const string PickerClassName = "CTC_WindowPickerOverlay";
	private static readonly object _classLock = new();
	private static ushort _classAtom;                  // 0 = 未登録（プロセス内で一度だけ遅延登録）
	private static WndProcDelegate? _wndProcKeepAlive;  // GC ピン: 必ず static フィールドで保持する

	private static IntPtr _overlayHwnd;
	private static int _virtX, _virtY;                  // オーバーレイ原点 = 仮想スクリーン左上（物理px）
	private static List<(IntPtr Hwnd, RECT Rect)> _candidates = new(); // スナップショット（トップモスト先頭）
	private static RECT _hoverRect;
	private static bool _hoverValid;
	private static bool _cancelled;
	private static bool _pickerDone;   // モーダルループの終了フラグ（WM_QUIT を使わない）

	// 遅延初期化（型初期化子で interop を走らせない / オフUIスレッドの TypeInitializationException 回避）。
	private static IntPtr _crossCursor;
	private static IntPtr _dimBrush;

	private static ushort EnsureClassRegistered()
	{
		lock (_classLock)
		{
			if (_classAtom != 0)
				return _classAtom;
			if (_crossCursor == IntPtr.Zero)
				_crossCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_CROSS);
			if (_dimBrush == IntPtr.Zero)
				_dimBrush = CreateSolidBrush(COLORREF_BLACK);
			_wndProcKeepAlive = StaticWndProc; // GetFunctionPointerForDelegate の前にピン
			var wc = new WNDCLASSEX
			{
				cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
				style = CS_HREDRAW | CS_VREDRAW,
				lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcKeepAlive),
				hInstance = Win32RegionSelector.GetModuleHandle(null),
				hCursor = _crossCursor,
				hbrBackground = IntPtr.Zero, // 自前で全面を描く
				lpszClassName = Marshal.StringToHGlobalUni(PickerClassName),
			};
			_classAtom = RegisterClassEx(ref wc);
			if (_classAtom == 0)
				throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastWin32Error()}");
			return _classAtom;
		}
	}

	private static List<(IntPtr Hwnd, RECT Rect)> EnumerateCandidates(IntPtr overlay)
	{
		uint ourPid = GetCurrentProcessId();
		var list = new List<(IntPtr, RECT)>();
		EnumWindows((h, _) =>
		{
			if (h == overlay)
				return true;
			if (!IsWindowVisible(h) || IsIconic(h))
				return true;
			if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
				return true; // サスペンド UWP／別仮想デスクトップ等
			GetWindowThreadProcessId(h, out uint pid);
			if (pid == ourPid)
				return true; // 自アプリ＋オーバーレイを除外
			long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
			long style = GetWindowLongPtr(h, GWL_STYLE).ToInt64();
			if ((ex & WS_EX_TOOLWINDOW_L) != 0)
				return true;
			if ((style & WS_DISABLED) != 0)
				return true;
			if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) != 0)
				GetWindowRect(h, out r); // フォールバック
			if (r.Right - r.Left <= 0 || r.Bottom - r.Top <= 0)
				return true; // 面積ゼロ
			list.Add((h, r));
			return true; // 列挙継続（トップ→ボトム）
		}, IntPtr.Zero);
		return list; // すでにトップモスト先頭
	}

	private static (RECT rect, bool ok) HitTest(POINT p)
	{
		foreach (var c in _candidates) // トップモスト先頭
		{
			if (p.X >= c.Rect.Left && p.X < c.Rect.Right &&
				p.Y >= c.Rect.Top && p.Y < c.Rect.Bottom)
				return (c.Rect, true); // 半開区間 → 最初のヒット = 最前面
		}
		return (default, false);
	}

	private static bool RectEquals(in RECT a, in RECT b) =>
		a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

	private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr w, IntPtr l)
	{
		switch (msg)
		{
			case WM_SETCURSOR:
				SetCursor(_crossCursor);
				return (IntPtr)1; // 処理済み（矢印カーソルのちらつき防止）

			case WM_MOUSEMOVE:
			{
				GetCursorPos(out var p); // 物理px（PMv2）
				var (rect, ok) = HitTest(p);
				if (ok != _hoverValid || !RectEquals(rect, _hoverRect))
				{
					_hoverRect = rect;
					_hoverValid = ok;
					InvalidateRect(hWnd, IntPtr.Zero, false); // erase=false でちらつき防止
				}
				return IntPtr.Zero;
			}

			case WM_PAINT:
			{
				IntPtr hdc = BeginPaint(hWnd, out var ps);
				GetClientRect(hWnd, out var client);
				FillRect(hdc, ref client, _dimBrush); // 均一ディム（LWA で透過）
				if (_hoverValid)
				{
					int lft = _hoverRect.Left - _virtX, top = _hoverRect.Top - _virtY;
					int rgt = _hoverRect.Right - _virtX, bot = _hoverRect.Bottom - _virtY;
					IntPtr pen = CreatePen(PS_SOLID, 4, COLORREF_RED);
					IntPtr oldP = SelectObject(hdc, pen);
					IntPtr oldB = SelectObject(hdc, GetStockObject(NULL_BRUSH));
					Rectangle(hdc, lft, top, rgt, bot); // 中抜きの枠
					SelectObject(hdc, oldB);
					SelectObject(hdc, oldP);
					DeleteObject(pen);
				}
				EndPaint(hWnd, ref ps);
				return IntPtr.Zero;
			}

			case WM_LBUTTONUP:
				_cancelled = !_hoverValid; // どのウィンドウ上でもなければキャンセル
				_pickerDone = true;
				return IntPtr.Zero;

			case WM_KEYDOWN:
				if ((int)w == VK_ESCAPE)
				{
					_cancelled = true;
					_hoverValid = false;
					_pickerDone = true;
				}
				return IntPtr.Zero;

			case WM_RBUTTONUP:
				_cancelled = true;
				_hoverValid = false;
				_pickerDone = true;
				return IntPtr.Zero;
		}
		return DefWindowProc(hWnd, msg, w, l);
	}

	// オーバーレイを作ってモーダルにループし、選んだウィンドウ矩形（物理px）を返す。キャンセルは null。
	private static (int x, int y, int w, int h)? RunPickerModal()
	{
		_hoverValid = false;
		_cancelled = false;
		_pickerDone = false;
		_hoverRect = default;

		ushort atom = EnsureClassRegistered();
		_virtX = GetSystemMetrics(SM_XVIRTUALSCREEN);
		_virtY = GetSystemMetrics(SM_YVIRTUALSCREEN);
		int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
		int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
		IntPtr hInst = Win32RegionSelector.GetModuleHandle(null);

		IntPtr hwnd = CreateWindowEx(
			WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW, // WS_EX_TRANSPARENT / WS_EX_NOACTIVATE は付けない
			(IntPtr)atom, null, WS_POPUP | WS_VISIBLE,
			_virtX, _virtY, vw, vh,
			IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
		if (hwnd == IntPtr.Zero)
			throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");

		_overlayHwnd = hwnd;
		SetLayeredWindowAttributes(hwnd, 0, 60, LWA_ALPHA); // 均一 ~24% ディム。全面ヒットテスト可
		SetWindowPos(hwnd, HWND_TOPMOST, _virtX, _virtY, vw, vh, SWP_SHOWWINDOW | SWP_NOACTIVATE);

		_candidates = EnumerateCandidates(hwnd); // オーバーレイ生成後にスナップショット
		SetForegroundWindow(hwnd);               // Esc(WM_KEYDOWN) が届くように前面化

		try
		{
			GetCursorPos(out var p0); // 初回ハイライトを用意
			var (r0, ok0) = HitTest(p0);
			_hoverRect = r0;
			_hoverValid = ok0;
			InvalidateRect(hwnd, IntPtr.Zero, false);

			// フラグ方式のモーダルループ。WM_QUIT を撒かないのでアプリ本体のメッセージループに波及しない。
			while (!_pickerDone)
			{
				int r = GetMessage(out var msg, IntPtr.Zero, 0, 0); // hWnd=0 でキー/WM_QUIT も受ける
				if (r == 0) { PostQuitMessage(0); break; } // 本物のアプリ終了(WM_QUIT)は外側へ伝播し直す
				if (r < 0) break;                          // エラー
				TranslateMessage(ref msg);
				DispatchMessage(ref msg);
			}
		}
		finally
		{
			ShowWindow(hwnd, SW_HIDE);
			DestroyWindow(hwnd); // 撮影前にオーバーレイを除去
			_overlayHwnd = IntPtr.Zero;
			_candidates = new();
		}

		if (_cancelled || !_hoverValid)
			return null;
		var rr = _hoverRect;
		int w = rr.Right - rr.Left, h = rr.Bottom - rr.Top;
		return (w > 0 && h > 0) ? (rr.Left, rr.Top, w, h) : null;
	}
}
