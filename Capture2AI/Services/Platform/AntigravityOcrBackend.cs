using Capture2AI.Services.Providers;
using Capture2AI.Shared.Abstractions;

namespace Capture2AI.Services.Platform;

/// <summary>
/// Google Antigravity CLI（<c>agy</c>）経由で OCR・画像分析・翻訳を実行するデスクトップ用バックエンド。
/// </summary>
internal sealed class AntigravityOcrBackend(SettingsService settings, IAppDataPaths paths) : IOcrBackend
{
    private const string NotFoundMessage =
        "Google Antigravity CLI（agy）が見つかりません。「アカウント / AI 接続」のインストール手順を確認してください。";

    private readonly SemaphoreSlim _operationGate = new(1, 1);

    public Task<string> ExtractTextAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => RunImageTurnAsync(
            model, OcrPrompts.ExtractTextSystem, OcrPrompts.BuildExtractTextTask(additionalPrompt),
            pngImage, allowEmpty: true, cancellationToken);

    public Task<string> AnalyzeImageAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => RunImageTurnAsync(
            model, OcrPrompts.AnalyzeImageSystem, OcrPrompts.BuildAnalyzeImageTask(additionalPrompt),
            pngImage, allowEmpty: false, cancellationToken);

    public async Task<string> TranslateAsync(
        string text, string targetLanguageCode, CancellationToken cancellationToken = default)
    {
        var prompt = AntigravityCliProtocol.BuildTextPrompt(OcrPrompts.BuildTranslateSystem(targetLanguageCode), text);
        var result = await RunAgyAsync(
            AntigravityCliProtocol.BuildRunArguments(
                prompt, settings.AntigravityModel, imageDirectory: null, settings.AntigravityReasoningEffort),
            workingDirectory: EnsureWorkRoot(),
            TimeSpan.FromMinutes(3),
            cancellationToken);

        var answer = AntigravityCliProtocol.ParseJsonResponse(result.Stdout, result.Stderr);
        return !string.IsNullOrWhiteSpace(answer)
            ? answer
            : throw new OcrException("Google Antigravity から翻訳結果を取得できませんでした。");
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => (await ListModelInfosAsync(cancellationToken)).Select(m => m.Id).ToArray();

    public async Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
    {
        var workRoot = EnsureWorkRoot();
        var result = await RunAgyAsync(["models"], workRoot, TimeSpan.FromSeconds(30), cancellationToken);
        if (result.ExitCode != 0)
        {
            var combined = $"{result.Stdout}\n{result.Stderr}";
            if (AntigravityCliProtocol.LooksLikeAuthError(combined))
                throw new OcrUnavailableException("Google Antigravity にサインインしていません。ターミナルで `agy` を起動してサインインしてください。");
            throw new OcrException("Google Antigravity のモデル一覧を取得できませんでした。");
        }

        IReadOnlyList<ReasoningEffortOption> efforts = StandardReasoningEfforts.CliDefault;
        try
        {
            var help = await RunAgyAsync(["--help"], workRoot, TimeSpan.FromSeconds(15), cancellationToken);
            efforts = AntigravityCliProtocol.ParseEffortsFromHelp($"{help.Stdout}\n{help.Stderr}");
        }
        catch (OcrException)
        {
            // --help 取得失敗時は既定候補へフォールバック
        }

        var models = AntigravityCliProtocol.ParseModelInfosOutput(result.Stdout, efforts);
        if (models.Count == 0)
            throw new OcrException("Google Antigravity で利用可能なモデルが見つかりませんでした。");
        return models;
    }

    public async Task<(bool Connected, int ModelCount)> CheckConnectionAsync(CancellationToken cancellationToken = default)
    {
        var models = await ListModelsAsync(cancellationToken);
        return (models.Count > 0, models.Count);
    }

    private async Task<string> RunImageTurnAsync(
        string model, string systemInstructions, string userTask, byte[] pngImage, bool allowEmpty,
        CancellationToken cancellationToken)
    {
        var turnDir = Path.Combine(EnsureWorkRoot(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(turnDir);
        try
        {
            var imagePath = Path.Combine(turnDir, "capture.png");
            await File.WriteAllBytesAsync(imagePath, pngImage, cancellationToken);

            var prompt = AntigravityCliProtocol.BuildImagePrompt(systemInstructions, userTask, imagePath);
            var args = AntigravityCliProtocol.BuildRunArguments(prompt, model, turnDir, settings.AntigravityReasoningEffort);
            var result = await RunAgyAsync(args, turnDir, TimeSpan.FromMinutes(3), cancellationToken);

            if (result.ExitCode != 0 && string.IsNullOrWhiteSpace(result.Stdout))
            {
                if (AntigravityCliProtocol.LooksLikeAuthError(result.Stderr))
                    throw new OcrUnavailableException("Google Antigravity にサインインしていません。ターミナルで `agy` を起動してサインインしてください。");
                throw new OcrException("Google Antigravity での処理に失敗しました。");
            }

            var answer = AntigravityCliProtocol.ParseJsonResponse(result.Stdout, result.Stderr);
            if (!allowEmpty && string.IsNullOrWhiteSpace(answer))
                throw new OcrException("Google Antigravity から応答を取得できませんでした。");
            return answer;
        }
        finally
        {
            try
            {
                if (Directory.Exists(turnDir))
                    Directory.Delete(turnDir, recursive: true);
            }
            catch
            {
                // 一時ファイルの削除失敗は主処理を妨げない
            }
        }
    }

    private async Task<CliRunResult> RunAgyAsync(
        IReadOnlyList<string> arguments, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken);
        try
        {
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var startInfo = CliExecutableLocator.CreateStartInfo(
                commandName: "agy",
                extraWindowsDirs:
                [
                    Path.Combine(localData, "Programs", "Antigravity", "bin"),
                    Path.Combine(userProfile, ".gemini", "antigravity", "bin"),
                ],
                extraUnixDirs:
                [
                    Path.Combine(userProfile, ".gemini", "antigravity", "bin"),
                ],
                npmPackageRelativeJs: null,
                notFoundMessage: NotFoundMessage,
                workingDirectory: workingDirectory);

            foreach (var arg in arguments)
                startInfo.ArgumentList.Add(arg);

            return await CliExecutableLocator.RunAsync(startInfo, stdinText: null, timeout, "Google Antigravity", cancellationToken);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private string EnsureWorkRoot()
    {
        var dir = Path.Combine(paths.AppDataDirectory, "antigravity");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
