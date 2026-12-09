using Faraday.Core;
using Faraday.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Faraday.Infrastructure.Nams;

/// <summary>
/// Copies everything NAMS knows about this user into the local graph, so a phone also shows what was
/// remembered on another device. Memories extracted here are already mirrored as they finish; this
/// fills in the rest.
/// </summary>
public sealed class NamsGraphSync(
    NamsClient client,
    IKnowledgeStore store,
    FaradaySettings settings,
    ILogger<NamsGraphSync>? logger = null)
{
    private readonly ILogger _log = logger ?? NullLogger<NamsGraphSync>.Instance;
    private readonly SemaphoreSlim _running = new(1, 1);
    private DateTimeOffset _lastRun = DateTimeOffset.MinValue;

    internal int PageSize { get; init; } = 100;
    internal int MaxEntities { get; init; } = 1000;

    public bool IsConfigured => client.IsConfigured;

    /// <summary>When the last pull finished, or null if none has.</summary>
    public DateTimeOffset? LastSynced { get; private set; }

    /// <summary>Pulls unless a pull finished within <paramref name="minInterval"/> or one is running.</summary>
    public async Task<int?> PullIfStaleAsync(TimeSpan minInterval, CancellationToken ct = default)
    {
        if (!IsConfigured || DateTimeOffset.UtcNow - _lastRun < minInterval) return null;
        return await PullAsync(ct);
    }

    /// <summary>Imports this user's NAMS entities and their relationships. Returns how many entities, or null if a pull was already running.</summary>
    public async Task<int?> PullAsync(CancellationToken ct = default)
    {
        if (!IsConfigured) return 0;
        if (!await _running.WaitAsync(0, ct)) return null;
        try
        {
            var listed = new List<NamsEntity>();
            string? cursor = null;
            do
            {
                var page = await client.ListEntitiesAsync(cursor, PageSize, ct);
                listed.AddRange(page.Entities ?? []);
                cursor = page.NextCursor;
            }
            while (!string.IsNullOrEmpty(cursor) && listed.Count < MaxEntities);

            var entities = new Dictionary<string, ExtractedEntity>();
            foreach (var e in listed.Where(e => !string.IsNullOrWhiteSpace(e.Id) && !string.IsNullOrWhiteSpace(e.Name)))
            {
                entities[e.Id] = new ExtractedEntity(e.Id, e.Name, EntityTypes.Normalize(e.Type), e.Description);
            }

            // Details carry the relationships; fetch a few at a time.
            var minConfidence = Math.Clamp(settings.MinRelationshipConfidence, 0.0, 1.0);
            var relationships = new List<ExtractedRelationship>();
            var details = new System.Collections.Concurrent.ConcurrentBag<(string Id, NamsEntityDetails Details)>();
            await Parallel.ForEachAsync(entities.Keys.ToList(), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                async (id, token) => details.Add((id, await client.GetEntityAsync(id, token))));
            foreach (var (id, d) in details)
            {
                NamsKnowledgeExtractor.AddRelationships(id, d, minConfidence, entities, relationships);
            }

            var result = new ExtractionResult(entities.Values.ToList(), NamsKnowledgeExtractor.Distinct(relationships), NamsKnowledgeExtractor.EngineName);
            if (result.Entities.Count > 0) await store.ImportAsync(result, ct);

            LastSynced = _lastRun = DateTimeOffset.UtcNow;
            _log.LogInformation("Pulled {Entities} entities and {Relationships} relationships from NAMS",
                result.Entities.Count, result.Relationships.Count);
            return result.Entities.Count;
        }
        finally
        {
            _running.Release();
        }
    }
}
