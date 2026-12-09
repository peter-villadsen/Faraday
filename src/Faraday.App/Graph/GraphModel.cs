using System.Globalization;
using Faraday.Core.Models;

namespace Faraday.App.Graph;

/// <summary>A node as drawn on screen.</summary>
public sealed class VisualNode
{
    public required string ElementId { get; init; }
    public required IReadOnlyList<string> Labels { get; init; }
    public required IReadOnlyDictionary<string, object?> Properties { get; init; }
    public required string Caption { get; init; }
    public required string LongCaption { get; init; }

    public float X { get; set; }
    public float Y { get; set; }
    internal float Dx;
    internal float Dy;
    public int Degree { get; set; }

    /// <summary>The application's stable <c>id</c> property, if the node has one.</summary>
    public string? AppId => Properties.GetValueOrDefault("id") as string;

    public float Radius => 18f + MathF.Min(14f, Degree * 1.5f);
}

/// <summary>A relationship as drawn on screen.</summary>
public sealed class VisualEdge
{
    public required string ElementId { get; init; }
    public required string Type { get; init; }
    public required VisualNode Source { get; init; }
    public required VisualNode Target { get; init; }
    public required IReadOnlyDictionary<string, object?> Properties { get; init; }

    /// <summary>Index of this edge among parallel edges between the same pair, for curving.</summary>
    public int ParallelIndex { get; set; }
    public int ParallelCount { get; set; } = 1;
}

/// <summary>A <see cref="GraphSnapshot"/> ready to lay out and draw.</summary>
public sealed class GraphModel
{
    private readonly Dictionary<string, VisualNode> _nodes = new();
    private readonly Dictionary<string, VisualEdge> _edges = new();

    public IReadOnlyCollection<VisualNode> Nodes => _nodes.Values;
    public IReadOnlyCollection<VisualEdge> Edges => _edges.Values;
    public bool IsEmpty => _nodes.Count == 0;

    public VisualNode? FindByAppId(string id) => _nodes.Values.FirstOrDefault(n => n.AppId == id);

    public static GraphModel FromSnapshot(GraphSnapshot snapshot)
    {
        var model = new GraphModel();
        foreach (var node in snapshot.Nodes)
        {
            model._nodes.TryAdd(node.ElementId, new VisualNode
            {
                ElementId = node.ElementId,
                Labels = node.Labels,
                Properties = node.Properties,
                Caption = CaptionFor(node, 18),
                LongCaption = CaptionFor(node, 48),
            });
        }

        foreach (var edge in snapshot.Edges)
        {
            if (!model._nodes.TryGetValue(edge.SourceElementId, out var source)
                || !model._nodes.TryGetValue(edge.TargetElementId, out var target))
            {
                continue;
            }
            model._edges.TryAdd(edge.ElementId, new VisualEdge
            {
                ElementId = edge.ElementId,
                // A generic RELATED_TO from NAMS says more as its predicate (LOCATED_AT).
                Type = edge.Type == Faraday.Core.Models.RelationshipTypes.Fallback
                       && edge.Properties.TryGetValue("predicate", out var predicate)
                       && predicate is string { Length: > 0 } text
                    ? text.ToUpperInvariant()
                    : edge.Type,
                Source = source,
                Target = target,
                Properties = edge.Properties,
            });
        }

        model.ComputeDegreesAndParallels();
        return model;
    }

    private void ComputeDegreesAndParallels()
    {
        foreach (var group in _edges.Values.GroupBy(e => PairKey(e.Source, e.Target)))
        {
            var list = group.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                list[i].ParallelIndex = i;
                list[i].ParallelCount = list.Count;
            }
        }

        foreach (var e in _edges.Values)
        {
            e.Source.Degree++;
            if (!ReferenceEquals(e.Source, e.Target)) e.Target.Degree++;
        }
    }

    private static string PairKey(VisualNode a, VisualNode b) =>
        string.CompareOrdinal(a.ElementId, b.ElementId) <= 0
            ? a.ElementId + "|" + b.ElementId
            : b.ElementId + "|" + a.ElementId;

    private static readonly string[] CaptionKeys = ["name", "title", "text", "caption", "label", "id"];

    private static string CaptionFor(GraphNode node, int max)
    {
        foreach (var key in CaptionKeys)
        {
            if (node.Properties.GetValueOrDefault(key) is { } v)
            {
                return Shorten(FormatValue(v), max);
            }
        }
        return node.Labels.Count > 0 ? node.Labels[0] : node.ElementId;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    public static string FormatValue(object? value) => value switch
    {
        null => "null",
        string s => s,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        IReadOnlyDictionary<string, object?> map =>
            "{" + string.Join(", ", map.Select(kv => $"{kv.Key}: {FormatValue(kv.Value)}")) + "}",
        IEnumerable<object?> list => "[" + string.Join(", ", list.Select(FormatValue)) + "]",
        _ => value.ToString() ?? "",
    };
}
