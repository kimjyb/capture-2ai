using Capture2AI.Editor.Core.Annotations;

namespace Capture2AI.Services;

/// <summary>範囲キャプチャ時の動作モード。</summary>
public enum RegionCaptureMode
{
	/// <summary>選択枠の下に注釈オブジェクトメニュー・オプションバー・確定/編集バーを表示する。</summary>
	Annotate = 0,
	/// <summary>ドラッグ終了と同時に即キャプチャし、画像をそのままクリップボードへコピーする。</summary>
	InstantCopy = 1,
}

public static class RegionCaptureModes
{
	public static string ToStorageValue(this RegionCaptureMode mode) => mode switch
	{
		RegionCaptureMode.InstantCopy => "instant_copy",
		_ => "annotate",
	};

	public static RegionCaptureMode Parse(string? value) => value?.Trim().ToLowerInvariant() switch
	{
		"instant_copy" => RegionCaptureMode.InstantCopy,
		_ => RegionCaptureMode.Annotate,
	};
}

/// <summary>
/// 範囲選択キャプチャの拡張結果。
/// オーバーレイ上で「編集」ボタンを押した場合は <see cref="OpenEditor"/> が true となり、
/// オーバーレイ上で追加した注釈（<see cref="Annotations"/>）を編集可能なまま画像エディタへ渡せる。
/// </summary>
public sealed record RegionCaptureResult(
	byte[] Png,
	bool OpenEditor = false,
	IReadOnlyList<Annotation>? Annotations = null);

public interface IScreenCaptureService
{
	/// <summary>
	/// 範囲選択キャプチャを実行し、PNG画像データを返す。
	/// ユーザーが選択をキャンセルした場合（またはタイムアウト時）は null を返す。
	/// </summary>
	Task<byte[]?> CaptureRegionAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// 範囲選択キャプチャを実行し、画像 PNG と編集画面遷移要求・注釈一覧を返す。
	/// 既定実装は <see cref="CaptureRegionAsync"/> に委譲する。
	/// </summary>
	async Task<RegionCaptureResult?> CaptureRegionWithOptionsAsync(CancellationToken cancellationToken = default)
	{
		var png = await CaptureRegionAsync(cancellationToken);
		return png is null ? null : new RegionCaptureResult(png);
	}

	/// <summary>
	/// 動作モード（注釈メニュー表示 / 直接クリップボードコピー）を指定して範囲選択キャプチャを実行する。
	/// 既定実装は <see cref="CaptureRegionWithOptionsAsync(CancellationToken)"/> に委譲する。
	/// </summary>
	Task<RegionCaptureResult?> CaptureRegionWithOptionsAsync(
		RegionCaptureMode mode, CancellationToken cancellationToken = default)
		=> CaptureRegionWithOptionsAsync(cancellationToken);

	/// <summary>
	/// 画面全体（マルチモニタ含む仮想スクリーン）をキャプチャして PNG を返す（#3）。
	/// 非対応プラットフォームでは null を返す。
	/// </summary>
	Task<byte[]?> CaptureFullScreenAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// 前面（アクティブ）ウィンドウの枠を自動検出してキャプチャし PNG を返す（#4）。
	/// 対象ウィンドウが取れない／非対応のときは null を返す。
	/// </summary>
	Task<byte[]?> CaptureForegroundWindowAsync(CancellationToken cancellationToken = default);
}
