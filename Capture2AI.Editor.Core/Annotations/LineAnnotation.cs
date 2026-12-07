using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// 直線注釈（設計仕様 §3）。始点・終点の2点を持つ。
/// HitTest = 線分への距離 ≤ StrokeWidth + 許容。リサイズは端点操作（Bounds スケール）。
/// </summary>
public class LineAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Line;

    public Point Start { get; set; }
    public Point End { get; set; }

    public override BoundingBox Bounds
    {
        get
        {
            var x = Math.Min(Start.X, End.X);
            var y = Math.Min(Start.Y, End.Y);
            var w = Math.Abs(End.X - Start.X);
            var h = Math.Abs(End.Y - Start.Y);
            return new BoundingBox(x, y, w, h);
        }
    }

    public override bool HitTest(double px, double py)
    {
        var tol = Math.Max(StrokeWidth, 1) + 4.0;
        return DistanceToSegment(px, py, Start.X, Start.Y, End.X, End.Y) <= tol;
    }

    public override void Translate(double dx, double dy)
    {
        Start = Start.Translated(dx, dy);
        End = End.Translated(dx, dy);
    }

    /// <summary>新しい外接矩形へ端点を比例スケールする（向きは保持）。</summary>
    public override void ResizeTo(BoundingBox newBox)
    {
        var old = Bounds;
        var nb = newBox.Normalized();
        if (old.W <= 0 && old.H <= 0)
        {
            Start = new Point(nb.X, nb.Y);
            End = new Point(nb.X + nb.W, nb.Y + nb.H);
            return;
        }

        double MapX(double x) => old.W <= 0 ? nb.X : nb.X + (x - old.X) / old.W * nb.W;
        double MapY(double y) => old.H <= 0 ? nb.Y : nb.Y + (y - old.Y) / old.H * nb.H;
        Start = new Point(MapX(Start.X), MapY(Start.Y));
        End = new Point(MapX(End.X), MapY(End.Y));
    }

    public override Annotation Clone()
    {
        var clone = new LineAnnotation { Id = Id, Start = Start, End = End };
        CopyBaseTo(clone);
        return clone;
    }

    /// <summary>点 (px,py) から線分 (ax,ay)-(bx,by) への最短距離。</summary>
    protected static double DistanceToSegment(double px, double py, double ax, double ay, double bx, double by)
        => SegmentDistance(px, py, ax, ay, bx, by);

    /// <summary>点 (px,py) から線分 (ax,ay)-(bx,by) への最短距離（他注釈からも再利用する公開ヘルパ）。</summary>
    public static double SegmentDistance(double px, double py, double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lenSq = dx * dx + dy * dy;
        if (lenSq <= double.Epsilon)
            return Math.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay));
        var t = ((px - ax) * dx + (py - ay) * dy) / lenSq;
        t = Math.Clamp(t, 0.0, 1.0);
        var projX = ax + t * dx;
        var projY = ay + t * dy;
        return Math.Sqrt((px - projX) * (px - projX) + (py - projY) * (py - projY));
    }
}
