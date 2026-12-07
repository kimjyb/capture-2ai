using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// 採番ステップ注釈（設計仕様 §6）。円＋中央の連番。
/// クリック配置で <see cref="EditorDocument.StepCounter"/> から番号を採る。
/// HitTest は円内部（中心からの距離 ≤ 半径＋許容）。
/// </summary>
public sealed class StepAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Step;

    /// <summary>円中心（画素座標）。</summary>
    public Point Center { get; set; }

    /// <summary>円半径（画素、既定 15）。</summary>
    public double Radius { get; set; } = 15;

    /// <summary>表示番号（配置時に自動採番）。</summary>
    public int Number { get; set; }

    /// <summary>円の塗り色（既定 ダークレッド）。</summary>
    public string CircleColor { get; set; } = "#8B0000";

    /// <summary>番号文字色（既定 白）。</summary>
    public string TextColor { get; set; } = "#FFFFFF";

    public override BoundingBox Bounds
        => new(Center.X - Radius, Center.Y - Radius, Radius * 2, Radius * 2);

    public override bool HitTest(double px, double py)
    {
        var tol = Math.Max(StrokeWidth, 1) + 2.0;
        var dx = px - Center.X;
        var dy = py - Center.Y;
        return Math.Sqrt(dx * dx + dy * dy) <= Radius + tol;
    }

    public override void Translate(double dx, double dy) => Center = Center.Translated(dx, dy);

    /// <summary>外接矩形へリサイズ（等比、半径を新サイズに合わせる）。</summary>
    public override void ResizeTo(BoundingBox newBox)
    {
        var nb = newBox.Normalized();
        Radius = Math.Max(Math.Min(nb.W, nb.H) / 2.0, 4.0);
        Center = new Point(nb.X + nb.W / 2.0, nb.Y + nb.H / 2.0);
    }

    public override Annotation Clone()
    {
        var clone = new StepAnnotation
        {
            Id = Id,
            Center = Center,
            Radius = Radius,
            Number = Number,
            CircleColor = CircleColor,
            TextColor = TextColor,
        };
        CopyBaseTo(clone);
        return clone;
    }
}
