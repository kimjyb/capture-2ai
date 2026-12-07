namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// Undo/Redo のコマンド（設計仕様 §5.1）。メメント方式ではなくコマンド方式を採用し、
/// 各操作の差分のみを保持する（背景 byte[] の毎回スナップショットを避ける）。
/// </summary>
public interface IEditorCommand
{
    /// <summary>操作を適用する（Redo もこれ）。</summary>
    void Apply(EditorDocument doc);

    /// <summary>操作を取り消す（Undo）。</summary>
    void Revert(EditorDocument doc);

    /// <summary>UI ヒント／テスト用ラベル。</summary>
    string Label { get; }
}
