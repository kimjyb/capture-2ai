namespace Capture2AI.Shared.Abstractions;

/// <summary>
/// アプリ設定の保存を抽象化するインターフェース。
/// 機密値(APIキー)は各ホストの最も安全な手段で永続化し、非機密の通常設定は素朴なキー値ストアで保持する。
/// </summary>
/// <remarks>
/// <para>実装の担当（ホスト別）:</para>
/// <list type="bullet">
///   <item><description>
///     <b>MAUI（デスクトップ）版</b>: 機密値は <c>Microsoft.Maui.Storage.SecureStorage</c> を第一手段とし、
///     使えない環境では <c>Preferences</c>（平文）へフォールバック。通常設定は <c>Preferences</c> を使う。
///   </description></item>
///   <item><description>
///     <b>Web（Blazor）版</b>: 機密値はサーバ側の保護ストアで実装する（段階4-6）。
///   </description></item>
/// </list>
/// <para>
/// 段階2.2 拡張: 旧 SettingsService は SecureStorage に加えて <c>Preferences</c>（Model/AutoOcr 等の通常設定）に
/// 依存していた。これを MAUI へ閉じ込め挙動不変で移すため、当初の GetAsync/SetAsync/Remove/UsingPlaintextFallback に加えて、
/// 非機密の型付きキー値アクセサ(GetString/SetString/GetBool/SetBool/GetInt/SetInt/RemovePlain)を追加した。
/// 段階5(ADR-0003)で OpenAI キーのクライアント保持/埋め込みは撤去（キーはサーバ側管理）。
/// </para>
/// </remarks>
public interface ISecureSettingsStore
{
	/// <summary>機密値を取得する。未保存なら <c>null</c>。実装はセキュア＋平文フォールバックを透過的に扱う。</summary>
	Task<string?> GetAsync(string key);

	/// <summary>機密値を保存する。既存の値は上書きされる。</summary>
	Task SetAsync(string key, string value);

	/// <summary>機密値を削除する。存在しないキーの指定は無視してよい。</summary>
	void Remove(string key);

	/// <summary>
	/// 直近の機密値の読み書きでセキュアストレージが使えず平文フォールバックを使ったか。
	/// 平文フォールバックを持たない実装では常に <c>false</c> を返してよい。
	/// </summary>
	bool UsingPlaintextFallback { get; }

	/// <summary>非機密の文字列設定を取得する。未保存なら <paramref name="defaultValue"/>。</summary>
	string GetString(string key, string defaultValue);

	/// <summary>非機密の文字列設定を保存する。</summary>
	void SetString(string key, string value);

	/// <summary>非機密の真偽設定を取得する。未保存なら <paramref name="defaultValue"/>。</summary>
	bool GetBool(string key, bool defaultValue);

	/// <summary>非機密の真偽設定を保存する。</summary>
	void SetBool(string key, bool value);

	/// <summary>非機密の整数設定を取得する。未保存なら <paramref name="defaultValue"/>。</summary>
	int GetInt(string key, int defaultValue);

	/// <summary>非機密の整数設定を保存する。</summary>
	void SetInt(string key, int value);

	/// <summary>非機密設定のキーを削除する。</summary>
	void RemovePlain(string key);
}
