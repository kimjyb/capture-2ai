using System.Globalization;
using System.Text;

namespace Capture2AI.Backend;

/// <summary>入力検証ユーティリティ（旧 <c>validation.py</c> 移植）。PNG マジック判定・base64 デコード・制御文字サニタイズ。</summary>
public static class ImageValidation
{
    // PNG シグネチャ（8 バイト）。
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // 双方向制御文字（Trojan Source 対策含む）。
    private static readonly HashSet<char> BidiControls =
    [
        '‪', '‫', '‬', '‭', '‮',
        '⁦', '⁧', '⁨', '⁩',
        '‎', '‏',
    ];

    public static bool IsPng(byte[] data)
        => data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(PngMagic);

    /// <summary>
    /// base64(PNG, data URI プレフィックス可) をデコード。不正 base64 は "invalid_base64"、PNG でなければ "not_png" を
    /// <see cref="FormatException.Message"/> に入れて投げる（呼び出し側が bad_request にマップ）。
    /// </summary>
    public static byte[] DecodePngBase64(string imageBase64)
    {
        // data URI プレフィックスがあれば剥がす。
        if (imageBase64.StartsWith("data:", StringComparison.Ordinal))
        {
            var comma = imageBase64.IndexOf(',');
            if (comma != -1)
                imageBase64 = imageBase64[(comma + 1)..];
        }
        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(imageBase64);
        }
        catch (FormatException)
        {
            throw new FormatException("invalid_base64");
        }
        if (!IsPng(raw))
            throw new FormatException("not_png");
        return raw;
    }

    /// <summary>制御文字 / 双方向制御文字を除去（改行/タブ/復帰は保持）。長さ判定は呼び出し側で行う。</summary>
    public static string SanitizeText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (BidiControls.Contains(ch))
                continue;
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            // Cc=制御, Cf=書式制御。改行/タブ/復帰は保持。
            if ((cat is UnicodeCategory.Control or UnicodeCategory.Format) && ch is not ('\n' or '\t' or '\r'))
                continue;
            sb.Append(ch);
        }
        return sb.ToString();
    }
}
