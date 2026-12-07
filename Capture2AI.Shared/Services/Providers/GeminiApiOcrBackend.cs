using System.Net;
using System.Text;
using System.Text.Json;

namespace Capture2AI.Services.Providers;

/// <summary>
/// Google Gemini REST API へ API キー（x-goog-api-key ヘッダー）で直接接続するバックエンド。
/// </summary>
public sealed class GeminiApiOcrBackend(HttpClient httpClient, SettingsService settings) : IOcrBackend
{
    public static readonly string[] DefaultModels =
    [
        "gemini-2.5-flash",
        "gemini-2.5-pro",
        "gemini-2.5-flash-lite",
        "gemini-2.0-flash",
    ];

    public async Task<string> ExtractTextAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => await SendVisionRequestAsync(
            model, OcrPrompts.ExtractTextSystem, OcrPrompts.BuildExtractTextTask(additionalPrompt),
            pngImage, allowEmpty: true, cancellationToken);

    public async Task<string> AnalyzeImageAsync(
        byte[] pngImage, string model, string? additionalPrompt = null, CancellationToken cancellationToken = default)
        => await SendVisionRequestAsync(
            model, OcrPrompts.AnalyzeImageSystem, OcrPrompts.BuildAnalyzeImageTask(additionalPrompt),
            pngImage, allowEmpty: false, cancellationToken);

