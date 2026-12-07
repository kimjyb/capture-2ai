using System.Runtime.InteropServices;
using ObjCRuntime;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst のグローバルホットキー。Carbon の RegisterEventHotKey を使う。
/// この API はアクセシビリティ権限を必要とせず（権限の要る CGEventTap とは別物）、
/// 本アプリは App Sandbox 無効（Entitlements.plist）のため確実に動作する。
/// アプリが未フォーカス・最小化中でも反応する。
/// Carbon は Mac Catalyst の SDK には含まれないが、実行環境は macOS なので dylib は実在し、
/// DllImport の実行時 dlopen で解決できる（絶対パス指定）。
/// </summary>
public class GlobalHotkeyService : IGlobalHotkeyService
{
	private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

	// Carbon 修飾キーマスク（Windows の MOD_* とは別の値）
	private const uint cmdKey = 0x100, shiftKey = 0x200, optionKey = 0x800, controlKey = 0x1000;
	private const uint kEventClassKeyboard = 0x6B657962; // FourCC 'keyb'
	private const uint kEventHotKeyPressed = 6;
	private const uint Signature = 0x43325443;            // FourCC 'C2TC'

	[StructLayout(LayoutKind.Sequential)]
	private struct EventHotKeyID { public uint signature; public uint id; }

	[StructLayout(LayoutKind.Sequential)]
	private struct EventTypeSpec { public uint eventClass; public uint eventKind; }

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int EventHandlerProc(IntPtr callRef, IntPtr evt, IntPtr userData);

	[DllImport(Carbon)]
	private static extern IntPtr GetApplicationEventTarget();

	[DllImport(Carbon)]
	private static extern int InstallEventHandler(
		IntPtr target, EventHandlerProc handler, nuint numTypes, EventTypeSpec[] list,
		IntPtr userData, out IntPtr outRef);

	[DllImport(Carbon)]
	private static extern int RegisterEventHotKey(
		uint code, uint mods, EventHotKeyID id, IntPtr target, uint options, out IntPtr outRef);

	[DllImport(Carbon)]
	private static extern int UnregisterEventHotKey(IntPtr hotKey);

	private EventHandlerProc? _handler; // 関数ポインタにマーシャルされるため GC されないよう保持
	private GCHandle _selfHandle;       // static コールバックへ this を渡すためのハンドル（userData 経由）
	private IntPtr _eventHandlerRef;
	private IntPtr _hotKeyRef;
	private bool _handlerInstalled;

	public bool IsSupported => true;

	public event Action? Pressed;

	public bool Register(string? hotkey)
	{
		if (!EnsureHandlerInstalled())
			return false;

		// 既存登録を解除してから新規登録する
		Unregister();

		if (!TryParse(hotkey, out var mods, out var code))
			return false; // 空・不正は「解除のみ」として扱う

		var id = new EventHotKeyID { signature = Signature, id = 1 };
		var status = RegisterEventHotKey(code, mods, id, GetApplicationEventTarget(), 0, out _hotKeyRef);
		if (status != 0)
		{
			_hotKeyRef = IntPtr.Zero;
			return false;
		}
		return true;
	}

	public void Unregister()
	{
		if (_hotKeyRef != IntPtr.Zero)
		{
			UnregisterEventHotKey(_hotKeyRef);
			_hotKeyRef = IntPtr.Zero;
		}
	}

	private bool EnsureHandlerInstalled()
	{
		if (_handlerInstalled)
			return true;

		_handler = OnHotKeyEvent; // フィールド保持で関数ポインタの寿命を確保
		if (!_selfHandle.IsAllocated)
			_selfHandle = GCHandle.Alloc(this); // DI シングルトンなのでアプリ終了まで保持してよい
		var spec = new[] { new EventTypeSpec { eventClass = kEventClassKeyboard, eventKind = kEventHotKeyPressed } };
		var status = InstallEventHandler(
			GetApplicationEventTarget(), _handler, (nuint)spec.Length, spec,
			GCHandle.ToIntPtr(_selfHandle), out _eventHandlerRef);
		_handlerInstalled = status == 0;
		return _handlerInstalled;
	}

