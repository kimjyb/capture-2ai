using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Capture2AI.Services;

/// <summary>
/// PNG バイト列を別形式へ変換する Windows 実装。
/// System.Drawing に依存せず、既存のキャプチャ経路（ScreenCaptureService／ImageThumbnailer）と同じ
/// WinRT の BitmapDecoder/BitmapEncoder だけで完結させる。
/// </summary>
public class ImageEncoder : IImageEncoder
{
	public async Task<byte[]> EncodeAsync(
		byte[] png,
		ImageSaveFormat format,
		int jpegQuality = ImageSaveFormats.DefaultJpegQuality,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();

		// PNG は無変換が契約。再エンコードすると無駄に劣化リスク・時間を払うだけなので、
		// コピーも作らず参照をそのまま返す（呼び出し側はこの配列を書き換えない前提）。
		if (format == ImageSaveFormat.Png)
			return png;

		if (png is null || png.Length == 0)
			throw new ArgumentException("変換元の PNG バイト列が空です。", nameof(png));

		// 0 や 101 が来ても WinRT 側で意味が壊れるだけなので、ここで実用範囲へ丸める。
		var quality = Math.Clamp(jpegQuality, 1, 100);

		using var input = new InMemoryRandomAccessStream();
		await input.WriteAsync(png.AsBuffer());
		input.Seek(0);

		var decoder = await BitmapDecoder.CreateAsync(input);
		// 合成式 dst = src*a + 255*(1-a) はストレートアルファ前提。Premultiplied で受け取ると
		// src に既に a が掛かっており式が変わるので、ここで明示的に Straight を要求する。
		using var source = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight);
		cancellationToken.ThrowIfCancellationRequested();

		// JPEG はアルファチャンネルを持てない。透過を含む PNG をそのまま SetSoftwareBitmap に渡すと
		// ArgumentException になるため、必ず Bgra8 + AlphaMode.Ignore へ変換してから渡す。
		// （SetSoftwareBitmap が受け付けるのは Bgra8 かつ Premultiplied/Ignore のみ、という WinRT の制約もここで満たす）
		// ただし単に AlphaMode.Ignore にするだけだと透過部の RGB がそのまま残り、alpha=0 の画素は
		// RGB=0 すなわち黒に潰れる。JPEG は「何かの背景色に焼き込む」しかないので、白へ合成してから渡す。
		// 白を選ぶ理由は Web 実装の toJpegBlob（editor-clipboard.js）が ctx.fillStyle="#fff" で白を敷いて
		// いるのと同じで、プラットフォーム間で保存結果の見た目を揃えるため。
		using var opaque = CompositeOnWhite(source);

		var options = new BitmapPropertySet();
		// PropertyType.Single と宣言した以上、中身も float でなければ実行時に型不一致で落ちる。
		// jpegQuality / 100.0 は double になるので、明示的に float へ落としてから box する。
		options.Add(
			"ImageQuality",
			new BitmapTypedValue((float)(quality / 100.0), Windows.Foundation.PropertyType.Single));

		using var output = new InMemoryRandomAccessStream();
		var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options);
		encoder.SetSoftwareBitmap(opaque);
		await encoder.FlushAsync();
		cancellationToken.ThrowIfCancellationRequested();

		// ReadAsync は渡したバッファではなく戻り値のバッファに結果を返す契約のため、戻り値を使う
		// （ScreenCaptureService と同じ流儀）。
		output.Seek(0);
		var buffer = await output.ReadAsync(
			new Windows.Storage.Streams.Buffer((uint)output.Size),
			(uint)output.Size,
			InputStreamOptions.None);
		return buffer.ToArray();

		// 例外は握り潰さない。拡張子と中身が食い違うファイルを黙って作らない、という IF の契約に従う。
	}

	/// <summary>
	/// Bgra8／ストレートアルファのビットマップを白背景へ合成し、AlphaMode.Ignore のビットマップとして返す。
	/// </summary>
	private static SoftwareBitmap CompositeOnWhite(SoftwareBitmap source)
	{
		var width = source.PixelWidth;
		var height = source.PixelHeight;

		// Bgra8 は 1 画素 4 バイトで行頭も自然に 4 バイト境界へ揃うため、隙間なしの幅×高さ×4 で足りる
		// （CreateCopyFromBuffer にストライド引数が無いのも、この前提が置けるから）。
		var pixels = new byte[width * height * 4];
		// AsBuffer は配列そのものを包む（コピーを作らない）ので、CopyToBuffer の結果は pixels に入る。
		source.CopyToBuffer(pixels.AsBuffer());

		for (int i = 0; i < pixels.Length; i += 4)
		{
			int a = pixels[i + 3];

			// 不透明画素は合成しても値が変わらないので書き込みごと飛ばす。
			// 「先に全画素を走査して完全不透明なら合成自体をスキップ」する早期パスは入れない：
			// どのみち Ignore のビットマップを作り直すコピーは避けられず、事前走査を 1 周足す分だけ
			// 損になる。ループ内のこの分岐で「不透明画像は読むだけ」という同じ効果が得られる。
			if (a == 255)
				continue;

			// dst = src*a + 255*(1-a) を整数で。/255 の前に +127 して四捨五入する。B,G,R に同じ式を適用。
			int inverse = 255 * (255 - a);
			pixels[i] = (byte)((pixels[i] * a + inverse + 127) / 255);
			pixels[i + 1] = (byte)((pixels[i + 1] * a + inverse + 127) / 255);
			pixels[i + 2] = (byte)((pixels[i + 2] * a + inverse + 127) / 255);
			pixels[i + 3] = 255;
		}

		var opaque = SoftwareBitmap.CreateCopyFromBuffer(
			pixels.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);

		// CreateCopyFromBuffer は DPI を既定値で作るため、従来の SoftwareBitmap.Convert 経路で保たれていた
		// 元画像の DPI を引き継ぎ直す。0 を書き戻すとエンコーダが困るので正の値のときだけ上書きする。
		if (source.DpiX > 0)
			opaque.DpiX = source.DpiX;
		if (source.DpiY > 0)
			opaque.DpiY = source.DpiY;
		return opaque;
	}
}
