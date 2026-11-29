using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AIHealthCareAgentPrj.Services;

public class HealthcareAgentService(
    IHttpClientFactory httpClientFactory,
    IOptions<AiSettings> options,
    IWebHostEnvironment environment,
    ILogger<HealthcareAgentService> logger)
{
    private const string PineconeControlPlaneUrl = "https://api.pinecone.io";
    private const string PineconeApiVersion = "2025-01";
    private const string GeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/models";
    private const int MaxHistoryMessages = 10;
    private const string GreetingReply = "Hello. I am your AI healthcare assistant. How can I help you today?";
    private const string NoInfoReply = "I don't have information on that topic in my knowledge base.";

    private static readonly HashSet<string> Greetings = new(StringComparer.OrdinalIgnoreCase)
    {
        "hi", "hii", "hello", "hey", "hey there", "hi there", "hello there", "hola", "namaste",
        "good morning", "good afternoon", "good evening", "good day",
        "how are you", "how r u", "whats up", "what's up", "sup", "yo"
    };

    // Field names Pinecone records may use for their text content.
    private static readonly string[] TextFields = ["description", "desc", "chunk_text", "content", "body", "page_content", "text"];

    private static string? cachedIndexHost;
    private static readonly ConcurrentDictionary<string, string> CachedDocuments = new();

    private readonly AiSettings settings = options.Value;

    public sealed record ChatMessage(string Role, string Text);

    private sealed record PineconeMatch(string? Description, string? DocumentUrl);

    public List<ChatMessage> Messages { get; } = [new("Agent", GreetingReply)];

    public bool IsBusy { get; private set; }

    public async Task SendMessageAsync(string userInput, CancellationToken cancellationToken = default)
    {
        var question = userInput.Trim();
        if (question.Length == 0 || IsBusy)
        {
            return;
        }

        var history = Messages.TakeLast(MaxHistoryMessages).ToList();
        Messages.Add(new ChatMessage("You", question));

        if (IsGreeting(question))
        {
            Messages.Add(new ChatMessage("Agent", GreetingReply));
            return;
        }

        var missingKey = GetMissingKeyName();
        if (missingKey is not null)
        {
            Messages.Add(new ChatMessage("Agent", $"The assistant is not configured. Set AiSettings:{missingKey} in appsettings.json (or the AiSettings__{missingKey} environment variable) and restart."));
            return;
        }

        IsBusy = true;
        try
        {
            var instructions = await File.ReadAllTextAsync(Path.Combine(environment.ContentRootPath, settings.InstructionFile), cancellationToken);

            // Find the best knowledge-base entry; use its linked GitHub document if it has one.
            var match = await SearchBestMatchAsync(question, cancellationToken);
            var context = match?.Description ?? string.Empty;
            if (match?.DocumentUrl is not null)
            {
                context = await GetGitHubDocumentAsync(match.DocumentUrl, cancellationToken);
            }

            var answer = await GenerateAnswerAsync(instructions, history, question, match?.Description, context, cancellationToken);
            Messages.Add(new ChatMessage("Agent", answer));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to generate an answer for question: {Question}", question);
            Messages.Add(new ChatMessage("Agent", "Sorry, I couldn't process your request right now. Please try again shortly."));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string? GetMissingKeyName()
    {
        if (string.IsNullOrWhiteSpace(settings.GeminiApiKey))
        {
            return nameof(AiSettings.GeminiApiKey);
        }

        return string.IsNullOrWhiteSpace(settings.PineconeApiKey) ? nameof(AiSettings.PineconeApiKey) : null;
    }

    private async Task<PineconeMatch?> SearchBestMatchAsync(string question, CancellationToken cancellationToken)
    {
        var host = await GetIndexHostAsync(cancellationToken);
        var pineconeNamespace = string.IsNullOrWhiteSpace(settings.PineconeNamespace) ? "__default__" : settings.PineconeNamespace;

        var body = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["inputs"] = new JsonObject { ["text"] = question },
                ["top_k"] = settings.PineconeTopK
            },
            ["fields"] = new JsonArray("*")
        };

        var url = $"https://{host}/records/namespaces/{Uri.EscapeDataString(pineconeNamespace)}/search";
        var response = await SendPineconeAsync(HttpMethod.Post, url, body, cancellationToken);

        var best = response?["result"]?["hits"]?.AsArray()
            .OfType<JsonNode>()
            .OrderByDescending(hit => hit["_score"]?.GetValue<double>() ?? 0)
            .FirstOrDefault();

        if (best is null || (best["_score"]?.GetValue<double>() ?? 0) < settings.PineconeMinScore)
        {
            return null;
        }

        var fields = best["fields"]?.AsObject();
        return new PineconeMatch(FindText(fields), FindGitHubUrl(fields));
    }

    private async Task<string> GetIndexHostAsync(CancellationToken cancellationToken)
    {
        if (cachedIndexHost is not null)
        {
            return cachedIndexHost;
        }

        var response = await SendPineconeAsync(HttpMethod.Get, $"{PineconeControlPlaneUrl}/indexes/{settings.PineconeIndexName}", null, cancellationToken);
        cachedIndexHost = response?["host"]?.GetValue<string>()
            ?? throw new InvalidOperationException($"Could not resolve host for Pinecone index '{settings.PineconeIndexName}'.");

        return cachedIndexHost;
    }

    private async Task<string> GetGitHubDocumentAsync(string url, CancellationToken cancellationToken)
    {
        var rawUrl = ToRawGitHubUrl(url);
        if (CachedDocuments.TryGetValue(rawUrl, out var cached))
        {
            return cached;
        }

        var content = await httpClientFactory.CreateClient().GetStringAsync(rawUrl, cancellationToken);
        CachedDocuments[rawUrl] = content;
        return content;
    }

    private async Task<string> GenerateAnswerAsync(
        string instructions,
        List<ChatMessage> history,
        string question,
        string? description,
        string context,
        CancellationToken cancellationToken)
    {
        // The first history item is the greeting, so it is skipped.
        var contents = new JsonArray();
        foreach (var message in history.Skip(1))
        {
            contents.Add(TextContent(message.Role == "You" ? "user" : "model", message.Text));
        }

        contents.Add(TextContent("user", BuildPrompt(question, description, context)));

        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray(new JsonObject { ["text"] = instructions })
            },
            ["contents"] = contents,
            ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = settings.GeminiMaxOutputTokens }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{GeminiBaseUrl}/{settings.GeminiModel}:generateContent");
        request.Headers.Add("x-goog-api-key", settings.GeminiApiKey);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        var json = await SendAsync(request, "Gemini", cancellationToken);

        var parts = JsonNode.Parse(json)?["candidates"]?[0]?["content"]?["parts"]?.AsArray();
        var answer = parts is null
            ? string.Empty
            : string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? string.Empty));

        return string.IsNullOrWhiteSpace(answer) ? NoInfoReply : answer.Trim();
    }

    private async Task<JsonNode?> SendPineconeAsync(HttpMethod method, string url, JsonObject? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Api-Key", settings.PineconeApiKey);
        request.Headers.Add("X-Pinecone-API-Version", PineconeApiVersion);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        return JsonNode.Parse(await SendAsync(request, "Pinecone", cancellationToken));
    }

    private async Task<string> SendAsync(HttpRequestMessage request, string serviceName, CancellationToken cancellationToken)
    {
        using var response = await httpClientFactory.CreateClient().SendAsync(request, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{serviceName} request failed ({(int)response.StatusCode}): {json}");
        }

        return json;
    }

    private static JsonObject TextContent(string role, string text) => new()
    {
        ["role"] = role,
        ["parts"] = new JsonArray(new JsonObject { ["text"] = text })
    };

    private static string BuildPrompt(string question, string? description, string context)
    {
        var prompt = new StringBuilder("Retrieved context from the knowledge base:\n");
        if (string.IsNullOrWhiteSpace(context))
        {
            prompt.AppendLine("(no relevant context found)");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(description))
            {
                prompt.AppendLine($"Topic: {description}");
            }
            prompt.AppendLine(context);
        }

        prompt.AppendLine();
        prompt.AppendLine($"User question: {question}");
        return prompt.ToString();
    }

    private static string? FindText(JsonObject? fields)
    {
        if (fields is null)
        {
            return null;
        }

        foreach (var name in TextFields)
        {
            var match = fields.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase));
            if (match.Value is JsonValue value && value.TryGetValue<string>(out var text))
            {
                return text;
            }
        }

        return null;
    }

    private static string? FindGitHubUrl(JsonObject? fields)
    {
        if (fields is null)
        {
            return null;
        }

        foreach (var field in fields)
        {
            if (field.Value is JsonValue value
                && value.TryGetValue<string>(out var text)
                && text.Contains("github", StringComparison.OrdinalIgnoreCase)
                && Uri.IsWellFormedUriString(text, UriKind.Absolute))
            {
                return text;
            }
        }

        return null;
    }

    private static bool IsGreeting(string text)
    {
        var normalized = new string(text.Where(c => char.IsLetter(c) || char.IsWhiteSpace(c) || c == '\'').ToArray());
        normalized = string.Join(' ', normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return Greetings.Contains(normalized);
    }

    // https://github.com/{owner}/{repo}/blob/{branch}/{path} -> https://raw.githubusercontent.com/{owner}/{repo}/{branch}/{path}
    private static string ToRawGitHubUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        var segments = uri.AbsolutePath.Trim('/').Split('/');
        if (segments.Length > 4 && segments[2] == "blob")
        {
            return $"https://raw.githubusercontent.com/{segments[0]}/{segments[1]}/{string.Join('/', segments.Skip(3))}";
        }

        return url;
    }
}
