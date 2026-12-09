namespace Faraday.Core;

/// <summary>
/// Keys and endpoints, shared by the app (which loads and saves them) and the services (which read
/// them on every call, so a key entered in Settings takes effect without a restart).
/// </summary>
public sealed class FaradaySettings
{
    public const string DefaultNamsBaseUrl = "https://memory.neo4jlabs.com/v1/";
    public const string DefaultOpenAIModel = "gpt-5-mini";

    /// <summary>
    /// NAMS rates each relationship it extracts. Below about 0.7 they were mostly guesses in testing
    /// ("Jim exposes Neo4j Aura" at 0.69), while "Jim works for Dunder Mifflin" came in at 0.71.
    /// </summary>
    public const double DefaultMinRelationshipConfidence = 0.7;

    public string OpenAIApiKey { get; set; } = "";
    public string OpenAIModel { get; set; } = DefaultOpenAIModel;

    /// <summary>A NAMS workspace key (<c>nams_…</c>).</summary>
    public string NamsApiKey { get; set; } = "";

    /// <summary>Only needed with an admin key; a workspace key implies its workspace.</summary>
    public string NamsWorkspaceId { get; set; } = "";
    public string NamsBaseUrl { get; set; } = DefaultNamsBaseUrl;

    /// <summary>Scopes this user's memory in the NAMS workspace.</summary>
    public string NamsUserId { get; set; } = "faraday-user";

    /// <summary>The NAMS conversation Faraday adds memories to; created on first use.</summary>
    public string NamsConversationId { get; set; } = "";

    /// <summary>NAMS relationships rated below this (0–1) are not copied into the local graph.</summary>
    public double MinRelationshipConfidence { get; set; } = DefaultMinRelationshipConfidence;

    public bool HasOpenAI => !string.IsNullOrWhiteSpace(OpenAIApiKey);
    public bool HasNams => !string.IsNullOrWhiteSpace(NamsApiKey);

    /// <summary>Raised after the settings change, so open pages can update what they show.</summary>
    public event EventHandler? Changed;

    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
