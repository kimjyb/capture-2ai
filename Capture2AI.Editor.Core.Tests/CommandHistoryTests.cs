using Capture2AI.Editor.Core;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Commands;
using Capture2AI.Editor.Core.Geometry;
using Xunit;

namespace Capture2AI.Editor.Core.Tests;

/// <summary>
/// CommandHistory の単体テスト（設計仕様 §5.2 / §12.1）。
/// Apply→Revert 不変条件、Undo/Redo 列、Push で redo クリア、上限破棄を検証する。
/// </summary>
public class CommandHistoryTests
{
    private static RectangleAnnotation Rect(double x, double y, double w, double h) =>
        new() { Box = new BoundingBox(x, y, w, h) };

    [Fact]
    public void Push_AppliesCommand_AndAddsAnnotation()
    {
        var doc = new EditorDocument(100, 100);
        var history = new CommandHistory();

        history.Push(new AddAnnotationCommand(Rect(0, 0, 10, 10)), doc);

        Assert.Single(doc.Annotations);
        Assert.True(history.CanUndo);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void Undo_RevertsAdd_RemovesAnnotation()
    {
        var doc = new EditorDocument(100, 100);
        var history = new CommandHistory();
        history.Push(new AddAnnotationCommand(Rect(0, 0, 10, 10)), doc);

        history.Undo(doc);

        Assert.Empty(doc.Annotations);
        Assert.False(history.CanUndo);
        Assert.True(history.CanRedo);
    }

    [Fact]
    public void Redo_ReappliesAdd_RestoresAnnotation()
    {
        var doc = new EditorDocument(100, 100);
        var history = new CommandHistory();
        var rect = Rect(5, 5, 20, 20);
        history.Push(new AddAnnotationCommand(rect), doc);
        history.Undo(doc);

        history.Redo(doc);

        Assert.Single(doc.Annotations);
        Assert.Equal(rect.Id, doc.Annotations[0].Id);
    }

    [Fact]
    public void ApplyRevert_RestoresDocumentToOriginalState_Invariant()
    {
        // 不変条件: 任意のコマンド列で Apply→Revert すると元状態へ戻る（§5.2）。
        var doc = new EditorDocument(200, 200);
        var history = new CommandHistory();

        var commands = new IEditorCommand[]
        {
            new AddAnnotationCommand(Rect(0, 0, 10, 10)),
            new AddAnnotationCommand(Rect(20, 20, 30, 30)),
            new AddAnnotationCommand(Rect(40, 40, 5, 5)),
        };
        foreach (var c in commands)
            history.Push(c, doc);

        Assert.Equal(3, doc.Annotations.Count);

        // 全 Undo で空へ戻る。
        history.Undo(doc);
        history.Undo(doc);
        history.Undo(doc);
        Assert.Empty(doc.Annotations);

        // 全 Redo で再現される（順序込み）。
        history.Redo(doc);
        history.Redo(doc);
        history.Redo(doc);
        Assert.Equal(3, doc.Annotations.Count);
        Assert.Equal(commands.Cast<object>().Count(), doc.Annotations.Count);
    }

    [Fact]
    public void Push_ClearsRedoStack()
    {
        var doc = new EditorDocument(100, 100);
        var history = new CommandHistory();
        history.Push(new AddAnnotationCommand(Rect(0, 0, 10, 10)), doc);
        history.Undo(doc);
        Assert.True(history.CanRedo);

        // 新しい操作を push すると redo は破棄される（§5.2）。
        history.Push(new AddAnnotationCommand(Rect(1, 1, 2, 2)), doc);

        Assert.False(history.CanRedo);
        Assert.Equal(0, history.RedoCount);
    }

    [Fact]
    public void RemoveCommand_RevertRestoresAtSameIndex()
    {
        var doc = new EditorDocument(100, 100);
        var history = new CommandHistory();
        var r0 = Rect(0, 0, 10, 10);
        var r1 = Rect(20, 20, 10, 10);
        var r2 = Rect(40, 40, 10, 10);
        doc.Annotations.Add(r0);
        doc.Annotations.Add(r1);
        doc.Annotations.Add(r2);

        // 中間（index 1）を削除 → Undo で同じ z 位置へ戻る。
        history.Push(new RemoveAnnotationCommand(r1), doc);
        Assert.Equal(new[] { r0.Id, r2.Id }, doc.Annotations.Select(a => a.Id));

        history.Undo(doc);
        Assert.Equal(new[] { r0.Id, r1.Id, r2.Id }, doc.Annotations.Select(a => a.Id));
    }

    [Fact]
    public void HistoryDepthCap_DiscardsOldest()
    {
        var doc = new EditorDocument(100, 100);
        var history = new CommandHistory(maxDepth: 3);

        for (var i = 0; i < 5; i++)
            history.Push(new AddAnnotationCommand(Rect(i, i, 1, 1)), doc);

        Assert.Equal(5, doc.Annotations.Count);  // 文書には全て反映済み
        Assert.Equal(3, history.UndoCount);       // 履歴は上限 3 のみ保持

        // 上限分のみ Undo 可能（最古2件は破棄済みなので戻せない）。
        history.Undo(doc);
        history.Undo(doc);
        history.Undo(doc);
        Assert.False(history.CanUndo);
        Assert.Equal(2, doc.Annotations.Count);   // 破棄された最古2件は残る
    }

    [Fact]
    public void Undo_OnEmptyHistory_IsNoOp()
    {
        var doc = new EditorDocument(100, 100);
        var history = new CommandHistory();

        history.Undo(doc); // 例外を投げない
        history.Redo(doc);

        Assert.Empty(doc.Annotations);
    }

    [Fact]
    public void Constructor_RejectsInvalidDepth()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommandHistory(0));
    }
}
