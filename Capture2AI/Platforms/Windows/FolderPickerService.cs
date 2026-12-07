namespace Capture2AI.Services;

/// <summary>
/// Windows のフォルダ選択ダイアログ（WinRT FolderPicker）。キャプチャ自動保存の保存先指定に使う。
/// FileSavePicker と同じく UI スレッド＋所有ウィンドウ必須のため MainThread へマーシャリングする。
/// </summary>
public class FolderPickerService : IFolderPicker
{
	public bool IsSupported => true;

	/// <summary>
	/// 注意: <paramref name="initialFolder"/> は Windows では反映しない。
	/// FolderPicker の SuggestedStartLocation は PickerLocationId（既知フォルダの列挙値）しか受け付けず、
	/// 任意パスを初期表示フォルダにする手段が無いため（ImageFileSaver と同じ理由）。
	/// </summary>
	public async Task<string?> PickFolderAsync(
		string? initialFolder = null,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return await MainThread.InvokeOnMainThreadAsync(() => PickCoreAsync(cancellationToken));
	}

	private static async Task<string?> PickCoreAsync(CancellationToken cancellationToken)
	{
		// 取れないまま進むと「ボタンを押しても何も起きない」になるので、例外にして呼び出し側に見せる。
		var hwnd = GetWindowHandle();

		var picker = new Windows.Storage.Pickers.FolderPicker
		{
			SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
		};

		// FileTypeFilter が空のまま PickSingleFolderAsync を呼ぶと E_INVALIDARG で落ちる。
		// フォルダ選択に拡張子は無関係だが、WinRT の仕様上ワイルドカードを 1 件入れる必要がある。
		picker.FileTypeFilter.Add("*");

		// WindowsPackageType=None（アンパッケージ）では所有ウィンドウの指定が必須。
		WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

		var folder = await picker.PickSingleFolderAsync();
		cancellationToken.ThrowIfCancellationRequested();

		return folder?.Path; // キャンセル時は null
	}

	// TrayIconService と同じ HWND 取得パターン（Windows 側の各クラスはそれぞれ自前で取っている）。
	private static IntPtr GetWindowHandle()
	{
		var nativeWindow = Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView
			as Microsoft.UI.Xaml.Window;
		if (nativeWindow is null)
			throw new InvalidOperationException("フォルダ選択ダイアログの親ウィンドウを取得できませんでした。");

		var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
		if (hwnd == IntPtr.Zero)
			throw new InvalidOperationException("フォルダ選択ダイアログの親ウィンドウハンドルを取得できませんでした。");

		return hwnd;
	}
}
