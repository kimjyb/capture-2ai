using System.Text.Json;

namespace Capture2AI.Services.Providers;

/// <summary>
/// Codex <c>model/list</c> JSON-RPC 応答から画像対応モデルと各モデルの対応推論強度を動的に解析する。
/// </summary>
public static class CodexModelCatalogParser
{
    public static List<AiModelInfo> ParseModelListPage(JsonElement result)
    {
        var models = new List<AiModelInfo>();
        if (!result.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return models;

        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            if (item.TryGetProperty("inputModalities", out var modalities)
                && modalities.ValueKind == JsonValueKind.Array
                && !modalities.EnumerateArray().Any(m => m.ValueKind == JsonValueKind.String && m.GetString() == "image"))
            {
                continue;
            }

            var id = TryGetString(item, "model") ?? TryGetString(item, "id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var displayName = TryGetString(item, "displayName");
            var isDefault = item.TryGetProperty("isDefault", out var defProp) && defProp.ValueKind == JsonValueKind.True;
            var defaultEffort = TryGetString(item, "defaultReasoningEffort");
            var efforts = ParseSupportedEfforts(item);

            models.Add(new AiModelInfo(
                Id: id,
                DisplayName: displayName,
                IsDefault: isDefault,
                DefaultReasoningEffort: defaultEffort,
                SupportedReasoningEfforts: efforts));
        }

        return models;
    }

    /// <summary>
    /// モデルが対応している推論強度かどうかを確認し、有効なら正規化した値を返す。
    /// 新モデルが未リストのカスタム強度を受け付ける可能性もあるため、対応リストが明示されている場合のみ適合チェックを行う。
    /// </summary>
    public static string? ResolveEffortForModel(AiModelInfo model, string? requestedEffort)
    {
        var trimmed = requestedEffort?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;

        if (model.SupportedReasoningEfforts is { Count: > 0 } supported)
        {
            var matched = supported.FirstOrDefault(e => string.Equals(e.Value, trimmed, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
                return matched.Value;
            // このモデルが明示的に別の強度リストしか持たない場合は既定へフォールバック（モデル切替直後の400エラー回避）
            return null;
        }

        // supportedReasoningEfforts が空配列として明示されている（非推論モデル）場合は送らない
        if (model.SupportedReasoningEfforts is { Count: 0 })
            return null;

        return trimmed;
    }

    private static IReadOnlyList<ReasoningEffortOption>? ParseSupportedEfforts(JsonElement item)
    {
        if (!item.TryGetProperty("supportedReasoningEfforts", out var prop) || prop.ValueKind != JsonValueKind.Array)
            return null;

        var list = new List<ReasoningEffortOption>();
        foreach (var entry in prop.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                var val = entry.GetString()?.Trim();
                if (!string.IsNullOrEmpty(val))
                    list.Add(new ReasoningEffortOption(val));
            }
            else if (entry.ValueKind == JsonValueKind.Object)
            {
                var val = TryGetString(entry, "reasoningEffort")
                          ?? TryGetString(entry, "effort")
                          ?? TryGetString(entry, "value");
                var desc = TryGetString(entry, "description");
                if (!string.IsNullOrWhiteSpace(val))
                    list.Add(new ReasoningEffortOption(val, desc));
            }
        }

        return list
            .GroupBy(e => e.Value, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToArray();
    }

    private static string? TryGetString(JsonElement obj, string propertyName)
        => obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim()
            : null;
}
