using Capture2AI.Editor.Core;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Commands;
using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

/// <summary>
/// 決定2-A 全注釈ツール（楕円/線/矢印/フリーハンド/テキスト/採番/ハイライト/モザイク）と
/// 追加コマンド（Modify/AddStep/ReStep）の単体テスト（設計仕様 §3〜§7）。
/// </summary>
public class AnnotationToolsTests
{
    // ---- Ellipse ----
    [Fact]
    public void Ellipse_Filled_HitsInterior_MissesOutside()
    {
        var e = new EllipseAnnotation { Box = new BoundingBox(0, 0, 100, 50), FillColor = "#fff" };
        Assert.True(e.HitTest(50, 25));    // 中心
        Assert.False(e.HitTest(2, 2));     // 角（楕円外）
        Assert.False(e.HitTest(200, 200)); // 完全に外
    }

    [Fact]
    public void Ellipse_Unfilled_HitsOnContour_MissesCenter()
    {
        var e = new EllipseAnnotation { Box = new BoundingBox(0, 0, 200, 200), StrokeWidth = 3 };
        Assert.True(e.HitTest(200, 100)); // 右端の輪郭上
        Assert.False(e.HitTest(100, 100)); // 中心（塗りなしなので空洞）
    }

    [Fact]
    public void Ellipse_Translate_And_Resize()
    {
        var e = new EllipseAnnotation { Box = new BoundingBox(10, 10, 40, 20) };
        e.Translate(5, -5);
        Assert.Equal(new BoundingBox(15, 5, 40, 20), e.Box);
        e.ResizeTo(new BoundingBox(0, 0, 80, 80));
        Assert.Equal(new BoundingBox(0, 0, 80, 80), e.Box);
    }

    // ---- Line / Arrow ----
    [Fact]
    public void Line_HitTest_NearSegment()
    {
        var l = new LineAnnotation { Start = new Point(0, 0), End = new Point(100, 0), StrokeWidth = 2 };
        Assert.True(l.HitTest(50, 1));    // 線分上ほぼ
        Assert.True(l.HitTest(50, 4));    // 許容帯内
        Assert.False(l.HitTest(50, 40));  // 遠い
    }

    [Fact]
    public void Line_Bounds_And_Translate()
    {
        var l = new LineAnnotation { Start = new Point(10, 20), End = new Point(40, 60) };
        var b = l.Bounds;
        Assert.Equal(10, b.X);
        Assert.Equal(20, b.Y);
        Assert.Equal(30, b.W);
        Assert.Equal(40, b.H);
        l.Translate(5, 5);
        Assert.Equal(new Point(15, 25), l.Start);
        Assert.Equal(new Point(45, 65), l.End);
    }

    [Fact]
    public void Line_ResizeTo_ScalesEndpoints()
    {
        var l = new LineAnnotation { Start = new Point(0, 0), End = new Point(10, 10) };
        l.ResizeTo(new BoundingBox(0, 0, 20, 20));
        Assert.Equal(new Point(0, 0), l.Start);
        Assert.Equal(new Point(20, 20), l.End);
    }

    [Fact]
    public void Arrow_IsLine_WithHeads_AndClonePreserves()
    {
        var a = new ArrowAnnotation { Start = new Point(0, 0), End = new Point(50, 0), Heads = ArrowHeads.Both };
        Assert.Equal(AnnotationKind.Arrow, a.Kind);
        Assert.True(a.HitTest(25, 0));
        var clone = (ArrowAnnotation)a.Clone();
        Assert.Equal(ArrowHeads.Both, clone.Heads);
        Assert.Equal(a.Id, clone.Id);
    }

    // ---- Freehand ----
    [Fact]
    public void Freehand_HitTest_OnPolyline()
    {
        var f = new FreehandAnnotation { StrokeWidth = 2 };
        f.Points.AddRange(new[] { new Point(0, 0), new Point(50, 0), new Point(50, 50) });
        Assert.True(f.HitTest(25, 0));   // 1本目の線分上
        Assert.True(f.HitTest(50, 25));  // 2本目の線分上
        Assert.False(f.HitTest(200, 200));
    }

    [Fact]
    public void Freehand_Bounds_Resize_Clone()
    {
        var f = new FreehandAnnotation();
        f.Points.AddRange(new[] { new Point(10, 10), new Point(30, 50) });
        var b = f.Bounds;
        Assert.Equal(10, b.X);
        Assert.Equal(10, b.Y);
        Assert.Equal(20, b.W);
        Assert.Equal(40, b.H);

        f.ResizeTo(new BoundingBox(0, 0, 40, 80)); // 2倍
        Assert.Equal(new Point(0, 0), f.Points[0]);
        Assert.Equal(new Point(40, 80), f.Points[1]);

        var clone = (FreehandAnnotation)f.Clone();
        clone.Translate(100, 100);
        Assert.NotEqual(clone.Points[0], f.Points[0]); // 独立コピー
    }

    // ---- Text ----
    [Fact]
    public void Text_Bounds_UsesMeasuredWidthWhenSet()
    {
        var t = new TextAnnotation { Origin = new Point(10, 20), Text = "Hello", FontSizePx = 20, MeasuredWidth = 80 };
        var b = t.Bounds;
        Assert.Equal(10, b.X);
        Assert.Equal(20, b.Y);
        Assert.Equal(80, b.W);
        Assert.True(b.H > 0);
        Assert.True(t.HitTest(40, 30));
    }

