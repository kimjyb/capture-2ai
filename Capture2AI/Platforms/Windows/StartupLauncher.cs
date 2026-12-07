using Microsoft.Win32;

namespace Capture2AI.Services;

/// <summary>
/// Windows のログイン時自動起動を HKCU の Run キーで制御する（管理者権限不要・ユーザー単位）。
/// 値には現在の実行ファイルパスを書き込む。読み取り/書き込みは失敗してもベストエフォート。
/// </summary>
public class StartupLauncher : IStartupLauncher
{
	private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
	private const string ValueName = "Capture2AI";

	public bool IsSupported => true;

	public bool IsEnabled
	{
		get
		{
			try
			{
				using var key = Registry.CurrentUser.OpenSubKey(RunKey);
				return key?.GetValue(ValueName) is string v && !string.IsNullOrEmpty(v);
			}
			catch
			{
				return false;
			}
		}
	}

	public void SetEnabled(bool enabled)
	{
		try
		{
			if (enabled)
			{
				var exe = Environment.ProcessPath;
				if (string.IsNullOrEmpty(exe))
					return;
				using var key = Registry.CurrentUser.CreateSubKey(RunKey);
				key?.SetValue(ValueName, $"\"{exe}\"");
			}
			else
			{
				using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
				key?.DeleteValue(ValueName, throwOnMissingValue: false);
			}
		}
		catch
		{
			// 権限・ポリシー等で失敗しても致命としない（UI は読み戻しで実態に合わせる）。
		}
	}
}
