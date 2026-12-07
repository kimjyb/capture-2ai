using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 採番ステップの再採番コマンド（設計仕様 §6）。
/// ステップ削除後などに、残った <see cref="StepAnnotation"/> を配置順で 1..N に振り直す。
/// Revert で元の番号と StepCounter を復元する。
/// 通常は <see cref="RemoveAnnotationCommand"/> と組で履歴へ積む（呼び出し側でまとめる）。
/// </summary>
public sealed class ReStepCommand : IEditorCommand
{
    private readonly Dictionary<Guid, int> _beforeNumbers = new();
    private int _beforeCounter;
    private bool _captured;

    public string Label => "ステップ番号を振り直す";

    public void Apply(EditorDocument doc)
    {
        // 初回 Apply 時に変更前状態を記録（Revert 用）。
        if (!_captured)
        {
            foreach (var ann in doc.Annotations)
                if (ann is StepAnnotation s)
                    _beforeNumbers[s.Id] = s.Number;
            _beforeCounter = doc.StepCounter;
            _captured = true;
        }

        // 配置順（リスト順）で 1..N に振り直す。
        var n = 1;
        foreach (var ann in doc.Annotations)
            if (ann is StepAnnotation s)
                s.Number = n++;
        doc.StepCounter = n;
    }

    public void Revert(EditorDocument doc)
    {
        foreach (var ann in doc.Annotations)
            if (ann is StepAnnotation s && _beforeNumbers.TryGetValue(s.Id, out var num))
                s.Number = num;
        doc.StepCounter = _beforeCounter;
    }
}
