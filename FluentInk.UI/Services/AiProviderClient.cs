using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace FluentInk.UI.Services;

public sealed record AiModelInfo(
    string Id,
    string DisplayName,
    bool SupportsVision,
    bool SupportsTools,
    bool SupportsStreaming
);

public sealed record AiChatMessage(
    string Role,
    string Text,
    byte[]? ImagePngBytes = null
);

public sealed record AiChatRequest(
    AiProfile Profile,
    string? ApiKey,
    string SystemPrompt,
    IReadOnlyList<AiChatMessage> Messages,
    bool AllowVision = true,
    int MaxOutputTokens = 1600,
    double Temperature = 0.3
);

public sealed record AiChatResponse(
    bool Success,
    string Text,
    string ModelUsed,
    int PromptTokens,
    int CompletionTokens,
    AiErrorClassification? Error = null,
    string? WarningMessage = null,
    bool UsedTextOnlyFallback = false,
    bool SuggestFallbackModel = false
);

public sealed record AiConnectionTestResult(
    bool Success,
    string Message,
    long LatencyMs,
    AiErrorClassification? Error = null
);

public sealed class AiProviderClient : IDisposable
{
    public const int MaxRateLimitRetries = 3;

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public AiProviderClient(HttpClient? httpClient = null)
    {
        if (httpClient != null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(65) };
            _ownsHttp = true;
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    /// <summary>
    /// Tiny connectivity ping with NO user notes, no images, and no personal data.
    /// </summary>
    public async Task<AiConnectionTestResult> TestConnectionAsync(
        AiProfile profile,
        string? apiKey,
        CancellationToken ct = default
    )
    {
        if (profile.RequiresApiKey && string.IsNullOrWhiteSpace(apiKey))
        {
            var err = AiAgentGuard.ClassifyHttpError(401);
            return new(false, err.Hint, 0, err);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(18));

        var sw = Stopwatch.StartNew();
        var pingRequest = new AiChatRequest(
            Profile: profile,
            ApiKey: apiKey,
            SystemPrompt: "Connectivity check. Reply with OK.",
            Messages: [new AiChatMessage("user", "ping")],
            AllowVision: false,
            MaxOutputTokens: 12,
            Temperature: 0.0
        );

        var res = await SendSingleAttemptAsync(pingRequest, attachImages: false, timeoutCts.Token);
        sw.Stop();

        if (res.Success)
            return new(true, $"Connected ({sw.ElapsedMilliseconds} ms) · {profile.ModelId}", sw.ElapsedMilliseconds, null);

        var msg = AiAgentGuard.ScrubSecretsFromText(res.Error?.Hint ?? res.Text, apiKey);
        return new(false, msg, sw.ElapsedMilliseconds, res.Error);
    }

    public async Task<IReadOnlyList<AiModelInfo>> ListModelsAsync(
        AiProfile profile,
        string? apiKey,
        CancellationToken ct = default
    )
    {
        var fallback = PresetModelsFor(profile.Provider);
        if (profile.RequiresApiKey && string.IsNullOrWhiteSpace(apiKey))
            return fallback;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

        try
        {
            string baseUrl = NormalizeEndpoint(profile);
            string url = profile.Provider switch
            {
                AiProviderKind.Gemini => $"{baseUrl}/models",
                AiProviderKind.Claude => $"{baseUrl}/models",
                _ => $"{baseUrl}/models",
            };

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyAuthHeaders(req, profile, apiKey);

            using var resp = await _http.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
                return fallback;

            string json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            var parsed = ParseModelsList(profile.Provider, json);
            return parsed.Count > 0 ? parsed : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public async Task<AiChatResponse> SendChatAsync(
        AiChatRequest request,
        CancellationToken ct = default
    )
    {
        if (request.Profile.RequiresApiKey && string.IsNullOrWhiteSpace(request.ApiKey))
        {
            var authErr = AiAgentGuard.ClassifyHttpError(401);
            return new(false, authErr.Hint, request.Profile.ModelId, 0, 0, authErr);
        }

        bool hasImages = request.Messages.Any(m => m.ImagePngBytes is { Length: > 0 });
        bool attachImages = hasImages && request.AllowVision && request.Profile.SupportsVision;
        bool downgradedToTextOnly = hasImages && !attachImages;
        string? warning = downgradedToTextOnly
            ? "Model does not support Vision — sent OCR/text context only."
            : null;

        for (int attempt = 0; attempt <= MaxRateLimitRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await SendSingleAttemptAsync(request, attachImages, ct);
            if (result.Success)
            {
                return result with
                {
                    WarningMessage = warning ?? result.WarningMessage,
                    UsedTextOnlyFallback = downgradedToTextOnly || result.UsedTextOnlyFallback,
                };
            }

            // Automatic text-only fallback if model rejected image payload
            if (attachImages && result.Error?.SuggestTextOnlyFallback == true)
            {
                attachImages = false;
                downgradedToTextOnly = true;
                warning = "Model rejected image attachment — retried with text-only context.";
                continue;
            }

            // Automatic exponential backoff retry on HTTP 429 (max 3 retries)
            if (result.Error?.Kind == AiErrorKind.RateLimit429 && attempt < MaxRateLimitRetries)
            {
                int delayMs = (int)(1200 * Math.Pow(2, attempt));
                await Task.Delay(delayMs, ct);
                continue;
            }

            bool suggestFallback = result.Error?.SuggestFallback == true
                && !string.IsNullOrWhiteSpace(request.Profile.FallbackModelId)
                && !string.Equals(
                    request.Profile.ModelId,
                    request.Profile.FallbackModelId,
                    StringComparison.OrdinalIgnoreCase
                );

            return result with
            {
                Text = AiAgentGuard.ScrubSecretsFromText(result.Text, request.ApiKey),
                WarningMessage = warning,
                UsedTextOnlyFallback = downgradedToTextOnly,
                SuggestFallbackModel = suggestFallback,
            };
        }

        var rateErr = AiAgentGuard.ClassifyHttpError(429);
        return new(
            false,
            rateErr.Hint,
            request.Profile.ModelId,
            0,
            0,
            rateErr,
            warning,
            downgradedToTextOnly,
            SuggestFallbackModel: !string.IsNullOrWhiteSpace(request.Profile.FallbackModelId)
        );
    }

    public async Task<AiChatResponse> SendChatStreamAsync(
        AiChatRequest request,
        Action<string> onDelta,
        CancellationToken ct = default
    )
    {
        if (!request.Profile.SupportsStreaming)
            return await SendChatAsync(request, ct);

        if (request.Profile.RequiresApiKey && string.IsNullOrWhiteSpace(request.ApiKey))
        {
            var authErr = AiAgentGuard.ClassifyHttpError(401);
            return new(false, authErr.Hint, request.Profile.ModelId, 0, 0, authErr);
        }

        bool hasImages = request.Messages.Any(m => m.ImagePngBytes is { Length: > 0 });
        bool attachImages = hasImages && request.AllowVision && request.Profile.SupportsVision;
        bool downgradedToTextOnly = hasImages && !attachImages;
        string? warning = downgradedToTextOnly
            ? "Model does not support Vision — sent OCR/text context only."
            : null;

        var profile = request.Profile;
        string baseUrl = NormalizeEndpoint(profile);
        string url;
        string payloadJson;

        switch (profile.Provider)
        {
            case AiProviderKind.Gemini:
                url = $"{baseUrl}/models/{Uri.EscapeDataString(profile.ModelId)}:streamGenerateContent?alt=sse";
                payloadJson = BuildGeminiPayload(request, attachImages);
                break;
            case AiProviderKind.Claude:
                url = $"{baseUrl}/messages";
                payloadJson = BuildClaudePayload(request, attachImages, stream: true);
                break;
            default:
                url = $"{baseUrl}/chat/completions";
                payloadJson = BuildOpenAiPayload(request, attachImages, stream: true);
                break;
        }

        try
        {
            using var httpReq = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
            };
            ApplyAuthHeaders(httpReq, profile, request.ApiKey);
            httpReq.Headers.Accept.Clear();
            httpReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

            using var resp = await _http.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                string errBody = await resp.Content.ReadAsStringAsync(ct);
                var err = AiAgentGuard.ClassifyHttpError((int)resp.StatusCode, errBody);
                // Fallback to retry loop on 429 or unsupported vision payload
                if ((int)resp.StatusCode == 429 || err.SuggestTextOnlyFallback)
                    return await SendChatAsync(request, ct);

                string snippet = ExtractProviderErrorMessage(errBody);
                string message = string.IsNullOrWhiteSpace(snippet)
                    ? err.Hint
                    : $"{err.Hint} ({AiAgentGuard.ScrubSecretsFromText(snippet, request.ApiKey)})";
                bool suggestFallback = err.SuggestFallback
                    && !string.IsNullOrWhiteSpace(profile.FallbackModelId)
                    && !string.Equals(profile.ModelId, profile.FallbackModelId, StringComparison.OrdinalIgnoreCase);
                return new(false, AiAgentGuard.ScrubSecretsFromText(message, request.ApiKey), profile.ModelId, 0, 0, err, warning, downgradedToTextOnly, suggestFallback);
            }

            var contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!contentType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
            {
                string fullJson = await resp.Content.ReadAsStringAsync(ct);
                var parsed = ParseChatSuccess(profile, fullJson, request);
                if (parsed.Success && !string.IsNullOrEmpty(parsed.Text))
                    onDelta(parsed.Text);
                return parsed with { WarningMessage = warning ?? parsed.WarningMessage, UsedTextOnlyFallback = downgradedToTextOnly };
            }

            var fullText = new StringBuilder();
            int promptTokens = 0;
            int completionTokens = 0;

            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                string? line = await reader.ReadLineAsync(ct);
                if (line == null)
                    break;
                if (!line.StartsWith("data:", StringComparison.Ordinal))
                    continue;
                string data = line[5..].Trim();
                if (data.Length == 0 || data == "[DONE]")
                    continue;

                var (delta, pt, compTokens) = ParseSseChunk(profile.Provider, data);
                if (pt > 0) promptTokens = pt;
                if (compTokens > 0) completionTokens = compTokens;
                if (!string.IsNullOrEmpty(delta))
                {
                    fullText.Append(delta);
                    onDelta(delta);
                }
            }

            if (fullText.Length == 0)
                return await SendChatAsync(request, ct);

            return new(
                true,
                fullText.ToString().Trim(),
                profile.ModelId,
                promptTokens,
                completionTokens,
                WarningMessage: warning,
                UsedTextOnlyFallback: downgradedToTextOnly
            );
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return await SendChatAsync(request, ct);
        }
    }

