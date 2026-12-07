using System.Runtime.InteropServices;

namespace Capture2AI.Services;

/// <summary>
/// Windows のグローバルホットキーをメインウィンドウの WndProc で受け取る。
/// Print Screen 単独は、Windows の既定動作と競合するためキーを個別にフックする。
/// （Application は MAUI 型に解決させたいので using Microsoft.UI.Xaml は付けず、WinUI 型は完全修飾する）
/// </summary>
public class GlobalHotkeyService : IGlobalHotkeyService
{
	private const int WM_HOTKEY = 0x0312;
	private const int WM_CAPTURE_PRINT_SCREEN = 0x8000 + 0x54;
	private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
	private const int WH_KEYBOARD_LL = 13;
	private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_SNAPSHOT = 0x2C, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
	private const int HotkeyId = 0xC001;
	private static readonly IntPtr SubclassId = 0xC001;

	private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

	private delegate IntPtr KeyboardHookProc(int code, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
	private static extern IntPtr SetWindowsHookEx(int idHook, KeyboardHookProc callback, IntPtr module, uint threadId);

	[DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
	private static extern IntPtr GetCurrentModule(IntPtr moduleName);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnhookWindowsHookEx(IntPtr hook);

	[DllImport("user32.dll")]
	private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll")]
	private static extern short GetAsyncKeyState(int key);

	[DllImport("user32.dll", EntryPoint = "PostMessageW")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

	private delegate IntPtr SubclassProc(
		IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, IntPtr uIdSubclass, IntPtr dwRefData);

	[DllImport("comctl32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, IntPtr uIdSubclass, IntPtr dwRefData);

	[DllImport("comctl32.dll")]
	private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

	private SubclassProc? _subclassProc; // 関数ポインタにマーシャルされるため GC されないよう保持する
	private KeyboardHookProc? _keyboardHookProc;
	private IntPtr _printScreenHook;
	private bool? _capturePrintScreenPress;
	private IntPtr _hwnd;
	private bool _subclassed;
	private bool _registered;

	public bool IsSupported => true;

	public event Action? Pressed;

	public bool Register(string? hotkey)
	{
		if (!EnsureHooked())
			return false;

		var usePrintScreen = hotkey == SettingsService.PrintScreenHotkey;
		if (usePrintScreen && _printScreenHook != IntPtr.Zero)
			return true;

		Unregister();
		if (usePrintScreen)
		{
			_keyboardHookProc ??= OnKeyboardHook;
			_printScreenHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardHookProc, GetCurrentModule(IntPtr.Zero), 0);
			return _printScreenHook != IntPtr.Zero;
		}

		if (!TryParse(hotkey, out var mods, out var vk))
			return false; // 空・不正は「解除のみ」として扱う

		_registered = RegisterHotKey(_hwnd, HotkeyId, mods | MOD_NOREPEAT, vk);
		return _registered;
	}

	public void Unregister()
	{
		if (_printScreenHook != IntPtr.Zero)
		{
			UnhookWindowsHookEx(_printScreenHook);
			_printScreenHook = IntPtr.Zero;
			_capturePrintScreenPress = null;
		}

		if (_registered && _hwnd != IntPtr.Zero)
		{
			UnregisterHotKey(_hwnd, HotkeyId);
			_registered = false;
		}
	}

	private IntPtr OnKeyboardHook(int code, IntPtr wParam, IntPtr lParam)
	{
		if (code == 0 && Marshal.ReadInt32(lParam) == VK_SNAPSHOT)
		{
			var message = wParam.ToInt32();
			if (message is WM_KEYDOWN or WM_SYSKEYDOWN)
			{
				// Print Screen の押下中に修飾キーの状態が変わっても、最初の判定を維持する。
				_capturePrintScreenPress ??= !IsModifierDown();
				if (_capturePrintScreenPress is true)
					return (IntPtr)1;
			}
			else if (message is WM_KEYUP or WM_SYSKEYUP)
			{
				// 解放イベントだけが届く場合も、単独の Print Screen ならキャプチャする。
				var capture = _capturePrintScreenPress ?? !IsModifierDown();
				_capturePrintScreenPress = null;
				if (capture && PostMessage(_hwnd, WM_CAPTURE_PRINT_SCREEN, IntPtr.Zero, IntPtr.Zero))
					return (IntPtr)1;
			}
		}

		return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
	}

	private static bool IsModifierDown() =>
		GetAsyncKeyState(VK_CONTROL) < 0 || GetAsyncKeyState(VK_SHIFT) < 0 || GetAsyncKeyState(VK_MENU) < 0
		|| GetAsyncKeyState(VK_LWIN) < 0 || GetAsyncKeyState(VK_RWIN) < 0;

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
		if ((uMsg == WM_HOTKEY && _registered && (int)wParam == HotkeyId)
			|| (uMsg == WM_CAPTURE_PRINT_SCREEN && _printScreenHook != IntPtr.Zero))
		{
			try { Pressed?.Invoke(); }
			catch (Exception) { /* ベストエフォート。例外でメッセージループを壊さない */ }
			return IntPtr.Zero;
		}
		return DefSubclassProc(hWnd, uMsg, wParam, lParam);
	}

	private static bool TryParse(string? hotkey, out uint mods, out uint vk)
	{
		mods = 0;
		vk = 0;
		if (string.IsNullOrWhiteSpace(hotkey))
			return false;

		string? keyToken = null;
		foreach (var part in hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			switch (part)
			{
				case "Ctrl": mods |= MOD_CONTROL; break;
				case "Alt": mods |= MOD_ALT; break;
				case "Shift": mods |= MOD_SHIFT; break;
				case "Win": mods |= MOD_WIN; break;
				default: keyToken = part; break;
			}
		}

		if (keyToken is null || mods == 0)
			return false; // 修飾キーと通常キーの両方が必要

		vk = KeyToVk(keyToken);
		return vk != 0;
	}

	// Settings.razor の NormalizeHotkeyKey が出力する表記を Windows の仮想キーコードへ対応づける
	private static uint KeyToVk(string key)
	{
		if (key.Length == 1)
		{
			var c = char.ToUpperInvariant(key[0]);
			if (c is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
				return c;
		}
		if (key.Length is >= 2 and <= 3 && key[0] == 'F'
			&& int.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 24)
			return (uint)(0x70 + (n - 1)); // VK_F1 = 0x70

		return key switch
		{
			"Up" => 0x26,
			"Down" => 0x28,
			"Left" => 0x25,
			"Right" => 0x27,
			"Enter" => 0x0D,
			"Space" => 0x20,
			"Esc" => 0x1B,
			"Insert" => 0x2D,
			"Delete" => 0x2E,
			"Home" => 0x24,
			"End" => 0x23,
			"PageUp" => 0x21,
			"PageDown" => 0x22,
			"Tab" => 0x09,
			_ => 0u,
		};
	}
}
