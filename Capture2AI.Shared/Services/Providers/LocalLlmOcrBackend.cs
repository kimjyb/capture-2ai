using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Capture2AI.Services.Providers;

/// <summary>
/// Ollama / LM Studio / llama.cpp / vLLM 等の OpenAI 互換 HTTP API に接続する Local LLM バックエンド。
/// </summary>
public sealed class LocalLlmOcrBackend(HttpClient httpClient, SettingsService settings) : IOcrBackend
{
    public const string DefaultBaseUrl = "http://localhost:11434/v1";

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
        var selectedModel = await ResolveModelAsync(settings.LocalLlmModel, cancellationToken);
        var payload = BuildChatPayload(
            selectedModel,
            [
                new { role = "system", content = OcrPrompts.BuildTranslateSystem(targetLanguageCode) },
                new { role = "user", content = text },
            ],
            settings.LocalLlmReasoningEffort);
        var result = await PostChatCompletionsAsync(payload, cancellationToken);
        return !string.IsNullOrWhiteSpace(result)
            ? result
            : throw new OcrException("Local LLM から翻訳結果を取得できませんでした。");
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        => (await ListModelInfosAsync(cancellationToken)).Select(m => m.Id).ToArray();

    public async Task<IReadOnlyList<AiModelInfo>> ListModelInfosAsync(CancellationToken cancellationToken = default)
    {
        var baseUri = ParseBaseUrl(settings.LocalLlmBaseUrl);
        var apiKey = await settings.GetLocalLlmApiKeyAsync();

        var candidates = BuildModelsEndpointCandidates(baseUri);
        HttpResponseMessage? lastResponse = null;
        string lastBody = "";
        foreach (var endpoint in candidates)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            ApplyAuthHeader(req, apiKey);
            HttpResponseMessage resp;
            try
            {
                resp = await httpClient.SendAsync(req, cancellationToken);
            }
            catch (HttpRequestException)
            {
                throw new OcrUnavailableException(
                    $"Local LLM サーバー（{baseUri}）に接続できません。サーバーが起動しているか確認してください。");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new OcrException("Local LLM のモデル一覧取得がタイムアウトしました。");
            }

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync(cancellationToken);
                if (resp.IsSuccessStatusCode)
                {
                    var models = ParseModelInfosJson(body);
                    if (models.Count > 0)
                        return models;
                    throw new OcrException("Local LLM にロード済みのモデルが見つかりません。モデルをロードしてから再試行してください。");
                }

                lastResponse = resp;
                lastBody = body;
                if (resp.StatusCode != HttpStatusCode.NotFound)
                    break;
            }
        }

        throw MapHttpError(lastResponse?.StatusCode ?? HttpStatusCode.InternalServerError, lastBody, "モデル一覧の取得");
    }

    private async Task<string> SendVisionRequestAsync(
        string model, string systemPrompt, string taskPrompt, byte[] pngImage, bool allowEmpty,
        CancellationToken cancellationToken)
    {
        var selectedModel = await ResolveModelAsync(model, cancellationToken);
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
            settings.LocalLlmReasoningEffort);

        var result = await PostChatCompletionsAsync(payload, cancellationToken);
        if (!allowEmpty && string.IsNullOrWhiteSpace(result))
            throw new OcrException("Local LLM から応答を取得できませんでした。");
        return result;
    }

    private static Dictionary<string, object> BuildChatPayload(
        string model, object[] messages, string? reasoningEffort)
    {
        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["temperature"] = 0,
            ["messages"] = messages,
        };
        var effort = reasoningEffort?.Trim();
        if (!string.IsNullOrEmpty(effort))
            payload["reasoning_effort"] = effort;
        return payload;
    }

    private async Task<string> ResolveModelAsync(string requestedModel, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(requestedModel))
            return requestedModel.Trim();

        var models = await ListModelsAsync(cancellationToken);
        if (models.Count == 0)
            throw new OcrUnavailableException("Local LLM のモデルが未選択です。「設定」でモデルを指定してください。");
        return models[0];
    }

    private async Task<string> PostChatCompletionsAsync(
        Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var baseUri = ParseBaseUrl(settings.LocalLlmBaseUrl);
        var apiKey = await settings.GetLocalLlmApiKeyAsync();

        var (ok, content, statusCode, body) = await SendChatRequestAsync(baseUri, apiKey, payload, cancellationToken);
        if (ok)
            return content;

        // reasoning_effort 非対応のローカルサーバー/モデルが 400/422 を返した場合はパラメータを外して1回だけ自動再試行する
        if (payload.ContainsKey("reasoning_effort")
            && statusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity
            && body.Contains("reasoning_effort", StringComparison.OrdinalIgnoreCase))
        {
            var fallback = new Dictionary<string, object>(payload);
            fallback.Remove("reasoning_effort");
            var retry = await SendChatRequestAsync(baseUri, apiKey, fallback, cancellationToken);
            if (retry.Ok)
                return retry.Content;
            throw MapHttpError(retry.StatusCode, retry.Body, "推論リクエスト");
        }

        throw MapHttpError(statusCode, body, "推論リクエスト");
    }

    private async Task<(bool Ok, string Content, HttpStatusCode StatusCode, string Body)> SendChatRequestAsync(
        Uri baseUri, string apiKey, Dictionary<string, object> payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        var candidates = BuildChatEndpointCandidates(baseUri);
        HttpStatusCode lastStatus = HttpStatusCode.InternalServerError;
        string lastBody = "";

        foreach (var endpoint in candidates)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            ApplyAuthHeader(req, apiKey);

            HttpResponseMessage resp;
            try
            {
                resp = await httpClient.SendAsync(req, cancellationToken);
            }
            catch (HttpRequestException)
            {
                throw new OcrUnavailableException(
                    $"Local LLM サーバー（{baseUri}）に接続できません。サーバーが起動しているか確認してください。");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new OcrException("Local LLM の応答がタイムアウトしました。");
            }

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync(cancellationToken);
                if (resp.IsSuccessStatusCode)
                    return (true, ParseChatCompletionContent(body), resp.StatusCode, body);

                lastStatus = resp.StatusCode;
                lastBody = body;
                if (resp.StatusCode != HttpStatusCode.NotFound)
                    break;
            }
        }

        return (false, string.Empty, lastStatus, lastBody);
    }

    public static Uri ParseBaseUrl(string? rawUrl)
    {
        var trimmed = (rawUrl ?? "").Trim();
        if (trimmed.Length == 0)
            trimmed = DefaultBaseUrl;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new OcrUnavailableException("Local LLM の URL 形式が正しくありません（例: http://localhost:11434/v1）。");
        }
        return uri;
    }

    public static IReadOnlyList<Uri> BuildModelsEndpointCandidates(Uri baseUri)
    {
        var trimmed = baseUri.ToString().TrimEnd('/');
        if (trimmed.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
            return [new Uri(trimmed)];

        var list = new List<Uri> { new($"{trimmed}/models") };
        if (string.IsNullOrEmpty(baseUri.AbsolutePath) || baseUri.AbsolutePath == "/")
        {
            list.Add(new Uri($"{trimmed}/v1/models"));
            list.Add(new Uri($"{trimmed}/api/tags"));
        }
        return list;
    }

    public static IReadOnlyList<Uri> BuildChatEndpointCandidates(Uri baseUri)
    {
        var trimmed = baseUri.ToString().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return [new Uri(trimmed)];

        var list = new List<Uri> { new($"{trimmed}/chat/completions") };
        if (string.IsNullOrEmpty(baseUri.AbsolutePath) || baseUri.AbsolutePath == "/")
            list.Add(new Uri($"{trimmed}/v1/chat/completions"));
        return list;
    }

    public static IReadOnlyList<string> ParseModelsJson(string json)
        => ParseModelInfosJson(json).Select(m => m.Id).ToArray();

    public static IReadOnlyList<AiModelInfo> ParseModelInfosJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var results = new List<AiModelInfo>();

            // OpenAI 互換: { "data": [ { "id": "...", "supported_reasoning_efforts": [...]? } ] }
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    if (item.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                    {
                        var id = idProp.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(id))
                        {
                            var efforts = TryParseServerEfforts(item) ?? StandardReasoningEfforts.OpenAiCompatible;
                            var defaultEffort = item.TryGetProperty("default_reasoning_effort", out var defProp)
                                                && defProp.ValueKind == JsonValueKind.String
                                ? defProp.GetString()?.Trim()
                                : null;
                            results.Add(new AiModelInfo(
                                Id: id,
                                DefaultReasoningEffort: defaultEffort,
                                SupportedReasoningEfforts: efforts));
                        }
                    }
                }
            }
            // Ollama /api/tags 互換: { "models": [ { "name": "..." } ] }
            else if (root.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in models.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    if (item.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                    {
                        var name = nameProp.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(name))
                            results.Add(new AiModelInfo(name, SupportedReasoningEfforts: StandardReasoningEfforts.OpenAiCompatible));
                    }
                }
            }

            return results
                .GroupBy(m => m.Id, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToArray();
        }
        catch (JsonException)
        {
            throw new OcrException("Local LLM のモデル一覧レスポンスを解釈できませんでした。");
        }
    }

    private static IReadOnlyList<ReasoningEffortOption>? TryParseServerEfforts(JsonElement item)
    {
        foreach (var propName in new[] { "supported_reasoning_efforts", "reasoning_efforts", "supportedReasoningEfforts" })
        {
            if (item.TryGetProperty(propName, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                var list = new List<ReasoningEffortOption>();
                foreach (var elem in arr.EnumerateArray())
                {
                    if (elem.ValueKind == JsonValueKind.String)
                    {
                        var v = elem.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(v))
                            list.Add(new ReasoningEffortOption(v));
                    }
                    else if (elem.ValueKind == JsonValueKind.Object
                             && (elem.TryGetProperty("reasoningEffort", out var vProp)
                                 || elem.TryGetProperty("effort", out vProp)
                                 || elem.TryGetProperty("value", out vProp))
                             && vProp.ValueKind == JsonValueKind.String)
                    {
                        var v = vProp.GetString()?.Trim();
                        var desc = elem.TryGetProperty("description", out var dProp) && dProp.ValueKind == JsonValueKind.String
                            ? dProp.GetString()?.Trim()
                            : null;
                        if (!string.IsNullOrEmpty(v))
                            list.Add(new ReasoningEffortOption(v, desc));
                    }
                }
                if (list.Count > 0)
                    return list.GroupBy(e => e.Value, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();
            }
        }
        return null;
    }

    public static string ParseChatCompletionContent(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                throw new OcrException("Local LLM の応答に choices が含まれていません。");
            }

            var first = choices[0];
            if (!first.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var content))
            {
                throw new OcrException("Local LLM の応答形式が正しくありません。");
            }

            if (content.ValueKind == JsonValueKind.String)
                return content.GetString()?.Trim() ?? string.Empty;

            if (content.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var part in content.EnumerateArray())
                {
                    if (part.ValueKind == JsonValueKind.Object
                        && part.TryGetProperty("text", out var textProp)
                        && textProp.ValueKind == JsonValueKind.String)
                    {
                        sb.Append(textProp.GetString());
                    }
                }
                return sb.ToString().Trim();
            }

            return string.Empty;
        }
        catch (JsonException)
        {
            throw new OcrException("Local LLM の応答 JSON を解釈できませんでした。");
        }
    }

    private static void ApplyAuthHeader(HttpRequestMessage request, string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
    }

    private static OcrException MapHttpError(HttpStatusCode statusCode, string body, string action)
    {
        var detail = TryExtractErrorMessage(body);
        var suffix = string.IsNullOrWhiteSpace(detail) ? "" : $"（{detail}）";
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new OcrUnavailableException($"Local LLM の認証に失敗しました。API キー設定を確認してください{suffix}。"),
            HttpStatusCode.NotFound =>
                new OcrException($"Local LLM のエンドポイントまたはモデルが見つかりません。URL とモデル名を確認してください{suffix}。"),
            HttpStatusCode.TooManyRequests =>
                new OcrException($"Local LLM が混雑しています。時間をおいて再試行してください{suffix}。"),
            _ => new OcrException($"Local LLM の{action}に失敗しました（HTTP {(int)statusCode}）{suffix}。"),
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
                    return err.GetString();
                if (err.ValueKind == JsonValueKind.Object
                    && err.TryGetProperty("message", out var msg)
                    && msg.ValueKind == JsonValueKind.String)
                    return msg.GetString();
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }
}
