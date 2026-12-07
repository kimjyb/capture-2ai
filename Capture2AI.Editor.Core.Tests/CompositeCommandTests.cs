using Capture2AI.Editor.Core;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Commands;
using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

public class CompositeCommandTests
{
    [Fact]
    public void CompositeCommand_applies_and_reverts_multi_move_atomically()
    {
        var doc = new EditorDocument();
        var history = new CommandHistory();

        var r1 = new RectangleAnnotation { Box = new BoundingBox(10, 20, 40, 30) };
        var r2 = new RectangleAnnotation { Box = new BoundingBox(100, 120, 50, 60) };
        doc.Annotations.Add(r1);
        doc.Annotations.Add(r2);

        var b1 = r1.Clone();
        var b2 = r2.Clone();
        r1.Translate(15, -5);
        r2.Translate(15, -5);

        var batch = new CompositeCommand(
            [
                new ModifyAnnotationCommand(b1, r1.Clone()),
                new ModifyAnnotationCommand(b2, r2.Clone()),
            ],
            "複数移動");
        history.Push(batch, doc);

        Assert.Equal(25, doc.FindById(r1.Id)!.Bounds.X);
        Assert.Equal(15, doc.FindById(r1.Id)!.Bounds.Y);
        Assert.Equal(115, doc.FindById(r2.Id)!.Bounds.X);
        Assert.Equal(115, doc.FindById(r2.Id)!.Bounds.Y);
        Assert.Equal(1, history.UndoCount);

        history.Undo(doc);
        Assert.Equal(10, doc.FindById(r1.Id)!.Bounds.X);
        Assert.Equal(20, doc.FindById(r1.Id)!.Bounds.Y);
        Assert.Equal(100, doc.FindById(r2.Id)!.Bounds.X);
        Assert.Equal(120, doc.FindById(r2.Id)!.Bounds.Y);

        history.Redo(doc);
        Assert.Equal(25, doc.FindById(r1.Id)!.Bounds.X);
        Assert.Equal(115, doc.FindById(r2.Id)!.Bounds.X);
    }

    [Fact]
    public void CompositeCommand_reverts_multi_delete_and_bring_to_front_in_exact_order()
    {
        var doc = new EditorDocument();
        var history = new CommandHistory();

        var a = new RectangleAnnotation { Box = new BoundingBox(0, 0, 20, 20) };
        var b = new RectangleAnnotation { Box = new BoundingBox(30, 0, 20, 20) };
        var c = new RectangleAnnotation { Box = new BoundingBox(60, 0, 20, 20) };
        doc.Annotations.AddRange([a, b, c]);

        // a と b を最前面へ移動 → 順序が [c, a, b] になり、Undo で [a, b, c] に戻る
        history.Push(
            new CompositeCommand([new BringToFrontCommand(a), new BringToFrontCommand(b)], "複数を最前面へ移動"),
            doc);
        Assert.Equal([c.Id, a.Id, b.Id], doc.Annotations.Select(x => x.Id).ToArray());

        history.Undo(doc);
        Assert.Equal([a.Id, b.Id, c.Id], doc.Annotations.Select(x => x.Id).ToArray());

        // a と c を一括削除 → [b] のみ残り、Undo で元の位置 [a, b, c] に戻る
        history.Push(
            new CompositeCommand([new RemoveAnnotationCommand(a), new RemoveAnnotationCommand(c)], "複数削除"),
            doc);
        Assert.Equal([b.Id], doc.Annotations.Select(x => x.Id).ToArray());

        history.Undo(doc);
        Assert.Equal([a.Id, b.Id, c.Id], doc.Annotations.Select(x => x.Id).ToArray());
    }
}
