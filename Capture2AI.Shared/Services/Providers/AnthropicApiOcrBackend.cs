using System.Net;
using System.Text;
using System.Text.Json;

namespace Capture2AI.Services.Providers;

/// <summary>
/// Anthropic Claude Messages API へ API キー（x-api-key）で直接接続するバックエンド。
/// </summary>
public sealed class AnthropicApiOcrBackend(HttpClient httpClient, SettingsService settings) : IOcrBackend
{
    public const string AnthropicVersion = "2023-06-01";

    public static readonly string[] DefaultModels =
    [
        "claude-sonnet-4-6",
        "claude-opus-4-6",
        "claude-haiku-4-5",
        "claude-3-7-sonnet-latest",
        "claude-3-5-sonnet-latest",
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
        var selectedModel = ResolveModel(settings.AnthropicApiModel);
        var payload = BuildMessagesPayload(
            selectedModel,
            OcrPrompts.BuildTranslateSystem(targetLanguageCode),
            [new { role = "user", content = text }],
            settings.AnthropicApiReasoningEffort);
        var result = await PostMessagesAsync(payload, cancellationToken);
        return !string.IsNullOrWhiteSpace(result)
            ? result
            : throw new OcrException("Anthropic API から翻訳結果を取得できませんでした。");
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => (await ListModelInfosAsync(cancellationToken)).Select(m => m.Id).ToArray();

    public async Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
    {
        var baseUri = ParseBaseUrl(settings.AnthropicApiBaseUrl);
        var apiKey = await RequireApiKeyAsync();
        var endpoint = BuildModelsEndpoint(baseUri);

        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", AnthropicVersion);

        HttpResponseMessage resp;
        try
        {
            resp = await httpClient.SendAsync(req, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new OcrUnavailableException(
                $"Anthropic API（{baseUri.Host}）に接続できません。ネットワークと URL を確認してください。");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OcrException("Anthropic API のモデル一覧取得がタイムアウトしました。");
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
        var payload = BuildMessagesPayload(
            selectedModel,
            systemPrompt,
            [
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new
                        {
                            type = "image",
                            source = new
                            {
                                type = "base64",
                                media_type = "image/png",
                                data = base64,
                            },
                        },
                        new { type = "text", text = taskPrompt },
                    },
                },
            ],
            settings.AnthropicApiReasoningEffort);

        var result = await PostMessagesAsync(payload, cancellationToken);
        if (!allowEmpty && string.IsNullOrWhiteSpace(result))
            throw new OcrException("Anthropic API から応答を取得できませんでした。");
        return result;
    }

    private static string ResolveModel(string? requestedModel)
        => string.IsNullOrWhiteSpace(requestedModel)
            ? SettingsService.DefaultAnthropicApiModel
            : requestedModel.Trim();

    private static Dictionary<string, object> BuildMessagesPayload(
        string model, string systemPrompt, object[] messages, string? reasoningEffort)
    {
        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["max_tokens"] = 4096,
            ["system"] = systemPrompt,
            ["messages"] = messages,
        };

        var budget = MapThinkingBudget(reasoningEffort);
        if (budget > 0)
        {
            // Anthropic の extended thinking 有効時は max_tokens > budget_tokens かつ temperature 指定不可
            payload["max_tokens"] = Math.Max(4096, budget + 2048);
            payload["thinking"] = new Dictionary<string, object>
            {
                ["type"] = "enabled",
                ["budget_tokens"] = budget,
            };
        }
        else
        {
            payload["temperature"] = 0;
        }

        return payload;
    }

    private static int MapThinkingBudget(string? reasoningEffort) => reasoningEffort?.Trim().ToLowerInvariant() switch
    {
        "low" => 1024,
        "medium" => 4096,
        "high" or "xhigh" or "max" => 8192,
        _ => 0,
    };

    private async Task<string> PostMessagesAsync(
        Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var baseUri = ParseBaseUrl(settings.AnthropicApiBaseUrl);
        var apiKey = await RequireApiKeyAsync();
        var endpoint = BuildMessagesEndpoint(baseUri);

        var (ok, content, statusCode, body) = await SendMessagesRequestAsync(endpoint, apiKey, payload, cancellationToken);
        if (ok)
            return content;

        // thinking 非対応モデルで 400 が返った場合は thinking を外して自動再試行
        if (payload.ContainsKey("thinking") && statusCode == HttpStatusCode.BadRequest)
        {
            var fallback = new Dictionary<string, object>(payload)
            {
                ["max_tokens"] = 4096,
                ["temperature"] = 0,
            };
            fallback.Remove("thinking");
            var retry = await SendMessagesRequestAsync(endpoint, apiKey, fallback, cancellationToken);
            if (retry.Ok)
                return retry.Content;
            throw MapHttpError(retry.StatusCode, retry.Body, "推論リクエスト");
        }

        throw MapHttpError(statusCode, body, "推論リクエスト");
    }

