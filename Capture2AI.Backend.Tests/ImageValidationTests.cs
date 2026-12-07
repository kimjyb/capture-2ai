using Capture2AI.Backend;
using Xunit;

namespace Capture2AI.Backend.Tests;

public class ImageValidationTests
{
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    [Fact]
    public void IsPng_detects_magic()
    {
        Assert.True(ImageValidation.IsPng(PngHeader));
        Assert.False(ImageValidation.IsPng([0x00, 0x01, 0x02]));
        Assert.False(ImageValidation.IsPng([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0])); // JPEG
    }

    [Fact]
    public void DecodePngBase64_accepts_png_and_strips_data_uri()
    {
        var b64 = Convert.ToBase64String(PngHeader);
        Assert.Equal(PngHeader, ImageValidation.DecodePngBase64(b64));
        Assert.Equal(PngHeader, ImageValidation.DecodePngBase64("data:image/png;base64," + b64));
    }

    [Fact]
    public void DecodePngBase64_rejects_non_png_and_invalid_base64()
    {
        var notPng = Convert.ToBase64String([0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08]);
        var ex1 = Assert.Throws<FormatException>(() => ImageValidation.DecodePngBase64(notPng));
        Assert.Equal("not_png", ex1.Message);

        var ex2 = Assert.Throws<FormatException>(() => ImageValidation.DecodePngBase64("!!!not base64!!!"));
        Assert.Equal("invalid_base64", ex2.Message);
    }

    [Fact]
    public void SanitizeText_removes_controls_keeps_whitespace()
    {
        // 'a' + RLO(U+202E,双方向) + "bc" + BEL(U+0007,Cc) + 改行 + 'd' + タブ + 'e'
        var input = "a‮bc\nd\te";
        var cleaned = ImageValidation.SanitizeText(input);
        Assert.Equal("abc\nd\te", cleaned); // 制御/双方向は除去、改行/タブは保持
    }
}
