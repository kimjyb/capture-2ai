using CoreGraphics;
using Foundation;
using UIKit;

namespace Capture2AI.Services;

public class ImageThumbnailer : IImageThumbnailer
{
	public Task<byte[]?> CreateThumbnailAsync(byte[] png, int maxWidth) => Task.Run<byte[]?>(() =>
	{
		try
		{
			using var data = NSData.FromArray(png);
			using var image = UIImage.LoadFromData(data);
			if (image is null)
				return null;

			double width = image.Size.Width;
			double height = image.Size.Height;
			if (width <= maxWidth || width <= 0)
				return null; // 既に十分小さい → フル画像を使う

			var ratio = maxWidth / width;
			var newSize = new CGSize(maxWidth, Math.Max(1, height * ratio));

			var format = new UIGraphicsImageRendererFormat { Scale = 1 }; // 出力を等倍ピクセルに
			using var renderer = new UIGraphicsImageRenderer(newSize, format);
			using var resized = renderer.CreateImage(ctx => image.Draw(new CGRect(CGPoint.Empty, newSize)));
			using var thumbData = resized.AsPNG();
			return thumbData?.ToArray();
		}
		catch (Exception)
		{
			return null;
		}
	});
}
