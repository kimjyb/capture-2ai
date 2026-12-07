using Foundation;
using UIKit;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst の <see cref="IImageEncoder"/> 実装。UIKit の UIImage で PNG→JPEG 変換する。
/// UIImage のデコード／エンコードは UI 部品ではなく画像処理なのでメインスレッド強制は不要
/// （既存 ImageThumbnailer もバックグラウンドで UIImage を扱っている）。
/// 実処理は同期だが、インターフェイス上は Task を返す契約なので Task.FromResult で包む。
/// </summary>
public class ImageEncoder : IImageEncoder
{
	public Task<byte[]> EncodeAsync(
		byte[] png,
		ImageSaveFormat format,
		int jpegQuality = ImageSaveFormats.DefaultJpegQuality,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		// PNG は入力がそのまま PNG なので無変換で返す（再エンコードするとカラープロファイルや
		// アルファが変質する上に無駄。IF のドキュメントコメントどおりの契約）。
		if (format != ImageSaveFormat.Jpeg)
			return Task.FromResult(png);

		// NSData / UIImage はアンマネージド資源を抱えるため必ず using で解放する。
		// 大きなスクリーンショットを連続保存すると解放漏れがそのままメモリ圧になるため。
		using var data = NSData.FromArray(png);
		using var image = UIImage.LoadFromData(data);
		if (image is null)
			throw new InvalidOperationException("PNG のデコードに失敗しました（UIImage.LoadFromData が null）。");

		// AsJPEG の品質は 0.0〜1.0 の nfloat。呼び出し側の 0〜100 表現から換算する
		// （範囲外の値が来ても例外にせず丸める。品質は見た目の問題で、保存自体は成功させたい）。
		var quality = Math.Clamp(jpegQuality, 0, 100) / 100f;
		using var jpeg = image.AsJPEG(quality);
		if (jpeg is null)
			throw new InvalidOperationException("JPEG への変換に失敗しました（UIImage.AsJPEG が null）。");

		// 変換失敗を握り潰して PNG の中身を .jpg で書き出す事故を防ぐため、
		// ここまでの失敗はすべて例外にしている（IF の契約どおり）。
		return Task.FromResult(jpeg.ToArray());
	}
}
