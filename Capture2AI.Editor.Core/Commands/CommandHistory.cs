namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// Undo/Redo 履歴スタック（設計仕様 §5.2）。
///
/// 不変条件（pt1 検証対象 §5.2）:
///   - 任意のコマンド列に対し Apply→Revert で文書が元状態へ戻る。
///   - Push で redo がクリアされる。
///   - 履歴上限（既定 100）を超えると最古から破棄する。
/// </summary>
public sealed class CommandHistory
{
    /// <summary>履歴上限（古いものから破棄。設計仕様 §5.2）。</summary>
    public const int DefaultMaxDepth = 100;

    // 末尾が最新になるよう List をスタックとして使う（上限超過時の最古破棄を O(1)/容易にするため）。
    private readonly List<IEditorCommand> _undo = new();
    private readonly Stack<IEditorCommand> _redo = new();
    private readonly int _maxDepth;

    public CommandHistory(int maxDepth = DefaultMaxDepth)
    {
        if (maxDepth < 1)
            throw new ArgumentOutOfRangeException(nameof(maxDepth), "履歴上限は 1 以上である必要があります。");
        _maxDepth = maxDepth;
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    /// <summary>コマンドを適用し履歴へ積む。redo はクリアされる（§5.2）。</summary>
    public void Push(IEditorCommand cmd, EditorDocument doc)
    {
        cmd.Apply(doc);
        _undo.Add(cmd);
        _redo.Clear();
        // 上限超過なら最古（先頭）から破棄する。
        while (_undo.Count > _maxDepth)
            _undo.RemoveAt(0);
    }

    /// <summary>直近のコマンドを取り消す。</summary>
    public void Undo(EditorDocument doc)
    {
        if (_undo.Count == 0)
            return;
        var cmd = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        cmd.Revert(doc);
        _redo.Push(cmd);
    }

    /// <summary>直近に取り消したコマンドをやり直す。</summary>
    public void Redo(EditorDocument doc)
    {
        if (_redo.Count == 0)
            return;
        var cmd = _redo.Pop();
        cmd.Apply(doc);
        _undo.Add(cmd);
    }

    /// <summary>履歴をすべて破棄する（文書のロード時など）。</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
