using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Faraday.App.Graph;
using Faraday.App.Services;
using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.AI;
using Faraday.Infrastructure.Nams;
using Faraday.Infrastructure.Relate;
using Relate.Net;

namespace Faraday.App.ViewModels;

/// <summary>
/// The Graph tab. Everything it shows is the result of the Cypher in its editor: an example, a query you write,
/// the query behind <i>Centre</i>, or one OpenAI writes from a plain-language search. The page draws
/// <see cref="Snapshot"/>; the view model never touches the canvas.
/// </summary>
public sealed partial class GraphViewModel : ObservableObject
{
    private readonly IKnowledgeStore _store;
    private readonly NamsGraphSync _sync;
    private readonly CypherWriter _writer;
    private bool _dirty = true;

    public GraphViewModel(IKnowledgeStore store, NamsGraphSync sync, CypherWriter writer)
    {
        _store = store;
        _sync = sync;
        _writer = writer;
        _store.Changed += (_, _) => _dirty = true;
    }

    /// <summary>What to draw. Set after <see cref="CentreId"/>.</summary>
    [ObservableProperty]
    public partial GraphSnapshot Snapshot { get; set; } = GraphSnapshot.Empty;

    /// <summary>The entity the result is centred on (radial layout), or null (force-directed).</summary>
    public string? CentreId { get; private set; }

    /// <summary>The query in the editor.</summary>
    [ObservableProperty]
    public partial string Cypher { get; set; } = CypherExamples.Everything;

    /// <summary>A plain-language search, turned into Cypher by <see cref="CypherWriter"/>.</summary>
    [ObservableProperty]
    public partial string FindText { get; set; } = "";

    public IReadOnlyList<string> ExampleTitles { get; } = CypherExamples.All.Select(e => e.Title).ToList();

    [ObservableProperty]
    public partial int SelectedExample { get; set; } = -1;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>"12 nodes, 9 relationships from 9 rows in 1.4 ms".</summary>
    [ObservableProperty]
    public partial string? Status { get; set; }

    /// <summary>What went wrong, monospaced so relate's ^ lines up under the problem.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    public bool HasError => Error is not null;

    /// <summary>Rows of plain values, as a text table over the graph area.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTable))]
    public partial string? Table { get; set; }

    public bool HasTable => Table is not null;

