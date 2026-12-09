namespace Faraday.App.Graph;

/// <summary>How one node is drawn when a page overrides the colour by label.</summary>
/// <param name="Mark">Drawn inside the node: <see cref="GraphDrawable.PlayMark"/>, <see cref="GraphDrawable.CheckMark"/> or a short text.</param>
/// <param name="Faded">Drawn pale, with its edges.</param>
/// <param name="Glow">Drawn with a halo, to draw the eye.</param>
public readonly record struct NodeStyle(Color Color, string? Mark = null, bool Faded = false, bool Glow = false);

/// <summary>Draws a <see cref="GraphModel"/> with pan, zoom and selection state.</summary>
public sealed class GraphDrawable : IDrawable
{
    private static readonly Color[] Palette =
    [
        Color.FromArgb("#4C8EDA"), Color.FromArgb("#F79767"), Color.FromArgb("#57C7E3"),
        Color.FromArgb("#F16667"), Color.FromArgb("#8DCC93"), Color.FromArgb("#D9C8AE"),
        Color.FromArgb("#C990C0"), Color.FromArgb("#FFC454"), Color.FromArgb("#ECB5C9"),
        Color.FromArgb("#569480"),
    ];

    // Faraday's labels get fixed colours, so the legend never shuffles.
    private readonly Dictionary<string, Color> _labelColors = new()
    {
        ["Memory"] = Color.FromArgb("#7A8CA5"),
        ["Person"] = Color.FromArgb("#F79767"),
        ["Organization"] = Color.FromArgb("#C990C0"),
        ["Location"] = Color.FromArgb("#E5534B"),
        ["Event"] = Color.FromArgb("#FFC454"),
        ["Object"] = Color.FromArgb("#4C8EDA"),
    };

    public GraphModel? Graph { get; set; }

    /// <summary>World-to-screen transform: screen = world * Zoom + Offset.</summary>
    public float Zoom { get; set; } = 1f;
    public PointF Offset { get; set; }

    public object? Selected { get; set; }

    /// <summary>The node a mind map is centred on: drawn larger, with a ring.</summary>
    public string? CentreElementId { get; set; }

    /// <summary>Element ids of nodes and relationships to emphasise (e.g. a path); the rest is dimmed.</summary>
    public IReadOnlySet<string> Highlighted { get; set; } = new HashSet<string>();

    /// <summary>Draw captions under the nodes, two lines wide, instead of inside them.</summary>
    public bool CaptionsBelow { get; set; }

    /// <summary>Draw a key of the node kinds shown (colour, icon, label) in the bottom-left corner.</summary>
    public bool ShowLegend { get; set; }

    /// <summary>Faraday's labels, in legend order; each has an icon.</summary>
    private static readonly string[] KnownLabels = ["Person", "Organization", "Location", "Event", "Object", "Memory"];
    public bool IsDark { get; set; }

    /// <summary>Optional per-node style; null for a node means the colour of its label.</summary>
    public Func<VisualNode, NodeStyle?>? StyleFor { get; set; }

    /// <summary>Element ids of nodes drawn with an expanding ring, at <see cref="PulsePhase"/> (0–1).</summary>
    public IReadOnlySet<string> Pulsing { get; set; } = new HashSet<string>();
    public float PulsePhase { get; set; }

    /// <summary>Marks drawn as shapes, so they don't depend on the font having the glyph.</summary>
    public const string PlayMark = "▶", CheckMark = "✓";

    /// <summary>
    /// Fitting never zooms out further than this; when the graph is too big, the top of it is shown
    /// (pan down for the rest). Keeps captions readable on a phone.
    /// </summary>
    public float FitMinZoom { get; set; } = 0.05f;

    /// <summary>Below this zoom, relationship types are only drawn on selected or highlighted edges.</summary>
    public float EdgeLabelMinZoom { get; set; } = 0.3f;

    public Color ColorForLabels(IReadOnlyList<string> labels)
    {
        var key = labels.Count > 0 ? labels[0] : "";
        if (!_labelColors.TryGetValue(key, out var color))
        {
            color = Palette[_labelColors.Count % Palette.Length];
            _labelColors[key] = color;
        }
        return color;
    }

    public PointF ToScreen(float x, float y) => new(x * Zoom + Offset.X, y * Zoom + Offset.Y);
    public PointF ToWorld(PointF p) => new((p.X - Offset.X) / Zoom, (p.Y - Offset.Y) / Zoom);

