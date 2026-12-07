using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core;

/// <summary>
/// 描画モデル（設計仕様 §1.4）。背景画像＋注釈リスト＋採番カウンタを保持する。
/// 背景画像（PNG byte[]）はコア単体テストでは扱わないため、サイズ（画素）のみを必須とし、
/// PNG バイト列は MAUI 側でセットする（UI 非依存に保つ）。
/// 描画順 = リスト順（後の要素が前面、§1.4 / §7.3）。
/// </summary>
public sealed class EditorDocument
{
    /// <summary>背景画像の画素幅。</summary>
    public int ImageWidth { get; set; }

    /// <summary>背景画像の画素高さ。</summary>
    public int ImageHeight { get; set; }

    /// <summary>背景画像 PNG（UI 側でセット。コアロジックでは未使用でも可）。</summary>
    public byte[]? BackgroundPng { get; set; }

    /// <summary>注釈リスト（描画順 = リスト順。末尾が最前面）。</summary>
    public List<Annotation> Annotations { get; } = new();

    /// <summary>採番ステップの次番号（既定 1 始まり、§6）。</summary>
    public int StepCounter { get; set; } = 1;

    public EditorDocument() { }

    public EditorDocument(int imageWidth, int imageHeight, byte[]? backgroundPng = null)
    {
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        BackgroundPng = backgroundPng;
    }

    /// <summary>指定 ID の注釈を取得（無ければ null）。</summary>
    public Annotation? FindById(Guid id) => Annotations.FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// 画素座標に対するヒットテスト。前面（リスト後方）から走査し最初にヒットした注釈を返す（§2.2）。
    /// </summary>
    public Annotation? HitTest(double px, double py)
    {
        for (var i = Annotations.Count - 1; i >= 0; i--)
        {
            if (Annotations[i].HitTest(px, py))
                return Annotations[i];
        }
        return null;
    }
}
