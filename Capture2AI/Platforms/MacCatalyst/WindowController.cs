using Foundation;
using UIKit;
using static Capture2AI.Services.ObjCInterop;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst のウィンドウ退避／復元。Catalyst の UIWindow をホストする AppKit の
/// NSWindow（UINSWindow）を Objective-C ランタイム経由で直接制御する。
/// 最小化（黄ボタン／Cmd+M）は NSWindowDidMiniaturizeNotification で検知し、
/// App.xaml.cs の結線がメニューバー常駐（TrayIconService.Show）→ HideToTray を呼ぶ。
/// </summary>
public class WindowController : IWindowController
{
	private bool _hiddenToTray;
	private long _hiddenAtTick;

	// 監視はアプリ存続中ずっと有効のため解除しない。トークンは GC 対策で保持する
	private readonly List<NSObject> _observers = new();

	public WindowController()
	{
		_observers.Add(NSNotificationCenter.DefaultCenter.AddObserver(
			new NSString("NSWindowDidMiniaturizeNotification"),
			_ => Minimized?.Invoke()));

		// 退避中（NSWindow を orderOut 済み）に Dock アイコンクリック等でアプリが
		// 再アクティブ化されたら復元する。復元しないと「Dock を押しても何も出ない」状態になる。
		// UIKit 側と AppKit 側のどちらの通知が届くかは状況に依るため両方を監視する
		// （Restore は冪等、_hiddenToTray ガードで余計な発火はしない）。
		_observers.Add(NSNotificationCenter.DefaultCenter.AddObserver(
			UIApplication.DidBecomeActiveNotification,
			_ => RestoreIfHidden()));
		_observers.Add(NSNotificationCenter.DefaultCenter.AddObserver(
			new NSString("NSApplicationDidBecomeActiveNotification"),
			_ => RestoreIfHidden()));
	}

	public bool IsSupported => true;

	public event Action? Minimized;

	// Mac はコンストラクタで最小化通知（NSWindowDidMiniaturizeNotification）を購読済みのため何もしない（冪等）。
	public void Initialize() { }

	public void Restore()
	{
		var window = FindHostWindow();
		if (window == IntPtr.Zero)
			return;

		if (SendBool(window, Sel("isMiniaturized")))
			Send(window, Sel("deminiaturize:"), IntPtr.Zero);
		Send(window, Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
		Send(Send(Cls("NSApplication"), Sel("sharedApplication")),
			Sel("activateIgnoringOtherApps:"), true);
		_hiddenToTray = false;
	}

	public void HideToTray()
	{
		var window = FindHostWindow();
		if (window == IntPtr.Zero)
			return;

		// 最小化完了通知の後に呼ばれるため、いったん Dock から戻して（deminiaturize）から隠す。
		// 戻す瞬間の再表示はアルファ 0 で見えないようにする。
		// orderOut: ではなく NSApp hide: を使う: orderOut だとアプリがアクティブなまま残り、
		// deminiaturize が誘発する再アクティブ化通知（DidBecomeActive）を下の RestoreIfHidden が
		// 拾って即復元してしまうレースがある。hide: はアプリごと非アクティブ化するため、
		// 以後の DidBecomeActive は「ユーザーが Dock 等で呼び戻した」ときだけ届く。
		Send(window, Sel("setAlphaValue:"), 0.0);
		if (SendBool(window, Sel("isMiniaturized")))
			Send(window, Sel("deminiaturize:"), IntPtr.Zero);
		Send(Send(Cls("NSApplication"), Sel("sharedApplication")), Sel("hide:"), IntPtr.Zero);
		Send(window, Sel("setAlphaValue:"), 1.0);
		_hiddenToTray = true;
		_hiddenAtTick = Environment.TickCount64;
	}

	private void RestoreIfHidden()
	{
		if (!_hiddenToTray)
			return;
		// 退避処理そのものが発した再アクティブ化通知（deminiaturize 由来・次の runloop で遅延配送）を
		// 誤って「ユーザーの呼び戻し」と解釈して即復元しないよう、退避直後の通知は無視する。
		if (Environment.TickCount64 - _hiddenAtTick < 1500)
			return;
		Restore();
	}

	// Catalyst の UIWindow をホストする NSWindow（UINSWindow）を NSApplication.windows から探す。
	// 本アプリは単一ウィンドウなので、UINSWindow が見つからなければ先頭の NSWindow へフォールバック
	private static IntPtr FindHostWindow()
	{
		var app = Send(Cls("NSApplication"), Sel("sharedApplication"));
		if (app == IntPtr.Zero)
			return IntPtr.Zero;

		var windows = Send(app, Sel("windows"));
		if (windows == IntPtr.Zero)
			return IntPtr.Zero;

		var count = (int)SendNUInt(windows, Sel("count"));
		var fallback = IntPtr.Zero;
		for (var i = 0; i < count; i++)
		{
			var candidate = Send(windows, Sel("objectAtIndex:"), (nuint)i);
			if (ClassNameOf(candidate).Contains("UINSWindow"))
				return candidate;
			if (fallback == IntPtr.Zero)
				fallback = candidate;
		}
		return fallback;
	}
}