    public void FitTo(RectF viewport)
    {
        if (Graph is null || Graph.IsEmpty || viewport.Width < 60 || viewport.Height < 60) return;
        // Leave room for captions drawn under the nodes (150 wide, 30 tall).
        float side = CaptionsBelow ? 75 : 0, below = CaptionsBelow ? 34 : 0;
        float minX = Graph.Nodes.Min(n => n.X - MathF.Max(n.Radius, side)), maxX = Graph.Nodes.Max(n => n.X + MathF.Max(n.Radius, side));
        float minY = Graph.Nodes.Min(n => n.Y - n.Radius), maxY = Graph.Nodes.Max(n => n.Y + n.Radius + below);
        float w = MathF.Max(1, maxX - minX), h = MathF.Max(1, maxY - minY);
        float fit = MathF.Min((viewport.Width - 40) / w, (viewport.Height - 40) / h);
        Zoom = Math.Clamp(fit, FitMinZoom, 2.5f);
        bool tooTall = h * Zoom > viewport.Height - 40;
        Offset = new PointF(
            viewport.X + viewport.Width / 2 - (minX + w / 2) * Zoom,
            tooTall ? viewport.Y + 20 - minY * Zoom : viewport.Y + viewport.Height / 2 - (minY + h / 2) * Zoom);
    }

    public VisualNode? HitNode(PointF screen)
    {
        if (Graph is null) return null;
        var w = ToWorld(screen);
        return Graph.Nodes.LastOrDefault(n =>
            (n.X - w.X) * (n.X - w.X) + (n.Y - w.Y) * (n.Y - w.Y) <= n.Radius * n.Radius);
    }

