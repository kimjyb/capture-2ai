namespace Capture2AI.Services;

/// <summary>
/// PNG バイト列を別の画像形式へ変換する。プラットフォーム固有実装
/// （Windows=WinRT BitmapEncoder / macOS=UIImage）。
/// Web には実装を持たない（サーバ側で画像処理をしない方針）ため、依存側は null 許容で受ける。
/// </summary>
public interface IImageEncoder
{
	/// <summary>
	/// PNG バイト列を <paramref name="format"/> へ変換する。
	/// PNG 指定時は無変換で入力をそのまま返す。変換に失敗した場合は例外を投げる
	/// （拡張子と中身が食い違うファイルを黙って作らないため）。
	/// </summary>
	Task<byte[]> EncodeAsync(byte[] png, ImageSaveFormat format, int jpegQuality = ImageSaveFormats.DefaultJpegQuality, CancellationToken cancellationToken = default);
}
