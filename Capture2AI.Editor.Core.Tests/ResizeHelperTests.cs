using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

public class ResizeHelperTests
{
    [Fact]
    public void HitCornerHandle_DetectsAllFourCornersAndMissesCenter()
    {
        var box = new BoundingBox(100, 100, 120, 80);

        Assert.Equal(0, ResizeHelper.HitCornerHandle(box, 100, 100, 1.0)); // TL
        Assert.Equal(1, ResizeHelper.HitCornerHandle(box, 220, 100, 1.0)); // TR
        Assert.Equal(2, ResizeHelper.HitCornerHandle(box, 100, 180, 1.0)); // BL
        Assert.Equal(3, ResizeHelper.HitCornerHandle(box, 220, 180, 1.0)); // BR
        Assert.Equal(-1, ResizeHelper.HitCornerHandle(box, 160, 140, 1.0)); // Center
    }

    [Fact]
    public void HitCornerHandle_HorizontalAndVerticalLinesRemainGrabbable()
    {
        var horizontal = new BoundingBox(100, 200, 200, 0);
        Assert.Equal(0, ResizeHelper.HitCornerHandle(horizontal, 105, 205, 1.0));
        Assert.Equal(1, ResizeHelper.HitCornerHandle(horizontal, 295, 195, 1.0));
        Assert.Equal(-1, ResizeHelper.HitCornerHandle(horizontal, 200, 200, 1.0));

        var vertical = new BoundingBox(150, 50, 0, 180);
        Assert.Equal(0, ResizeHelper.HitCornerHandle(vertical, 155, 55, 1.0));
        Assert.Equal(2, ResizeHelper.HitCornerHandle(vertical, 145, 225, 1.0));
    }

    [Fact]
    public void ResizeFromSnapshot_AllAnnotationKindsCanBeResizedByCornerDrag()
    {
        Annotation[] all =
        [
            new RectangleAnnotation { Box = new BoundingBox(50, 50, 100, 60) },
            new EllipseAnnotation { Box = new BoundingBox(50, 50, 100, 60) },
            new HighlightAnnotation { Box = new BoundingBox(50, 50, 100, 60) },
            new MosaicAnnotation { Box = new BoundingBox(50, 50, 100, 60) },
            new LineAnnotation { Start = new Point(50, 50), End = new Point(150, 110) },
            new ArrowAnnotation { Start = new Point(50, 50), End = new Point(150, 110) },
            new FreehandAnnotation { Points = [new Point(50, 50), new Point(100, 80), new Point(150, 110)] },
            new FreehandHighlightAnnotation { Points = [new Point(50, 50), new Point(100, 80), new Point(150, 110)] },
            new TextAnnotation { Origin = new Point(50, 50), Text = "Hello", FontSizePx = 24, MeasuredWidth = 100 },
            new StepAnnotation { Center = new Point(100, 100), Radius = 20, Number = 1 },
            new EmojiAnnotation { Center = new Point(100, 100), SizePx = 40, Emoji = "🔥" },
        ];

        foreach (var ann in all)
        {
            var start = ann.Bounds;
            // 右下ハンドル(3)を外側へドラッグして拡大
            var resized = ResizeHelper.ResizeFromSnapshot(ann, start, handle: 3, start.X + start.W * 2, start.Y + start.H * 2);

            Assert.Equal(ann.Id, resized.Id);
            Assert.True(resized.Bounds.W > start.W, $"{ann.Kind} width should grow");
            Assert.True(resized.Bounds.H > start.H, $"{ann.Kind} height should grow");
        }
    }

    [Fact]
    public void ResizeFromSnapshot_DraggingThroughZeroDoesNotCollapseLineOrFreehand()
    {
        var line = new ArrowAnnotation { Start = new Point(100, 100), End = new Point(200, 180) };
        var start = line.Bounds;

        // 途中フレームでアンカーと同じ座標(幅0・高さ0)を通過しても、元スナップショットから再計算するため壊れない
        _ = ResizeHelper.ResizeFromSnapshot(line, start, handle: 3, 100, 100);
        var recovered = (ArrowAnnotation)ResizeHelper.ResizeFromSnapshot(line, start, handle: 3, 300, 260);

        Assert.Equal(new Point(100, 100), recovered.Start);
        Assert.Equal(new Point(300, 260), recovered.End);

        var freehand = new FreehandAnnotation { Points = [new Point(10, 10), new Point(60, 40), new Point(110, 90)] };
        var fhStart = freehand.Bounds;
        _ = ResizeHelper.ResizeFromSnapshot(freehand, fhStart, handle: 3, 10, 10);
        var fhRecovered = (FreehandAnnotation)ResizeHelper.ResizeFromSnapshot(freehand, fhStart, handle: 3, 210, 170);

        Assert.Equal(new Point(10, 10), fhRecovered.Points[0]);
        Assert.Equal(new Point(110, 70), fhRecovered.Points[1]);
        Assert.Equal(new Point(210, 170), fhRecovered.Points[2]);
    }

    [Fact]
    public void ResizeFromSnapshot_StepAndEmojiKeepOppositeCornerPinned()
    {
        var emoji = new EmojiAnnotation { Center = new Point(100, 100), SizePx = 40 };
        var start = emoji.Bounds; // (80, 80, 40, 40)

        // 左上ハンドル(0)を左上へドラッグ → 右下(120, 120)が固定される
        var resized = (EmojiAnnotation)ResizeHelper.ResizeFromSnapshot(emoji, start, handle: 0, 40, 60);
        var b = resized.Bounds;
        Assert.Equal(80, resized.SizePx, 3);
        Assert.Equal(120, b.X + b.W, 3);
        Assert.Equal(120, b.Y + b.H, 3);

        var step = new StepAnnotation { Center = new Point(100, 100), Radius = 20 };
        var sResized = (StepAnnotation)ResizeHelper.ResizeFromSnapshot(step, step.Bounds, handle: 3, 180, 150);
        var sb = sResized.Bounds;
        Assert.Equal(80, sb.X, 3);
        Assert.Equal(80, sb.Y, 3);
        Assert.Equal(50, sResized.Radius, 3);
    }

    [Fact]
    public void ResizeFromSnapshot_TextClampsMinFontSizeAndAlignsAnchor()
    {
        var text = new TextAnnotation { Origin = new Point(100, 100), Text = "Hello", FontSizePx = 24, MeasuredWidth = 100 };
        var start = text.Bounds;

        // 極端に小さくドラッグしても最小フォントサイズ 8px を維持
        var tiny = (TextAnnotation)ResizeHelper.ResizeFromSnapshot(text, start, handle: 3, 101, 101);
        Assert.True(tiny.FontSizePx >= 8.0);

        // 左上ドラッグ後、実測幅反映＋アンカー補正で右下角が一致
        var bigger = (TextAnnotation)ResizeHelper.ResizeFromSnapshot(text, start, handle: 0, 0, 60);
        bigger.MeasuredWidth = 200;
        ResizeHelper.AlignTextOriginToAnchor(bigger, start, handle: 0, 0, 60);
        Assert.Equal(start.X + start.W, bigger.Bounds.X + bigger.Bounds.W, 3);
        Assert.Equal(start.Y + start.H, bigger.Bounds.Y + bigger.Bounds.H, 3);
    }
}
