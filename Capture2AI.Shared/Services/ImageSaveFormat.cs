namespace Capture2AI.Services;

/// <summary>画像をファイルへ書き出すときの形式。編集画像の「名前を付けて保存」とキャプチャ自動保存で共用する。</summary>
public enum ImageSaveFormat
{
	/// <summary>可逆・既定。エディタの書き出しも履歴もすべて PNG なので無変換で済む。</summary>
	Png,

	/// <summary>非可逆。スクリーンショットを大量に自動保存する用途でサイズを抑えたいとき用。</summary>
	Jpeg,
}

/// <summary><see cref="ImageSaveFormat"/> と拡張子・MIME・設定保存値の相互変換。</summary>
public static class ImageSaveFormats
{
	/// <summary>JPEG 書き出しの品質（0〜100）。設定項目にはせず、実用上妥当な一点に固定する。</summary>
	public const int DefaultJpegQuality = 90;

	/// <summary>先頭のドットを含む拡張子（".png" / ".jpg"）。</summary>
	public static string Extension(this ImageSaveFormat format) =>
		format == ImageSaveFormat.Jpeg ? ".jpg" : ".png";

	public static string MimeType(this ImageSaveFormat format) =>
		format == ImageSaveFormat.Jpeg ? "image/jpeg" : "image/png";

	/// <summary>設定ストアへ保存する安定キー。enum の数値ではなく文字列で持ち、将来の値追加で壊れないようにする。</summary>
	public static string ToStorageValue(this ImageSaveFormat format) =>
		format == ImageSaveFormat.Jpeg ? "jpeg" : "png";

	/// <summary>設定ストアの値を復元する。未知の値・空文字は PNG に丸める。</summary>
	public static ImageSaveFormat Parse(string? value) =>
		string.Equals(value?.Trim(), "jpeg", StringComparison.OrdinalIgnoreCase) ? ImageSaveFormat.Jpeg : ImageSaveFormat.Png;

	/// <summary>ファイルパスの拡張子から形式を判定する（保存ダイアログでユーザーが選んだ形式の解釈に使う）。</summary>
	public static ImageSaveFormat FromPath(string path)
	{
		var ext = Path.GetExtension(path);
		return ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
			? ImageSaveFormat.Jpeg
			: ImageSaveFormat.Png;
	}
}
