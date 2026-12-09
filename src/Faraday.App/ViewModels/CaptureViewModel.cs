using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Faraday.App.Services;
using Faraday.Core;
using Faraday.Core.Models;
using Faraday.Infrastructure.Processing;

namespace Faraday.App.ViewModels;

/// <summary>A memory in the list, with the facts extracted from it.</summary>
public sealed partial class MemoryItemViewModel(MemoryRecord record, IReadOnlyList<Fact> facts) : ObservableObject
{
    public MemoryRecord Record { get; } = record;
    public string Text => Record.Text;
    public string When => Record.Created.ToLocalTime().ToString("d MMM, HH:mm");
    public IReadOnlyList<string> Facts { get; } = facts.Select(f => "• " + f.Sentence).ToList();
    public bool HasFacts => Facts.Count > 0;
    public string? Error => Record.Error;
    public bool HasError => !string.IsNullOrEmpty(Record.Error);
    public bool CanRetry => Record.Status is MemoryStatus.Failed or MemoryStatus.Pending;

    public string StatusText => Record.Status switch
    {
        MemoryStatus.Pending => "Waiting",
        MemoryStatus.Processing => "Extracting…",
        MemoryStatus.Done when Facts.Count == 0 && Record.EntityCount == 0 => $"No facts found · {Record.Engine}",
        MemoryStatus.Done => $"{Record.EntityCount} entities · {Record.Engine}",
        MemoryStatus.Failed => "Failed",
        _ => "",
    };

    public Color StatusColor => Record.Status switch
    {
        MemoryStatus.Pending => Color.FromArgb("#9A9A9A"),
        MemoryStatus.Processing => Color.FromArgb("#F7B32B"),
        MemoryStatus.Done => Color.FromArgb("#3FA36B"),
        _ => Color.FromArgb("#E5534B"),
    };
}

/// <summary>The Remember tab: say or type something, see it become facts.</summary>
public sealed partial class CaptureViewModel : ObservableObject
{
    private readonly IKnowledgeStore _store;
    private readonly MemoryProcessor _processor;
    private readonly IKnowledgeExtractor _extractor;
    private readonly SpeechInput _speech;
    private readonly FaradaySettings _settings;
    private int _refreshQueued;

    private static readonly string[] Examples =
    [
        "Yesterday Jim recommended Neo4j Aura.",
        "Ann works at Neo4j and is speaking at GraphConnect in London.",
        "Bo lent me the book Designing Data-Intensive Applications.",
        "Jim and Ann are organising the Copenhagen graph meetup next Thursday.",
        "Carla said Relate runs Cypher on Android.",
    ];
    private int _nextExample;

    public CaptureViewModel(IKnowledgeStore store, MemoryProcessor processor, IKnowledgeExtractor extractor,
        SpeechInput speech, FaradaySettings settings)
    {
        _store = store;
        _processor = processor;
        _extractor = extractor;
        _speech = speech;
        _settings = settings;

        _store.Changed += (_, _) => QueueRefresh();
        _processor.StatusChanged += (_, status) => MainThread.BeginInvokeOnMainThread(() => ProcessorStatus = status);
        _settings.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateEngine);
        UpdateEngine();
    }

    public ObservableCollection<MemoryItemViewModel> Memories { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RememberCommand))]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    public partial bool IsListening { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial string ProcessorStatus { get; set; } = "Idle";

    [ObservableProperty]
    public partial string EngineText { get; set; } = "";

    [ObservableProperty]
    public partial string CountsText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    private void UpdateEngine()
    {
        EngineText = _settings.HasNams
            ? "Extraction and long-term memory: Neo4j Agent Memory (NAMS)"
            : _settings.HasOpenAI
                ? "Extraction: OpenAI stand-in (enter a NAMS key under Settings for NAMS)"
                : "No API key yet: memories are kept and extracted once you add one under Settings";
    }

    private bool CanRemember() => !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanRemember))]
    private async Task RememberAsync()
    {
        try
        {
            if (IsListening) await ToggleListenAsync();
            await _store.AddMemoryAsync(Text, DateTimeOffset.Now);
            Text = "";
            Message = null;
            _processor.Signal();
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    private CancellationTokenSource? _starting;

    // Concurrent: a second press must be able to stop a start that is still preparing.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleListenAsync()
    {
        if (IsListening)
        {
            // A press while Windows is still preparing abandons the start; otherwise stop listening.
            _starting?.Cancel();
            IsListening = false;
            await _speech.StopAsync();
            return;
        }

        var prefix = string.IsNullOrWhiteSpace(Text) ? "" : Text.TrimEnd() + " ";
        // Red at once: Windows can take seconds before it really listens.
        IsListening = true;
        Message = null;
        using var starting = _starting = new CancellationTokenSource();
        _speech.Stopped -= OnSpeechStopped;
        _speech.Stopped += OnSpeechStopped;
        var error = await _speech.StartAsync(spoken => Text = prefix + spoken, starting.Token);
        if (ReferenceEquals(_starting, starting)) _starting = null;
        if (error is not null)
        {
            Message = error;
            IsListening = false;
        }
        else if (starting.IsCancellationRequested)
        {
            IsListening = false;
        }
    }

    private void OnSpeechStopped(object? sender, string? error)
    {
        _speech.Stopped -= OnSpeechStopped;
        IsListening = false;
        if (error is not null) Message = error;
    }

    [RelayCommand]
    private void UseExample()
    {
        Text = Examples[_nextExample++ % Examples.Length];
    }

    [RelayCommand]
    private async Task RetryAsync(MemoryItemViewModel item)
    {
        try
        {
            await _processor.RetryAsync(item.Record.Id);
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(MemoryItemViewModel item)
    {
        try
        {
            await _store.DeleteMemoryAsync(item.Record.Id);
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    /// <summary>Coalesces bursts of store changes (one per status update) into one refresh.</summary>
    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await Task.Delay(150);
            Interlocked.Exchange(ref _refreshQueued, 0);
            await RefreshAsync();
        });
    }

    public async Task RefreshAsync()
    {
        try
        {
            var memories = await _store.GetMemoriesAsync(50);
            var items = new List<MemoryItemViewModel>(memories.Count);
            foreach (var m in memories)
            {
                var facts = m.Status == MemoryStatus.Done ? await _store.GetFactsForMemoryAsync(m.Id) : [];
                items.Add(new MemoryItemViewModel(m, facts));
            }

            Memories.Clear();
            foreach (var item in items) Memories.Add(item);
            IsEmpty = Memories.Count == 0;

            var (memoryCount, entities, facts2) = await _store.GetCountsAsync();
            CountsText = $"{memoryCount} memories · {entities} entities · {facts2} facts";
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }
}
