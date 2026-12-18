namespace IIPL.Application.Assistant;

/// <summary>
/// Configuration for IIPL IntelliAssist. Supports free-tier OpenAI-compatible providers
/// (Gemini, Groq, OpenRouter, local Ollama) as well as OpenAI and Azure OpenAI.
/// </summary>
public sealed class IntelliAssistOptions
{
    public const string SectionName = "IntelliAssist";

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Provider preset: Gemini, Groq, OpenRouter, Ollama, OpenAI, OpenAICompatible, AzureOpenAI.
    /// </summary>
    public string Provider { get; set; } = "Gemini";

    /// <summary>Optional endpoint override; resolved automatically from Provider when omitted.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Optional model or Azure deployment name override.</summary>
    public string? Model { get; set; }

    /// <summary>Server-side secret from User Secrets or Environment Variables (never exposed to clients).</summary>
    public string? ApiKey { get; set; }

    /// <summary>API version query parameter when Provider is AzureOpenAI.</summary>
    public string ApiVersion { get; set; } = "2024-08-01-preview";

    public int TimeoutSeconds { get; set; } = 25;
    public int MaxHistoryTurns { get; set; } = 8;
    public int MaxHistoryCharsForAi { get; set; } = 6000;
    public int MaxMessageLength { get; set; } = 2000;
    public int MaxOutputTokens { get; set; } = 700;
    public double Temperature { get; set; } = 0.2;
    public int MaxRequestsPerMinute { get; set; } = 20;
    public int RetentionDays { get; set; } = 30;
    public int ReferenceCacheMinutes { get; set; } = 5;
    public int DuplicateWindowSeconds { get; set; } = 5;
}
