using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Capture2AI.Services.Providers;

/// <summary>
/// OpenAI 公式 API および OpenAI 互換クラウド API（OpenRouter / Groq / xAI 等）へ
/// API キーで直接接続するバックエンド。
/// </summary>
public sealed class OpenAiApiOcrBackend(HttpClient httpClient, SettingsService settings) : IOcrBackend
{
    public static readonly string[] FallbackModels =
    [
        "gpt-4o-mini",
        "gpt-4o",
        "gpt-4.1-mini",
        "gpt-4.1",
        "gpt-5-mini",
        "gpt-5",
        "o4-mini",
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
        var selectedModel = ResolveModel(settings.OpenAiApiModel);
        var payload = BuildChatPayload(
            selectedModel,
            [
                new { role = "system", content = OcrPrompts.BuildTranslateSystem(targetLanguageCode) },
                new { role = "user", content = text },
            ],
            settings.OpenAiApiReasoningEffort);
        var result = await PostChatCompletionsAsync(payload, cancellationToken);
        return !string.IsNullOrWhiteSpace(result)
            ? result
            : throw new OcrException("OpenAI API から翻訳結果を取得できませんでした。");
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => (await ListModelInfosAsync(cancellationToken)).Select(m => m.Id).ToArray();

    public async Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
    {
        var baseUri = ParseBaseUrl(settings.OpenAiApiBaseUrl);
        var apiKey = await RequireApiKeyAsync();
        var endpoint = BuildModelsEndpoint(baseUri);

        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        HttpResponseMessage resp;
        try
        {
            resp = await httpClient.SendAsync(req, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new OcrUnavailableException(
                $"OpenAI / 互換 API（{baseUri.Host}）に接続できません。ネットワークと URL を確認してください。");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OcrException("OpenAI / 互換 API のモデル一覧取得がタイムアウトしました。");
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (!resp.IsSuccessStatusCode)
                throw MapHttpError(resp.StatusCode, body, "モデル一覧の取得");

            var isOfficialOpenAi = baseUri.Host.Equals("api.openai.com", StringComparison.OrdinalIgnoreCase);
            return ParseModelInfosJson(body, filterOfficialChatModels: isOfficialOpenAi);
        }
    }

    private async Task<string> SendVisionRequestAsync(
        string model, string systemPrompt, string taskPrompt, byte[] pngImage, bool allowEmpty,
        CancellationToken cancellationToken)
    {
        var selectedModel = ResolveModel(model);
        var dataUrl = $"data:image/png;base64,{Convert.ToBase64String(pngImage)}";
        var payload = BuildChatPayload(
            selectedModel,
            [
                new { role = "system", content = systemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = taskPrompt },
                        new { type = "image_url", image_url = new { url = dataUrl } },
                    },
                },
            ],
            settings.OpenAiApiReasoningEffort);

        var result = await PostChatCompletionsAsync(payload, cancellationToken);
        if (!allowEmpty && string.IsNullOrWhiteSpace(result))
            throw new OcrException("OpenAI / 互換 API から応答を取得できませんでした。");
        return result;
    }

    private static string ResolveModel(string? requestedModel)
        => string.IsNullOrWhiteSpace(requestedModel)
            ? SettingsService.DefaultOpenAiApiModel
            : requestedModel.Trim();

    private static Dictionary<string, object> BuildChatPayload(
        string model, object[] messages, string? reasoningEffort)
    {
        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = messages,
        };
        if (!IsReasoningOnlyTemperatureModel(model))
            payload["temperature"] = 0;

