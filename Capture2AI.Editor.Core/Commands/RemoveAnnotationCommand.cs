using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 注釈の削除コマンド（設計仕様 §5.1 / §2.4）。
/// 元のインデックスを保持し、Revert で同じ位置（z 順）へ復元する。
/// </summary>
public sealed class RemoveAnnotationCommand : IEditorCommand
{
    private readonly Annotation _annotation;
    private int _index = -1;

    public RemoveAnnotationCommand(Annotation annotation) => _annotation = annotation;

    public string Label => $"{_annotation.Kind} を削除";

    public void Apply(EditorDocument doc)
    {
        var existing = doc.FindById(_annotation.Id);
        if (existing is null)
            return;
        _index = doc.Annotations.IndexOf(existing);
        doc.Annotations.RemoveAt(_index);
    }

    public void Revert(EditorDocument doc)
    {
        if (doc.FindById(_annotation.Id) is not null)
            return;
        if (_index >= 0 && _index <= doc.Annotations.Count)
            doc.Annotations.Insert(_index, _annotation);
        else
            doc.Annotations.Add(_annotation);
    }
}
