using System.ComponentModel;
using Faraday.Core;
using Faraday.Core.Models;
using Microsoft.Extensions.AI;

namespace Faraday.Infrastructure.AI;

/// <summary>
/// The stand-in extractor for when there is no NAMS key: one structured-output call to the LLM.
/// It finds entities and relationships but does none of NAMS's resolution or deduplication beyond
/// merging on type and name, so NAMS takes over as soon as a key is entered.
/// </summary>
public sealed class OpenAIKnowledgeExtractor(ChatClientProvider chat) : IKnowledgeExtractor
{
    public const string EngineName = "OpenAI";

    public string Name => EngineName;

    public bool IsConfigured => chat.IsConfigured;

    public async Task<ExtractionResult> ExtractAsync(MemoryRecord memory, CancellationToken ct = default)
    {
        var captured = memory.Created.ToLocalTime();
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, $"""
                You extract a knowledge graph from one personal note.
                Entity types: PERSON, ORGANIZATION, LOCATION, EVENT, OBJECT (technologies, products,
                books, ideas and anything else are OBJECT). Use each entity's canonical name, as written.
                The note's author is "me": only include them as an entity if a relationship needs them.
                Relationship types are short UPPER_SNAKE_CASE verbs (RECOMMENDED, WORKS_AT, MET, USES).
                Every relationship's source and target must be the exact name of an entity you listed.
                If the note says when something happened, resolve it to an ISO date: the note was written
                on {captured:yyyy-MM-dd} ({captured:dddd}).
                Extract only what the note states. An empty result is fine.
                """),
            new(ChatRole.User, memory.Text),
        };

        var response = await chat.GetClient().GetResponseAsync<ExtractionDto>(messages, cancellationToken: ct);
        if (!response.TryGetResult(out var dto) || dto is null)
        {
            throw new InvalidOperationException("The model's reply was not a knowledge graph.");
        }

        var entities = new Dictionary<string, ExtractedEntity>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in dto.Entities ?? [])
        {
            if (string.IsNullOrWhiteSpace(e.Name)) continue;
            var type = EntityTypes.Normalize(e.Type);
            entities.TryAdd(e.Name.Trim(), new ExtractedEntity(EntityTypes.LocalKey(type, e.Name), e.Name.Trim(), type, e.Description));
        }

        var relationships = new List<ExtractedRelationship>();
        foreach (var r in dto.Relationships ?? [])
        {
            if (r.Source is null || r.Target is null
                || !entities.TryGetValue(r.Source.Trim(), out var source)
                || !entities.TryGetValue(r.Target.Trim(), out var target))
            {
                continue;
            }
            relationships.Add(new ExtractedRelationship(
                source.Key, target.Key, RelationshipTypes.Normalize(r.Type), r.Predicate,
                1.0, string.IsNullOrWhiteSpace(r.When) ? null : r.When.Trim()));
        }

        return new ExtractionResult(entities.Values.ToList(), relationships, EngineName);
    }

    internal sealed class ExtractionDto
    {
        public List<EntityDto>? Entities { get; set; }
        public List<RelationshipDto>? Relationships { get; set; }
    }

    internal sealed class EntityDto
    {
        public string? Name { get; set; }

        [Description("PERSON, ORGANIZATION, LOCATION, EVENT or OBJECT")]
        public string? Type { get; set; }

        [Description("A few words about the entity, from the note; null if the note says nothing")]
        public string? Description { get; set; }
    }

    internal sealed class RelationshipDto
    {
        [Description("The exact name of the source entity")]
        public string? Source { get; set; }

        [Description("UPPER_SNAKE_CASE verb, e.g. RECOMMENDED")]
        public string? Type { get; set; }

        [Description("The exact name of the target entity")]
        public string? Target { get; set; }

        [Description("The words in the note that state the relationship")]
        public string? Predicate { get; set; }

        [Description("ISO date (yyyy-MM-dd) it happened, or null")]
        public string? When { get; set; }
    }
}
