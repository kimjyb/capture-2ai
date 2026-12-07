using Capture2AI.Editor.Core;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Commands;
using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

/// <summary>
/// 追加ツール（手書き蛍光ペン / 絵文字スタンプ）と選択移動（ModifyAnnotationCommand 経由）の単体テスト。
/// </summary>
public class ExtendedToolsTests
{
    // ---- FreehandHighlight ----
    [Fact]
    public void FreehandHighlight_DefaultsWide_AndHitsOnStroke()
    {
        var h = new FreehandHighlightAnnotation();
        Assert.Equal(16, h.StrokeWidth); // 既定で太い
        Assert.Equal("#FFEB3B", h.HighlightColor);

        h.Points.AddRange(new[] { new Point(0, 0), new Point(100, 0) });
        Assert.True(h.HitTest(50, 5));    // 太線の帯内
        Assert.False(h.HitTest(50, 60));  // 遠い
    }

    [Fact]
    public void FreehandHighlight_Translate_And_Clone_Independent()
    {
        var h = new FreehandHighlightAnnotation { HighlightColor = "#76FF03" };
        h.Points.AddRange(new[] { new Point(10, 10), new Point(20, 20) });
        h.Translate(5, 5);
        Assert.Equal(new Point(15, 15), h.Points[0]);

        var clone = (FreehandHighlightAnnotation)h.Clone();
        Assert.Equal("#76FF03", clone.HighlightColor);
        clone.Translate(100, 100);
        Assert.NotEqual(clone.Points[0], h.Points[0]); // 独立
    }

    [Fact]
    public void FreehandHighlight_AlphaAndRainbow_DefaultsAndClonePreserved()
    {
        // 既定: alpha=0.4、rainbow=false
        var def = new FreehandHighlightAnnotation();
        Assert.Equal(0.4, def.Alpha, 3);
        Assert.False(def.Rainbow);

        // 透明度（要望1）と虹色（要望2）を設定 → Clone に保持される
        var h = new FreehandHighlightAnnotation { Alpha = 0.75, Rainbow = true };
        h.Points.AddRange(new[] { new Point(0, 0), new Point(10, 10) });
        var clone = (FreehandHighlightAnnotation)h.Clone();
        Assert.Equal(0.75, clone.Alpha, 3);
        Assert.True(clone.Rainbow);
    }

    [Fact]
    public void Highlight_Alpha_DefaultAndClonePreserved()
    {
        var def = new HighlightAnnotation();
        Assert.Equal(0.4, def.Alpha, 3);

        var h = new HighlightAnnotation { Box = new BoundingBox(0, 0, 50, 20), Alpha = 0.9 };
        var clone = (HighlightAnnotation)h.Clone();
        Assert.Equal(0.9, clone.Alpha, 3);
    }

    // ---- Emoji ----
    [Fact]
    public void Emoji_BoundsCenteredOnPoint()
    {
        var e = new EmojiAnnotation { Emoji = "🎯", Center = new Point(100, 100), SizePx = 40 };
        var b = e.Bounds;
        Assert.Equal(80, b.X);
        Assert.Equal(80, b.Y);
        Assert.Equal(40, b.W);
        Assert.Equal(40, b.H);
        Assert.True(e.HitTest(100, 100));
        Assert.False(e.HitTest(200, 200));
    }

    [Fact]
    public void Emoji_ResizeTo_UpdatesSizeAndCenter()
    {
        var e = new EmojiAnnotation { Center = new Point(0, 0), SizePx = 20 };
        e.ResizeTo(new BoundingBox(0, 0, 60, 60));
        Assert.Equal(60, e.SizePx);
        Assert.Equal(new Point(30, 30), e.Center);
    }

