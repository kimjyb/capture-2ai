using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 注釈の状態を「変更前スナップショット↔変更後スナップショット」で差し替えるコマンド（設計仕様 §5.1）。
/// 移動・リサイズ・プロパティ変更・テキスト編集を1つの汎用コマンドで扱う。
/// 同一 ID の注釈を、Apply で after、Revert で before の複製に置き換える。
/// </summary>
public sealed class ModifyAnnotationCommand : IEditorCommand
{
    private readonly Guid _id;
    private readonly Annotation _before;
    private readonly Annotation _after;

    /// <param name="before">変更前の状態（呼び出し側が Clone して渡す）。</param>
    /// <param name="after">変更後の状態（呼び出し側が Clone して渡す）。</param>
    public ModifyAnnotationCommand(Annotation before, Annotation after, string? label = null)
    {
        if (before.Id != after.Id)
            throw new ArgumentException("before と after は同一 ID の注釈である必要があります。");
        _id = before.Id;
        _before = before.Clone();
        _after = after.Clone();
        Label = label ?? $"{after.Kind} を変更";
    }

    public string Label { get; }

    public void Apply(EditorDocument doc) => Replace(doc, _after.Clone());

    public void Revert(EditorDocument doc) => Replace(doc, _before.Clone());

    private void Replace(EditorDocument doc, Annotation replacement)
    {
        var existing = doc.FindById(_id);
        if (existing is null)
            return;
        var index = doc.Annotations.IndexOf(existing);
        doc.Annotations[index] = replacement;
    }
}
