using System.ComponentModel;
using Faraday.App.Graph;
using Faraday.App.ViewModels;
using Faraday.Core.Models;

namespace Faraday.App.Pages;

/// <summary>Draws the view model's snapshot with the Pocket Graph canvas and reports taps back.</summary>
public partial class GraphPage : ContentPage
{
    private readonly GraphViewModel _vm;
    private CancellationTokenSource? _layout;

    public GraphPage(GraphViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        Canvas.Drawable.ShowLegend = true;
        Canvas.Drawable.CaptionsBelow = true;
        Canvas.ItemTapped += OnItemTapped;
        _vm.PropertyChanged += OnViewModelChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.OnAppearingAsync();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GraphViewModel.Snapshot)) _ = DrawAsync(_vm.Snapshot, _vm.CentreId);
    }

    private async Task DrawAsync(GraphSnapshot snapshot, string? centreId)
    {
        _layout?.Cancel();
        var cts = _layout = new CancellationTokenSource();
        var graph = GraphModel.FromSnapshot(snapshot);
        var centre = centreId is null ? null : graph.FindByAppId(centreId);

        // Laying out a few hundred nodes takes a moment: keep it off the UI thread.
        await Task.Run(() =>
        {
            if (centre is not null) RadialLayout.Run(graph, centre.ElementId);
            else ForceDirectedLayout.Run(graph, cts.Token);
        }, cts.Token).ContinueWith(_ => { }, TaskScheduler.Default);

        if (cts.IsCancellationRequested) return;
        Canvas.Show(graph, centre?.ElementId);
    }

    private async void OnItemTapped(object? sender, object? item)
    {
        switch (item)
        {
            case VisualNode node when node.Labels.Contains("Entity"):
                await _vm.SelectAsync(node.AppId);
                break;
            case VisualNode:
                break;   // a memory: its text is the caption already
            default:
                await _vm.SelectAsync(null);
                break;
        }
    }
}