    public VisualEdge? HitEdge(PointF screen)
    {
        if (Graph is null) return null;
        var w = ToWorld(screen);
        float tolerance = 6f / Zoom;
        foreach (var e in Graph.Edges)
        {
            var (c, _) = ControlPoint(e);
            // Sample the quadratic curve.
            var prev = new PointF(e.Source.X, e.Source.Y);
            for (int i = 1; i <= 16; i++)
            {
                float t = i / 16f;
                var p = Quad(new PointF(e.Source.X, e.Source.Y), c, new PointF(e.Target.X, e.Target.Y), t);
                if (DistanceToSegment(w, prev, p) <= tolerance) return e;
                prev = p;
            }
        }
        return null;
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.FillColor = IsDark ? Color.FromArgb("#1E1E1E") : Color.FromArgb("#FAFAFA");
        canvas.FillRectangle(dirtyRect);

        if (Graph is null) return;

        canvas.SaveState();
        canvas.Translate(Offset.X, Offset.Y);
        canvas.Scale(Zoom, Zoom);

        var edgeColor = IsDark ? Color.FromArgb("#8A8A8A") : Color.FromArgb("#A5ABB6");
        var textColor = IsDark ? Colors.WhiteSmoke : Color.FromArgb("#333333");
        bool showText = Zoom > 0.2f;

        var accent = Color.FromArgb("#FF9800");
        var background = IsDark ? Color.FromArgb("#1E1E1E") : Color.FromArgb("#FAFAFA");
        // Relationship types stay about 7 px on screen when zoomed out, and stop growing when zoomed in.
        float labelSize = Math.Clamp(7f / Zoom, 8f, 16f);
        bool dimming = Highlighted.Count > 0;

        foreach (var e in Graph.Edges)
        {
            bool selected = ReferenceEquals(Selected, e);
            bool lit = Highlighted.Contains(e.ElementId);
            bool faded = StyleFor is { } style && (style(e.Source)?.Faded == true || style(e.Target)?.Faded == true);
            var stroke = selected || lit ? accent : dimming || faded ? edgeColor.WithAlpha(0.3f) : edgeColor;
            canvas.StrokeColor = stroke;
            canvas.FillColor = stroke;
            canvas.StrokeSize = selected || lit ? 3f : 1.5f;
            // Label every relationship once the labels are big enough to read; always label the
            // selected one, those of the selected node, and a highlighted path.
            bool touchesSelected = Selected is VisualNode sn && (ReferenceEquals(e.Source, sn) || ReferenceEquals(e.Target, sn));
            bool label = showText && (selected || lit || touchesSelected || (!dimming && Zoom >= EdgeLabelMinZoom));
            DrawEdge(canvas, e, label, selected || lit || touchesSelected ? accent : textColor, background, labelSize);
        }

        foreach (var n in Graph.Nodes)
        {
            bool isCentre = n.ElementId == CentreElementId;
            bool dim = dimming && !Highlighted.Contains(n.ElementId);
            float r = isCentre ? n.Radius * 1.35f : n.Radius;
            var nodeStyle = StyleFor?.Invoke(n);
            var color = nodeStyle?.Color ?? ColorForLabels(n.Labels);
            if (nodeStyle?.Faded == true) dim = true;
            if (dim) color = color.WithAlpha(0.35f);

            if (isCentre || nodeStyle?.Glow == true)
            {
                canvas.StrokeColor = color.WithAlpha(0.35f);
                canvas.StrokeSize = 6f;
                canvas.DrawCircle(n.X, n.Y, r + 7);
            }
            if (Pulsing.Contains(n.ElementId) && PulsePhase > 0)
            {
                canvas.StrokeColor = accent.WithAlpha(1 - PulsePhase);
                canvas.StrokeSize = 3f;
                canvas.DrawCircle(n.X, n.Y, r + 6 + 30 * PulsePhase);
            }

            canvas.FillColor = color;
            canvas.FillCircle(n.X, n.Y, r);
            bool selected = ReferenceEquals(Selected, n);
            canvas.StrokeColor = selected ? accent : color.WithLuminosity(color.GetLuminosity() * 0.75f);
            canvas.StrokeSize = selected ? 4f : 2f;
            canvas.DrawCircle(n.X, n.Y, r);

            if (nodeStyle?.Mark is { } mark) DrawMark(canvas, mark, n.X, n.Y, r, Colors.White.WithAlpha(dim ? 0.75f : 1f));
            else if (CaptionsBelow && n.Labels.Count > 0) DrawIcon(canvas, n.Labels[0], n.X, n.Y, r, Colors.White.WithAlpha(dim ? 0.6f : 0.95f));

            if (!showText) continue;
            if (CaptionsBelow)
            {
                canvas.FontColor = dim ? textColor.WithAlpha(0.35f) : textColor;
                canvas.FontSize = isCentre ? 12 : 10;
                canvas.DrawString(n.LongCaption, n.X - 75, n.Y + r + 2, 150, 30,
                    HorizontalAlignment.Center, VerticalAlignment.Top, TextFlow.ClipBounds);
            }
            else
            {
                canvas.FontColor = Colors.White;
                canvas.FontSize = 10;
                canvas.DrawString(n.Caption, n.X - r * 2, n.Y - 7, r * 4, 14,
                    HorizontalAlignment.Center, VerticalAlignment.Center);
            }
        }

        canvas.RestoreState();

        if (ShowLegend) DrawLegend(canvas, dirtyRect, textColor);
    }

    /// <summary>One entry per kind of node in the graph, wrapping into rows from the bottom-left corner.</summary>
    private void DrawLegend(ICanvas canvas, RectF bounds, Color textColor)
    {
        if (Graph is null || Graph.IsEmpty) return;
        var present = Graph.Nodes.Select(n => n.Labels.Count > 0 ? n.Labels[0] : "").Where(l => l.Length > 0).ToHashSet();
        var labels = KnownLabels.Where(present.Contains).Concat(present.Except(KnownLabels).Order()).Take(8).ToList();
        if (labels.Count == 0) return;

        const float r = 8, fontSize = 11, gap = 12, rowHeight = 22, pad = 6;
        float Width(string l) => 2 * r + 5 + l.Length * fontSize * 0.58f;
        // Lay out rows within the view, then draw them from the bottom up.
        var rows = new List<List<string>> { new() };
        float x = 0, maxWidth = bounds.Width - 2 * pad - 60;   // keep clear of the zoom buttons' column
        foreach (var l in labels)
        {
            if (x > 0 && x + Width(l) > maxWidth) { rows.Add(new()); x = 0; }
            rows[^1].Add(l);
            x += Width(l) + gap;
        }
        float boxWidth = rows.Max(row => row.Sum(l => Width(l) + gap) - gap) + 2 * pad;
        float boxHeight = rows.Count * rowHeight + pad;
        float left = bounds.X + 6, top = bounds.Bottom - 6 - boxHeight;

        canvas.FillColor = (IsDark ? Color.FromArgb("#1E1E1E") : Color.FromArgb("#FAFAFA")).WithAlpha(0.85f);
        canvas.FillRoundedRectangle(left, top, boxWidth, boxHeight, 6);
        for (int i = 0; i < rows.Count; i++)
        {
            float cx = left + pad, cy = top + pad / 2 + rowHeight * i + rowHeight / 2;
            foreach (var l in rows[i])
            {
                canvas.FillColor = ColorForLabels([l]);
                canvas.FillCircle(cx + r, cy, r);
                DrawIcon(canvas, l, cx + r, cy, r, Colors.White);
                canvas.FontColor = textColor;
                canvas.FontSize = fontSize;
                canvas.DrawString(l, cx + 2 * r + 5, cy - 8, Width(l), 16, HorizontalAlignment.Left, VerticalAlignment.Center);
                cx += Width(l) + gap;
            }
        }
    }

