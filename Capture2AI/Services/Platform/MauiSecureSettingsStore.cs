using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Services.Platform;

/// <summary>
/// 段階2.2: 旧 SettingsService が持っていた MAUI 固有のキー値保存ロジックを移設した実装。
/// 機密値(APIキー)は SecureStorage を第一手段とし、使えない環境では Preferences(平文)へフォールバックする。
/// フォールバック用キーは「{key}_plain」、最新がどちら側かの目印は「{key}_source」(="plain")で表す
/// （旧実装の openai_api_key / openai_api_key_plain / openai_api_key_source と完全互換）。
/// 通常設定(機密でない値)は Preferences をそのまま使う。
/// </summary>
public sealed class MauiSecureSettingsStore : ISecureSettingsStore
{
	/// <summary>直近の機密値の読み書きで平文フォールバックを使ったか。</summary>
	public bool UsingPlaintextFallback { get; private set; }

	public async Task<string?> GetAsync(string key)
	{
		var fallbackKey = key + "_plain";
		var sourceKey = key + "_source";
		var fallback = Preferences.Default.Get(fallbackKey, string.Empty);

		if (Preferences.Default.Get(sourceKey, string.Empty) == "plain")
		{
			// 平文側が最新。セキュアストレージが使えるようになっていれば自動で昇格させる
			if (await TryPromoteToSecureAsync(key, fallbackKey, sourceKey, fallback))
			{
				UsingPlaintextFallback = false;
				return string.IsNullOrEmpty(fallback) ? null : fallback;
			}
			UsingPlaintextFallback = !string.IsNullOrEmpty(fallback);
			return string.IsNullOrEmpty(fallback) ? null : fallback;
		}

		try
		{
			var secure = await SecureStorage.Default.GetAsync(key);
			if (!string.IsNullOrEmpty(secure))
			{
				Preferences.Default.Remove(fallbackKey); // 平文の残留を掃除
				UsingPlaintextFallback = false;
				return secure;
			}
		}
		catch (Exception)
		{
			// セキュアストレージが使えない環境（Mac Catalyst の ad-hoc 署名など）はフォールバックへ
		}

		UsingPlaintextFallback = !string.IsNullOrEmpty(fallback);
		return string.IsNullOrEmpty(fallback) ? null : fallback;
	}

	public async Task SetAsync(string key, string value)
	{
		var fallbackKey = key + "_plain";
		var sourceKey = key + "_source";
		try
		{
			SecureStorage.Default.Remove(key);
			await SecureStorage.Default.SetAsync(key, value);

			// セキュア保存に成功したので平文側は残さない
			Preferences.Default.Remove(fallbackKey);
			Preferences.Default.Remove(sourceKey);
			UsingPlaintextFallback = false;
			return;
		}
		catch (Exception)
		{
			// セキュアストレージが使えない → 平文フォールバックへ退避する
		}

		// キーチェーン側に残った旧キーが今回の値を覆い隠さないよう、可能な範囲で除去しておく
		try
		{
			SecureStorage.Default.Remove(key);
		}
		catch (Exception)
		{
		}

		Preferences.Default.Set(fallbackKey, value);
		Preferences.Default.Set(sourceKey, "plain");
		UsingPlaintextFallback = true;
	}

	public void Remove(string key)
	{
		var fallbackKey = key + "_plain";
		var sourceKey = key + "_source";
		try
		{
			SecureStorage.Default.Remove(key);
			Preferences.Default.Remove(fallbackKey);
			Preferences.Default.Remove(sourceKey);
			UsingPlaintextFallback = false;
			return;
		}
		catch (Exception)
		{
		}

		try
		{
			SecureStorage.Default.Remove(key);
		}
		catch (Exception)
		{
		}

		Preferences.Default.Remove(fallbackKey);
		Preferences.Default.Set(sourceKey, "plain");
		UsingPlaintextFallback = false;
	}

	/// <summary>
	/// 平文側が最新のとき、セキュアストレージが使える環境なら移行して平文コピーを消す。
	/// 失敗時は false（平文を使い続け、警告を維持）。
	/// </summary>
	private static async Task<bool> TryPromoteToSecureAsync(string key, string fallbackKey, string sourceKey, string fallback)
	{
		try
		{
			SecureStorage.Default.Remove(key);
			if (!string.IsNullOrEmpty(fallback))
				await SecureStorage.Default.SetAsync(key, fallback);
			Preferences.Default.Remove(fallbackKey);
			Preferences.Default.Remove(sourceKey);
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	// --- 非機密の通常設定（MAUI Preferences をそのまま使う） ---
	public string GetString(string key, string defaultValue) => Preferences.Default.Get(key, defaultValue);
	public void SetString(string key, string value) => Preferences.Default.Set(key, value);
	public bool GetBool(string key, bool defaultValue) => Preferences.Default.Get(key, defaultValue);
	public void SetBool(string key, bool value) => Preferences.Default.Set(key, value);
	public int GetInt(string key, int defaultValue) => Preferences.Default.Get(key, defaultValue);
	public void SetInt(string key, int value) => Preferences.Default.Set(key, value);
	public void RemovePlain(string key) => Preferences.Default.Remove(key);
}
