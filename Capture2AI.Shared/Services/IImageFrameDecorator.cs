namespace Capture2AI.Services;

/// <summary>
/// PNG 画像に枠線（Border）またはドロップシャドウ（Shadow）を適用するプラットフォーム抽象。
/// 実描画ロジックは <see cref="CaptureFrameEffects"/>（純粋 C# BGRA32 実装）を共有し、
/// 各プラットフォーム実装は PNG デコード／エンコードのみを担う。
/// </summary>
public interface IImageFrameDecorator
{
	Task<byte[]> ApplyAsync(byte[] png, CaptureFrameOptions options, CancellationToken cancellationToken = default);
}
