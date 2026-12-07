using System.Text.Json;
using Capture2AI.Shared.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

/// <summary>
/// キャプチャ・クリップボードの履歴を永続化するシングルトン。
/// インデックス(JSON)＋画像PNG＋サムネイルPNGをアプリデータ配下に保存し、最新200件に保つ。
/// クリップボード監視（バックグラウンド）とUIから同時アクセスされるため SemaphoreSlim で直列化する。
/// </summary>
public sealed class HistoryService(IImageThumbnailer thumbnailer, IAppDataPaths appDataPaths, ILogger<HistoryService>? logger = null)
{
	private const int MaxEntries = 200;
	private const int ThumbnailWidth = 160;

	private readonly ILogger<HistoryService> _log = logger ?? NullLogger<HistoryService>.Instance;

	private readonly SemaphoreSlim _gate = new(1, 1);
	private readonly List<HistoryEntry> _entries = []; // 新しい順（index 0 が最新）
	private bool _loaded;

	/// <summary>履歴が変化したとき発火（追加・削除・クリア）。ロック外で呼ばれる。</summary>
	public event EventHandler? Changed;

	private string HistoryDir => Path.Combine(appDataPaths.AppDataDirectory, "history");
	private string ImagesDir => Path.Combine(HistoryDir, "images");
	private string ThumbsDir => Path.Combine(HistoryDir, "thumbs");
	private string IndexPath => Path.Combine(HistoryDir, "index.json");

	public Task AddCaptureAsync(byte[] png, string? text, string? translatedText, CancellationToken ct = default) =>
		AddAsync(HistorySource.Capture, text, translatedText, png, ct);

	public Task AddClipboardTextAsync(string text, CancellationToken ct = default) =>
		AddAsync(HistorySource.ClipboardText, text, null, null, ct);

	public Task AddClipboardImageAsync(byte[] png, CancellationToken ct = default) =>
		AddAsync(HistorySource.ClipboardImage, null, null, png, ct);

	private async Task AddAsync(
		HistorySource source, string? text, string? translatedText, byte[]? png, CancellationToken ct)
	{
		var changed = false;
		await _gate.WaitAsync(ct);
		try
		{
			await EnsureLoadedLockedAsync();

			var id = Guid.NewGuid().ToString("N");
			string? imageFileName = null;
			string? thumbFileName = null;

			if (png is not null)
			{
				// 画像本体: 書き込みに成功した場合のみファイル名を確定する（実体の無い参照を残さない）
				try
				{
					Directory.CreateDirectory(ImagesDir);
					var imgName = $"{id}.png";
					await File.WriteAllBytesAsync(Path.Combine(ImagesDir, imgName), png, ct);
					imageFileName = imgName;
				}
				catch (Exception ex)
				{
					_log.LogWarning(ex, "Failed to write history image {File}", $"{id}.png");
					TryDelete(Path.Combine(ImagesDir, $"{id}.png"));
					imageFileName = null;
				}

				// サムネ: 画像本体が成功している場合のみ。失敗してもフル画像にフォールバックできるよう本体は残す
				if (imageFileName is not null)
				{
					try
					{
						var thumb = await thumbnailer.CreateThumbnailAsync(png, ThumbnailWidth);
						if (thumb is not null)
						{
							Directory.CreateDirectory(ThumbsDir);
							var thName = $"{id}.png";
							await File.WriteAllBytesAsync(Path.Combine(ThumbsDir, thName), thumb, ct);
							thumbFileName = thName;
						}
					}
					catch (Exception ex)
					{
						_log.LogWarning(ex, "Failed to write history thumbnail {File}", $"{id}.png");
						TryDelete(Path.Combine(ThumbsDir, $"{id}.png"));
						thumbFileName = null;
					}
				}
			}

			var entry = new HistoryEntry
			{
				Id = id,
				Timestamp = DateTimeOffset.UtcNow,
				Source = source,
				Text = text,
				TranslatedText = translatedText,
				ImageFileName = imageFileName,
				ThumbFileName = thumbFileName,
			};

			_entries.Insert(0, entry);
			TrimLocked();

			try
			{
				await SaveIndexLockedAsync(ct);
				changed = true;
			}
			catch (Exception ex)
			{
				// 保存失敗／キャンセル: メモリと書いたファイルを巻き戻し、index.json との乖離を防ぐ
				_log.LogWarning(ex, "Failed to save history index; rolling back added entry {Id}", entry.Id);
				_entries.Remove(entry);
				DeleteFiles(entry);
			}
		}
		catch (Exception ex)
		{
			// 監視がバックグラウンドで呼ぶため、ここでの失敗はUIに伝播させずログ相当で握り潰す
			_log.LogWarning(ex, "Failed to add history entry; swallowed to avoid disrupting background capture");
		}
		finally
		{
			_gate.Release();
		}
		// 実際に永続化できたときのみUIへ通知する
		if (changed)
			Changed?.Invoke(this, EventArgs.Empty);
	}

	public async Task<IReadOnlyList<HistoryEntry>> GetAllAsync(CancellationToken ct = default)
	{
		await _gate.WaitAsync(ct);
		try
		{
			await EnsureLoadedLockedAsync();
			return _entries.ToList();
		}
		finally
		{
			_gate.Release();
		}
	}

