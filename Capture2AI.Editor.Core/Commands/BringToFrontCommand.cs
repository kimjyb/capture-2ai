using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 注釈を最前面（リスト末尾）へ移動するコマンド（設計仕様 §5.1 / 描画順 = リスト順 §1.4）。
/// 元のインデックスを Apply 時に控え、Revert で同じ位置（z 順）へ復元する。
/// </summary>
public sealed class BringToFrontCommand : IEditorCommand
{
    private readonly Guid _id;
    private int _fromIndex = -1;

    public BringToFrontCommand(Annotation annotation) => _id = annotation.Id;

    public string Label => "最前面へ移動";

    public void Apply(EditorDocument doc)
    {
        var existing = doc.FindById(_id);
        if (existing is null)
            return;
        _fromIndex = doc.Annotations.IndexOf(existing);
        if (_fromIndex == doc.Annotations.Count - 1)
            return; // 既に最前面。
        doc.Annotations.RemoveAt(_fromIndex);
        doc.Annotations.Add(existing);
    }

    public void Revert(EditorDocument doc)
    {
        var existing = doc.FindById(_id);
        if (existing is null || _fromIndex < 0)
            return;
        doc.Annotations.Remove(existing);
        if (_fromIndex <= doc.Annotations.Count)
            doc.Annotations.Insert(_fromIndex, existing);
        else
            doc.Annotations.Add(existing);
    }
}
