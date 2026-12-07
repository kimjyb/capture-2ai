using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Capture2AI.Services;

/// <summary>
/// macOS標準の screencapture コマンドで範囲選択キャプチャを実行する。
/// 初回実行時はシステム設定で「画面収録」の許可とアプリ再起動が必要。
/// </summary>
public class ScreenCaptureService : IScreenCaptureService
{
	private static bool staleFilesCleaned;

	// boolean_t は1バイトで返るため、既定の4バイトBOOLマーシャリングでは
	// 戻りレジスタの上位バイトのゴミを誤判定しうる。I1 を明示する。
	[DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool CGPreflightScreenCaptureAccess();

	[DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool CGRequestScreenCaptureAccess();

	public ScreenCaptureService()
	{
		CleanUpStaleCaptureFiles();
	}

	public async Task<byte[]?> CaptureRegionAsync(CancellationToken cancellationToken = default)
	{
		// 画面収録権限がないと screencapture は「壁紙のみのPNG」を黙って生成してしまうため、事前に確認する。
		// CGRequestScreenCaptureAccess は未許可なら許可ダイアログ／設定への誘導を表示し、付与済みなら true を返す。
		if (!CGPreflightScreenCaptureAccess() && !CGRequestScreenCaptureAccess())
		{
			throw new InvalidOperationException(
				"画面収録の権限がありません。システム設定 → プライバシーとセキュリティ → 画面収録 で本アプリを許可し、アプリを再起動してください。");
		}

		var tempDir = EnsurePrivateTempDir();
		var path = Path.Combine(tempDir, $"capture-{Guid.NewGuid():N}.png");
		try
		{
			var startInfo = new ProcessStartInfo("/usr/sbin/screencapture")
			{
				ArgumentList = { "-i", "-x", "-t", "png", path },
				UseShellExecute = false,
				RedirectStandardError = true,
			};
			using var process = Process.Start(startInfo)
				?? throw new InvalidOperationException("screencapture を起動できませんでした。");

			try
			{
				await process.WaitForExitAsync(cancellationToken);
			}
			catch (OperationCanceledException)
			{
				// キャンセル時は選択UIを閉じる。Kill はシグナル送付のみのため、
				// 実終了を待ってから finally の削除に進み、削除後にPNGが書かれる競合を防ぐ
				try
				{
					if (!process.HasExited)
					{
						process.Kill();
						process.WaitForExit(2000);
					}
				}
				catch (InvalidOperationException)
				{
				}
				throw;
			}

			if (!File.Exists(path))
			{
				// キャンセル（Esc）は静かに null を返すが、実エラーは可視化する
				var stderr = (await process.StandardError.ReadToEndAsync(CancellationToken.None)).Trim();
				if (process.ExitCode != 0 && stderr.Length > 0)
					throw new InvalidOperationException($"screencapture が失敗しました: {Truncate(stderr, 200)}");
				return null;
			}

			var data = await File.ReadAllBytesAsync(path, cancellationToken);
			return data.Length > 0 ? data : null;
		}
		finally
		{
			try
			{
				File.Delete(path);
			}
			catch (Exception)
			{
				// 一時ファイルの掃除失敗で本処理の結果（キャンセル・権限エラー等）を覆い隠さない
			}
		}
	}

	// #3/#4 は Windows 専用機能（UI も Windows 限定表示）。macOS では未対応として null を返す。
	public Task<byte[]?> CaptureFullScreenAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult<byte[]?>(null);

	public Task<byte[]?> CaptureForegroundWindowAsync(CancellationToken cancellationToken = default)
		=> Task.FromResult<byte[]?>(null);

	private static string EnsurePrivateTempDir()
	{
		var dir = Path.Combine(Path.GetTempPath(), $"ctc-capture-{Environment.UserName}");
		if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsLinux())
		{
			const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
			Directory.CreateDirectory(dir, ownerOnly);
			try { File.SetUnixFileMode(dir, ownerOnly); } catch { }
		}
		else
		{
			Directory.CreateDirectory(dir);
		}
		return dir;
	}

	/// <summary>クラッシュ等で残った過去のスクリーンショット一時ファイルを起動時に掃除する。</summary>
	private static void CleanUpStaleCaptureFiles()
	{
		if (staleFilesCleaned)
			return;
		staleFilesCleaned = true;
		foreach (var dir in new[] { Path.GetTempPath(), Path.Combine(Path.GetTempPath(), $"ctc-capture-{Environment.UserName}") })
		{
			try
			{
				if (!Directory.Exists(dir))
					continue;
				foreach (var file in Directory.EnumerateFiles(dir, "capture-*.png"))
				{
					try
					{
						File.Delete(file);
					}
					catch (Exception)
					{
					}
				}
			}
			catch (Exception)
			{
			}
		}
	}

	private static string Truncate(string value, int maxLength) =>
		value.Length <= maxLength ? value : value[..maxLength] + "…";
}
