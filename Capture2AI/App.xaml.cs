using Capture2AI.Services;
using Capture2AI.Services.LiveAnalysis;
using Capture2AI.Shared;
using Serilog;

namespace Capture2AI;

public partial class App : Application
{
	public App()
	{
		// プロセス全体の最後の砦: UI スレッド外・fire-and-forget Task の未処理例外を必ずログファイルへ残す。
		// 静的 Log.Logger は MauiProgram でファイルシンクへ設定済み（未設定でも no-op で安全）。
		InstallGlobalExceptionHandlers();

		// i18n: 起動時に保存済みの UI 表示言語を適用する（BlazorWebView 描画前）。
		// キーは SettingsService.UiLanguageKey ("ui_culture") と一致させる。未保存/未知は ja。
		AppLanguages.ApplyCulture(Preferences.Default.Get("ui_culture", AppLanguages.DefaultCulture));

		InitializeComponent();
	}

	private static bool _handlersInstalled;
	private static void InstallGlobalExceptionHandlers()
	{
		if (_handlersInstalled)
			return;
		_handlersInstalled = true;
		AppDomain.CurrentDomain.UnhandledException += (_, e) =>
			Log.Fatal(e.ExceptionObject as Exception, "AppDomain unhandled exception (terminating={Terminating})", e.IsTerminating);
		TaskScheduler.UnobservedTaskException += (_, e) =>
		{
			Log.Error(e.Exception, "unobserved task exception");
			e.SetObserved();
		};
		// 終了時にファイルシンクを確実にフラッシュ（最後のログ行を落とさない）。
		AppDomain.CurrentDomain.ProcessExit += (_, _) => Log.CloseAndFlush();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new MainPage())
		{
			Title = $"Capture2AI ({BuildInfo.BuildLabel})",
			Width = 560,
			Height = 720,
			MinimumWidth = 460,
			MinimumHeight = 520,
		};

		var services = IPlatformApplication.Current?.Services;
		if (services is not null)
			WireUpShell(window, services);

