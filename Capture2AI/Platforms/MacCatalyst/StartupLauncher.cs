namespace Capture2AI.Services;

/// <summary>
/// Mac はログイン時自動起動を未対応とする（Windows 専用機能）。<see cref="IsSupported"/>=false なので
/// 設定 UI にはトグルを出さない。将来 LaunchAgent 等で実装する場合はここを差し替える。
/// </summary>
public class StartupLauncher : IStartupLauncher
{
	public bool IsSupported => false;
	public bool IsEnabled => false;
	public void SetEnabled(bool enabled) { }
}
