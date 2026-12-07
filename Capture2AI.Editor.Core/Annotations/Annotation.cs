using Capture2AI.Editor.Core.Geometry;

namespace Capture2AI.Editor.Core.Annotations;

/// <summary>
/// 注釈オブジェクトの基底（設計仕様 §3）。座標はすべて画像画素座標で保持する。
/// JS 側には状態を持たせず、C# 側（このモデル）が真実の源（§1.2 / §1.3）。
/// </summary>
public abstract class Annotation
{
    /// <summary>注釈の一意 ID。Undo/Redo や JS への描画指示で同一性を保つために使用。</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>注釈種別。</summary>
    public abstract AnnotationKind Kind { get; }

    /// <summary>線色（CSS カラー文字列）。既定は赤（§3 / §10.2）。</summary>
    public string StrokeColor { get; set; } = "#E53935";

    /// <summary>線幅（px）。既定 3（§10.2）。</summary>
    public int StrokeWidth { get; set; } = 3;

    /// <summary>影を付けるか。</summary>
    public bool Shadow { get; set; }

    /// <summary>表示時の回転角（度。中心まわり、時計回り）。既定 0。描画のみに影響し、Bounds/HitTest は未回転の幾何で扱う。</summary>
    public double Rotation { get; set; }

    /// <summary>点（画素座標）がこの注釈にヒットするか（選択判定 §2.2）。</summary>
    public abstract bool HitTest(double px, double py);

    /// <summary>全座標を平行移動する（移動 §2.3）。</summary>
    public abstract void Translate(double dx, double dy);

    /// <summary>バウンディングボックスを新しい矩形へリサイズする（§2.3）。</summary>
    public abstract void ResizeTo(BoundingBox newBox);

    /// <summary>現在のバウンディングボックス（正規化済み）。</summary>
    public abstract BoundingBox Bounds { get; }

    /// <summary>状態を独立に複製する（コマンドの Revert 用スナップショット）。</summary>
    public abstract Annotation Clone();

    /// <summary>基底フィールドを複製先へコピーするヘルパ（派生 Clone から呼ぶ）。Id も保持する。</summary>
    protected void CopyBaseTo(Annotation target)
    {
        target.StrokeColor = StrokeColor;
        target.StrokeWidth = StrokeWidth;
        target.Shadow = Shadow;
        target.Rotation = Rotation;
    }
}
