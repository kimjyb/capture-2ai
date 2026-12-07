using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// 絵文字スタンプ注釈。指定した中心位置に、指定サイズで絵文字（1 文字以上の文字列）を描く。
/// クリックで配置し、ドラッグ（リサイズ）でサイズを変える。HitTest は外接矩形内部。
/// </summary>
public sealed class EmojiAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Emoji;

    /// <summary>絵文字（例 "😀"）。</summary>
    public string Emoji { get; set; } = "😀";

    /// <summary>中心座標（画素）。</summary>
    public Point Center { get; set; }

    /// <summary>表示サイズ（画素。フォントサイズ＝1辺の目安）。</summary>
    public double SizePx { get; set; } = 48;

    public override BoundingBox Bounds
        => new(Center.X - SizePx / 2.0, Center.Y - SizePx / 2.0, SizePx, SizePx);

    public override bool HitTest(double px, double py) => Bounds.Contains(px, py);

    public override void Translate(double dx, double dy) => Center = Center.Translated(dx, dy);

    public override void ResizeTo(BoundingBox newBox)
    {
        var nb = newBox.Normalized();
        SizePx = Math.Max(Math.Min(nb.W, nb.H), 8.0);
        Center = new Point(nb.X + nb.W / 2.0, nb.Y + nb.H / 2.0);
    }

    public override Annotation Clone()
    {
        var clone = new EmojiAnnotation
        {
            Id = Id,
            Emoji = Emoji,
            Center = Center,
            SizePx = SizePx,
        };
        CopyBaseTo(clone);
        return clone;
    }
}
