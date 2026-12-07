namespace Capture2AI.Editor.Core.Annotations;

/// <summary>矢じりを描く端（設計仕様 §3）。</summary>
public enum ArrowHeads
{
    End,
    Start,
    Both,
}

/// <summary>矢じり（末端）の形状。</summary>
public enum ArrowHeadStyle
{
    /// <summary>三角（開き 30 度）。</summary>
    Triangle30,
    /// <summary>三角（開き 45 度）。</summary>
    Triangle45,
    /// <summary>黒丸（塗りつぶし円）。</summary>
    FilledCircle,
    /// <summary>白丸（白塗り＋輪郭円）。</summary>
    OpenCircle,
    /// <summary>四角（塗りつぶし正方形）。</summary>
    Square,
}

/// <summary>
/// 矢印注釈（設計仕様 §3）。<see cref="LineAnnotation"/> に矢じりを追加。
/// 描画は線＋矢じりだが、HitTest/Resize/Translate は線分と同じ。
/// </summary>
public sealed class ArrowAnnotation : LineAnnotation
{
    public override AnnotationKind Kind => AnnotationKind.Arrow;

    /// <summary>矢じりを描く端（既定: 終点のみ）。</summary>
    public ArrowHeads Heads { get; set; } = ArrowHeads.End;

    /// <summary>矢じりの形状（既定: 三角 30 度）。</summary>
    public ArrowHeadStyle HeadStyle { get; set; } = ArrowHeadStyle.Triangle30;

    public override Annotation Clone()
    {
        var clone = new ArrowAnnotation { Id = Id, Start = Start, End = End, Heads = Heads, HeadStyle = HeadStyle };
        CopyBaseTo(clone);
        return clone;
    }
}
