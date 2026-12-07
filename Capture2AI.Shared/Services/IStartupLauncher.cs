namespace Capture2AI.Services;

/// <summary>
/// OS ログイン時のアプリ自動起動を制御する（Windows: HKCU の Run キー。管理者権限不要）。
/// プラットフォーム固有実装。未対応プラットフォーム(Mac 等)では <see cref="IsSupported"/> が false。
/// </summary>
public interface IStartupLauncher
{
	/// <summary>このプラットフォームで自動起動の設定が可能か（設定 UI の出し分けに使う）。</summary>
	bool IsSupported { get; }

	/// <summary>現在、ログイン時の自動起動が有効か。</summary>
	bool IsEnabled { get; }

	/// <summary>ログイン時の自動起動を有効/無効にする。失敗はベストエフォート（致命としない）。</summary>
	void SetEnabled(bool enabled);
}