    private static (string? Delta, int PromptTokens, int CompletionTokens) ParseSseChunk(AiProviderKind provider, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            int pt = 0, ct = 0;
            string? delta = null;

            switch (provider)
            {
                case AiProviderKind.Gemini:
                    if (root.TryGetProperty("candidates", out var cands) && cands.GetArrayLength() > 0)
                    {
                        var c0 = cands[0];
                        if (c0.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
                        {
                            var sb = new StringBuilder();
                            foreach (var p in parts.EnumerateArray())
                                if (p.TryGetProperty("text", out var txt))
                                    sb.Append(txt.GetString());
                            delta = sb.ToString();
                        }
                    }
                    if (root.TryGetProperty("usageMetadata", out var gmUsage))
                    {
                        if (gmUsage.TryGetProperty("promptTokenCount", out var ipt)) pt = ipt.GetInt32();
                        if (gmUsage.TryGetProperty("candidatesTokenCount", out var oct)) ct = oct.GetInt32();
                    }
                    break;

                case AiProviderKind.Claude:
                    if (root.TryGetProperty("type", out var evtType))
                    {
                        var kind = evtType.GetString();
                        if (kind == "content_block_delta" && root.TryGetProperty("delta", out var cDelta) && cDelta.TryGetProperty("text", out var cTxt))
                            delta = cTxt.GetString();
                        else if (kind == "message_start" && root.TryGetProperty("message", out var msg) && msg.TryGetProperty("usage", out var mUsage) && mUsage.TryGetProperty("input_tokens", out var cit))
                            pt = cit.GetInt32();
                        else if (kind == "message_delta" && root.TryGetProperty("usage", out var dUsage) && dUsage.TryGetProperty("output_tokens", out var cot))
                            ct = cot.GetInt32();
                    }
                    break;

                default:
                    if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                    {
                        var ch0 = choices[0];
                        if (ch0.TryGetProperty("delta", out var dObj) && dObj.TryGetProperty("content", out var dc))
                            delta = dc.GetString();
                    }
                    if (root.TryGetProperty("usage", out var oUsage))
                    {
                        if (oUsage.TryGetProperty("prompt_tokens", out var opt)) pt = opt.GetInt32();
                        if (oUsage.TryGetProperty("completion_tokens", out var oct2)) ct = oct2.GetInt32();
                    }
                    break;
            }
            return (delta, pt, ct);
        }
        catch
        {
            return (null, 0, 0);
        }
    }

