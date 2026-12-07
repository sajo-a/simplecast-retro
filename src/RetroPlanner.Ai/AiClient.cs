using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RetroPlanner.Data;
using RetroPlanner.Data.Ai;

namespace RetroPlanner.Ai;

/// <summary>The steps of one AI request, shown to the user as they happen.</summary>
public enum AiStage
{
    Sending,
    Connected,
    Awaiting,
    Processing,
}

/// <summary>Why a request failed, so the screen can name the problem and what to do.</summary>
public enum AiErrorKind
{
    NoKey,
    BadKey,
    NotAllowed,
    NotFound,
    BadRequest,
    RateLimited,
    ServiceBusy,
    ServiceError,
    TimedOut,
    Cancelled,
    CannotConnect,
    SecureConnection,
    Refused,
    ReplyTooLong,
    Unreadable,
}

/// <summary>A failed AI request. The message never contains the key.</summary>
public sealed class AiException(AiErrorKind kind, string message) : Exception(message)
{
    public AiErrorKind Kind { get; } = kind;
}

/// <summary>A completed request: the advice, the raw reply text and how it went.</summary>
public sealed record AiResult(AiAnswer Answer, string Reply, string Model, double Seconds, bool Repaired);

/// <summary>
/// Sends a payload to the user's AI service and reads the advice. One time limit bounds the
/// whole request, retries and repair included, and stops a reply that trickles in.
/// </summary>
public sealed class AiClient(HttpMessageHandler? handler = null)
{
    /// <summary>The Anthropic API version this client is written for.</summary>
    public const string AnthropicVersion = AiConnection.DefaultAnthropicVersion;

    public const int MaxReplyBytes = 4 * 1024 * 1024;
    private const int AnthropicMaxTokens = 16000;
    private static readonly TimeSpan RetryWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(10);

    /// <summary>Tests only: a shorter limit than the 60-second minimum a connection allows.</summary>
    internal TimeSpan? LimitForTests { get; init; }

    public async Task<AiResult> AskAsync(
        AiConnection connection, string? key, AiPayload payload, IProgress<AiStage>? progress, CancellationToken cancel)
    {
        var problems = connection.Problems().ToList();
        if (problems.Count > 0)
        {
            throw new AiException(AiErrorKind.BadRequest, string.Join(" ", problems));
        }

        if (string.IsNullOrWhiteSpace(key) && !connection.IsLocal)
        {
            throw new AiException(AiErrorKind.NoKey, $"No key is saved for '{connection.Name}'. Open AI settings and enter the key.");
        }

        var clock = Stopwatch.StartNew();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(LimitForTests ?? TimeSpan.FromSeconds(connection.TimeoutSeconds));
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = Timeout.InfiniteTimeSpan;

        try
        {
            var messages = new List<(string Role, string Text)> { ("user", payload.User) };
            var (reply, model) = await SendWithRetry(http, connection, key, payload.System, messages, progress, limit.Token);
            progress?.Report(AiStage.Processing);
            var answer = AiAnswerParser.TryParse(reply, payload.SkuCodes, out string? failure);
            if (answer is not null)
            {
                return new AiResult(answer, reply, model, clock.Elapsed.TotalSeconds, false);
            }

            // One repair: show the model its reply could not be read and ask again, within the same limit.
            messages.Add(("assistant", reply));
            messages.Add(("user", $"Your reply could not be read: {failure} Reply again with only the JSON object in the shape the instruction gives, for the same items."));
            var (second, model2) = await SendWithRetry(http, connection, key, payload.System, messages, progress, limit.Token);
            progress?.Report(AiStage.Processing);
            answer = AiAnswerParser.TryParse(second, payload.SkuCodes, out failure);
            return answer is null
                ? throw new AiException(AiErrorKind.Unreadable, $"The AI's reply could not be read, even after asking again: {failure}")
                : new AiResult(answer, reply + "\n\n--- Reply after asking again ---\n" + second, model2, clock.Elapsed.TotalSeconds, true);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw new AiException(AiErrorKind.Cancelled, "The request was cancelled. Nothing was saved.");
        }
        catch (OperationCanceledException)
        {
            throw new AiException(AiErrorKind.TimedOut,
                $"No complete answer within the time limit of {connection.TimeoutSeconds} seconds. Try fewer SKUs, or raise the limit in AI settings.");
        }
    }