    /// <summary>
    /// A white icon for Faraday's labels, drawn with shapes (no icon font): a speech bubble for a memory,
    /// head and shoulders for a person, a building for an organization, a map pin for a location,
    /// a calendar for an event and a diamond for an object.
    /// </summary>
    private static void DrawIcon(ICanvas canvas, string label, float x, float y, float r, Color color)
    {
        float s = r * 0.5f;   // icon half-size
        canvas.FillColor = color;
        canvas.StrokeColor = color;
        canvas.StrokeSize = MathF.Max(1.2f, r * 0.09f);
        canvas.StrokeLineCap = LineCap.Round;
        switch (label)
        {
            case "Memory":
                canvas.DrawRoundedRectangle(x - s * 0.85f, y - s * 0.7f, s * 1.7f, s * 1.15f, s * 0.3f);
                var tail = new PathF();
                tail.MoveTo(x - s * 0.35f, y + s * 0.45f);
                tail.LineTo(x - s * 0.55f, y + s * 0.9f);
                tail.LineTo(x + s * 0.05f, y + s * 0.45f);
                canvas.DrawPath(tail);
                break;
            case "Person":
                canvas.FillCircle(x, y - s * 0.4f, s * 0.42f);
                var shoulders = new PathF();
                shoulders.MoveTo(x - s * 0.8f, y + s * 0.85f);
                shoulders.CurveTo(x - s * 0.8f, y + s * 0.05f, x + s * 0.8f, y + s * 0.05f, x + s * 0.8f, y + s * 0.85f);
                shoulders.Close();
                canvas.FillPath(shoulders);
                break;
            case "Organization":
                canvas.DrawRectangle(x - s * 0.6f, y - s * 0.85f, s * 1.2f, s * 1.7f);
                for (int row = 0; row < 3; row++)
                {
                    float wy = y - s * 0.5f + row * s * 0.45f;
                    canvas.FillRectangle(x - s * 0.35f, wy, s * 0.22f, s * 0.22f);
                    canvas.FillRectangle(x + s * 0.13f, wy, s * 0.22f, s * 0.22f);
                }
                break;
            case "Location":
                var pin = new PathF();
                pin.MoveTo(x, y + s * 0.95f);
                pin.CurveTo(x - s * 0.35f, y + s * 0.3f, x - s * 0.7f, y, x - s * 0.7f, y - s * 0.3f);
                pin.CurveTo(x - s * 0.7f, y - s * 1.05f, x + s * 0.7f, y - s * 1.05f, x + s * 0.7f, y - s * 0.3f);
                pin.CurveTo(x + s * 0.7f, y, x + s * 0.35f, y + s * 0.3f, x, y + s * 0.95f);
                pin.Close();
                canvas.FillPath(pin);
                canvas.FillColor = Colors.Black.WithAlpha(0.35f);
                canvas.FillCircle(x, y - s * 0.3f, s * 0.25f);
                break;
            case "Event":
                canvas.DrawRoundedRectangle(x - s * 0.8f, y - s * 0.6f, s * 1.6f, s * 1.4f, s * 0.2f);
                canvas.DrawLine(x - s * 0.8f, y - s * 0.15f, x + s * 0.8f, y - s * 0.15f);
                canvas.DrawLine(x - s * 0.4f, y - s * 0.9f, x - s * 0.4f, y - s * 0.45f);
                canvas.DrawLine(x + s * 0.4f, y - s * 0.9f, x + s * 0.4f, y - s * 0.45f);
                break;
            case "Object":
                var diamond = new PathF();
                diamond.MoveTo(x, y - s * 0.9f);
                diamond.LineTo(x + s * 0.8f, y);
                diamond.LineTo(x, y + s * 0.9f);
                diamond.LineTo(x - s * 0.8f, y);
                diamond.Close();
                canvas.DrawPath(diamond);
                break;
        }
        canvas.StrokeLineCap = LineCap.Butt;
    }