        var effort = reasoningEffort?.Trim();
        if (!string.IsNullOrEmpty(effort))
            payload["reasoning_effort"] = effort;
        return payload;
    }

    private static bool IsReasoningOnlyTemperatureModel(string model)
    {
        var id = model.Trim().ToLowerInvariant();
        return id.StartsWith("o1") || id.StartsWith("o3") || id.StartsWith("o4") || id.StartsWith("gpt-5");
    }

    private async Task<string> PostChatCompletionsAsync(
        Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var baseUri = ParseBaseUrl(settings.OpenAiApiBaseUrl);
        var apiKey = await RequireApiKeyAsync();
        var endpoint = BuildChatEndpoint(baseUri);

        var current = payload;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var (ok, content, statusCode, body) = await SendChatRequestAsync(endpoint, apiKey, current, cancellationToken);
            if (ok)
                return content;

            // temperature / reasoning_effort 非対応モデルで 400/422 の場合は該当パラメータを外して自動再試行
            if (statusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
            {
                var next = new Dictionary<string, object>(current);
                var modified = false;
                if (next.ContainsKey("reasoning_effort")
                    && body.Contains("reasoning_effort", StringComparison.OrdinalIgnoreCase))
                {
                    next.Remove("reasoning_effort");
                    modified = true;
                }
                if (next.ContainsKey("temperature")
                    && body.Contains("temperature", StringComparison.OrdinalIgnoreCase))
                {
                    next.Remove("temperature");
                    modified = true;
                }
                if (modified)
                {
                    current = next;
                    continue;
                }
            }

            throw MapHttpError(statusCode, body, "推論リクエスト");
        }

        throw new OcrException("OpenAI / 互換 API の推論リクエストに失敗しました。");
    }

    private async Task<(bool Ok, string Content, HttpStatusCode StatusCode, string Body)> SendChatRequestAsync(
        Uri endpoint, string apiKey, Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        HttpResponseMessage resp;
        try
        {
            resp = await httpClient.SendAsync(req, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new OcrUnavailableException(
                $"OpenAI / 互換 API（{endpoint.Host}）に接続できません。ネットワークと URL を確認してください。");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OcrException("OpenAI / 互換 API の応答がタイムアウトしました。");
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (resp.IsSuccessStatusCode)
                return (true, LocalLlmOcrBackend.ParseChatCompletionContent(body), resp.StatusCode, body);
            return (false, string.Empty, resp.StatusCode, body);
        }
    }

    private async Task<string> RequireApiKeyAsync()
    {
        var key = await settings.GetOpenAiApiKeyAsync();
        if (string.IsNullOrWhiteSpace(key))
            throw new OcrUnavailableException("OpenAI / 互換 API の API キーが未設定です。「設定 → AI・モデル」で入力してください。");
        return key;
    }

    public static Uri ParseBaseUrl(string? rawUrl)
    {
        var trimmed = (rawUrl ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            trimmed = SettingsService.DefaultOpenAiApiBaseUrl;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new OcrUnavailableException("OpenAI / 互換 API の URL 形式が正しくありません（例: https://api.openai.com/v1）。");
        }
        // API キーの平文送信を防止: ループバック以外では HTTPS を必須とする。
        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            throw new OcrUnavailableException("OpenAI / 互換 API の URL には HTTPS を指定してください（平文 HTTP はローカル接続のみ許可）。");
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

    public static Uri BuildChatEndpoint(Uri baseUri)
    {
        var trimmed = baseUri.ToString().TrimEnd('/');
        return trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? new Uri(trimmed)
            : new Uri($"{trimmed}/chat/completions");
    }

    public static IReadOnlyList<AiModelInfo> ParseModelInfosJson(string json, bool filterOfficialChatModels)
    {
        var parsed = LocalLlmOcrBackend.ParseModelInfosJson(json);
        if (!filterOfficialChatModels)
            return parsed;

        var filtered = parsed
            .Where(m => IsOpenAiChatVisionCandidate(m.Id))
            .OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return filtered.Length > 0 ? filtered : parsed;
    }

    private static bool IsOpenAiChatVisionCandidate(string id)
    {
        var s = id.ToLowerInvariant();
        if (s.Contains("embedding") || s.Contains("whisper") || s.Contains("tts")
            || s.Contains("dall-e") || s.Contains("moderation") || s.Contains("audio")
            || s.Contains("realtime") || s.Contains("transcribe") || s.Contains("sora"))
            return false;
        return s.StartsWith("gpt-") || s.StartsWith("chatgpt-") || s.StartsWith("o1") || s.StartsWith("o3") || s.StartsWith("o4");
    }

    private static OcrException MapHttpError(HttpStatusCode statusCode, string body, string action)
    {
        var detail = TryExtractErrorMessage(body);
        var suffix = string.IsNullOrWhiteSpace(detail) ? "" : $"（{detail}）";
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new OcrUnavailableException($"OpenAI / 互換 API の認証に失敗しました。API キーを確認してください{suffix}。"),
            HttpStatusCode.NotFound =>
                new OcrException($"モデルまたはエンドポイントが見つかりません。URL とモデル名を確認してください{suffix}。"),
            HttpStatusCode.TooManyRequests =>
                new OcrException($"API の利用上限またはレート制限に達しました{suffix}。"),
            _ => new OcrException($"OpenAI / 互換 API の{action}に失敗しました（HTTP {(int)statusCode}）{suffix}。"),
        };
    }

    private static string? TryExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.String)
                    return SanitizeErrorDetail(err.GetString());
                if (err.ValueKind == JsonValueKind.Object
                    && err.TryGetProperty("message", out var msg)
                    && msg.ValueKind == JsonValueKind.String)
                    return SanitizeErrorDetail(msg.GetString());
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    internal static string? SanitizeErrorDetail(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return null;
        var sb = new StringBuilder(Math.Min(message.Length, 300));
        foreach (var ch in message)
        {
            if (char.IsControl(ch))
                continue;
            sb.Append(ch);
            if (sb.Length >= 300)
                break;
        }
        var cleaned = sb.ToString().Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }
}
