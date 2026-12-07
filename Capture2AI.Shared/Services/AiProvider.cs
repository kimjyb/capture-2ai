namespace Capture2AI.Services;

/// <summary>デスクトップ版で利用する AI 接続プロバイダー。</summary>
public enum AiProvider
{
    Codex,
    Antigravity,
    ClaudeCode,
    LocalLlm,
    OpenAiApi,
    AnthropicApi,
    GeminiApi,
}

public static class AiProviders
{
    public static readonly AiProvider[] All =
    [
        AiProvider.Codex,
        AiProvider.Antigravity,
        AiProvider.ClaudeCode,
        AiProvider.LocalLlm,
        AiProvider.OpenAiApi,
        AiProvider.AnthropicApi,
        AiProvider.GeminiApi,
    ];

    public static bool IsApiKeyProvider(this AiProvider provider) => provider is
        AiProvider.OpenAiApi or AiProvider.AnthropicApi or AiProvider.GeminiApi;

    public static string ToStorageValue(this AiProvider provider) => provider switch
    {
        AiProvider.Antigravity => "antigravity",
        AiProvider.ClaudeCode => "claude_code",
        AiProvider.LocalLlm => "local_llm",
        AiProvider.OpenAiApi => "openai_api",
        AiProvider.AnthropicApi => "anthropic_api",
        AiProvider.GeminiApi => "gemini_api",
        _ => "codex",
    };

    public static AiProvider Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "antigravity" or "agy" => AiProvider.Antigravity,
        "claude_code" or "claudecode" or "claude" => AiProvider.ClaudeCode,
        "local_llm" or "localllm" or "local" or "ollama" => AiProvider.LocalLlm,
        "openai_api" or "openai" => AiProvider.OpenAiApi,
        "anthropic_api" or "anthropic" or "claude_api" => AiProvider.AnthropicApi,
        "gemini_api" or "gemini" or "google_gemini" => AiProvider.GeminiApi,
        _ => AiProvider.Codex,
    };

    public static string DisplayName(this AiProvider provider) => provider switch
    {
        AiProvider.Antigravity => "Google Antigravity (agy)",
        AiProvider.ClaudeCode => "Claude Code (claude)",
        AiProvider.LocalLlm => "Local LLM (OpenAI 互換 API)",
        AiProvider.OpenAiApi => "OpenAI / 互換 API (API Key)",
        AiProvider.AnthropicApi => "Anthropic Claude API (API Key)",
        AiProvider.GeminiApi => "Google Gemini API (API Key)",
        _ => "Codex CLI (ChatGPT)",
    };
}