    [Fact]
    public void Emoji_Clone_PreservesGlyph()
    {
        var e = new EmojiAnnotation { Emoji = "🔥", Center = new Point(5, 5), SizePx = 32 };
        var clone = (EmojiAnnotation)e.Clone();
        Assert.Equal("🔥", clone.Emoji);
        Assert.Equal(e.Id, clone.Id);
        Assert.Equal(32, clone.SizePx);
    }

    // ---- 移動（選択ツール）= ModifyAnnotationCommand で位置を差し替え、Undo で戻る ----
    [Fact]
    public void Move_ViaModifyCommand_AppliesAndReverts()
    {
        var doc = new EditorDocument(300, 300);
        var emoji = new EmojiAnnotation { Emoji = "😀", Center = new Point(50, 50), SizePx = 40 };
        doc.Annotations.Add(emoji);

        var before = emoji.Clone();
        emoji.Translate(100, 30); // 選択してドラッグした想定
        var after = emoji.Clone();

        var hist = new CommandHistory();
        hist.Push(new ModifyAnnotationCommand(before, after), doc);

        var moved = (EmojiAnnotation)doc.Annotations[0];
        Assert.Equal(new Point(150, 80), moved.Center);

        hist.Undo(doc);
        var reverted = (EmojiAnnotation)doc.Annotations[0];
        Assert.Equal(new Point(50, 50), reverted.Center);
    }

    [Fact]
    public void Document_HitTest_ReturnsFrontmost_AcrossNewTypes()
    {
        var doc = new EditorDocument(300, 300);
        var hl = new FreehandHighlightAnnotation();
        hl.Points.AddRange(new[] { new Point(0, 50), new Point(300, 50) });
        var emoji = new EmojiAnnotation { Center = new Point(150, 50), SizePx = 40 };
        doc.Annotations.Add(hl);
        doc.Annotations.Add(emoji); // 前面
        Assert.Same(emoji, doc.HitTest(150, 50));
    }

    // ---- ReplaceBackgroundCommand（画像レイヤー確定 / 方式A 焼き込み）----
    [Fact]
    public void ReplaceBackground_SwapsPngAndSize_AndRevertsBack()
    {
        var oldPng = new byte[] { 1, 2, 3 };
        var doc = new EditorDocument(100, 80, oldPng);
        var newPng = new byte[] { 9, 8, 7, 6 };

        var cmd = new ReplaceBackgroundCommand(newPng, 120, 90);
        cmd.Apply(doc);
        Assert.Same(newPng, doc.BackgroundPng);
        Assert.Equal(120, doc.ImageWidth);
        Assert.Equal(90, doc.ImageHeight);

        cmd.Revert(doc);
        Assert.Same(oldPng, doc.BackgroundPng);
        Assert.Equal(100, doc.ImageWidth);
        Assert.Equal(80, doc.ImageHeight);
    }

    [Fact]
    public void ReplaceBackground_KeepsAnnotations_ByDefault()
    {
        var doc = new EditorDocument(100, 100, new byte[] { 0 });
        doc.Annotations.Add(new EmojiAnnotation { Center = new Point(10, 10), SizePx = 20 });

        var cmd = new ReplaceBackgroundCommand(new byte[] { 1 }, 100, 100);
        cmd.Apply(doc);
        Assert.Single(doc.Annotations); // 既定では注釈を保持
    }

    [Fact]
    public void ReplaceBackground_ClearAnnotations_RestoresOnRevert()
    {
        var doc = new EditorDocument(100, 100, new byte[] { 0 });
        doc.Annotations.Add(new EmojiAnnotation { Center = new Point(10, 10), SizePx = 20 });
        doc.StepCounter = 5;

        var cmd = new ReplaceBackgroundCommand(new byte[] { 1 }, 50, 50, clearAnnotations: true);
        cmd.Apply(doc);
        Assert.Empty(doc.Annotations);
        Assert.Equal(1, doc.StepCounter);

        cmd.Revert(doc);
        Assert.Single(doc.Annotations);
        Assert.Equal(5, doc.StepCounter);
    }
}