    [Fact]
    public void Text_Resize_ScalesFontSize()
    {
        var t = new TextAnnotation { Origin = new Point(0, 0), Text = "A", FontSizePx = 20 };
        var h0 = t.Bounds.H;
        t.ResizeTo(new BoundingBox(0, 0, 100, h0 * 2));
        Assert.True(t.FontSizePx > 39 && t.FontSizePx < 41); // ほぼ2倍
    }

    // ---- Step + AddStep/ReStep commands ----
    [Fact]
    public void AddStep_AutoNumbers_And_Undo()
    {
        var doc = new EditorDocument(300, 300);
        var hist = new CommandHistory();

        var s1 = new StepAnnotation { Center = new Point(10, 10) };
        var s2 = new StepAnnotation { Center = new Point(50, 50) };
        hist.Push(new AddStepCommand(s1), doc);
        hist.Push(new AddStepCommand(s2), doc);

        Assert.Equal(1, s1.Number);
        Assert.Equal(2, s2.Number);
        Assert.Equal(3, doc.StepCounter);

        hist.Undo(doc); // s2 を取り消す
        Assert.Single(doc.Annotations);
        Assert.Equal(2, doc.StepCounter); // counter も戻る
    }

    [Fact]
    public void Step_HitTest_WithinCircle()
    {
        var s = new StepAnnotation { Center = new Point(100, 100), Radius = 15 };
        Assert.True(s.HitTest(100, 100));
        Assert.True(s.HitTest(110, 100));
        Assert.False(s.HitTest(100, 200));
    }

    [Fact]
    public void ReStep_RenumbersSequentially_And_Reverts()
    {
        var doc = new EditorDocument(300, 300);
        var s1 = new StepAnnotation { Number = 1, Center = new Point(0, 0) };
        var s2 = new StepAnnotation { Number = 2, Center = new Point(10, 10) };
        var s3 = new StepAnnotation { Number = 3, Center = new Point(20, 20) };
        doc.Annotations.Add(s1);
        doc.Annotations.Add(s3); // 2 を削除した想定で 1,3 の並び
        doc.StepCounter = 4;

        var cmd = new ReStepCommand();
        cmd.Apply(doc);
        Assert.Equal(1, s1.Number);
        Assert.Equal(2, s3.Number); // 詰められた
        Assert.Equal(3, doc.StepCounter);

        cmd.Revert(doc);
        Assert.Equal(1, s1.Number);
        Assert.Equal(3, s3.Number); // 元に戻る
        Assert.Equal(4, doc.StepCounter);
    }

    // ---- Highlight / Mosaic ----
    [Fact]
    public void Highlight_HitTest_Interior()
    {
        var h = new HighlightAnnotation { Box = new BoundingBox(0, 0, 100, 30) };
        Assert.True(h.HitTest(50, 15));
        Assert.False(h.HitTest(200, 15));
        Assert.Equal("#FFEB3B", h.HighlightColor);
    }

    [Fact]
    public void Mosaic_DefaultsAndClone()
    {
        var m = new MosaicAnnotation { Box = new BoundingBox(0, 0, 40, 40) };
        Assert.Equal(8, m.PixelSize);
        Assert.True(m.HitTest(20, 20));
        var clone = (MosaicAnnotation)m.Clone();
        Assert.Equal(8, clone.PixelSize);
        Assert.Equal(m.Id, clone.Id);
    }

    // ---- ModifyAnnotationCommand (move/resize/property as snapshot swap) ----
    [Fact]
    public void Modify_AppliesAfter_RevertsBefore()
    {
        var doc = new EditorDocument(300, 300);
        var rect = new RectangleAnnotation { Box = new BoundingBox(0, 0, 10, 10), StrokeColor = "#000" };
        doc.Annotations.Add(rect);

        var before = rect.Clone();
        rect.Translate(50, 50);
        rect.StrokeColor = "#f00";
        var after = rect.Clone();

        var hist = new CommandHistory();
        var cmd = new ModifyAnnotationCommand(before, after);
        // Apply は after を反映（doc 内の rect を after の複製で置換）。
        hist.Push(cmd, doc);
        var applied = (RectangleAnnotation)doc.Annotations[0];
        Assert.Equal(new BoundingBox(50, 50, 10, 10), applied.Box);
        Assert.Equal("#f00", applied.StrokeColor);

        hist.Undo(doc);
        var reverted = (RectangleAnnotation)doc.Annotations[0];
        Assert.Equal(new BoundingBox(0, 0, 10, 10), reverted.Box);
        Assert.Equal("#000", reverted.StrokeColor);
    }

    [Fact]
    public void Modify_RejectsMismatchedIds()
    {
        var a = new RectangleAnnotation { Box = new BoundingBox(0, 0, 1, 1) };
        var b = new RectangleAnnotation { Box = new BoundingBox(0, 0, 1, 1) }; // 別 ID
        Assert.Throws<ArgumentException>(() => new ModifyAnnotationCommand(a, b));
    }

    [Fact]
    public void Document_HitTest_AcrossMixedTypes_ReturnsFrontmost()
    {
        var doc = new EditorDocument(300, 300);
        var rect = new RectangleAnnotation { Box = new BoundingBox(0, 0, 100, 100), FillColor = "#fff" };
        var step = new StepAnnotation { Center = new Point(50, 50), Radius = 15 };
        doc.Annotations.Add(rect);
        doc.Annotations.Add(step); // 前面
        Assert.Same(step, doc.HitTest(50, 50));
    }
}
