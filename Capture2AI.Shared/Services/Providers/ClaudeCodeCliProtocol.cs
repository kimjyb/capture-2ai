using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Capture2AI.Services.Providers;

public sealed record ClaudeAuthStatus(bool LoggedIn, string? Email, string? SubscriptionType);

/// <summary>
/// Claude Code CLI（<c>claude</c>）の stream-json 入出力・引数構築・認証ステータス解析（UI/プロセス非依存）。
/// </summary>
public static partial class ClaudeCodeCliProtocol
{
    public static readonly IReadOnlyList<string> DefaultModels =
    [
        "sonnet",
        "opus",
        "haiku",
    ];

    public static IReadOnlyList<string> BuildRunArguments(
        string systemPrompt, string? model, string? reasoningEffort = null)
    {
        var args = new List<string>
        {
            "-p",
            "--input-format", "stream-json",
            "--output-format", "stream-json",
            "--verbose",
            "--no-session-persistence",
            "--tools", "",
            "--safe-mode",
            "--system-prompt", systemPrompt,
        };

        var safeModel = AntigravityCliProtocol.SanitizeCliOptionValue(model);
        if (safeModel is not null)
        {
            args.Add("--model");
            args.Add(safeModel);
        }

        var safeEffort = AntigravityCliProtocol.SanitizeCliOptionValue(reasoningEffort);
        if (safeEffort is not null)
        {
            args.Add("--effort");
            args.Add(safeEffort);
        }

        return args;
    }

    /// <summary>
    /// <c>claude --help</c> の <c>--effort</c> 説明（例: <c>(low, medium, high, xhigh, max)</c>）から対応推論強度を動的抽出する。
    /// </summary>
    public static IReadOnlyList<ReasoningEffortOption> ParseEffortsFromHelp(string? helpOutput)
    {
        if (!string.IsNullOrWhiteSpace(helpOutput))
        {
            var match = EffortHelpRegex().Match(helpOutput);
            if (match.Success)
            {
                var parsed = match.Groups[1].Value
                    .Split([',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(v => v.Length > 0 && v.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(v => new ReasoningEffortOption(v))
                    .ToArray();
                if (parsed.Length > 0)
                    return parsed;
            }
        }
        return StandardReasoningEfforts.CliDefault;
    }

    /// <summary>
    /// <c>claude --help</c> の <c>--model</c> 説明内にあるエイリアス例（例: <c>'fable', 'opus', or 'sonnet'</c>）を動的に取り込み、
    /// 既定エイリアスと結合する（新エイリアスが CLI に追加された際もコード変更なしで表示される）。
    /// </summary>
    public static IReadOnlyList<string> ParseModelAliasesFromHelp(string? helpOutput)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(helpOutput))
        {
            var section = ModelHelpRegex().Match(helpOutput);
            if (section.Success)
            {
                foreach (Match quote in SingleQuotedAliasRegex().Matches(section.Value))
                {
                    var alias = quote.Groups[1].Value.Trim();
                    if (alias.Length >= 2)
                        list.Add(alias);
                }
            }
        }
        list.AddRange(DefaultModels);
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string BuildUserMessageLine(string text, byte[]? pngImage = null)
    {
        object[] content = pngImage is null
            ? [new { type = "text", text }]
            :
            [
                new
                {
                    type = "image",
                    source = new
                    {
                        type = "base64",
                        media_type = "image/png",
                        data = Convert.ToBase64String(pngImage),
                    },
                },
                new { type = "text", text },
            ];

        return JsonSerializer.Serialize(new
        {
            type = "user",
            message = new
            {
                role = "user",
                content,
            },
        });
    }

    public static string ParseStreamJsonOutput(string stdout, string? stderr = null)
    {
        string? assistantFallback = null;
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            foreach (var rawLine in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith('{'))
                    continue;

                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); }
                catch (JsonException) { continue; }

                using (doc)
                {
                    var root = doc.RootElement;
                    var type = root.TryGetProperty("type", out var typeProp) ? typeProp.GetString() : null;

                    if (type == "assistant"
                        && root.TryGetProperty("message", out var msg)
                        && msg.TryGetProperty("content", out var blocks)
                        && blocks.ValueKind == JsonValueKind.Array)
                    {
                        var sb = new StringBuilder();
                        foreach (var block in blocks.EnumerateArray())
                        {
                            if (block.TryGetProperty("type", out var bType) && bType.GetString() == "text"
                                && block.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                            {
                                sb.Append(textProp.GetString());
                            }
                        }
                        if (sb.Length > 0)
                            assistantFallback = sb.ToString();
                    }
                    else if (type == "result")
                    {
                        var isError = root.TryGetProperty("is_error", out var errFlag)
                                      && errFlag.ValueKind == JsonValueKind.True;
                        var resultText = root.TryGetProperty("result", out var resProp) && resProp.ValueKind == JsonValueKind.String
                            ? resProp.GetString()
                            : null;

                        if (isError)
                        {
                            if (LooksLikeAuthError(resultText ?? stderr ?? ""))
                                throw new OcrUnavailableException("Claude Code にサインインしていません。`claude auth login` を実行してください。");
                            throw new OcrException(string.IsNullOrWhiteSpace(resultText)
                                ? "Claude Code で処理に失敗しました。"
                                : $"Claude Code で処理に失敗しました（{resultText.Trim()}）。");
                        }

                        return (resultText ?? assistantFallback ?? string.Empty).Trim();
                    }
                }
            }
        }

        if (assistantFallback is not null)
            return assistantFallback.Trim();

        if (LooksLikeAuthError($"{stdout}\n{stderr}"))
            throw new OcrUnavailableException("Claude Code にサインインしていません。`claude auth login` を実行してください。");

        throw new OcrException("Claude Code の応答を取得できませんでした。Claude Code CLI の状態を確認してください。");
    }

    public static ClaudeAuthStatus ParseAuthStatus(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return new(false, null, null);

        var trimmed = stdout.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start)
            return new(false, null, null);

        try
        {
            using var doc = JsonDocument.Parse(trimmed[start..(end + 1)]);
            var root = doc.RootElement;
            var loggedIn = root.TryGetProperty("loggedIn", out var li) && li.ValueKind == JsonValueKind.True;
            var email = root.TryGetProperty("email", out var em) && em.ValueKind == JsonValueKind.String ? em.GetString() : null;
            var plan = root.TryGetProperty("subscriptionType", out var sub) && sub.ValueKind == JsonValueKind.String ? sub.GetString() : null;
            return new(loggedIn, email, plan);
        }
        catch (JsonException)
        {
            return new(false, null, null);
        }
    }

    public static bool LooksLikeAuthError(string text)
        => text.Contains("not logged in", StringComparison.OrdinalIgnoreCase)
           || text.Contains("invalid api key", StringComparison.OrdinalIgnoreCase)
           || text.Contains("authentication", StringComparison.OrdinalIgnoreCase)
           || text.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
           || text.Contains("claude auth login", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"--effort\b[\s\S]{0,300}?\(([^)]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex EffortHelpRegex();

    [GeneratedRegex(@"--model\b[\s\S]{0,600}?(?=\r?\n\s{0,4}-|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ModelHelpRegex();

    [GeneratedRegex(@"'([a-z0-9][a-z0-9._-]*)'", RegexOptions.IgnoreCase)]
    private static partial Regex SingleQuotedAliasRegex();
}
