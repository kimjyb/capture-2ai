using System.Security.Cryptography;

namespace Capture2AI.Services;

/// <summary>
/// Windows のクリップボード変化を MAUI の ClipboardContentChanged で監視し、
/// テキスト／画像を履歴へ自動格納する。WinRT の ContentChanged は画像を含む全変化で発火する。
/// </summary>
public class ClipboardMonitor(HistoryService history, SettingsService settings) : IClipboardMonitor
{
	// 履歴除外マーカー（パスワードマネージャ等が設定するクリップボードフォーマット）
	private const string ExcludeFromHistoryFormat = "ExcludeClipboardContentFromMonitorProcessing";

	private bool _started;
	private bool _imageCapturePaused;
	private string? _suppressText;
	private DateTime _suppressTextExpiry;
	private byte[]? _lastTextHash;
	private byte[]? _lastImageHash;

	public void Start()
	{
		if (_started || !settings.ClipboardMonitorEnabled)
			return;
		_started = true;
		Clipboard.Default.ClipboardContentChanged += OnClipboardContentChanged;
	}

	public void Stop()
	{
		if (!_started)
			return;
		_started = false;
		Clipboard.Default.ClipboardContentChanged -= OnClipboardContentChanged;
	}

	public void SuppressNextText(string text)
	{
		_suppressText = text;
		_suppressTextExpiry = DateTime.UtcNow.AddSeconds(10); // 一定時間で失効させ残留を防ぐ
	}

	public void MarkImageSeen(byte[] png) => _lastImageHash = Hash(png);

	public void PauseImageCapture() => _imageCapturePaused = true;

	public void ResumeImageCapture() => _imageCapturePaused = false;

	private async void OnClipboardContentChanged(object? sender, object e)
	{
		try
		{
			await MainThread.InvokeOnMainThreadAsync(ProcessClipboardAsync);
		}
		catch (Exception)
		{
			// 監視はベストエフォート。失敗しても次の変化で再試行される
		}
	}

	private async Task ProcessClipboardAsync()
	{
		// パスワードマネージャ等が履歴除外を指示したコンテンツはテキスト・画像とも記録しない
		try
		{
			var view = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
			if (view.Contains(ExcludeFromHistoryFormat))
				return;
		}
		catch (Exception)
		{
		}

		// テキスト
		try
		{
			if (Clipboard.Default.HasText)
			{
				var text = await Clipboard.Default.GetTextAsync();
				if (!string.IsNullOrWhiteSpace(text))
				{
					if (_suppressText is not null && text == _suppressText && DateTime.UtcNow <= _suppressTextExpiry)
					{
						_suppressText = null; // 自己コピー（OCR結果）を1回スキップ
					}
					else
					{
						_suppressText = null; // 別テキストor失効 → 残留を断つ
						var hash = Hash(System.Text.Encoding.UTF8.GetBytes(text));
						if (!SameHash(hash, _lastTextHash))
						{
							_lastTextHash = hash;
							await history.AddClipboardTextAsync(text);
						}
					}
				}
			}
		}
		catch (Exception)
		{
		}

		// 画像（キャプチャ中は抑制）
		if (_imageCapturePaused)
			return;
		try
		{
			var png = await ScreenCaptureService.TryReadClipboardImageAsync();
			if (png is not null && png.Length > 0)
			{
				var hash = Hash(png);
				if (!SameHash(hash, _lastImageHash))
				{
					_lastImageHash = hash;
					await history.AddClipboardImageAsync(png);
				}
			}
		}
		catch (Exception)
		{
		}
	}

	private static byte[] Hash(byte[] data) => SHA256.HashData(data);

	private static bool SameHash(byte[] a, byte[]? b) => b is not null && a.AsSpan().SequenceEqual(b);
}
