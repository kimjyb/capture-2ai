using Foundation;
using UIKit;

namespace Capture2AI.Services;

/// <summary>PNG画像を macOS のクリップボード（UIPasteboard）へ読み書きする。UIKit 操作はメインスレッドで行う。</summary>
public class ImageClipboardService : IImageClipboardService
{
	public Task<bool> SetImageAsync(byte[] png) =>
		MainThread.InvokeOnMainThreadAsync(() =>
		{
			try
			{
				using var data = NSData.FromArray(png);
				using var image = UIImage.LoadFromData(data);
				if (image is null)
					return false;

				UIPasteboard.General.Image = image;
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		});

	/// <summary>
	/// クリップボードに画像があれば PNG として取り出す（要望3）。
	/// 画像が無い／取得失敗時は null。
	/// </summary>
	public Task<byte[]?> GetImageAsync() =>
		MainThread.InvokeOnMainThreadAsync(() =>
		{
			try
			{
				var pb = UIPasteboard.General;
				if (!pb.HasImages)
					return (byte[]?)null;

				var image = pb.Image;
				if (image is null)
					return (byte[]?)null;

				using var png = image.AsPNG();
				if (png is null)
					return (byte[]?)null;

				return png.ToArray();
			}
			catch (Exception)
			{
				return (byte[]?)null;
			}
		});
}
