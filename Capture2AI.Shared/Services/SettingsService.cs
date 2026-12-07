namespace Capture2AI.Services;

using Capture2AI.Shared;
using Capture2AI.Shared.Abstractions;

// 段階2.2: MAUI 固有 API（SecureStorage/Preferences/EmbeddedSecrets）への直接依存を排し、
// ISecureSettingsStore 経由に書き換えた。セキュア＋平文フォールバックの実挙動は
// MAUI 実装アダプタ(MauiSecureSettingsStore)へ移設している（挙動不変）。
public class SettingsService(ISecureSettingsStore store, string defaultCaptureHotkey = "")
{
	private const string ModelPreferenceKey = "openai_model";
	private const string DesktopAiProviderKey = "desktop_ai_provider";
	private const string CodexModelPreferenceKey = "codex_model";
	private const string AntigravityModelPreferenceKey = "antigravity_model";
	private const string ClaudeCodeModelPreferenceKey = "claude_code_model";
	private const string LocalLlmBaseUrlKey = "local_llm_base_url";
	private const string LocalLlmModelKey = "local_llm_model";
	private const string LocalLlmApiKeySecretKey = "local_llm_api_key";
	private const string OpenAiApiBaseUrlKey = "openai_api_base_url";
	private const string OpenAiApiModelKey = "openai_api_model";
	private const string OpenAiApiKeySecretKey = "openai_api_key";
	private const string OpenAiApiReasoningEffortKey = "openai_api_reasoning_effort";
	private const string AnthropicApiBaseUrlKey = "anthropic_api_base_url";
	private const string AnthropicApiModelKey = "anthropic_api_model";
	private const string AnthropicApiKeySecretKey = "anthropic_api_key";
	private const string AnthropicApiReasoningEffortKey = "anthropic_api_reasoning_effort";
	private const string GeminiApiBaseUrlKey = "gemini_api_base_url";
	private const string GeminiApiModelKey = "gemini_api_model";
	private const string GeminiApiKeySecretKey = "gemini_api_key";
	private const string GeminiApiReasoningEffortKey = "gemini_api_reasoning_effort";
	private const string CodexReasoningEffortKey = "codex_reasoning_effort";
	private const string AntigravityReasoningEffortKey = "antigravity_reasoning_effort";
	private const string ClaudeCodeReasoningEffortKey = "claude_code_reasoning_effort";
	private const string LocalLlmReasoningEffortKey = "local_llm_reasoning_effort";
	private const string AdditionalPromptKey = "ocr_additional_prompt";
	private const string AutoOcrKey = "auto_ocr";
	private const string AutoTranslateKey = "auto_translate";
	private const string TargetLanguageKey = "translate_target_language";
	private const string ClipboardMonitorKey = "clipboard_monitor_enabled";
	private const string CaptureDelayKey = "capture_delay_seconds";
	private const string CaptureHotkeyKey = "capture_hotkey";
	private const string AutoLaunchEditorKey = "auto_launch_editor_after_capture";
	private const string UiLanguageKey = "ui_culture";
	private const string UiThemeKey = "ui_theme";
	private const string AutoSaveCaptureEnabledKey = "auto_save_capture_enabled";
	private const string AutoSaveCaptureFolderKey = "auto_save_capture_folder";
	private const string AutoSaveCaptureFormatKey = "auto_save_capture_format";
	private const string CaptureFrameModeKey = "capture_frame_mode";
	private const string CaptureFrameStrengthKey = "capture_frame_strength";
	private const string CaptureFrameColorKey = "capture_frame_color";
	private const string CaptureFrameAlwaysApplyKey = "capture_frame_always_apply";
	private const string RegionCaptureModeKey = "region_capture_mode";

	public const string DefaultModel = "gpt-4o-mini";
	public const string DefaultLocalLlmBaseUrl = "http://localhost:11434/v1";
	public const string DefaultOpenAiApiBaseUrl = "https://api.openai.com/v1";
	public const string DefaultOpenAiApiModel = "gpt-4o-mini";
	public const string DefaultAnthropicApiBaseUrl = "https://api.anthropic.com/v1";
	public const string DefaultAnthropicApiModel = "claude-sonnet-4-6";
	public const string DefaultGeminiApiBaseUrl = "https://generativelanguage.googleapis.com/v1beta";
	public const string DefaultGeminiApiModel = "gemini-2.5-flash";
	public const string DefaultLanguageCode = "en";
	public const string PrintScreenHotkey = "PrintScreen";