    private async Task<(bool Ok, string Content, HttpStatusCode StatusCode, string Body)> SendMessagesRequestAsync(
        Uri endpoint, string apiKey, Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", AnthropicVersion);

        HttpResponseMessage resp;
        try
        {
            resp = await httpClient.SendAsync(req, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new OcrUnavailableException(
                $"Anthropic API（{endpoint.Host}）に接続できません。ネットワークと URL を確認してください。");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OcrException("Anthropic API の応答がタイムアウトしました。");
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (resp.IsSuccessStatusCode)
                return (true, ParseMessageContent(body), resp.StatusCode, body);
            return (false, string.Empty, resp.StatusCode, body);
        }
    }

    private async Task<string> RequireApiKeyAsync()
    {
        var key = await settings.GetAnthropicApiKeyAsync();
        if (string.IsNullOrWhiteSpace(key))
            throw new OcrUnavailableException("Anthropic Claude API の API キーが未設定です。「設定 → AI・モデル」で入力してください。");
        return key;
    }

    public static Uri ParseBaseUrl(string? rawUrl)
    {
        var trimmed = (rawUrl ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            trimmed = SettingsService.DefaultAnthropicApiBaseUrl;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new OcrUnavailableException("Anthropic API の URL 形式が正しくありません（例: https://api.anthropic.com/v1）。");
        }
        // API キーの平文送信を防止: ループバック以外では HTTPS を必須とする。
        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            throw new OcrUnavailableException("Anthropic API の URL には HTTPS を指定してください（平文 HTTP はローカル接続のみ許可）。");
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

    public static Uri BuildMessagesEndpoint(Uri baseUri)
    {
        var trimmed = baseUri.ToString().TrimEnd('/');
        return trimmed.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)
            ? new Uri(trimmed)
            : new Uri($"{trimmed}/messages");
    }

    public static IReadOnlyList<AiModelInfo> ParseModelsJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var results = new List<AiModelInfo>();
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    if (!item.TryGetProperty("id", out var idProp) || idProp.ValueKind != JsonValueKind.String)
                        continue;
                    var id = idProp.GetString()?.Trim();
                    if (string.IsNullOrEmpty(id))
                        continue;
                    var display = item.TryGetProperty("display_name", out var dnProp) && dnProp.ValueKind == JsonValueKind.String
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
            throw new OcrException("Anthropic API のモデル一覧レスポンスを解釈できませんでした。");
        }
    }

    public static string ParseMessageContent(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                throw new OcrException("Anthropic API の応答に content が含まれていません。");

            var sb = new StringBuilder();
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object)
                    continue;
                if (block.TryGetProperty("type", out var typeProp)
                    && typeProp.ValueKind == JsonValueKind.String
                    && string.Equals(typeProp.GetString(), "text", StringComparison.Ordinal)
                    && block.TryGetProperty("text", out var textProp)
                    && textProp.ValueKind == JsonValueKind.String)
                {
                    sb.Append(textProp.GetString());
                }
            }
            return sb.ToString().Trim();
        }
        catch (JsonException)
        {
            throw new OcrException("Anthropic API の応答 JSON を解釈できませんでした。");
        }
    }

    private static OcrException MapHttpError(HttpStatusCode statusCode, string body, string action)
    {
        var detail = TryExtractErrorMessage(body);
        var suffix = string.IsNullOrWhiteSpace(detail) ? "" : $"（{detail}）";
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new OcrUnavailableException($"Anthropic API の認証に失敗しました。API キーを確認してください{suffix}。"),
            HttpStatusCode.NotFound =>
                new OcrException($"Anthropic API のモデルまたはエンドポイントが見つかりません{suffix}。"),
            HttpStatusCode.TooManyRequests =>
                new OcrException($"Anthropic API のレート制限に達しました{suffix}。"),
            _ => new OcrException($"Anthropic API の{action}に失敗しました（HTTP {(int)statusCode}）{suffix}。"),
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
