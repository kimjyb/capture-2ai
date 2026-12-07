using Foundation;
using static Capture2AI.Services.ObjCInterop;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst のメニューバー常駐アイコン（画面右上）。AppKit の NSStatusBar を
/// Objective-C ランタイム経由で使う（ObjCInterop 参照）。
/// アイコンクリックでメニュー（キャプチャ／履歴／設定／表示／終了）を表示する。
/// NSStatusBar はメインスレッド前提だが、本サービスは App.xaml.cs の結線で
/// 常に MainThread 経由で呼ばれる。
/// </summary>
public class TrayIconService : ITrayIconService
{
	private const double NSVariableStatusItemLength = -1;

	private IntPtr _statusItem;
	private MenuTarget? _target; // メニュー action の受け口。GC されないようフィールド保持

	public bool IsSupported => true;

	/// <summary>
	/// 履歴サブメニューへ出す直近項目（新しい順・最大10件に切り詰めて表示）。
	/// メニューが開かれるたびメインスレッドで同期呼び出しされるため、重い処理を入れないこと。
	/// </summary>
	public Func<IReadOnlyList<TrayHistoryItem>>? RecentHistoryProvider { get; set; }

	public event Action<CaptureSource>? CaptureRequested;
	public event Action? EditorRequested;
	public event Action? HistoryRequested;
	public event Action? SettingsRequested;
	public event Action? ShowRequested;
	public event Action? ExitRequested;

	/// <summary>履歴サブメニューの項目クリック。引数は HistoryEntry.Id。</summary>
	public event Action<string>? HistoryCopyRequested;

	public void Show()
	{
		if (_statusItem != IntPtr.Zero)
			return; // 冪等

		var statusBar = Send(Cls("NSStatusBar"), Sel("systemStatusBar"));
		var item = Send(statusBar, Sel("statusItemWithLength:"), NSVariableStatusItemLength);
		if (item == IntPtr.Zero)
			return;

		// macOS 10.12 以降、NSStatusItem は解放されるとバーから消えるため自前で retain して保持する
		Send(item, Sel("retain"));
		_statusItem = item;

		ConfigureButton(item);

		_target ??= new MenuTarget(this);
		var menu = BuildMenu();
		Send(item, Sel("setMenu:"), menu);
		Send(menu, Sel("release")); // setMenu: が retain するので alloc 分を手放す
	}

	public void Hide()
	{
		if (_statusItem == IntPtr.Zero)
			return;

		var statusBar = Send(Cls("NSStatusBar"), Sel("systemStatusBar"));
		Send(statusBar, Sel("removeStatusItem:"), _statusItem);
		Send(_statusItem, Sel("release"));
		_statusItem = IntPtr.Zero;
	}

	private void ConfigureButton(IntPtr item)
	{
		var button = Send(item, Sel("button"));
		if (button == IntPtr.Zero)
			return;

		using var symbol = new NSString("text.viewfinder");
		var image = Send(Cls("NSImage"), Sel("imageWithSystemSymbolName:accessibilityDescription:"),
			symbol.Handle, IntPtr.Zero);
		if (image != IntPtr.Zero)
		{
			Send(image, Sel("setTemplate:"), true); // メニューバーの明暗テーマへ自動追従させる
			Send(button, Sel("setImage:"), image);
		}
		else
		{
			using var title = new NSString("C2T"); // SF Symbols が引けない環境向けの文字フォールバック
			Send(button, Sel("setTitle:"), title.Handle);
		}

		using var tooltip = new NSString("Capture2AI");
		Send(button, Sel("setToolTip:"), tooltip.Handle);
	}

	private IntPtr BuildMenu()
	{
		var menu = Send(Send(Cls("NSMenu"), Sel("alloc")), Sel("init"));
		Send(menu, Sel("setAutoenablesItems:"), false);
		// 絵文字をアイコンとしてラベル先頭に付ける（アプリ内ボタンと図柄を揃える）。
		// 全画面／ウィンドウキャプチャは Windows 専用機能（macは未対応）のためメニューには出さない。
		AddItem(menu, "📷 キャプチャ", "onTrayCapture:");
		AddItem(menu, "🖊️ 画像編集", "onTrayEditor:");
		AddSeparator(menu);
		AddHistorySubmenu(menu);
		AddItem(menu, "⚙️ 設定", "onTraySettings:");
		AddSeparator(menu);
		AddItem(menu, "🔼 表示", "onTrayShow:");
		AddSeparator(menu);
		AddItem(menu, "❌ 終了", "onTrayExit:");
		return menu;
	}

	// 「履歴」をサブメニュー化する。中身は開かれる直前に menuNeedsUpdate:（NSMenuDelegate）で毎回作り直す。
	private void AddHistorySubmenu(IntPtr menu)
	{
		using var title = new NSString("🕘 履歴");
		using var keyEquivalent = new NSString("");
		var parent = Send(Send(Cls("NSMenuItem"), Sel("alloc")),
			Sel("initWithTitle:action:keyEquivalent:"), title.Handle, IntPtr.Zero, keyEquivalent.Handle);
		var submenu = Send(Send(Cls("NSMenu"), Sel("alloc")), Sel("init"));
		Send(submenu, Sel("setAutoenablesItems:"), false);
		Send(submenu, Sel("setDelegate:"), _target!.Handle); // NSMenu.delegate は weak 参照（_target はフィールド保持で生存）
		Send(parent, Sel("setSubmenu:"), submenu);
		Send(submenu, Sel("release")); // setSubmenu: が retain するので alloc 分を手放す
		Send(menu, Sel("addItem:"), parent);
		Send(parent, Sel("release")); // addItem: が retain するので alloc 分を手放す
	}

