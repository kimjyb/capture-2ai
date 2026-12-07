namespace Capture2AI.Services;

/// <summary>
/// BGRA32（ストレートアルファ）画像に対して枠線・ドロップシャドウを描画する純粋 C# エンジン。
/// 外部画像ライブラリ非依存のため、Linux / Windows / macOS すべてで同一結果かつ単体テスト可能。
/// 元画像のピクセルは 1px も削らず、外側へキャンバスを拡張して枠線・影を付与する。
/// </summary>
public static class CaptureFrameEffects
{
	public readonly record struct BgraImage(byte[] Pixels, int Width, int Height);

	/// <summary>
	/// ストレートアルファ BGRA32 画像に枠線または影を適用して返す。
	/// <see cref="CaptureFrameMode.None"/> の場合は入力をそのまま返す。
	/// </summary>
	public static BgraImage Apply(byte[] srcBgraStraight, int srcWidth, int srcHeight, CaptureFrameOptions options)
	{
		ArgumentNullException.ThrowIfNull(srcBgraStraight);
		ArgumentNullException.ThrowIfNull(options);
		if (srcWidth <= 0) throw new ArgumentOutOfRangeException(nameof(srcWidth));
		if (srcHeight <= 0) throw new ArgumentOutOfRangeException(nameof(srcHeight));
		if (srcBgraStraight.Length < srcWidth * srcHeight * 4)
			throw new ArgumentException("BGRA バッファ長が幅×高さ×4 に満たしません。", nameof(srcBgraStraight));

		if (options.Mode == CaptureFrameMode.None)
			return new BgraImage(srcBgraStraight, srcWidth, srcHeight);

		CaptureFrameOptions.TryParseHexColor(options.NormalizedColorHex, out var r, out var g, out var b);

		return options.Mode switch
		{
			CaptureFrameMode.Border => ApplyBorder(srcBgraStraight, srcWidth, srcHeight, options.ClampedStrength, r, g, b),
			CaptureFrameMode.Shadow => ApplyShadow(srcBgraStraight, srcWidth, srcHeight, options.ClampedStrength, r, g, b),
			_ => new BgraImage(srcBgraStraight, srcWidth, srcHeight),
		};
	}

	/// <summary>ストレートアルファ BGRA32 をプリマルチプライド BGRA32 へ変換する（WinRT / CoreGraphics エンコード用）。</summary>
	public static byte[] ToPremultipliedBgra(byte[] straightBgra)
	{
		ArgumentNullException.ThrowIfNull(straightBgra);
		var dst = new byte[straightBgra.Length];
		for (int i = 0; i < straightBgra.Length; i += 4)
		{
			int a = straightBgra[i + 3];
			if (a == 255)
			{
				dst[i] = straightBgra[i];
				dst[i + 1] = straightBgra[i + 1];
				dst[i + 2] = straightBgra[i + 2];
				dst[i + 3] = 255;
			}
			else if (a == 0)
			{
				dst[i] = 0;
				dst[i + 1] = 0;
				dst[i + 2] = 0;
				dst[i + 3] = 0;
			}
			else
			{
				dst[i] = (byte)((straightBgra[i] * a + 127) / 255);
				dst[i + 1] = (byte)((straightBgra[i + 1] * a + 127) / 255);
				dst[i + 2] = (byte)((straightBgra[i + 2] * a + 127) / 255);
				dst[i + 3] = (byte)a;
			}
		}
		return dst;
	}

	/// <summary>プリマルチプライド BGRA32 をストレートアルファ BGRA32 へ変換する（CoreGraphics デコード用）。</summary>
	public static byte[] ToStraightBgra(byte[] premultipliedBgra)
	{
		ArgumentNullException.ThrowIfNull(premultipliedBgra);
		var dst = new byte[premultipliedBgra.Length];
		for (int i = 0; i < premultipliedBgra.Length; i += 4)
		{
			int a = premultipliedBgra[i + 3];
			if (a == 255)
			{
				dst[i] = premultipliedBgra[i];
				dst[i + 1] = premultipliedBgra[i + 1];
				dst[i + 2] = premultipliedBgra[i + 2];
				dst[i + 3] = 255;
			}
			else if (a == 0)
			{
				dst[i] = 0;
				dst[i + 1] = 0;
				dst[i + 2] = 0;
				dst[i + 3] = 0;
			}
			else
			{
				dst[i] = (byte)Math.Min(255, (premultipliedBgra[i] * 255 + a / 2) / a);
				dst[i + 1] = (byte)Math.Min(255, (premultipliedBgra[i + 1] * 255 + a / 2) / a);
				dst[i + 2] = (byte)Math.Min(255, (premultipliedBgra[i + 2] * 255 + a / 2) / a);
				dst[i + 3] = (byte)a;
			}
		}
		return dst;
	}

