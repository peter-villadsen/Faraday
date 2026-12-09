using Faraday.Core;
using Faraday.Core.Models;
using Relate.Net;

namespace Faraday.Infrastructure.Relate;

/// <summary>
/// The knowledge graph in an embedded relate database:
/// <code>
/// (:Memory {id, text, created, status, error?, engine?, externalId?})
///   -[:MENTIONS]->(:Entity:Person|Organization|Location|Event|Object {id, key, name, type, description?})
/// (:Entity)-[:RECOMMENDED|WORKS_AT|… {id, created, memoryId, predicate?, confidence, when?}]->(:Entity)
/// </code>
/// Writes go through one connection, one at a time; reads use another, so a read never lands inside
/// a write transaction (relate rejects that) and only sees committed data.
/// </summary>
public sealed partial class RelateKnowledgeStore : IKnowledgeStore, IDisposable
{
    private readonly RelateDatabase _db;
    private readonly RelateConnection _writer;
    private readonly RelateConnection _reader;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private RelateKnowledgeStore(RelateDatabase db)
    {
        _db = db;
        _writer = db.Connect();
        _reader = db.Connect();
    }

    public static RelateKnowledgeStore Open(string folder)
    {
        Directory.CreateDirectory(folder);
        return new RelateKnowledgeStore(RelateDatabase.Open(folder));
    }

    public static RelateKnowledgeStore OpenInMemory() => new(RelateDatabase.OpenInMemory());

    public string Location => _db.Location;

    public event EventHandler? Changed;

    public void Checkpoint() => _db.Checkpoint();

    public void Dispose()
    {
        _writer.Dispose();
        _reader.Dispose();
        _console?.Dispose();
        _db.Dispose();
    }

