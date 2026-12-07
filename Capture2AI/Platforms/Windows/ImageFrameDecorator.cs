using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Capture2AI.Services;

/// <summary>
/// Windows 向けの <see cref="IImageFrameDecorator"/> 実装。
/// WinRT の BitmapDecoder / BitmapEncoder で PNG を BGRA32 へ変換し、
/// 共有の <see cref="CaptureFrameEffects"/> で枠線・ドロップシャドウを描画する。
/// </summary>
public sealed class ImageFrameDecorator : IImageFrameDecorator
{
	public async Task<byte[]> ApplyAsync(
		byte[] png, CaptureFrameOptions options, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(png);
		ArgumentNullException.ThrowIfNull(options);
		cancellationToken.ThrowIfCancellationRequested();

		if (png.Length == 0 || options.Mode == CaptureFrameMode.None)
			return png;

		using var input = new InMemoryRandomAccessStream();
		await input.WriteAsync(png.AsBuffer());
		input.Seek(0);

		var decoder = await BitmapDecoder.CreateAsync(input);
		var pixelProvider = await decoder.GetPixelDataAsync(
			BitmapPixelFormat.Bgra8,
			BitmapAlphaMode.Straight,
			new BitmapTransform(),
			ExifOrientationMode.IgnoreExifOrientation,
			ColorManagementMode.DoNotColorManage);
		cancellationToken.ThrowIfCancellationRequested();

		var srcStraight = pixelProvider.DetachPixelData();
		var width = (int)decoder.PixelWidth;
		var height = (int)decoder.PixelHeight;
		var dpiX = decoder.DpiX > 0 ? decoder.DpiX : 96;
		var dpiY = decoder.DpiY > 0 ? decoder.DpiY : 96;

		// ピクセル演算は UI スレッドを塞がないようバックグラウンドで実行する
		var (premultiplied, outW, outH) = await Task.Run(() =>
		{
			cancellationToken.ThrowIfCancellationRequested();
			var styled = CaptureFrameEffects.Apply(srcStraight, width, height, options);
			var premul = CaptureFrameEffects.ToPremultipliedBgra(styled.Pixels);
			return (premul, styled.Width, styled.Height);
		}, cancellationToken);

		using var output = new InMemoryRandomAccessStream();
		var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
		encoder.SetPixelData(
			BitmapPixelFormat.Bgra8,
			BitmapAlphaMode.Premultiplied,
			(uint)outW,
			(uint)outH,
			dpiX,
			dpiY,
			premultiplied);
		await encoder.FlushAsync();
		cancellationToken.ThrowIfCancellationRequested();

		output.Seek(0);
		var buffer = await output.ReadAsync(
			new Windows.Storage.Streams.Buffer((uint)output.Size),
			(uint)output.Size,
			InputStreamOptions.None);
		return buffer.ToArray();
	}
}
