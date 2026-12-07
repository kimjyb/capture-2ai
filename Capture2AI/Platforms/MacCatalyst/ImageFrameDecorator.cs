using CoreGraphics;
using Foundation;
using UIKit;

namespace Capture2AI.Services;

/// <summary>
/// Mac Catalyst 向けの <see cref="IImageFrameDecorator"/> 実装。
/// CoreGraphics / UIImage で PNG を BGRA32 へ展開し、共有の <see cref="CaptureFrameEffects"/> で枠線・影を適用する。
/// </summary>
public sealed class ImageFrameDecorator : IImageFrameDecorator
{
	public Task<byte[]> ApplyAsync(
		byte[] png, CaptureFrameOptions options, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(png);
		ArgumentNullException.ThrowIfNull(options);
		cancellationToken.ThrowIfCancellationRequested();

		if (png.Length == 0 || options.Mode == CaptureFrameMode.None)
			return Task.FromResult(png);

		return Task.Run(() =>
		{
			cancellationToken.ThrowIfCancellationRequested();

			using var data = NSData.FromArray(png);
			using var image = UIImage.LoadFromData(data);
			var cgImage = image?.CGImage;
			if (cgImage is null)
				return png;

			int w = (int)cgImage.Width;
			int h = (int)cgImage.Height;
			if (w <= 0 || h <= 0)
				return png;

			var premulSrc = new byte[w * h * 4];
			using var colorSpace = CGColorSpace.CreateDeviceRGB();
			var flags = (CGBitmapFlags)CGImageAlphaInfo.PremultipliedFirst | CGBitmapFlags.ByteOrder32Little;

			using (var srcCtx = new CGBitmapContext(premulSrc, w, h, 8, w * 4, colorSpace, flags))
			{
				srcCtx.DrawImage(new CGRect(0, 0, w, h), cgImage);
			}

			var straight = CaptureFrameEffects.ToStraightBgra(premulSrc);
			var styled = CaptureFrameEffects.Apply(straight, w, h, options);
			var premulDst = CaptureFrameEffects.ToPremultipliedBgra(styled.Pixels);

			using var dstCtx = new CGBitmapContext(
				premulDst, styled.Width, styled.Height, 8, styled.Width * 4, colorSpace, flags);
			using var outCg = dstCtx.ToImage();
			if (outCg is null)
				return png;

			using var outUi = UIImage.FromImage(outCg);
			using var outData = outUi.AsPNG();
			return outData?.ToArray() ?? png;
		}, cancellationToken);
	}
}
