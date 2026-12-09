namespace Faraday.App.Graph;

/// <summary>
/// Mind-map layout: the centre node in the middle, its neighbours on a ring around it,
/// their neighbours on the next ring, and so on. Each node gets an angular wedge proportional
/// to the number of leaves below it in the breadth-first tree, so branches don't overlap.
/// Edges that aren't part of the tree (cross-links) are still drawn; they're what makes
/// this a graph instead of a mind map.
/// </summary>
public static class RadialLayout
{
    private const float RingSpacing = 170f;
    private const float MinArc = 125f;     // room for a caption between neighbours on a ring
    private const float MaxBranchSpan = MathF.PI * 0.9f;   // a branch fans out away from the centre

    public static void Run(GraphModel graph, string centreElementId)
    {
        var nodes = graph.Nodes.ToList();
        var centre = nodes.FirstOrDefault(n => n.ElementId == centreElementId);
        if (centre is null)
        {
            ForceDirectedLayout.Run(graph);
            return;
        }

        var neighbours = nodes.ToDictionary(n => n, _ => new List<VisualNode>());
        foreach (var e in graph.Edges.Where(e => !ReferenceEquals(e.Source, e.Target)))
        {
            neighbours[e.Source].Add(e.Target);
            neighbours[e.Target].Add(e.Source);
        }

        // Breadth-first tree. Children are visited in a stable order: ideas by caption,
        // then everything else, so the picture doesn't jump around between refreshes.
        var children = nodes.ToDictionary(n => n, _ => new List<VisualNode>());
        var depth = new Dictionary<VisualNode, int> { [centre] = 0 };
        var queue = new Queue<VisualNode>();
        queue.Enqueue(centre);
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            foreach (var w in neighbours[v].Distinct()
                         .OrderBy(n => n.Labels.Count > 0 ? n.Labels[0] : "")
                         .ThenBy(n => n.Caption, StringComparer.CurrentCulture))
            {
                if (depth.ContainsKey(w)) continue;
                depth[w] = depth[v] + 1;
                children[v].Add(w);
                queue.Enqueue(w);
            }
        }

        var leaves = new Dictionary<VisualNode, int>();
        int CountLeaves(VisualNode v) =>
            leaves[v] = children[v].Count == 0 ? 1 : children[v].Sum(CountLeaves);
        CountLeaves(centre);

        // Each ring is at least RingSpacing further out than the previous one, and big enough
        // that its nodes are MinArc apart.
        var ringRadius = new Dictionary<int, float>();
        float previous = 0;
        foreach (var ring in depth.Values.Where(d => d > 0).GroupBy(d => d).OrderBy(g => g.Key))
        {
            float needed = ring.Count() * MinArc / (2 * MathF.PI);
            previous = MathF.Max(previous + RingSpacing, needed);
            ringRadius[ring.Key] = previous;
        }

        centre.X = 0;
        centre.Y = 0;
        Place(centre, -MathF.PI / 2, 2 * MathF.PI - MathF.PI / 2);

        void Place(VisualNode v, float from, float to)
        {
            if (!ReferenceEquals(v, centre) && to - from > MaxBranchSpan)
            {
                // Without this, a lone neighbour's children would circle the whole centre.
                float mid = (from + to) / 2;
                from = mid - MaxBranchSpan / 2;
                to = mid + MaxBranchSpan / 2;
            }
            float span = to - from;
            float start = from;
            foreach (var c in children[v])
            {
                float share = span * leaves[c] / leaves[v];
                float angle = start + share / 2;
                float radius = ringRadius[depth[c]];
                c.X = radius * MathF.Cos(angle);
                c.Y = radius * MathF.Sin(angle);
                Place(c, start, start + share);
                start += share;
            }
        }

        // Anything not reachable from the centre (shouldn't happen for a neighbourhood)
        // goes on an outer ring.
        var unplaced = nodes.Where(n => !depth.ContainsKey(n)).ToList();
        float outer = ringRadius.Values.DefaultIfEmpty(0).Max() + RingSpacing;
        for (int i = 0; i < unplaced.Count; i++)
        {
            float a = 2 * MathF.PI * i / unplaced.Count;
            unplaced[i].X = outer * MathF.Cos(a);
            unplaced[i].Y = outer * MathF.Sin(a);
        }
    }
}