	private static BgraImage ApplyBorder(
		byte[] src, int srcW, int srcH, int strength, byte r, byte g, byte b)
	{
		int thickness = CaptureFrameOptions.GetBorderThickness(strength);
		int outW = srcW + thickness * 2;
		int outH = srcH + thickness * 2;
		var dst = new byte[outW * outH * 4];

		// 実寸スクリーンショットでは外角をわずかに丸めて「配図感」を出す（極小画像は四角のまま）
		double outerRadius = (thickness >= 3 && Math.Min(srcW, srcH) >= 32)
			? Math.Min(thickness + 2.0, 10.0)
			: 0.0;

		for (int y = 0; y < outH; y++)
		{
			int rowOff = y * outW * 4;
			bool inInnerY = y >= thickness && y < thickness + srcH;
			for (int x = 0; x < outW; x++)
			{
				if (inInnerY && x >= thickness && x < thickness + srcW)
					continue;

				byte alpha = 255;
				if (outerRadius > 0.0)
				{
					double cov = ComputeRoundedRectCoverage(x + 0.5, y + 0.5, outW, outH, outerRadius);
					alpha = (byte)Math.Clamp((int)Math.Round(cov * 255.0), 0, 255);
				}

				int idx = rowOff + x * 4;
				dst[idx] = b;
				dst[idx + 1] = g;
				dst[idx + 2] = r;
				dst[idx + 3] = alpha;
			}
		}

		// 元画像を中央へ無劣化コピー
		int srcStride = srcW * 4;
		int dstStride = outW * 4;
		for (int y = 0; y < srcH; y++)
			Buffer.BlockCopy(src, y * srcStride, dst, (y + thickness) * dstStride + thickness * 4, srcStride);

		return new BgraImage(dst, outW, outH);
	}

	private static BgraImage ApplyShadow(
		byte[] src, int srcW, int srcH, int strength, byte r, byte g, byte b)
	{
		var (blurRadius, offsetY, opacity, pad) = CaptureFrameOptions.GetShadowParameters(strength);
		int outW = srcW + pad * 2;
		int outH = srcH + pad * 2;

		// 1. 影の元マスク（元画像の矩形を縦オフセット位置へ配置）
		var mask = new float[outW * outH];
		int shadowTop = Math.Min(pad + offsetY, outH - srcH);
		int shadowLeft = pad;
		for (int y = 0; y < srcH; y++)
		{
			int row = (shadowTop + y) * outW + shadowLeft;
			int srcRow = y * srcW * 4;
			for (int x = 0; x < srcW; x++)
			{
				byte srcAlpha = src[srcRow + x * 4 + 3];
				mask[row + x] = srcAlpha / 255f;
			}
		}

		// 2. 3パス分離ボックスブラー（ガウシアン近似・O(W*H) で大画像でも高速）
		var temp = new float[outW * outH];
		int boxRadius = Math.Max(1, (int)Math.Round(blurRadius / 2.2));
		for (int pass = 0; pass < 3; pass++)
		{
			BoxBlurHorizontal(mask, temp, outW, outH, boxRadius);
			BoxBlurVertical(temp, mask, outW, outH, boxRadius);
		}

		// 3. 影レイヤーを出力 BGRA へ書き込む
		var dst = new byte[outW * outH * 4];
		for (int i = 0; i < mask.Length; i++)
		{
			int a = Math.Clamp((int)Math.Round(mask[i] * opacity * 255.0), 0, 255);
			if (a == 0)
				continue;
			int p = i * 4;
			dst[p] = b;
			dst[p + 1] = g;
			dst[p + 2] = r;
			dst[p + 3] = (byte)a;
		}

		// 4. 白背景ドキュメント上で境界が消えないよう、元画像外周 1px にごく薄い縁取りを合成
		const byte hairlineAlpha = 28;
		BlendHairlineBorder(dst, outW, outH, pad - 1, pad - 1, srcW + 2, srcH + 2, r, g, b, hairlineAlpha);

		// 5. 元画像を (pad, pad) にソースオーバー合成
		for (int y = 0; y < srcH; y++)
		{
			int srcRow = y * srcW * 4;
			int dstRow = (y + pad) * outW * 4 + pad * 4;
			for (int x = 0; x < srcW; x++)
			{
				int si = srcRow + x * 4;
				int di = dstRow + x * 4;
				int sa = src[si + 3];
				if (sa == 255)
				{
					dst[di] = src[si];
					dst[di + 1] = src[si + 1];
					dst[di + 2] = src[si + 2];
					dst[di + 3] = 255;
				}
				else if (sa > 0)
				{
					BlendSourceOver(dst, di, src[si], src[si + 1], src[si + 2], (byte)sa);
				}
			}
		}

		return new BgraImage(dst, outW, outH);
	}

