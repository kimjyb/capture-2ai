using System.Globalization;

namespace Capture2AI.Services;

/// <summary>キャプチャ画像に適用する枠線・影エフェクトの種類。</summary>
public enum CaptureFrameMode
{
	None = 0,
	Shadow = 1,
	Border = 2,
}

public static class CaptureFrameModes
{
	public static string ToStorageValue(this CaptureFrameMode mode) => mode switch
	{
		CaptureFrameMode.Shadow => "shadow",
		CaptureFrameMode.Border => "border",
		_ => "none",
	};

	public static CaptureFrameMode Parse(string? value) => value?.Trim().ToLowerInvariant() switch
	{
		"shadow" => CaptureFrameMode.Shadow,
		"border" => CaptureFrameMode.Border,
		_ => CaptureFrameMode.None,
	};
}

/// <summary>キャプチャ画像の枠線・影エフェクト設定。</summary>
public sealed record CaptureFrameOptions(
	CaptureFrameMode Mode,
	int Strength = CaptureFrameOptions.DefaultStrength,
	string ColorHex = CaptureFrameOptions.DefaultColorHex,
	bool AlwaysApply = false)
{
	public const int MinStrength = 1;
	public const int MaxStrength = 100;
	public const int DefaultStrength = 40;
	public const string DefaultColorHex = "#1E293B";

	public int ClampedStrength => Math.Clamp(Strength, MinStrength, MaxStrength);
	public string NormalizedColorHex => NormalizeColorHex(ColorHex);

	/// <summary>指定色が有効な #RRGGBB でなければ既定色に正規化する。</summary>
	public static string NormalizeColorHex(string? hex)
	{
		if (TryParseHexColor(hex, out var r, out var g, out var b))
			return $"#{r:X2}{g:X2}{b:X2}";
		return DefaultColorHex;
	}

	/// <summary>#RRGGBB または #RGB 形式のカラーコードを RGB バイトへ変換する。</summary>
	public static bool TryParseHexColor(string? hex, out byte r, out byte g, out byte b)
	{
		r = 0x1E;
		g = 0x29;
		b = 0x3B;
		if (string.IsNullOrWhiteSpace(hex))
			return false;

		var s = hex.Trim();
		if (s.StartsWith('#'))
			s = s[1..];

		if (s.Length == 3)
		{
			if (byte.TryParse(new string(s[0], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r3) &&
				byte.TryParse(new string(s[1], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g3) &&
				byte.TryParse(new string(s[2], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b3))
			{
				r = r3;
				g = g3;
				b = b3;
				return true;
			}
			return false;
		}

		if (s.Length == 6 &&
			byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r6) &&
			byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g6) &&
			byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b6))
		{
			r = r6;
			g = g6;
			b = b6;
			return true;
		}

		return false;
	}

	/// <summary>枠線モード時の太さ（1〜16px）を強度（1〜100）から算出する。</summary>
	public static int GetBorderThickness(int strength)
	{
		var clamped = Math.Clamp(strength, MinStrength, MaxStrength);
		return Math.Clamp((int)Math.Round(1.0 + (clamped - 1) * 15.0 / 99.0), 1, 16);
	}

	/// <summary>影モード時のぼかし半径・縦オフセット・最大不透明度・外側余白を強度（1〜100）から算出する。</summary>
	public static (int BlurRadius, int OffsetY, double Opacity, int Padding) GetShadowParameters(int strength)
	{
		var s = (Math.Clamp(strength, MinStrength, MaxStrength) - 1) / 99.0;
		var blurRadius = Math.Clamp((int)Math.Round(4.0 + s * 28.0), 4, 32);
		var offsetY = Math.Clamp((int)Math.Round(2.0 + s * 10.0), 2, 12);
		var opacity = Math.Clamp(0.18 + s * 0.42, 0.18, 0.60);
		var padding = blurRadius + offsetY + 6;
		return (blurRadius, offsetY, opacity, padding);
	}

	/// <summary>枠線・影によって元画像が内側へずれるピクセルオフセット（注釈座標の補正に使用）。</summary>
	public (int OffsetX, int OffsetY) GetContentOffset() => Mode switch
	{
		CaptureFrameMode.Border => (GetBorderThickness(ClampedStrength), GetBorderThickness(ClampedStrength)),
		CaptureFrameMode.Shadow => (GetShadowParameters(ClampedStrength).Padding, GetShadowParameters(ClampedStrength).Padding),
		_ => (0, 0),
	};
}
