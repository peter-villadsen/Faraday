namespace Faraday.Core.Models;

/// <summary>A node to draw. <paramref name="Labels"/> lists the most specific label first (Person before Entity).</summary>
public sealed record GraphNode(
    string ElementId,
    IReadOnlyList<string> Labels,
    IReadOnlyDictionary<string, object?> Properties)
{
    /// <summary>The application's stable <c>id</c> property.</summary>
    public string? AppId => Properties.GetValueOrDefault("id") as string;
}

/// <summary>A relationship to draw.</summary>
public sealed record GraphEdge(
    string ElementId,
    string Type,
    string SourceElementId,
    string TargetElementId,
    IReadOnlyDictionary<string, object?> Properties);

/// <summary>Part of the knowledge graph, independent of the database and of how it is drawn.</summary>
public sealed record GraphSnapshot(IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphEdge> Edges)
{
    public static GraphSnapshot Empty { get; } = new([], []);

    public bool IsEmpty => Nodes.Count == 0;
}
