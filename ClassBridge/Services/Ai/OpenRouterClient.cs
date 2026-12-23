using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace ClassBridge.Services.Ai;

public sealed class OpenRouterOptions
{
    public string? ApiKey { get; set; }

    public string Model { get; set; } = "z-ai/glm-5.3:free";

    // Tried in order when the main model is busy or failing. Free models share
    // upstream quotas, so a busy one is common.
    public string[] FallbackModels { get; set; } =
    [
        "nvidia/nemotron-3-ultra-550b-a55b:free",
        "google/gemma-4-31b-it:free",
        "nvidia/nemotron-3.5-super-vl:free"
    ];
}

public sealed class AiUnavailableException(string message, bool retryable = true) : Exception(message)
{
    // False when another model will not help (bad key, no credits).
    public bool Retryable { get; } = retryable;
}

// OpenRouter's OpenAI-compatible chat completions endpoint.
public sealed class OpenRouterClient(HttpClient http, Microsoft.Extensions.Options.IOptions<OpenRouterOptions> options,
    AiKeyStore keys, ILogger<OpenRouterClient> logger)
{
    public const string HttpClientName = "OpenRouter";

    private readonly OpenRouterOptions _options = options.Value;

    public async Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) =>
        await keys.GetKeyAsync(cancellationToken) is not null;

    // Asks OpenRouter about a key without using any credit. False: it was rejected.
    // Null: OpenRouter could not be asked, so nothing is known about the key.
    public async Task<bool?> CheckKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "key");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return false;
            return response.IsSuccessStatusCode ? true : null;
        }
        catch (Exception ex) when ((ex is HttpRequestException or OperationCanceledException) &&
                                   !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The AI key could not be checked");
            return null;
        }
    }

    // Returns the assistant message object (content and/or tool_calls).
    // keepTrying (the chat assistants): when every model is busy, wait and go round again
    // instead of giving up, so the user just sees it loading. Stops after MaxWait, when the
    // caller cancels, or on a failure retrying cannot fix (bad key, no credits).
    public async Task<JsonObject> ChatAsync(JsonArray messages, JsonArray? tools, CancellationToken cancellationToken,
        bool keepTrying = false)
    {
        if (!keepTrying) return await ChatOnceAsync(messages, tools, cancellationToken);

        var started = DateTime.UtcNow;
        var pause = TimeSpan.FromSeconds(2);
        while (true)
        {
            try
            {
                return await ChatOnceAsync(messages, tools, cancellationToken);
            }
            catch (AiUnavailableException ex) when (ex.Retryable && DateTime.UtcNow - started < MaxWait)
            {
                logger.LogInformation("All AI models are busy; trying again in {Seconds}s", pause.TotalSeconds);
            }

            await Task.Delay(pause, cancellationToken);
            pause = TimeSpan.FromSeconds(Math.Min(pause.TotalSeconds * 1.5, 15));
        }
    }

    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(10);

    private async Task<JsonObject> ChatOnceAsync(JsonArray messages, JsonArray? tools, CancellationToken cancellationToken)
    {
        // Read here so that a key changed in the admin panel also reaches a chat
        // that is already waiting for a busy model.
        var key = await keys.GetKeyAsync(cancellationToken)
            ?? throw new AiUnavailableException("The AI assistant is not set up yet.", retryable: false);

        // The main model gets a second try after a short pause, then each fallback once.
        var attempts = new List<string> { _options.Model, _options.Model };
        attempts.AddRange(_options.FallbackModels.Where(m => !string.IsNullOrWhiteSpace(m) && m != _options.Model));

        AiUnavailableException? last = null;
        for (var i = 0; i < attempts.Count; i++)
        {
            if (i == 1) await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            try
            {
                return await SendAsync(key, attempts[i], messages, tools, cancellationToken);
            }
            catch (AiUnavailableException ex) when (ex.Retryable)
            {
                last = ex;
            }
        }

        throw last!;
    }

    private async Task<JsonObject> SendAsync(string key, string model, JsonArray messages, JsonArray? tools,
        CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages.DeepClone(),
            ["temperature"] = 0.4
        };
        if (tools is { Count: > 0 })
        {
            body["tools"] = tools.DeepClone();
            body["tool_choice"] = "auto";
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Add("X-Title", "ClassBridge");

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "OpenRouter request failed");
            throw new AiUnavailableException("The AI service could not be reached. Try again in a moment.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiUnavailableException("The AI service took too long to answer. Try again in a moment.");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("OpenRouter {Model} returned {Status}: {Body}", model, (int)response.StatusCode,
                    text.Length > 500 ? text[..500] : text);
                throw response.StatusCode switch
                {
                    HttpStatusCode.TooManyRequests => new AiUnavailableException(
                        "The free AI model is busy right now. Try again in a minute."),
                    HttpStatusCode.Unauthorized => new AiUnavailableException(
                        "The AI key was rejected. Ask the administrator to check it.", retryable: false),
                    HttpStatusCode.PaymentRequired => new AiUnavailableException(
                        "The AI account has run out of free requests for today.", retryable: false),
                    _ => new AiUnavailableException("The AI service could not answer right now. Try again in a moment.")
                };
            }

            var json = JsonNode.Parse(text) as JsonObject;
            // OpenRouter can report provider errors inside a 200 response.
            if (json?["error"] is JsonObject)
            {
                logger.LogWarning("OpenRouter {Model} error: {Body}", model, text.Length > 500 ? text[..500] : text);
                throw new AiUnavailableException("The AI service could not answer right now. Try again in a moment.");
            }

            if (json?["choices"]?[0]?["message"] is not JsonObject message)
            {
                throw new AiUnavailableException("The AI service sent an empty answer. Try again.");
            }

            return message;
        }
    }
}
