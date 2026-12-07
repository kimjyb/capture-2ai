namespace Capture2AI.Editor.Core.Geometry;

/// <summary>
/// 画像画素座標系の矩形（設計仕様 §3 の補助型 <c>BoundingBox(double X, double Y, double W, double H)</c>）。
/// W/H は負値も取りうる（ドラッグ方向）。判定・描画前に <see cref="Normalized"/> で正規化する。
/// </summary>
public readonly record struct BoundingBox(double X, double Y, double W, double H)
{
    /// <summary>左端（W が負でも正規化後の左）。</summary>
    public double Left => W >= 0 ? X : X + W;
    /// <summary>上端（H が負でも正規化後の上）。</summary>
    public double Top => H >= 0 ? Y : Y + H;
    public double Right => Left + Math.Abs(W);
    public double Bottom => Top + Math.Abs(H);
    public double Width => Math.Abs(W);
    public double Height => Math.Abs(H);

    /// <summary>W/H を非負へ正規化した矩形を返す。</summary>
    public BoundingBox Normalized() => new(Left, Top, Width, Height);

    public BoundingBox Translated(double dx, double dy) => new(X + dx, Y + dy, W, H);

    /// <summary>点が矩形内部（正規化後）にあるか。</summary>
    public bool Contains(double px, double py)
    {
        var n = Normalized();
        return px >= n.X && px <= n.X + n.W && py >= n.Y && py <= n.Y + n.H;
    }

    /// <summary>2つの矩形の交差矩形（重なりが無ければ W/H が 0）。トリミング等の射影検証で使用。</summary>
    public BoundingBox Intersect(BoundingBox other)
    {
        var a = Normalized();
        var b = other.Normalized();
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        if (right < left || bottom < top)
            return new(left, top, 0, 0);
        return new(left, top, right - left, bottom - top);
    }
}
