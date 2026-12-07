using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// 手書き蛍光ペン注釈。フリーハンドの点列を、半透明・太線・乗算合成で描く（蛍光ペン効果）。
/// <see cref="FreehandAnnotation"/> と同じ点列モデルだが、描画方式（multiply 合成・既定太め）が異なる。
/// HitTest = いずれかの線分への距離 ≤ StrokeWidth/2 + 許容。
/// </summary>
public sealed class FreehandHighlightAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.FreehandHighlight;

    /// <summary>なぞった点列（画素座標）。</summary>
    public List<Point> Points { get; set; } = new();

    /// <summary>蛍光色（CSS カラー。既定: 黄）。<see cref="Rainbow"/> が true のときは無視される。</summary>
    public string HighlightColor { get; set; } = "#FFEB3B";

    /// <summary>蛍光ペンの不透明度（0.05〜1.0、既定 0.4）。要望1: 透明度調整。</summary>
    public double Alpha { get; set; } = 0.4;

    /// <summary>
    /// 虹色ペン効果（OneNote の虹色ペン）。true のとき、軌跡に沿って
    /// 赤→橙→黄→緑→青→藍→紫のグラデーションで描く。要望2。
    /// </summary>
    public bool Rainbow { get; set; }

    public FreehandHighlightAnnotation()
    {
        // 蛍光ペンは既定で太め。
        StrokeWidth = 16;
    }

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
        var tol = StrokeWidth / 2.0 + 4.0;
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
        var clone = new FreehandHighlightAnnotation
        {
            Id = Id,
            Points = new List<Point>(Points),
            HighlightColor = HighlightColor,
            Alpha = Alpha,
            Rainbow = Rainbow,
        };
        CopyBaseTo(clone);
        return clone;
    }
}
