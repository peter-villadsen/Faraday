using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Faraday.App.Services;
using Faraday.Core;

namespace Faraday.App.ViewModels;

/// <summary>The Settings tab: API keys and endpoints.</summary>
public sealed partial class SettingsViewModel(SettingsService service, IKnowledgeStore store) : ObservableObject
{
    [ObservableProperty]
    public partial string OpenAIKey { get; set; } = "";

    [ObservableProperty]
    public partial string OpenAIModel { get; set; } = "";

    [ObservableProperty]
    public partial string NamsKey { get; set; } = "";

    [ObservableProperty]
    public partial string NamsWorkspace { get; set; } = "";

    [ObservableProperty]
    public partial string NamsBaseUrl { get; set; } = "";

    [ObservableProperty]
    public partial string NamsUser { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MinConfidenceText))]
    public partial double MinConfidence { get; set; }

    public string MinConfidenceText => MinConfidence <= 0
        ? "Keep every relationship NAMS finds"
        : $"Keep relationships NAMS rates {MinConfidence:0.00} or higher (applies to new memories)";

    [ObservableProperty]
    public partial string OpenAIStatus { get; set; } = "";

    [ObservableProperty]
    public partial string NamsStatus { get; set; } = "";

    [ObservableProperty]
    public partial string? Message { get; set; }

    public string StoreLocation => MauiProgram.StoreFolder;

    /// <summary>Fills the form from the settings in use. Keys from a fallback are not shown, only their source.</summary>
    public void Load()
    {
        var s = service.Settings;
        OpenAIKey = service.OpenAIKeySource == "entered in Settings" ? s.OpenAIApiKey : "";
        NamsKey = service.NamsKeySource == "entered in Settings" ? s.NamsApiKey : "";
        OpenAIModel = s.OpenAIModel;
        NamsWorkspace = s.NamsWorkspaceId;
        NamsBaseUrl = s.NamsBaseUrl;
        NamsUser = s.NamsUserId;
        MinConfidence = s.MinRelationshipConfidence;
        OpenAIStatus = s.HasOpenAI ? $"In use: key from {service.OpenAIKeySource}" : "No key";
        NamsStatus = s.HasNams
            ? $"In use: key from {service.NamsKeySource}" + (s.NamsConversationId.Length > 0 ? $" · conversation {s.NamsConversationId}" : "")
            : "No key: memories are extracted with OpenAI instead";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        try
        {
            await service.SaveAsync(OpenAIKey, OpenAIModel, NamsKey, NamsWorkspace, NamsBaseUrl, NamsUser, MinConfidence);
            Load();
            Message = "Saved.";
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task OpenNamsDashboardAsync()
    {
        try
        {
            await Launcher.Default.OpenAsync(new Uri("https://memory.neo4jlabs.com"));
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    [RelayCommand]
    private async Task ShowCountsAsync()
    {
        try
        {
            var (memories, entities, facts) = await store.GetCountsAsync();
            Message = $"Local graph: {memories} memories, {entities} entities, {facts} facts.";
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }
}
