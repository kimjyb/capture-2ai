namespace Capture2AI.Services;

/// <summary>
/// Windows の「名前を付けて保存」ダイアログ（WinRT FileSavePicker）で保存先を選ばせ、
/// 選ばれた拡張子に合わせて変換してから書き出す。
/// WinRT のピッカーは UI スレッド＋所有ウィンドウ必須のため、
/// ImageClipboardService と同じく MainThread へマーシャリングする。
///
/// 【形式選択】PNG/JPEG は呼び出し元 UI（エディタのプルダウン）で選び <c>defaultFormat</c> で渡ってくる。
/// これは macOS の NSSavePanel が形式ポップアップを出せない（showsContentTypes は macOS 15 以降・既定 OFF）
/// ためで、OS 差を UI 側で吸収する設計。ただし Windows の FileSavePicker は「ファイルの種類」を本当に
/// 出せるので、ここでは PNG/JPEG の両方を FileTypeChoices に入れ、ダイアログ上でも変更できるままにする
/// （defaultFormat は「どちらを既定選択にするか」に使う）。
/// </summary>
public class ImageFileSaver : IImageFileSaver
{
	private readonly IImageEncoder _encoder;

	public ImageFileSaver(IImageEncoder encoder) => _encoder = encoder;

	public bool IsSupported => true;

	/// <summary>
	/// 注意: <paramref name="initialFolder"/> は Windows では反映しない。
	/// WinRT の FileSavePicker は SuggestedStartLocation に PickerLocationId（既知フォルダの列挙値）しか
	/// 受け付けず、任意パスを初期表示フォルダとして指定する手段が無い。
	/// StorageFolder.GetFolderFromPathAsync で StorageFolder を取れても差し込む先が無いため、
	/// 中途半端な近似をするより「PicturesLibrary 固定＋OS が覚えた直近フォルダに任せる」ほうが
	/// ユーザーの体感が安定する。よって実在チェックすらせず素直に無視する。
	/// </summary>
	public async Task<string?> SaveImageAsync(
		byte[] png,
		string suggestedFileName,
		ImageSaveFormat defaultFormat = ImageSaveFormat.Png,
		string? initialFolder = null,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return await MainThread.InvokeOnMainThreadAsync(
			() => SaveCoreAsync(png, suggestedFileName, defaultFormat, cancellationToken));
	}

	private async Task<string?> SaveCoreAsync(
		byte[] png,
		string suggestedFileName,
		ImageSaveFormat defaultFormat,
		CancellationToken cancellationToken)
	{
		// InitializeWithWindow より先に HWND を確定させる。取れないなら「ダイアログが出ないまま無反応」に
		// なるのが最悪なので、黙って null を返さず例外にして呼び出し側にエラー表示させる。
		var hwnd = GetWindowHandle();

		var picker = new Windows.Storage.Pickers.FileSavePicker
		{
			SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
			// 拡張子付きで渡ってきても二重拡張子（foo.png.png）にならないよう、ここで必ず落とす。
			SuggestedFileName = BuildSuggestedFileName(suggestedFileName),
		};

		// FileTypeChoices は最初に Add した項目が既定選択になる。呼び出し元 UI で選ばれた
		// defaultFormat が JPEG のときは JPEG を先に入れる。2 件とも残すのは、Windows では
		// ダイアログ上でも種類を変えられるのが自然な体験だから（Mac のように 1 件へは絞らない）。
		// なお空のままだと PickSaveFileAsync が例外になるため必ず 2 件入れる。
		if (defaultFormat == ImageSaveFormat.Jpeg)
		{
			picker.FileTypeChoices.Add("JPEG 画像", new List<string> { ".jpg", ".jpeg" });
			picker.FileTypeChoices.Add("PNG 画像", new List<string> { ".png" });
		}
		else
		{
			picker.FileTypeChoices.Add("PNG 画像", new List<string> { ".png" });
			picker.FileTypeChoices.Add("JPEG 画像", new List<string> { ".jpg", ".jpeg" });
		}

		// WindowsPackageType=None（アンパッケージ）ではピッカーに所有ウィンドウを教えないと
		// COMException で落ちる。パッケージ版と違いこの一行が必須。
		WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

		var file = await picker.PickSaveFileAsync();
		if (file is null)
			return null; // ユーザーキャンセル

		cancellationToken.ThrowIfCancellationRequested();

		// 形式はダイアログで実際に決まった拡張子に従う（ユーザーが種類を切り替えた場合も追随するため、
		// defaultFormat ではなくパスから判定する）。
		var format = ImageSaveFormats.FromPath(file.Path);
		var bytes = await _encoder.EncodeAsync(png, format, ImageSaveFormats.DefaultJpegQuality, cancellationToken);

		// OneDrive などの同期先・仮想ファイルに書くとき、DeferUpdates〜CompleteUpdatesAsync で挟まないと
		// 書き込み途中の内容が同期されてファイルが壊れることがある。WinRT の正攻法どおりに書く。
		Windows.Storage.CachedFileManager.DeferUpdates(file);
		await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
		var status = await Windows.Storage.CachedFileManager.CompleteUpdatesAsync(file);

		// CompleteAndRenamed は「別名で確定した」成功。それ以外（Failed/Incomplete 等）は
		// 中途半端なファイルが残るため、成功したふりをせず例外にする。
		if (status != Windows.Storage.Provider.FileUpdateStatus.Complete &&
			status != Windows.Storage.Provider.FileUpdateStatus.CompleteAndRenamed)
		{
			throw new IOException($"ファイルの保存を完了できませんでした（{status}）: {file.Path}");
		}

		return file.Path;
	}

	// 拡張子は FileTypeChoices 側で決まるため、初期ファイル名からは必ず落とす。
	// 空になった場合はピッカーがそのまま表示できるよう当たり障りのない既定名にする。
	private static string BuildSuggestedFileName(string suggestedFileName)
	{
		if (string.IsNullOrWhiteSpace(suggestedFileName))
			return "image";

		var name = Path.GetFileNameWithoutExtension(suggestedFileName.Trim());
		return string.IsNullOrWhiteSpace(name) ? "image" : name;
	}

	// TrayIconService / ScreenCaptureService と同じ HWND 取得パターン。
	// Windows 側の各クラスはそれぞれ自前で取っているので、ここでも共通化せずファイル内に閉じる。
	private static IntPtr GetWindowHandle()
	{
		var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView
			as Microsoft.UI.Xaml.Window;
		if (nativeWindow is null)
			throw new InvalidOperationException("保存ダイアログの親ウィンドウを取得できませんでした。");

		var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
		if (hwnd == IntPtr.Zero)
			throw new InvalidOperationException("保存ダイアログの親ウィンドウハンドルを取得できませんでした。");

		return hwnd;
	}
}