    private async Task<AiChatResponse> SendSingleAttemptAsync(
        AiChatRequest request,
        bool attachImages,
        CancellationToken ct
    )
    {
        var profile = request.Profile;
        string baseUrl = NormalizeEndpoint(profile);
        string url;
        string payloadJson;

        switch (profile.Provider)
        {
            case AiProviderKind.Gemini:
                url = $"{baseUrl}/models/{Uri.EscapeDataString(profile.ModelId)}:generateContent";
                payloadJson = BuildGeminiPayload(request, attachImages);
                break;
            case AiProviderKind.Claude:
                url = $"{baseUrl}/messages";
                payloadJson = BuildClaudePayload(request, attachImages);
                break;
            default:
                url = $"{baseUrl}/chat/completions";
                payloadJson = BuildOpenAiPayload(request, attachImages);
                break;
        }

        try
        {
            using var httpReq = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
            };
            ApplyAuthHeaders(httpReq, profile, request.ApiKey);

            using var resp = await _http.SendAsync(httpReq, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
            {
                var err = AiAgentGuard.ClassifyHttpError((int)resp.StatusCode, body);
                string snippet = ExtractProviderErrorMessage(body);
                string message = string.IsNullOrWhiteSpace(snippet)
                    ? err.Hint
                    : $"{err.Hint} ({AiAgentGuard.ScrubSecretsFromText(snippet, request.ApiKey)})";
                return new(false, message, profile.ModelId, 0, 0, err);
            }

            return ParseChatSuccess(profile, body, request);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            var timeoutErr = AiAgentGuard.ClassifyHttpError(null, isTimeout: true);
            return new(false, timeoutErr.Hint, profile.ModelId, 0, 0, timeoutErr);
        }
        catch (HttpRequestException ex)
        {
            var netErr = AiAgentGuard.ClassifyHttpError(null);
            string detail = AiAgentGuard.ScrubSecretsFromText(ex.Message, request.ApiKey);
            return new(false, $"{netErr.Hint} ({detail})", profile.ModelId, 0, 0, netErr);
        }
        catch (Exception ex)
        {
            var unknownErr = AiAgentGuard.ClassifyHttpError(500);
            string detail = AiAgentGuard.ScrubSecretsFromText(ex.Message, request.ApiKey);
            return new(false, detail, profile.ModelId, 0, 0, unknownErr);
        }
    }

