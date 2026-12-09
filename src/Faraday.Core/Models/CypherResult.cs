namespace Faraday.Core.Models;

/// <summary>
/// What a Cypher query on the Graph tab returned: the rows, and the nodes and relationships in them to draw.
/// </summary>
public sealed record CypherResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    GraphSnapshot Graph,
    TimeSpan Elapsed)
{
    /// <summary>Rows that hold only values (counts, names): shown as a table instead of a graph.</summary>
    public bool IsTable => Graph.IsEmpty && Rows.Count > 0;
}

/// <summary>The Graph tab only reads: a query that would change the graph is refused before it runs.</summary>
public sealed class ReadOnlyQueryException(string message) : Exception(message);
