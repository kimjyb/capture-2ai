using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// テキスト注釈（設計仕様 §3 / §3.1）。原点（左上）にテキストを描く。
/// HitTest は推定外接矩形（フォントサイズと文字数から概算）内部。
/// 厳密な計測は描画側（Canvas measureText）が行うため、コアでは概算でヒット判定する。
/// </summary>
public sealed class TextAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Text;

    /// <summary>テキスト左上の原点（画素座標）。</summary>
    public Point Origin { get; set; }

    /// <summary>表示テキスト。</summary>
    public string Text { get; set; } = "";

    /// <summary>フォントファミリ（CSS）。</summary>
    public string FontFamily { get; set; } = "system-ui, sans-serif";

    /// <summary>フォントサイズ（画素）。</summary>
    public double FontSizePx { get; set; } = 24;

    /// <summary>背景色（CSS カラー。null は透明）。</summary>
    public string? FillColor { get; set; }

    /// <summary>描画側が measureText で確定した幅（画素）。未測定なら概算を使う。</summary>
    public double MeasuredWidth { get; set; }

    public override BoundingBox Bounds
    {
        get
        {
            var lines = Text.Length == 0 ? 1 : Text.Split('\n').Length;
            var height = FontSizePx * 1.3 * lines;
            // 幅は測定値があれば優先、無ければ「最長行の文字数 × 0.6em」で概算。
            double width;
            if (MeasuredWidth > 0)
            {
                width = MeasuredWidth;
            }
            else
            {
                var maxLen = 0;
                foreach (var line in Text.Split('\n'))
                    maxLen = Math.Max(maxLen, line.Length);
                width = Math.Max(maxLen, 1) * FontSizePx * 0.6;
            }
            return new BoundingBox(Origin.X, Origin.Y, width, height);
        }
    }

    public override bool HitTest(double px, double py) => Bounds.Contains(px, py);

    public override void Translate(double dx, double dy) => Origin = Origin.Translated(dx, dy);

    /// <summary>外接矩形のリサイズはフォントサイズの等比スケールに変換する（§2.3）。</summary>
    public override void ResizeTo(BoundingBox newBox)
    {
        var old = Bounds;
        var nb = newBox.Normalized();
        if (old.H > 0 && nb.H > 0)
            FontSizePx = Math.Clamp(FontSizePx * (nb.H / old.H), 8.0, 400.0);
        else
            FontSizePx = Math.Clamp(FontSizePx, 8.0, 400.0);
        Origin = new Point(nb.X, nb.Y);
        // 幅は再測定が必要なので無効化する。
        MeasuredWidth = 0;
    }

    public override Annotation Clone()
    {
        var clone = new TextAnnotation
        {
            Id = Id,
            Origin = Origin,
            Text = Text,
            FontFamily = FontFamily,
            FontSizePx = FontSizePx,
            FillColor = FillColor,
            MeasuredWidth = MeasuredWidth,
        };
        CopyBaseTo(clone);
        return clone;
    }
}
