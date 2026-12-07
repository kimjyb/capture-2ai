namespace Capture2AI.Web.Services;

/// <summary>ログファイル1件のメタ情報（内容は含めない）。</summary>
public sealed record LogFileEntry(string Name, long SizeBytes, DateTime ModifiedUtc);

/// <summary>
/// Serilog がローリング出力するログディレクトリを列挙し、admin 画面からのダウンロード要求を
/// <b>安全に</b>解決するサービス（Singleton）。Serilog のファイルシンクと同じディレクトリを指す。
///
/// セキュリティ:
///  - 列挙・ダウンロードとも対象はログディレクトリ直下の <c>*.log</c> のみ。
///  - ダウンロードのファイル名はパストラバーサル（<c>..</c>/絶対パス/ディレクトリ要素）を厳格に拒否し、
///    正規化後のフルパスがログディレクトリ直下であることを多層で確認する。
///  - 呼び出し側（エンドポイント/管理画面）が admin 認可を担保する前提（ここではパス安全性のみ担保）。
/// </summary>
public sealed class LogFileService(string directory, ILogger<LogFileService> logger)
{
    // 正規化済みの基準ディレクトリ（末尾セパレータ付き＝StartsWith 判定を厳密化）。
    private readonly string _dir = EnsureTrailingSeparator(Path.GetFullPath(directory));

    public string Directory => _dir;

    /// <summary>更新が新しい順にログファイルのメタ情報を返す。失敗時は空（一覧表示で落とさない）。</summary>
    public IReadOnlyList<LogFileEntry> List()
    {
        try
        {
            if (!System.IO.Directory.Exists(_dir))
                return [];
            return new DirectoryInfo(_dir)
                .EnumerateFiles("*.log", SearchOption.TopDirectoryOnly)
                .Where(f => f.LinkTarget is null && (f.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f => new LogFileEntry(f.Name, SafeLength(f), f.LastWriteTimeUtc))
                .ToList();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "failed to list log files in {Dir}", _dir);
            return [];
        }
    }

    /// <summary>
    /// 要求名を安全に解決して読み取り用ストリームを開く。許可は「ログディレクトリ直下の実在する .log」のみ。
    /// 不正名・別ディレクトリ・非 .log・不存在は <c>null</c>。Serilog が書き込み中の当日ファイルも共有読み取りで開く。
    /// </summary>
    public Stream? OpenForDownload(string? requestedName)
    {
        if (!TryResolve(requestedName, out var fullPath))
            return null;
        try
        {
            if (!File.Exists(fullPath))
                return null;
            // シンボリックリンク / リパースポイント経由の任意ファイル読み取りを拒否する。
            var info = new FileInfo(fullPath);
            if (info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                return null;
            // Serilog が掴んでいる当日ファイルでも読めるよう ReadWrite 共有で開く。
            return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "failed to open log file {Name} for download", Path.GetFileName(fullPath));
            return null;
        }
    }

    /// <summary>パス安全性の検証。許可時のみ <paramref name="fullPath"/> に正規化済み絶対パスを返す。</summary>
    private bool TryResolve(string? requestedName, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(requestedName))
            return false;
        // ディレクトリ要素を一切認めない（末端名のみを取り、元と完全一致しなければ拒否）。
        var name = Path.GetFileName(requestedName);
        if (name.Length == 0 || !string.Equals(name, requestedName, StringComparison.Ordinal))
            return false;
        if (!name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            return false;
        var resolved = Path.GetFullPath(Path.Combine(_dir, name));
        // 正規化後がログディレクトリ直下であることを厳密確認（多層防御）。
        if (!resolved.StartsWith(_dir, StringComparison.Ordinal))
            return false;
        fullPath = resolved;
        return true;
    }

    private long SafeLength(FileInfo f)
    {
        try { return f.Length; }
        catch { return 0; }
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
}
