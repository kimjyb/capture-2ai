using Capture2AI.Editor.Core;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Commands;

namespace Capture2AI.Services;

/// <summary>
/// 画像エディタの 1 タブ分の編集状態（背景画像・注釈・Undo/Redo 履歴・ズーム倍率・スクロール位置）。
/// ページ遷移してもタブを維持できるよう <see cref="EditorSessionService"/> に保持する。
/// </summary>
public sealed class EditorTabState
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Title { get; set; }
    /// <summary>ユーザーが明示的にタブ名を変更して固定した場合 true。</summary>
    public bool IsCustomTitle { get; set; }
    public EditorDocument Document { get; } = new();
    public CommandHistory History { get; } = new();
    public double Zoom { get; set; } = 1.0;
    public double? ScrollXRatio { get; set; }
    public double? ScrollYRatio { get; set; }

    public bool HasImage => Document.BackgroundPng is { Length: > 0 };

    public EditorTabState(string title, byte[]? backgroundPng = null)
    {
        Title = title;
        Document.BackgroundPng = backgroundPng;
    }
}

/// <summary>
/// キャプチャ画像（PNG byte[]）の受け渡しと、画像エディタの複数タブ状態を保持する in-memory シングルトン
/// （設計仕様 §1.1 / §9.1 / §9.4）。
///
/// - 編集用（Home/History → Editor）: <see cref="Load"/> → <see cref="ConsumePendingIntoTab"/>（または <see cref="TakePending"/>）。
/// - OCR 用（Editor「OCRに送る」→ Home）: <see cref="LoadForOcr"/> → <see cref="TakePendingOcr"/>。
/// - 複数タブ管理: <see cref="Tabs"/> / <see cref="ActiveTab"/> / <see cref="OpenImageInNewTab"/> /
///   <see cref="AddEmptyTab"/> / <see cref="SelectTab"/> / <see cref="CloseTab"/> / <see cref="RenameTab"/>。
/// </summary>
public sealed class EditorSessionService
{
    public const int MaxTabs = 20;
    public const int MaxTitleLength = 80;

    private readonly List<EditorTabState> _tabs = [];
    private int _tabSequence;
    private byte[]? _pendingImagePng;
    private string? _pendingImageTitle;
    private IReadOnlyList<Annotation>? _pendingImageAnnotations;
    private byte[]? _pendingOcrPng;

    /// <summary>開いている編集タブの一覧。</summary>
    public IReadOnlyList<EditorTabState> Tabs => _tabs;

    /// <summary>現在アクティブなタブ ID。</summary>
    public Guid? ActiveTabId { get; private set; }

    /// <summary>現在アクティブなタブ（未選択または空なら null）。</summary>
    public EditorTabState? ActiveTab => ActiveTabId is { } id ? _tabs.FirstOrDefault(t => t.Id == id) : null;

    /// <summary>編集対象として保留中の PNG があるか。</summary>
    public bool HasPending => _pendingImagePng is not null;

    /// <summary>OCR 対象として保留中の（編集後）PNG があるか。</summary>
    public bool HasPendingOcr => _pendingOcrPng is not null;

    /// <summary>編集対象 PNG（および任意でキャプチャ時に付けた注釈一覧）をセットする。</summary>
    public void Load(byte[] png, string? title = null, IReadOnlyList<Annotation>? annotations = null)
    {
        ArgumentNullException.ThrowIfNull(png);
        _pendingImagePng = png;
        _pendingImageTitle = NormalizeTitle(title);
        _pendingImageAnnotations = annotations is { Count: > 0 }
            ? annotations.Select(a => a.Clone()).ToList()
            : null;
    }

    /// <summary>
    /// 保留中の編集対象 PNG を取り出してクリアする。
    /// </summary>
    public byte[]? TakePending()
    {
        var png = _pendingImagePng;
        _pendingImagePng = null;
        _pendingImageTitle = null;
        _pendingImageAnnotations = null;
        return png;
    }

    /// <summary>
    /// 保留中の画像があれば新規タブ（または現在の空タブ）へ読み込み、アクティブなタブを返す。
    /// 保留画像がなければ既存のアクティブタブ（なければ null）を返す。
    /// </summary>
    public EditorTabState? ConsumePendingIntoTab(string? title = null)
    {
        var resolvedTitle = NormalizeTitle(title) ?? _pendingImageTitle;
        var pendingAnnotations = _pendingImageAnnotations;
        var png = TakePending();
        if (png is not null)
            return OpenImageInNewTab(png, resolvedTitle, pendingAnnotations);
        return ActiveTab;
    }

