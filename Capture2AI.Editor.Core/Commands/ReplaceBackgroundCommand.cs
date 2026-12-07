using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Editor.Core.Commands;

/// <summary>
/// 背景画像（PNG）を丸ごと差し替えるコマンド（要望: 画像レイヤーの「確定」/ 方式A の焼き込み）。
///
/// 画像レイヤーを背景へラスタライズして焼き込む操作は、本質的にピクセル操作で差分が取れないため、
/// 背景バイト列・画像サイズの前後スナップショットを保持して Undo/Redo する。
///
/// 既定では注釈リストには手を触れない（レイヤー確定は背景のみ変わる）。
/// <paramref name="clearAnnotations"/> を true にすると、Apply で注釈をすべて退避してクリアし、
/// Revert で復元する（トリミングのように座標系が変わる置換で使える）。
/// </summary>
public sealed class ReplaceBackgroundCommand : IEditorCommand
{
    private readonly byte[] _newPng;
    private readonly int _newWidth;
    private readonly int _newHeight;
    private readonly bool _clearAnnotations;

    private byte[]? _oldPng;
    private int _oldWidth;
    private int _oldHeight;
    private List<Annotation>? _oldAnnotations;
    private int _oldStepCounter;

    public ReplaceBackgroundCommand(byte[] newPng, int newWidth, int newHeight, bool clearAnnotations = false)
    {
        _newPng = newPng ?? throw new ArgumentNullException(nameof(newPng));
        _newWidth = newWidth;
        _newHeight = newHeight;
        _clearAnnotations = clearAnnotations;
    }

    public string Label => "画像を更新";

    public void Apply(EditorDocument doc)
    {
        // Undo 用に現在の背景・サイズを退避。
        _oldPng = doc.BackgroundPng;
        _oldWidth = doc.ImageWidth;
        _oldHeight = doc.ImageHeight;

        doc.BackgroundPng = _newPng;
        doc.ImageWidth = _newWidth;
        doc.ImageHeight = _newHeight;

        if (_clearAnnotations)
        {
            _oldAnnotations = doc.Annotations.ToList();
            _oldStepCounter = doc.StepCounter;
            doc.Annotations.Clear();
            doc.StepCounter = 1;
        }
    }

    public void Revert(EditorDocument doc)
    {
        doc.BackgroundPng = _oldPng;
        doc.ImageWidth = _oldWidth;
        doc.ImageHeight = _oldHeight;

        if (_clearAnnotations && _oldAnnotations is not null)
        {
            doc.Annotations.Clear();
            doc.Annotations.AddRange(_oldAnnotations);
            doc.StepCounter = _oldStepCounter;
        }
    }
}