    private static void DrawMark(ICanvas canvas, string mark, float x, float y, float r, Color color)
    {
        float s = r * 0.42f;
        switch (mark)
        {
            case PlayMark:
                var play = new PathF();
                play.MoveTo(x - s * 0.6f, y - s);
                play.LineTo(x + s, y);
                play.LineTo(x - s * 0.6f, y + s);
                play.Close();
                canvas.FillColor = color;
                canvas.FillPath(play);
                break;
            case CheckMark:
                var check = new PathF();
                check.MoveTo(x - s, y);
                check.LineTo(x - s * 0.3f, y + s * 0.7f);
                check.LineTo(x + s, y - s * 0.7f);
                canvas.StrokeColor = color;
                canvas.StrokeSize = 3f;
                canvas.StrokeLineCap = LineCap.Round;
                canvas.StrokeLineJoin = LineJoin.Round;
                canvas.DrawPath(check);
                canvas.StrokeLineCap = LineCap.Butt;
                break;
            default:
                canvas.FontColor = color;
                canvas.FontSize = 15;
                canvas.DrawString(mark, x - r, y - 10, r * 2, 20, HorizontalAlignment.Center, VerticalAlignment.Center);
                break;
        }
    }

    private static (PointF control, bool isLoop) ControlPoint(VisualEdge e)
    {
        var a = new PointF(e.Source.X, e.Source.Y);
        var b = new PointF(e.Target.X, e.Target.Y);
        if (ReferenceEquals(e.Source, e.Target))
        {
            return (new PointF(a.X, a.Y - e.Source.Radius * 3.2f - e.ParallelIndex * 14), true);
        }

        float mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float len = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        // Spread parallel edges symmetrically; a single edge stays straight.
        float bend = (e.ParallelIndex - (e.ParallelCount - 1) / 2f) * 28f;
        // Orient the normal consistently regardless of edge direction.
        if (string.CompareOrdinal(e.Source.ElementId, e.Target.ElementId) > 0) bend = -bend;
        return (new PointF(mx - dy / len * bend, my + dx / len * bend), false);
    }

    private static void DrawEdge(ICanvas canvas, VisualEdge e, bool showText, Color textColor, Color background, float labelSize)
    {
        var a = new PointF(e.Source.X, e.Source.Y);
        var b = new PointF(e.Target.X, e.Target.Y);
        var (c, isLoop) = ControlPoint(e);

        if (isLoop)
        {
            var path = new PathF();
            var l = new PointF(a.X - e.Source.Radius, c.Y);
            var r = new PointF(a.X + e.Source.Radius, c.Y);
            path.MoveTo(a.X - e.Source.Radius * 0.5f, a.Y - e.Source.Radius * 0.85f);
            path.CurveTo(l, r, new PointF(a.X + e.Source.Radius * 0.5f, a.Y - e.Source.Radius * 0.85f));
            canvas.DrawPath(path);
            DrawArrowHead(canvas, r, new PointF(a.X + e.Source.Radius * 0.5f, a.Y - e.Source.Radius * 0.85f));
            if (showText) DrawEdgeLabel(canvas, e.Type, new PointF(a.X, c.Y - 4), 0, textColor, background, labelSize);
            return;
        }

        // Clip the curve to the node circles: find t where it leaves the source / enters the target.
        float t0 = FindT(a, c, b, e.Source, fromStart: true);
        float t1 = FindT(a, c, b, e.Target, fromStart: false);
        var start = Quad(a, c, b, t0);
        var end = Quad(a, c, b, t1);
        var ctrl = SubControl(a, c, b, t0, t1);

        var p = new PathF();
        p.MoveTo(start);
        p.QuadTo(ctrl, end);
        canvas.DrawPath(p);
        DrawArrowHead(canvas, ctrl, end);

        if (showText)
        {
            // Along the edge, halfway along the part that is visible between the two circles.
            float tm = (t0 + t1) / 2;
            var at = Quad(a, c, b, tm);
            var ahead = Quad(a, c, b, Math.Min(1, tm + 0.01f));
            var behind = Quad(a, c, b, Math.Max(0, tm - 0.01f));
            DrawEdgeLabel(canvas, e.Type, at, MathF.Atan2(ahead.Y - behind.Y, ahead.X - behind.X), textColor, background, labelSize);
        }
    }

