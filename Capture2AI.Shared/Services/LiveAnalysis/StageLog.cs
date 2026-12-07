using Microsoft.Extensions.Logging;

namespace Capture2AI.Services.LiveAnalysis;

/// <summary>
/// 開発ステージ（DEBUG）では詳細なシステムログを出力し、正式版（Release）ではエラーログのみを出力する補助クラス。
/// </summary>
public static class StageLog
{
#if DEBUG
    public const bool DefaultIsDevelopmentStage = true;
#else
    public const bool DefaultIsDevelopmentStage = false;
#endif

    // AsyncLocal にすることで並列テスト間でのオーバーライド競合を防ぐ。
    private static readonly AsyncLocal<bool?> DevelopmentStageOverride = new();

    /// <summary>現在が開発ステージ（システムログ出力対象）かどうか。</summary>
    public static bool IsDevelopmentStage
    {
        get => DevelopmentStageOverride.Value ?? DefaultIsDevelopmentStage;
        set => DevelopmentStageOverride.Value = value;
    }

    /// <summary>テスト用オーバーライドを既定（ビルド構成準拠）へ戻す。</summary>
    public static void ResetDefault() => DevelopmentStageOverride.Value = null;

    /// <summary>
    /// 開発ステージ段階でのみシステムログ（Information）を出力する。正式版（Release）では何もしない。
    /// </summary>
    public static void System(ILogger logger, string message, params object?[] args)
    {
        if (!IsDevelopmentStage)
            return;

        try
        {
            logger.LogInformation("[System] " + message, args);
        }
        catch
        {
            // ロギング失敗で呼び出し元の処理を止めない
        }
    }

    /// <summary>
    /// 例外エラーログを出力する。開発ステージ・正式版の両方で常に出力する。
    /// </summary>
    public static void Error(ILogger logger, Exception ex, string message, params object?[] args)
    {
        try
        {
            logger.LogError(ex, message, args);
        }
        catch
        {
            // ロギング失敗で呼び出し元の処理を止めない
        }
    }

    /// <summary>
    /// メッセージのみのエラーログを出力する。開発ステージ・正式版の両方で常に出力する。
    /// </summary>
    public static void Error(ILogger logger, string message, params object?[] args)
    {
        try
        {
            logger.LogError(message, args);
        }
        catch
        {
            // ロギング失敗で呼び出し元の処理を止めない
        }
    }
}
