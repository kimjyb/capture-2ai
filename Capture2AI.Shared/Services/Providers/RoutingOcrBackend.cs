namespace Capture2AI.Services.Providers;

/// <summary>
/// <see cref="SettingsService.DesktopAiProvider"/> に応じて実際の <see cref="IOcrBackend"/> へ動的にルーティングする。
/// </summary>
public sealed class RoutingOcrBackend(
    SettingsService settings,
    IReadOnlyDictionary<AiProvider, IOcrBackend> backends) : IOcrBackend
{
    private IOcrBackend ActiveBackend
        => backends.TryGetValue(settings.DesktopAiProvider, out var backend)
            ? backend
            : throw new OcrUnavailableException($"AI プロバイダー（{settings.DesktopAiProvider.DisplayName()}）は利用できません。");

    public Task<string> ExtractTextAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => ActiveBackend.ExtractTextAsync(pngImage, model, additionalPrompt, cancellationToken);

    public Task<string> AnalyzeImageAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => ActiveBackend.AnalyzeImageAsync(pngImage, model, additionalPrompt, cancellationToken);

    public Task<string> TranslateAsync(
        string text, string targetLanguageCode, CancellationToken cancellationToken = default)
        => ActiveBackend.TranslateAsync(text, targetLanguageCode, cancellationToken);

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => ActiveBackend.ListModelsAsync(cancellationToken);

    public Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
        => ActiveBackend.ListModelInfosAsync(cancellationToken);
}
