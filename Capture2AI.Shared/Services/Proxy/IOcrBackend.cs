namespace Capture2AI.Services;

/// <summary>
/// OCR・翻訳・画像分析の接続先。失敗時は日本語メッセージの <see cref="OcrException"/> を投げる。
/// </summary>
public interface IOcrBackend
{
    Task<string> ExtractTextAsync(
        byte[] pngImage, string model, string? additionalPrompt = null,
        CancellationToken cancellationToken = default);

    Task<string> AnalyzeImageAsync(
        byte[] pngImage, string model, string? additionalPrompt = null,
        CancellationToken cancellationToken = default);

    /// <summary>翻訳に使うモデルは実装が選択する。</summary>
    Task<string> TranslateAsync(
        string text, string targetLanguageCode, CancellationToken cancellationToken = default);

    /// <summary>利用可能な画像入力対応モデルの一覧。</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 利用可能なモデルの詳細情報（表示名・対応する推論強度・既定推論強度を含む）。
    /// 未オーバーライドの実装は <see cref="ListModelsAsync"/> から最小情報を組み立てる。
    /// </summary>
    async Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
    {
        var ids = await ListModelsAsync(cancellationToken);
        return ids.Select(id => new AiModelInfo(id)).ToArray();
    }
}
