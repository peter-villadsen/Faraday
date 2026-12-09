using Faraday.App.Graph;

namespace Faraday.App.Controls;

/// <summary>
/// A pannable, zoomable graph view: drag the background to pan, drag a node to move it,
/// pinch / mouse wheel / buttons to zoom, tap to select. Raises <see cref="ItemTapped"/>
/// with a <see cref="VisualNode"/>, a <see cref="VisualEdge"/> or null (background).
/// </summary>
public sealed class GraphCanvas : ContentView
{
    private readonly GraphicsView _view;

    private VisualNode? _dragNode;
    private PointF _lastPoint;
    private PointF _startPoint;
    private float _lastPinchDistance;
    private bool _moved;
    private bool _fitPending;
    private bool _userMoved;    // panned or zoomed since the last Show: don't re-fit on resize
    private bool _pressed;      // between StartInteraction and End/CancelInteraction
    private Size _lastSize;

    // Below this the view is collapsed or being laid out; fitting to it would zoom to nothing.
    private const double MinUsableSize = 120;

    public GraphCanvas()
    {
        _view = new GraphicsView { Drawable = Drawable };
        _view.StartInteraction += OnStart;
        _view.DragInteraction += OnDrag;
        _view.EndInteraction += OnEnd;
        _view.SizeChanged += (_, _) => OnSizeChanged();
        _view.CancelInteraction += (_, _) => { _pressed = false; _dragNode = null; };
        _view.HandlerChanged += (_, _) => HookMouseWheel();

        var buttons = new VerticalStackLayout
        {
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = 6,
            Spacing = 4,
            Children =
            {
                ZoomButton("+", "Zoom in", () => ZoomAround(Centre, 1.25f)),
                ZoomButton("−", "Zoom out", () => ZoomAround(Centre, 0.8f)),
                ZoomButton("⤢", "Fit the whole graph in view", () => { _userMoved = false; FitToView(); }),
            },
        };

        var border = new Border
        {
            StrokeThickness = 1,
            Content = new Grid { Children = { _view, buttons } },
        };
        border.SetAppThemeColor(Border.StrokeProperty, Color.FromArgb("#DDD"), Color.FromArgb("#444"));
        Content = border;

        // Follow the phone's light/dark setting, also when it changes while the app runs.
        ApplyTheme();
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ApplyTheme);
        }
    }

    private void ApplyTheme()
    {
        Drawable.IsDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        _view.Invalidate();
    }

    public GraphDrawable Drawable { get; } = new();

    public GraphModel? Graph => Drawable.Graph;

    public event EventHandler<object?>? ItemTapped;

    /// <summary>Shows a laid-out graph and fits it to the view.</summary>
    public void Show(GraphModel? graph, string? centreElementId = null, IReadOnlySet<string>? highlighted = null)
    {
        Drawable.Graph = graph;
        Drawable.CentreElementId = centreElementId;
        Drawable.Highlighted = highlighted ?? new HashSet<string>();
        Drawable.Selected = null;
        _userMoved = false;
        if (_view.Width >= MinUsableSize && _view.Height >= MinUsableSize) FitToView(); else _fitPending = true;
        _view.Invalidate();
    }

    /// <summary>
    /// Shows a newly laid-out version of the graph on screen: nodes glide from where they were
    /// to their new places, then <paramref name="pulse"/> nodes get a few expanding rings.
    /// </summary>
    public void ShowAnimated(GraphModel graph, IReadOnlySet<string> pulse, object? select = null)
    {
        this.AbortAnimation("relayout");
        var old = Graph?.Nodes.ToDictionary(n => n.ElementId, n => new PointF(n.X, n.Y)) ?? new();
        var moves = graph.Nodes
            .Select(n => (Node: n, From: old.TryGetValue(n.ElementId, out var p) ? p : new PointF(n.X, n.Y), To: new PointF(n.X, n.Y)))
            .ToList();

        Drawable.Graph = graph;
        Drawable.Selected = select;
        Drawable.Pulsing = pulse;
        // Fit to where the nodes end up, unless the user has zoomed in on something.
        if (!_userMoved && _view.Width >= MinUsableSize && _view.Height >= MinUsableSize) FitToView();

        const double glide = 0.3;   // share of the animation spent moving
        var animation = new Animation(t =>
        {
            float m = (float)Math.Min(1, t / glide);
            m = 1 - (1 - m) * (1 - m) * (1 - m);   // ease out
            foreach (var (node, from, to) in moves)
            {
                node.X = from.X + (to.X - from.X) * m;
                node.Y = from.Y + (to.Y - from.Y) * m;
            }
            Drawable.PulsePhase = t < glide ? 0 : (float)((t - glide) / (1 - glide) * 3 % 1);
            _view.Invalidate();
        });
        animation.Commit(this, "relayout", 16, 2200, finished: (_, _) =>
        {
            foreach (var (node, _, to) in moves) { node.X = to.X; node.Y = to.Y; }
            Drawable.Pulsing = new HashSet<string>();
            Drawable.PulsePhase = 0;
            _view.Invalidate();
        });
    }

    public void Select(object? item)
    {
        Drawable.Selected = item;
        _view.Invalidate();
    }

    public void Invalidate() => _view.Invalidate();

    public void FitToView()
    {
        // Keep clear of the zoom buttons on the right.
        Drawable.FitTo(new RectF(0, 0, (float)_view.Width - 52, (float)_view.Height));
        _view.Invalidate();
    }

    private static Button ZoomButton(string text, string tip, Action action)
    {
        var b = new Button { Text = text, WidthRequest = 40, HeightRequest = 40, Padding = 0, Opacity = 0.85 };
        ToolTipProperties.SetText(b, tip);
        b.Clicked += (_, _) => action();
        return b;
    }

    private void OnSizeChanged()
    {
        var size = new Size(_view.Width, _view.Height);
        bool usable = size.Width >= MinUsableSize && size.Height >= MinUsableSize;
        if (!usable)
        {
            _fitPending = true;   // fit once there is room again
        }
        else if (_fitPending || !_userMoved)
        {
            _fitPending = false;
            FitToView();
        }
        else if (_lastSize.Width >= MinUsableSize && _lastSize.Height >= MinUsableSize)
        {
            // The user has panned or zoomed: keep what was in the middle in the middle.
            Drawable.Offset = new PointF(
                Drawable.Offset.X + (float)(size.Width - _lastSize.Width) / 2,
                Drawable.Offset.Y + (float)(size.Height - _lastSize.Height) / 2);
        }
        if (usable) _lastSize = size;
        _view.Invalidate();
    }

    private PointF Centre => new((float)_view.Width / 2, (float)_view.Height / 2);

    private void OnStart(object? sender, TouchEventArgs e)
    {
        _pressed = true;
        _moved = false;
        _lastPinchDistance = 0;
        _startPoint = _lastPoint = e.Touches[0];
        _dragNode = e.Touches.Length == 1 ? Drawable.HitNode(_startPoint) : null;
    }

    private void OnDrag(object? sender, TouchEventArgs e)
    {
        // A press whose release never arrived (e.g. the window lost focus): don't pan on hover.
        if (!_pressed) return;
        if (e.Touches.Length >= 2)
        {
            var a = e.Touches[0];
            var b = e.Touches[1];
            float dist = a.Distance(b);
            if (_lastPinchDistance > 0)
            {
                ZoomAround(new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2), dist / _lastPinchDistance);
            }
            _lastPinchDistance = dist;
            _moved = true;
            return;
        }

        var p = e.Touches[0];
        if (!_moved && p.Distance(_startPoint) < 6) return;
        _moved = true;

        if (_dragNode is not null)
        {
            var w = Drawable.ToWorld(p);
            _dragNode.X = w.X;
            _dragNode.Y = w.Y;
        }
        else
        {
            _userMoved = true;
            Drawable.Offset = new PointF(Drawable.Offset.X + p.X - _lastPoint.X,
                                         Drawable.Offset.Y + p.Y - _lastPoint.Y);
        }
        _lastPoint = p;
        _view.Invalidate();
    }

    private void OnEnd(object? sender, TouchEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        if (!_moved)
        {
            object? hit = (object?)Drawable.HitNode(_startPoint) ?? Drawable.HitEdge(_startPoint);
            Drawable.Selected = hit;
            _view.Invalidate();
            ItemTapped?.Invoke(this, hit);
        }
        _dragNode = null;
    }

    private void ZoomAround(PointF screen, float factor)
    {
        _userMoved = true;
        float newZoom = Math.Clamp(Drawable.Zoom * factor, 0.05f, 8f);
        factor = newZoom / Drawable.Zoom;
        Drawable.Offset = new PointF(screen.X - (screen.X - Drawable.Offset.X) * factor,
                                     screen.Y - (screen.Y - Drawable.Offset.Y) * factor);
        Drawable.Zoom = newZoom;
        _view.Invalidate();
    }

#if WINDOWS
    private bool _wheelHooked;
#endif

    private void HookMouseWheel()
    {
#if WINDOWS
        if (_wheelHooked || _view.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element) return;
        _wheelHooked = true;
        element.PointerWheelChanged += (_, args) =>
        {
            var pt = args.GetCurrentPoint(element);
            ZoomAround(new PointF((float)pt.Position.X, (float)pt.Position.Y),
                       pt.Properties.MouseWheelDelta > 0 ? 1.15f : 1 / 1.15f);
            args.Handled = true;
        };
#endif
    }
}
