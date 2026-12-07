namespace Capture2AI.Editor.Core.Geometry;

/// <summary>
/// 表示(CSS)座標 ↔ 画像画素座標 の相互変換（設計仕様 §1.3 / §12.1）。
///
/// モデルは画像画素座標で全注釈を保持し、表示は aspect-fit でスケールする。
/// pointer イベントの座標は必ず本クラスで画素座標へ正規化してからモデルへ格納する。
/// 「aspect-fit プレビュー座標→ソース画素境界の射影は最も回帰しやすい」ため UI から
/// 切り出して core 化し、単体テストの対象とする（greenshot 教訓）。
///
/// 不変条件:
///   - 画像が表示領域に aspect-fit で収まる（縦横比保持・はみ出さない・中央寄せ）。
///   - <see cref="ToPixel"/> と <see cref="ToDisplay"/> は（クランプを除き）互いに逆変換。
/// </summary>
public sealed class CoordinateMapper
{
    /// <summary>画像の画素幅。</summary>
    public int ImageWidth { get; }
    /// <summary>画像の画素高さ。</summary>
    public int ImageHeight { get; }
    /// <summary>表示領域（CSS px）の幅。</summary>
    public double DisplayWidth { get; }
    /// <summary>表示領域（CSS px）の高さ。</summary>
    public double DisplayHeight { get; }

    /// <summary>表示1px あたり画素いくつか（= ImageWidth / 描画幅）。等比なので縦横同値。</summary>
    public double Scale { get; }
    /// <summary>画像描画域の左上 X（表示座標・レターボックス余白）。</summary>
    public double OffsetX { get; }
    /// <summary>画像描画域の左上 Y（表示座標・レターボックス余白）。</summary>
    public double OffsetY { get; }
    /// <summary>画像の表示上の描画幅（CSS px）。</summary>
    public double RenderedWidth { get; }
    /// <summary>画像の表示上の描画高さ（CSS px）。</summary>
    public double RenderedHeight { get; }

    public CoordinateMapper(int imageWidth, int imageHeight, double displayWidth, double displayHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(imageWidth), "画像サイズは正でなければなりません。");
        if (displayWidth <= 0 || displayHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(displayWidth), "表示サイズは正でなければなりません。");

        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        DisplayWidth = displayWidth;
        DisplayHeight = displayHeight;

        // aspect-fit: 画像が表示域に収まる最大倍率を選ぶ（fit = min）。
        var fit = Math.Min(displayWidth / imageWidth, displayHeight / imageHeight);
        RenderedWidth = imageWidth * fit;
        RenderedHeight = imageHeight * fit;
        // 中央寄せの余白（レターボックス／ピラーボックス）。
        OffsetX = (displayWidth - RenderedWidth) / 2.0;
        OffsetY = (displayHeight - RenderedHeight) / 2.0;
        // 表示→画素のスケール（画素/表示px）。fit の逆数。
        Scale = 1.0 / fit;
    }

    /// <summary>表示(CSS)座標を画像画素座標へ変換する。</summary>
    public Point ToPixel(double displayX, double displayY)
    {
        var px = (displayX - OffsetX) * Scale;
        var py = (displayY - OffsetY) * Scale;
        return new Point(px, py);
    }

    /// <summary>
    /// 表示座標を画像画素座標へ変換し、画像境界 [0, W]×[0, H] にクランプする。
    /// 描画域外でのドラッグでも注釈が画像内に収まるようにする。
    /// </summary>
    public Point ToPixelClamped(double displayX, double displayY)
    {
        var p = ToPixel(displayX, displayY);
        return new Point(
            Math.Clamp(p.X, 0, ImageWidth),
            Math.Clamp(p.Y, 0, ImageHeight));
    }

    /// <summary>画像画素座標を表示(CSS)座標へ変換する。</summary>
    public Point ToDisplay(double pixelX, double pixelY)
    {
        var dx = pixelX / Scale + OffsetX;
        var dy = pixelY / Scale + OffsetY;
        return new Point(dx, dy);
    }

    /// <summary>表示座標が画像描画域の内側にあるか（余白＝外側）。</summary>
    public bool IsInsideImage(double displayX, double displayY)
    {
        var p = ToPixel(displayX, displayY);
        return p.X >= 0 && p.X <= ImageWidth && p.Y >= 0 && p.Y <= ImageHeight;
    }
}
