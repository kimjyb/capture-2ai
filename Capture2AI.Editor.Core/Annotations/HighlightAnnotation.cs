using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// ハイライト注釈（設計仕様 §7.2）。乗算合成の半透明矩形（蛍光ペン）。
/// HitTest は矩形内部（塗り扱い）。
/// </summary>
public sealed class HighlightAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Highlight;

    public BoundingBox Box { get; set; }

    /// <summary>ハイライト色（CSS カラー。既定: 黄）。</summary>
    public string HighlightColor { get; set; } = "#FFEB3B";

    /// <summary>ハイライトの不透明度（0.05〜1.0、既定 0.4）。要望1: 透明度調整。</summary>
    public double Alpha { get; set; } = 0.4;

    public override BoundingBox Bounds => Box.Normalized();

    public override bool HitTest(double px, double py) => Box.Contains(px, py);

    public override void Translate(double dx, double dy) => Box = Box.Translated(dx, dy);

    public override void ResizeTo(BoundingBox newBox) => Box = newBox;

    public override Annotation Clone()
    {
        var clone = new HighlightAnnotation { Id = Id, Box = Box, HighlightColor = HighlightColor, Alpha = Alpha };
        CopyBaseTo(clone);
        return clone;
    }
}
