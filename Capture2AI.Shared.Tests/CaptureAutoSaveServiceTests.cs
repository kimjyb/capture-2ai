using Capture2AI.Services;
using Capture2AI.Shared.Abstractions;
using Xunit;

namespace Capture2AI.Shared.Tests;

/// <summary>
/// キャプチャ自動保存（設定で指定したフォルダへの書き出し）の分岐を検証する。
/// このサービスは「失敗してもキャプチャ本体を壊さない」ことが最重要なので、
/// 保存できる条件よりも「保存しないで静かに諦める条件」を厚く確認している。
/// </summary>
public class CaptureAutoSaveServiceTests : IDisposable
{
	private static readonly byte[] SamplePng = [1, 2, 3, 4];
	private static readonly DateTime Timestamp = new(2026, 7, 21, 10, 30, 0, DateTimeKind.Local);

	private readonly string _folder =
		Path.Combine(Path.GetTempPath(), $"ctc-autosave-tests-{Guid.NewGuid():N}");

	public CaptureAutoSaveServiceTests() => Directory.CreateDirectory(_folder);

	public void Dispose()
	{
		try
		{
			Directory.Delete(_folder, recursive: true);
		}
		catch (Exception)
		{
			// テストの後始末失敗で結果を覆い隠さない
		}
	}

	private static (CaptureAutoSaveService Service, SettingsService Settings) Make(
		IImageEncoder? encoder = null)
	{
		var settings = new SettingsService(new FakeSettingsStore());
		return (new CaptureAutoSaveService(settings, encoder), settings);
	}

	[Fact]
	public async Task Does_not_save_when_disabled()
	{
		var (service, settings) = Make();
		settings.AutoSaveCaptureFolder = _folder;
		settings.AutoSaveCaptureEnabled = false;

		Assert.Null(await service.TrySaveAsync(SamplePng, Timestamp));
		Assert.Empty(Directory.GetFiles(_folder));
	}

	[Fact]
	public async Task Does_not_save_when_folder_is_unset()
	{
		var (service, settings) = Make();
		settings.AutoSaveCaptureEnabled = true;

		Assert.Null(await service.TrySaveAsync(SamplePng, Timestamp));
	}

	[Fact]
	public async Task Does_not_save_and_does_not_create_folder_when_folder_is_missing()
	{
		// 外付け／ネットワークドライブが外れた状態。勝手に作り直すと
		// ユーザーの意図しない場所へファイルが溜まるので「保存しない」が正。
		var missing = Path.Combine(_folder, "gone");
		var (service, settings) = Make();
		settings.AutoSaveCaptureFolder = missing;
		settings.AutoSaveCaptureEnabled = true;

		Assert.Null(await service.TrySaveAsync(SamplePng, Timestamp));
		Assert.False(Directory.Exists(missing));
	}

	[Fact]
	public async Task Saves_png_with_timestamped_name()
	{
		var (service, settings) = Make();
		settings.AutoSaveCaptureFolder = _folder;
		settings.AutoSaveCaptureEnabled = true;

		var path = await service.TrySaveAsync(SamplePng, Timestamp);

		Assert.Equal(Path.Combine(_folder, "capture-20260721-103000.png"), path);
		Assert.Equal(SamplePng, await File.ReadAllBytesAsync(path!));
	}

	[Fact]
	public async Task Appends_suffix_instead_of_overwriting_on_same_second()
	{
		var (service, settings) = Make();
		settings.AutoSaveCaptureFolder = _folder;
		settings.AutoSaveCaptureEnabled = true;

		var first = await service.TrySaveAsync(SamplePng, Timestamp);
		var second = await service.TrySaveAsync(SamplePng, Timestamp);
		var third = await service.TrySaveAsync(SamplePng, Timestamp);

		Assert.Equal(Path.Combine(_folder, "capture-20260721-103000.png"), first);
		Assert.Equal(Path.Combine(_folder, "capture-20260721-103000-1.png"), second);
		Assert.Equal(Path.Combine(_folder, "capture-20260721-103000-2.png"), third);
		Assert.Equal(3, Directory.GetFiles(_folder).Length);
	}

