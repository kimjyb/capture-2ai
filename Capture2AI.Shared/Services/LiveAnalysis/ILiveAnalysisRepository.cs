namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// 随時分析のタブ設定および分析履歴をローカル DB（SQLite）と画像ストレージへ永続化するリポジトリ。
/// </summary>
public interface ILiveAnalysisRepository
{
    /// <summary>ローカル DB の初期化（スキーマ作成）を冪等に実行する。</summary>
    Task InitializeAsync(CancellationToken ct = default);

    /// <summary>保存されている全タブ設定を表示順で取得する。</summary>
    Task<IReadOnlyList<LiveAnalysisTabConfig>> GetTabsAsync(CancellationToken ct = default);

    /// <summary>タブ設定を新規作成または更新する。</summary>
    Task UpsertTabAsync(LiveAnalysisTabConfig tab, CancellationToken ct = default);

    /// <summary>タブおよび紐づく全履歴（DB レコード・画像ファイル）を削除する。</summary>
    Task DeleteTabAsync(string tabId, CancellationToken ct = default);

    /// <summary>
    /// 分析結果とキャプチャ画像をローカル DB・ファイルへ保存し、保存済みレコードを返す。
    /// </summary>
    Task<LiveAnalysisHistoryRecord> AddHistoryAsync(
        string tabId,
        string tabTitle,
        DateTimeOffset analyzedAtUtc,
        byte[] capturedPng,
        string promptUsed,
        string resultMarkdown,
        ScreenRegion region,
        string providerName,
        string modelName,
        string frameHash = "",
        CancellationToken ct = default);

    /// <summary>指定タブの分析履歴を新しい順で取得する。</summary>
    Task<IReadOnlyList<LiveAnalysisHistoryRecord>> GetHistoryByTabAsync(
        string tabId, int limit = 200, CancellationToken ct = default);

    /// <summary>タブごとの履歴件数マップを取得する。</summary>
    Task<IReadOnlyDictionary<string, int>> GetHistoryCountsByTabAsync(CancellationToken ct = default);

    /// <summary>タブごとの最新分析フレームハッシュ（ローカル変化検知ベースライン用）を取得する。</summary>
    Task<IReadOnlyDictionary<string, string>> GetLatestFrameHashesByTabAsync(CancellationToken ct = default);

    /// <summary>指定履歴レコード 1 件と対応画像ファイルを削除する。</summary>
    Task DeleteHistoryItemAsync(string historyId, CancellationToken ct = default);

    /// <summary>指定タブの分析履歴をすべて削除する。</summary>
    Task ClearTabHistoryAsync(string tabId, CancellationToken ct = default);

    /// <summary>履歴レコードのフル画像パスを返す。</summary>
    string? GetImagePath(LiveAnalysisHistoryRecord record);

    /// <summary>履歴レコードのサムネイル画像パスを返す。</summary>
    string? GetThumbPath(LiveAnalysisHistoryRecord record);
}
