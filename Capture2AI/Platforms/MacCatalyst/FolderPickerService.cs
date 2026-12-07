using Foundation;
using static Capture2AI.Services.ObjCInterop;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst のフォルダ選択。ImageFileSaver と同じく、Catalyst SDK に束縛が無い AppKit の
/// NSOpenPanel を ObjCInterop 経由で直接叩く（Catalyst の UIKit は AppKit の上で動くため実行時に必ず存在する）。
///
/// 【サンドボックス前提】App Sandbox は無効（Entitlements.plist）なので、選ばれたフォルダへ
/// 後からバックグラウンドで書き込む自動保存でも security-scoped bookmark の保存・復元は不要。
/// MAS 配布へ切り替える場合はブックマーク化が必須になる。
/// </summary>
public class FolderPickerService : IFolderPicker
{
	/// <summary>NSOpenPanel の runModal が「開く」で返す値（NSModalResponseOK）。</summary>
	private const int NSModalResponseOK = 1;

	public bool IsSupported => Cls("NSOpenPanel") != IntPtr.Zero;

	public async Task<string?> PickFolderAsync(string? initialFolder = null, CancellationToken cancellationToken = default)
	{
		if (!IsSupported)
			throw new PlatformNotSupportedException("NSOpenPanel が利用できないためフォルダ選択ダイアログを表示できません。");

		cancellationToken.ThrowIfCancellationRequested();

		// AppKit のパネルはメインスレッド専用（runModal がメインスレッドのモーダルループを回す）。
		return await MainThread.InvokeOnMainThreadAsync(() => RunOpenPanel(initialFolder)).ConfigureAwait(false);
	}

	/// <summary>NSOpenPanel をフォルダ選択モードで表示し、選ばれたパスを返す。メインスレッドで呼ぶこと。</summary>
	private static string? RunOpenPanel(string? initialFolder)
	{
		// openPanel はクラスメソッドで autorelease 済みのインスタンスを返すため、こちらで release しない。
		var panel = Send(Cls("NSOpenPanel"), Sel("openPanel"));
		if (panel == IntPtr.Zero)
			throw new InvalidOperationException("NSOpenPanel の生成に失敗しました。");

		// フォルダだけを単一選択させる。canCreateDirectories を有効にしておくと、
		// 保存先フォルダをその場で新規作成できて設定画面から出なくて済む。
		Send(panel, Sel("setCanChooseFiles:"), false);
		Send(panel, Sel("setCanChooseDirectories:"), true);
		Send(panel, Sel("setAllowsMultipleSelection:"), false);
		Send(panel, Sel("setCanCreateDirectories:"), true);

		if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
		{
			using var url = NSUrl.FromFilename(initialFolder);
			Send(panel, Sel("setDirectoryURL:"), url.Handle);
		}

		if (SendNInt(panel, Sel("runModal")) != NSModalResponseOK)
			return null;

		// 単一選択に固定しているので URLs 配列を objectAtIndex: で辿らず、
		// NSSavePanel 由来の URL セレクタ（先頭の選択項目を返す）で済ませる。配列操作の分だけ単純で誤りにくい。
		var folderUrl = Send(panel, Sel("URL"));
		if (folderUrl == IntPtr.Zero)
			return null;

		var pathPtr = Send(folderUrl, Sel("path"));
		if (pathPtr == IntPtr.Zero)
			return null;

		// NSString.FromHandle は所有権を取らず中身をコピーするだけ。autorelease 済みなので release しない。
		var path = NSString.FromHandle(pathPtr);
		return string.IsNullOrEmpty(path) ? null : path;
	}
}
