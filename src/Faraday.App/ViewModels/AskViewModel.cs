using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Faraday.App.Services;
using Faraday.Core;
using Faraday.Core.Models;

namespace Faraday.App.ViewModels;

/// <summary>The Ask tab: a question in, an answer out, with the facts and the part of the graph it used.</summary>
public sealed partial class AskViewModel(IAnswerService answers, IKnowledgeStore store, SpeechInput speech) : ObservableObject
{
    public IReadOnlyList<string> Suggestions { get; } =
    [
        "What did Jim recommend?",
        "Who works where?",
        "What's happening next week?",
        "What do I know about Ann?",
    ];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial string Question { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsListening { get; set; }

    [ObservableProperty]
    public partial string? AnswerText { get; set; }

    [ObservableProperty]
    public partial bool HasAnswer { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    public ObservableCollection<string> Facts { get; } = [];

    /// <summary>The entities and facts the answer used, for the page to draw.</summary>
    [ObservableProperty]
    public partial GraphSnapshot Snapshot { get; set; } = GraphSnapshot.Empty;

    private bool CanAsk() => !IsBusy && !string.IsNullOrWhiteSpace(Question);

    [RelayCommand(CanExecute = nameof(CanAsk))]
    private async Task AskAsync()
    {
        if (IsListening) await ToggleListenAsync();
        IsBusy = true;
        Message = null;
        try
        {
            var answer = await answers.AskAsync(Question);
            AnswerText = answer.Text;
            HasAnswer = true;
            Facts.Clear();
            foreach (var f in answer.Facts) Facts.Add("• " + f.Sentence);
            Snapshot = answer.EntityIds.Count > 0 ? await store.GetSubgraphAsync(answer.EntityIds) : GraphSnapshot.Empty;
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UseSuggestionAsync(string suggestion)
    {
        Question = suggestion;
        await AskAsync();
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
            await speech.StopAsync();
            return;
        }

        // Red at once: Windows can take seconds before it really listens.
        IsListening = true;
        Message = null;
        using var starting = _starting = new CancellationTokenSource();
        speech.Stopped -= OnSpeechStopped;
        speech.Stopped += OnSpeechStopped;
        var error = await speech.StartAsync(spoken => Question = spoken, starting.Token);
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
        speech.Stopped -= OnSpeechStopped;
        IsListening = false;
        if (error is not null) Message = error;
    }
}
