using Capture2AI.Services;
using Capture2AI.Services.LiveAnalysis;
using Capture2AI.Services.Providers;
using Microsoft.Extensions.Logging;
using Capture2AI.Shared.Abstractions;
using Capture2AI.Services.Platform;
using Microsoft.Maui.Storage;
using Serilog;
using Serilog.Events;

namespace Capture2AI;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
			});

		builder.Services.AddMauiBlazorWebView();

		// 構造化ロギング: 本番(Release)でも未処理例外・各サービスの警告/エラーをユーザーのアプリデータ配下
		// （logs/）へローリング出力する。Release はこれまでロガー未設定だったため共有サービスへ注入した
		// ILogger<T> が no-op だった。Serilog を常時有効化して恒久的に残す。静的 Log.Logger も設定し、
		// App.xaml.cs のプロセス全体ハンドラ（AppDomain/TaskScheduler）から同じシンクへ書けるようにする。
		try
		{
			var logDir = Path.Combine(FileSystem.AppDataDirectory, "logs");
			Directory.CreateDirectory(logDir);
			var fileLogger = new LoggerConfiguration()
#if DEBUG
				// 開発ステージ段階ではシステム動作ログまで出力する
				.MinimumLevel.Debug()
#else
				// 正式版（Release）ではエラーのみログ出力する
				.MinimumLevel.Error()
#endif
				.MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
				.Enrich.FromLogContext()
				.WriteTo.File(
					Path.Combine(logDir, "ctc-.log"),
					rollingInterval: RollingInterval.Day,
					retainedFileCountLimit: 7,
					fileSizeLimitBytes: 8L * 1024 * 1024,
					rollOnFileSizeLimit: true)
				.CreateLogger();
			Log.Logger = fileLogger;
			builder.Logging.AddSerilog(fileLogger, dispose: false);
		}
		catch
		{
			// ロギング初期化に失敗してもアプリ起動は止めない（ログが出ないだけ）。
		}

		// i18n: 共有 RCL の Resources/AppStrings.*.resx を IStringLocalizer で参照する（中立=日本語）。
		// 起動時のカルチャー適用は App コンストラクタ（保存済み ui_culture を読み AppLanguages.ApplyCulture）で行う。
		builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");

		// 段階2.2: 抽象IF → MAUI 実装アダプタ（Shared へ移したサービスが依存）
		builder.Services.AddSingleton<ISecureSettingsStore, MauiSecureSettingsStore>();
		builder.Services.AddSingleton<IAppDataPaths, MauiAppDataPaths>();
		builder.Services.AddSingleton<ITextClipboard, MauiTextClipboard>();

		// プラットフォームごとの実装は Platforms/Windows・Platforms/MacCatalyst の同名クラスが選ばれる
		builder.Services.AddSingleton<IScreenCaptureService, ScreenCaptureService>();
		builder.Services.AddSingleton<IImageThumbnailer, ImageThumbnailer>();
		builder.Services.AddSingleton<IImageClipboardService, ImageClipboardService>();
		builder.Services.AddSingleton<IClipboardMonitor, ClipboardMonitor>();
		builder.Services.AddSingleton<IGlobalHotkeyService, GlobalHotkeyService>();
		builder.Services.AddSingleton<ITrayIconService, TrayIconService>();
		builder.Services.AddSingleton<IWindowController, WindowController>();
		builder.Services.AddSingleton<IStartupLauncher, StartupLauncher>();
		builder.Services.AddSingleton<IImageEncoder, ImageEncoder>();
		builder.Services.AddSingleton<IImageFrameDecorator, ImageFrameDecorator>();
		builder.Services.AddSingleton<IImageFileSaver, ImageFileSaver>();
		builder.Services.AddSingleton<IFolderPicker, FolderPickerService>();

		builder.Services.AddSingleton<HistoryService>();
		builder.Services.AddSingleton(sp => new SettingsService(
			sp.GetRequiredService<ISecureSettingsStore>(),
			defaultCaptureHotkey: OperatingSystem.IsWindows() ? SettingsService.PrintScreenHotkey : ""));

		builder.Services.AddSingleton<CodexOcrBackend>();
		builder.Services.AddSingleton<AntigravityOcrBackend>();
		builder.Services.AddSingleton<ClaudeCodeOcrBackend>();
		builder.Services.AddSingleton(sp => new LocalLlmOcrBackend(
			new HttpClient { Timeout = TimeSpan.FromMinutes(3) },
			sp.GetRequiredService<SettingsService>()));
		builder.Services.AddSingleton(sp => new OpenAiApiOcrBackend(
			new HttpClient { Timeout = TimeSpan.FromMinutes(3) },
			sp.GetRequiredService<SettingsService>()));
		builder.Services.AddSingleton(sp => new AnthropicApiOcrBackend(
			new HttpClient { Timeout = TimeSpan.FromMinutes(3) },
			sp.GetRequiredService<SettingsService>()));
		builder.Services.AddSingleton(sp => new GeminiApiOcrBackend(
			new HttpClient { Timeout = TimeSpan.FromMinutes(3) },
			sp.GetRequiredService<SettingsService>()));
		builder.Services.AddSingleton<IOcrBackend>(sp => new RoutingOcrBackend(
			sp.GetRequiredService<SettingsService>(),
			new Dictionary<AiProvider, IOcrBackend>
			{
				[AiProvider.Codex] = sp.GetRequiredService<CodexOcrBackend>(),
				[AiProvider.Antigravity] = sp.GetRequiredService<AntigravityOcrBackend>(),
				[AiProvider.ClaudeCode] = sp.GetRequiredService<ClaudeCodeOcrBackend>(),
				[AiProvider.LocalLlm] = sp.GetRequiredService<LocalLlmOcrBackend>(),
				[AiProvider.OpenAiApi] = sp.GetRequiredService<OpenAiApiOcrBackend>(),
				[AiProvider.AnthropicApi] = sp.GetRequiredService<AnthropicApiOcrBackend>(),
				[AiProvider.GeminiApi] = sp.GetRequiredService<GeminiApiOcrBackend>(),
			}));

		builder.Services.AddSingleton<CaptureAutoSaveService>();
		builder.Services.AddSingleton(sp => new CaptureWorkflowService(
			sp.GetRequiredService<ITextClipboard>(),
			sp.GetRequiredService<IScreenCaptureService>(),
			sp.GetRequiredService<IClipboardMonitor>(),
			sp.GetRequiredService<IImageClipboardService>(),
			sp.GetRequiredService<IOcrBackend>(),
			auth: null,
			sp.GetRequiredService<HistoryService>(),
			sp.GetRequiredService<SettingsService>(),
			sp.GetRequiredService<ILogger<CaptureWorkflowService>>(),
			sp.GetRequiredService<CaptureAutoSaveService>(),
			sp.GetRequiredService<IImageFrameDecorator>()));
		builder.Services.AddSingleton<AppShellEvents>();
		builder.Services.AddSingleton<EditorSessionService>();

		// 随時分析（Live Analysis）: 画面範囲選択/監視 + ローカル SQLite DB + 複数タブ制御
		builder.Services.AddSingleton<ILiveScreenRegionService, LiveScreenRegionService>();
		builder.Services.AddSingleton<FrameChangeDetector>();
		builder.Services.AddSingleton<ILiveAnalysisRepository, SqliteLiveAnalysisRepository>();
		builder.Services.AddSingleton<LiveAnalysisCoordinatorService>();

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