    private static string NormalizeEndpoint(AiProfile profile)
    {
        string url = string.IsNullOrWhiteSpace(profile.EndpointUrl)
            ? AiProfile.CreatePreset(profile.Provider).EndpointUrl
            : profile.EndpointUrl.Trim();
        return url.TrimEnd('/');
    }

    private static void ApplyAuthHeaders(HttpRequestMessage req, AiProfile profile, string? apiKey)
    {
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        switch (profile.Provider)
        {
            case AiProviderKind.Gemini:
                if (!string.IsNullOrWhiteSpace(apiKey))
                    req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
                break;
            case AiProviderKind.Claude:
                if (!string.IsNullOrWhiteSpace(apiKey))
                    req.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
                req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                break;
            default:
                if (!string.IsNullOrWhiteSpace(apiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                if (profile.Provider == AiProviderKind.OpenRouter)
                {
                    req.Headers.TryAddWithoutValidation("HTTP-Referer", "https://fluentink.app");
                    req.Headers.TryAddWithoutValidation("X-Title", "FluentInk");
                }
                break;
        }
    }

    private static string BuildGeminiPayload(AiChatRequest request, bool attachImages)
    {
        var contents = new List<object>();
        foreach (var msg in request.Messages)
        {
            string role = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "model"
                : "user";
            var parts = new List<object>();
            if (!string.IsNullOrEmpty(msg.Text))
                parts.Add(new { text = msg.Text });
            if (attachImages && msg.ImagePngBytes is { Length: > 0 })
            {
                parts.Add(new
                {
                    inlineData = new
                    {
                        mimeType = "image/png",
                        data = Convert.ToBase64String(msg.ImagePngBytes),
                    },
                });
            }
            if (parts.Count > 0)
                contents.Add(new { role, parts });
        }

        var body = new Dictionary<string, object>
        {
            ["contents"] = contents,
            ["generationConfig"] = new
            {
                temperature = request.Temperature,
                maxOutputTokens = request.MaxOutputTokens,
            },
        };
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            body["systemInstruction"] = new
            {
                parts = new object[] { new { text = request.SystemPrompt } },
            };
        }
        return JsonSerializer.Serialize(body);
    }

    private static string BuildOpenAiPayload(AiChatRequest request, bool attachImages, bool stream = false)
    {
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            messages.Add(new { role = "system", content = request.SystemPrompt });

        foreach (var msg in request.Messages)
        {
            string role = msg.Role.ToLowerInvariant() is "assistant" or "system" ? msg.Role.ToLowerInvariant() : "user";
            if (attachImages && msg.ImagePngBytes is { Length: > 0 } && role == "user")
            {
                var contentParts = new List<object>
                {
                    new { type = "text", text = msg.Text },
                    new
                    {
                        type = "image_url",
                        image_url = new { url = "data:image/png;base64," + Convert.ToBase64String(msg.ImagePngBytes) },
                    },
                };
                messages.Add(new { role, content = contentParts });
            }
            else
            {
                messages.Add(new { role, content = msg.Text });
            }
        }

        var body = new Dictionary<string, object>
        {
            ["model"] = request.Profile.ModelId,
            ["messages"] = messages,
            ["temperature"] = request.Temperature,
            ["max_tokens"] = request.MaxOutputTokens,
        };
        if (stream)
        {
            body["stream"] = true;
            if (request.Profile.Provider is AiProviderKind.OpenAI or AiProviderKind.OpenRouter)
                body["stream_options"] = new { include_usage = true };
        }
        return JsonSerializer.Serialize(body);
    }

    private static string BuildClaudePayload(AiChatRequest request, bool attachImages, bool stream = false)
    {
        var messages = new List<object>();
        foreach (var msg in request.Messages)
        {
            string role = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "assistant"
                : "user";
            if (attachImages && msg.ImagePngBytes is { Length: > 0 } && role == "user")
            {
                var contentBlocks = new List<object>
                {
                    new
                    {
                        type = "image",
                        source = new
                        {
                            type = "base64",
                            media_type = "image/png",
                            data = Convert.ToBase64String(msg.ImagePngBytes),
                        },
                    },
                    new { type = "text", text = msg.Text },
                };
                messages.Add(new { role, content = contentBlocks });
            }
            else
            {
                messages.Add(new { role, content = msg.Text });
            }
        }

        var body = new Dictionary<string, object>
        {
            ["model"] = request.Profile.ModelId,
            ["max_tokens"] = request.MaxOutputTokens,
            ["temperature"] = request.Temperature,
            ["messages"] = messages,
        };
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            body["system"] = request.SystemPrompt;
        if (stream)
            body["stream"] = true;

        return JsonSerializer.Serialize(body);
    }

    private static AiChatResponse ParseChatSuccess(AiProfile profile, string json, AiChatRequest request)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string text = string.Empty;
            int promptTokens = 0;
            int completionTokens = 0;

            if (profile.Provider == AiProviderKind.Gemini)
            {
                if (root.TryGetProperty("candidates", out var candidates)
                    && candidates.ValueKind == JsonValueKind.Array
                    && candidates.GetArrayLength() > 0
                    && candidates[0].TryGetProperty("content", out var contentObj)
                    && contentObj.TryGetProperty("parts", out var parts)
                    && parts.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var t))
                            sb.Append(t.GetString());
                    }
                    text = sb.ToString().Trim();
                }
                if (root.TryGetProperty("usageMetadata", out var usage))
                {
                    if (usage.TryGetProperty("promptTokenCount", out var pt))
                        promptTokens = pt.GetInt32();
                    if (usage.TryGetProperty("candidatesTokenCount", out var ct))
                        completionTokens = ct.GetInt32();
                }
            }
            else if (profile.Provider == AiProviderKind.Claude)
            {
                if (root.TryGetProperty("content", out var blocks))
                {
                    var sb = new StringBuilder();
                    foreach (var block in blocks.EnumerateArray())
                    {
                        if (block.TryGetProperty("text", out var t))
                            sb.Append(t.GetString());
                    }
                    text = sb.ToString().Trim();
                }
                if (root.TryGetProperty("usage", out var usage))
                {
                    if (usage.TryGetProperty("input_tokens", out var pt))
                        promptTokens = pt.GetInt32();
                    if (usage.TryGetProperty("output_tokens", out var ct))
                        completionTokens = ct.GetInt32();
                }
            }
            else
            {
                if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                {
                    var message = choices[0].GetProperty("message");
                    if (message.TryGetProperty("content", out var contentEl))
                        text = contentEl.GetString()?.Trim() ?? string.Empty;
                }
                if (root.TryGetProperty("usage", out var usage))
                {
                    if (usage.TryGetProperty("prompt_tokens", out var pt))
                        promptTokens = pt.GetInt32();
                    if (usage.TryGetProperty("completion_tokens", out var ct))
                        completionTokens = ct.GetInt32();
                }
            }

            if (promptTokens <= 0)
            {
                int totalChars = request.SystemPrompt.Length + request.Messages.Sum(m => m.Text.Length);
                promptTokens = Math.Max(1, totalChars / 4);
            }
            if (completionTokens <= 0 && text.Length > 0)
                completionTokens = Math.Max(1, text.Length / 4);

            return new(true, text, profile.ModelId, promptTokens, completionTokens);
        }
        catch (Exception ex)
        {
            var err = AiAgentGuard.ClassifyHttpError(500);
            return new(false, $"Invalid provider response: {ex.Message}", profile.ModelId, 0, 0, err);
        }
    }

    private static string ExtractProviderErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg))
                    return Truncate(msg.GetString() ?? string.Empty, 180);
                if (err.ValueKind == JsonValueKind.String)
                    return Truncate(err.GetString() ?? string.Empty, 180);
            }
            if (root.TryGetProperty("message", out var direct))
                return Truncate(direct.GetString() ?? string.Empty, 180);
        }
        catch
        {
        }
        return Truncate(body.Trim(), 140);
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    private static List<AiModelInfo> ParseModelsList(AiProviderKind provider, string json)
    {
        var list = new List<AiModelInfo>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (provider == AiProviderKind.Gemini && root.TryGetProperty("models", out var models))
            {
                foreach (var m in models.EnumerateArray())
                {
                    if (m.TryGetProperty("supportedGenerationMethods", out var methods))
                    {
                        bool supportsGen = false;
                        foreach (var method in methods.EnumerateArray())
                            if (method.GetString() == "generateContent")
                                supportsGen = true;
                        if (!supportsGen)
                            continue;
                    }
                    string rawName = m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    string id = rawName.StartsWith("models/", StringComparison.Ordinal)
                        ? rawName["models/".Length..]
                        : rawName;
                    if (string.IsNullOrWhiteSpace(id))
                        continue;
                    string display = m.TryGetProperty("displayName", out var d) ? d.GetString() ?? id : id;
                    list.Add(InferCapabilities(id, display, provider));
                }
            }
            else if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in data.EnumerateArray())
                {
                    string id = m.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(id))
                        continue;
                    string display = m.TryGetProperty("display_name", out var dn) ? dn.GetString() ?? id
                        : m.TryGetProperty("name", out var nm) ? nm.GetString() ?? id
                        : id;
                    list.Add(InferCapabilities(id, display, provider));
                }
            }
        }
        catch
        {
        }
        return list.Take(40).ToList();
    }

    public static AiModelInfo InferCapabilities(string id, string displayName, AiProviderKind provider)
    {
        string lower = id.ToLowerInvariant();
        bool vision = provider switch
        {
            AiProviderKind.Gemini => lower.Contains("gemini"),
            AiProviderKind.Claude => lower.Contains("claude-3") || lower.Contains("claude-4") || lower.Contains("sonnet") || lower.Contains("opus") || lower.Contains("haiku"),
            AiProviderKind.OpenAI => lower.Contains("gpt-4o") || lower.Contains("gpt-4.1") || lower.Contains("gpt-5") || lower.Contains("o3") || lower.Contains("o4") || lower.Contains("vision"),
            AiProviderKind.OpenRouter => lower.Contains("gemini") || lower.Contains("gpt-4o") || lower.Contains("claude-3") || lower.Contains("vision") || lower.Contains("vl"),
            _ => lower.Contains("llava") || lower.Contains("vision") || lower.Contains("vl") || lower.Contains("gemma3") || lower.Contains("minicpm-v"),
        };
        bool tools = !lower.Contains("embed") && !lower.Contains("whisper");
        return new(id, displayName, vision, tools, SupportsStreaming: true);
    }

    public static IReadOnlyList<AiModelInfo> PresetModelsFor(AiProviderKind provider) =>
        provider switch
        {
            AiProviderKind.Gemini =>
            [
                new("gemini-2.5-flash", "Gemini 2.5 Flash", true, true, true),
                new("gemini-2.5-pro", "Gemini 2.5 Pro", true, true, true),
                new("gemini-2.0-flash", "Gemini 2.0 Flash", true, true, true),
            ],
            AiProviderKind.OpenAI =>
            [
                new("gpt-4o-mini", "GPT-4o mini", true, true, true),
                new("gpt-4.1-mini", "GPT-4.1 mini", true, true, true),
                new("gpt-4o", "GPT-4o", true, true, true),
            ],
            AiProviderKind.Claude =>
            [
                new("claude-3-5-haiku-latest", "Claude 3.5 Haiku", true, true, true),
                new("claude-3-7-sonnet-latest", "Claude 3.7 Sonnet", true, true, true),
            ],
            AiProviderKind.OpenRouter =>
            [
                new("google/gemini-2.5-flash", "Gemini 2.5 Flash (OpenRouter)", true, true, true),
                new("openai/gpt-4o-mini", "GPT-4o mini (OpenRouter)", true, true, true),
                new("anthropic/claude-3.5-haiku", "Claude 3.5 Haiku (OpenRouter)", true, true, true),
            ],
            AiProviderKind.Ollama =>
            [
                new("qwen2.5:7b", "Qwen 2.5 7B (Local)", false, true, true),
                new("llama3.2:latest", "Llama 3.2 (Local)", false, true, true),
                new("gemma3:4b", "Gemma 3 4B Vision (Local)", true, false, true),
            ],
            AiProviderKind.LmStudio =>
            [
                new("local-model", "LM Studio Loaded Model", false, false, true),
            ],
            _ => [],
        };
}