	// Carbon のホットキーイベントはメインスレッド（UIスレッド）で配信される。
	// Release は Mono が AOT-only で動くため、ネイティブから呼ばれるコールバックは
	// static + [MonoPInvokeCallback] でないと wrapper の実行時 JIT を試みて
	// ExecutionEngineException → 起動即クラッシュになる（インスタンスは userData で受け取る）
	[MonoPInvokeCallback(typeof(EventHandlerProc))]
	private static int OnHotKeyEvent(IntPtr callRef, IntPtr evt, IntPtr userData)
	{
		// 登録するホットキーは1つだけなので、押下イベント＝対象とみなす
		if (GCHandle.FromIntPtr(userData).Target is GlobalHotkeyService svc)
		{
			try { svc.Pressed?.Invoke(); }
			catch (Exception) { /* ベストエフォート。例外を Carbon 側へ伝播させない */ }
		}
		return 0; // noErr
	}

	private static bool TryParse(string? hotkey, out uint mods, out uint code)
	{
		mods = 0;
		code = 0;
		if (string.IsNullOrWhiteSpace(hotkey))
			return false;

		string? keyToken = null;
		foreach (var part in hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			switch (part)
			{
				case "Ctrl": mods |= controlKey; break;
				case "Alt": mods |= optionKey; break;
				case "Shift": mods |= shiftKey; break;
				case "Cmd": mods |= cmdKey; break;
				case "Win": mods |= cmdKey; break; // 他OSで保存された設定の保険（Win→Cmd）
				default: keyToken = part; break;
			}
		}

		if (keyToken is null || mods == 0)
			return false; // 修飾キーと通常キーの両方が必要

		return TryKeyToCode(keyToken, out code);
	}

	// Settings.razor の NormalizeHotkeyKey が出力する表記を Carbon の仮想キーコード(kVK_*)へ対応づける
	private static bool TryKeyToCode(string key, out uint code)
	{
		code = 0;
		if (key.Length == 1)
		{
			var c = char.ToUpperInvariant(key[0]);
			if (c is >= 'A' and <= 'Z') { code = Letters[c - 'A']; return true; }
			if (c is >= '0' and <= '9') { code = Digits[c - '0']; return true; }
		}
		if (key.Length is >= 2 and <= 3 && key[0] == 'F'
			&& int.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 20)
		{
			code = FKeys[n - 1];
			return true;
		}
		switch (key)
		{
			case "Up": code = 126; return true;
			case "Down": code = 125; return true;
			case "Left": code = 123; return true;
			case "Right": code = 124; return true;
			case "Enter": code = 36; return true;
			case "Space": code = 49; return true;
			case "Esc": code = 53; return true;
			case "Delete": code = 117; return true; // Forward Delete
			case "Insert": code = 114; return true; // Help（Insert 相当）
			case "Home": code = 115; return true;
			case "End": code = 119; return true;
			case "PageUp": code = 116; return true;
			case "PageDown": code = 121; return true;
			case "Tab": code = 48; return true;
			default: return false;
		}
	}

	// kVK_ANSI_* : index 0='A' … 25='Z'
	private static readonly uint[] Letters =
	{
		0, 11, 8, 2, 14, 3, 5, 4, 34, 38, 40, 37, 46,
		45, 31, 35, 12, 15, 1, 17, 32, 9, 13, 7, 16, 6,
	};

	// kVK_ANSI_0..9 : index 0='0' … 9='9'
	private static readonly uint[] Digits = { 29, 18, 19, 20, 21, 23, 22, 26, 28, 25 };

	// kVK_F1..F20 : index 0='F1' … 19='F20'
	private static readonly uint[] FKeys =
	{
		122, 120, 99, 118, 96, 97, 98, 100, 101, 109,
		103, 111, 105, 107, 113, 106, 64, 79, 80, 90,
	};
}
