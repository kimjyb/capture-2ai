using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// モザイク（ピクセル化）注釈（設計仕様 §7.1）。矩形領域を <see cref="PixelSize"/> 単位でブロック化。
/// HitTest は矩形内部。実際のピクセル化描画は editor.js が base 確定ピクセルに対して行う。
/// </summary>
public sealed class MosaicAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Mosaic;

    public BoundingBox Box { get; set; }

    /// <summary>ブロックサイズ（px、既定 8、最小 2）。</summary>
    public int PixelSize { get; set; } = 8;

    public override BoundingBox Bounds => Box.Normalized();

    public override bool HitTest(double px, double py) => Box.Contains(px, py);

    public override void Translate(double dx, double dy) => Box = Box.Translated(dx, dy);

    public override void ResizeTo(BoundingBox newBox) => Box = newBox;

    public override Annotation Clone()
    {
        var clone = new MosaicAnnotation { Id = Id, Box = Box, PixelSize = PixelSize };
        CopyBaseTo(clone);
        return clone;
    }
}
