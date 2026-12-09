using System.Text.Json.Serialization;

namespace Faraday.Infrastructure.Nams;

// The NAMS REST API (https://memory.neo4jlabs.com/v1, schema at /openapi.json). JSON is camelCase,
// apart from a few snake_case fields such as next_cursor. Only the fields Faraday uses are mapped;
// everything is nullable so a missing or renamed field degrades instead of throwing.

internal sealed record NamsCreateConversationRequest(string? UserId, Dictionary<string, string>? Metadata);

internal sealed record NamsConversation(string Id, string? UserId);

internal sealed record NamsAddMessageRequest(string Role, string Content, Dictionary<string, string>? Metadata);

internal sealed record NamsMessage(string Id, string? ConversationId, string? Role, string? Content);

internal sealed record NamsMessageExtractionStatus(string Id, string? Status, int? Attempts, string? Error);

internal sealed record NamsExtractionStatusResponse(
    List<NamsMessageExtractionStatus>? Messages,
    Dictionary<string, int>? Summary);

internal sealed record NamsEntity(
    string Id,
    string Name,
    string? Type,
    string? Description,
    double? Confidence,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt);

internal sealed record NamsEntitiesResponse(
    List<NamsEntity>? Entities,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);

internal sealed record NamsEntityRelationship(
    string? Id,
    string? Direction,
    string? RelationshipType,
    string? Predicate,
    string? TargetId,
    string? TargetName,
    string? TargetType,
    double? Confidence);

internal sealed record NamsEntityDetails(
    string Id,
    string Name,
    string? Type,
    string? Description,
    List<NamsEntityRelationship>? Relationships);

internal sealed record NamsMention(string? MessageId, string? ConversationId);

internal sealed record NamsEntityHistory(string? EntityId, List<NamsMention>? Mentions);

internal sealed record NamsSearchEntitiesRequest(string Query, string? UserId, int? Limit);

internal sealed record NamsSearchMessagesRequest(string Query, string? UserId, int? Limit);

internal sealed record NamsMessagesResponse(List<NamsMessage>? Messages, string? SearchType);

internal sealed record NamsError(string? Error);
