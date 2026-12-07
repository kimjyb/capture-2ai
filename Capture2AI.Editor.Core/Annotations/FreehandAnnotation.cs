using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// フリーハンド注釈（設計仕様 §3）。点列（画素座標、間引き済み）を折れ線として描く。
/// HitTest = いずれかの線分への距離 ≤ StrokeWidth + 許容。リサイズは点群スケール。
/// </summary>
public sealed class FreehandAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Freehand;

    /// <summary>折れ線の頂点（画素座標）。</summary>
    public List<Point> Points { get; set; } = new();

    public override BoundingBox Bounds
    {
        get
        {
            if (Points.Count == 0)
                return new BoundingBox(0, 0, 0, 0);
            var minX = double.MaxValue; var minY = double.MaxValue;
            var maxX = double.MinValue; var maxY = double.MinValue;
            foreach (var p in Points)
            {
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
            return new BoundingBox(minX, minY, maxX - minX, maxY - minY);
        }
    }

    public override bool HitTest(double px, double py)
    {
        if (Points.Count == 0)
            return false;
        var tol = Math.Max(StrokeWidth, 1) + 4.0;
        if (Points.Count == 1)
        {
            var p = Points[0];
            return Math.Sqrt((px - p.X) * (px - p.X) + (py - p.Y) * (py - p.Y)) <= tol;
        }
        for (var i = 0; i < Points.Count - 1; i++)
        {
            var a = Points[i];
            var b = Points[i + 1];
            if (LineAnnotation.SegmentDistance(px, py, a.X, a.Y, b.X, b.Y) <= tol)
                return true;
        }
        return false;
    }

    public override void Translate(double dx, double dy)
    {
        for (var i = 0; i < Points.Count; i++)
            Points[i] = Points[i].Translated(dx, dy);
    }

    /// <summary>外接矩形の変化に合わせて全点を比例スケールする。</summary>
    public override void ResizeTo(BoundingBox newBox)
    {
        var old = Bounds;
        var nb = newBox.Normalized();
        for (var i = 0; i < Points.Count; i++)
        {
            var p = Points[i];
            var nx = old.W <= 0 ? nb.X : nb.X + (p.X - old.X) / old.W * nb.W;
            var ny = old.H <= 0 ? nb.Y : nb.Y + (p.Y - old.Y) / old.H * nb.H;
            Points[i] = new Point(nx, ny);
        }
    }

    public override Annotation Clone()
    {
        var clone = new FreehandAnnotation
        {
            Id = Id,
            Points = new List<Point>(Points),
        };
        CopyBaseTo(clone);
        return clone;
    }
}