	// 履歴サブメニューの中身を最新の状態で作り直す（メニューが開かれる直前に呼ばれる）。
	private void PopulateHistoryMenu(IntPtr submenu)
	{
		Send(submenu, Sel("removeAllItems"));
		AddItem(submenu, "🔼 履歴画面を開く", "onTrayHistory:");
		AddSeparator(submenu);

		var items = RecentHistoryProvider?.Invoke();
		if (items is null || items.Count == 0)
		{
			using var empty = new NSString("（履歴はありません）");
			using var emptyKey = new NSString("");
			var placeholder = Send(Send(Cls("NSMenuItem"), Sel("alloc")),
				Sel("initWithTitle:action:keyEquivalent:"), empty.Handle, IntPtr.Zero, emptyKey.Handle);
			Send(placeholder, Sel("setEnabled:"), false);
			Send(submenu, Sel("addItem:"), placeholder);
			Send(placeholder, Sel("release"));
			return;
		}

		foreach (var entry in items.Take(10))
		{
			using var itemTitle = new NSString(entry.Label);
			using var itemKey = new NSString("");
			var item = Send(Send(Cls("NSMenuItem"), Sel("alloc")),
				Sel("initWithTitle:action:keyEquivalent:"), itemTitle.Handle, Sel("onTrayHistoryCopy:"), itemKey.Handle);
			Send(item, Sel("setTarget:"), _target!.Handle);
			using var rep = new NSString(entry.Id);
			Send(item, Sel("setRepresentedObject:"), rep.Handle); // setRepresentedObject: は strong 参照
			Send(submenu, Sel("addItem:"), item);
			Send(item, Sel("release"));
		}
	}

	private void AddItem(IntPtr menu, string title, string action)
	{
		using var itemTitle = new NSString(title);
		using var keyEquivalent = new NSString("");
		var item = Send(Send(Cls("NSMenuItem"), Sel("alloc")),
			Sel("initWithTitle:action:keyEquivalent:"), itemTitle.Handle, Sel(action), keyEquivalent.Handle);
		Send(item, Sel("setTarget:"), _target!.Handle);
		Send(menu, Sel("addItem:"), item);
		Send(item, Sel("release")); // addItem: が retain するので alloc 分を手放す
	}

	private static void AddSeparator(IntPtr menu)
	{
		Send(menu, Sel("addItem:"), Send(Cls("NSMenuItem"), Sel("separatorItem")));
	}

	// ネストクラスからは field-like event を直接 Invoke できないため、Raise 経由で発火する
	private void RaiseCapture(CaptureSource source) => CaptureRequested?.Invoke(source);
	private void RaiseEditor() => EditorRequested?.Invoke();
	private void RaiseHistory() => HistoryRequested?.Invoke();
	private void RaiseSettings() => SettingsRequested?.Invoke();
	private void RaiseShow() => ShowRequested?.Invoke();
	private void RaiseExit() => ExitRequested?.Invoke();
	private void RaiseHistoryCopy(string id) => HistoryCopyRequested?.Invoke(id);

	/// <summary>
	/// NSMenuItem の action を受ける Objective-C 側 target。
	/// Catalyst の registrar が Export したセレクタを AppKit から呼べるよう公開する。
	/// メニュー action はメインスレッドで配信される。
	/// </summary>
	private sealed class MenuTarget : NSObject
	{
		private readonly TrayIconService _owner;

		public MenuTarget(TrayIconService owner) => _owner = owner;

		[Export("onTrayCapture:")]
		public void OnCapture(NSObject sender) => _owner.RaiseCapture(CaptureSource.Region);

		[Export("onTrayEditor:")]
		public void OnEditor(NSObject sender) => _owner.RaiseEditor();

		[Export("onTrayHistory:")]
		public void OnHistory(NSObject sender) => _owner.RaiseHistory();

		[Export("onTraySettings:")]
		public void OnSettings(NSObject sender) => _owner.RaiseSettings();

		[Export("onTrayShow:")]
		public void OnShow(NSObject sender) => _owner.RaiseShow();

		// NSMenuDelegate: 履歴サブメニューが開かれる直前に中身を最新化する
		[Export("menuNeedsUpdate:")]
		public void MenuNeedsUpdate(NSObject menu) => _owner.PopulateHistoryMenu(menu.Handle);

		[Export("onTrayHistoryCopy:")]
		public void OnHistoryCopy(NSObject sender)
		{
			var rep = Send(sender.Handle, Sel("representedObject"));
			if (rep == IntPtr.Zero)
				return;
			var id = NSString.FromHandle(rep);
			if (!string.IsNullOrEmpty(id))
				_owner.RaiseHistoryCopy(id);
		}

		[Export("onTrayExit:")]
		public void OnExit(NSObject sender)
		{
			_owner.RaiseExit();
			// MAUI の Application.Quit() は Mac Catalyst では機能しないため、AppKit 側で確実に終了する。
			// terminate: は通常の終了経路なので、シーン破棄→Window.Destroying の後片付けも走る。
			Send(Send(Cls("NSApplication"), Sel("sharedApplication")), Sel("terminate:"), IntPtr.Zero);
		}
	}
}

/// <summary>トレイの履歴サブメニュー1項目。Id は HistoryEntry.Id、Label は1行表示用テキスト。</summary>
public sealed record TrayHistoryItem(string Id, string Label);