    private async Task<(string Reply, string Model)> SendWithRetry(
        HttpClient http, AiConnection connection, string? key, string system, List<(string Role, string Text)> messages,
        IProgress<AiStage>? progress, CancellationToken token)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await SendOnce(http, connection, key, system, messages, progress, token);
            }
            catch (TransientException ex) when (attempt < 3)
            {
                await Task.Delay(ex.RetryAfter ?? (LimitForTests is null ? RetryWait : TimeSpan.FromMilliseconds(50)), token);
            }
            catch (TransientException ex)
            {
                throw ex.Final;
            }
        }
    }

    private static async Task<(string Reply, string Model)> SendOnce(
        HttpClient http, AiConnection connection, string? key, string system, List<(string Role, string Text)> messages,
        IProgress<AiStage>? progress, CancellationToken token)
    {
        using var request = BuildRequest(connection, key, system, messages);
        progress?.Report(AiStage.Sending);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        }
        catch (HttpRequestException ex)
        {
            var named = Connection(ex, connection, key);
            throw named.Kind == AiErrorKind.CannotConnect && ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset or SocketError.TimedOut }
                ? new TransientException(named, null)
                : named;
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                string body = await ReadLimited(response, token);
                var error = Status(response.StatusCode, ErrorText(body), connection, key);
                if (error.Kind is AiErrorKind.RateLimited or AiErrorKind.ServiceBusy)
                {
                    throw new TransientException(error, RetryAfter(response));
                }

                throw error;
            }

            progress?.Report(AiStage.Connected);
            progress?.Report(AiStage.Awaiting);
            string text = await ReadLimited(response, token);
            return connection.Format == AiFormat.AnthropicMessages ? ReadAnthropic(text, connection) : ReadOpenAi(text, connection);
        }
    }

    internal static HttpRequestMessage BuildRequest(AiConnection connection, string? key, string system, List<(string Role, string Text)> messages)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, connection.Endpoint);
        JsonObject body;
        if (connection.Format == AiFormat.AnthropicMessages)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                request.Headers.Add("x-api-key", key);
            }

            request.Headers.Add("anthropic-version", connection.EffectiveApiVersion);
            body = new JsonObject
            {
                ["model"] = connection.Model,
                ["max_tokens"] = AnthropicMaxTokens,
                ["system"] = system,
                ["messages"] = Messages(messages),
            };
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                if (IsAzure(connection.Endpoint))
                {
                    request.Headers.Add("api-key", key);
                }
                else
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                }
            }

            var all = new List<(string, string)> { ("system", system) };
            all.AddRange(messages);
            body = new JsonObject
            {
                ["model"] = connection.Model,
                ["messages"] = Messages(all),
            };
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return request;
    }

    private static JsonArray Messages(IEnumerable<(string Role, string Text)> messages) =>
        new(messages.Select(m => (JsonNode)new JsonObject { ["role"] = m.Role, ["content"] = m.Text }).ToArray());

    internal static bool IsAzure(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && (uri.Host.EndsWith(".openai.azure.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase));

    private static (string, string) ReadAnthropic(string text, AiConnection connection)
    {
        var root = ParseReply(text);
        string stop = root?["stop_reason"]?.GetValue<string>() ?? string.Empty;
        if (stop == "refusal")
        {
            throw new AiException(AiErrorKind.Refused, "The AI service declined this request. Nothing was saved.");
        }

        string reply = string.Concat((root?["content"] as JsonArray ?? [])
            .Where(b => b?["type"]?.GetValue<string>() == "text")
            .Select(b => b?["text"]?.GetValue<string>() ?? string.Empty));
        if (stop == "max_tokens" && AiAnswerParser.TryParse(reply, [], out _) is null)
        {
            throw new AiException(AiErrorKind.ReplyTooLong, "The AI's reply was cut off because it was too long. Send fewer SKUs at a time.");
        }

        return reply.Trim().Length == 0
            ? throw new AiException(AiErrorKind.Unreadable, "The AI service answered with no text.")
            : (reply, root?["model"]?.GetValue<string>() ?? connection.Model);
    }

    private static (string, string) ReadOpenAi(string text, AiConnection connection)
    {
        var root = ParseReply(text);
        var choice = (root?["choices"] as JsonArray)?.FirstOrDefault();
        string finish = choice?["finish_reason"]?.GetValue<string>() ?? string.Empty;
        if (finish == "content_filter")
        {
            throw new AiException(AiErrorKind.Refused, "The AI service declined this request (content filter). Nothing was saved.");
        }

        var content = choice?["message"]?["content"];
        string reply = content switch
        {
            JsonValue v when v.TryGetValue(out string? s) => s ?? string.Empty,
            JsonArray parts => string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? string.Empty)),
            _ => string.Empty,
        };
        if (choice?["message"]?["refusal"] is JsonValue refusal && refusal.TryGetValue(out string? why) && !string.IsNullOrWhiteSpace(why))
        {
            throw new AiException(AiErrorKind.Refused, "The AI service declined this request. Nothing was saved.");
        }

        if (finish == "length")
        {
            throw new AiException(AiErrorKind.ReplyTooLong, "The AI's reply was cut off because it was too long. Send fewer SKUs at a time.");
        }

        return reply.Trim().Length == 0
            ? throw new AiException(AiErrorKind.Unreadable, "The AI service answered with no text.")
            : (reply, root?["model"]?.GetValue<string>() ?? connection.Model);
    }

    private static JsonNode? ParseReply(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            throw new AiException(AiErrorKind.Unreadable,
                "The service's answer was not in the expected format. Check the endpoint address and the format (OpenAI-compatible or Anthropic Messages).");
        }
    }

    private static async Task<string> ReadLimited(HttpResponseMessage response, CancellationToken token)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > MaxReplyBytes)
            {
                throw new AiException(AiErrorKind.ReplyTooLong, $"The service sent more than {MaxReplyBytes / (1024 * 1024)} MB. Nothing was saved.");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>The service's own error text, from {"error":{"message":...}} or {"error":"..."}.</summary>
    private static string ErrorText(string body)
    {
        try
        {
            var node = JsonNode.Parse(body);
            var error = node?["error"];
            string? text = error is JsonValue v ? v.GetValue<string>() : error?["message"]?.GetValue<string>();
            text ??= node?["message"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text.Length > 300 ? text[..300] + "..." : text;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not JSON: fall through to no detail.
        }

        return string.Empty;
    }

    private static AiException Status(HttpStatusCode code, string detail, AiConnection connection, string? key)
    {
        string said = detail.Length > 0 ? $" The service said: {Scrub(detail, key)}" : string.Empty;
        int n = (int)code;
        var (kind, text) = n switch
        {
            401 => (AiErrorKind.BadKey, $"The key for '{connection.Name}' was not accepted (401). Check it in AI settings."),
            403 => (AiErrorKind.NotAllowed, "The key is not allowed to use this model or endpoint (403)."),
            404 => (AiErrorKind.NotFound, $"The endpoint or the model '{connection.Model}' was not found (404). Check both in AI settings."),
            408 => (AiErrorKind.ServiceBusy, "The service took too long and gave up (408)."),
            413 => (AiErrorKind.BadRequest, "The request is too large for this service (413). Send fewer SKUs."),
            429 => (AiErrorKind.RateLimited, "The service's rate or spending limit was reached (429). Wait a little, or check your plan with the provider."),
            529 or 503 or 502 or 504 => (AiErrorKind.ServiceBusy, $"The service is busy or unavailable ({n}). Try again in a few minutes."),
            >= 500 => (AiErrorKind.ServiceError, $"The service had an internal error ({n}). Try again later."),
            _ => (AiErrorKind.BadRequest, $"The service refused the request ({n}). Check the model name and format in AI settings."),
        };
        return new AiException(kind, text + said);
    }

    private static AiException Connection(HttpRequestException ex, AiConnection connection, string? key)
    {
        string host = Uri.TryCreate(connection.Endpoint, UriKind.Absolute, out var uri) ? uri.Host : connection.Endpoint;
        if (ex.InnerException is AuthenticationException || ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            return new AiException(AiErrorKind.SecureConnection,
                $"A secure connection to {host} could not be made. A firewall, proxy or antivirus may be inspecting https traffic.");
        }

        return ex.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => new AiException(AiErrorKind.CannotConnect,
                $"{host} could not be found. Check the endpoint address and your internet connection."),
            HttpRequestError.ConnectionError when connection.IsLocal => new AiException(AiErrorKind.CannotConnect,
                $"Nothing is answering at {connection.Endpoint}. Start the local AI service (for example Ollama or LM Studio) and try again."),
            _ => new AiException(AiErrorKind.CannotConnect,
                $"Could not connect to {host}: {Scrub(ex.Message, key)} A firewall or proxy may be blocking it."),
        };
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var delta = response.Headers.RetryAfter?.Delta;
        return delta is TimeSpan d && d > TimeSpan.Zero ? (d < MaxRetryWait ? d : MaxRetryWait) : null;
    }

    /// <summary>Removes the key from any text shown or stored.</summary>
    public static string Scrub(string text, string? key) =>
        string.IsNullOrEmpty(key) || key.Length < 4 ? text : text.Replace(key, "[key removed]", StringComparison.Ordinal);

    private sealed class TransientException(AiException final, TimeSpan? retryAfter) : Exception(final.Message)
    {
        public AiException Final { get; } = final;

        public TimeSpan? RetryAfter { get; } = retryAfter;
    }
}
