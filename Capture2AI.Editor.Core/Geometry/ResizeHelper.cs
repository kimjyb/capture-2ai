using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Geometry;

/// <summary>
/// 全注釈オブジェクト共通の四隅リサイズハンドル判定・リサイズ計算ヘルパ。
/// Desktop / Web の両エディタおよび単体テストから共有する。
/// </summary>
public static class ResizeHelper
{
    public const double HandleHitCssPx = 12.0;

    /// <summary>
    /// (px, py) が選択枠の四隅ハンドル上にあるかを判定する（0=左上 1=右上 2=左下 3=右下、-1=非ヒット）。
    /// 表示倍率に合わせて CSS 約 12px 相当の許容量を使う。
    /// 水平・垂直の直線（片辺が 0 に近い図形）でも両端を掴めるよう有効辺長で上限を決める。
    /// </summary>
    public static int HitCornerHandle(BoundingBox bounds, double px, double py, double displayScale)
    {
        var b = bounds.Normalized();
        var scale = displayScale > 0 ? displayScale : 1.0;
        var aw = Math.Abs(b.W);
        var ah = Math.Abs(b.H);
        var effectiveSide = (aw >= 1.0 && ah >= 1.0) ? Math.Min(aw, ah) : Math.Max(aw, ah);
        var tol = Math.Min(HandleHitCssPx / scale, Math.Max(4.0, effectiveSide / 3.0));

        var corners = new (double X, double Y)[]
        {
            (b.X, b.Y),
            (b.X + b.W, b.Y),
            (b.X, b.Y + b.H),
            (b.X + b.W, b.Y + b.H),
        };

        for (var i = 0; i < corners.Length; i++)
        {
            if (Math.Abs(px - corners[i].X) <= tol && Math.Abs(py - corners[i].Y) <= tol)
                return i;
        }
        return -1;
    }

    /// <summary>
    /// ドラッグ中の四隅ハンドルから対角の固定アンカー座標を返す。
    /// </summary>
    public static (double AnchorX, double AnchorY) GetOppositeAnchor(BoundingBox startBounds, int handle)
    {
        var b = startBounds.Normalized();
        return handle switch
        {
            0 => (b.X + b.W, b.Y + b.H), // 左上ドラッグ → 右下固定
            1 => (b.X, b.Y + b.H),       // 右上ドラッグ → 左下固定
            2 => (b.X + b.W, b.Y),       // 左下ドラッグ → 右上固定
            _ => (b.X, b.Y),             // 右下ドラッグ → 左上固定
        };
    }

    /// <summary>
    /// 四隅ハンドルのドラッグ位置から新しい外接矩形を計算する。
    /// 採番ステップ・絵文字・テキストなど等比拡大縮小する注釈は、対角アンカーを固定したまま比率を維持する。
    /// </summary>
    public static BoundingBox ComputeResizeBox(
        BoundingBox startBounds, int handle, double px, double py, bool lockAspectRatio)
    {
        var b = startBounds.Normalized();
        var (ax, ay) = GetOppositeAnchor(b, handle);
        var dx = px - ax;
        var dy = py - ay;

        if (!lockAspectRatio)
            return new BoundingBox(ax, ay, dx, dy);

        var startW = Math.Max(b.W, 1.0);
        var startH = Math.Max(b.H, 1.0);
        var scaleX = Math.Abs(dx) / startW;
        var scaleY = Math.Abs(dy) / startH;
        var scale = Math.Max(scaleX, scaleY);

        var newW = Math.Max(startW * scale, 1.0);
        var newH = Math.Max(startH * scale, 1.0);

        // 符号が 0 のときは元のドラッグ方向（ハンドル位置側）を維持する
        var dirX = dx != 0 ? Math.Sign(dx) : (handle is 0 or 2 ? -1 : 1);
        var dirY = dy != 0 ? Math.Sign(dy) : (handle is 0 or 1 ? -1 : 1);

        return new BoundingBox(ax, ay, dirX * newW, dirY * newH);
    }

    /// <summary>
    /// ドラッグ開始前のスナップショットからリサイズ後の注釈をロスレスに生成する。
    /// 毎回スナップショットから再計算するため、ドラッグ途中で幅/高さが 0 を通過しても直線・フリーハンド・テキストが潰れない。
    /// </summary>
    public static Annotation ResizeFromSnapshot(
        Annotation beforeSnapshot, BoundingBox startBounds, int handle, double px, double py)
    {
        ArgumentNullException.ThrowIfNull(beforeSnapshot);
        var lockAspect = beforeSnapshot is StepAnnotation or EmojiAnnotation or TextAnnotation;
        var newBox = ComputeResizeBox(startBounds, handle, px, py, lockAspect);
        var resized = beforeSnapshot.Clone();
        resized.ResizeTo(newBox);
        return resized;
    }

    /// <summary>
    /// TextAnnotation の実測幅（MeasuredWidth）更新後に、対角アンカーがぶれないよう Origin を補正する。
    /// </summary>
    public static void AlignTextOriginToAnchor(
        TextAnnotation text, BoundingBox startBounds, int handle, double px, double py)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (ax, ay) = GetOppositeAnchor(startBounds, handle);
        var b = text.Bounds;
        var dx = px - ax;
        var dy = py - ay;
        var leftSide = dx < 0 || (dx == 0 && handle is 0 or 2);
        var topSide = dy < 0 || (dy == 0 && handle is 0 or 1);
        var ox = leftSide ? ax - b.W : ax;
        var oy = topSide ? ay - b.H : ay;
        text.Origin = new Point(ox, oy);
    }
}
