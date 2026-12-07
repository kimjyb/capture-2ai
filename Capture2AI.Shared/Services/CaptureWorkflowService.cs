using System.Text;
using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Shared.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services;

public record CaptureOutcome(
	bool Success, string? Text, string? TranslatedText, string? ErrorMessage,
	bool Cancelled = false, bool ImageOnly = false, byte[]? CapturedPng = null, byte[]? RawCapturedPng = null,
	bool OpenEditor = false, IReadOnlyList<Annotation>? Annotations = null);

/// <summary>キャプチャの取得方法（#3 全画面 / #4 前面ウィンドウ を追加）。既定は従来の範囲選択。</summary>
public enum CaptureSource { Region, FullScreen, ForegroundWindow }

/// <summary>範囲キャプチャ → OCR →（自動翻訳）→ クリップボード格納 → 履歴保存 の流れを実行する。</summary>
public class CaptureWorkflowService(
	ITextClipboard textClipboard,
	IScreenCaptureService screenCapture,
	IClipboardMonitor clipboardMonitor,
	IImageClipboardService imageClipboard,
	IOcrBackend backend,
	IAuthStateService? auth,
	HistoryService history,
	SettingsService settings,
	ILogger<CaptureWorkflowService>? logger = null,
	CaptureAutoSaveService? autoSave = null,
	IImageFrameDecorator? frameDecorator = null)
{
	private readonly ILogger<CaptureWorkflowService> _log = logger ?? NullLogger<CaptureWorkflowService>.Instance;

	// Web プロキシの権限判定。デスクトップ版の接続先（Codex/Antigravity/Claude Code/Local LLM）は各プロバイダーが管理する。
	private string Model => auth is null ? settings.GetActiveDesktopModel() : settings.Model;

	private string? OcrGateError()
	{
		if (auth is null)
			return null;
		if (!auth.IsSignedIn)
			return "サインインが必要です。OCR・翻訳を使うにはログインしてください（設定ページ）。";
		if (auth.Entitlements?.OcrEnabled != true)
			return "この機能は現在ご利用いただけません（権限がありません）。";
		return null;
	}

	private bool TranslateAllowed() => auth is null || (auth.IsSignedIn && auth.Entitlements?.TranslateEnabled == true);

	public async Task<CaptureOutcome> RunAsync(
		Action<string> reportStatus, int delaySeconds, CancellationToken cancellationToken,
		CaptureSource source = CaptureSource.Region)
	{
		// キャプチャ自体はサインイン不要（画像の保存・編集まで誰でも使える）。
		// AI 接続の判定はキャプチャ後の OCR 分岐で評価する。

		// 遅延キャプチャ: 指定秒数をカウントダウンしてから範囲選択へ進む（待機中もキャンセル可能）
		for (var remaining = delaySeconds; remaining > 0; remaining--)
		{
			reportStatus($"{remaining} 秒後にキャプチャを開始します…");
			await Task.Delay(1000, cancellationToken);
		}

		reportStatus(source switch
		{
			CaptureSource.FullScreen => "画面全体をキャプチャしています…",
			CaptureSource.ForegroundWindow => "対象ウィンドウをクリックしてください（Esc でキャンセル）…",
			_ => "画面の範囲をマウスで選択してください…",
		});

		// Snipping Tool 経由でクリップボードに入る元画像を clipboard-image として二重登録しないよう抑制
		clipboardMonitor.PauseImageCapture();
		byte[]? png = null;
		var openEditor = false;
		IReadOnlyList<Annotation>? overlayAnnotations = null;
		try
		{
			if (source == CaptureSource.Region)
			{
				var regionResult = await screenCapture.CaptureRegionWithOptionsAsync(settings.RegionCaptureMode, cancellationToken);
				if (regionResult is not null)
				{
					png = regionResult.Png;
					openEditor = regionResult.OpenEditor;
					overlayAnnotations = regionResult.Annotations;
				}
			}
			else
			{
				png = source switch
				{
					CaptureSource.FullScreen => await screenCapture.CaptureFullScreenAsync(cancellationToken),
					CaptureSource.ForegroundWindow => await screenCapture.CaptureForegroundWindowAsync(cancellationToken),
					_ => await screenCapture.CaptureRegionAsync(cancellationToken),
				};
			}
		}
		catch (InvalidOperationException ex)
		{
			// 画面収録権限の不足やキャプチャツールの起動失敗などの想定内エラー
			return new(false, null, null, ex.Message);
		}
		finally
		{
			// 監視再開前にキャプチャ元画像を「既知」として登録し、Resume直後の二重登録窓を塞ぐ
			if (png is not null)
				clipboardMonitor.MarkImageSeen(png);
			clipboardMonitor.ResumeImageCapture();
		}
		if (png is null)
			return new(false, null, null, null, Cancelled: true);

		var rawPng = png;
		var outputPng = rawPng;
		IReadOnlyList<Annotation>? finalAnnotations = overlayAnnotations;
		if (frameDecorator is not null && settings.CaptureFrameAlwaysApply && settings.CaptureFrameMode != CaptureFrameMode.None)
		{
			var frameOptions = settings.GetCaptureFrameOptions();
			try
			{
				outputPng = await frameDecorator.ApplyAsync(rawPng, frameOptions, cancellationToken);
				var (ox, oy) = frameOptions.GetContentOffset();
				if (finalAnnotations is { Count: > 0 } && (ox != 0 || oy != 0))
				{
					finalAnnotations = finalAnnotations.Select(a =>
					{
						var cloned = a.Clone();
						cloned.Translate(ox, oy);
						return cloned;
					}).ToList();
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				_log.LogWarning(ex, "Capture frame decoration failed; continuing with raw image");
				outputPng = rawPng;
			}
		}

		// 指定フォルダへの自動保存はキャプチャ成立直後・OCR 分岐より前に行う。
		// ここに置くことで画面ボタン・ホットキー・トレイのどの経路から来ても必ず保存され、
		// OCR の成否や認証状態に左右されない。保存失敗はサービス側で握り潰される（キャプチャは続行）。
		if (autoSave is not null)
			await autoSave.TrySaveAsync(outputPng, DateTime.Now, cancellationToken);

		// オーバーレイの「編集」ボタンが押された場合は OCR を待たず即座に画像編集画面へ遷移する
		if (openEditor)
		{
			return new(
				true, null, null, null,
				ImageOnly: true,
				CapturedPng: outputPng,
				RawCapturedPng: rawPng,
				OpenEditor: true,
				Annotations: finalAnnotations);
		}

		// 次のいずれかなら、テキスト認識せず画像のみをクリップボード／履歴へ保存する:
		//  - 範囲選択以外（全画面・前面ウィンドウ）のキャプチャ＝自動OCRは行わない（#4）
		//  - 範囲選択モードが「直接コピー」（InstantCopy）＝ドラッグ直後に画像をクリップボードへコピー
		//  - 自動OCRがオフ
		//  - OCR の利用条件（サインイン＋権限）を満たさない（＝未サインインでもキャプチャは成立）
		if (source != CaptureSource.Region
			|| settings.RegionCaptureMode == RegionCaptureMode.InstantCopy
			|| !settings.AutoOcr
			|| OcrGateError() is not null)
			return await CaptureImageOnlyAsync(outputPng, rawPng, reportStatus, cancellationToken);

		reportStatus("テキストを認識中…");
		string text;
		try
		{
			// OCR 精度を最大に保つため、AI には枠線・影を付ける前の元画像を渡す
			text = SanitizeForClipboard(
				await backend.ExtractTextAsync(rawPng, Model, settings.AdditionalPrompt, cancellationToken));
		}
		catch (OcrUnavailableException ex)
		{
			var outcome = await CaptureImageOnlyAsync(outputPng, rawPng, reportStatus, cancellationToken);
			return outcome with { ErrorMessage = outcome.ErrorMessage ?? ex.Message };
		}
		catch (OcrException ex)
		{
			_log.LogWarning(ex, "OCR failed (model {Model}, image {Bytes} bytes)", Model, rawPng.Length);
			return new(false, null, null, ex.Message, CapturedPng: outputPng, RawCapturedPng: rawPng);
		}
		if (string.IsNullOrWhiteSpace(text))
			return new(false, null, null, "画像からテキストを検出できませんでした。", CapturedPng: outputPng, RawCapturedPng: rawPng);

		// クリップボードへは認識原文をコピー。コピー成功時のみ自己コピー除外を武装する
		// （失敗時に SuppressNextText が残留して後続の同一テキストを誤スキップするのを防ぐ）
		var clipboardError = await TryCopyToClipboardAsync(text);
		if (clipboardError is null)
			clipboardMonitor.SuppressNextText(text);

		string? translatedText = null;
		if (settings.AutoTranslate && TranslateAllowed())
		{
			reportStatus("翻訳中…");
			try
			{
				translatedText = await backend.TranslateAsync(text, settings.TargetLanguage, cancellationToken);
			}
			catch (OcrException ex)
			{
				// 翻訳失敗は致命としない。認識結果は確定済みなので原文のまま続行する
				_log.LogWarning(ex, "Translate failed (target {Target}); continuing with original text", settings.TargetLanguage);
			}
		}

		await history.AddCaptureAsync(outputPng, text, translatedText, cancellationToken);

		if (clipboardError is not null)
			return new(false, text, translatedText, clipboardError, CapturedPng: outputPng, RawCapturedPng: rawPng);
		return new(true, text, translatedText, null, CapturedPng: outputPng, RawCapturedPng: rawPng);
	}

	/// <summary>
	/// 既に手元にある PNG（例: エディタで編集した画像）に対して OCR を実行する。
	/// キャプチャは行わず、OCR→（自動翻訳）→クリップボード→履歴 の後段のみを再利用する（設計仕様 §9.4 / H1 修正）。
	/// </summary>
	public async Task<CaptureOutcome> OcrImageAsync(
		byte[] png, Action<string> reportStatus, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(png);

		var gate = OcrGateError();
		if (gate is not null)
			return new(false, null, null, gate, CapturedPng: png);

		reportStatus("テキストを認識中…");
		string text;
		try
		{
			text = SanitizeForClipboard(
				await backend.ExtractTextAsync(png, Model, settings.AdditionalPrompt, cancellationToken));
		}
		catch (OcrException ex)
		{
			_log.LogWarning(ex, "OCR failed (model {Model}, image {Bytes} bytes)", Model, png.Length);
			return new(false, null, null, ex.Message, CapturedPng: png);
		}
		if (string.IsNullOrWhiteSpace(text))
			return new(false, null, null, "画像からテキストを検出できませんでした。", CapturedPng: png);

		var clipboardError = await TryCopyToClipboardAsync(text);
		if (clipboardError is null)
			clipboardMonitor.SuppressNextText(text);

		string? translatedText = null;
		if (settings.AutoTranslate && TranslateAllowed())
		{
			reportStatus("翻訳中…");
			try
			{
				translatedText = await backend.TranslateAsync(text, settings.TargetLanguage, cancellationToken);
			}
			catch (OcrException ex)
			{
				// 翻訳失敗は致命としない
				_log.LogWarning(ex, "Translate failed (target {Target}); continuing with original text", settings.TargetLanguage);
			}
		}

		await history.AddCaptureAsync(png, text, translatedText, cancellationToken);

		if (clipboardError is not null)
			return new(false, text, translatedText, clipboardError, CapturedPng: png);
		return new(true, text, translatedText, null, CapturedPng: png);
	}

	/// <summary>
	/// 画像を AI で詳しく分析し、Markdown テキストをクリップボードへコピーする。
	/// OCR/翻訳とは独立した機能で、履歴には保存しない。成功時 outcome.Text に Markdown を載せて返す。
	/// </summary>
	public async Task<CaptureOutcome> AnalyzeImageToClipboardAsync(
		byte[] png, Action<string> reportStatus, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(png);

		var gate = OcrGateError();
		if (gate is not null)
			return new(false, null, null, gate, CapturedPng: png);

		reportStatus("AIが画像を分析中…");
		string markdown;
		try
		{
			markdown = SanitizeForClipboard(
				await backend.AnalyzeImageAsync(png, Model, settings.AdditionalPrompt, cancellationToken));
		}
		catch (OcrException ex)
		{
			return new(false, null, null, ex.Message, CapturedPng: png);
		}
		if (string.IsNullOrWhiteSpace(markdown))
			return new(false, null, null, "分析結果を取得できませんでした。", CapturedPng: png);

		var clipboardError = await TryCopyToClipboardAsync(markdown);
		if (clipboardError is null)
			clipboardMonitor.SuppressNextText(markdown);

		if (clipboardError is not null)
			return new(false, markdown, null, clipboardError, CapturedPng: png);
		return new(true, markdown, null, null, CapturedPng: png);
	}

	// OCRを行わない場合のキャプチャ。画像をクリップボードへコピーし、履歴へ画像のみ保存する
	private async Task<CaptureOutcome> CaptureImageOnlyAsync(
		byte[] outputPng, byte[] rawPng, Action<string> reportStatus, CancellationToken cancellationToken)
	{
		reportStatus("画像をクリップボードにコピー中…");

		// 自分でコピーする画像を監視が履歴へ二重登録しないよう抑制する
		// （監視は画像を再エンコードして読むため MarkImageSeen だけでは不十分。一定時間 Pause する）
		clipboardMonitor.MarkImageSeen(outputPng);
		clipboardMonitor.PauseImageCapture();
		string? clipboardError = null;
		try
		{
			if (!await imageClipboard.SetImageAsync(outputPng))
				clipboardError = "画像のクリップボードへのコピーに失敗しました。";
		}
		finally
		{
			ResumeImageCaptureSoon();
		}

		await history.AddCaptureAsync(outputPng, null, null, cancellationToken);

		return clipboardError is not null
			? new(false, null, null, clipboardError, ImageOnly: true, CapturedPng: outputPng, RawCapturedPng: rawPng)
			: new(true, null, null, null, ImageOnly: true, CapturedPng: outputPng, RawCapturedPng: rawPng);
	}

	// 監視が変化を検知し終える猶予（Macは1秒間隔ポーリング）を与えてから画像監視を再開する
	private void ResumeImageCaptureSoon() =>
		_ = Task.Run(async () =>
		{
			try { await Task.Delay(2000); }
			catch (Exception ex) { _log.LogWarning(ex, "Deferred image-capture resume delay failed"); }
			finally { clipboardMonitor.ResumeImageCapture(); }
		});

	private async Task<string?> TryCopyToClipboardAsync(string text)
	{
		try
		{
			await textClipboard.SetTextAsync(text);
			return null;
		}
		catch (Exception ex)
		{
			_log.LogWarning(ex, "Clipboard text copy failed");
			return $"クリップボードへのコピーに失敗しました: {ex.Message}";
		}
	}

	/// <summary>
	/// 改行・タブ以外の制御文字と双方向制御文字（RTL override等）を除去する。
	/// ターミナルへのペースト時のエスケープシーケンス解釈や表示偽装を防ぐ。
	/// </summary>
	private static string SanitizeForClipboard(string text)
	{
		var builder = new StringBuilder(text.Length);
		foreach (var c in text)
		{
			if (c is '\n' or '\r' or '\t')
			{
				builder.Append(c);
				continue;
			}
			if (char.IsControl(c)
				|| c is '\u061C' or '\u200E' or '\u200F'
				|| c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))
				continue;
			builder.Append(c);
		}
		return builder.ToString();
	}
}
