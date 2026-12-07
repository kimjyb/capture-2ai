namespace Capture2AI.Editor.Core.Geometry;

/// <summary>
/// 画像画素座標系の点。設計仕様 §3 の補助型 <c>Point(double X, double Y)</c>。
/// 値型（record struct）で等価比較と不変性を担保する。
/// </summary>
public readonly record struct Point(double X, double Y)
{
    public Point Translated(double dx, double dy) => new(X + dx, Y + dy);
}
