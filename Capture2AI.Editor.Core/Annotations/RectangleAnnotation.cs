using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// 矩形注釈（設計仕様 §3）。drag で対角を決める。
/// HitTest = 枠線近傍 もしくは（塗りありなら）塗り内部。座標は画像画素。
/// </summary>
public sealed class RectangleAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Rectangle;

    /// <summary>矩形（画素座標。W/H は負値も許容。判定時に正規化）。</summary>
    public BoundingBox Box { get; set; }

    /// <summary>塗り色（CSS カラー文字列）。null は透明（既定 §3）。</summary>
    public string? FillColor { get; set; }

    public override BoundingBox Bounds => Box.Normalized();

    public override bool HitTest(double px, double py)
    {
        var n = Box.Normalized();
        // 塗りありなら内部ヒット。
        if (FillColor is not null && n.Contains(px, py))
            return true;

        // 枠線近傍ヒット: 線幅＋許容（最低 4px）の帯で判定する。
        var tol = Math.Max(StrokeWidth, 1) + 4.0;
        var outer = new BoundingBox(n.X - tol, n.Y - tol, n.W + tol * 2, n.H + tol * 2);
        var inner = new BoundingBox(n.X + tol, n.Y + tol, n.W - tol * 2, n.H - tol * 2);
        // 外側帯の中で、内側矩形の外（=枠の帯）にあるか。
        if (!outer.Contains(px, py))
            return false;
        if (inner.W <= 0 || inner.H <= 0)
            return true; // 細い矩形は帯全体がヒット領域。
        return !inner.Contains(px, py);
    }

    public override void Translate(double dx, double dy) => Box = Box.Translated(dx, dy);

    public override void ResizeTo(BoundingBox newBox) => Box = newBox;

    public override Annotation Clone()
    {
        var clone = new RectangleAnnotation
        {
            Id = Id,
            Box = Box,
            FillColor = FillColor,
        };
        CopyBaseTo(clone);
        return clone;
    }
}
