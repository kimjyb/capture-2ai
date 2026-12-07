namespace Capture2AI.Editor.Core.Annotations;

/// <summary>注釈の種別（設計仕様 §2.1 の <c>EditorTool</c> と対応）。決定2-A の全ツール＋拡張。</summary>
public enum AnnotationKind
{
    Rectangle,
    Ellipse,
    Line,
    Arrow,
    Freehand,
    Text,
    Step,
    Highlight,
    Mosaic,
    /// <summary>手書き蛍光ペン（フリーハンドの半透明太線・乗算合成）。</summary>
    FreehandHighlight,
    /// <summary>絵文字スタンプ。</summary>
    Emoji,
}
