using System.ComponentModel;
using Faraday.App.Graph;
using Faraday.App.ViewModels;

namespace Faraday.App.Pages;

public partial class AskPage : ContentPage
{
    private readonly AskViewModel _vm;

    public AskPage(AskViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        Canvas.Drawable.CaptionsBelow = true;
        _vm.PropertyChanged += OnViewModelChanged;
    }

    private async void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AskViewModel.Snapshot)) return;

        var graph = GraphModel.FromSnapshot(_vm.Snapshot);
        await Task.Run(() => ForceDirectedLayout.Run(graph));
        // Everything drawn is what the answer used: highlight it all.
        var used = graph.Nodes.Select(n => n.ElementId).Concat(graph.Edges.Select(x => x.ElementId)).ToHashSet();
        Canvas.Show(graph, highlighted: used);
    }
}
