using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Capture2AI.Services;

public class ImageThumbnailer : IImageThumbnailer
{
	public async Task<byte[]?> CreateThumbnailAsync(byte[] png, int maxWidth)
	{
		try
		{
			using var input = new InMemoryRandomAccessStream();
			await input.WriteAsync(png.AsBuffer());
			input.Seek(0);

			var decoder = await BitmapDecoder.CreateAsync(input);
			if (decoder.PixelWidth <= maxWidth)
				return null; // 既に十分小さい → フル画像を使う

			var scale = (double)maxWidth / decoder.PixelWidth;
			var transform = new BitmapTransform
			{
				ScaledWidth = (uint)maxWidth,
				ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)),
				InterpolationMode = BitmapInterpolationMode.Fant,
			};

			var pixelData = await decoder.GetPixelDataAsync(
				BitmapPixelFormat.Bgra8,
				BitmapAlphaMode.Premultiplied,
				transform,
				ExifOrientationMode.IgnoreExifOrientation,
				ColorManagementMode.DoNotColorManage);

			using var output = new InMemoryRandomAccessStream();
			var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
			encoder.SetPixelData(
				BitmapPixelFormat.Bgra8,
				BitmapAlphaMode.Premultiplied,
				transform.ScaledWidth,
				transform.ScaledHeight,
				96, 96,
				pixelData.DetachPixelData());
			await encoder.FlushAsync();

			output.Seek(0);
			var buffer = await output.ReadAsync(
				new Windows.Storage.Streams.Buffer((uint)output.Size),
				(uint)output.Size,
				InputStreamOptions.None);
			return buffer.ToArray();
		}
		catch (Exception)
		{
			return null;
		}
	}
}