    /// <summary>"Updated from NAMS 17:52", or what went wrong.</summary>
    [ObservableProperty]
    public partial string? SyncStatus { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial EntitySummary? Selected { get; set; }

    [ObservableProperty]
    public partial bool HasSelection { get; set; }

    public ObservableCollection<string> SelectedFacts { get; } = [];
    public ObservableCollection<string> SelectedMemories { get; } = [];

    /// <summary>Once the editor holds something else, the menu no longer names it.</summary>
    partial void OnCypherChanged(string value)
    {
        if (SelectedExample >= 0 && SelectedExample < CypherExamples.All.Count
            && value != CypherExamples.All[SelectedExample].Cypher)
        {
            SelectedExample = -1;
        }
    }

    partial void OnSelectedExampleChanged(int value)
    {
        if (value < 0 || value >= CypherExamples.All.Count) return;
        Cypher = CypherExamples.All[value].Cypher;
        _ = RunCypherAsync(centreId: null);
    }

    /// <summary>Re-runs the query when the graph changed since it was last shown, then syncs with NAMS.</summary>
    public async Task OnAppearingAsync()
    {
        if (_dirty) await RunCypherAsync(CentreId);
        await PullAsync(TimeSpan.FromMinutes(1));
    }

    /// <summary>Brings in what other devices told NAMS, then re-runs the query if anything came.</summary>
    private async Task PullAsync(TimeSpan minInterval)
    {
        if (!_sync.IsConfigured) return;
        try
        {
            SyncStatus = "Updating from NAMS…";
            await _sync.PullIfStaleAsync(minInterval);
            if (_dirty) await RunCypherAsync(CentreId);
        }
        catch (Exception ex)
        {
            SyncStatus = "NAMS: " + ErrorText.Describe(ex);
            return;
        }
        SyncStatus = _sync.LastSynced is { } at ? $"Updated from NAMS {at.ToLocalTime():HH:mm}" : null;
    }

    [RelayCommand]
    private Task RunAsync() => RunCypherAsync(centreId: null);

    [RelayCommand]
    private async Task ShowAllAsync()
    {
        Cypher = CypherExamples.Everything;
        await RunCypherAsync(centreId: null);
        await PullAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>A plain-language search: OpenAI writes the Cypher, which lands in the editor and runs.</summary>
    [RelayCommand]
    private async Task FindAsync()
    {
        var request = FindText.Trim();
        if (request.Length == 0) return;
        if (!_writer.IsConfigured)
        {
            Error = "Searching in plain language needs an OpenAI key (Settings). The example queries and your own Cypher work without one.";
            return;
        }

        IsBusy = true;
        Error = null;
        Status = "Writing Cypher for you…";
        try
        {
            var draft = await _writer.FindAsync(request);
            Cypher = draft.Cypher;
            Show(draft.Result, centreId: null);
            Status = (draft.Loosened ? "Cypher written from your search (broadened, as the first try found nothing): "
                                     : "Cypher written from your search: ") + Status;
            if (draft.Result.Rows.Count == 0) Message = "Nothing in your graph matches. The query is above: edit it and tap Run.";
        }
        catch (CypherDraftException ex)
        {
            Cypher = ex.Cypher;
            ShowError(ex.InnerException ?? ex);
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Centres on an entity: puts the query for its neighbourhood in the editor and runs it.</summary>
    [RelayCommand]
    private async Task CentreOnAsync(string entityId)
    {
        var entity = await _store.GetEntityAsync(entityId);
        if (entity is null) return;
        Cypher = CypherExamples.Around(EntityTypes.Normalize(entity.Type), entity.Name);
        await RunCypherAsync(entityId);
    }

    private async Task RunCypherAsync(string? centreId)
    {
        _dirty = false;
        IsBusy = true;
        Error = null;
        try
        {
            var cypher = Cypher;
            var result = await Task.Run(() => _store.RunCypherAsync(cypher));
            Show(result, centreId);
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Show(CypherResult result, string? centreId)
    {
        CentreId = centreId;
        Snapshot = result.Graph;
        Table = result.IsTable ? FormatTable(result) : null;
        Status = $"{result.Graph.Nodes.Count} nodes, {result.Graph.Edges.Count} relationships from {result.Rows.Count} " +
                 $"row{(result.Rows.Count == 1 ? "" : "s")} in {result.Elapsed.TotalMilliseconds:0.#} ms" +
                 (result.IsTable ? ": a table, as there's nothing to draw" : "");
        Message = result.Rows.Count > 0 ? null
            : Cypher == CypherExamples.Everything ? "Nothing here yet. Tell Faraday something on the Remember tab."
            : "No results.";
        if (Selected is { } s && !result.Graph.Nodes.Any(n => n.AppId == s.Id)) _ = ClearSelectionAsync();
    }

    private void ShowError(Exception ex)
    {
        Error = ex switch
        {
            RelateException re => $"{re.Message.TrimEnd()}\n\n{re.Code} · GQLSTATUS {re.GqlStatus}",
            ReadOnlyQueryException => ex.Message,
            _ => ErrorText.Describe(ex),
        };
        Status = null;
    }

    private static string FormatTable(CypherResult result)
    {
        const int maxRows = 50, maxWidth = 36;
        var rows = result.Rows.Take(maxRows).Select(r => r.Select(v => Clip(GraphModel.FormatValue(v))).ToList()).ToList();
        var widths = result.Columns
            .Select((c, i) => Math.Max(c.Length, rows.Select(r => r[i].Length).DefaultIfEmpty(0).Max()))
            .ToList();
        string Line(IReadOnlyList<string> cells) => string.Join("  ", cells.Select((c, i) => c.PadRight(widths[i]))).TrimEnd();

        var sb = new StringBuilder();
        sb.AppendLine(Line(result.Columns));
        sb.AppendLine(string.Join("  ", widths.Select(w => new string('─', w))));
        foreach (var row in rows) sb.AppendLine(Line(row));
        if (result.Rows.Count > maxRows) sb.AppendLine($"… {result.Rows.Count - maxRows} more rows");
        return sb.ToString();

        static string Clip(string s) => s.Length <= maxWidth ? s : s[..(maxWidth - 1)] + "…";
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
            Error = ErrorText.Describe(ex);
        }
    }
}
