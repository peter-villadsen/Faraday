namespace Faraday.Core.Models;

/// <summary>An entity found in a memory.</summary>
/// <param name="Key">
/// Identifies the entity across memories: the NAMS entity id when NAMS extracted it, otherwise
/// <see cref="EntityTypes.LocalKey"/>. Relationships refer to entities by this key.
/// </param>
/// <param name="Type">One of <see cref="EntityTypes.All"/>.</param>
public sealed record ExtractedEntity(string Key, string Name, string Type, string? Description = null);

/// <summary>A relationship between two extracted entities.</summary>
/// <param name="Type">An upper-case relationship type such as <c>RECOMMENDED</c>; see <see cref="RelationshipTypes.Normalize"/>.</param>
/// <param name="Predicate">The phrase it came from, when it differs from the type ("recommended").</param>
/// <param name="When">When it happened, as an ISO date, if the memory says ("yesterday" → the day before capture).</param>
public sealed record ExtractedRelationship(
    string SourceKey,
    string TargetKey,
    string Type,
    string? Predicate = null,
    double Confidence = 1.0,
    string? When = null);

/// <summary>What an extractor found in one memory.</summary>
/// <param name="Engine">The extractor that produced it ("NAMS" or "OpenAI").</param>
/// <param name="ExternalId">The NAMS message id, if any.</param>
public sealed record ExtractionResult(
    IReadOnlyList<ExtractedEntity> Entities,
    IReadOnlyList<ExtractedRelationship> Relationships,
    string Engine,
    string? ExternalId = null)
{
    public static ExtractionResult Empty(string engine) => new([], [], engine);
}

/// <summary>An entity in the local graph, as shown in lists and detail cards.</summary>
public sealed record EntitySummary(string Id, string Name, string Type, string? Description, int Degree);

/// <summary>One edge of the knowledge graph, readable as a sentence: Jim —RECOMMENDED→ Neo4j Aura.</summary>
/// <param name="SourceMemory">The text of the memory the fact came from, when known.</param>
public sealed record Fact(
    string SubjectId,
    string Subject,
    string SubjectType,
    string Relationship,
    string ObjectId,
    string Object,
    string ObjectType,
    string? When = null,
    string? SourceMemory = null,
    string? Predicate = null)
{
    /// <summary>The relationship in words; a generic RELATED_TO reads better as its predicate ("located at").</summary>
    public string Phrase => Relationship == RelationshipTypes.Fallback && !string.IsNullOrWhiteSpace(Predicate)
        ? Predicate.Replace('_', ' ').Trim().ToLowerInvariant()
        : RelationshipTypes.ToPhrase(Relationship);

    public string Sentence => $"{Subject} {Phrase} {Object}" + (When is null ? "" : $" ({When})");

    public override string ToString() => Sentence;
}

/// <summary>An answer to a question, with the facts it rests on.</summary>
/// <param name="EntityIds">Ids of the entities in <see cref="Facts"/>, for highlighting in the graph.</param>
public sealed record Answer(string Text, IReadOnlyList<Fact> Facts, IReadOnlyList<string> EntityIds);
