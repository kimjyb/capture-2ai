namespace Capture2AI.Services;

/// <summary>モデルがサポートする推論強度の選択肢（プロバイダーから動的取得）。</summary>
public sealed record ReasoningEffortOption(string Value, string? Description = null);

/// <summary>
/// AI プロバイダーから動的に取得したモデル情報（対応推論強度・既定値を含む）。
/// 新しいモデルや推論強度が追加されても、コード変更なしで UI に反映できる。
/// </summary>
public sealed record AiModelInfo(
    string Id,
    string? DisplayName = null,
    bool IsDefault = false,
    string? DefaultReasoningEffort = null,
    IReadOnlyList<ReasoningEffortOption>? SupportedReasoningEfforts = null)
{
    public IReadOnlyList<ReasoningEffortOption> Efforts => SupportedReasoningEfforts ?? [];

    public string Label => string.IsNullOrWhiteSpace(DisplayName) || string.Equals(DisplayName, Id, StringComparison.Ordinal)
        ? Id
        : $"{DisplayName} ({Id})";
}

/// <summary>プロバイダーが明示リストを返さない場合の汎用的な推論強度候補。</summary>
public static class StandardReasoningEfforts
{
    public static readonly IReadOnlyList<ReasoningEffortOption> CliDefault =
    [
        new("low"),
        new("medium"),
        new("high"),
        new("xhigh"),
        new("max"),
    ];

    public static readonly IReadOnlyList<ReasoningEffortOption> OpenAiCompatible =
    [
        new("none"),
        new("minimal"),
        new("low"),
        new("medium"),
        new("high"),
        new("xhigh"),
        new("max"),
    ];
}
