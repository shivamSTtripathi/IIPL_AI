using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using IIPL.Application.Assistant;
using IIPL.Shared.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Assistant;

/// <summary>
/// Server-side HTTP client for OpenAI-compatible AI providers, including free-tier providers
/// (Google Gemini, Groq, OpenRouter, local Ollama) as well as OpenAI and Azure OpenAI.
/// </summary>
public sealed class OpenAiCompatibleAiClient(
    IHttpClientFactory httpClientFactory,
    IOptions<IntelliAssistOptions> options,
    ILogger<OpenAiCompatibleAiClient> logger) : IAiCompletionClient
{
    public const string HttpClientName = "IntelliAssistAI";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ProviderName => string.IsNullOrWhiteSpace(options.Value.Provider) ? "Gemini" : options.Value.Provider.Trim();

    public bool IsConfigured
    {
        get
        {
            var o = options.Value;
            if (!o.Enabled)
            {
                return false;
            }

            if (string.Equals(ProviderName, "Ollama", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(ProviderName, "AzureOpenAI", StringComparison.OrdinalIgnoreCase))
            {
                return !string.IsNullOrWhiteSpace(o.ApiKey) && !string.IsNullOrWhiteSpace(o.Endpoint) && !string.IsNullOrWhiteSpace(o.Model);
            }

            return !string.IsNullOrWhiteSpace(o.ApiKey);
        }
    }

    public async Task<Result<AiCompletionResponse>> CompleteAsync(AiCompletionRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return Error.Validation("Assistant.NotConfigured", "No AI provider key is configured.");
        }

        var o = options.Value;
        var (endpointUri, modelName, isAzure) = ResolveTarget(o);
        if (endpointUri is null)
        {
            return Error.Validation("Assistant.InvalidEndpoint", "The AI provider endpoint is invalid.");
        }

        var payload = BuildPayload(request, modelName, o);
        using var httpReq = new HttpRequestMessage(HttpMethod.Post, endpointUri)
        {
            Content = JsonContent.Create(payload, options: JsonOptions),
        };

        if (!string.IsNullOrWhiteSpace(o.ApiKey))
        {
            if (isAzure)
            {
                httpReq.Headers.Add("api-key", o.ApiKey.Trim());
            }
            else
            {
                httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey.Trim());
            }
        }

        if (string.Equals(ProviderName, "OpenRouter", StringComparison.OrdinalIgnoreCase))
        {
            httpReq.Headers.Add("X-Title", "IIPL IntelliAssist");
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(o.TimeoutSeconds, 5, 60));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var res = await client.SendAsync(httpReq, timeoutCts.Token);

            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Error.Conflict("Assistant.RateLimited", "The AI provider rate limit was reached. Please wait a moment and try again.");
            }

            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                logger.LogWarning("AI provider {Provider} rejected authentication with status {Status}", ProviderName, (int)res.StatusCode);
                return Error.Unauthorized("Assistant.ProviderAuth", "The AI provider rejected the configured credentials.");
            }

            if (!res.IsSuccessStatusCode)
            {
                logger.LogWarning("AI provider {Provider} returned HTTP {Status}", ProviderName, (int)res.StatusCode);
                return Error.Validation("Assistant.ProviderUnavailable", "The AI provider could not process the request.");
            }

            await using var stream = await res.Content.ReadAsStreamAsync(timeoutCts.Token);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token);
            return ParseCompletion(doc.RootElement, modelName);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("AI provider {Provider} timed out after {Seconds}s", ProviderName, timeout.TotalSeconds);
            return Error.Validation("Assistant.Timeout", "The AI service took too long to respond.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Network error reaching AI provider {Provider}", ProviderName);
            return Error.Validation("Assistant.NetworkError", "Could not reach the AI service.");
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Invalid JSON payload from AI provider {Provider}", ProviderName);
            return Error.Validation("Assistant.InvalidResponse", "Received an unreadable response from the AI service.");
        }
    }

    private (Uri? Endpoint, string Model, bool IsAzure) ResolveTarget(IntelliAssistOptions o)
    {
        var provider = ProviderName;
        var isAzure = string.Equals(provider, "AzureOpenAI", StringComparison.OrdinalIgnoreCase);

        var defaultModel = provider.ToUpperInvariant() switch
        {
            "GROQ" => "llama-3.3-70b-versatile",
            "OPENROUTER" => "meta-llama/llama-3.3-70b-instruct:free",
            "OLLAMA" => "llama3.2",
            "OPENAI" => "gpt-4o-mini",
            _ => "gemini-3.5-flash-lite",
        };
        var model = string.IsNullOrWhiteSpace(o.Model) ? defaultModel : o.Model.Trim();

        string rawUrl;
        if (isAzure)
        {
            var baseUrl = (o.Endpoint ?? string.Empty).TrimEnd('/');
            var apiVer = string.IsNullOrWhiteSpace(o.ApiVersion) ? "2024-08-01-preview" : o.ApiVersion.Trim();
            rawUrl = $"{baseUrl}/openai/deployments/{Uri.EscapeDataString(model)}/chat/completions?api-version={Uri.EscapeDataString(apiVer)}";
        }
        else if (!string.IsNullOrWhiteSpace(o.Endpoint))
        {
            rawUrl = o.Endpoint.Trim();
        }
        else
        {
            rawUrl = provider.ToUpperInvariant() switch
            {
                "GROQ" => "https://api.groq.com/openai/v1/chat/completions",
                "OPENROUTER" => "https://openrouter.ai/api/v1/chat/completions",
                "OLLAMA" => "http://localhost:11434/v1/chat/completions",
                "OPENAI" => "https://api.openai.com/v1/chat/completions",
                _ => "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
            };
        }

        return Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? (uri, model, isAzure)
            : (null, model, isAzure);
    }

    private static Dictionary<string, object?> BuildPayload(AiCompletionRequest request, string model, IntelliAssistOptions o)
    {
        var messages = request.Messages.Select(m =>
        {
            var obj = new Dictionary<string, object?> { ["role"] = m.Role };
            if (m.Content is not null) { obj["content"] = m.Content; }
            if (m.ToolCallId is not null) { obj["tool_call_id"] = m.ToolCallId; }
            if (m.ToolCalls is { Count: > 0 })
            {
                obj["tool_calls"] = m.ToolCalls.Select(tc =>
                {
                    var callObj = new Dictionary<string, object?>
                    {
                        ["id"] = tc.Id,
                        ["type"] = "function",
                        ["function"] = new { name = tc.Name, arguments = tc.ArgumentsJson },
                    };
                    if (!string.IsNullOrWhiteSpace(tc.ExtraContentJson))
                    {
                        callObj["extra_content"] = JsonSerializer.Deserialize<JsonElement>(tc.ExtraContentJson);
                    }
                    return callObj;
                }).ToList();
            }
            return obj;
        }).ToList();

        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = messages,
            ["temperature"] = Math.Clamp(o.Temperature, 0.0, 1.0),
            ["max_tokens"] = Math.Clamp(o.MaxOutputTokens, 100, 2000),
        };

        if (request.Tools is { Count: > 0 })
        {
            body["tools"] = request.Tools.Select(t => new
            {
                type = "function",
                function = new
                {
                    name = t.Name,
                    description = t.Description,
                    parameters = t.ParametersSchema,
                },
            }).ToList();
            body["tool_choice"] = "auto";
        }

        return body;
    }

    private static Result<AiCompletionResponse> ParseCompletion(JsonElement root, string defaultModel)
    {
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
        {
            return Error.Validation("Assistant.EmptyResponse", "The AI provider returned no choices.");
        }

        var first = choices[0];
        if (!first.TryGetProperty("message", out var msg))
        {
            return Error.Validation("Assistant.EmptyResponse", "The AI provider returned an invalid message.");
        }

        string? content = null;
        if (msg.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String)
        {
            content = contentEl.GetString();
        }

        var toolCalls = new List<AiToolCall>();
        if (msg.TryGetProperty("tool_calls", out var tcEl) && tcEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in tcEl.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                if (item.TryGetProperty("function", out var fn))
                {
                    var name = fn.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    var args = fn.TryGetProperty("arguments", out var aEl) ? aEl.GetString() ?? "{}" : "{}";
                    var extra = item.TryGetProperty("extra_content", out var exEl) ? exEl.GetRawText() : null;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        toolCalls.Add(new AiToolCall(id, name, args, extra));
                    }
                }
            }
        }

        var modelUsed = root.TryGetProperty("model", out var mEl) && mEl.ValueKind == JsonValueKind.String ? mEl.GetString() : defaultModel;
        return new AiCompletionResponse(content, toolCalls, modelUsed);
    }
}
