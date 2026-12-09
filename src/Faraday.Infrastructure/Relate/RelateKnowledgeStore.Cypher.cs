using System.Text;
using Faraday.Core;
using Faraday.Core.Models;
using Relate.Net;

namespace Faraday.Infrastructure.Relate;

/// <summary>The Graph tab's Cypher: queries typed or written for the user, run read-only on their own connection.</summary>
public sealed partial class RelateKnowledgeStore
{
    private static readonly TimeSpan ConsoleTimeout = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _consoleLock = new(1, 1);
    private RelateConnection? _console;

    public async Task<CypherResult> RunCypherAsync(string cypher, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cypher)) throw new ArgumentException("Write a Cypher query first.", nameof(cypher));

        await _consoleLock.WaitAsync(ct);
        try
        {
            // Its own connection: a long or failing query must not get in the way of the app's reads.
            if (_console is null)
            {
                _console = _db.Connect();
                _console.SetStatementTimeout(ConsoleTimeout);
            }

            // Plan it first: relate classifies the statement from its plan, so a write is refused before it runs.
            // The query starts on a line of its own, so relate's error report (line, ^) matches the user's text.
            var plan = await _console.QueryAsync("EXPLAIN\n" + cypher, null, ct);
            if (plan.QueryType != QueryType.Read)
            {
                throw new ReadOnlyQueryException(
                    "The Graph tab only reads. This query would change the graph, which is a copy of what Neo4j Agent " +
                    "Memory holds: tell Faraday on the Remember tab instead.");
            }

            var result = await _console.QueryAsync(cypher, null, ct);
            var nodes = new Dictionary<string, GraphNode>();
            var edges = new Dictionary<string, GraphEdge>();
            var relationships = new List<Relationship>();
            var rows = new List<IReadOnlyList<object?>>();
            foreach (var record in result)
            {
                var values = record.Values.ToList();
                rows.Add(values);
                foreach (var v in values) Collect(v, nodes, relationships, 0);
            }

            // A relationship returned without its nodes still needs both ends to be drawn.
            var missing = relationships
                .SelectMany(r => new[] { r.StartNodeElementId, r.EndNodeElementId })
                .Where(id => !nodes.ContainsKey(id))
                .Distinct()
                .ToList();
            if (missing.Count > 0)
            {
                foreach (var r in await _console.QueryAsync("MATCH (n) WHERE elementId(n) IN $ids RETURN n", new { ids = missing }, ct))
                {
                    AddNode(nodes, r.Get<Node>("n")!);
                }
            }
            foreach (var rel in relationships) AddEdge(edges, rel);

            return new CypherResult(result.Columns.ToList(), rows,
                new GraphSnapshot(nodes.Values.ToList(), edges.Values.ToList()), result.Timings.Elapsed);
        }
        finally
        {
            _consoleLock.Release();
        }
    }

    private static void Collect(object? value, Dictionary<string, GraphNode> nodes, List<Relationship> relationships, int depth)
    {
        if (depth > 16) return;
        switch (value)
        {
            case Node node:
                AddNode(nodes, node);
                break;
            case Relationship rel:
                relationships.Add(rel);
                break;
            case GraphPath path:
                foreach (var n in path.Nodes) AddNode(nodes, n);
                relationships.AddRange(path.Relationships);
                break;
            case string:
                break;
            case IReadOnlyDictionary<string, object?> map:
                foreach (var v in map.Values) Collect(v, nodes, relationships, depth + 1);
                break;
            case System.Collections.IEnumerable list:
                foreach (var v in list) Collect(v, nodes, relationships, depth + 1);
                break;
        }
    }

    public async Task<string> DescribeSchemaAsync(CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            Nodes:
            (:Memory {id, text, created: datetime, status})  something the user told Faraday, in their own words
            (:Entity {id, name, type, description, created, updated})  with a second label, its kind:
              :Person, :Organization, :Location, :Event or :Object  (e.type holds the same kind: "Person")
            Relationships:
            (:Memory)-[:MENTIONS]->(:Entity)
            (:Entity)-[r]->(:Entity)  a fact; r.predicate is the phrase ("works at"), r.confidence 0..1, r.when (text, may be null)
            """);

        sb.AppendLine("Entity kinds, with counts and the best-connected names:");
        foreach (var r in await _reader.QueryAsync("""
            MATCH (e:Entity)
            WITH e.type AS kind, e ORDER BY COUNT { (e)--() } DESC
            RETURN kind, count(e) AS n, collect(e.name)[0..8] AS names
            ORDER BY n DESC
            """, null, ct))
        {
            sb.AppendLine($"  {Str(r, "kind")} ({r.Get<long>("n")}): {string.Join(", ", r.Get<List<object?>>("names") ?? [])}");
        }

        sb.AppendLine("Fact relationship types in use, most used first:");
        var types = (await _reader.QueryAsync("""
            MATCH (:Entity)-[r]->(:Entity)
            RETURN type(r) AS t, count(r) AS n
            ORDER BY n DESC LIMIT 40
            """, null, ct)).Select(r => $"{Str(r, "t")} ({r.Get<long>("n")})");
        sb.AppendLine("  " + string.Join(", ", types));
        return sb.ToString();
    }
}
