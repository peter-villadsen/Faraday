using Faraday.Core;

namespace Faraday.App.Services;

/// <summary>
/// Loads and saves <see cref="FaradaySettings"/>: keys in SecureStorage, the rest in Preferences.
/// A key nobody has entered falls back to the environment (OpenAIBearerToken, NEO4J_NAMS_KEY or NAMS_API_KEY; useful on
/// Windows) and then to the developer's key baked into Debug builds.
/// </summary>
public sealed class SettingsService(FaradaySettings settings)
{
    private const string OpenAIKeyName = "openai.key";
    private const string NamsKeyName = "nams.key";
    private bool _loaded;

    public FaradaySettings Settings => settings;

    /// <summary>Where the OpenAI key in use came from, for the Settings page.</summary>
    public string OpenAIKeySource { get; private set; } = "none";

    public string NamsKeySource { get; private set; } = "none";

    public async Task LoadAsync()
    {
        (settings.OpenAIApiKey, OpenAIKeySource) = Pick(
            await ReadSecretAsync(OpenAIKeyName), Environment.GetEnvironmentVariable("OpenAIBearerToken"), DevSecrets.OpenAIApiKey);
        (settings.NamsApiKey, NamsKeySource) = Pick(
            await ReadSecretAsync(NamsKeyName), Environment.GetEnvironmentVariable("NEO4J_NAMS_KEY") ?? Environment.GetEnvironmentVariable("NAMS_API_KEY"), DevSecrets.NamsApiKey);

        settings.OpenAIModel = Preferences.Get("openai.model", FaradaySettings.DefaultOpenAIModel);
        settings.NamsBaseUrl = Preferences.Get("nams.baseUrl", FaradaySettings.DefaultNamsBaseUrl);
        settings.NamsWorkspaceId = Preferences.Get("nams.workspace", "");
        settings.NamsUserId = Preferences.Get("nams.user", "faraday-user");
        settings.NamsConversationId = Preferences.Get("nams.conversation", "");
        settings.MinRelationshipConfidence = Preferences.Get("nams.minConfidence", FaradaySettings.DefaultMinRelationshipConfidence);

        if (!_loaded)
        {
            _loaded = true;
            // The NAMS extractor creates the conversation and reports it through Changed: keep it.
            settings.Changed += (_, _) => Preferences.Set("nams.conversation", settings.NamsConversationId);
        }
        settings.NotifyChanged();
    }

    private static (string Value, string Source) Pick(string? saved, string? environment, string baked) =>
        !string.IsNullOrWhiteSpace(saved) ? (saved, "entered in Settings")
        : !string.IsNullOrWhiteSpace(environment) ? (environment, "environment variable")
        : !string.IsNullOrWhiteSpace(baked) ? (baked, "Debug build")
        : ("", "none");

    /// <summary>Saves what the Settings page edited. An empty key reverts to the fallbacks.</summary>
    public async Task SaveAsync(string openAIKey, string openAIModel, string namsKey, string namsWorkspace, string namsBaseUrl, string namsUser, double minConfidence)
    {
        await WriteSecretAsync(OpenAIKeyName, openAIKey.Trim());
        await WriteSecretAsync(NamsKeyName, namsKey.Trim());

        Preferences.Set("openai.model", string.IsNullOrWhiteSpace(openAIModel) ? FaradaySettings.DefaultOpenAIModel : openAIModel.Trim());
        Preferences.Set("nams.baseUrl", string.IsNullOrWhiteSpace(namsBaseUrl) ? FaradaySettings.DefaultNamsBaseUrl : namsBaseUrl.Trim());
        Preferences.Set("nams.workspace", namsWorkspace.Trim());
        Preferences.Set("nams.minConfidence", Math.Round(Math.Clamp(minConfidence, 0.0, 1.0), 2));

        var user = string.IsNullOrWhiteSpace(namsUser) ? "faraday-user" : namsUser.Trim();
        if (user != Preferences.Get("nams.user", "faraday-user") || namsWorkspace.Trim() != settings.NamsWorkspaceId)
        {
            Preferences.Set("nams.conversation", "");   // a conversation belongs to one user and workspace
        }
        Preferences.Set("nams.user", user);

        await LoadAsync();
    }

    private static async Task<string?> ReadSecretAsync(string name)
    {
        try
        {
            return await SecureStorage.Default.GetAsync(name);
        }
        catch (Exception ex)
        {
            // Some Windows setups have no secure store: fall back to preferences.
            System.Diagnostics.Debug.WriteLine($"Faraday: SecureStorage read failed: {ex.Message}");
            return Preferences.Get("secret." + name, null as string);
        }
    }

    private static async Task WriteSecretAsync(string name, string value)
    {
        try
        {
            if (value.Length == 0) SecureStorage.Default.Remove(name);
            else await SecureStorage.Default.SetAsync(name, value);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Faraday: SecureStorage write failed: {ex.Message}");
            if (value.Length == 0) Preferences.Remove("secret." + name);
            else Preferences.Set("secret." + name, value);
        }
    }
}