	private static void BlendHairlineBorder(
		byte[] dst, int width, int height, int left, int top, int rectW, int rectH,
		byte r, byte g, byte b, byte alpha)
	{
		int right = left + rectW - 1;
		int bottom = top + rectH - 1;
		for (int x = Math.Max(0, left); x <= Math.Min(width - 1, right); x++)
		{
			if (top >= 0 && top < height)
				BlendSourceOver(dst, (top * width + x) * 4, b, g, r, alpha);
			if (bottom >= 0 && bottom < height && bottom != top)
				BlendSourceOver(dst, (bottom * width + x) * 4, b, g, r, alpha);
		}
		for (int y = Math.Max(0, top + 1); y <= Math.Min(height - 1, bottom - 1); y++)
		{
			if (left >= 0 && left < width)
				BlendSourceOver(dst, (y * width + left) * 4, b, g, r, alpha);
			if (right >= 0 && right < width && right != left)
				BlendSourceOver(dst, (y * width + right) * 4, b, g, r, alpha);
		}
	}

	private static void BlendSourceOver(byte[] dst, int di, byte sb, byte sg, byte sr, byte sa)
	{
		int da = dst[di + 3];
		if (da == 0)
		{
			dst[di] = sb;
			dst[di + 1] = sg;
			dst[di + 2] = sr;
			dst[di + 3] = sa;
			return;
		}

		double sAlpha = sa / 255.0;
		double dAlpha = da / 255.0;
		double outAlpha = sAlpha + dAlpha * (1.0 - sAlpha);
		if (outAlpha <= 0.0)
			return;

		double inv = 1.0 - sAlpha;
		dst[di] = (byte)Math.Clamp((int)Math.Round((sb * sAlpha + dst[di] * dAlpha * inv) / outAlpha), 0, 255);
		dst[di + 1] = (byte)Math.Clamp((int)Math.Round((sg * sAlpha + dst[di + 1] * dAlpha * inv) / outAlpha), 0, 255);
		dst[di + 2] = (byte)Math.Clamp((int)Math.Round((sr * sAlpha + dst[di + 2] * dAlpha * inv) / outAlpha), 0, 255);
		dst[di + 3] = (byte)Math.Clamp((int)Math.Round(outAlpha * 255.0), 0, 255);
	}

	private static double ComputeRoundedRectCoverage(double px, double py, int width, int height, double radius)
	{
		double cx = Math.Clamp(px, radius, width - radius);
		double cy = Math.Clamp(py, radius, height - radius);
		double dx = px - cx;
		double dy = py - cy;
		double dist = Math.Sqrt(dx * dx + dy * dy);
		// 1px アンチエイリアス遷移帯
		return Math.Clamp(radius + 0.5 - dist, 0.0, 1.0);
	}

	private static void BoxBlurHorizontal(float[] src, float[] dst, int w, int h, int radius)
	{
		float inv = 1f / (radius * 2 + 1);
		for (int y = 0; y < h; y++)
		{
			int row = y * w;
			float sum = 0f;
			for (int k = -radius; k <= radius; k++)
			{
				int sx = Math.Clamp(k, 0, w - 1);
				sum += src[row + sx];
			}

			for (int x = 0; x < w; x++)
			{
				dst[row + x] = sum * inv;
				int removeIdx = Math.Clamp(x - radius, 0, w - 1);
				int addIdx = Math.Clamp(x + radius + 1, 0, w - 1);
				sum += src[row + addIdx] - src[row + removeIdx];
			}
		}
	}

	private static void BoxBlurVertical(float[] src, float[] dst, int w, int h, int radius)
	{
		float inv = 1f / (radius * 2 + 1);
		for (int x = 0; x < w; x++)
		{
			float sum = 0f;
			for (int k = -radius; k <= radius; k++)
			{
				int sy = Math.Clamp(k, 0, h - 1);
				sum += src[sy * w + x];
			}

			for (int y = 0; y < h; y++)
			{
				dst[y * w + x] = sum * inv;
				int removeIdx = Math.Clamp(y - radius, 0, h - 1);
				int addIdx = Math.Clamp(y + radius + 1, 0, h - 1);
				sum += src[addIdx * w + x] - src[removeIdx * w + x];
			}
		}
	}
}