    /// <summary>The relationship type, centred on the edge and turned along it, on a patch of background so the line doesn't cross it.</summary>
    private static void DrawEdgeLabel(ICanvas canvas, string text, PointF at, float angle, Color textColor, Color background, float fontSize)
    {
        // Keep the text upright: never rotate more than a quarter turn either way.
        if (angle > MathF.PI / 2) angle -= MathF.PI;
        if (angle < -MathF.PI / 2) angle += MathF.PI;
        canvas.SaveState();
        canvas.Translate(at.X, at.Y);
        canvas.Rotate(angle * 180 / MathF.PI);
        at = PointF.Zero;
        float width = text.Length * fontSize * 0.62f + fontSize * 0.6f;   // estimate; type names are short
        float height = fontSize * 1.5f;
        canvas.FillColor = background.WithAlpha(0.85f);
        canvas.FillRoundedRectangle(at.X - width / 2, at.Y - height / 2, width, height, height / 3);
        canvas.FontColor = textColor;
        canvas.FontSize = fontSize;
        canvas.DrawString(text, at.X - width, at.Y - height / 2, width * 2, height, HorizontalAlignment.Center, VerticalAlignment.Center);
        canvas.RestoreState();
    }

    private static void DrawArrowHead(ICanvas canvas, PointF from, PointF tip)
    {
        float dx = tip.X - from.X, dy = tip.Y - from.Y;
        float len = MathF.Max(0.001f, MathF.Sqrt(dx * dx + dy * dy));
        dx /= len; dy /= len;
        const float size = 8f;
        var path = new PathF();
        path.MoveTo(tip);
        path.LineTo(tip.X - dx * size - dy * size * 0.5f, tip.Y - dy * size + dx * size * 0.5f);
        path.LineTo(tip.X - dx * size + dy * size * 0.5f, tip.Y - dy * size - dx * size * 0.5f);
        path.Close();
        canvas.FillPath(path); // FillColor was set to the edge colour by the caller
    }

    private static PointF Quad(PointF a, PointF c, PointF b, float t)
    {
        float u = 1 - t;
        return new PointF(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y);
    }

    /// <summary>The control point of the sub-curve between t0 and t1 of a quadratic Bézier.</summary>
    private static PointF SubControl(PointF a, PointF c, PointF b, float t0, float t1)
    {
        // Point on the tangent at t0, extended to t1 (blossoming): B(t0, t1).
        float x = (1 - t0) * (1 - t1) * a.X + ((1 - t0) * t1 + t0 * (1 - t1)) * c.X + t0 * t1 * b.X;
        float y = (1 - t0) * (1 - t1) * a.Y + ((1 - t0) * t1 + t0 * (1 - t1)) * c.Y + t0 * t1 * b.Y;
        return new PointF(x, y);
    }

    private static float FindT(PointF a, PointF c, PointF b, VisualNode node, bool fromStart)
    {
        float r2 = node.Radius * node.Radius;
        float lo = fromStart ? 0f : 0.5f, hi = fromStart ? 0.5f : 1f;
        for (int i = 0; i < 20; i++)
        {
            float mid = (lo + hi) / 2;
            var p = Quad(a, c, b, mid);
            bool inside = (p.X - node.X) * (p.X - node.X) + (p.Y - node.Y) * (p.Y - node.Y) < r2;
            if (fromStart == inside) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    private static float DistanceToSegment(PointF p, PointF a, PointF b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float l2 = dx * dx + dy * dy;
        float t = l2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        float px = a.X + t * dx - p.X, py = a.Y + t * dy - p.Y;
        return MathF.Sqrt(px * px + py * py);
    }
}
