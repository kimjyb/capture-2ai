namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 複数の編集コマンドを 1 回の Undo/Redo 単位としてまとめて適用・取り消しする複合コマンド。
/// 複数選択した注釈の一括移動・一括削除・一括回転・最前面移動などに使用する。
/// </summary>
public sealed class CompositeCommand : IEditorCommand
{
    private readonly IReadOnlyList<IEditorCommand> _commands;

    public CompositeCommand(IReadOnlyList<IEditorCommand> commands, string label)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count == 0)
            throw new ArgumentException("コマンドは 1 件以上指定してください。", nameof(commands));
        _commands = commands.ToArray();
        Label = string.IsNullOrWhiteSpace(label) ? "一括操作" : label;
    }

    public string Label { get; }

    public void Apply(EditorDocument doc)
    {
        for (var i = 0; i < _commands.Count; i++)
            _commands[i].Apply(doc);
    }

    public void Revert(EditorDocument doc)
    {
        for (var i = _commands.Count - 1; i >= 0; i--)
            _commands[i].Revert(doc);
    }
}
