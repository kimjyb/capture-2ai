using System.Runtime.InteropServices;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst の SDK に束縛が無い AppKit クラス（NSStatusBar / NSWindow 等）を
/// Objective-C ランタイム経由で直接呼ぶための最小ヘルパー。
/// Catalyst の UIKit は AppKit の上で動作するため、AppKit はプロセスへ常にロードされている
/// （GlobalHotkeyService の Carbon と同じく「SDK 非収録でも実行時には実在する」）。
/// objc_msgSend は呼び先のシグネチャに合わせた P/Invoke を静的に用意して使い分ける。
/// </summary>
internal static class ObjCInterop
{
	private const string LibObjC = "/usr/lib/libobjc.A.dylib";

	[DllImport(LibObjC)]
	private static extern IntPtr objc_getClass(string name);

	[DllImport(LibObjC)]
	private static extern IntPtr sel_registerName(string name);

	[DllImport(LibObjC)]
	private static extern IntPtr object_getClassName(IntPtr obj);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern IntPtr Send(IntPtr receiver, IntPtr selector);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg1, IntPtr arg2);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg1, IntPtr arg2, IntPtr arg3);

	// CGFloat（double）引数用（例: statusItemWithLength:, setAlphaValue:）
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern IntPtr Send(IntPtr receiver, IntPtr selector, double arg);

	// NSUInteger 引数用（例: objectAtIndex:）
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern IntPtr Send(IntPtr receiver, IntPtr selector, nuint arg);

	// BOOL 引数用（例: setTemplate:, activateIgnoringOtherApps:）
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern IntPtr Send(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool arg);

	// BOOL 戻り値用（例: isMiniaturized）
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	public static extern bool SendBool(IntPtr receiver, IntPtr selector);

	// NSUInteger 戻り値用（例: count）
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern nuint SendNUInt(IntPtr receiver, IntPtr selector);

	// NSInteger 戻り値用（例: runModal。NSModalResponse は NSInteger で、キャンセルは負値を取り得る）
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	public static extern nint SendNInt(IntPtr receiver, IntPtr selector);

	public static IntPtr Cls(string name) => objc_getClass(name);

	public static IntPtr Sel(string name) => sel_registerName(name);

	public static string ClassNameOf(IntPtr obj) =>
		obj == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(object_getClassName(obj)) ?? "";
}
