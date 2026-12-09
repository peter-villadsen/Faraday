using Faraday.Core;
using Faraday.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Faraday.Infrastructure.Nams;

/// <summary>
/// Lets NAMS do the extraction: the memory becomes a message in Faraday's NAMS conversation, NAMS
/// extracts, resolves and deduplicates its entities and relationships (asynchronously), and the
/// result is read back so the local graph mirrors what NAMS knows.
/// </summary>
public sealed class NamsKnowledgeExtractor(
    NamsClient client,
    FaradaySettings settings,
    ILogger<NamsKnowledgeExtractor>? logger = null) : IKnowledgeExtractor
{
    private readonly ILogger _log = logger ?? NullLogger<NamsKnowledgeExtractor>.Instance;
    private readonly SemaphoreSlim _conversationLock = new(1, 1);

    public const string EngineName = "NAMS";

    public string Name => EngineName;

    public bool IsConfigured => client.IsConfigured;

    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1.5);
    internal TimeSpan ExtractionTimeout { get; init; } = TimeSpan.FromSeconds(90);

    public async Task<ExtractionResult> ExtractAsync(MemoryRecord memory, CancellationToken ct = default)
    {
        var conversationId = await GetConversationIdAsync(ct);

        // NAMS's clock and ours differ a little: look back a minute for entities this message touched.
        var since = DateTimeOffset.UtcNow.AddMinutes(-1);
        var message = await client.AddMessageAsync(conversationId, memory.Text, new()
        {
            ["faradayMemoryId"] = memory.Id,
            ["capturedAt"] = memory.Created.ToString("O"),
        }, ct);

        await WaitForExtractionAsync(conversationId, message.Id, ct);
        return await ReadBackAsync(memory, message.Id, since, ct);
    }

    private async Task<string> GetConversationIdAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(settings.NamsConversationId)) return settings.NamsConversationId;

        await _conversationLock.WaitAsync(ct);
        try
        {
            if (string.IsNullOrWhiteSpace(settings.NamsConversationId))
            {
                var conversation = await client.CreateConversationAsync(ct);
                settings.NamsConversationId = conversation.Id;
                settings.NotifyChanged();   // the app saves it, so every memory lands in one conversation
                _log.LogInformation("Created NAMS conversation {Id}", conversation.Id);
            }
            return settings.NamsConversationId;
        }
        finally
        {
            _conversationLock.Release();
        }
    }

    private async Task WaitForExtractionAsync(string conversationId, string messageId, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + ExtractionTimeout;
        while (true)
        {
            var status = await client.GetExtractionStatusAsync(conversationId, ct);
            var mine = status.Messages?.FirstOrDefault(m => m.Id == messageId);
            switch (mine?.Status)
            {
                case "done" or "skipped":
                    return;
                case "error":
                    throw new InvalidOperationException($"NAMS could not extract this memory: {mine.Error ?? "no reason given"}");
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException($"NAMS is still extracting after {ExtractionTimeout.TotalSeconds:0} s (status: {mine?.Status ?? "unknown"}).");
            }
            await Task.Delay(PollInterval, ct);
        }
    }

    /// <summary>
    /// Finds the entities NAMS linked to this message: those updated since it was sent whose
    /// history mentions the message. Their relationships come with them, and the entities at the
    /// other end of those relationships are added too, so every edge has both ends.
    /// </summary>
    private async Task<ExtractionResult> ReadBackAsync(MemoryRecord memory, string messageId, DateTimeOffset since, CancellationToken ct)
    {
        var candidates = (await client.GetEntitiesUpdatedSinceAsync(since, 50, ct)).Entities ?? [];
        if (candidates.Count == 0)
        {
            // Fall back to search, in case the `from` filter is not on updatedAt.
            candidates = (await client.SearchEntitiesAsync(memory.Text, 20, ct)).Entities ?? [];
        }

        // An entity named in the text is mentioned by it; only the others (resolved or reworded by
        // NAMS, or touched by another message) need their history checked. A few at a time.
        var mentioned = new System.Collections.Concurrent.ConcurrentBag<NamsEntity>();
        var unclear = new List<NamsEntity>();
        foreach (var entity in candidates)
        {
            if (NamedIn(entity.Name, memory.Text)) mentioned.Add(entity);
            else unclear.Add(entity);
        }
        await Parallel.ForEachAsync(unclear, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (entity, token) =>
            {
                if (await MentionsAsync(entity.Id, messageId, token)) mentioned.Add(entity);
            });

        var entities = new Dictionary<string, ExtractedEntity>();
        var relationships = new List<ExtractedRelationship>();
        foreach (var entity in mentioned.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            entities[entity.Id] = new ExtractedEntity(entity.Id, entity.Name, EntityTypes.Normalize(entity.Type), entity.Description);
        }

        var minConfidence = Math.Clamp(settings.MinRelationshipConfidence, 0.0, 1.0);
        var details = new System.Collections.Concurrent.ConcurrentDictionary<string, NamsEntityDetails>();
        await Parallel.ForEachAsync(mentioned, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (entity, token) => details[entity.Id] = await client.GetEntityAsync(entity.Id, token));
        var dropped = 0;
        foreach (var entity in mentioned.OrderBy(e => e.Id, StringComparer.Ordinal))   // stable, whatever order the calls finished in
        {
            dropped += AddRelationships(entity.Id, details[entity.Id], minConfidence, entities, relationships);
        }

        var distinct = Distinct(relationships);

        _log.LogInformation("NAMS message {Message}: {Entities} entities, {Relationships} relationships, {Dropped} below confidence {Min}",
            messageId, entities.Count, distinct.Count, dropped, minConfidence);
        return new ExtractionResult(entities.Values.ToList(), distinct, EngineName, messageId);
    }

    /// <summary>
    /// Adds an entity's relationships (and the entities at their other end) unless NAMS rated them
    /// below <paramref name="minConfidence"/>. Returns how many were left out.
    /// </summary>
    internal static int AddRelationships(string entityId, NamsEntityDetails details, double minConfidence,
        Dictionary<string, ExtractedEntity> entities, List<ExtractedRelationship> relationships)
    {
        var dropped = 0;
        foreach (var rel in details.Relationships ?? [])
        {
            if (string.IsNullOrWhiteSpace(rel.TargetId) || string.IsNullOrWhiteSpace(rel.TargetName)) continue;
            if (rel.Confidence is { } confidence && confidence < minConfidence)
            {
                dropped++;   // a weak guess: leave it, and an entity only it reached, in NAMS
                continue;
            }

            entities.TryAdd(rel.TargetId, new ExtractedEntity(rel.TargetId, rel.TargetName, EntityTypes.Normalize(rel.TargetType)));
            var outgoing = !string.Equals(rel.Direction, "in", StringComparison.OrdinalIgnoreCase);
            relationships.Add(new ExtractedRelationship(
                SourceKey: outgoing ? entityId : rel.TargetId,
                TargetKey: outgoing ? rel.TargetId : entityId,
                Type: RelationshipTypes.Normalize(rel.RelationshipType),
                Predicate: rel.Predicate,
                Confidence: rel.Confidence ?? 1.0));
        }
        return dropped;
    }

    /// <summary>An edge between two known entities is seen from both ends: keep one, the most confident.</summary>
    internal static List<ExtractedRelationship> Distinct(IEnumerable<ExtractedRelationship> relationships) =>
        relationships
            .GroupBy(r => (r.SourceKey, r.Type, r.TargetKey))
            .Select(g => g.MaxBy(r => r.Confidence)!)
            .ToList();

    /// <summary>Whether the name occurs in the text as whole words, ignoring case.</summary>
    internal static bool NamedIn(string name, string text) =>
        name.Trim().Length >= 2
        && System.Text.RegularExpressions.Regex.IsMatch(text, $@"(?<!\w){System.Text.RegularExpressions.Regex.Escape(name.Trim())}(?!\w)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private async Task<bool> MentionsAsync(string entityId, string messageId, CancellationToken ct)
    {
        try
        {
            var history = await client.GetEntityHistoryAsync(entityId, ct);
            return history.Mentions?.Any(m => m.MessageId == messageId) ?? false;
        }
        catch (NamsException ex) when (!ex.IsTransient)
        {
            // No provenance for this entity: keep it rather than lose what NAMS extracted.
            _log.LogWarning(ex, "No history for NAMS entity {Id}", entityId);
            return true;
        }
    }
}
