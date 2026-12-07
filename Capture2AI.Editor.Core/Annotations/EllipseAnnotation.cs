using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// 楕円注釈（設計仕様 §3）。外接矩形 <see cref="Box"/> に内接する楕円。
/// HitTest = 楕円の方程式で内外判定（塗りなしは輪郭近傍のみ）。
/// </summary>
public sealed class EllipseAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Ellipse;

    /// <summary>外接矩形（画素座標。W/H は負値も許容、判定時に正規化）。</summary>
    public BoundingBox Box { get; set; }

    /// <summary>塗り色（CSS カラー文字列）。null は透明。</summary>
    public string? FillColor { get; set; }

    public override BoundingBox Bounds => Box.Normalized();

    public override bool HitTest(double px, double py)
    {
        var n = Box.Normalized();
        if (n.W <= 0 || n.H <= 0)
            return false;

        // 楕円中心と半径。
        var cx = n.X + n.W / 2.0;
        var cy = n.Y + n.H / 2.0;
        var rx = n.W / 2.0;
        var ry = n.H / 2.0;

        // 正規化距離（1.0 が輪郭）。
        var nx = (px - cx) / rx;
        var ny = (py - cy) / ry;
        var d = nx * nx + ny * ny;

        if (FillColor is not null)
            return d <= 1.0; // 塗りあり → 内部ヒット

        // 塗りなし → 輪郭の帯（線幅＋許容）でヒット判定。
        // 帯の内外半径を画素換算した正規化値で近似する。
        var tol = Math.Max(StrokeWidth, 1) + 4.0;
        var inner = Math.Min(1.0 - tol / Math.Min(rx, ry), 1.0);
        if (inner < 0) inner = 0;
        var outer = 1.0 + tol / Math.Min(rx, ry);
        return d >= inner * inner && d <= outer * outer;
    }

    public override void Translate(double dx, double dy) => Box = Box.Translated(dx, dy);

    public override void ResizeTo(BoundingBox newBox) => Box = newBox;

    public override Annotation Clone()
    {
        var clone = new EllipseAnnotation
        {
            Id = Id,
            Box = Box,
            FillColor = FillColor,
        };
        CopyBaseTo(clone);
        return clone;
    }
}
