using Foundation;
using static Capture2AI.Services.ObjCInterop;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst の「名前を付けて保存」。Catalyst SDK には NSSavePanel の束縛が無いが、
/// Catalyst の UIKit は AppKit の上で動くため AppKit クラスは実行時に必ずプロセスへ存在する
/// （TrayIconService の NSStatusBar／WindowController の NSWindow が同じ手口で実働している）。
/// よって ObjCInterop 経由で NSSavePanel を直接叩く。
///
/// 【形式選択】NSSavePanel には「ファイル形式」ポップアップを出す実用的な手段が無い
/// （showsContentTypes は macOS 15 以降・既定 OFF・候補は UTType 配列）。そのため PNG/JPEG は
/// 呼び出し元 UI（エディタのプルダウン）で選ばせ、ここは <c>defaultFormat</c> をそのまま既定として使う。
///
/// 【サンドボックス前提】本アプリは Entitlements.plist で com.apple.security.app-sandbox = false
/// （screencapture を子プロセス起動するため）。したがってパネルが返した URL へそのまま
/// File.WriteAllBytes でき、security-scoped bookmark（startAccessingSecurityScopedResource）は不要。
/// 将来 Mac App Store 配布へ切り替えるとサンドボックス必須になり、ここは書き込み失敗するので要改修。
/// </summary>
public class ImageFileSaver : IImageFileSaver
{
	/// <summary>NSSavePanel の runModal がキャンセル以外＝OK で返す値（NSModalResponseOK）。</summary>
	private const int NSModalResponseOK = 1;

	private readonly IImageEncoder _encoder;

	public ImageFileSaver(IImageEncoder encoder) => _encoder = encoder;

	/// <summary>
	/// AppKit が引けるかを実行時に判定する。Catalyst の将来バージョンで AppKit クラスが
	/// 引けなくなった場合に「黙って何も起きない」ではなく機能非対応として扱えるようにするため。
	/// </summary>
	public bool IsSupported => Cls("NSSavePanel") != IntPtr.Zero;

	public async Task<string?> SaveImageAsync(
		byte[] png,
		string suggestedFileName,
		ImageSaveFormat defaultFormat = ImageSaveFormat.Png,
		string? initialFolder = null,
		CancellationToken cancellationToken = default)
	{
		if (!IsSupported)
			throw new PlatformNotSupportedException("NSSavePanel が利用できないため保存ダイアログを表示できません。");

		cancellationToken.ThrowIfCancellationRequested();

		// AppKit のパネルはメインスレッド専用。runModal はユーザーが閉じるまでメインスレッドを
		// 占有する（モーダルループ）ので、変換とファイル書き込みはパネルを閉じた後に外へ出す。
		var path = await MainThread.InvokeOnMainThreadAsync(
			() => RunSavePanel(suggestedFileName, defaultFormat, initialFolder)).ConfigureAwait(false);

		if (path is null)
			return null; // ユーザーキャンセル

		cancellationToken.ThrowIfCancellationRequested();

		// 形式は defaultFormat（エディタの「名前を付けて保存」プルダウンで選ばれた値）が既定だが、
		// ユーザーが名前欄で拡張子を打ち替えた場合はそちらを尊重したいのでパスから判定し直す。
		// パネルが拡張子なしで返す（手打ちで消した）ケースだけ既定形式の拡張子を補う。
		if (string.IsNullOrEmpty(Path.GetExtension(path)))
			path += defaultFormat.Extension();

		// 変換失敗は例外がそのまま伝播する（拡張子と中身が食い違うファイルを作らないため）。
		var bytes = await _encoder.EncodeAsync(png, ImageSaveFormats.FromPath(path), cancellationToken: cancellationToken)
			.ConfigureAwait(false);
		await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
		return path;
	}

	/// <summary>NSSavePanel を組み立ててモーダル表示し、選ばれたパスを返す。メインスレッドで呼ぶこと。</summary>
	private static string? RunSavePanel(string suggestedFileName, ImageSaveFormat defaultFormat, string? initialFolder)
	{
		// savePanel はクラスメソッドで autorelease 済みのインスタンスを返すため、こちらで release しない。
		var panel = Send(Cls("NSSavePanel"), Sel("savePanel"));
		if (panel == IntPtr.Zero)
			throw new InvalidOperationException("NSSavePanel の生成に失敗しました。");

		// 初期ファイル名。suggestedFileName は「capture_2026-07-21_10.30.05」のように
		// ドットを含み得るので Path.HasExtension では判定せず、常に defaultFormat の拡張子を足す。
		// 下の allowedFileTypes と必ず同じ形式にすること（食い違うとパネルが名前を書き換えて混乱する）。
		using var name = new NSString(suggestedFileName + defaultFormat.Extension());
		Send(panel, Sel("setNameFieldStringValue:"), name.Handle);

		// ★NSSavePanel は「ファイル形式」ポップアップを出せない前提で設計している。
		// 形式選択コントロールを出すのは showsContentTypes プロパティのみで、これは
		// (1) macOS 15 以降限定 (2) 既定 NO (3) 候補は allowedContentTypes(UTType 配列) であり、
		// 文字列配列の allowedFileTypes には形式ポップアップを出す効果は無い（NSSavePanel.h の仕様）。
		// allowedFileTypes の効果は「保存を許可する拡張子の集合」と「拡張子未入力時に先頭を補う」だけ。
		// よって PNG/JPEG の選択はエディタ側のプルダウン（＝Windows と同じ体験）で行い、
		// ここでは選ばれた形式の拡張子だけを許可する。こうすると未入力時に正しい拡張子が補われ、
		// 別形式の拡張子を手打ちされても AppKit が弾いてくれる。
		// setAllowedFileTypes: は macOS 12 で allowedContentTypes(UTType) に置き換えられ非推奨だが、
		// UTType は Catalyst からブリッジしづらく、文字列配列版のほうが ObjC 直叩きで確実なので採用する。
		using var types = defaultFormat == ImageSaveFormat.Jpeg
			? NSArray.FromStrings("jpg", "jpeg")
			: NSArray.FromStrings("png");
		Send(panel, Sel("setAllowedFileTypes:"), types.Handle);

		// 初期フォルダ。存在しないパスを渡すとパネルが無反応になることがあるので実在確認してから。
		if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
		{
			using var url = NSUrl.FromFilename(initialFolder);
			Send(panel, Sel("setDirectoryURL:"), url.Handle);
		}

		// NSModalResponse は NSInteger。OK(1) 以外（キャンセルは 0／負値）はすべてキャンセル扱い。
		if (SendNInt(panel, Sel("runModal")) != NSModalResponseOK)
			return null;

		var fileUrl = Send(panel, Sel("URL"));
		if (fileUrl == IntPtr.Zero)
			return null;

		var pathPtr = Send(fileUrl, Sel("path"));
		if (pathPtr == IntPtr.Zero)
			return null;

		// NSString.FromHandle は所有権を取らずに中身をコピーするだけ（既存 TrayIconService と同じ流儀）。
		// URL/path はどちらも autorelease されたオブジェクトなので、こちらから release してはならない。
		var path = NSString.FromHandle(pathPtr);
		return string.IsNullOrEmpty(path) ? null : path;
	}
}