    /// <summary>
    /// 画像を新しいタブで開く。現在アクティブなタブが空タブ（画像未読み込み）であれば、
    /// 無駄な空タブを残さずそのタブへ画像を読み込み、開いた画像に対応する固定タイトルを設定する。
    /// </summary>
    public EditorTabState OpenImageInNewTab(byte[] png, string? title = null, IReadOnlyList<Annotation>? annotations = null)
    {
        ArgumentNullException.ThrowIfNull(png);
        var resolvedTitle = NormalizeTitle(title);

        if (ActiveTab is { HasImage: false } emptyActive)
        {
            emptyActive.Document.BackgroundPng = png;
            emptyActive.Document.ImageWidth = 0;
            emptyActive.Document.ImageHeight = 0;
            emptyActive.Document.Annotations.Clear();
            emptyActive.Document.StepCounter = 1;
            ApplyInitialAnnotations(emptyActive.Document, annotations);
            emptyActive.History.Clear();
            emptyActive.Zoom = 1.0;
            emptyActive.ScrollXRatio = null;
            emptyActive.ScrollYRatio = null;
            if (!emptyActive.IsCustomTitle)
            {
                if (resolvedTitle is not null)
                    emptyActive.Title = resolvedTitle;
                else if (string.IsNullOrWhiteSpace(emptyActive.Title))
                    emptyActive.Title = $"#{++_tabSequence}";
            }
            return emptyActive;
        }

        if (_tabs.Count >= MaxTabs)
            throw new InvalidOperationException($"同時に開けるタブは最大 {MaxTabs} 個までです。");

        var tab = new EditorTabState(NextTitle(resolvedTitle), png);
        ApplyInitialAnnotations(tab.Document, annotations);
        _tabs.Add(tab);
        ActiveTabId = tab.Id;
        return tab;
    }

    private static void ApplyInitialAnnotations(EditorDocument doc, IReadOnlyList<Annotation>? annotations)
    {
        if (annotations is not { Count: > 0 })
            return;

        int maxStep = 0;
        foreach (var ann in annotations)
        {
            var cloned = ann.Clone();
            doc.Annotations.Add(cloned);
            if (cloned is StepAnnotation step && step.Number > maxStep)
                maxStep = step.Number;
        }
        if (maxStep >= doc.StepCounter)
            doc.StepCounter = maxStep + 1;
    }

    /// <summary>画像未選択の新しい空タブを追加してアクティブにする。</summary>
    public EditorTabState AddEmptyTab(string? title = null)
    {
        if (_tabs.Count >= MaxTabs)
            throw new InvalidOperationException($"同時に開けるタブは最大 {MaxTabs} 個までです。");

        var normalized = NormalizeTitle(title);
        var tab = new EditorTabState(normalized ?? string.Empty)
        {
            IsCustomTitle = normalized is not null,
        };
        _tabs.Add(tab);
        ActiveTabId = tab.Id;
        return tab;
    }

    /// <summary>指定したタブの名前を変更する。</summary>
    public bool RenameTab(Guid tabId, string title, bool isCustom = true)
    {
        var normalized = NormalizeTitle(title);
        if (normalized is null)
            return false;
        var tab = _tabs.FirstOrDefault(t => t.Id == tabId);
        if (tab is null)
            return false;
        if (!isCustom && tab.IsCustomTitle)
            return false;

        tab.Title = normalized;
        if (isCustom)
            tab.IsCustomTitle = true;
        return true;
    }

    /// <summary>指定したタブをアクティブに切り替える。</summary>
    public bool SelectTab(Guid tabId)
    {
        if (!_tabs.Any(t => t.Id == tabId))
            return false;
        ActiveTabId = tabId;
        return true;
    }

    /// <summary>指定したタブを閉じ、残っている場合は隣接タブをアクティブにする。</summary>
    public bool CloseTab(Guid tabId)
    {
        var index = _tabs.FindIndex(t => t.Id == tabId);
        if (index < 0)
            return false;

        _tabs.RemoveAt(index);
        if (ActiveTabId == tabId)
        {
            if (_tabs.Count == 0)
                ActiveTabId = null;
            else
                ActiveTabId = _tabs[Math.Min(index, _tabs.Count - 1)].Id;
        }
        return true;
    }

    /// <summary>編集後の画像を OCR 対象としてセットする（Editor「OCRに送る」から呼ぶ）。</summary>
    public void LoadForOcr(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        _pendingOcrPng = png;
    }

    /// <summary>保留中の OCR 対象 PNG を取り出してクリアする（Home の初期化時に呼ぶ）。</summary>
    public byte[]? TakePendingOcr()
    {
        var png = _pendingOcrPng;
        _pendingOcrPng = null;
        return png;
    }

    /// <summary>すべての保留画像とタブを破棄する。</summary>
    public void Clear()
    {
        _pendingImagePng = null;
        _pendingImageTitle = null;
        _pendingImageAnnotations = null;
        _pendingOcrPng = null;
        _tabs.Clear();
        ActiveTabId = null;
        _tabSequence = 0;
    }

    private string NextTitle(string? explicitTitle)
    {
        if (explicitTitle is not null)
            return explicitTitle;
        return $"#{++_tabSequence}";
    }

    private static string? NormalizeTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var trimmed = raw.Trim();
        return trimmed.Length > MaxTitleLength ? trimmed[..MaxTitleLength] : trimmed;
    }
}
