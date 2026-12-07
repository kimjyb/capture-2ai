namespace Capture2AI.Services;

public interface IImageThumbnailer
{
	/// <summary>
	/// PNG画像を maxWidth 幅以内に縮小したPNGを返す。
	/// 縮小不要・失敗時は null を返してよい（呼び出し側はフル画像にフォールバックする）。
	/// UIスレッドで同期待ちするとプラットフォームによりデッドロックするため非同期で公開する。
	/// </summary>
	Task<byte[]?> CreateThumbnailAsync(byte[] png, int maxWidth);
}
