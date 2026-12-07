using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;

namespace Capture2AI.Services;

/// <summary>
/// PNG画像をWindowsのクリップボードへ読み書きする。
/// WinRT の Clipboard は UI スレッドで呼ぶ必要があるため MainThread へマーシャリングする。
/// Clipboard/DataPackage は MAUI の同名型とあいまいになるため完全修飾で参照する。
/// </summary>
public class ImageClipboardService : IImageClipboardService
{
	public Task<bool> SetImageAsync(byte[] png) =>
		MainThread.InvokeOnMainThreadAsync(async () =>
		{
			try
			{
				// DataPackage がデータを遅延読み出しするため、ストリームは Dispose せずクリップボードへ委ねる
				var stream = new InMemoryRandomAccessStream();
				await stream.WriteAsync(png.AsBuffer());
				stream.Seek(0);

				var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
				package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
				Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
				return true;
			}
			catch (Exception)
			{
				return false;
			}
		});

	/// <summary>
	/// クリップボードにビットマップがあれば PNG として取り出す（要望3）。
	/// 画像が無い／取得失敗時は null。失敗を握り潰し、呼び出し側で「画像なし」と扱えるようにする。
	/// </summary>
	public Task<byte[]?> GetImageAsync() =>
		MainThread.InvokeOnMainThreadAsync(async () =>
		{
			try
			{
				var content = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
				if (content is null ||
					!content.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Bitmap))
				{
					return (byte[]?)null;
				}

				var bitmapRef = await content.GetBitmapAsync();
				using var srcStream = await bitmapRef.OpenReadAsync();

				// 取得したビットマップを PNG にエンコードし直して byte[] 化する。
				var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(srcStream);
				var softwareBitmap = await decoder.GetSoftwareBitmapAsync();

				using var outStream = new InMemoryRandomAccessStream();
				var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
					Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, outStream);
				encoder.SetSoftwareBitmap(softwareBitmap);
				await encoder.FlushAsync();

				outStream.Seek(0);
				var bytes = new byte[outStream.Size];
				await outStream.ReadAsync(bytes.AsBuffer(), (uint)outStream.Size, InputStreamOptions.None);
				return bytes;
			}
			catch (Exception)
			{
				return (byte[]?)null;
			}
		});
}
