using System.Globalization;
using Capture2AI.Shared.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// SQLite（Microsoft.Data.Sqlite）を用いた随時分析タブ・履歴のローカル DB リポジトリ。
/// DB ファイルは <c>{AppDataDirectory}/live-analysis/live_analysis.db</c> に配置し、
/// キャプチャ画像とサムネイルは同ディレクトリ配下の <c>images/</c>・<c>thumbs/</c> に保存する。
/// </summary>
public sealed class SqliteLiveAnalysisRepository : ILiveAnalysisRepository
{
    private const int ThumbnailWidth = 240;

    private static readonly object SqliteInitLock = new();
    private static bool _sqliteInitialized;

    private readonly IAppDataPaths _paths;
    private readonly IImageThumbnailer? _thumbnailer;
    private readonly ILogger<SqliteLiveAnalysisRepository> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _schemaReady;

    public SqliteLiveAnalysisRepository(
        IAppDataPaths paths,
        IImageThumbnailer? thumbnailer = null,
        ILogger<SqliteLiveAnalysisRepository>? logger = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _thumbnailer = thumbnailer;
        _log = logger ?? NullLogger<SqliteLiveAnalysisRepository>.Instance;
    }

    public string BaseDirectory => Path.Combine(_paths.AppDataDirectory, "live-analysis");
    public string DatabasePath => Path.Combine(BaseDirectory, "live_analysis.db");
    private string ImagesDir => Path.Combine(BaseDirectory, "images");
    private string ThumbsDir => Path.Combine(BaseDirectory, "thumbs");

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared,
        Pooling = false,
    }.ToString();

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.InitializeAsync cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.InitializeAsync failed (DbPath={DbPath}).", DatabasePath);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<LiveAnalysisTabConfig>> GetTabsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, title, sort_order, region_x, region_y, region_width, region_height,
                       prompt, min_interval_seconds, created_at_utc, updated_at_utc
                FROM analysis_tabs
                ORDER BY sort_order ASC, created_at_utc ASC;
                """;

            var result = new List<LiveAnalysisTabConfig>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                ScreenRegion? region = null;
                if (!reader.IsDBNull(3) && !reader.IsDBNull(4) && !reader.IsDBNull(5) && !reader.IsDBNull(6))
                {
                    var candidate = new ScreenRegion(
                        reader.GetInt32(3),
                        reader.GetInt32(4),
                        reader.GetInt32(5),
                        reader.GetInt32(6));
                    if (candidate.IsValid)
                        region = candidate;
                }

                result.Add(new LiveAnalysisTabConfig
                {
                    Id = reader.GetString(0),
                    Title = reader.GetString(1),
                    SortOrder = reader.GetInt32(2),
                    Region = region,
                    Prompt = reader.GetString(7),
                    MinIntervalSeconds = LiveAnalysisTabConfig.ClampInterval(reader.GetInt32(8)),
                    CreatedAtUtc = ParseTimestamp(reader.GetString(9)),
                    UpdatedAtUtc = ParseTimestamp(reader.GetString(10)),
                });
            }

            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetTabsAsync loaded {Count} tabs.", result.Count);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetTabsAsync cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.GetTabsAsync failed.");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertTabAsync(LiveAnalysisTabConfig tab, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tab);

        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO analysis_tabs (
                    id, title, sort_order, region_x, region_y, region_width, region_height,
                    prompt, min_interval_seconds, created_at_utc, updated_at_utc
                ) VALUES (
                    $id, $title, $sort_order, $rx, $ry, $rw, $rh,
                    $prompt, $interval, $created, $updated
                )
                ON CONFLICT(id) DO UPDATE SET
                    title = excluded.title,
                    sort_order = excluded.sort_order,
                    region_x = excluded.region_x,
                    region_y = excluded.region_y,
                    region_width = excluded.region_width,
                    region_height = excluded.region_height,
                    prompt = excluded.prompt,
                    min_interval_seconds = excluded.min_interval_seconds,
                    updated_at_utc = excluded.updated_at_utc;
                """;

            cmd.Parameters.AddWithValue("$id", tab.Id);
            cmd.Parameters.AddWithValue("$title", tab.Title);
            cmd.Parameters.AddWithValue("$sort_order", tab.SortOrder);
            cmd.Parameters.AddWithValue("$rx", tab.Region is { IsValid: true } r1 ? r1.X : DBNull.Value);
            cmd.Parameters.AddWithValue("$ry", tab.Region is { IsValid: true } r2 ? r2.Y : DBNull.Value);
            cmd.Parameters.AddWithValue("$rw", tab.Region is { IsValid: true } r3 ? r3.Width : DBNull.Value);
            cmd.Parameters.AddWithValue("$rh", tab.Region is { IsValid: true } r4 ? r4.Height : DBNull.Value);
            cmd.Parameters.AddWithValue("$prompt", tab.Prompt ?? string.Empty);
            cmd.Parameters.AddWithValue("$interval", LiveAnalysisTabConfig.ClampInterval(tab.MinIntervalSeconds));
            cmd.Parameters.AddWithValue("$created", tab.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$updated", tab.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));

            await cmd.ExecuteNonQueryAsync(ct);
            StageLog.System(_log, "SqliteLiveAnalysisRepository.UpsertTabAsync saved tab {TabId} ({Title}).", tab.Id, tab.Title);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.UpsertTabAsync cancelled for tab {TabId}.", tab.Id);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.UpsertTabAsync failed for tab {TabId}.", tab.Id);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteTabAsync(string tabId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tabId);

        List<(string? ImageFile, string? ThumbFile)> filesToDelete = [];
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);

            // 削除前に紐づく画像ファイル名を収集
            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT image_file_name, thumb_file_name FROM analysis_history WHERE tab_id = $tab_id;";
                sel.Parameters.AddWithValue("$tab_id", tabId);
                await using var reader = await sel.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    filesToDelete.Add((
                        reader.IsDBNull(0) ? null : reader.GetString(0),
                        reader.IsDBNull(1) ? null : reader.GetString(1)));
                }
            }

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            await using (var delHist = conn.CreateCommand())
            {
                delHist.Transaction = tx;
                delHist.CommandText = "DELETE FROM analysis_history WHERE tab_id = $tab_id;";
                delHist.Parameters.AddWithValue("$tab_id", tabId);
                await delHist.ExecuteNonQueryAsync(ct);
            }
            await using (var delTab = conn.CreateCommand())
            {
                delTab.Transaction = tx;
                delTab.CommandText = "DELETE FROM analysis_tabs WHERE id = $id;";
                delTab.Parameters.AddWithValue("$id", tabId);
                await delTab.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);

            StageLog.System(_log, "SqliteLiveAnalysisRepository.DeleteTabAsync deleted tab {TabId} and {FileCount} history images.",
                tabId, filesToDelete.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.DeleteTabAsync cancelled for tab {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.DeleteTabAsync failed for tab {TabId}.", tabId);
            throw;
        }
        finally
        {
            _gate.Release();
        }

        // DB コミット成功後に画像実体を削除
        foreach (var (imageFile, thumbFile) in filesToDelete)
            DeleteFilesBestEffort(imageFile, thumbFile);
    }

    public async Task<LiveAnalysisHistoryRecord> AddHistoryAsync(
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
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tabId);
        ArgumentNullException.ThrowIfNull(capturedPng);
        ArgumentNullException.ThrowIfNull(region);

        var id = Guid.NewGuid().ToString("N");
        var imageFileName = $"{id}.png";
        string? thumbFileName = null;

        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);

            // 1) キャプチャ画像をディスクへ保存
            Directory.CreateDirectory(ImagesDir);
            var fullImagePath = Path.Combine(ImagesDir, imageFileName);
            await File.WriteAllBytesAsync(fullImagePath, capturedPng, ct);

            // 2) サムネイル生成（失敗してもフル画像でフォールバック可能なので継続）
            if (_thumbnailer is not null)
            {
                try
                {
                    var thumb = await _thumbnailer.CreateThumbnailAsync(capturedPng, ThumbnailWidth);
                    if (thumb is { Length: > 0 })
                    {
                        Directory.CreateDirectory(ThumbsDir);
                        var candidateThumb = $"{id}.png";
                        await File.WriteAllBytesAsync(Path.Combine(ThumbsDir, candidateThumb), thumb, ct);
                        thumbFileName = candidateThumb;
                    }
                }
                catch (Exception ex)
                {
                    StageLog.Error(_log, ex, "Failed to create live analysis thumbnail for {HistoryId}.", id);
                    TryDeleteFile(Path.Combine(ThumbsDir, $"{id}.png"));
                    thumbFileName = null;
                }
            }

            // 3) SQLite へ保存（連番 seq_id を採番）
            await using var conn = await OpenConnectionAsync(ct);
            long nextSeqId;
            await using (var seqCmd = conn.CreateCommand())
            {
                seqCmd.CommandText = "SELECT COALESCE(MAX(seq_id), 0) + 1 FROM analysis_history;";
                nextSeqId = Convert.ToInt64(await seqCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            }

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO analysis_history (
                    seq_id, id, tab_id, tab_title, analyzed_at_utc, image_file_name, thumb_file_name,
                    prompt_used, result_markdown, region_x, region_y, region_width, region_height,
                    provider_name, model_name, frame_hash
                ) VALUES (
                    $seq_id, $id, $tab_id, $tab_title, $analyzed_at_utc, $image_file_name, $thumb_file_name,
                    $prompt_used, $result_markdown, $rx, $ry, $rw, $rh,
                    $provider_name, $model_name, $frame_hash
                );
                """;
            cmd.Parameters.AddWithValue("$seq_id", nextSeqId);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$tab_id", tabId);
            cmd.Parameters.AddWithValue("$tab_title", tabTitle ?? string.Empty);
            cmd.Parameters.AddWithValue("$analyzed_at_utc", analyzedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$image_file_name", imageFileName);
            cmd.Parameters.AddWithValue("$thumb_file_name", (object?)thumbFileName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$prompt_used", promptUsed ?? string.Empty);
            cmd.Parameters.AddWithValue("$result_markdown", resultMarkdown ?? string.Empty);
            cmd.Parameters.AddWithValue("$rx", region.X);
            cmd.Parameters.AddWithValue("$ry", region.Y);
            cmd.Parameters.AddWithValue("$rw", region.Width);
            cmd.Parameters.AddWithValue("$rh", region.Height);
            cmd.Parameters.AddWithValue("$provider_name", providerName ?? string.Empty);
            cmd.Parameters.AddWithValue("$model_name", modelName ?? string.Empty);
            cmd.Parameters.AddWithValue("$frame_hash", frameHash ?? string.Empty);

            await cmd.ExecuteNonQueryAsync(ct);

            var record = new LiveAnalysisHistoryRecord
            {
                SeqId = nextSeqId,
                Id = id,
                TabId = tabId,
                TabTitle = tabTitle ?? string.Empty,
                AnalyzedAtUtc = analyzedAtUtc,
                ImageFileName = imageFileName,
                ThumbFileName = thumbFileName,
                PromptUsed = promptUsed ?? string.Empty,
                ResultMarkdown = resultMarkdown ?? string.Empty,
                RegionX = region.X,
                RegionY = region.Y,
                RegionWidth = region.Width,
                RegionHeight = region.Height,
                ProviderName = providerName ?? string.Empty,
                ModelName = modelName ?? string.Empty,
                FrameHash = frameHash ?? string.Empty,
            };

            StageLog.System(_log,
                "SqliteLiveAnalysisRepository.AddHistoryAsync persisted record #{SeqId} ({HistoryId}) for tab {TabId} ({Bytes} bytes, markdown {Chars} chars).",
                nextSeqId, id, tabId, capturedPng.Length, record.ResultMarkdown.Length);
            return record;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            DeleteFilesBestEffort(imageFileName, thumbFileName);
            StageLog.System(_log, "SqliteLiveAnalysisRepository.AddHistoryAsync cancelled for tab {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            DeleteFilesBestEffort(imageFileName, thumbFileName);
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.AddHistoryAsync failed for tab {TabId}.", tabId);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<LiveAnalysisHistoryRecord>> GetHistoryByTabAsync(
        string tabId, int limit = 200, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tabId);
        var safeLimit = Math.Clamp(limit, 1, 2000);

        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT seq_id, id, tab_id, tab_title, analyzed_at_utc, image_file_name, thumb_file_name,
                       prompt_used, result_markdown, region_x, region_y, region_width, region_height,
                       provider_name, model_name, frame_hash
                FROM analysis_history
                WHERE tab_id = $tab_id
                ORDER BY analyzed_at_utc DESC, seq_id DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$tab_id", tabId);
            cmd.Parameters.AddWithValue("$limit", safeLimit);

            var list = new List<LiveAnalysisHistoryRecord>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new LiveAnalysisHistoryRecord
                {
                    SeqId = reader.GetInt64(0),
                    Id = reader.GetString(1),
                    TabId = reader.GetString(2),
                    TabTitle = reader.GetString(3),
                    AnalyzedAtUtc = ParseTimestamp(reader.GetString(4)),
                    ImageFileName = reader.GetString(5),
                    ThumbFileName = reader.IsDBNull(6) ? null : reader.GetString(6),
                    PromptUsed = reader.GetString(7),
                    ResultMarkdown = reader.GetString(8),
                    RegionX = reader.GetInt32(9),
                    RegionY = reader.GetInt32(10),
                    RegionWidth = reader.GetInt32(11),
                    RegionHeight = reader.GetInt32(12),
                    ProviderName = reader.GetString(13),
                    ModelName = reader.GetString(14),
                    FrameHash = reader.IsDBNull(15) ? string.Empty : reader.GetString(15),
                });
            }

            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetHistoryByTabAsync loaded {Count} items for tab {TabId}.",
                list.Count, tabId);
            return list;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetHistoryByTabAsync cancelled for tab {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.GetHistoryByTabAsync failed for tab {TabId}.", tabId);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, int>> GetHistoryCountsByTabAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT tab_id, COUNT(*) FROM analysis_history GROUP BY tab_id;";

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                counts[reader.GetString(0)] = reader.GetInt32(1);

            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetHistoryCountsByTabAsync returned counts for {TabCount} tabs.",
                counts.Count);
            return counts;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetHistoryCountsByTabAsync cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.GetHistoryCountsByTabAsync failed.");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, string>> GetLatestFrameHashesByTabAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT tab_id, frame_hash
                FROM analysis_history
                WHERE frame_hash <> ''
                ORDER BY analyzed_at_utc DESC, seq_id DESC;
                """;

            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var tabId = reader.GetString(0);
                if (!map.ContainsKey(tabId))
                    map[tabId] = reader.GetString(1);
            }

            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetLatestFrameHashesByTabAsync loaded hashes for {Count} tabs.",
                map.Count);
            return map;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.GetLatestFrameHashesByTabAsync cancelled.");
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.GetLatestFrameHashesByTabAsync failed.");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteHistoryItemAsync(string historyId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(historyId);

        string? imageFile = null;
        string? thumbFile = null;

        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);

            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT image_file_name, thumb_file_name FROM analysis_history WHERE id = $id;";
                sel.Parameters.AddWithValue("$id", historyId);
                await using var reader = await sel.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct))
                {
                    imageFile = reader.IsDBNull(0) ? null : reader.GetString(0);
                    thumbFile = reader.IsDBNull(1) ? null : reader.GetString(1);
                }
            }

            await using (var del = conn.CreateCommand())
            {
                del.CommandText = "DELETE FROM analysis_history WHERE id = $id;";
                del.Parameters.AddWithValue("$id", historyId);
                await del.ExecuteNonQueryAsync(ct);
            }

            StageLog.System(_log, "SqliteLiveAnalysisRepository.DeleteHistoryItemAsync deleted record {HistoryId}.", historyId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.DeleteHistoryItemAsync cancelled for {HistoryId}.", historyId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.DeleteHistoryItemAsync failed for {HistoryId}.", historyId);
            throw;
        }
        finally
        {
            _gate.Release();
        }

        DeleteFilesBestEffort(imageFile, thumbFile);
    }

    public async Task ClearTabHistoryAsync(string tabId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tabId);

        List<(string? ImageFile, string? ThumbFile)> files = [];
        await _gate.WaitAsync(ct);
        try
        {
            await EnsureSchemaLockedAsync(ct);
            await using var conn = await OpenConnectionAsync(ct);

            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = "SELECT image_file_name, thumb_file_name FROM analysis_history WHERE tab_id = $tab_id;";
                sel.Parameters.AddWithValue("$tab_id", tabId);
                await using var reader = await sel.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    files.Add((
                        reader.IsDBNull(0) ? null : reader.GetString(0),
                        reader.IsDBNull(1) ? null : reader.GetString(1)));
                }
            }

            await using (var del = conn.CreateCommand())
            {
                del.CommandText = "DELETE FROM analysis_history WHERE tab_id = $tab_id;";
                del.Parameters.AddWithValue("$tab_id", tabId);
                await del.ExecuteNonQueryAsync(ct);
            }

            StageLog.System(_log, "SqliteLiveAnalysisRepository.ClearTabHistoryAsync cleared {Count} records for tab {TabId}.",
                files.Count, tabId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StageLog.System(_log, "SqliteLiveAnalysisRepository.ClearTabHistoryAsync cancelled for tab {TabId}.", tabId);
            throw;
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.ClearTabHistoryAsync failed for tab {TabId}.", tabId);
            throw;
        }
        finally
        {
            _gate.Release();
        }

        foreach (var (imageFile, thumbFile) in files)
            DeleteFilesBestEffort(imageFile, thumbFile);
    }

    public string? GetImagePath(LiveAnalysisHistoryRecord record)
    {
        try
        {
            if (record is null || string.IsNullOrWhiteSpace(record.ImageFileName))
                return null;
            return Path.Combine(ImagesDir, Path.GetFileName(record.ImageFileName));
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.GetImagePath failed.");
            return null;
        }
    }

    public string? GetThumbPath(LiveAnalysisHistoryRecord record)
    {
        try
        {
            if (record is null || string.IsNullOrWhiteSpace(record.ThumbFileName))
                return null;
            return Path.Combine(ThumbsDir, Path.GetFileName(record.ThumbFileName));
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "SqliteLiveAnalysisRepository.GetThumbPath failed.");
            return null;
        }
    }

    // --- 内部ヘルパ（_gate 取得済み前提） ---

    private async Task EnsureSchemaLockedAsync(CancellationToken ct)
    {
        if (_schemaReady)
            return;

        EnsureSqliteProviderInitialized();
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(ImagesDir);
        Directory.CreateDirectory(ThumbsDir);

        await using var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA busy_timeout = 5000;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS analysis_tabs (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                region_x INTEGER NULL,
                region_y INTEGER NULL,
                region_width INTEGER NULL,
                region_height INTEGER NULL,
                prompt TEXT NOT NULL,
                min_interval_seconds INTEGER NOT NULL,
                created_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS analysis_history (
                seq_id INTEGER NOT NULL DEFAULT 0,
                id TEXT PRIMARY KEY,
                tab_id TEXT NOT NULL,
                tab_title TEXT NOT NULL,
                analyzed_at_utc TEXT NOT NULL,
                image_file_name TEXT NOT NULL,
                thumb_file_name TEXT NULL,
                prompt_used TEXT NOT NULL,
                result_markdown TEXT NOT NULL,
                region_x INTEGER NOT NULL,
                region_y INTEGER NOT NULL,
                region_width INTEGER NOT NULL,
                region_height INTEGER NOT NULL,
                provider_name TEXT NOT NULL DEFAULT '',
                model_name TEXT NOT NULL DEFAULT '',
                frame_hash TEXT NOT NULL DEFAULT '',
                FOREIGN KEY (tab_id) REFERENCES analysis_tabs(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_analysis_history_tab_time
                ON analysis_history (tab_id, analyzed_at_utc DESC);
            """;
        await cmd.ExecuteNonQueryAsync(ct);

        // 既存 DB 向け自動マイグレーション: seq_id / frame_hash 列が無い場合に追加してバックフィル
        await MigrateHistoryColumnsLockedAsync(conn, ct);

        _schemaReady = true;
        StageLog.System(_log, "SqliteLiveAnalysisRepository schema initialized at {DbPath}.", DatabasePath);
    }

    private async Task MigrateHistoryColumnsLockedAsync(SqliteConnection conn, CancellationToken ct)
    {
        try
        {
            var existingCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var pragma = conn.CreateCommand())
            {
                pragma.CommandText = "PRAGMA table_info(analysis_history);";
                await using var reader = await pragma.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    existingCols.Add(reader.GetString(1));
            }

            if (!existingCols.Contains("seq_id"))
            {
                await using var alter = conn.CreateCommand();
                alter.CommandText = """
                    ALTER TABLE analysis_history ADD COLUMN seq_id INTEGER NOT NULL DEFAULT 0;
                    UPDATE analysis_history SET seq_id = rowid WHERE seq_id = 0;
                    """;
                await alter.ExecuteNonQueryAsync(ct);
                StageLog.System(_log, "Migrated analysis_history: added seq_id column.");
            }

            if (!existingCols.Contains("frame_hash"))
            {
                await using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE analysis_history ADD COLUMN frame_hash TEXT NOT NULL DEFAULT '';";
                await alter.ExecuteNonQueryAsync(ct);
                StageLog.System(_log, "Migrated analysis_history: added frame_hash column.");
            }
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "MigrateHistoryColumnsLockedAsync failed.");
            throw;
        }
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        EnsureSqliteProviderInitialized();
        var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(ct);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        await pragma.ExecuteNonQueryAsync(ct);
        return conn;
    }

    private void EnsureSqliteProviderInitialized()
    {
        if (_sqliteInitialized)
            return;
        lock (SqliteInitLock)
        {
            if (_sqliteInitialized)
                return;
            try
            {
                SQLitePCL.Batteries_V2.Init();
                _sqliteInitialized = true;
                StageLog.System(_log, "SQLitePCL.Batteries_V2 initialized.");
            }
            catch (Exception ex)
            {
                StageLog.Error(_log, ex, "SQLitePCL.Batteries_V2.Init failed.");
                throw;
            }
        }
    }

    private static DateTimeOffset ParseTimestamp(string raw)
    {
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.UtcNow;
    }

    private void DeleteFilesBestEffort(string? imageFileName, string? thumbFileName)
    {
        if (!string.IsNullOrWhiteSpace(imageFileName))
            TryDeleteFile(Path.Combine(ImagesDir, Path.GetFileName(imageFileName)));
        if (!string.IsNullOrWhiteSpace(thumbFileName))
            TryDeleteFile(Path.Combine(ThumbsDir, Path.GetFileName(thumbFileName)));
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "Failed to delete live analysis file {Path}.", path);
        }
    }
}