	[Fact]
	public async Task Encodes_to_jpeg_when_configured()
	{
		var encoder = new FakeImageEncoder();
		var (service, settings) = Make(encoder);
		settings.AutoSaveCaptureFolder = _folder;
		settings.AutoSaveCaptureFormat = ImageSaveFormat.Jpeg;
		settings.AutoSaveCaptureEnabled = true;

		var path = await service.TrySaveAsync(SamplePng, Timestamp);

		Assert.Equal(Path.Combine(_folder, "capture-20260721-103000.jpg"), path);
		Assert.Equal(ImageSaveFormat.Jpeg, encoder.LastFormat);
		Assert.Equal(FakeImageEncoder.EncodedMarker, await File.ReadAllBytesAsync(path!));
	}

	[Fact]
	public async Task Falls_back_to_png_when_no_encoder_is_registered()
	{
		// Web ホストのようにエンコーダを持たない環境。拡張子と中身が食い違うより
		// PNG のまま保存する方が安全、という設計を固定する。
		var (service, settings) = Make(encoder: null);
		settings.AutoSaveCaptureFolder = _folder;
		settings.AutoSaveCaptureFormat = ImageSaveFormat.Jpeg;
		settings.AutoSaveCaptureEnabled = true;

		var path = await service.TrySaveAsync(SamplePng, Timestamp);

		Assert.Equal(Path.Combine(_folder, "capture-20260721-103000.png"), path);
		Assert.Equal(SamplePng, await File.ReadAllBytesAsync(path!));
	}

	[Fact]
	public async Task Swallows_encoder_failure_and_keeps_capture_alive()
	{
		var (service, settings) = Make(new ThrowingImageEncoder());
		settings.AutoSaveCaptureFolder = _folder;
		settings.AutoSaveCaptureFormat = ImageSaveFormat.Jpeg;
		settings.AutoSaveCaptureEnabled = true;

		Assert.Null(await service.TrySaveAsync(SamplePng, Timestamp));
		Assert.Empty(Directory.GetFiles(_folder));
	}

	[Fact]
	public async Task Does_not_save_empty_image()
	{
		var (service, settings) = Make();
		settings.AutoSaveCaptureFolder = _folder;
		settings.AutoSaveCaptureEnabled = true;

		Assert.Null(await service.TrySaveAsync([], Timestamp));
		Assert.Empty(Directory.GetFiles(_folder));
	}
}

/// <summary>設定の永続化をメモリ上で模す。MAUI の Preferences 相当。</summary>
internal sealed class FakeSettingsStore : ISecureSettingsStore
{
	private readonly Dictionary<string, string> _plain = [];

	public bool UsingPlaintextFallback => false;

	public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);

	public Task SetAsync(string key, string value) => Task.CompletedTask;

	public void Remove(string key) { }

	public string GetString(string key, string defaultValue) =>
		_plain.TryGetValue(key, out var v) ? v : defaultValue;

	public void SetString(string key, string value) => _plain[key] = value;

	public bool GetBool(string key, bool defaultValue) =>
		_plain.TryGetValue(key, out var v) ? bool.Parse(v) : defaultValue;

	public void SetBool(string key, bool value) => _plain[key] = value.ToString();

	public int GetInt(string key, int defaultValue) =>
		_plain.TryGetValue(key, out var v) ? int.Parse(v) : defaultValue;

	public void SetInt(string key, int value) => _plain[key] = value.ToString();

	public void RemovePlain(string key) => _plain.Remove(key);
}

internal sealed class FakeImageEncoder : IImageEncoder
{
	public static readonly byte[] EncodedMarker = [0xFF, 0xD8, 0xFF];

	public ImageSaveFormat? LastFormat { get; private set; }

	public Task<byte[]> EncodeAsync(byte[] png, ImageSaveFormat format, int jpegQuality = ImageSaveFormats.DefaultJpegQuality, CancellationToken cancellationToken = default)
	{
		LastFormat = format;
		return Task.FromResult(format == ImageSaveFormat.Png ? png : EncodedMarker);
	}
}

internal sealed class ThrowingImageEncoder : IImageEncoder
{
	public Task<byte[]> EncodeAsync(byte[] png, ImageSaveFormat format, int jpegQuality = ImageSaveFormats.DefaultJpegQuality, CancellationToken cancellationToken = default)
		=> throw new InvalidOperationException("encode failed");
}