		return window;
	}

	// クリップボード監視・グローバルホットキー・トレイ常駐をウィンドウのライフサイクルへ結線する
	private static void WireUpShell(Window window, IServiceProvider services)
	{
		var monitor = services.GetService<IClipboardMonitor>();
		var hotkey = services.GetService<IGlobalHotkeyService>();
		var tray = services.GetService<ITrayIconService>();
		var windowController = services.GetService<IWindowController>();
		var shell = services.GetService<AppShellEvents>();
		var settings = services.GetService<SettingsService>();
		var liveAnalysis = services.GetService<LiveAnalysisCoordinatorService>();

		void Restore() => MainThread.BeginInvokeOnMainThread(() => windowController?.Restore());
		void RestoreAndCapture(CaptureSource source) => MainThread.BeginInvokeOnMainThread(() =>
		{
			windowController?.Restore();
			shell?.RequestCapture(source);
		});
		void RestoreAndNavigate(string route) => MainThread.BeginInvokeOnMainThread(() =>
		{
			windowController?.Restore();
			shell?.RequestNavigate(route);
		});

		// クリップボード監視は冪等。終了時のみ停止（Windowsは常時、Macは内部でフォアグラウンド時のみ動作）。
		// ホットキー登録も冪等（既存解除→再登録）なので、設定変更後の Activated でも安全に最新化される。
		window.Activated += (_, _) =>
		{
			// 初回アクティブ化で最小化検知フックを確立する（これが無いと初回最小化でトレイ退避が発火しない）。冪等。
			// クリップボード監視/ホットキー/ネイティブフック初期化の失敗でウィンドウ起動を巻き込まない。
			try
			{
				windowController?.Initialize();
				monitor?.Start();
				hotkey?.Register(settings?.CaptureHotkey);
			}
			catch (Exception ex)
			{
				Log.Error(ex, "window activation setup failed");
			}
		};
		window.Destroying += (_, _) =>
		{
			try
			{
				monitor?.Stop();
				hotkey?.Unregister();
				tray?.Hide();
				if (liveAnalysis is not null)
					_ = liveAnalysis.StopAllAsync();
			}
			catch (Exception ex)
			{
				Log.Error(ex, "window cleanup on destroy failed");
			}
		};

		if (hotkey is not null)
			hotkey.Pressed += () => RestoreAndCapture(CaptureSource.Region);

		if (tray is not null)
		{
			tray.CaptureRequested += RestoreAndCapture;
			tray.EditorRequested += () => RestoreAndNavigate("editor");
			tray.HistoryRequested += () => RestoreAndNavigate("history");
			tray.SettingsRequested += () => RestoreAndNavigate("settings");
			tray.ShowRequested += Restore;
			tray.ExitRequested += () => MainThread.BeginInvokeOnMainThread(() =>
			{
				tray.Hide();
				// Quit は Mac Catalyst では未サポート（Mac は TrayIconService 側の terminate: で終了する）
				try { Application.Current?.Quit(); }
				catch (NotSupportedException) { }
					catch (Exception ex) { Log.Error(ex, "application quit failed"); }
			});
		}

		// 最小化されたらトレイへ退避する（トレイが使えるプラットフォームのみ）
		if (windowController is not null && tray is { IsSupported: true })
		{
			windowController.Minimized += () => MainThread.BeginInvokeOnMainThread(() =>
			{
				tray.Show();
				windowController.HideToTray();
			});
		}

		if (shell is not null)
			shell.RestoreWindowRequested += Restore;

#if MACCATALYST
		// トレイの履歴サブメニュー（Mac）: 直近10件を表示し、ワンクリックで内容をクリップボードへコピーする。
		// NSMenu の menuNeedsUpdate: は同期呼び出しのため、履歴は Changed イベント駆動で
		// スナップショットを持ち、メニュー表示時は同期返却する（表示のたびの I/O を避ける）。
		if (tray is TrayIconService macTray && services.GetService<HistoryService>() is { } history)
		{
			var imageClipboard = services.GetService<IImageClipboardService>();
			IReadOnlyList<HistoryEntry> snapshot = [];
			async void RefreshHistorySnapshot()
			{
				try
				{
					snapshot = await history.GetAllAsync();
				}
				catch (Exception ex)
				{
					Log.Warning(ex, "tray history snapshot refresh failed");
				}
			}
			history.Changed += (_, _) => RefreshHistorySnapshot();
			RefreshHistorySnapshot();

			macTray.RecentHistoryProvider = () =>
				snapshot.Take(10).Select(e => new TrayHistoryItem(e.Id, TrayHistoryLabel(e))).ToList();
			macTray.HistoryCopyRequested += id => _ = CopyHistoryEntryToClipboardAsync(history, imageClipboard, id);
		}
#endif
	}

#if MACCATALYST
	// トレイ表示用の1行ラベル。改行・連続空白を潰し、長文は40文字で省略する。
	private static string TrayHistoryLabel(HistoryEntry e)
	{
		var prefix = e.Source switch
		{
			HistorySource.Capture => "📷 ",
			HistorySource.ClipboardImage => "🖼 ",
			_ => "📋 ",
		};
		if (string.IsNullOrWhiteSpace(e.Text))
			return $"{prefix}画像 {e.Timestamp.ToLocalTime():M/d HH:mm}";
		var collapsed = string.Join(' ', e.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		return prefix + (collapsed.Length <= 40 ? collapsed : collapsed[..40] + "…");
	}

	// テキストがある履歴はテキストを、画像のみの履歴は画像本体をクリップボードへコピーする。
	private static async Task CopyHistoryEntryToClipboardAsync(
		HistoryService history, IImageClipboardService? imageClipboard, string id)
	{
		try
		{
			var entries = await history.GetAllAsync();
			var entry = entries.FirstOrDefault(e => e.Id == id);
			if (entry is null)
				return;
			if (!string.IsNullOrWhiteSpace(entry.Text))
			{
				await Clipboard.Default.SetTextAsync(entry.Text);
				return;
			}
			if (imageClipboard is not null && history.GetImagePath(entry) is { } path && File.Exists(path))
				await imageClipboard.SetImageAsync(await File.ReadAllBytesAsync(path));
		}
		catch (Exception ex)
		{
			Log.Warning(ex, "tray history copy failed for {Id}", id);
		}
	}
#endif
}
