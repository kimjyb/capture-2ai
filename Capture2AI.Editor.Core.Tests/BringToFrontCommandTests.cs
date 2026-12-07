using Capture2AI.Editor.Core;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Commands;
using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

/// <summary>
/// BringToFrontCommand の単体テスト。
/// 最前面（リスト末尾）への移動、Revert での元 z 順復元、CommandHistory 経由の Undo/Redo を検証する。
/// </summary>
public class BringToFrontCommandTests
{
    private static RectangleAnnotation Rect(double x, double y, double w, double h) =>
        new() { Box = new BoundingBox(x, y, w, h) };

    private static EditorDocument DocWith(params Annotation[] annotations)
    {
        var doc = new EditorDocument(200, 200);
        doc.Annotations.AddRange(annotations);
        return doc;
    }

    [Fact]
    public void Apply_MovesAnnotationToEnd()
    {
        var a = Rect(0, 0, 10, 10);
        var b = Rect(10, 10, 10, 10);
        var c = Rect(20, 20, 10, 10);
        var doc = DocWith(a, b, c);

        new BringToFrontCommand(a).Apply(doc);

        Assert.Equal(new[] { b.Id, c.Id, a.Id }, doc.Annotations.Select(x => x.Id));
    }

    [Fact]
    public void Apply_WhenAlreadyFrontmost_KeepsOrder()
    {
        var a = Rect(0, 0, 10, 10);
        var b = Rect(10, 10, 10, 10);
        var doc = DocWith(a, b);

        new BringToFrontCommand(b).Apply(doc);

        Assert.Equal(new[] { a.Id, b.Id }, doc.Annotations.Select(x => x.Id));
    }

    [Fact]
    public void Revert_RestoresOriginalIndex()
    {
        var a = Rect(0, 0, 10, 10);
        var b = Rect(10, 10, 10, 10);
        var c = Rect(20, 20, 10, 10);
        var doc = DocWith(a, b, c);
        var cmd = new BringToFrontCommand(b);

        cmd.Apply(doc);
        cmd.Revert(doc);

        Assert.Equal(new[] { a.Id, b.Id, c.Id }, doc.Annotations.Select(x => x.Id));
    }

    [Fact]
    public void Apply_WhenAnnotationMissing_DoesNothing()
    {
        var a = Rect(0, 0, 10, 10);
        var doc = DocWith(a);
        var orphan = Rect(50, 50, 10, 10); // doc に存在しない注釈

        var cmd = new BringToFrontCommand(orphan);
        cmd.Apply(doc);
        cmd.Revert(doc);

        Assert.Equal(new[] { a.Id }, doc.Annotations.Select(x => x.Id));
    }

    [Fact]
    public void UndoRedo_ThroughHistory_RestoresAndReappliesOrder()
    {
        var a = Rect(0, 0, 10, 10);
        var b = Rect(10, 10, 10, 10);
        var c = Rect(20, 20, 10, 10);
        var doc = DocWith(a, b, c);
        var history = new CommandHistory();

        history.Push(new BringToFrontCommand(a), doc);
        Assert.Equal(new[] { b.Id, c.Id, a.Id }, doc.Annotations.Select(x => x.Id));

        history.Undo(doc);
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, doc.Annotations.Select(x => x.Id));

        history.Redo(doc);
        Assert.Equal(new[] { b.Id, c.Id, a.Id }, doc.Annotations.Select(x => x.Id));
    }
}
