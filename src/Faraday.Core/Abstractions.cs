using Faraday.Core.Models;

namespace Faraday.Core;

/// <summary>
/// The local, on-device knowledge graph. It is the outbox too: a memory is stored first (Pending)
/// and extracted later, so capturing works offline.
/// </summary>
public interface IKnowledgeStore
{
    /// <summary>Raised after every write, on the writing thread.</summary>
    event EventHandler? Changed;

    Task<MemoryRecord> AddMemoryAsync(string text, DateTimeOffset created, CancellationToken ct = default);

    /// <summary>The newest memories first.</summary>
    Task<IReadOnlyList<MemoryRecord>> GetMemoriesAsync(int limit = 100, CancellationToken ct = default);

    /// <summary>Pending memories, oldest first.</summary>
    Task<IReadOnlyList<MemoryRecord>> GetPendingMemoriesAsync(CancellationToken ct = default);

    Task SetStatusAsync(string memoryId, MemoryStatus status, string? error = null, CancellationToken ct = default);

    /// <summary>Puts memories left Processing by a crash or a closed app back to Pending.</summary>
    Task<int> ResetInterruptedAsync(CancellationToken ct = default);

    /// <summary>
    /// Merges what was extracted from a memory into the graph and marks it Done, in one transaction.
    /// Entities merge on <see cref="ExtractedEntity.Key"/>, relationships on (source, type, target),
    /// so applying the same result twice changes nothing.
    /// </summary>
    Task ApplyExtractionAsync(string memoryId, ExtractionResult result, CancellationToken ct = default);

    /// <summary>
    /// Merges entities and relationships known elsewhere (NAMS, from any device) into the graph,
    /// without a memory. Imported entities stay when the memories that mention them are deleted.
    /// </summary>
    Task ImportAsync(ExtractionResult result, CancellationToken ct = default);

    Task DeleteMemoryAsync(string memoryId, CancellationToken ct = default);

    /// <summary>Entities whose name contains <paramref name="text"/>, best-connected first.</summary>
    Task<IReadOnlyList<EntitySummary>> FindEntitiesAsync(string text, int limit = 20, CancellationToken ct = default);

    Task<EntitySummary?> GetEntityAsync(string entityId, CancellationToken ct = default);

    /// <summary>Every fact (entity-to-entity relationship), newest first.</summary>
    Task<IReadOnlyList<Fact>> GetFactsAsync(int limit = 500, CancellationToken ct = default);

    /// <summary>Facts within <paramref name="hops"/> relationships of any of the given entities.</summary>
    Task<IReadOnlyList<Fact>> GetFactsAroundAsync(IReadOnlyCollection<string> entityIds, int hops = 1, CancellationToken ct = default);

    /// <summary>The facts extracted from one memory.</summary>
    Task<IReadOnlyList<Fact>> GetFactsForMemoryAsync(string memoryId, CancellationToken ct = default);

    /// <summary>The memories that mention an entity, newest first.</summary>
    Task<IReadOnlyList<MemoryRecord>> GetMemoriesMentioningAsync(string entityId, CancellationToken ct = default);

    /// <summary>The whole knowledge graph, optionally with the memories and their MENTIONS edges.</summary>
    Task<GraphSnapshot> GetGraphAsync(bool includeMemories, int maxNodes = 300, CancellationToken ct = default);

    /// <summary>An entity and everything within <paramref name="hops"/> of it.</summary>
    Task<GraphSnapshot> GetNeighbourhoodAsync(string entityId, int hops, bool includeMemories, CancellationToken ct = default);

    /// <summary>The given entities and the relationships between them.</summary>
    Task<GraphSnapshot> GetSubgraphAsync(IReadOnlyCollection<string> entityIds, CancellationToken ct = default);

    Task<(long Memories, long Entities, long Facts)> GetCountsAsync(CancellationToken ct = default);

    /// <summary>
    /// Runs a read-only Cypher query from the Graph tab. Throws <see cref="Models.ReadOnlyQueryException"/> for a
    /// query that would change the graph (it is a copy of what NAMS holds), and the database's own exception
    /// for a query that doesn't parse or fails.
    /// </summary>
    Task<CypherResult> RunCypherAsync(string cypher, CancellationToken ct = default);

    /// <summary>A description of the graph's shape (labels, relationship types, property keys, sample names) for writing Cypher.</summary>
    Task<string> DescribeSchemaAsync(CancellationToken ct = default);

    /// <summary>Flushes the database to disk (when the app goes to the background).</summary>
    void Checkpoint();
}

/// <summary>Turns one memory into entities and relationships.</summary>
public interface IKnowledgeExtractor
{
    /// <summary>"NAMS" or "OpenAI": shown on processed memories.</summary>
    string Name { get; }

    /// <summary>Whether the extractor has what it needs (an API key) to run.</summary>
    bool IsConfigured { get; }

    Task<ExtractionResult> ExtractAsync(MemoryRecord memory, CancellationToken ct = default);
}

/// <summary>Answers questions from the knowledge graph.</summary>
public interface IAnswerService
{
    Task<Answer> AskAsync(string question, CancellationToken ct = default);
}

/// <summary>Raised when an operation needs an API key that hasn't been entered.</summary>
public sealed class NotConfiguredException(string message) : InvalidOperationException(message);