    public async Task<string> TranslateAsync(
        string text, string targetLanguageCode, CancellationToken cancellationToken = default)
    {
        var selectedModel = ResolveModel(settings.GeminiApiModel);
        var payload = BuildGenerateContentPayload(
            OcrPrompts.BuildTranslateSystem(targetLanguageCode),
            [new { text }],
            settings.GeminiApiReasoningEffort);
        var result = await PostGenerateContentAsync(selectedModel, payload, cancellationToken);
        return !string.IsNullOrWhiteSpace(result)
            ? result
            : throw new OcrException("Gemini API から翻訳結果を取得できませんでした。");
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => (await ListModelInfosAsync(cancellationToken)).Select(m => m.Id).ToArray();

    public async Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
    {
        var baseUri = ParseBaseUrl(settings.GeminiApiBaseUrl);
        var apiKey = await RequireApiKeyAsync();
        var endpoint = BuildModelsEndpoint(baseUri);

        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.Add("x-goog-api-key", apiKey);

        HttpResponseMessage resp;
        try
        {
            resp = await httpClient.SendAsync(req, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new OcrUnavailableException(
                $"Gemini API（{baseUri.Host}）に接続できません。ネットワークと URL を確認してください。");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OcrException("Gemini API のモデル一覧取得がタイムアウトしました。");
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (!resp.IsSuccessStatusCode)
                throw MapHttpError(resp.StatusCode, body, "モデル一覧の取得");

            var parsed = ParseModelsJson(body);
            return parsed.Count > 0
                ? parsed
                : DefaultModels.Select(id => new AiModelInfo(id, SupportedReasoningEfforts: StandardReasoningEfforts.CliDefault)).ToArray();
        }
    }

    private async Task<string> SendVisionRequestAsync(
        string model, string systemPrompt, string taskPrompt, byte[] pngImage, bool allowEmpty,
        CancellationToken cancellationToken)
    {
        var selectedModel = ResolveModel(model);
        var base64 = Convert.ToBase64String(pngImage);
        var payload = BuildGenerateContentPayload(
            systemPrompt,
            [
                new { text = taskPrompt },
                new
                {
                    inline_data = new
                    {
                        mime_type = "image/png",
                        data = base64,
                    },
                },
            ],
            settings.GeminiApiReasoningEffort);

        var result = await PostGenerateContentAsync(selectedModel, payload, cancellationToken);
        if (!allowEmpty && string.IsNullOrWhiteSpace(result))
            throw new OcrException("Gemini API から応答を取得できませんでした。");
        return result;
    }

    private static string ResolveModel(string? requestedModel)
    {
        var id = string.IsNullOrWhiteSpace(requestedModel)
            ? SettingsService.DefaultGeminiApiModel
            : requestedModel.Trim();
        return id.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? id["models/".Length..] : id;
    }

    private static Dictionary<string, object> BuildGenerateContentPayload(
        string systemPrompt, object[] userParts, string? reasoningEffort)
    {
        var generationConfig = new Dictionary<string, object>
        {
            ["temperature"] = 0,
        };

        var thinkingBudget = MapThinkingBudget(reasoningEffort);
        if (thinkingBudget.HasValue)
        {
            generationConfig["thinkingConfig"] = new Dictionary<string, object>
            {
                ["thinkingBudget"] = thinkingBudget.Value,
            };
        }

        return new Dictionary<string, object>
        {
            ["system_instruction"] = new
            {
                parts = new object[] { new { text = systemPrompt } },
            },
            ["contents"] = new object[]
            {
                new
                {
                    role = "user",
                    parts = userParts,
                },
            },
            ["generationConfig"] = generationConfig,
        };
    }

    private static int? MapThinkingBudget(string? reasoningEffort) => reasoningEffort?.Trim().ToLowerInvariant() switch
    {
        "none" or "minimal" => 0,
        "low" => 1024,
        "medium" => 4096,
        "high" or "xhigh" or "max" => 8192,
        _ => null,
    };

    private async Task<string> PostGenerateContentAsync(
        string modelId, Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var baseUri = ParseBaseUrl(settings.GeminiApiBaseUrl);
        var apiKey = await RequireApiKeyAsync();
        var endpoint = BuildGenerateContentEndpoint(baseUri, modelId);

        var (ok, content, statusCode, body) = await SendRequestAsync(endpoint, apiKey, payload, cancellationToken);
        if (ok)
            return content;

        // thinkingConfig 非対応モデル（例: gemini-2.0-flash）で 400 が返った場合は thinkingConfig を外して自動再試行
        if (statusCode == HttpStatusCode.BadRequest
            && payload.TryGetValue("generationConfig", out var cfgObj)
            && cfgObj is Dictionary<string, object> cfg
            && cfg.ContainsKey("thinkingConfig"))
        {
            var fallbackCfg = new Dictionary<string, object>(cfg);
            fallbackCfg.Remove("thinkingConfig");
            var fallback = new Dictionary<string, object>(payload)
            {
                ["generationConfig"] = fallbackCfg,
            };
            var retry = await SendRequestAsync(endpoint, apiKey, fallback, cancellationToken);
            if (retry.Ok)
                return retry.Content;
            throw MapHttpError(retry.StatusCode, retry.Body, "推論リクエスト");
        }

        throw MapHttpError(statusCode, body, "推論リクエスト");
    }

    private async Task<(bool Ok, string Content, HttpStatusCode StatusCode, string Body)> SendRequestAsync(
        Uri endpoint, string apiKey, Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-goog-api-key", apiKey);

        HttpResponseMessage resp;
        try
        {
            resp = await httpClient.SendAsync(req, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new OcrUnavailableException(
                $"Gemini API（{endpoint.Host}）に接続できません。ネットワークと URL を確認してください。");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OcrException("Gemini API の応答がタイムアウトしました。");
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (resp.IsSuccessStatusCode)
                return (true, ParseGenerateContentResponse(body), resp.StatusCode, body);
            return (false, string.Empty, resp.StatusCode, body);
        }
    }

    private async Task<string> RequireApiKeyAsync()
    {
        var key = await settings.GetGeminiApiKeyAsync();
        if (string.IsNullOrWhiteSpace(key))
            throw new OcrUnavailableException("Google Gemini API の API キーが未設定です。「設定 → AI・モデル」で入力してください。");
        return key;
    }

    public static Uri ParseBaseUrl(string? rawUrl)
    {
        var trimmed = (rawUrl ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            trimmed = SettingsService.DefaultGeminiApiBaseUrl;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new OcrUnavailableException("Gemini API の URL 形式が正しくありません（例: https://generativelanguage.googleapis.com/v1beta）。");
        }
        // API キーの平文送信を防止: ループバック以外では HTTPS を必須とする。
        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            throw new OcrUnavailableException("Gemini API の URL には HTTPS を指定してください（平文 HTTP はローカル接続のみ許可）。");
        }
        return uri;
    }

    public static Uri BuildModelsEndpoint(Uri baseUri)
    {
        var trimmed = baseUri.ToString().TrimEnd('/');
        return trimmed.EndsWith("/models", StringComparison.OrdinalIgnoreCase)
            ? new Uri(trimmed)
            : new Uri($"{trimmed}/models");
    }

    public static Uri BuildGenerateContentEndpoint(Uri baseUri, string modelId)
    {
        var trimmed = baseUri.ToString().TrimEnd('/');
        var cleanId = Uri.EscapeDataString(ResolveModel(modelId));
        return new Uri($"{trimmed}/models/{cleanId}:generateContent");
    }

    public static IReadOnlyList<AiModelInfo> ParseModelsJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var results = new List<AiModelInfo>();
            if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in models.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    if (!item.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String)
                        continue;

                    // generateContent に対応しているモデルのみ候補に含める
                    if (item.TryGetProperty("supportedGenerationMethods", out var methods)
                        && methods.ValueKind == JsonValueKind.Array)
                    {
                        var supportsGenerate = false;
                        foreach (var m in methods.EnumerateArray())
                        {
                            if (m.ValueKind == JsonValueKind.String
                                && string.Equals(m.GetString(), "generateContent", StringComparison.Ordinal))
                            {
                                supportsGenerate = true;
                                break;
                            }
                        }
                        if (!supportsGenerate)
                            continue;
                    }

                    var rawName = nameProp.GetString()?.Trim() ?? "";
                    var id = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                        ? rawName["models/".Length..]
                        : rawName;
                    if (string.IsNullOrEmpty(id) || !id.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var display = item.TryGetProperty("displayName", out var dnProp) && dnProp.ValueKind == JsonValueKind.String
                        ? dnProp.GetString()?.Trim()
                        : null;
                    results.Add(new AiModelInfo(
                        Id: id,
                        DisplayName: string.IsNullOrWhiteSpace(display) ? null : $"{display} ({id})",
                        SupportedReasoningEfforts: StandardReasoningEfforts.CliDefault));
                }
            }
            return results.GroupBy(m => m.Id, StringComparer.Ordinal).Select(g => g.First()).ToArray();
        }
        catch (JsonException)
        {
            throw new OcrException("Gemini API のモデル一覧レスポンスを解釈できませんでした。");
        }
    }

    public static string ParseGenerateContentResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("candidates", out var candidates)
                || candidates.ValueKind != JsonValueKind.Array
                || candidates.GetArrayLength() == 0)
            {
                return string.Empty;
            }

            var first = candidates[0];
            if (!first.TryGetProperty("content", out var content)
                || content.ValueKind != JsonValueKind.Object
                || !content.TryGetProperty("parts", out var parts)
                || parts.ValueKind != JsonValueKind.Array)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.ValueKind != JsonValueKind.Object)
                    continue;
                // 思考トークン（thought: true）は OCR・翻訳の本文から除外する
                if (part.TryGetProperty("thought", out var thoughtProp)
                    && thoughtProp.ValueKind == JsonValueKind.True)
                {
                    continue;
                }
                if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                    sb.Append(textProp.GetString());
            }
            return sb.ToString().Trim();
        }
        catch (JsonException)
        {
            throw new OcrException("Gemini API の応答 JSON を解釈できませんでした。");
        }
    }

    private static OcrException MapHttpError(HttpStatusCode statusCode, string body, string action)
    {
        var detail = TryExtractErrorMessage(body);
        var suffix = string.IsNullOrWhiteSpace(detail) ? "" : $"（{detail}）";
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new OcrUnavailableException($"Gemini API の認証に失敗しました。API キーを確認してください{suffix}。"),
            HttpStatusCode.BadRequest when detail?.Contains("API key", StringComparison.OrdinalIgnoreCase) == true =>
                new OcrUnavailableException($"Gemini API キーが無効です。設定を確認してください{suffix}。"),
            HttpStatusCode.NotFound =>
                new OcrException($"Gemini API のモデルまたはエンドポイントが見つかりません{suffix}。"),
            HttpStatusCode.TooManyRequests =>
                new OcrException($"Gemini API のレート制限に達しました{suffix}。"),
            _ => new OcrException($"Gemini API の{action}に失敗しました（HTTP {(int)statusCode}）{suffix}。"),
        };
    }

    private static string? TryExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err)
                && err.ValueKind == JsonValueKind.Object
                && err.TryGetProperty("message", out var msg)
                && msg.ValueKind == JsonValueKind.String)
            {
                return OpenAiApiOcrBackend.SanitizeErrorDetail(msg.GetString());
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }
}
