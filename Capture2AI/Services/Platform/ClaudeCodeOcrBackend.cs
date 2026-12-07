using Capture2AI.Services.Providers;
using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Services.Platform;

/// <summary>
/// Claude Code CLI（<c>claude</c>）の <c>stream-json</c> ヘッドレスモードで OCR・画像分析・翻訳を実行するバックエンド。
/// </summary>
internal sealed class ClaudeCodeOcrBackend(SettingsService settings, IAppDataPaths paths) : IOcrBackend
{
    private const string NotFoundMessage =
        "Claude Code CLI（claude）が見つかりません。「アカウント / AI 接続」のインストール手順を確認してください。";

    private readonly SemaphoreSlim _operationGate = new(1, 1);

    public Task<string> ExtractTextAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => RunStreamTurnAsync(
            model, OcrPrompts.ExtractTextSystem, OcrPrompts.BuildExtractTextTask(additionalPrompt),
            pngImage, allowEmpty: true, cancellationToken);

    public Task<string> AnalyzeImageAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => RunStreamTurnAsync(
            model, OcrPrompts.AnalyzeImageSystem, OcrPrompts.BuildAnalyzeImageTask(additionalPrompt),
            pngImage, allowEmpty: false, cancellationToken);

    public async Task<string> TranslateAsync(
        string text, string targetLanguageCode, CancellationToken cancellationToken = default)
    {
        var answer = await RunStreamTurnAsync(
            settings.ClaudeCodeModel, OcrPrompts.BuildTranslateSystem(targetLanguageCode), text,
            pngImage: null, allowEmpty: false, cancellationToken);
        return !string.IsNullOrWhiteSpace(answer)
            ? answer
            : throw new OcrException("Claude Code から翻訳結果を取得できませんでした。");
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => (await ListModelInfosAsync(cancellationToken)).Select(m => m.Id).ToArray();

    public async Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
    {
        var status = await CheckAuthStatusAsync(cancellationToken);
        if (!status.LoggedIn)
            throw new OcrUnavailableException("Claude Code にサインインしていません。ターミナルで `claude auth login` を実行してください。");

        IReadOnlyList<string> aliases = ClaudeCodeCliProtocol.DefaultModels;
        IReadOnlyList<ReasoningEffortOption> efforts = StandardReasoningEfforts.CliDefault;
        try
        {
            var help = await RunClaudeAsync(["--help"], stdinText: null, TimeSpan.FromSeconds(15), cancellationToken);
            var helpText = $"{help.Stdout}\n{help.Stderr}";
            aliases = ClaudeCodeCliProtocol.ParseModelAliasesFromHelp(helpText);
            efforts = ClaudeCodeCliProtocol.ParseEffortsFromHelp(helpText);
        }
        catch (OcrException)
        {
            // --help 取得失敗時は既定候補へフォールバック
        }

        return aliases
            .Select(alias => new AiModelInfo(alias, SupportedReasoningEfforts: efforts))
            .ToArray();
    }

    public async Task<ClaudeAuthStatus> CheckAuthStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunClaudeAsync(["auth", "status"], stdinText: null, TimeSpan.FromSeconds(20), cancellationToken);
        return ClaudeCodeCliProtocol.ParseAuthStatus(result.Stdout);
    }

    private async Task<string> RunStreamTurnAsync(
        string model, string systemPrompt, string userText, byte[]? pngImage, bool allowEmpty,
        CancellationToken cancellationToken)
    {
        var args = ClaudeCodeCliProtocol.BuildRunArguments(systemPrompt, model, settings.ClaudeCodeReasoningEffort);
        var stdinLine = ClaudeCodeCliProtocol.BuildUserMessageLine(userText, pngImage);
        var result = await RunClaudeAsync(args, stdinLine, TimeSpan.FromMinutes(3), cancellationToken);

        var answer = ClaudeCodeCliProtocol.ParseStreamJsonOutput(result.Stdout, result.Stderr);
        if (!allowEmpty && string.IsNullOrWhiteSpace(answer))
            throw new OcrException("Claude Code から応答を取得できませんでした。");
        return answer;
    }

    private async Task<CliRunResult> RunClaudeAsync(
        IReadOnlyList<string> arguments, string? stdinText, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var workDir = Path.Combine(paths.AppDataDirectory, "claude");
            Directory.CreateDirectory(workDir);

            var startInfo = CliExecutableLocator.CreateStartInfo(
                commandName: "claude",
                extraWindowsDirs:
                [
                    Path.Combine(userProfile, ".local", "bin"),
                    Path.Combine(localData, "Programs", "Claude", "bin"),
                    Path.Combine(localData, "AnthropicClaude"),
                ],
                extraUnixDirs:
                [
                    Path.Combine(userProfile, ".claude", "local"),
                ],
                npmPackageRelativeJs: Path.Combine("node_modules", "@anthropic-ai", "claude-code", "cli.js"),
                notFoundMessage: NotFoundMessage,
                workingDirectory: workDir);

            foreach (var arg in arguments)
                startInfo.ArgumentList.Add(arg);

            return await CliExecutableLocator.RunAsync(startInfo, stdinText, timeout, "Claude Code", cancellationToken);
        }
        finally
        {
            _operationGate.Release();
        }
    }
}
