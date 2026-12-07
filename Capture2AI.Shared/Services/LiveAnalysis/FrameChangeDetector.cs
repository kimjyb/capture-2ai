using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// 連続キャプチャされた 2 つの BGRA32 フレーム間の視覚的変化をローカルのみで判定する。
/// 変化がない場合は AI を一切呼び出さずにスキップできるよう、高速ハッシュ比較とピクセル差分比較の 2 段階で判定する。
/// </summary>
public sealed class FrameChangeDetector(ILogger<FrameChangeDetector>? logger = null)
{
    /// <summary>1 ピクセルあたり RGB 差分合計がこの値以上なら「変化ピクセル」とみなす。</summary>
    public const int DefaultPerPixelChannelDelta = 24;

    /// <summary>全ピクセルに対する変化ピクセル割合の既定しきい値（0.05%）。</summary>
    public const double DefaultMinChangedRatio = 0.0005;

    private readonly ILogger<FrameChangeDetector> _log = logger ?? NullLogger<FrameChangeDetector>.Instance;

    /// <summary>BGRA32 フレームの SHA-256 ハッシュ（16進文字列）を計算する。</summary>
    public string ComputeFrameHash(RegionPixelSnapshot snapshot)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            var byteCount = snapshot.Width * snapshot.Height * 4;
            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(snapshot.BgraPixels.AsSpan(0, byteCount), hash);
            return Convert.ToHexString(hash);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "FrameChangeDetector.ComputeFrameHash failed.");
            return string.Empty;
        }
    }

    /// <summary>
    /// 前回フレーム（または前回ハッシュ）と今回フレームを比較し、ローカルでの変化判定結果を返す。
    /// </summary>
    public FrameChangeEvaluation EvaluateChange(
        RegionPixelSnapshot? previous,
        RegionPixelSnapshot current,
        string? previousFrameHash = null,
        int perPixelChannelDelta = DefaultPerPixelChannelDelta,
        double minChangedRatio = DefaultMinChangedRatio)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(current);

            var currentHash = ComputeFrameHash(current);
            var totalPixels = current.Width * current.Height;

            // 高速パス 1: 前回ハッシュと完全一致（アプリ再起動直後でもローカル判定で AI スキップ可能）
            if (!string.IsNullOrEmpty(previousFrameHash)
                && !string.IsNullOrEmpty(currentHash)
                && string.Equals(previousFrameHash, currentHash, StringComparison.Ordinal))
            {
                return new FrameChangeEvaluation(false, 0.0, 0, totalPixels, currentHash);
            }

            if (previous is null)
            {
                StageLog.System(_log, "FrameChangeDetector: no previous pixel snapshot ({W}x{H}).",
                    current.Width, current.Height);
                return new FrameChangeEvaluation(true, 1.0, totalPixels, totalPixels, currentHash);
            }

            if (previous.Width != current.Width || previous.Height != current.Height)
            {
                StageLog.System(_log, "FrameChangeDetector: frame dimensions changed ({PW}x{PH} -> {CW}x{CH}).",
                    previous.Width, previous.Height, current.Width, current.Height);
                return new FrameChangeEvaluation(true, 1.0, totalPixels, totalPixels, currentHash);
            }

            var byteCount = totalPixels * 4;
            var prevSpan = previous.BgraPixels.AsSpan(0, byteCount);
            var currSpan = current.BgraPixels.AsSpan(0, byteCount);

            // 高速パス 2: 生バイト列が完全一致なら即座に変化なし（SIMD 最適化された SequenceEqual）
            if (prevSpan.SequenceEqual(currSpan))
                return new FrameChangeEvaluation(false, 0.0, 0, totalPixels, currentHash);

            // 大領域でも高速に判定するため、極端に大きい場合は間引きサンプリングしつつ比率を評価する
            var pixelStride = totalPixels > 500_000 ? 2 : 1;
            var sampledPixels = 0;
            var changedPixels = 0;

            for (var p = 0; p < totalPixels; p += pixelStride)
            {
                sampledPixels++;
                var idx = p * 4;
                var delta = Math.Abs(prevSpan[idx] - currSpan[idx])
                          + Math.Abs(prevSpan[idx + 1] - currSpan[idx + 1])
                          + Math.Abs(prevSpan[idx + 2] - currSpan[idx + 2]);
                if (delta >= perPixelChannelDelta)
                    changedPixels++;
            }

            if (sampledPixels == 0)
                return new FrameChangeEvaluation(false, 0.0, 0, 0, currentHash);

            var ratio = (double)changedPixels / sampledPixels;
            var minChangedPixels = Math.Clamp((int)Math.Ceiling(sampledPixels * minChangedRatio), 1, 16);
            var changed = changedPixels >= minChangedPixels && ratio >= minChangedRatio;

            if (changed)
            {
                StageLog.System(_log,
                    "FrameChangeDetector: local change detected (changed={Changed}/{Sampled}, ratio={Ratio:P3}).",
                    changedPixels, sampledPixels, ratio);
            }

            return new FrameChangeEvaluation(changed, ratio, changedPixels, sampledPixels, currentHash);
        }
        catch (Exception ex)
        {
            StageLog.Error(_log, ex, "FrameChangeDetector.EvaluateChange failed.");
            return new FrameChangeEvaluation(false, 0.0, 0, 0, string.Empty);
        }
    }

    /// <summary>
    /// 前回フレームと今回フレームを比較し、有意な変化があるか返す。
    /// </summary>
    public bool HasSignificantChange(
        RegionPixelSnapshot? previous,
        RegionPixelSnapshot current,
        int perPixelChannelDelta = DefaultPerPixelChannelDelta,
        double minChangedRatio = DefaultMinChangedRatio)
        => EvaluateChange(previous, current, null, perPixelChannelDelta, minChangedRatio).HasChanged;
}