	public async Task RemoveAsync(string id, CancellationToken ct = default)
	{
		var changed = false;
		await _gate.WaitAsync(ct);
		try
		{
			await EnsureLoadedLockedAsync();
			var index = _entries.FindIndex(e => e.Id == id);
			if (index >= 0)
			{
				var entry = _entries[index];
				_entries.RemoveAt(index);
				try
				{
					await SaveIndexLockedAsync(ct); // 先に保存し、成功してから実体を削除
				}
				catch (Exception ex)
				{
					_log.LogWarning(ex, "Failed to save history index while removing entry {Id}; rolling back", id);
					_entries.Insert(index, entry); // 保存失敗時はメモリを巻き戻して呼び出し側へ通知
					throw;
				}
				DeleteFiles(entry);
				changed = true;
			}
		}
		finally
		{
			_gate.Release();
		}
		if (changed)
			Changed?.Invoke(this, EventArgs.Empty);
	}

	public async Task ClearAsync(CancellationToken ct = default)
	{
		await _gate.WaitAsync(ct);
		try
		{
			await EnsureLoadedLockedAsync();
			var removed = _entries.ToList();
			_entries.Clear();
			try
			{
				await SaveIndexLockedAsync(ct); // 先に保存し、成功してから実体を削除
			}
			catch (Exception ex)
			{
				_log.LogWarning(ex, "Failed to save history index while clearing; rolling back");
				_entries.AddRange(removed); // 保存失敗時はメモリを巻き戻して呼び出し側へ通知
				throw;
			}
			foreach (var entry in removed)
				DeleteFiles(entry);
		}
		finally
		{
			_gate.Release();
		}
		Changed?.Invoke(this, EventArgs.Empty);
	}

	public string? GetImagePath(HistoryEntry entry) =>
		entry.ImageFileName is null ? null : Path.Combine(ImagesDir, entry.ImageFileName);

	public string? GetThumbPath(HistoryEntry entry) =>
		entry.ThumbFileName is null ? null : Path.Combine(ThumbsDir, entry.ThumbFileName);

	// --- 以下は _gate 取得済み前提のプライベート操作 ---

	private async Task EnsureLoadedLockedAsync()
	{
		if (_loaded)
			return;
		_loaded = true;

		try
		{
			if (File.Exists(IndexPath))
			{
				await using var stream = File.OpenRead(IndexPath);
				var entries = await JsonSerializer.DeserializeAsync<List<HistoryEntry>>(stream);
				if (entries is not null)
					_entries.AddRange(entries);
			}
		}
		catch (Exception ex)
		{
			// 破損していたら空で開始する
			_log.LogError(ex, "History index is corrupt or unreadable; resetting to empty");
			_entries.Clear();
		}

		CleanUpOrphanFiles();
	}

	private void TrimLocked()
	{
		while (_entries.Count > MaxEntries)
		{
			var oldest = _entries[^1];
			_entries.RemoveAt(_entries.Count - 1);
			DeleteFiles(oldest);
		}
	}

	private async Task SaveIndexLockedAsync(CancellationToken ct)
	{
		Directory.CreateDirectory(HistoryDir);
		var temp = IndexPath + ".tmp";
		try
		{
			await using (var stream = File.Create(temp))
			{
				await JsonSerializer.SerializeAsync(stream, _entries, cancellationToken: ct);
			}
			// アトミック置換: 途中クラッシュで index.json が壊れるのを防ぐ
			File.Move(temp, IndexPath, overwrite: true);
		}
		catch (Exception ex)
		{
			_log.LogWarning(ex, "Failed to write history index file; discarding temp");
			TryDelete(temp); // 失敗・キャンセル時に書きかけの temp を残さない
			throw;
		}
	}

	private void DeleteFiles(HistoryEntry entry)
	{
		TryDelete(entry.ImageFileName is null ? null : Path.Combine(ImagesDir, entry.ImageFileName));
		TryDelete(entry.ThumbFileName is null ? null : Path.Combine(ThumbsDir, entry.ThumbFileName));
	}

	/// <summary>index に存在しない孤立PNG（クラッシュで index 更新前に残ったもの）を掃除する。</summary>
	private void CleanUpOrphanFiles()
	{
		var keep = new HashSet<string>();
		foreach (var e in _entries)
		{
			if (e.ImageFileName is not null) keep.Add(e.ImageFileName);
			if (e.ThumbFileName is not null) keep.Add(e.ThumbFileName);
		}

		foreach (var dir in new[] { ImagesDir, ThumbsDir })
		{
			try
			{
				if (!Directory.Exists(dir))
					continue;
				foreach (var file in Directory.EnumerateFiles(dir, "*.png"))
					if (!keep.Contains(Path.GetFileName(file)))
						TryDelete(file);
			}
			catch (Exception ex)
			{
				_log.LogWarning(ex, "Failed to clean up orphan history files");
			}
		}
	}

	private void TryDelete(string? path)
	{
		if (path is null)
			return;
		try
		{
			File.Delete(path);
		}
		catch (Exception ex)
		{
			_log.LogWarning(ex, "Failed to delete history file {File}", Path.GetFileName(path));
		}
	}
}
