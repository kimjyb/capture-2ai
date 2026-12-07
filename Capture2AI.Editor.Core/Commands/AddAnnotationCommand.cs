using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 注釈の追加コマンド（設計仕様 §5.1）。
/// Apply で末尾（最前面）へ追加し、Revert で同一 ID の注釈を取り除く。
/// Phase 3a では矩形追加のみがこのコマンドを push する（§14 3a）。
/// </summary>
public sealed class AddAnnotationCommand : IEditorCommand
{
    private readonly Annotation _annotation;

    public AddAnnotationCommand(Annotation annotation) => _annotation = annotation;

    public string Label => $"{_annotation.Kind} を追加";

    public void Apply(EditorDocument doc)
    {
        // 二重適用を防ぐため、既存に同一 ID が無い場合のみ追加する。
        if (doc.Annotations.All(a => a.Id != _annotation.Id))
            doc.Annotations.Add(_annotation);
    }

    public void Revert(EditorDocument doc)
    {
        var existing = doc.FindById(_annotation.Id);
        if (existing is not null)
            doc.Annotations.Remove(existing);
    }
}
