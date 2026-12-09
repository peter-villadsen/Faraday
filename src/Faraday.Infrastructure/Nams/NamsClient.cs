using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Faraday.Core;

namespace Faraday.Infrastructure.Nams;

/// <summary>Raised for a NAMS error response; <see cref="StatusCode"/> and NAMS's own message included.</summary>
public sealed class NamsException(HttpStatusCode statusCode, string message)
    : Exception($"NAMS {(int)statusCode} {statusCode}: {message}")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    /// <summary>Worth trying again later: rate limited, or NAMS or its database briefly unavailable.</summary>
    public bool IsTransient => StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
        || (int)StatusCode >= 500 || StatusCode == HttpStatusCode.FailedDependency;
}

/// <summary>
/// A thin client for the parts of the NAMS REST API Faraday uses. The key, workspace and base URL
/// are read from <see cref="FaradaySettings"/> on every call, so they can change at run time.
/// </summary>
public sealed class NamsClient(IHttpClientFactory httpFactory, FaradaySettings settings)
{
    /// <summary>The name of the <see cref="HttpClient"/> registered for NAMS.</summary>
    public const string HttpClientName = "nams";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public bool IsConfigured => settings.HasNams;

    private string? UserId => string.IsNullOrWhiteSpace(settings.NamsUserId) ? null : settings.NamsUserId.Trim();

    // ------------------------------------------------------------------ conversations and messages

    internal Task<NamsConversation> CreateConversationAsync(CancellationToken ct) =>
        SendAsync<NamsConversation>(HttpMethod.Post, "conversations",
            new NamsCreateConversationRequest(UserId, new() { ["app"] = "Faraday" }), ct);

    internal Task<NamsMessage> AddMessageAsync(string conversationId, string content, Dictionary<string, string>? metadata, CancellationToken ct) =>
        SendAsync<NamsMessage>(HttpMethod.Post, $"conversations/{Uri.EscapeDataString(conversationId)}/messages",
            new NamsAddMessageRequest("user", content, metadata), ct);

    internal Task<NamsExtractionStatusResponse> GetExtractionStatusAsync(string conversationId, CancellationToken ct) =>
        SendAsync<NamsExtractionStatusResponse>(HttpMethod.Get,
            $"conversations/{Uri.EscapeDataString(conversationId)}/extraction-status", null, ct);

    internal Task<NamsMessagesResponse> SearchMessagesAsync(string query, int limit, CancellationToken ct) =>
        SendAsync<NamsMessagesResponse>(HttpMethod.Post, "messages/search",
            new NamsSearchMessagesRequest(query, UserId, limit), ct);

    // ------------------------------------------------------------------ entities

    /// <summary>Entities created or updated since <paramref name="since"/>, newest first.</summary>
    internal Task<NamsEntitiesResponse> GetEntitiesUpdatedSinceAsync(DateTimeOffset since, int limit, CancellationToken ct)
    {
        var query = $"entities?sort=updatedAt&order=desc&limit={limit}&from={Uri.EscapeDataString(since.UtcDateTime.ToString("O"))}";
        if (UserId is { } user) query += $"&userId={Uri.EscapeDataString(user)}";
        return SendAsync<NamsEntitiesResponse>(HttpMethod.Get, query, null, ct);
    }

    /// <summary>One page of this user's entities, newest first; pass the previous page's next_cursor.</summary>
    internal Task<NamsEntitiesResponse> ListEntitiesAsync(string? cursor, int limit, CancellationToken ct)
    {
        var query = $"entities?sort=updatedAt&order=desc&limit={limit}";
        if (!string.IsNullOrEmpty(cursor)) query += $"&cursor={Uri.EscapeDataString(cursor)}";
        if (UserId is { } user) query += $"&userId={Uri.EscapeDataString(user)}";
        return SendAsync<NamsEntitiesResponse>(HttpMethod.Get, query, null, ct);
    }

    internal Task<NamsEntitiesResponse> SearchEntitiesAsync(string query, int limit, CancellationToken ct) =>
        SendAsync<NamsEntitiesResponse>(HttpMethod.Post, "entities/search",
            new NamsSearchEntitiesRequest(query, UserId, limit), ct);

    internal Task<NamsEntityDetails> GetEntityAsync(string id, CancellationToken ct) =>
        SendAsync<NamsEntityDetails>(HttpMethod.Get, WithUser($"entities/{Uri.EscapeDataString(id)}"), null, ct);

    internal Task<NamsEntityHistory> GetEntityHistoryAsync(string id, CancellationToken ct) =>
        SendAsync<NamsEntityHistory>(HttpMethod.Get, WithUser($"entities/{Uri.EscapeDataString(id)}/history"), null, ct);

    private string WithUser(string path) =>
        UserId is { } user ? $"{path}?userId={Uri.EscapeDataString(user)}" : path;

    // ------------------------------------------------------------------ transport

    private async Task<T> SendAsync<T>(HttpMethod method, string relative, object? body, CancellationToken ct)
    {
        if (!settings.HasNams)
        {
            throw new NotConfiguredException("No NAMS API key: enter one under Settings.");
        }

        var baseUrl = string.IsNullOrWhiteSpace(settings.NamsBaseUrl) ? FaradaySettings.DefaultNamsBaseUrl : settings.NamsBaseUrl.Trim();
        if (!baseUrl.EndsWith('/')) baseUrl += "/";

        using var request = new HttpRequestMessage(method, new Uri(new Uri(baseUrl), relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.NamsApiKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(settings.NamsWorkspaceId))
        {
            request.Headers.Add("X-Workspace-Id", settings.NamsWorkspaceId.Trim());
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        using var response = await httpFactory.CreateClient(HttpClientName).SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            string message;
            try
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                message = TryReadError(text) ?? (text.Length > 300 ? text[..300] : text);
            }
            catch (Exception)
            {
                message = response.ReasonPhrase ?? "";
            }
            throw new NamsException(response.StatusCode, message);
        }

        var result = await response.Content.ReadFromJsonAsync<T>(Json, ct);
        return result ?? throw new NamsException(response.StatusCode, "empty response");
    }

    private static string? TryReadError(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<NamsError>(text, Json)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
