using Faraday.Core;
using Faraday.Core.Models;
using Microsoft.Extensions.AI;
using Relate.Net;

namespace Faraday.Infrastructure.AI;

/// <summary>
/// Natural-language search for the Graph tab: OpenAI writes a read-only Cypher query from the description and
/// the graph's shape, and the query is shown and run. When relate rejects it, the error goes back once for a fix;
/// when it finds nothing, OpenAI gets one try at a broader query.
/// </summary>
public sealed class CypherWriter(ChatClientProvider chat, IKnowledgeStore store)
{
    /// <param name="Loosened">True when the first query found nothing and this is the broader second try.</param>
    public sealed record Draft(string Cypher, CypherResult Result, bool Loosened = false);

    private sealed record CypherDto(string Cypher);

    public bool IsConfigured => chat.IsConfigured;

    public async Task<Draft> FindAsync(string request, CancellationToken ct = default)
    {
        var schema = await store.DescribeSchemaAsync(ct);
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, $"""
                You write one read-only Cypher query (Neo4j dialect) over the user's personal knowledge graph,
                to find what they describe. The result is drawn as a graph, so return paths, nodes and
                relationships (e.g. MATCH path = ... RETURN path) unless they ask for a count, list or table.
                Match names case-insensitively and loosely: toLower(e.name) CONTAINS 'jim'. Prefer undirected
                patterns (a)--(b) and any relationship type unless the request names one. Use only the labels
                and relationship types below. Add LIMIT 200 to queries that could return many rows.
                Facts are incomplete: two entities are often linked only through a memory that mentions both,
                (a)<-[:MENTIONS]-(:Memory)-[:MENTIONS]->(b), so when looking for how things are connected,
                allow that too, e.g. MATCH path = (a)-[*1..2]-(b).
                Never create, merge, set, delete or remove anything.

                The graph:
                {schema}
                """),
            new(ChatRole.User, request),
        };
        var options = new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low } };

        CypherResult? firstEmpty = null;
        string? firstCypher = null;
        for (var attempt = 0; ; attempt++)
        {
            var response = await chat.GetClient().GetResponseAsync<CypherDto>(messages, options, cancellationToken: ct);
            var cypher = response.TryGetResult(out var dto) && !string.IsNullOrWhiteSpace(dto?.Cypher)
                ? dto.Cypher.Trim()
                : response.Text.Trim();

            CypherResult result;
            try
            {
                result = await store.RunCypherAsync(cypher, ct);
            }
            catch (Exception ex) when (ex is RelateException or ReadOnlyQueryException)
            {
                if (attempt > 0) throw new CypherDraftException(cypher, ex);
                messages.Add(new ChatMessage(ChatRole.Assistant, cypher));
                messages.Add(new ChatMessage(ChatRole.User, $"That query failed:\n{ex.Message}\nWrite a corrected query."));
                continue;
            }

            if (result.Rows.Count > 0) return new Draft(cypher, result, Loosened: firstEmpty is not null);
            if (firstEmpty is not null || attempt > 0) return new Draft(firstCypher ?? cypher, firstEmpty ?? result);

            // Nothing found: one broader try (looser names, any relationship, paths through memories).
            firstEmpty = result;
            firstCypher = cypher;
            messages.Add(new ChatMessage(ChatRole.Assistant, cypher));
            messages.Add(new ChatMessage(ChatRole.User,
                "That query returned no rows. Write a broader one: match names more loosely, allow any relationship " +
                "type and direction, and allow paths through memories that mention both."));
        }
    }
}

/// <summary>The query OpenAI wrote still failed after one correction; it is kept so it can be shown.</summary>
public sealed class CypherDraftException(string cypher, Exception inner) : Exception(inner.Message, inner)
{
    public string Cypher { get; } = cypher;
}
