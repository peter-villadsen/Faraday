namespace Faraday.App.Graph;

/// <summary>
/// A Fruchterman–Reingold force-directed layout. Each connected component is laid out on its own
/// and the components are then packed in rows, so disconnected parts don't drift apart.
/// Runs off the UI thread; positions are world coordinates.
/// </summary>
public static class ForceDirectedLayout
{
    private const float K = 110f;          // ideal edge length
    private const float ComponentGap = 60f;

    public static void Run(GraphModel graph, CancellationToken ct = default)
    {
        var components = FindComponents(graph);
        foreach (var c in components)
        {
            LayoutComponent(c.Nodes, c.Edges, ct);
        }
        Pack(components);
    }

    private sealed record Component(List<VisualNode> Nodes, List<VisualEdge> Edges);

    private static List<Component> FindComponents(GraphModel graph)
    {
        var adjacency = graph.Nodes.ToDictionary(n => n, _ => new List<VisualEdge>());
        foreach (var e in graph.Edges)
        {
            adjacency[e.Source].Add(e);
            if (!ReferenceEquals(e.Source, e.Target)) adjacency[e.Target].Add(e);
        }

        var seen = new HashSet<VisualNode>();
        var result = new List<Component>();
        foreach (var start in graph.Nodes)
        {
            if (!seen.Add(start)) continue;
            var nodes = new List<VisualNode>();
            var edges = new HashSet<VisualEdge>();
            var stack = new Stack<VisualNode>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var v = stack.Pop();
                nodes.Add(v);
                foreach (var e in adjacency[v])
                {
                    edges.Add(e);
                    var other = ReferenceEquals(e.Source, v) ? e.Target : e.Source;
                    if (seen.Add(other)) stack.Push(other);
                }
            }
            result.Add(new Component(nodes, edges.ToList()));
        }

        // Largest first: it goes top-left, the isolated nodes trail at the end.
        result.Sort((a, b) => b.Nodes.Count.CompareTo(a.Nodes.Count));
        return result;
    }

    private static void LayoutComponent(List<VisualNode> nodeList, List<VisualEdge> edgeList, CancellationToken ct)
    {
        var nodes = nodeList.ToArray();
        int n = nodes.Length;
        if (n == 1) { nodes[0].X = 0; nodes[0].Y = 0; return; }

        float side = K * MathF.Sqrt(n) * 1.2f;

        // Seed on a circle with a little jitter: deterministic and untangled.
        var rnd = new Random(42);
        for (int i = 0; i < n; i++)
        {
            float a = 2 * MathF.PI * i / n;
            nodes[i].X = side / 2 * MathF.Cos(a) + (float)rnd.NextDouble() * 4;
            nodes[i].Y = side / 2 * MathF.Sin(a) + (float)rnd.NextDouble() * 4;
        }

        var edges = edgeList.Where(e => !ReferenceEquals(e.Source, e.Target)).ToArray();

        // Keep the O(n²) repulsion affordable for big components.
        int iterations = n switch { <= 200 => 300, <= 800 => 150, <= 2000 => 60, _ => 25 };
        float temperature = side / 8;
        float cooling = temperature / iterations;

        for (int it = 0; it < iterations; it++)
        {
            ct.ThrowIfCancellationRequested();

            for (int i = 0; i < n; i++) { nodes[i].Dx = 0; nodes[i].Dy = 0; }

            for (int i = 0; i < n; i++)
            {
                var a = nodes[i];
                for (int j = i + 1; j < n; j++)
                {
                    var b = nodes[j];
                    float dx = a.X - b.X, dy = a.Y - b.Y;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < 0.01f) { dx = 0.1f * (i - j); dy = 0.1f; d2 = dx * dx + dy * dy; }
                    float force = K * K / d2;               // (k²/d) along the unit vector
                    a.Dx += dx * force; a.Dy += dy * force;
                    b.Dx -= dx * force; b.Dy -= dy * force;
                }
            }

            foreach (var e in edges)
            {
                float dx = e.Source.X - e.Target.X, dy = e.Source.Y - e.Target.Y;
                float d = MathF.Max(0.1f, MathF.Sqrt(dx * dx + dy * dy));
                float force = d / K;                        // (d²/k) along the unit vector
                e.Source.Dx -= dx * force; e.Source.Dy -= dy * force;
                e.Target.Dx += dx * force; e.Target.Dy += dy * force;
            }

            foreach (var v in nodes)
            {
                float len = MathF.Sqrt(v.Dx * v.Dx + v.Dy * v.Dy);
                if (len < 0.0001f) continue;
                float step = MathF.Min(len, temperature);
                v.X += v.Dx / len * step;
                v.Y += v.Dy / len * step;
            }

            temperature = MathF.Max(1f, temperature - cooling);
        }
    }

    /// <summary>Places component bounding boxes in rows of roughly square overall shape.</summary>
    private static void Pack(List<Component> components)
    {
        if (components.Count == 0) return;

        var boxes = components.Select(c =>
        {
            float minX = c.Nodes.Min(v => v.X - v.Radius), minY = c.Nodes.Min(v => v.Y - v.Radius);
            float maxX = c.Nodes.Max(v => v.X + v.Radius), maxY = c.Nodes.Max(v => v.Y + v.Radius);
            return (c, minX, minY, w: maxX - minX, h: maxY - minY);
        }).ToList();

        float totalArea = boxes.Sum(b => (b.w + ComponentGap) * (b.h + ComponentGap));
        float rowWidth = MathF.Max(boxes.Max(b => b.w), MathF.Sqrt(totalArea) * 1.3f);

        float x = 0, y = 0, rowHeight = 0;
        foreach (var (c, minX, minY, w, h) in boxes)
        {
            if (x > 0 && x + w > rowWidth)
            {
                x = 0;
                y += rowHeight + ComponentGap;
                rowHeight = 0;
            }
            foreach (var v in c.Nodes)
            {
                v.X += x - minX;
                v.Y += y - minY;
            }
            x += w + ComponentGap;
            rowHeight = MathF.Max(rowHeight, h);
        }
    }
}
