using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// キャプチャした画像を、設定で指定されたフォルダへ自動保存する。
/// 「保存できなくてもキャプチャ本体の成否には影響させない」方針のため、
/// 失敗は例外にせず警告ログ＋null 返しで握り潰す（呼び出し側の分岐を増やさない）。
/// </summary>
public class CaptureAutoSaveService(
	SettingsService settings,
	IImageEncoder? encoder = null,
	ILogger<CaptureAutoSaveService>? logger = null)
{
	/// <summary>同名ファイルが存在するときに試す連番の上限。これを超えたら保存を諦める。</summary>
	private const int MaxNameCollisionRetries = 100;

	private readonly ILogger<CaptureAutoSaveService> _log = logger ?? NullLogger<CaptureAutoSaveService>.Instance;

	/// <summary>設定が有効で保存先が実在するか。UI の状態表示にも使う。</summary>
	public bool IsEnabled =>
		settings.AutoSaveCaptureEnabled && Directory.Exists(settings.AutoSaveCaptureFolder);

	/// <summary>
	/// 自動保存が有効なら画像を保存する。無効・保存先未設定・失敗のいずれでも null を返す。
	/// </summary>
	/// <param name="png">キャプチャ直後の PNG バイト列。</param>
	/// <param name="timestamp">ファイル名に使う時刻（テストから固定できるよう引数化）。</param>
	/// <returns>保存できたファイルのフルパス。保存しなかった場合は null。</returns>
	public async Task<string?> TrySaveAsync(byte[] png, DateTime timestamp, CancellationToken cancellationToken = default)
	{
		if (png is null || png.Length == 0 || !settings.AutoSaveCaptureEnabled)
			return null;

		var folder = settings.AutoSaveCaptureFolder;
		if (string.IsNullOrWhiteSpace(folder))
			return null;

		var format = settings.AutoSaveCaptureFormat;
		try
		{
			// 保存先が消えている（外付け/ネットワークドライブの取り外し等）場合も作り直さず諦める。
			// ユーザーが意図しない場所へ大量のファイルを作るより、保存しない方が安全。
			if (!Directory.Exists(folder))
			{
				_log.LogWarning("Auto-save folder not found: {Folder}", folder);
				return null;
			}

			var bytes = png;
			if (format != ImageSaveFormat.Png)
			{
				if (encoder is null)
				{
					_log.LogWarning("No IImageEncoder registered; falling back to PNG for auto-save.");
					format = ImageSaveFormat.Png;
				}
				else
				{
					bytes = await encoder.EncodeAsync(png, format, ImageSaveFormats.DefaultJpegQuality, cancellationToken);
				}
			}

			var path = ResolveAvailablePath(folder, timestamp, format);
			if (path is null)
			{
				_log.LogWarning("Auto-save gave up: too many name collisions in {Folder}", folder);
				return null;
			}

			await File.WriteAllBytesAsync(path, bytes, cancellationToken);
			_log.LogInformation("Auto-saved capture to {Path} ({Bytes} bytes)", path, bytes.Length);
			return path;
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			// 権限不足・ディスク満杯・パス長超過など。キャプチャ結果そのものは返せるので握り潰す。
			_log.LogWarning(ex, "Auto-save failed (folder {Folder}, format {Format})", folder, format);
			return null;
		}
	}

	/// <summary>
	/// <c>capture-yyyyMMdd-HHmmss.png</c> を基本に、既存ファイルがあれば <c>-1</c>, <c>-2</c>… を付けて空きを探す。
	/// 同一秒に複数キャプチャしても上書きしないようにするため。
	/// </summary>
	internal static string? ResolveAvailablePath(string folder, DateTime timestamp, ImageSaveFormat format)
	{
		var stem = $"capture-{timestamp:yyyyMMdd-HHmmss}";
		var ext = format.Extension();

		var candidate = Path.Combine(folder, stem + ext);
		if (!File.Exists(candidate))
			return candidate;

		for (var i = 1; i <= MaxNameCollisionRetries; i++)
		{
			candidate = Path.Combine(folder, $"{stem}-{i}{ext}");
			if (!File.Exists(candidate))
				return candidate;
		}
		return null;
	}
}
