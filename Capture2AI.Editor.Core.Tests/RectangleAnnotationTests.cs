using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

/// <summary>
/// RectangleAnnotation / BoundingBox の単体テスト（設計仕様 §12.1 注釈モデルの境界値）。
/// HitTest / Translate / ResizeTo / Bounds と矩形正規化を検証する。
/// </summary>
public class RectangleAnnotationTests
{
    [Fact]
    public void Bounds_NormalizesNegativeDimensions()
    {
        // 右下→左上方向のドラッグ（W/H 負）でも Bounds は正規化される。
        var r = new RectangleAnnotation { Box = new BoundingBox(50, 50, -30, -20) };

        var b = r.Bounds;
        Assert.Equal(20, b.X);
        Assert.Equal(30, b.Y);
        Assert.Equal(30, b.W);
        Assert.Equal(20, b.H);
    }

    [Fact]
    public void HitTest_BorderProximity_Hits()
    {
        var r = new RectangleAnnotation { Box = new BoundingBox(10, 10, 100, 100), StrokeWidth = 3 };

        Assert.True(r.HitTest(10, 50));   // 左枠線上
        Assert.True(r.HitTest(110, 50));  // 右枠線上
        Assert.True(r.HitTest(11, 11));   // 角付近
    }

    [Fact]
    public void HitTest_UnfilledInterior_Misses()
    {
        var r = new RectangleAnnotation { Box = new BoundingBox(10, 10, 100, 100), StrokeWidth = 3 };

        // 塗り無し → 内部中央はヒットしない（枠線から十分離れている）。
        Assert.False(r.HitTest(60, 60));
    }

    [Fact]
    public void HitTest_FilledInterior_Hits()
    {
        var r = new RectangleAnnotation
        {
            Box = new BoundingBox(10, 10, 100, 100),
            FillColor = "#80FF0000",
        };

        Assert.True(r.HitTest(60, 60)); // 塗りあり → 内部ヒット
    }

    [Fact]
    public void HitTest_FarOutside_Misses()
    {
        var r = new RectangleAnnotation { Box = new BoundingBox(10, 10, 100, 100) };

        Assert.False(r.HitTest(500, 500));
        Assert.False(r.HitTest(-50, -50));
    }

    [Fact]
    public void Translate_ShiftsBoxByDelta()
    {
        var r = new RectangleAnnotation { Box = new BoundingBox(10, 20, 30, 40) };

        r.Translate(5, -10);

        Assert.Equal(15, r.Box.X);
        Assert.Equal(10, r.Box.Y);
        Assert.Equal(30, r.Box.W);
        Assert.Equal(40, r.Box.H);
    }

    [Fact]
    public void ResizeTo_ReplacesBox()
    {
        var r = new RectangleAnnotation { Box = new BoundingBox(0, 0, 10, 10) };

        r.ResizeTo(new BoundingBox(5, 5, 50, 60));

        Assert.Equal(new BoundingBox(5, 5, 50, 60), r.Box);
    }

    [Fact]
    public void Clone_ProducesIndependentCopy_PreservingState()
    {
        var r = new RectangleAnnotation
        {
            Box = new BoundingBox(1, 2, 3, 4),
            StrokeColor = "#123456",
            StrokeWidth = 7,
            FillColor = "#abcdef",
        };

        var clone = (RectangleAnnotation)r.Clone();

        Assert.Equal(r.Id, clone.Id);
        Assert.Equal(r.Box, clone.Box);
        Assert.Equal(r.StrokeColor, clone.StrokeColor);
        Assert.Equal(r.StrokeWidth, clone.StrokeWidth);
        Assert.Equal(r.FillColor, clone.FillColor);

        // 複製は独立（一方の変更が他方に波及しない）。
        clone.Translate(100, 100);
        Assert.NotEqual(r.Box, clone.Box);
    }

    [Fact]
    public void BoundingBox_Intersect_ComputesOverlap()
    {
        var a = new BoundingBox(0, 0, 100, 100);
        var b = new BoundingBox(50, 50, 100, 100);

        var i = a.Intersect(b);

        Assert.Equal(50, i.X);
        Assert.Equal(50, i.Y);
        Assert.Equal(50, i.W);
        Assert.Equal(50, i.H);
    }

    [Fact]
    public void BoundingBox_Intersect_NoOverlap_ReturnsEmpty()
    {
        var a = new BoundingBox(0, 0, 10, 10);
        var b = new BoundingBox(100, 100, 10, 10);

        var i = a.Intersect(b);

        Assert.Equal(0, i.W);
        Assert.Equal(0, i.H);
    }

    [Fact]
    public void Document_HitTest_ReturnsFrontmostAnnotation()
    {
        var doc = new EditorDocument(200, 200);
        var back = new RectangleAnnotation { Box = new BoundingBox(0, 0, 100, 100), FillColor = "#fff" };
        var front = new RectangleAnnotation { Box = new BoundingBox(20, 20, 50, 50), FillColor = "#000" };
        doc.Annotations.Add(back);
        doc.Annotations.Add(front);

        // 両者が重なる点では前面（後から追加した front）が返る（§2.2）。
        var hit = doc.HitTest(40, 40);
        Assert.Same(front, hit);
    }
}