    private async Task WriteAsync(Func<RelateConnection, Task> write, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await write(_writer);
        }
        finally
        {
            _writeLock.Release();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A string column that is never null in Faraday's graph (ids, names, types).</summary>
    private static string Str(RelateRecord r, string column) =>
        r[column] as string ?? throw new InvalidDataException($"The graph has a null '{column}'.");

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    // ------------------------------------------------------------------ memories

    public async Task<MemoryRecord> AddMemoryAsync(string text, DateTimeOffset created, CancellationToken ct = default)
    {
        text = text.Trim();
        if (text.Length == 0) throw new ArgumentException("Nothing to remember.", nameof(text));

        var id = NewId("memory");
        await WriteAsync(w => w.QueryAsync(
            "CREATE (:Memory {id: $id, text: $text, created: datetime($created), status: $status})",
            new { id, text, created, status = nameof(MemoryStatus.Pending) }, ct), ct);
        return new MemoryRecord(id, text, created, MemoryStatus.Pending);
    }

    private const string MemoryColumns = """
        m.id AS id, m.text AS text, m.created AS created, m.status AS status,
        m.error AS error, m.engine AS engine, m.externalId AS externalId
        """;

    public async Task<IReadOnlyList<MemoryRecord>> GetMemoriesAsync(int limit = 100, CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync($$"""
            MATCH (m:Memory)
            OPTIONAL MATCH (m)-[:MENTIONS]->(e:Entity)
            WITH m, count(e) AS entities
            RETURN {{MemoryColumns}}, entities
            ORDER BY created DESC
            LIMIT {{Math.Max(1, limit)}}
            """, null, ct);
        return result.Select(ToMemory).ToList();
    }

    public async Task<IReadOnlyList<MemoryRecord>> GetPendingMemoriesAsync(CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync($$"""
            MATCH (m:Memory {status: $status})
            RETURN {{MemoryColumns}}, 0 AS entities
            ORDER BY created
            """, new { status = nameof(MemoryStatus.Pending) }, ct);
        return result.Select(ToMemory).ToList();
    }

    public async Task<IReadOnlyList<MemoryRecord>> GetMemoriesMentioningAsync(string entityId, CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync($$"""
            MATCH (m:Memory)-[:MENTIONS]->(:Entity {id: $entityId})
            OPTIONAL MATCH (m)-[:MENTIONS]->(e:Entity)
            WITH m, count(e) AS entities
            RETURN {{MemoryColumns}}, entities
            ORDER BY created DESC
            """, new { entityId }, ct);
        return result.Select(ToMemory).ToList();
    }

    private static MemoryRecord ToMemory(RelateRecord r) => new(
        Id: Str(r, "id"),
        Text: Str(r, "text"),
        Created: r.Get<DateTimeOffset>("created"),
        Status: Enum.TryParse<MemoryStatus>(r["status"] as string, out var s) ? s : MemoryStatus.Pending,
        Error: r["error"] as string,
        Engine: r["engine"] as string,
        ExternalId: r["externalId"] as string,
        EntityCount: (int)r.Get<long>("entities"));

    public Task SetStatusAsync(string memoryId, MemoryStatus status, string? error = null, CancellationToken ct = default) =>
        WriteAsync(w => w.QueryAsync(
            "MATCH (m:Memory {id: $memoryId}) SET m.status = $status, m.error = $error",
            new { memoryId, status = status.ToString(), error }, ct), ct);

    public async Task<int> ResetInterruptedAsync(CancellationToken ct = default)
    {
        long count = 0;
        await WriteAsync(async w =>
        {
            var result = await w.QueryAsync("""
                MATCH (m:Memory {status: $processing})
                SET m.status = $pending
                RETURN count(m) AS n
                """, new { processing = nameof(MemoryStatus.Processing), pending = nameof(MemoryStatus.Pending) }, ct);
            count = result.Count > 0 ? result[0].Get<long>("n") : 0;
        }, ct);
        return (int)count;
    }

    public Task DeleteMemoryAsync(string memoryId, CancellationToken ct = default) =>
        WriteAsync(async w =>
        {
            await using var tx = await w.BeginTransactionAsync(ct);
            await tx.QueryAsync("MATCH (m:Memory {id: $memoryId}) DETACH DELETE m", new { memoryId }, ct);
            // Facts first asserted by this memory go with it, then entities no memory mentions any more.
            await tx.QueryAsync("MATCH (:Entity)-[r]->(:Entity) WHERE r.memoryId = $memoryId DELETE r", new { memoryId }, ct);
            await tx.QueryAsync("MATCH (e:Entity) WHERE NOT (e)<-[:MENTIONS]-(:Memory) AND e.imported IS NULL DETACH DELETE e", null, ct);
            await tx.CommitAsync(ct);
        }, ct);

    // ------------------------------------------------------------------ extraction

    public Task ApplyExtractionAsync(string memoryId, ExtractionResult result, CancellationToken ct = default) =>
        WriteGraphAsync(memoryId, result, ct);

    public Task ImportAsync(ExtractionResult result, CancellationToken ct = default) =>
        WriteGraphAsync(null, result, ct);

    /// <summary>Writes entities and relationships; with a memory, also links and completes it.</summary>
    private Task WriteGraphAsync(string? memoryId, ExtractionResult result, CancellationToken ct) =>
        WriteAsync(async w =>
        {
            await using var tx = await w.BeginTransactionAsync(ct);

            var entities = result.Entities
                .Where(e => !string.IsNullOrWhiteSpace(e.Key) && !string.IsNullOrWhiteSpace(e.Name))
                .GroupBy(e => e.Key)
                .Select(g => g.First())
                .ToList();

            // One statement per type, because the type is also a label and labels can't be parameters.
            foreach (var group in entities.GroupBy(e => EntityTypes.Normalize(e.Type)))
            {
                var label = group.Key;   // one of EntityTypes.All: safe to interpolate
                var rows = group.Select(e => new Dictionary<string, object?>
                {
                    ["key"] = e.Key,
                    ["name"] = e.Name.Trim(),
                    ["type"] = label,
                    ["description"] = string.IsNullOrWhiteSpace(e.Description) ? null : e.Description.Trim(),
                    ["imported"] = memoryId is null ? true : null,
                }).ToList();

                await tx.QueryAsync($$"""
                    UNWIND $rows AS row
                    MERGE (e:Entity {key: row.key})
                      ON CREATE SET e.id = 'entity-' + randomUUID(), e.created = datetime()
                    SET e.name = row.name, e.type = row.type,
                        e.description = coalesce(row.description, e.description),
                        e.imported = coalesce(row.imported, e.imported),
                        e.updated = datetime()
                    SET e:{{label}}
                    """, new { rows }, ct);
            }

            if (memoryId is not null && entities.Count > 0)
            {
                await tx.QueryAsync("""
                    MATCH (m:Memory {id: $memoryId})
                    UNWIND $keys AS key
                    MATCH (e:Entity {key: key})
                    MERGE (m)-[:MENTIONS]->(e)
                    """, new { memoryId, keys = entities.Select(e => e.Key).ToList() }, ct);
            }

            var known = entities.Select(e => e.Key).ToHashSet();
            var relationships = result.Relationships
                .Where(r => r.SourceKey != r.TargetKey && known.Contains(r.SourceKey) && known.Contains(r.TargetKey))
                .ToList();

            // Same reason: the relationship type can't be a parameter, so it is normalised first.
            foreach (var group in relationships.GroupBy(r => RelationshipTypes.Normalize(r.Type)))
            {
                var rows = group.Select(r => new Dictionary<string, object?>
                {
                    ["source"] = r.SourceKey,
                    ["target"] = r.TargetKey,
                    ["predicate"] = r.Predicate,
                    ["confidence"] = Math.Clamp(r.Confidence, 0.0, 1.0),
                    ["when"] = r.When,
                }).ToList();

                await tx.QueryAsync($$"""
                    UNWIND $rows AS row
                    MATCH (a:Entity {key: row.source}), (b:Entity {key: row.target})
                    MERGE (a)-[r:{{group.Key}}]->(b)
                      ON CREATE SET r.id = 'fact-' + randomUUID(), r.created = datetime(), r.memoryId = $memoryId
                    SET r.predicate = coalesce(row.predicate, r.predicate),
                        r.confidence = row.confidence,
                        r.when = coalesce(row.when, r.when)
                    """, new { rows, memoryId }, ct);
            }

            if (memoryId is not null) await tx.QueryAsync("""
                MATCH (m:Memory {id: $memoryId})
                SET m.status = $status, m.error = null, m.engine = $engine, m.externalId = $externalId
                """, new { memoryId, status = nameof(MemoryStatus.Done), engine = result.Engine, externalId = result.ExternalId }, ct);

            await tx.CommitAsync(ct);
        }, ct);

    // ------------------------------------------------------------------ entities and facts

    /// <summary>Entities whose name contains the text, or whose name the text contains ("Tell me about Copenhagen").</summary>
    public async Task<IReadOnlyList<EntitySummary>> FindEntitiesAsync(string text, int limit = 20, CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync($$"""
            MATCH (e:Entity)
            WHERE $text = '' OR toLower(e.name) CONTAINS toLower($text)
               OR (size(e.name) >= 3 AND toLower($text) CONTAINS toLower(e.name))
            OPTIONAL MATCH (e)-[r]-(:Entity)
            WITH e, count(r) AS degree
            RETURN e.id AS id, e.name AS name, e.type AS type, e.description AS description, degree
            ORDER BY degree DESC, name
            LIMIT {{Math.Max(1, limit)}}
            """, new { text = text.Trim() }, ct);
        return result.Select(ToEntity).ToList();
    }

    public async Task<EntitySummary?> GetEntityAsync(string entityId, CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync("""
            MATCH (e:Entity {id: $entityId})
            OPTIONAL MATCH (e)-[r]-(:Entity)
            WITH e, count(r) AS degree
            RETURN e.id AS id, e.name AS name, e.type AS type, e.description AS description, degree
            """, new { entityId }, ct);
        return result.Count > 0 ? ToEntity(result[0]) : null;
    }

    private static EntitySummary ToEntity(RelateRecord r) => new(
        Str(r, "id"), Str(r, "name"), r["type"] as string ?? EntityTypes.Object,
        r["description"] as string, (int)r.Get<long>("degree"));

    private const string FactColumns = """
        a.id AS sid, a.name AS s, a.type AS st, type(r) AS rel,
        b.id AS oid, b.name AS o, b.type AS ot, r.when AS when, m.text AS source, r.created AS created,
        r.predicate AS predicate
        """;

    public async Task<IReadOnlyList<Fact>> GetFactsAsync(int limit = 500, CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync($$"""
            MATCH (a:Entity)-[r]->(b:Entity)
            OPTIONAL MATCH (m:Memory {id: r.memoryId})
            RETURN {{FactColumns}}
            ORDER BY created DESC
            LIMIT {{Math.Max(1, limit)}}
            """, null, ct);
        return result.Select(ToFact).ToList();
    }

    public async Task<IReadOnlyList<Fact>> GetFactsAroundAsync(IReadOnlyCollection<string> entityIds, int hops = 1, CancellationToken ct = default)
    {
        if (entityIds.Count == 0) return [];
        var ids = await ExpandAsync(entityIds, Math.Max(0, hops - 1), ct);
        var result = await _reader.QueryAsync($$"""
            MATCH (a:Entity)-[r]->(b:Entity)
            WHERE a.id IN $ids OR b.id IN $ids
            OPTIONAL MATCH (m:Memory {id: r.memoryId})
            RETURN {{FactColumns}}
            ORDER BY created DESC
            """, new { ids }, ct);
        return result.Select(ToFact).ToList();
    }

    public async Task<IReadOnlyList<Fact>> GetFactsForMemoryAsync(string memoryId, CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync($$"""
            MATCH (m:Memory {id: $memoryId})-[:MENTIONS]->(a:Entity)-[r]->(b:Entity)<-[:MENTIONS]-(m)
            RETURN {{FactColumns}}
            ORDER BY created
            """, new { memoryId }, ct);
        return result.Select(ToFact).ToList();
    }

    private static Fact ToFact(RelateRecord r) => new(
        Str(r, "sid"), Str(r, "s"), r["st"] as string ?? EntityTypes.Object,
        Str(r, "rel"),
        Str(r, "oid"), Str(r, "o"), r["ot"] as string ?? EntityTypes.Object,
        r["when"] as string, r["source"] as string, r["predicate"] as string);

    /// <summary>The given entities plus every entity within <paramref name="hops"/> entity-to-entity relationships.</summary>
    private async Task<List<string>> ExpandAsync(IReadOnlyCollection<string> start, int hops, CancellationToken ct)
    {
        var all = new HashSet<string>(start);
        var frontier = start.ToList();
        for (int i = 0; i < hops && frontier.Count > 0; i++)
        {
            // Both ends are :Entity, so this never walks through a memory's MENTIONS.
            var result = await _reader.QueryAsync("""
                MATCH (a:Entity)-[]-(b:Entity)
                WHERE a.id IN $ids
                RETURN DISTINCT b.id AS id
                """, new { ids = frontier }, ct);
            frontier = result.Select(r => Str(r, "id")).Where(all.Add).ToList();
        }
        return all.ToList();
    }

    // ------------------------------------------------------------------ snapshots for drawing

    public async Task<GraphSnapshot> GetGraphAsync(bool includeMemories, int maxNodes = 300, CancellationToken ct = default)
    {
        var result = await _reader.QueryAsync($$"""
            MATCH (e:Entity)
            RETURN e.id AS id
            ORDER BY e.updated DESC
            LIMIT {{Math.Max(1, maxNodes)}}
            """, null, ct);
        return await GetSubgraphAsync(result.Select(r => Str(r, "id")).ToList(), includeMemories, ct);
    }

    public async Task<GraphSnapshot> GetNeighbourhoodAsync(string entityId, int hops, bool includeMemories, CancellationToken ct = default)
    {
        var ids = await ExpandAsync([entityId], Math.Max(1, hops), ct);
        return await GetSubgraphAsync(ids, includeMemories, ct);
    }

    public Task<GraphSnapshot> GetSubgraphAsync(IReadOnlyCollection<string> entityIds, CancellationToken ct = default) =>
        GetSubgraphAsync(entityIds, includeMemories: false, ct);

    private async Task<GraphSnapshot> GetSubgraphAsync(IReadOnlyCollection<string> entityIds, bool includeMemories, CancellationToken ct)
    {
        if (entityIds.Count == 0) return GraphSnapshot.Empty;
        var ids = entityIds.ToList();
        var nodes = new Dictionary<string, GraphNode>();
        var edges = new Dictionary<string, GraphEdge>();

        foreach (var r in await _reader.QueryAsync("MATCH (e:Entity) WHERE e.id IN $ids RETURN e", new { ids }, ct))
        {
            AddNode(nodes, r.Get<Node>("e")!);
        }

        foreach (var r in await _reader.QueryAsync("""
            MATCH (a:Entity)-[r]->(b:Entity)
            WHERE a.id IN $ids AND b.id IN $ids
            RETURN r
            """, new { ids }, ct))
        {
            AddEdge(edges, r.Get<Relationship>("r")!);
        }

        if (includeMemories)
        {
            foreach (var r in await _reader.QueryAsync("""
                MATCH (m:Memory)-[r:MENTIONS]->(e:Entity)
                WHERE e.id IN $ids
                RETURN m, r
                """, new { ids }, ct))
            {
                AddNode(nodes, r.Get<Node>("m")!);
                AddEdge(edges, r.Get<Relationship>("r")!);
            }
        }

        return new GraphSnapshot(nodes.Values.ToList(), edges.Values.ToList());
    }

    private static void AddNode(Dictionary<string, GraphNode> nodes, Node node)
    {
        if (nodes.ContainsKey(node.ElementId)) return;
        // Most specific label first: the drawing colours a node by its first label.
        var labels = node.Labels.OrderBy(l => l == "Entity" ? 1 : 0).ToList();
        nodes[node.ElementId] = new GraphNode(node.ElementId, labels, node.Properties);
    }

    private static void AddEdge(Dictionary<string, GraphEdge> edges, Relationship rel)
    {
        edges.TryAdd(rel.ElementId,
            new GraphEdge(rel.ElementId, rel.Type, rel.StartNodeElementId, rel.EndNodeElementId, rel.Properties));
    }

    public async Task<(long Memories, long Entities, long Facts)> GetCountsAsync(CancellationToken ct = default)
    {
        var memories = (await _reader.QueryAsync("MATCH (m:Memory) RETURN count(m) AS n", null, ct)).Scalar<long>();
        var entities = (await _reader.QueryAsync("MATCH (e:Entity) RETURN count(e) AS n", null, ct)).Scalar<long>();
        var facts = (await _reader.QueryAsync("MATCH (:Entity)-[r]->(:Entity) RETURN count(r) AS n", null, ct)).Scalar<long>();
        return (memories, entities, facts);
    }
}
