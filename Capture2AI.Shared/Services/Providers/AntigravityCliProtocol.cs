using System.Text.Json;
using System.Text.RegularExpressions;

namespace Capture2AI.Services.Providers;

/// <summary>
/// Google Antigravity CLI（<c>agy</c>）の引数構築・出力パースロジック（UI/プロセス非依存で単体テスト可能）。
/// </summary>
public static partial class AntigravityCliProtocol
{
    public static IReadOnlyList<string> BuildRunArguments(
        string prompt, string? model, string? imageDirectory, string? reasoningEffort = null)
    {
        var args = new List<string>
        {
            "-p", prompt,
            "--output-format", "json",
            "--disable-slash-commands",
            "--print-timeout", "180s",
            // 間接プロンプトインジェクション対策: 端末制限サンドボックス＋読み取り専用 plan モードを強制し、
            // --dangerously-skip-permissions は決して渡さない（画像内テキストからの任意コマンド実行を防止）。
            "--sandbox",
            "--mode", "plan",
        };

        var safeModel = SanitizeCliOptionValue(model);
        if (safeModel is not null)
        {
            args.Add("--model");
            args.Add(safeModel);
        }

        var safeEffort = SanitizeCliOptionValue(reasoningEffort);
        if (safeEffort is not null)
        {
            args.Add("--effort");
            args.Add(safeEffort);
        }

        if (!string.IsNullOrWhiteSpace(imageDirectory))
        {
            args.Add("--add-dir");
            args.Add(imageDirectory);
        }

        return args;
    }

    /// <summary>CLI オプション値へのフラグ注入（先頭 '-' や空白・制御文字）を拒否する。</summary>
    public static string? SanitizeCliOptionValue(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        if (trimmed.StartsWith('-') || trimmed.Length > 128)
            throw new OcrException("AI 設定値（モデル名・推論強度）に不正な形式が含まれています。");
        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
                throw new OcrException("AI 設定値（モデル名・推論強度）に不正な文字が含まれています。");
        }
        return trimmed;
    }

    public static string BuildImagePrompt(string systemInstructions, string userTask, string imageFilePath)
        => $"{systemInstructions}\n\n" +
           $"画像ファイル `{imageFilePath}` を read_file ツールで読み込み、内容を確認して以下を実行してください。\n" +
           $"{userTask}\n" +
           "余計な前置きや説明は付けず、指示された結果だけを返してください。";

    public static string BuildTextPrompt(string systemInstructions, string inputText)
        => $"{systemInstructions}\n\n---\n{inputText}";

    /// <summary>
    /// <c>agy --help</c> の <c>--effort</c> 説明行（例: <c>(low|medium|high|xhigh|max)</c>）から対応推論強度を動的抽出する。
    /// </summary>
    public static IReadOnlyList<ReasoningEffortOption> ParseEffortsFromHelp(string? helpOutput)
    {
        if (!string.IsNullOrWhiteSpace(helpOutput))
        {
            var match = EffortHelpRegex().Match(helpOutput);
            if (match.Success)
            {
                var parsed = match.Groups[1].Value
                    .Split(['|', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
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
    /// <c>agy models</c> の標準出力（スピナー制御文字・ANSI シーケンス混在可）からモデル ID・表示名一覧を抽出する。
    /// </summary>
    public static IReadOnlyList<AiModelInfo> ParseModelInfosOutput(
        string stdout, IReadOnlyList<ReasoningEffortOption>? efforts = null)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return [];

        var effortList = efforts is { Count: > 0 } ? efforts : StandardReasoningEfforts.CliDefault;
        var cleaned = AnsiEscapeRegex().Replace(stdout, string.Empty);
        var models = new List<AiModelInfo>();
        foreach (var rawLine in cleaned.Split('\n'))
        {
            // キャリッジリターン区切りのスピナー描画があれば最後のセグメントのみ採用する
            var segment = rawLine.Contains('\r') ? rawLine[(rawLine.LastIndexOf('\r') + 1)..] : rawLine;
            var line = segment.Trim();
            if (line.Length == 0 || line.StartsWith("Fetching", StringComparison.OrdinalIgnoreCase))
                continue;

            var match = ModelIdLineRegex().Match(line);
            if (match.Success)
            {
                var id = match.Groups[1].Value;
                var display = match.Groups[2].Value.Trim();
                models.Add(new AiModelInfo(
                    Id: id,
                    DisplayName: string.IsNullOrEmpty(display) ? null : display,
                    SupportedReasoningEfforts: effortList));
            }
        }

        return models
            .GroupBy(m => m.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToArray();
    }

    /// <summary>
    /// <c>agy models</c> の標準出力（スピナー制御文字・ANSI シーケンス混在可）からモデル ID 一覧を抽出する。
    /// </summary>
    public static IReadOnlyList<string> ParseModelsOutput(string stdout)
        => ParseModelInfosOutput(stdout).Select(m => m.Id).ToArray();

    /// <summary>
    /// <c>agy -p ... --output-format json</c> の出力を解析して応答本文を返す。
    /// </summary>
    public static string ParseJsonResponse(string stdout, string? stderr = null)
    {
        var jsonText = ExtractJsonObject(stdout);
        if (jsonText is null)
        {
            var combined = $"{stdout}\n{stderr}";
            if (LooksLikeAuthError(combined))
                throw new OcrUnavailableException("Google Antigravity にサインインしていません。ターミナルで `agy` を起動してサインインしてください。");
            throw new OcrException("Google Antigravity の応答を解釈できませんでした。Antigravity CLI の状態を確認してください。");
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;

            if (root.TryGetProperty("status", out var statusProp)
                && statusProp.ValueKind == JsonValueKind.String
                && !string.Equals(statusProp.GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
            {
                var errMsg = root.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.String
                    ? errProp.GetString()
                    : null;
                if (LooksLikeAuthError(errMsg ?? stderr ?? ""))
                    throw new OcrUnavailableException("Google Antigravity の認証が必要です。ターミナルで `agy` にサインインしてください。");
                throw new OcrException(string.IsNullOrWhiteSpace(errMsg)
                    ? "Google Antigravity での処理に失敗しました。"
                    : $"Google Antigravity での処理に失敗しました（{errMsg}）。");
            }

            if (root.TryGetProperty("response", out var responseProp) && responseProp.ValueKind == JsonValueKind.String)
                return responseProp.GetString()?.Trim() ?? string.Empty;

            if (root.TryGetProperty("result", out var resultProp) && resultProp.ValueKind == JsonValueKind.String)
                return resultProp.GetString()?.Trim() ?? string.Empty;

            throw new OcrException("Google Antigravity の応答本文を取得できませんでした。");
        }
        catch (JsonException)
        {
            throw new OcrException("Google Antigravity の応答形式が正しくありません。Antigravity CLI のバージョンを確認してください。");
        }
    }

    public static bool LooksLikeAuthError(string text)
        => text.Contains("not logged in", StringComparison.OrdinalIgnoreCase)
           || text.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase)
           || text.Contains("authenticate", StringComparison.OrdinalIgnoreCase)
           || text.Contains("login required", StringComparison.OrdinalIgnoreCase)
           || text.Contains("sign in", StringComparison.OrdinalIgnoreCase);

    private static string? ExtractJsonObject(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return null;
        var trimmed = stdout.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start < 0 || end <= start)
            return null;
        return trimmed[start..(end + 1)];
    }

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"^([a-z0-9][a-z0-9._-]{2,})\s+(.+)$")]
    private static partial Regex ModelIdLineRegex();

    [GeneratedRegex(@"--effort\b[^\n]*\(([^)]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex EffortHelpRegex();
}
