using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Faraday.App.Services;
using Faraday.Core;
using Faraday.Core.Models;

namespace Faraday.App.ViewModels;

/// <summary>
/// The Graph tab: the whole knowledge graph, or the neighbourhood of one entity, with a card for the
/// selected entity. The page draws <see cref="Snapshot"/>; the view model never touches the canvas.
/// </summary>
public sealed partial class GraphViewModel : ObservableObject
{
    private readonly IKnowledgeStore _store;
    private bool _dirty = true;

    public GraphViewModel(IKnowledgeStore store)
    {
        _store = store;
        _store.Changed += (_, _) => _dirty = true;
    }

    /// <summary>What to draw. Set together with <see cref="CentreId"/>.</summary>
    [ObservableProperty]
    public partial GraphSnapshot Snapshot { get; set; } = GraphSnapshot.Empty;

    /// <summary>The entity the graph is centred on (radial layout), or null for the whole graph.</summary>
    [ObservableProperty]
    public partial string? CentreId { get; set; }

    [ObservableProperty]
    public partial bool ShowMemories { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    public ObservableCollection<EntitySummary> SearchResults { get; } = [];

    [ObservableProperty]
    public partial bool HasSearchResults { get; set; }

    [ObservableProperty]
    public partial EntitySummary? Selected { get; set; }

    [ObservableProperty]
    public partial bool HasSelection { get; set; }

    public ObservableCollection<string> SelectedFacts { get; } = [];
    public ObservableCollection<string> SelectedMemories { get; } = [];

    [ObservableProperty]
    public partial string Title { get; set; } = "Everything you've told Faraday";

    [ObservableProperty]
    public partial string? Message { get; set; }

    partial void OnShowMemoriesChanged(bool value) => _ = ReloadAsync();

    partial void OnSearchTextChanged(string value) => _ = SearchAsync(value);

    /// <summary>Reloads when the graph changed since it was last shown.</summary>
    public async Task OnAppearingAsync()
    {
        if (_dirty) await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        _dirty = false;
        try
        {
            if (CentreId is { } centre && await _store.GetEntityAsync(centre) is not null)
            {
                Snapshot = await _store.GetNeighbourhoodAsync(centre, 2, ShowMemories);
            }
            else
            {
                CentreId = null;
                Title = "Everything you've told Faraday";
                Snapshot = await _store.GetGraphAsync(ShowMemories);
            }
            Message = Snapshot.IsEmpty ? "Nothing here yet. Tell Faraday something on the Remember tab." : null;
            if (Selected is { } s) await SelectAsync(s.Id);
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task ShowAllAsync()
    {
        CentreId = null;
        await ClearSelectionAsync();
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task CentreOnAsync(string entityId)
    {
        SearchText = "";
        CentreId = entityId;
        var entity = await _store.GetEntityAsync(entityId);
        Title = entity is null ? Title : $"Around {entity.Name}";
        await ReloadAsync();
        await SelectAsync(entityId);
    }

    [RelayCommand]
    private Task ClearSelectionAsync()
    {
        Selected = null;
        HasSelection = false;
        SelectedFacts.Clear();
        SelectedMemories.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Shows the card for an entity (the page calls this when a node is tapped).</summary>
    public async Task SelectAsync(string? entityId)
    {
        try
        {
            var entity = entityId is null ? null : await _store.GetEntityAsync(entityId);
            if (entity is null)
            {
                await ClearSelectionAsync();
                return;
            }

            Selected = entity;
            HasSelection = true;
            SelectedFacts.Clear();
            foreach (var f in await _store.GetFactsAroundAsync([entity.Id])) SelectedFacts.Add(f.Sentence);
            SelectedMemories.Clear();
            foreach (var m in await _store.GetMemoriesMentioningAsync(entity.Id)) SelectedMemories.Add($"“{m.Text}”");
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    private async Task SearchAsync(string text)
    {
        try
        {
            SearchResults.Clear();
            if (!string.IsNullOrWhiteSpace(text))
            {
                foreach (var e in await _store.FindEntitiesAsync(text, 8)) SearchResults.Add(e);
            }
            HasSearchResults = SearchResults.Count > 0;
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }
}