	/// <summary>遅延キャプチャで選べる最大待機秒数。</summary>
	public const int MaxCaptureDelaySeconds = 10;

	/// <summary>自動翻訳の翻訳先言語の選択肢。Code は保存用の安定キー、Label はUI表示、PromptName は翻訳指示文で使う英語名。</summary>
	public static readonly (string Code, string Label, string PromptName)[] SupportedLanguages =
	[
		("en", "英語", "English"),
		("ja", "日本語", "Japanese"),
		("zh-Hans", "中国語（簡体）", "Simplified Chinese"),
		("ko", "韓国語", "Korean"),
		("th", "タイ語", "Thai"),
		("vi", "ベトナム語", "Vietnamese"),
		("id", "インドネシア語", "Indonesian"),
		("ru", "ロシア語", "Russian"),
		("zh-Hant-TW", "中国語（繁体・台湾）", "Traditional Chinese (Taiwan)"),
	];

	/// <summary>言語コードから翻訳指示用の英語名を引く。未知のコードは英語にフォールバック。</summary>
	public static string GetLanguagePromptName(string code)
	{
		foreach (var lang in SupportedLanguages)
			if (lang.Code == code)
				return lang.PromptName;
		return "English";
	}

	/// <summary>
	/// 直近の読み込み／保存でセキュアストレージが使えず、平文フォールバックを使ったかどうか。
	/// 実体は ISecureSettingsStore 実装が追跡する（設定画面の注意表示に使う）。
	/// </summary>
	public bool UsingPlaintextFallback => store.UsingPlaintextFallback;

	// 段階5(ADR-0003, 案1): OpenAI キーはサーバ側で管理する。クライアントは個人キー/埋め込みキーを持たない。
	// 旧 GetApiKeyAsync/SetApiKeyAsync/EmbeddedApiKey/HasEmbeddedKey は撤去（OCR/翻訳は ProxyBackend が JWT で実行）。

	public string Model
	{
		get => store.GetString(ModelPreferenceKey, DefaultModel);
		set => store.SetString(ModelPreferenceKey, string.IsNullOrWhiteSpace(value) ? DefaultModel : value.Trim());
	}

	/// <summary>デスクトップ版で利用する AI プロバイダー（既定: Codex CLI）。</summary>
	public AiProvider DesktopAiProvider
	{
		get => AiProviders.Parse(store.GetString(DesktopAiProviderKey, AiProvider.Codex.ToStorageValue()));
		set => store.SetString(DesktopAiProviderKey, value.ToStorageValue());
	}

