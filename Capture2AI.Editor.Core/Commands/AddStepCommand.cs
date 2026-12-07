using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 採番ステップの追加コマンド（設計仕様 §6）。
/// Apply で <see cref="EditorDocument.StepCounter"/> から番号を採って末尾へ追加し、
/// Revert で取り除いて StepCounter を戻す。Undo/Redo で番号が一貫する。
/// </summary>
public sealed class AddStepCommand : IEditorCommand
{
    private readonly StepAnnotation _step;
    private int _assignedNumber;
    private int _counterBefore;

    public AddStepCommand(StepAnnotation step) => _step = step;

    public string Label => "ステップを追加";

    public void Apply(EditorDocument doc)
    {
        if (doc.Annotations.Any(a => a.Id == _step.Id))
            return;
        _counterBefore = doc.StepCounter;
        _assignedNumber = doc.StepCounter;
        _step.Number = _assignedNumber;
        doc.Annotations.Add(_step);
        doc.StepCounter = _assignedNumber + 1;
    }

    public void Revert(EditorDocument doc)
    {
        var existing = doc.FindById(_step.Id);
        if (existing is not null)
            doc.Annotations.Remove(existing);
        doc.StepCounter = _counterBefore;
    }
}
