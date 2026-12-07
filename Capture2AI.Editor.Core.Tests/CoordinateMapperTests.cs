using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

/// <summary>
/// CoordinateMapper の単体テスト（設計仕様 §12.1「最重要・回帰しやすい」）。
/// aspect-fit スケール・中央寄せ余白・表示↔画素の往復一致・クランプ・矩形射影を検証する。
/// </summary>
public class CoordinateMapperTests
{
    private const double Eps = 1e-9;

    [Fact]
    public void LetterboxFit_WideDisplay_CentersHorizontally()
    {
        // 画像 100x100 を 400x200 表示域へ。fit=min(4,2)=2 → 描画 200x200、左右余白各 100。
        var m = new CoordinateMapper(100, 100, 400, 200);

        Assert.Equal(2.0, m.RenderedWidth / 100, Eps);   // fit=2
        Assert.Equal(200, m.RenderedWidth, Eps);
        Assert.Equal(200, m.RenderedHeight, Eps);
        Assert.Equal(100, m.OffsetX, Eps);               // (400-200)/2
        Assert.Equal(0, m.OffsetY, Eps);                 // (200-200)/2
        Assert.Equal(0.5, m.Scale, Eps);                 // 画素/表示px = 1/fit
    }

    [Fact]
    public void PillarboxFit_TallDisplay_CentersVertically()
    {
        // 画像 100x100 を 200x400 表示域へ。fit=min(2,4)=2 → 描画 200x200、上下余白各 100。
        var m = new CoordinateMapper(100, 100, 200, 400);

        Assert.Equal(0, m.OffsetX, Eps);
        Assert.Equal(100, m.OffsetY, Eps);
    }

    [Fact]
    public void ToPixel_ImageCorners_MapToPixelBounds()
    {
        var m = new CoordinateMapper(100, 100, 400, 200); // offsetX=100, scale=0.5

        // 画像左上隅 = 表示(100,0)
        var topLeft = m.ToPixel(100, 0);
        Assert.Equal(0, topLeft.X, Eps);
        Assert.Equal(0, topLeft.Y, Eps);

        // 画像右下隅 = 表示(300,200)
        var bottomRight = m.ToPixel(300, 200);
        Assert.Equal(100, bottomRight.X, Eps);
        Assert.Equal(100, bottomRight.Y, Eps);

        // 画像中心 = 表示(200,100)
        var center = m.ToPixel(200, 100);
        Assert.Equal(50, center.X, Eps);
        Assert.Equal(50, center.Y, Eps);
    }

    [Theory]
    [InlineData(640, 480, 1280, 720, 200, 150)]
    [InlineData(1920, 1080, 800, 600, 640, 360)]
    [InlineData(33, 77, 500, 410, 11, 70)]
    public void RoundTrip_PixelToDisplayToPixel_IsIdentity(
        int iw, int ih, double dw, double dh, double px, double py)
    {
        var m = new CoordinateMapper(iw, ih, dw, dh);

        var d = m.ToDisplay(px, py);
        var back = m.ToPixel(d.X, d.Y);

        Assert.Equal(px, back.X, 1e-6);
        Assert.Equal(py, back.Y, 1e-6);
    }

    [Theory]
    [InlineData(100, 100, 400, 200, 200, 100)] // display center → pixel center
    public void RoundTrip_DisplayToPixelToDisplay_IsIdentity(
        int iw, int ih, double dw, double dh, double dx, double dy)
    {
        var m = new CoordinateMapper(iw, ih, dw, dh);

        var p = m.ToPixel(dx, dy);
        var back = m.ToDisplay(p.X, p.Y);

        Assert.Equal(dx, back.X, 1e-6);
        Assert.Equal(dy, back.Y, 1e-6);
    }

    [Fact]
    public void ToPixelClamped_OutsideDisplay_ClampsToImageBounds()
    {
        var m = new CoordinateMapper(100, 100, 400, 200);

        // 表示域の左余白（画像外）でドラッグ → 画素 X は 0 にクランプ。
        var left = m.ToPixelClamped(0, 0);
        Assert.Equal(0, left.X, Eps);

        // 表示域右端を超える → 画素 X は 100（画像幅）にクランプ。
        var right = m.ToPixelClamped(10_000, 10_000);
        Assert.Equal(100, right.X, Eps);
        Assert.Equal(100, right.Y, Eps);
    }

    [Fact]
    public void IsInsideImage_DistinguishesLetterboxMargins()
    {
        var m = new CoordinateMapper(100, 100, 400, 200); // 左右余白 100px

        Assert.False(m.IsInsideImage(10, 100));  // 左余白
        Assert.True(m.IsInsideImage(200, 100));  // 画像中心
        Assert.False(m.IsInsideImage(390, 100)); // 右余白
    }

    [Fact]
    public void RectangleProjection_DisplayDragToPixelBox_MapsCorrectly()
    {
        var m = new CoordinateMapper(100, 100, 400, 200); // offsetX=100, scale=0.5

        // 表示上で (150,50)→(250,150) のドラッグ矩形。
        var a = m.ToPixel(150, 50);
        var b = m.ToPixel(250, 150);
        var box = new BoundingBox(a.X, a.Y, b.X - a.X, b.Y - a.Y).Normalized();

        Assert.Equal(25, box.X, Eps);
        Assert.Equal(25, box.Y, Eps);
        Assert.Equal(50, box.W, Eps);
        Assert.Equal(50, box.H, Eps);
    }

    [Fact]
    public void Constructor_RejectsNonPositiveSizes()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CoordinateMapper(0, 100, 400, 200));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CoordinateMapper(100, 100, 0, 200));
    }
}