	/// <summary>空なら Codex が提示する既定の画像対応モデルを使う。</summary>
	public string CodexModel
	{
		get => store.GetString(CodexModelPreferenceKey, string.Empty);
		set => store.SetString(CodexModelPreferenceKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空なら Google Antigravity CLI の既定モデルを使う。</summary>
	public string AntigravityModel
	{
		get => store.GetString(AntigravityModelPreferenceKey, string.Empty);
		set => store.SetString(AntigravityModelPreferenceKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空なら Claude Code CLI の既定モデルを使う。</summary>
	public string ClaudeCodeModel
	{
		get => store.GetString(ClaudeCodeModelPreferenceKey, string.Empty);
		set => store.SetString(ClaudeCodeModelPreferenceKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>Local LLM（OpenAI 互換 API）のベース URL（既定: Ollama http://localhost:11434/v1）。</summary>
	public string LocalLlmBaseUrl
	{
		get => store.GetString(LocalLlmBaseUrlKey, DefaultLocalLlmBaseUrl);
		set => store.SetString(LocalLlmBaseUrlKey, string.IsNullOrWhiteSpace(value) ? DefaultLocalLlmBaseUrl : value.Trim());
	}

	/// <summary>Local LLM で利用するモデル名。空なら /models の先頭モデルを使う。</summary>
	public string LocalLlmModel
	{
		get => store.GetString(LocalLlmModelKey, string.Empty);
		set => store.SetString(LocalLlmModelKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>Local LLM の任意 API キーをセキュアストアから取得する（未設定なら空文字）。</summary>
	public async Task<string> GetLocalLlmApiKeyAsync()
		=> (await store.GetAsync(LocalLlmApiKeySecretKey))?.Trim() ?? string.Empty;

	/// <summary>Local LLM の任意 API キーをセキュアストアへ保存する（空文字なら削除）。</summary>
	public async Task SetLocalLlmApiKeyAsync(string? apiKey)
		=> await SetSecretKeyAsync(LocalLlmApiKeySecretKey, apiKey);

	/// <summary>OpenAI / 互換 API のベース URL（既定: https://api.openai.com/v1）。</summary>
	public string OpenAiApiBaseUrl
	{
		get => store.GetString(OpenAiApiBaseUrlKey, DefaultOpenAiApiBaseUrl);
		set => store.SetString(OpenAiApiBaseUrlKey, string.IsNullOrWhiteSpace(value) ? DefaultOpenAiApiBaseUrl : value.Trim());
	}

	/// <summary>OpenAI / 互換 API で利用するモデル名（空なら既定モデル）。</summary>
	public string OpenAiApiModel
	{
		get => store.GetString(OpenAiApiModelKey, string.Empty);
		set => store.SetString(OpenAiApiModelKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>OpenAI / 互換 API の API キーをセキュアストアから取得する。</summary>
	public Task<string> GetOpenAiApiKeyAsync() => GetSecretKeyAsync(OpenAiApiKeySecretKey);

	/// <summary>OpenAI / 互換 API の API キーをセキュアストアへ保存する（空文字なら削除）。</summary>
	public Task SetOpenAiApiKeyAsync(string? apiKey) => SetSecretKeyAsync(OpenAiApiKeySecretKey, apiKey);

	/// <summary>Anthropic Claude API のベース URL（既定: https://api.anthropic.com/v1）。</summary>
	public string AnthropicApiBaseUrl
	{
		get => store.GetString(AnthropicApiBaseUrlKey, DefaultAnthropicApiBaseUrl);
		set => store.SetString(AnthropicApiBaseUrlKey, string.IsNullOrWhiteSpace(value) ? DefaultAnthropicApiBaseUrl : value.Trim());
	}

	/// <summary>Anthropic Claude API で利用するモデル名（空なら既定モデル）。</summary>
	public string AnthropicApiModel
	{
		get => store.GetString(AnthropicApiModelKey, string.Empty);
		set => store.SetString(AnthropicApiModelKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>Anthropic Claude API の API キーをセキュアストアから取得する。</summary>
	public Task<string> GetAnthropicApiKeyAsync() => GetSecretKeyAsync(AnthropicApiKeySecretKey);

	/// <summary>Anthropic Claude API の API キーをセキュアストアへ保存する（空文字なら削除）。</summary>
	public Task SetAnthropicApiKeyAsync(string? apiKey) => SetSecretKeyAsync(AnthropicApiKeySecretKey, apiKey);

	/// <summary>Google Gemini API のベース URL（既定: https://generativelanguage.googleapis.com/v1beta）。</summary>
	public string GeminiApiBaseUrl
	{
		get => store.GetString(GeminiApiBaseUrlKey, DefaultGeminiApiBaseUrl);
		set => store.SetString(GeminiApiBaseUrlKey, string.IsNullOrWhiteSpace(value) ? DefaultGeminiApiBaseUrl : value.Trim());
	}

	/// <summary>Google Gemini API で利用するモデル名（空なら既定モデル）。</summary>
	public string GeminiApiModel
	{
		get => store.GetString(GeminiApiModelKey, string.Empty);
		set => store.SetString(GeminiApiModelKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>Google Gemini API の API キーをセキュアストアから取得する。</summary>
	public Task<string> GetGeminiApiKeyAsync() => GetSecretKeyAsync(GeminiApiKeySecretKey);

	/// <summary>Google Gemini API の API キーをセキュアストアへ保存する（空文字なら削除）。</summary>
	public Task SetGeminiApiKeyAsync(string? apiKey) => SetSecretKeyAsync(GeminiApiKeySecretKey, apiKey);

	private async Task<string> GetSecretKeyAsync(string key)
		=> (await store.GetAsync(key))?.Trim() ?? string.Empty;

	private async Task SetSecretKeyAsync(string key, string? apiKey)
	{
		var trimmed = apiKey?.Trim() ?? string.Empty;
		if (trimmed.Length == 0)
		{
			store.Remove(key);
			return;
		}
		await store.SetAsync(key, trimmed);
	}

	/// <summary>現在選択中のデスクトップ AI プロバイダーに対応するモデル設定を取得する。</summary>
	public string GetActiveDesktopModel() => DesktopAiProvider switch
	{
		AiProvider.Antigravity => AntigravityModel,
		AiProvider.ClaudeCode => ClaudeCodeModel,
		AiProvider.LocalLlm => LocalLlmModel,
		AiProvider.OpenAiApi => OpenAiApiModel,
		AiProvider.AnthropicApi => AnthropicApiModel,
		AiProvider.GeminiApi => GeminiApiModel,
		_ => CodexModel,
	};

	/// <summary>空ならモデル・プロバイダー既定の推論強度を使う（Codex）。</summary>
	public string CodexReasoningEffort
	{
		get => store.GetString(CodexReasoningEffortKey, string.Empty);
		set => store.SetString(CodexReasoningEffortKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空ならモデル・プロバイダー既定の推論強度を使う（Google Antigravity）。</summary>
	public string AntigravityReasoningEffort
	{
		get => store.GetString(AntigravityReasoningEffortKey, string.Empty);
		set => store.SetString(AntigravityReasoningEffortKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空ならモデル・プロバイダー既定の推論強度を使う（Claude Code）。</summary>
	public string ClaudeCodeReasoningEffort
	{
		get => store.GetString(ClaudeCodeReasoningEffortKey, string.Empty);
		set => store.SetString(ClaudeCodeReasoningEffortKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空なら推論強度パラメータを送信しない（Local LLM）。</summary>
	public string LocalLlmReasoningEffort
	{
		get => store.GetString(LocalLlmReasoningEffortKey, string.Empty);
		set => store.SetString(LocalLlmReasoningEffortKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空なら推論強度パラメータを送信しない（OpenAI / 互換 API）。</summary>
	public string OpenAiApiReasoningEffort
	{
		get => store.GetString(OpenAiApiReasoningEffortKey, string.Empty);
		set => store.SetString(OpenAiApiReasoningEffortKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空なら既定動作で実行する（Anthropic Claude API）。</summary>
	public string AnthropicApiReasoningEffort
	{
		get => store.GetString(AnthropicApiReasoningEffortKey, string.Empty);
		set => store.SetString(AnthropicApiReasoningEffortKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>空なら既定動作で実行する（Google Gemini API）。</summary>
	public string GeminiApiReasoningEffort
	{
		get => store.GetString(GeminiApiReasoningEffortKey, string.Empty);
		set => store.SetString(GeminiApiReasoningEffortKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>現在選択中のデスクトップ AI プロバイダーに対応する推論強度設定を取得する。</summary>
	public string GetActiveDesktopReasoningEffort() => DesktopAiProvider switch
	{
		AiProvider.Antigravity => AntigravityReasoningEffort,
		AiProvider.ClaudeCode => ClaudeCodeReasoningEffort,
		AiProvider.LocalLlm => LocalLlmReasoningEffort,
		AiProvider.OpenAiApi => OpenAiApiReasoningEffort,
		AiProvider.AnthropicApi => AnthropicApiReasoningEffort,
		AiProvider.GeminiApi => GeminiApiReasoningEffort,
		_ => CodexReasoningEffort,
	};

	/// <summary>現在選択中のデスクトップ AI プロバイダーに対応する推論強度設定を保存する。</summary>
	public void SetActiveDesktopReasoningEffort(string value)
	{
		switch (DesktopAiProvider)
		{
			case AiProvider.Antigravity:
				AntigravityReasoningEffort = value;
				break;
			case AiProvider.ClaudeCode:
				ClaudeCodeReasoningEffort = value;
				break;
			case AiProvider.LocalLlm:
				LocalLlmReasoningEffort = value;
				break;
			case AiProvider.OpenAiApi:
				OpenAiApiReasoningEffort = value;
				break;
			case AiProvider.AnthropicApi:
				AnthropicApiReasoningEffort = value;
				break;
			case AiProvider.GeminiApi:
				GeminiApiReasoningEffort = value;
				break;
			default:
				CodexReasoningEffort = value;
				break;
		}
	}

	/// <summary>現在選択中のデスクトップ AI プロバイダーに対応するモデル設定を保存する。</summary>
	public void SetActiveDesktopModel(string value)
	{
		switch (DesktopAiProvider)
		{
			case AiProvider.Antigravity:
				AntigravityModel = value;
				break;
			case AiProvider.ClaudeCode:
				ClaudeCodeModel = value;
				break;
			case AiProvider.LocalLlm:
				LocalLlmModel = value;
				break;
			case AiProvider.OpenAiApi:
				OpenAiApiModel = value;
				break;
			case AiProvider.AnthropicApi:
				AnthropicApiModel = value;
				break;
			case AiProvider.GeminiApi:
				GeminiApiModel = value;
				break;
			default:
				CodexModel = value;
				break;
		}
	}

	/// <summary>OCR時にAIへ追加で渡す補足プロンプト（任意）。</summary>
	public string AdditionalPrompt
	{
		get => store.GetString(AdditionalPromptKey, string.Empty);
		set => store.SetString(AdditionalPromptKey, value ?? string.Empty);
	}

	/// <summary>キャプチャ後に自動でOCR（テキスト認識）を実行するか。オフなら画像のみ保存（既定: 有効）。</summary>
	public bool AutoOcr
	{
		get => store.GetBool(AutoOcrKey, true);
		set => store.SetBool(AutoOcrKey, value);
	}

	/// <summary>認識後に自動で翻訳するか。</summary>
	public bool AutoTranslate
	{
		get => store.GetBool(AutoTranslateKey, false);
		set => store.SetBool(AutoTranslateKey, value);
	}

	/// <summary>自動翻訳の翻訳先言語コード（既定: en）。</summary>
	public string TargetLanguage
	{
		get => store.GetString(TargetLanguageKey, DefaultLanguageCode);
		set => store.SetString(TargetLanguageKey, string.IsNullOrWhiteSpace(value) ? DefaultLanguageCode : value);
	}

	/// <summary>アプリ起動中にクリップボードの変化を履歴へ自動格納するか（既定: 有効）。</summary>
	public bool ClipboardMonitorEnabled
	{
		get => store.GetBool(ClipboardMonitorKey, true);
		set => store.SetBool(ClipboardMonitorKey, value);
	}

	/// <summary>遅延キャプチャの待機秒数（0〜10、既定0=即時）。範囲外は丸める。</summary>
	public int CaptureDelaySeconds
	{
		get => Math.Clamp(store.GetInt(CaptureDelayKey, 0), 0, MaxCaptureDelaySeconds);
		set => store.SetInt(CaptureDelayKey, Math.Clamp(value, 0, MaxCaptureDelaySeconds));
	}

	/// <summary>未保存時はホストの既定ホットキーを使い、保存された空文字は無効として扱う。</summary>
	public string CaptureHotkey
	{
		get => store.GetString(CaptureHotkeyKey, defaultCaptureHotkey);
		set => store.SetString(CaptureHotkeyKey, value ?? string.Empty);
	}

	/// <summary>
	/// キャプチャ完了後に自動で画像編集画面を起動するか（既定: 無効）。
	/// </summary>
	public bool AutoLaunchEditorAfterCapture
	{
		get => store.GetBool(AutoLaunchEditorKey, false);
		set => store.SetBool(AutoLaunchEditorKey, value);
	}

	/// <summary>
	/// キャプチャした画像を <see cref="AutoSaveCaptureFolder"/> へ自動保存するか（既定: 無効）。
	/// 対象はキャプチャ直後の元画像で、エディタでの編集結果は含まない（編集後は「名前を付けて保存」を使う）。
	/// </summary>
	public bool AutoSaveCaptureEnabled
	{
		get => store.GetBool(AutoSaveCaptureEnabledKey, false);
		set => store.SetBool(AutoSaveCaptureEnabledKey, value);
	}

	/// <summary>キャプチャ自動保存の保存先フォルダ（絶対パス）。空文字なら未設定＝自動保存しない。</summary>
	public string AutoSaveCaptureFolder
	{
		get => store.GetString(AutoSaveCaptureFolderKey, string.Empty);
		set => store.SetString(AutoSaveCaptureFolderKey, value?.Trim() ?? string.Empty);
	}

	/// <summary>キャプチャ自動保存の画像形式（既定: PNG）。</summary>
	public ImageSaveFormat AutoSaveCaptureFormat
	{
		get => ImageSaveFormats.Parse(store.GetString(AutoSaveCaptureFormatKey, string.Empty));
		set => store.SetString(AutoSaveCaptureFormatKey, value.ToStorageValue());
	}

	/// <summary>キャプチャ画像に適用する枠線・影モード（既定: None=原図）。</summary>
	public CaptureFrameMode CaptureFrameMode
	{
		get => CaptureFrameModes.Parse(store.GetString(CaptureFrameModeKey, string.Empty));
		set => store.SetString(CaptureFrameModeKey, value.ToStorageValue());
	}

	/// <summary>枠線の太さ・影の強度（1〜100、既定: 40）。</summary>
	public int CaptureFrameStrength
	{
		get => Math.Clamp(store.GetInt(CaptureFrameStrengthKey, CaptureFrameOptions.DefaultStrength), CaptureFrameOptions.MinStrength, CaptureFrameOptions.MaxStrength);
		set => store.SetInt(CaptureFrameStrengthKey, Math.Clamp(value, CaptureFrameOptions.MinStrength, CaptureFrameOptions.MaxStrength));
	}

	/// <summary>枠線・影のカラーコード（#RRGGBB、既定: #1E293B）。</summary>
	public string CaptureFrameColor
	{
		get => CaptureFrameOptions.NormalizeColorHex(store.GetString(CaptureFrameColorKey, CaptureFrameOptions.DefaultColorHex));
		set => store.SetString(CaptureFrameColorKey, CaptureFrameOptions.NormalizeColorHex(value));
	}

	/// <summary>オンのとき、毎回のキャプチャで自動的に枠線・影を適用する（既定: 無効）。</summary>
	public bool CaptureFrameAlwaysApply
	{
		get => store.GetBool(CaptureFrameAlwaysApplyKey, false);
		set => store.SetBool(CaptureFrameAlwaysApplyKey, value);
	}

	/// <summary>現在の枠線・影設定をまとめて取得する。</summary>
	public CaptureFrameOptions GetCaptureFrameOptions() =>
		new(CaptureFrameMode, CaptureFrameStrength, CaptureFrameColor, CaptureFrameAlwaysApply);

	/// <summary>範囲キャプチャ時の動作モード（既定: Annotate=注釈メニュー表示 / InstantCopy=直接コピー）。</summary>
	public RegionCaptureMode RegionCaptureMode
	{
		get => RegionCaptureModes.Parse(store.GetString(RegionCaptureModeKey, string.Empty));
		set => store.SetString(RegionCaptureModeKey, value.ToStorageValue());
	}

	/// <summary>
	/// アプリの UI 表示言語（カルチャー名。既定: ja）。未知のコードは ja に丸める。
	/// MAUI は起動時にこの値からカルチャーを適用する。Web はカルチャークッキーが主管理で、本値は補助。
	/// </summary>
	public string UiLanguage
	{
		get => AppLanguages.Normalize(store.GetString(UiLanguageKey, AppLanguages.DefaultCulture));
		set => store.SetString(UiLanguageKey, AppLanguages.Normalize(value));
	}

	/// <summary>UI テーマが変更されたときに正規化後のテーマ ID を通知する。</summary>
	public event Action<string>? UiThemeChanged;

	/// <summary>
	/// アプリの UI テーマ（既定: indigo-teal）。未知の値は既定テーマへ丸める。
	/// 変更すると <see cref="UiThemeChanged"/> が発火し、MainLayout が即座に data-theme を更新する。
	/// </summary>
	public string UiTheme
	{
		get => AppThemes.Normalize(store.GetString(UiThemeKey, AppThemes.DefaultTheme));
		set
		{
			var normalized = AppThemes.Normalize(value);
			store.SetString(UiThemeKey, normalized);
			UiThemeChanged?.Invoke(normalized);
		}
	}
}
